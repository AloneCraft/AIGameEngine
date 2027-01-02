using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;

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
            var Counts=T($"合格 {this.Count(DccAuditState.Passed)}、要確認 {this.Count(DccAuditState.NeedsCheck)}、未測定 {this.Count(DccAuditState.NotMeasured)}",$"Passed {this.Count(DccAuditState.Passed)}, needs check {this.Count(DccAuditState.NeedsCheck)}, not measured {this.Count(DccAuditState.NotMeasured)}",$"Correctos {this.Count(DccAuditState.Passed)}, por revisar {this.Count(DccAuditState.NeedsCheck)}, sin medir {this.Count(DccAuditState.NotMeasured)}",$"合格 {this.Count(DccAuditState.Passed)}、需确认 {this.Count(DccAuditState.NeedsCheck)}、未测量 {this.Count(DccAuditState.NotMeasured)}",$"합격 {this.Count(DccAuditState.Passed)}, 확인 필요 {this.Count(DccAuditState.NeedsCheck)}, 미측정 {this.Count(DccAuditState.NotMeasured)}");
            if(this.Ready){return T($"調べた項目は全部合格です（{Counts}）。",$"All checked items passed ({Counts}).",$"Todos los puntos revisados son correctos ({Counts}).",$"检查过的项目全部合格（{Counts}）。",$"조사한 항목은 모두 합격입니다({Counts}).");}
            if(this.Count(DccAuditState.NeedsCheck)>0){return T($"確かめる所があります（{Counts}）。",$"There are things to check ({Counts}).",$"Hay puntos que revisar ({Counts}).",$"有需要确认之处（{Counts}）。",$"확인할 곳이 있습니다({Counts}).");}
            return T($"まだ測っていない項目があるため、公開できるとは言えません（{Counts}）。",$"Some items are not yet measured, so it cannot be called ready to publish ({Counts}).",$"Quedan puntos sin medir, así que no se puede dar por publicable ({Counts}).",$"还有未测量的项目，因此不能认定可以发布（{Counts}）。",$"아직 측정하지 않은 항목이 있어 공개할 수 있다고 할 수 없습니다({Counts}).");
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
        if(TargetFps is <10 or >360){throw new ArgumentOutOfRangeException(nameof(TargetFps),T("目標の速さは 10～360 で指定してください。","Specify a target speed from 10 to 360.","Indica una velocidad objetivo de 10 a 360.","目标速度请指定为 10～360。","목표 속도는 10～360으로 지정하세요."));}
        var GameDirectory=Workspace.GameDirectory(Game);
        var Changed=LastChange(GameDirectory);
        return new(Game,DateTime.Now,[
            Try(T("速さ","Speed","Velocidad","速度","속도"),()=>Speed(Workspace,Game,TargetFps,Changed)),
            Try(T("起動と描画","Startup and rendering","Arranque y renderizado","启动与渲染","시작과 렌더링"),()=>Playing(GameDirectory,Changed)),
            new(T("難しさ","Difficulty","Dificultad","难度","난이도"),DccAuditState.NotMeasured,T("遊んだ人が最後まで行ける割合を測る仕組みが、まだありません。人に遊んでもらって確かめてください。","There is no way yet to measure how many players can reach the end. Have people play and check.","Todavía no hay forma de medir cuántos jugadores llegan al final. Compruébalo haciendo que jueguen personas.","目前还没有测量玩家通关比例的机制。请找人试玩确认。","플레이한 사람이 끝까지 가는 비율을 측정하는 기능이 아직 없습니다. 사람에게 플레이하게 해서 확인하세요.")),
            Try(T("素材の参照","Asset references","Referencias de recursos","资源引用","에셋 참조"),()=>References(GameDirectory)),
            Try(T("世界観","World style","Estilo del mundo","世界观","세계관"),()=>Style(GameDirectory,GuideName)),
            Try(T("音","Sound","Sonido","声音","소리"),()=>Sounds(GameDirectory)),
            Try(T("字の大きさ","Text size","Tamaño de letra","字号","글자 크기"),()=>Letters(GameDirectory)),
        ]);
    }

    private static DccAuditItem Try(string Category,Func<(DccAuditState State,string Message)> Measure){
        try{
            var (State,Message)=Measure();
            return new(Category,State,Message);
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            return new(Category,DccAuditState.NotMeasured,T("測った記録を読めませんでした。","Could not read the measurement record. ","No se pudo leer el registro de medición. ","无法读取测量记录。","측정 기록을 읽지 못했습니다. ")+Error.Message);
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

    private static string When(string FullPath)=>File.GetLastWriteTime(FullPath).ToString("yyyy/MM/dd HH:mm",CultureInfo.InvariantCulture)+T(" の記録"," (record)"," (registro)"," 的记录"," 기록");

    private static (DccAuditState,string) Speed(GameWorkspace Workspace,string Game,int TargetFps,DateTime Changed){
        if(Profiling.Latest(Workspace,Game) is not {} Evidence){return (DccAuditState.NotMeasured,T("まだ測っていません。「速さを測る」で測ってください。","Not measured yet. Measure with “Measure speed”.","Aún sin medir. Mide con “Medir velocidad”.","尚未测量。请用“测量速度”进行测量。","아직 측정하지 않았습니다. '속도 측정'으로 측정하세요."));}
        var Report=Profiling.Load(Evidence).Report;
        var Budget=1000.0/TargetFps;
        var Whole=Report.Milliseconds+Report.WaitMilliseconds;
        var Text=T(string.Create(CultureInfo.InvariantCulture,$"1 枚あたり CPU {Report.Milliseconds:0.0} ms、画面と GPU を待つ時間 {Report.WaitMilliseconds:0.0} ms（目標 {Budget:0.0} ms、{Report.Frames} 枚の平均、{When(Evidence)}）。"),string.Create(CultureInfo.InvariantCulture,$"Per frame: CPU {Report.Milliseconds:0.0} ms, waiting for display and GPU {Report.WaitMilliseconds:0.0} ms (target {Budget:0.0} ms, average of {Report.Frames} frames, {When(Evidence)})."),string.Create(CultureInfo.InvariantCulture,$"Por fotograma: CPU {Report.Milliseconds:0.0} ms, espera de pantalla y GPU {Report.WaitMilliseconds:0.0} ms (objetivo {Budget:0.0} ms, media de {Report.Frames} fotogramas, {When(Evidence)})."),string.Create(CultureInfo.InvariantCulture,$"每帧 CPU {Report.Milliseconds:0.0} ms，等待画面和 GPU 的时间 {Report.WaitMilliseconds:0.0} ms（目标 {Budget:0.0} ms，{Report.Frames} 帧平均，{When(Evidence)}）。"),string.Create(CultureInfo.InvariantCulture,$"프레임당 CPU {Report.Milliseconds:0.0} ms, 화면과 GPU를 기다리는 시간 {Report.WaitMilliseconds:0.0} ms(목표 {Budget:0.0} ms, {Report.Frames}프레임 평균, {When(Evidence)})."));
        using(var Document=JsonDocument.Parse(File.ReadAllBytes(Evidence))){
            if(Document.RootElement.TryGetProperty("request",out var Request)&&Request.TryGetProperty("adapter",out var Adapter)&&Adapter.GetString()==Playtest.Warp){
                return (DccAuditState.NeedsCheck,Text+T("GPU を使わない描画で測った記録です。本物の GPU で測り直してください。","This record was measured with rendering that does not use the GPU. Measure again on a real GPU.","Este registro se midió sin usar la GPU. Vuelve a medir con una GPU real.","这是用不使用 GPU 的渲染测得的记录。请用真实 GPU 重新测量。","GPU를 쓰지 않는 렌더링으로 측정한 기록입니다. 실제 GPU로 다시 측정하세요."));
            }
        }
        if(Report.Milliseconds>Budget){return (DccAuditState.NeedsCheck,Text+T("CPU の仕事だけで、目標の時間を越えています。","CPU work alone exceeds the target time.","El trabajo de CPU por sí solo supera el tiempo objetivo.","仅 CPU 的工作就超过了目标时间。","CPU 작업만으로 목표 시간을 넘습니다."));}
        // 画面の更新を待つ分、ちょうど目標と同じ時間になることがある
        if(Whole>Budget*1.05){return (DccAuditState.NeedsCheck,Text+T("待つ時間を合わせると、目標の時間を越えています。GPU の仕事が重いか、画面の更新が目標より遅いかのどちらかです。","Including waiting time, it exceeds the target. Either the GPU work is heavy or the display refreshes slower than the target.","Con la espera incluida se supera el objetivo. O el trabajo de GPU es pesado o la pantalla se actualiza más despacio que el objetivo.","加上等待时间后超过了目标时间。要么 GPU 工作较重，要么画面刷新慢于目标。","대기 시간을 합치면 목표 시간을 넘습니다. GPU 작업이 무겁거나 화면 갱신이 목표보다 느린 것입니다."));}
        if(File.GetLastWriteTimeUtc(Evidence)<Changed){return (DccAuditState.NeedsCheck,Text+T("測った後にゲームが変わっています。測り直してください。","The game has changed since measuring. Measure again.","El juego cambió después de medir. Vuelve a medir.","测量后游戏已有变化。请重新测量。","측정한 뒤 게임이 바뀌었습니다. 다시 측정하세요."));}
        return (DccAuditState.Passed,Text);
    }

    /// <summary>いちばん新しい試遊の記録。なければ null。</summary>
    internal static string? LatestPlaytest(string GameDirectory){
        var Folder=Path.Combine(GameDirectory,".cge","playtests");
        if(!Directory.Exists(Folder)){return null;}
        return Directory.EnumerateDirectories(Folder).Select(static Item=>Path.Combine(Item,"report.json")).Where(File.Exists).MaxBy(File.GetLastWriteTimeUtc);
    }

    private static (DccAuditState,string) Playing(string GameDirectory,DateTime Changed){
        if(LatestPlaytest(GameDirectory) is not {} PathName){return (DccAuditState.NotMeasured,T("自動で動かした記録がありません。試遊（自動）か「速さを測る」で、ゲームを動かしてください。","There is no record of an automatic run. Run the game with an automatic playtest or “Measure speed”.","No hay registro de una ejecución automática. Ejecuta el juego con la prueba automática o “Medir velocidad”.","没有自动运行的记录。请用试玩（自动）或“测量速度”运行游戏。","자동으로 실행한 기록이 없습니다. 플레이 테스트(자동)나 '속도 측정'으로 게임을 실행하세요."));}
        using var Document=JsonDocument.Parse(File.ReadAllBytes(PathName));
        var Report=Document.RootElement;
        var (Frames,Errors)=(Report.GetProperty("frames").GetInt32(),Report.GetProperty("d3d12Errors").GetInt32());
        var Text=T($"{Report.GetProperty("surfaceWidth").GetInt32()}×{Report.GetProperty("surfaceHeight").GetInt32()} で {Frames} 枚を描き、描画の誤り {Errors}（{When(PathName)}）。",$"Rendered {Frames} frames at {Report.GetProperty("surfaceWidth").GetInt32()}×{Report.GetProperty("surfaceHeight").GetInt32()}, {Errors} rendering errors ({When(PathName)}).",$"Se renderizaron {Frames} fotogramas a {Report.GetProperty("surfaceWidth").GetInt32()}×{Report.GetProperty("surfaceHeight").GetInt32()}, errores de renderizado {Errors} ({When(PathName)}).",$"以 {Report.GetProperty("surfaceWidth").GetInt32()}×{Report.GetProperty("surfaceHeight").GetInt32()} 渲染了 {Frames} 帧，渲染错误 {Errors}（{When(PathName)}）。",$"{Report.GetProperty("surfaceWidth").GetInt32()}×{Report.GetProperty("surfaceHeight").GetInt32()}로 {Frames}프레임을 렌더링, 렌더링 오류 {Errors}({When(PathName)}).");
        if(Frames<=0||Errors>0){return (DccAuditState.NeedsCheck,Text+T("誤りを直してから公開してください。","Fix the errors before publishing.","Corrige los errores antes de publicar.","请修正错误后再发布。","오류를 고친 뒤 공개하세요."));}
        if(File.GetLastWriteTimeUtc(PathName)<Changed){return (DccAuditState.NeedsCheck,Text+T("動かした後にゲームが変わっています。もう一度動かしてください。","The game has changed since that run. Run it again.","El juego cambió después de ejecutarlo. Vuelve a ejecutarlo.","运行后游戏已有变化。请再运行一次。","실행한 뒤 게임이 바뀌었습니다. 다시 실행하세요."));}
        if(!Report.GetProperty("d3d12DebugLayerEnabled").GetBoolean()){return (DccAuditState.Passed,Text+T("描画の細かい検査は、動いていない記録です。","In this record, detailed rendering validation was not running.","En este registro no estaba activa la validación detallada del renderizado.","此记录未启用详细的渲染检查。","렌더링 정밀 검사가 동작하지 않은 기록입니다."));}
        return (DccAuditState.Passed,Text);
    }

    private static (DccAuditState,string) References(string GameDirectory){
        var Report=DccAssetDependencyAnalyzer.Scan(GameDirectory);
        if(Report.BrokenReferences.Count>0){
            var First=Report.BrokenReferences[0];
            return (DccAuditState.NeedsCheck,T($"見つからない素材を使っている所が {Report.BrokenReferences.Count} か所あります。例: {First.SourceRelativePath} の「{First.MissingRelativePath}」。",$"{Report.BrokenReferences.Count} places use missing assets. Example: “{First.MissingRelativePath}” in {First.SourceRelativePath}.",$"Hay {Report.BrokenReferences.Count} lugares que usan recursos no encontrados. Ejemplo: “{First.MissingRelativePath}” en {First.SourceRelativePath}.",$"有 {Report.BrokenReferences.Count} 处使用了找不到的资源。例: {First.SourceRelativePath} 的“{First.MissingRelativePath}”。",$"찾을 수 없는 에셋을 쓰는 곳이 {Report.BrokenReferences.Count}곳 있습니다. 예: {First.SourceRelativePath}의 '{First.MissingRelativePath}'."));
        }
        if(Report.UnreadFiles.Count>0){return (DccAuditState.NotMeasured,T($"読めないファイルが {Report.UnreadFiles.Count} 個あるため、全部は調べられていません。例: {Report.UnreadFiles[0]}。",$"{Report.UnreadFiles.Count} files cannot be read, so not everything was checked. Example: {Report.UnreadFiles[0]}.",$"Hay {Report.UnreadFiles.Count} archivos ilegibles, así que no se revisó todo. Ejemplo: {Report.UnreadFiles[0]}.",$"有 {Report.UnreadFiles.Count} 个文件无法读取，因此未能全部检查。例: {Report.UnreadFiles[0]}。",$"읽을 수 없는 파일이 {Report.UnreadFiles.Count}개 있어 전부 조사하지 못했습니다. 예: {Report.UnreadFiles[0]}."));}
        return (DccAuditState.Passed,T($"素材 {Report.TotalAssets} 個と、使っている所 {Report.TotalEdges} か所を調べ、見つからない素材はありません。",$"Checked {Report.TotalAssets} assets and {Report.TotalEdges} usages; no missing assets.",$"Se revisaron {Report.TotalAssets} recursos y {Report.TotalEdges} usos; no falta ningún recurso.",$"检查了 {Report.TotalAssets} 个资源和 {Report.TotalEdges} 处使用，没有找不到的资源。",$"에셋 {Report.TotalAssets}개와 사용처 {Report.TotalEdges}곳을 조사했고, 찾을 수 없는 에셋은 없습니다."));
    }

    private static (DccAuditState,string) Style(string GameDirectory,string GuideName){
        var Saved=DccRecipeFiles.List(GameDirectory,DccStyleRecipe.Folder,DccStyleRecipe.Suffix);
        if(Saved.Count==0){return (DccAuditState.NotMeasured,T("このゲームの世界観の基準がありません。世界観の画面で、絵から作って保存してください。","This game has no world style guide. Create one from pictures on the world style screen and save it.","Este juego no tiene guía de estilo del mundo. Créala a partir de imágenes en la pantalla de estilo y guárdala.","此游戏没有世界观基准。请在世界观界面中用图片制作并保存。","이 게임에는 세계관 기준이 없습니다. 세계관 화면에서 그림으로 만들어 저장하세요."));}
        var Chosen=Saved.Count==1&&GuideName.Length==0?Saved[0]:Saved.FirstOrDefault(Entry=>Entry.Name.Equals(GuideName,StringComparison.OrdinalIgnoreCase));
        if(Chosen==null){return (DccAuditState.NotMeasured,T($"世界観の基準が {Saved.Count} 個あります。どれと比べるか選んでください: {string.Join(T("、",", ",", ","、",", "),Saved.Select(static Entry=>Entry.Name))}。",$"There are {Saved.Count} world style guides. Choose which to compare with: {string.Join(T("、",", ",", ","、",", "),Saved.Select(static Entry=>Entry.Name))}.",$"Hay {Saved.Count} guías de estilo. Elige con cuál comparar: {string.Join(T("、",", ",", ","、",", "),Saved.Select(static Entry=>Entry.Name))}.",$"有 {Saved.Count} 个世界观基准。请选择与哪一个比较: {string.Join(T("、",", ",", ","、",", "),Saved.Select(static Entry=>Entry.Name))}。",$"세계관 기준이 {Saved.Count}개 있습니다. 비교할 것을 선택하세요: {string.Join(T("、",", ",", ","、",", "),Saved.Select(static Entry=>Entry.Name))}."));}
        var Report=DccStyleSurvey.Scan(GameDirectory,DccStyleRecipe.ReadJson(File.ReadAllText(Chosen.FullPath)).Guide);
        if(Report.Count(DccStyleState.OutOfRange)>0){
            var First=Report.Items.First(static Item=>Item.State==DccStyleState.OutOfRange);
            return (DccAuditState.NeedsCheck,T($"{Report.Summary}例: {First.RelativePath}（{First.Notes[0]}）",$"{Report.Summary} Example: {First.RelativePath} ({First.Notes[0]})",$"{Report.Summary} Ejemplo: {First.RelativePath} ({First.Notes[0]})",$"{Report.Summary}例: {First.RelativePath}（{First.Notes[0]}）",$"{Report.Summary} 예: {First.RelativePath}({First.Notes[0]})"));
        }
        if(Report.Items.Count==0||Report.Count(DccStyleState.NotMeasured)>0){return (DccAuditState.NotMeasured,Report.Summary);}
        return (DccAuditState.Passed,Report.Summary);
    }

    private static (DccAuditState,string) Sounds(string GameDirectory){
        var Files=DccAiCommandService.AssetsOf(GameDirectory,".wav",".ogg",".mp3");
        if(Files.Length==0){return (DccAuditState.NotMeasured,T("音のファイルがありません。音を C# で作るゲームなら、遊んで確かめてください。","There are no audio files. If the game makes sound in C#, check by playing.","No hay archivos de audio. Si el juego genera el sonido con C#, compruébalo jugando.","没有声音文件。如果是用 C# 生成声音的游戏，请通过试玩确认。","소리 파일이 없습니다. C#으로 소리를 만드는 게임이라면 플레이해서 확인하세요."));}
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
        var Text=T($"WAV {Files.Length-Unread.Count} 個を測りました。",$"Measured {Files.Length-Unread.Count} WAV files.",$"Se midieron {Files.Length-Unread.Count} archivos WAV.",$"测量了 {Files.Length-Unread.Count} 个 WAV。",$"WAV {Files.Length-Unread.Count}개를 측정했습니다.");
        if(Loud>=Quiet){Text+=T(string.Create(CultureInfo.InvariantCulture,$"大きさは {Quiet:0.0}～{Loud:0.0} LUFS。"),string.Create(CultureInfo.InvariantCulture,$"Loudness is {Quiet:0.0} to {Loud:0.0} LUFS."),string.Create(CultureInfo.InvariantCulture,$"El volumen va de {Quiet:0.0} a {Loud:0.0} LUFS."),string.Create(CultureInfo.InvariantCulture,$"响度为 {Quiet:0.0}～{Loud:0.0} LUFS。"),string.Create(CultureInfo.InvariantCulture,$"음량은 {Quiet:0.0}～{Loud:0.0} LUFS입니다."));}
        if(Broken.Count>0){return (DccAuditState.NeedsCheck,Text+T($"波の頭がつぶれて、割れて聞こえそうな音が {Broken.Count} 個あります。例: {Broken[0]}。",$" {Broken.Count} sounds are clipped and may sound distorted. Example: {Broken[0]}.",$" Hay {Broken.Count} sonidos saturados que pueden oírse distorsionados. Ejemplo: {Broken[0]}.",$"有 {Broken.Count} 个声音波峰削顶，听起来可能破音。例: {Broken[0]}。",$" 파형 끝이 잘려 깨져 들릴 수 있는 소리가 {Broken.Count}개 있습니다. 예: {Broken[0]}."));}
        if(Unread.Count>0){return (DccAuditState.NotMeasured,Text+T($"測れない音が {Unread.Count} 個あります。例: {Unread[0]}。",$" {Unread.Count} sounds could not be measured. Example: {Unread[0]}.",$" Hay {Unread.Count} sonidos que no se pueden medir. Ejemplo: {Unread[0]}.",$"有 {Unread.Count} 个声音无法测量。例: {Unread[0]}。",$" 측정할 수 없는 소리가 {Unread.Count}개 있습니다. 예: {Unread[0]}."));}
        return (DccAuditState.Passed,Text+T("割れている音はありません。"," No sound is clipped."," Ningún sonido está distorsionado.","没有破音的声音。"," 깨지는 소리는 없습니다."));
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
        if(Themes.Length==0){return (DccAuditState.NotMeasured,T("画面の見た目のファイル（.cgeuitheme）がありません。","There is no screen theme file (.cgeuitheme).","No hay ningún archivo de apariencia de pantalla (.cgeuitheme).","没有界面外观文件（.cgeuitheme）。","화면 모양 파일(.cgeuitheme)이 없습니다."));}
        foreach(var Item in Themes){
            if(ReadNode(Path.Combine(GameDirectory,Item))?["rules"] is not JsonObject Rules){continue;}
            foreach(var (Name,Rule) in Rules){
                if((Rule as JsonObject)?["size"] is JsonValue Value&&Value.TryGetValue<float>(out var Size)){Sizes.Add((Item,Name,Size));}
            }
        }
        if(Sizes.Count==0){return (DccAuditState.NotMeasured,T($"見た目のファイル（.cgeuitheme）は {Themes.Length} 個ありますが、字の大きさを決めていません。",$"There are {Themes.Length} theme files (.cgeuitheme), but none sets a text size.",$"Hay {Themes.Length} archivos de apariencia (.cgeuitheme), pero no definen el tamaño de letra.",$"外观文件（.cgeuitheme）有 {Themes.Length} 个，但未设定字号。",$"모양 파일(.cgeuitheme)은 {Themes.Length}개 있지만 글자 크기를 정하지 않았습니다."));}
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
        var Example=T(string.Create(CultureInfo.InvariantCulture,$"いちばん小さい字は {Least.Size:0.#}（{Least.File} の「{Least.Rule}」）。"),string.Create(CultureInfo.InvariantCulture,$"The smallest text is {Least.Size:0.#} (“{Least.Rule}” in {Least.File})."),string.Create(CultureInfo.InvariantCulture,$"La letra más pequeña es {Least.Size:0.#} (“{Least.Rule}” en {Least.File})."),string.Create(CultureInfo.InvariantCulture,$"最小的字号为 {Least.Size:0.#}（{Least.File} 的“{Least.Rule}”）。"),string.Create(CultureInfo.InvariantCulture,$"가장 작은 글자는 {Least.Size:0.#}입니다({Least.File}의 '{Least.Rule}')."));
        if(Scales.Count>1||Scales.Count==1&&HasUsual){return (DccAuditState.NotMeasured,Example+T("ドット絵の画面とそうでない画面が混ざっていて、出る大きさが場面で変わるため、判定していません。","Pixel art and other screens are mixed and the displayed size varies by scene, so no judgment was made.","Se mezclan pantallas de pixel art y otras y el tamaño mostrado varía según la escena, así que no se evaluó.","像素画界面与其他界面混用，显示大小随场景变化，因此未作判定。","도트 그림 화면과 그렇지 않은 화면이 섞여 있어 표시 크기가 장면마다 달라지므로 판정하지 않았습니다."));}
        var Shown=Least.Size*(Scales.Count==1?Scales.First():1f);
        Example+=T(string.Create(CultureInfo.InvariantCulture,$"1920×1080 の画面で、高さ {Shown:0.#} 点です。"),string.Create(CultureInfo.InvariantCulture,$"On a 1920×1080 screen it is {Shown:0.#} points high."),string.Create(CultureInfo.InvariantCulture,$"En una pantalla de 1920×1080 mide {Shown:0.#} puntos de alto."),string.Create(CultureInfo.InvariantCulture,$"在 1920×1080 的画面上高 {Shown:0.#} 点。"),string.Create(CultureInfo.InvariantCulture,$"1920×1080 화면에서 높이 {Shown:0.#}점입니다."));
        if(Shown<SmallText){return (DccAuditState.NeedsCheck,Example+T($"目安の {SmallText:0} 点より小さいので、離れて読めるか確かめてください。",$"It is smaller than the guideline of {SmallText:0} points, so check it is readable from a distance.",$"Es menor que la referencia de {SmallText:0} puntos, así que comprueba que se lea a distancia.",$"小于参考值 {SmallText:0} 点，请确认远处能否看清。",$"기준 {SmallText:0}점보다 작으니 떨어져서 읽을 수 있는지 확인하세요."));}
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
        var Relative=$"{OutputFolder??Folder}/{T("監査","audit","auditoria","审查","감사")}_{Report.Time:yyyyMMdd_HHmmss}.json";
        var Full=Path.Combine(GameDirectory,Relative);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,Data.ToJsonString(new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping})+"\n",new UTF8Encoding(false));
        return Relative;
    }
}
