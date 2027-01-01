using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring.Dcc;

public enum DccAuditState{
    Passed,
    NeedsCheck,
    NotMeasured
}

/// <param name="Category">何を調べたか。</param>
/// <param name="Message">測った値か、測れなかった理由。</param>
public sealed record DccAuditItem(string Category,DccAuditState State,string Message);

/// <summary>公開の前に、実際に測った物だけで出した結果。</summary>
public sealed record DccReleaseAuditReport(string Game,DateTime Time,IReadOnlyList<DccAuditItem> Items){
    public int Count(DccAuditState State)=>this.Items.Count(Item=>Item.State==State);

    /// <summary>全部を測り、全部が合格した時だけ true。</summary>
    public bool Ready=>this.Items.Count>0&&this.Items.All(static Item=>Item.State==DccAuditState.Passed);

    public string Summary{
        get{
            var Counts=$"合格 {this.Count(DccAuditState.Passed)}、要確認 {this.Count(DccAuditState.NeedsCheck)}、未測定 {this.Count(DccAuditState.NotMeasured)}";
            if(this.Ready){return $"調べた項目は全部合格です（{Counts}）。";}
            if(this.Count(DccAuditState.NeedsCheck)>0){return $"確かめる所があります（{Counts}）。";}
            return $"まだ測っていない項目があるため、公開できるとは言えません（{Counts}）。";
        }
    }
}

/// <summary>ゲームに残っている測定と試遊の記録、素材の中身から、公開の前の検査をする。見本の数値は使わない。ゲームは変えない。</summary>
public static class DccReleaseAudit{
    public const string Folder="Exports/Release";
    private const float SmallText=18f;
    private static readonly string[] OwnFolders=["bin","obj","Exports"];

    /// <param name="TargetFps">目標の速さ（1 秒の絵の枚数）。</param>
    /// <param name="GuideName">世界観の基準の名前。保存した基準が 1 つなら、空でよい。</param>
    public static DccReleaseAuditReport Run(GameWorkspace Workspace,string Game,int TargetFps=60,string GuideName=""){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(Game);
        if(TargetFps is <10 or >360){throw new ArgumentOutOfRangeException(nameof(TargetFps),"目標の速さは 10～360 で指定してください。");}
        var GameDirectory=Workspace.GameDirectory(Game);
        var Changed=LastChange(GameDirectory);
        return new(Game,DateTime.Now,[
            Try("速さ",()=>Speed(Workspace,Game,TargetFps,Changed)),
            Try("起動と描画",()=>Playing(GameDirectory,Changed)),
            new("難しさ",DccAuditState.NotMeasured,"遊んだ人が最後まで行ける割合を測る仕組みが、まだありません。人に遊んでもらって確かめてください。"),
            Try("素材の参照",()=>References(GameDirectory)),
            Try("世界観",()=>Style(GameDirectory,GuideName)),
            Try("音",()=>Sounds(GameDirectory)),
            Try("字の大きさ",()=>Letters(GameDirectory)),
        ]);
    }

    private static DccAuditItem Try(string Category,Func<(DccAuditState State,string Message)> Measure){
        try{
            var (State,Message)=Measure();
            return new(Category,State,Message);
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            return new(Category,DccAuditState.NotMeasured,"測った記録を読めませんでした。"+Error.Message);
        }
    }

    /// <summary>ゲームの中身（作った物と記録を除く）が最後に変わった時刻。</summary>
    private static DateTime LastChange(string GameDirectory){
        var Latest=DateTime.MinValue;
        void Look(string Folder,bool IsTop){
            foreach(var Item in Directory.EnumerateFiles(Folder)){
                var Time=File.GetLastWriteTimeUtc(Item);
                if(Time>Latest){Latest=Time;}
            }
            foreach(var Inner in Directory.EnumerateDirectories(Folder)){
                var Name=Path.GetFileName(Inner);
                if(Name.StartsWith('.')||IsTop&&OwnFolders.Contains(Name,StringComparer.OrdinalIgnoreCase)){continue;}
                Look(Inner,IsTop:false);
            }
        }
        Look(GameDirectory,IsTop:true);
        return Latest;
    }

    private static string When(string FullPath)=>File.GetLastWriteTime(FullPath).ToString("yyyy/MM/dd HH:mm",CultureInfo.InvariantCulture)+" の記録";

    private static (DccAuditState,string) Speed(GameWorkspace Workspace,string Game,int TargetFps,DateTime Changed){
        if(Profiling.Latest(Workspace,Game) is not {} Evidence){return (DccAuditState.NotMeasured,"まだ測っていません。「速さを測る」で測ってください。");}
        var Report=Profiling.Load(Evidence).Report;
        var Budget=1000.0/TargetFps;
        var Whole=Report.Milliseconds+Report.WaitMilliseconds;
        var Text=string.Create(CultureInfo.InvariantCulture,$"1 枚あたり CPU {Report.Milliseconds:0.0} ms、画面と GPU を待つ時間 {Report.WaitMilliseconds:0.0} ms（目標 {Budget:0.0} ms、{Report.Frames} 枚の平均、{When(Evidence)}）。");
        using(var Document=JsonDocument.Parse(File.ReadAllBytes(Evidence))){
            if(Document.RootElement.TryGetProperty("request",out var Request)&&Request.TryGetProperty("adapter",out var Adapter)&&Adapter.GetString()==Playtest.Warp){
                return (DccAuditState.NeedsCheck,Text+"GPU を使わない描画で測った記録です。本物の GPU で測り直してください。");
            }
        }
        if(Report.Milliseconds>Budget){return (DccAuditState.NeedsCheck,Text+"CPU の仕事だけで、目標の時間を越えています。");}
        // 画面の更新を待つ分、ちょうど目標と同じ時間になることがある
        if(Whole>Budget*1.05){return (DccAuditState.NeedsCheck,Text+"待つ時間を合わせると、目標の時間を越えています。GPU の仕事が重いか、画面の更新が目標より遅いかのどちらかです。");}
        if(File.GetLastWriteTimeUtc(Evidence)<Changed){return (DccAuditState.NeedsCheck,Text+"測った後にゲームが変わっています。測り直してください。");}
        return (DccAuditState.Passed,Text);
    }

    /// <summary>いちばん新しい試遊の記録。なければ null。</summary>
    internal static string? LatestPlaytest(string GameDirectory){
        var Folder=Path.Combine(GameDirectory,".cge","playtests");
        if(!Directory.Exists(Folder)){return null;}
        return Directory.EnumerateDirectories(Folder).Select(static Item=>Path.Combine(Item,"report.json")).Where(File.Exists).MaxBy(File.GetLastWriteTimeUtc);
    }

    private static (DccAuditState,string) Playing(string GameDirectory,DateTime Changed){
        if(LatestPlaytest(GameDirectory) is not {} PathName){return (DccAuditState.NotMeasured,"自動で動かした記録がありません。試遊（自動）か「速さを測る」で、ゲームを動かしてください。");}
        using var Document=JsonDocument.Parse(File.ReadAllBytes(PathName));
        var Report=Document.RootElement;
        var (Frames,Errors)=(Report.GetProperty("frames").GetInt32(),Report.GetProperty("d3d12Errors").GetInt32());
        var Text=$"{Report.GetProperty("surfaceWidth").GetInt32()}×{Report.GetProperty("surfaceHeight").GetInt32()} で {Frames} 枚を描き、描画の誤り {Errors}（{When(PathName)}）。";
        if(Frames<=0||Errors>0){return (DccAuditState.NeedsCheck,Text+"誤りを直してから公開してください。");}
        if(File.GetLastWriteTimeUtc(PathName)<Changed){return (DccAuditState.NeedsCheck,Text+"動かした後にゲームが変わっています。もう一度動かしてください。");}
        if(!Report.GetProperty("d3d12DebugLayerEnabled").GetBoolean()){return (DccAuditState.Passed,Text+"描画の細かい検査は、動いていない記録です。");}
        return (DccAuditState.Passed,Text);
    }

    private static (DccAuditState,string) References(string GameDirectory){
        var Report=DccAssetDependencyAnalyzer.Scan(GameDirectory);
        if(Report.BrokenReferences.Count>0){
            var First=Report.BrokenReferences[0];
            return (DccAuditState.NeedsCheck,$"見つからない素材を使っている所が {Report.BrokenReferences.Count} か所あります。例: {First.SourceRelativePath} の「{First.MissingRelativePath}」。");
        }
        if(Report.UnreadFiles.Count>0){return (DccAuditState.NotMeasured,$"読めないファイルが {Report.UnreadFiles.Count} 個あるため、全部は調べられていません。例: {Report.UnreadFiles[0]}。");}
        return (DccAuditState.Passed,$"素材 {Report.TotalAssets} 個と、使っている所 {Report.TotalEdges} か所を調べ、見つからない素材はありません。");
    }

    private static (DccAuditState,string) Style(string GameDirectory,string GuideName){
        var Saved=DccRecipeFiles.List(GameDirectory,DccStyleRecipe.Folder,DccStyleRecipe.Suffix);
        if(Saved.Count==0){return (DccAuditState.NotMeasured,"このゲームの世界観の基準がありません。世界観の画面で、絵から作って保存してください。");}
        var Chosen=Saved.Count==1&&GuideName.Length==0?Saved[0]:Saved.FirstOrDefault(Entry=>Entry.Name.Equals(GuideName,StringComparison.OrdinalIgnoreCase));
        if(Chosen==null){return (DccAuditState.NotMeasured,$"世界観の基準が {Saved.Count} 個あります。どれと比べるか選んでください: {string.Join("、",Saved.Select(static Entry=>Entry.Name))}。");}
        var Report=DccStyleSurvey.Scan(GameDirectory,DccStyleRecipe.ReadJson(File.ReadAllText(Chosen.FullPath)).Guide);
        if(Report.Count(DccStyleState.OutOfRange)>0){
            var First=Report.Items.First(static Item=>Item.State==DccStyleState.OutOfRange);
            return (DccAuditState.NeedsCheck,$"{Report.Summary}例: {First.RelativePath}（{First.Notes[0]}）");
        }
        if(Report.Items.Count==0||Report.Count(DccStyleState.NotMeasured)>0){return (DccAuditState.NotMeasured,Report.Summary);}
        return (DccAuditState.Passed,Report.Summary);
    }

    private static (DccAuditState,string) Sounds(string GameDirectory){
        var Files=DccAiCommandService.AssetsOf(GameDirectory,".wav",".ogg",".mp3");
        if(Files.Length==0){return (DccAuditState.NotMeasured,"音のファイルがありません。音を C# で作るゲームなら、遊んで確かめてください。");}
        List<string> Broken=[],Unread=[];
        var (Quiet,Loud)=(double.MaxValue,double.MinValue);
        foreach(var Item in Files){
            if(!Item.EndsWith(".wav",StringComparison.OrdinalIgnoreCase)){
                Unread.Add(Item);
                continue;
            }
            try{
                var (Channels,SampleRate)=DccTimelineAudio.ReadWav(Path.Combine(GameDirectory,Item));
                var Result=DccLoudness.Measure(Channels,SampleRate);
                if(Result.Lufs is {} Lufs){(Quiet,Loud)=(Math.Min(Quiet,Lufs),Math.Max(Loud,Lufs));}
                if(IsClipped(Channels)){Broken.Add(Item);}
            }catch(InvalidOperationException){
                Unread.Add(Item);
            }
        }
        var Text=$"WAV {Files.Length-Unread.Count} 個を測りました。";
        if(Loud>=Quiet){Text+=string.Create(CultureInfo.InvariantCulture,$"大きさは {Quiet:0.0}～{Loud:0.0} LUFS。");}
        if(Broken.Count>0){return (DccAuditState.NeedsCheck,Text+$"波の頭がつぶれて、割れて聞こえそうな音が {Broken.Count} 個あります。例: {Broken[0]}。");}
        if(Unread.Count>0){return (DccAuditState.NotMeasured,Text+$"測れない音が {Unread.Count} 個あります。例: {Unread[0]}。");}
        return (DccAuditState.Passed,Text+"割れている音はありません。");
    }

    /// <summary>上限の高さが 3 つ続けば、波の頭がつぶれている。</summary>
    private static bool IsClipped(float[][] Channels){
        foreach(var Samples in Channels){
            var Run=0;
            foreach(var Sample in Samples){
                Run=MathF.Abs(Sample)>=0.9999f?Run+1:0;
                if(Run>=3){return true;}
            }
        }
        return false;
    }

    private static (DccAuditState,string) Letters(string GameDirectory){
        var Sizes=new List<(string File,string Rule,float Size)>();
        var Themes=DccAiCommandService.AssetsOf(GameDirectory,".cgeuitheme");
        if(Themes.Length==0){return (DccAuditState.NotMeasured,"画面の見た目のファイル（.cgeuitheme）がありません。");}
        foreach(var Item in Themes){
            if(ReadNode(Path.Combine(GameDirectory,Item))?["rules"] is not JsonObject Rules){continue;}
            foreach(var (Name,Rule) in Rules){
                if((Rule as JsonObject)?["size"] is JsonValue Value&&Value.TryGetValue<float>(out var Size)){Sizes.Add((Item,Name,Size));}
            }
        }
        if(Sizes.Count==0){return (DccAuditState.NotMeasured,$"見た目のファイル（.cgeuitheme）は {Themes.Length} 個ありますが、字の大きさを決めていません。");}
        // ドット絵の画面では、字の大きさの 1 が、画面の何点にもなる
        var (Scales,HasUsual)=(new HashSet<float>(),false);
        var Scenes=Path.Combine(GameDirectory,"Scenes");
        foreach(var Item in Directory.Exists(Scenes)?Directory.EnumerateFiles(Scenes,"*.json",SearchOption.AllDirectories):[]){
            if(ReadNode(Item)?["root"] is not JsonObject Root){continue;}
            var Found=SceneEditing.Walk(Root).Select(static Entry=>SceneEditing.PartOf(Entry.Node,"AIGameEngine.Runtime.Windows.PixelScreen")).FirstOrDefault(static Part=>Part!=null);
            if(Found==null){HasUsual=true;}
            else{
                var Fit=Math.Min(1920f/((float?)Found["Width"]??256f),1080f/((float?)Found["Height"]??240f));
                Scales.Add(Fit>=1f?MathF.Floor(Fit):Fit);
            }
        }
        var Least=Sizes.MinBy(static Entry=>Entry.Size);
        var Example=string.Create(CultureInfo.InvariantCulture,$"いちばん小さい字は {Least.Size:0.#}（{Least.File} の「{Least.Rule}」）。");
        if(Scales.Count>1||Scales.Count==1&&HasUsual){return (DccAuditState.NotMeasured,Example+"ドット絵の画面とそうでない画面が混ざっていて、出る大きさが場面で変わるため、判定していません。");}
        var Shown=Least.Size*(Scales.Count==1?Scales.First():1f);
        Example+=string.Create(CultureInfo.InvariantCulture,$"1920×1080 の画面で、高さ {Shown:0.#} 点です。");
        if(Shown<SmallText){return (DccAuditState.NeedsCheck,Example+$"目安の {SmallText:0} 点より小さいので、離れて読めるか確かめてください。");}
        return (DccAuditState.Passed,Example);
    }

    private static JsonNode? ReadNode(string FullPath)=>JsonNode.Parse(File.ReadAllText(FullPath),documentOptions:new(){CommentHandling=JsonCommentHandling.Skip,AllowTrailingCommas=true});

    /// <summary>結果を、書き出し先のフォルダーに残す。</summary>
    /// <returns>書いたファイル。ゲームのフォルダーから見た場所。</returns>
    public static string Save(string GameDirectory,DccReleaseAuditReport Report,string? OutputFolder=null){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Report);
        var Items=new JsonArray();
        foreach(var Item in Report.Items){Items.Add((JsonNode)new JsonObject{["category"]=Item.Category,["state"]=Item.State.ToString(),["message"]=Item.Message});}
        var Data=new JsonObject{["game"]=Report.Game,["time"]=Report.Time.ToString("O",CultureInfo.InvariantCulture),["ready"]=Report.Ready,["summary"]=Report.Summary,["items"]=Items};
        var Relative=$"{OutputFolder??Folder}/監査_{Report.Time:yyyyMMdd_HHmmss}.json";
        var Full=Path.Combine(GameDirectory,Relative);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,Data.ToJsonString(new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping})+"\n",new UTF8Encoding(false));
        return Relative;
    }
}
