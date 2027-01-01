using System.Text.Json;
namespace AIGameEngine.Authoring;

/// <param name="Frames">動かすフレームの数（20～600）。</param>
/// <param name="Compare">1 本と、設定どおりの本数の両方を動かすか。動かさないときの並列化率は推定になる。</param>
/// <param name="Repeats">それぞれを動かす回数。フレームごとに短い方を採る。</param>
/// <param name="Workers">複数本のときの本数。省くとゲームの設定どおり。</param>
/// <param name="TicksPerFrame">1 フレームに進める固定ティックの数（1～8）。1 は 60 Hz の画面での普段の動き、8 は遅れを取り戻すときの上限。</param>
/// <param name="SkipFrames">準備とみなして除くフレームの数。省くと全体の 3 分の 1。</param>
/// <param name="Level">測るレベル。シーンの名前か、<c>Scenes/…json</c>。省くと起動時のレベル。</param>
public sealed record ProfileRequest(int Frames=240,string Input="",float CursorX=0.5f,float CursorY=0.5f,string Adapter=Playtest.Hardware,bool Compare=true,int Repeats=2,int? Workers=null,int TicksPerFrame=1,int? SkipFrames=null,string? Level=null);

/// <param name="Evidence">結果の全体（JSON）。</param>
/// <param name="SkipFrames">準備とみなして、結果から除いたフレームの数。</param>
/// <param name="Recordings">フレームごとの細かい記録（JSON）。</param>
public sealed record ProfileResult(string Summary,string Evidence,string[] Recordings,string[] SingleRecordings,int SkipFrames,ProfileReport Report){
    /// <summary>測ったレベルの名前。レベルを記録していない古い結果は null。</summary>
    public string? Level{get;init;}
    /// <summary>起動時に読み込んだシーン。記録していない古い結果は null。</summary>
    public string[]? Scenes{get;init;}
    /// <summary>測るときに与えた入力。空なら操作なし。記録がなければ null。</summary>
    public string? Input{get;init;}
}

/// <summary>ゲームを動かして、どこに時間がかかり、どこが 1 本で動いているかを測る。</summary>
public static class Profiling{
    private const string ProfileVariable="CGE_PROFILE";
    private const string TicksVariable="CGE_AUTOMATION_TICKS";
    private const string WorkersVariable="CGE_WORKER_THREADS";

    public static Task<ProfileResult> Run(GameWorkspace Workspace,string Game,JsonElement Request,CancellationToken Token)=>
        Run(Workspace,Game,Request.Deserialize<ProfileRequest>(GameDevelopment.Json)??throw new InvalidDataException("測定の条件が必要です。"),Token);

    public static async Task<ProfileResult> Run(GameWorkspace Workspace,string Game,ProfileRequest Request,CancellationToken Token,Action<string>? Progress=null){
        if(Request.Frames is <20 or >600){throw new InvalidDataException("frames は 20～600 で指定してください。");}
        if(Request.Repeats is <1 or >5){throw new InvalidDataException("repeats は 1～5 で指定してください。");}
        if(Request.Workers is <1 or >1024){throw new InvalidDataException("workers は 1～1024 で指定してください。");}
        if(Request.TicksPerFrame is <1 or >8){throw new InvalidDataException("ticksPerFrame は 1～8 で指定してください。");}
        var Skip=Request.SkipFrames??Request.Frames/3;
        if(Skip<0||Skip>=Request.Frames){throw new InvalidDataException("skipFrames は frames より小さくしてください。");}
        //選んだレベルがないときは、ビルドの前に断る。
        var Level=ProfileLevels.Choose(Workspace,Game,Request.Level);
        // 最適化しない版では、計算の重さの割合が変わる。
        Progress?.Invoke("測るためのゲームを作っています（最適化したビルド。初回は数分かかります）…");
        var Build=await Workspace.BuildRelease(Game,Token);
        if(Build.ExitCode!=0){throw new InvalidOperationException(Build.Output);}
        var Folder=Directory.CreateDirectory(Path.Combine(ProfilesFolder(Workspace,Game),DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..6])).FullName;
        List<string> Many=[],One=[];
        for(var Repeat=1;Repeat<=Request.Repeats;Repeat++){
            foreach(var Single in Request.Compare?new[]{true,false}:[false]){
                //中止した後で、次のゲームを起動しない。
                Token.ThrowIfCancellationRequested();
                Progress?.Invoke($"作ったゲームを窓を出さずに動かして、{(Single?"計算を 1 本のスレッドにした場合":"計算を複数のスレッドに分けた場合")}を測っています（{Repeat}/{Request.Repeats} 回目）…");
                var Output=Path.Combine(Folder,$"{(Single?"single":"parallel")}-{Repeat}.json");
                Dictionary<string,string> Variables=new(){[ProfileVariable]=Output,[TicksVariable]=Request.TicksPerFrame.ToString(System.Globalization.CultureInfo.InvariantCulture)};
                foreach(var (Name,Value) in Level.Variables){Variables[Name]=Value;}
                if(Single){Variables[WorkersVariable]="1";}
                else if(Request.Workers is {} Workers){Variables[WorkersVariable]=Workers.ToString(System.Globalization.CultureInfo.InvariantCulture);}
                await Playtest.Run(Workspace,Game,Request.Frames,Request.Input,Request.CursorX,Request.CursorY,Request.Adapter,Release:true,Variables,Token);
                if(!File.Exists(Output)){throw new IOException("記録が書き出されませんでした。ゲームのエンジンの版が古いと、記録できません。");}
                (Single?One:Many).Add(Output);
            }
        }
        Progress?.Invoke("測った記録をまとめています…");
        var Report=ProfileAnalysis.Analyze([..Many.Select(LoadRecording)],[..One.Select(LoadRecording)],Skip);
        var Evidence=Path.Combine(Folder,"result.json");
        ProfileResult Result=new(ProfileText.Summary(Report),Evidence,[..Many],[..One],Skip,Report){Level=Level.Name,Scenes=Level.Scenes,Input=Request.Input};
        Result=Result with{Summary=ProfileText.Conditions(Result)+Result.Summary};
        await File.WriteAllTextAsync(Evidence,JsonSerializer.Serialize(new{Game,Request,Result},ReportJson),Token);
        await File.WriteAllTextAsync(Path.Combine(Folder,"result.txt"),ProfileText.Conditions(Result)+Environment.NewLine+ProfileText.Table(Report,SerialCount:30),Token);
        return Result;
    }

    private static string ProfilesFolder(GameWorkspace Workspace,string Game)=>Path.Combine(Workspace.GameDirectory(Game),".cge","profiles");

    /// <summary>いちばん新しい結果の場所。なければ null。</summary>
    public static string? Latest(GameWorkspace Workspace,string Game){
        var Folder=ProfilesFolder(Workspace,Game);
        if(!Directory.Exists(Folder)){return null;}
        // フォルダーの名前は日時で始まる。
        return Directory.GetDirectories(Folder).OrderDescending(StringComparer.Ordinal).Select(static Item=>Path.Combine(Item,"result.json")).FirstOrDefault(File.Exists);
    }

    /// <summary>ゲームの記録を読む。最後のフレームは、確認用の画面写真を保存する時間が入るので除く。</summary>
    public static ProfileRecording LoadRecording(string Path){
        var Recording=ProfileRecording.Load(Path);
        return Recording with{Frames=Recording.Frames[..^Math.Min(1,Recording.Frames.Length)]};
    }

    /// <summary>保存した結果を読む。フォルダーごと移した後でも、記録は結果の隣から探す。</summary>
    public static ProfileResult Load(string Evidence){
        using var Document=JsonDocument.Parse(File.ReadAllBytes(Evidence));
        var Result=Document.RootElement.GetProperty("result").Deserialize<ProfileResult>(ReportJson)??throw new InvalidDataException("測定の結果がありません。");
        var Folder=Path.GetDirectoryName(Path.GetFullPath(Evidence))!;
        //入力を結果に持たない古い記録は、一緒に保存した測定の条件から読む。レベルは記録がないので、空のままにする。
        if(Result.Input is null&&Document.RootElement.TryGetProperty("request",out var Asked)&&Asked.TryGetProperty("input",out var Given)){Result=Result with{Input=Given.GetString()};}
        string[] Beside(string[] Files)=>[..Files.Select(File=>Path.Combine(Folder,Path.GetFileName(File)))];
        return Result with{Evidence=Path.GetFullPath(Evidence),Recordings=Beside(Result.Recordings),SingleRecordings=Beside(Result.SingleRecordings)};
    }

    internal static readonly JsonSerializerOptions ReportJson=new(){
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Converters={new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase)}
    };
}
