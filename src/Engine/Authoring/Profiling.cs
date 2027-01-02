using System.Text.Json;
using static AIGameEngine.Contracts.UiText;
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
        Run(Workspace,Game,Request.Deserialize<ProfileRequest>(GameDevelopment.Json)??throw new InvalidDataException(T("測定の条件が必要です。","Measurement conditions are required.","Se necesitan las condiciones de medición.","需要测量条件。","측정 조건이 필요합니다.")),Token);

    public static async Task<ProfileResult> Run(GameWorkspace Workspace,string Game,ProfileRequest Request,CancellationToken Token,Action<string>? Progress=null){
        if(Request.Frames is <20 or >600){throw new InvalidDataException(T("frames は 20～600 で指定してください。","Specify frames from 20 to 600.","Indique frames entre 20 y 600.","frames 请指定 20～600。","frames는 20~600으로 지정하세요."));}
        if(Request.Repeats is <1 or >5){throw new InvalidDataException(T("repeats は 1～5 で指定してください。","Specify repeats from 1 to 5.","Indique repeats entre 1 y 5.","repeats 请指定 1～5。","repeats는 1~5로 지정하세요."));}
        if(Request.Workers is <1 or >1024){throw new InvalidDataException(T("workers は 1～1024 で指定してください。","Specify workers from 1 to 1024.","Indique workers entre 1 y 1024.","workers 请指定 1～1024。","workers는 1~1024로 지정하세요."));}
        if(Request.TicksPerFrame is <1 or >8){throw new InvalidDataException(T("ticksPerFrame は 1～8 で指定してください。","Specify ticksPerFrame from 1 to 8.","Indique ticksPerFrame entre 1 y 8.","ticksPerFrame 请指定 1～8。","ticksPerFrame은 1~8로 지정하세요."));}
        var Skip=Request.SkipFrames??Request.Frames/3;
        if(Skip<0||Skip>=Request.Frames){throw new InvalidDataException(T("skipFrames は frames より小さくしてください。","skipFrames must be smaller than frames.","skipFrames debe ser menor que frames.","skipFrames 须小于 frames。","skipFrames는 frames보다 작아야 합니다."));}
        //選んだレベルがないときは、ビルドの前に断る。
        var Level=ProfileLevels.Choose(Workspace,Game,Request.Level);
        // 最適化しない版では、計算の重さの割合が変わる。
        Progress?.Invoke(T("測るためのゲームを作っています（最適化したビルド。初回は数分かかります）…","Building the game for measurement (optimized build; the first time takes a few minutes)…","Compilando el juego para medir (optimizado; la primera vez tarda unos minutos)…","正在构建用于测量的游戏（优化构建，首次需要几分钟）…","측정용 게임을 만드는 중(최적화 빌드, 처음에는 몇 분 걸림)…"));
        var Build=await Workspace.BuildRelease(Game,Token);
        if(Build.ExitCode!=0){throw new InvalidOperationException(Build.Output);}
        var Folder=Directory.CreateDirectory(Path.Combine(ProfilesFolder(Workspace,Game),DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..6])).FullName;
        List<string> Many=[],One=[];
        for(var Repeat=1;Repeat<=Request.Repeats;Repeat++){
            foreach(var Single in Request.Compare?new[]{true,false}:[false]){
                //中止した後で、次のゲームを起動しない。
                Token.ThrowIfCancellationRequested();
                Progress?.Invoke(T($"作ったゲームを窓を出さずに動かして、{(Single?T("計算を 1 本のスレッドにした場合","the case with computation on one thread","el caso con el cálculo en 1 hilo","单线程计算的情况","계산을 스레드 1개로 한 경우"):T("計算を複数のスレッドに分けた場合","the case with computation split across threads","el caso con el cálculo en varios hilos","多线程分担计算的情况","계산을 여러 스레드로 나눈 경우"))}を測っています（{Repeat}/{Request.Repeats} 回目）…",$"Running the built game without a window and measuring {(Single?T("計算を 1 本のスレッドにした場合","the case with computation on one thread","el caso con el cálculo en 1 hilo","单线程计算的情况","계산을 스레드 1개로 한 경우"):T("計算を複数のスレッドに分けた場合","the case with computation split across threads","el caso con el cálculo en varios hilos","多线程分担计算的情况","계산을 여러 스레드로 나눈 경우"))} (run {Repeat}/{Request.Repeats})…",$"Ejecutando el juego sin ventana y midiendo {(Single?T("計算を 1 本のスレッドにした場合","the case with computation on one thread","el caso con el cálculo en 1 hilo","单线程计算的情况","계산을 스레드 1개로 한 경우"):T("計算を複数のスレッドに分けた場合","the case with computation split across threads","el caso con el cálculo en varios hilos","多线程分担计算的情况","계산을 여러 스레드로 나눈 경우"))} (vez {Repeat}/{Request.Repeats})…",$"正在无窗口运行已构建的游戏并测量{(Single?T("計算を 1 本のスレッドにした場合","the case with computation on one thread","el caso con el cálculo en 1 hilo","单线程计算的情况","계산을 스레드 1개로 한 경우"):T("計算を複数のスレッドに分けた場合","the case with computation split across threads","el caso con el cálculo en varios hilos","多线程分担计算的情况","계산을 여러 스레드로 나눈 경우"))}（第 {Repeat}/{Request.Repeats} 次）…",$"만든 게임을 창 없이 실행해 {(Single?T("計算を 1 本のスレッドにした場合","the case with computation on one thread","el caso con el cálculo en 1 hilo","单线程计算的情况","계산을 스레드 1개로 한 경우"):T("計算を複数のスレッドに分けた場合","the case with computation split across threads","el caso con el cálculo en varios hilos","多线程分担计算的情况","계산을 여러 스레드로 나눈 경우"))}를 측정하는 중({Repeat}/{Request.Repeats}회)…"));
                var Output=Path.Combine(Folder,$"{(Single?"single":"parallel")}-{Repeat}.json");
                Dictionary<string,string> Variables=new(){[ProfileVariable]=Output,[TicksVariable]=Request.TicksPerFrame.ToString(System.Globalization.CultureInfo.InvariantCulture)};
                foreach(var (Name,Value) in Level.Variables){Variables[Name]=Value;}
                if(Single){Variables[WorkersVariable]="1";}
                else if(Request.Workers is {} Workers){Variables[WorkersVariable]=Workers.ToString(System.Globalization.CultureInfo.InvariantCulture);}
                await Playtest.Run(Workspace,Game,Request.Frames,Request.Input,Request.CursorX,Request.CursorY,Request.Adapter,Release:true,Variables,Token);
                if(!File.Exists(Output)){throw new IOException(T("記録が書き出されませんでした。ゲームのエンジンの版が古いと、記録できません。","No record was written. Games with an old engine version cannot record.","No se escribió el registro. Los juegos con un motor antiguo no pueden registrar.","未写出记录。游戏的引擎版本过旧时无法记录。","기록이 작성되지 않았습니다. 게임의 엔진 버전이 오래되면 기록할 수 없습니다."));}
                (Single?One:Many).Add(Output);
            }
        }
        Progress?.Invoke(T("測った記録をまとめています…","Summarizing the measured records…","Resumiendo los registros medidos…","正在汇总测量记录…","측정 기록을 정리하는 중…"));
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
        var Result=Document.RootElement.GetProperty("result").Deserialize<ProfileResult>(ReportJson)??throw new InvalidDataException(T("測定の結果がありません。","There are no measurement results.","No hay resultados de medición.","没有测量结果。","측정 결과가 없습니다."));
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
