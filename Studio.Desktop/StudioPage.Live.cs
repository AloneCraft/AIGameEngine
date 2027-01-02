using System.Diagnostics;
using AIGameEngine.Authoring;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 開いているゲームの、今の版を用意する。3D 画面と「実行」が同じ版を使う。
/// 書いている間に裏で作っておき、保存や「実行」のときに待たせないようにする。
/// </summary>
public sealed partial class StudioPage{
    /// <summary>コードかシーンを変えるのが止まってから、裏で作り始めるまでの時間。</summary>
    private static readonly TimeSpan TypingPause=TimeSpan.FromMilliseconds(800);
    /// <summary>「実行」用のプロセスを、使わないまま残しておく時間。</summary>
    private static readonly TimeSpan PreparedLife=TimeSpan.FromMinutes(5);
    /// <summary>空いているメモリがこれより少ない PC では、先回りの準備をしない。</summary>
    private const long RoomToPrepare=6L<<30;
    private (LiveGame Live,GameWorkspace Workspace,string Name)? Live;
    private FileSystemWatcher? CodeWatcher;
    private int CodeEdits;
    private PreparedGame? Prepared;
    /// <summary>用意したゲームが、動いているノードを書くファイル。</summary>
    private string PreparedWatch="";
    private int PreparedCount;
    /// <summary>始めたゲームの数。後から終わったゲームが、最後に始めたものかを見分ける。</summary>
    private int RunCount;
    /// <summary>素材や設定が変わったので、普通のビルドをしている。</summary>
    private bool LiveBuilding;
    private GameWorkspace? ObservedBuildWorkspace;
    private readonly object BuildLogSync=new();
    private readonly Queue<string> BuildLogLines=new();
    private const int MaxBuildLogLines=400;
    private readonly Stopwatch BuildClock=new();
    private string BuildSummary="";
    private long BuildUiTick;
    private bool BuildUiPending;

    private static bool HasRoom{
        get{
            var Now=GC.GetGCMemoryInfo();
            // 初回 GC 前は TotalAvailableMemoryBytes が 0 になるため、強制 GC は走らせず実行可として扱う。
            if(Now.TotalAvailableMemoryBytes==0){
                return true;
            }
            return Now.TotalAvailableMemoryBytes-Now.MemoryLoadBytes>RoomToPrepare;
        }
    }

    private void InitializeLive(){
        if(!OperatingSystem.IsWindows()){return;}
        this.Code.TextChanged+=(_,_)=>{
            if(this.HasChanges&&this.Current is {} Doc&&IsBuilt(Doc)){this.PrepareEdit();}
        };
        this.ObserveBuildWorkspace();
    }
    private void ObserveBuildWorkspace(){
        if(this.ObservedBuildWorkspace==this.Workspace){return;}
        if(this.ObservedBuildWorkspace!=null){this.ObservedBuildWorkspace.BuildLine-=this.OnWorkspaceBuildLine;}
        this.ObservedBuildWorkspace=this.Workspace;
        this.Workspace.BuildLine+=this.OnWorkspaceBuildLine;
    }
    private void OnWorkspaceBuildLine(string Line){
        var Summary=SummarizeBuildLine(Line);
        var ShouldQueue=false;
        lock(this.BuildLogSync){
            if(this.BuildLogLines.Count>=MaxBuildLogLines){this.BuildLogLines.Dequeue();}
            this.BuildLogLines.Enqueue(Line);
            if(Summary!=null){this.BuildSummary=Summary;}
            var Now=Stopwatch.GetTimestamp();
            if(!this.BuildUiPending&&Stopwatch.GetElapsedTime(this.BuildUiTick,Now).TotalMilliseconds>=180){
                this.BuildUiPending=true;
                this.BuildUiTick=Now;
                ShouldQueue=true;
            }
        }
        if(ShouldQueue){this.DispatcherQueue.TryEnqueue(this.FlushBuildProgress);}
    }
    private void FlushBuildProgress()=>this.FlushBuildProgress(ForceLog:false);
    private void FlushBuildProgress(bool ForceLog){
        string Text;
        string Notice;
        bool Building;
        lock(this.BuildLogSync){
            this.BuildUiPending=false;
            Building=this.LiveBuilding;
            Text=string.Join('\n',this.BuildLogLines);
            Notice=this.CurrentBuildNoticeUnlocked();
        }
        if(this.Inspector!=null&&(Building||ForceLog)){
            this.Inspector.Text=Text;
            this.Inspector.SelectionStart=Text.Length;
        }
        if(Building){
            this.Status.Text=Notice;
            this.ShowViewState();
        }
    }
    private string CurrentBuildNotice(){
        lock(this.BuildLogSync){return this.CurrentBuildNoticeUnlocked();}
    }
    private string CurrentBuildNoticeUnlocked(){
        var Elapsed=this.BuildClock.IsRunning?$" ({(int)this.BuildClock.Elapsed.TotalSeconds}s)":"";
        if(this.BuildSummary.Length>0){return T($"裏ビルド中{Elapsed} · {this.BuildSummary}（クリックで詳細）",$"Background build{Elapsed} · {this.BuildSummary} (click for details)",$"Compilando en segundo plano{Elapsed} · {this.BuildSummary} (clic para detalles)",$"后台构建中{Elapsed} · {this.BuildSummary}（点击查看详情）",$"백그라운드 빌드 중{Elapsed} · {this.BuildSummary}(클릭하면 상세)");}
        return T($"裏ビルド中{Elapsed} · 準備しています…（クリックで詳細）",$"Background build{Elapsed} · preparing… (click for details)",$"Compilando en segundo plano{Elapsed} · preparando… (clic para detalles)",$"后台构建中{Elapsed} · 准备中…（点击查看详情）",$"백그라운드 빌드 중{Elapsed} · 준비 중…(클릭하면 상세)");
    }
    private static string? SummarizeBuildLine(string Line){
        var Trimmed=Line.Trim();
        if(Trimmed.Length==0){return null;}
        if(Trimmed.Contains(": error ",StringComparison.OrdinalIgnoreCase)){
            var At=Trimmed.IndexOf(": error ",StringComparison.OrdinalIgnoreCase);
            return T("エラー: ","Error: ","Error: ","错误: ","오류: ")+Trimmed[(At+8)..].Trim();
        }
        if(Trimmed.Contains("material programs:",StringComparison.OrdinalIgnoreCase)){return T("マテリアル: ","Material: ","Material: ","材质: ","머티리얼: ")+Trimmed;}
        if(Trimmed.Contains(".cgeshaderartifact",StringComparison.OrdinalIgnoreCase)){
            var Name=Path.GetFileName(Trimmed.Split(' ',StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(P=>P.Contains(".cgeshaderartifact",StringComparison.OrdinalIgnoreCase))??Trimmed);
            return T("シェーダー: ","Shader: ","Shader: ","着色器: ","셰이더: ")+Name;
        }
        if(Trimmed.Contains(".cgefracture",StringComparison.OrdinalIgnoreCase)){return T("破壊ベイク: ","Fracture bake: ","Bake de fractura: ","破坏烘焙: ","파괴 베이크: ")+Path.GetFileName(Trimmed);}
        if(Trimmed.Contains(".cgenav",StringComparison.OrdinalIgnoreCase)){return T("経路ベイク: ","Nav bake: ","Bake de rutas: ","路径烘焙: ","경로 베이크: ")+Path.GetFileName(Trimmed);}
        var GlbAt=Trimmed.IndexOf(".glb",StringComparison.OrdinalIgnoreCase);
        if(GlbAt>0){
            var Start=Trimmed.LastIndexOfAny(['/','\\',' '],GlbAt)+1;
            return T("モデル取り込み: ","Model import: ","Importación de modelo: ","模型导入: ","모델 가져오기: ")+Trimmed[Start..(GlbAt+4)];
        }
        if(Trimmed.Contains(" -> ",StringComparison.Ordinal)&&Trimmed.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)){
            return T("コンパイル完了: ","Compiled: ","Compilado: ","编译完成: ","컴파일 완료: ")+Path.GetFileName(Trimmed);
        }
        if(Trimmed.Contains("復元対象",StringComparison.Ordinal)||Trimmed.Contains("Restored",StringComparison.OrdinalIgnoreCase)){
            return T("パッケージを復元中…","Restoring packages…","Restaurando paquetes…","正在还原包…","패키지 복원 중…");
        }
        return null;
    }
    private static string GameCompiler=>Path.Combine(AppContext.BaseDirectory,"Studio.Desktop.dll");
    private LiveGame LiveFor(string Name){
        if(this.Live is {} Active&&Active.Name==Name&&Active.Workspace==this.Workspace){return Active.Live;}
        this.CloseLive();
        var Made=new LiveGame(GameCompiler,this.Workspace,Name);
        this.Live=(Made,this.Workspace,Name);
        void OnLive(Action Then)=>this.DispatcherQueue.TryEnqueue(()=>{if(this.Live?.Live==Made){Then();}});
        Made.Building+=()=>{
            // 画面のスレッドから届いたら、その場で出す。後に回すと、すぐに失敗したときの理由を上書きする。
            if(this.DispatcherQueue.HasThreadAccess){this.ShowBuilding(Made);}else{OnLive(()=>this.ShowBuilding(Made));}
        };
        Made.TypesChanged+=()=>OnLive(this.RefreshTypes);
        Made.Checked+=Found=>OnLive(()=>this.ShowCheck(Found,LogSource.Check));
        this.WatchCode(Name);
        this.WarmLater(Made);
        return Made;
    }
    private void ShowBuilding(LiveGame From){
        if(this.Live?.Live!=From){return;}
        this.ObserveBuildWorkspace();
        lock(this.BuildLogSync){
            this.BuildLogLines.Clear();
            this.BuildSummary="";
            this.BuildUiTick=0;
            this.BuildUiPending=false;
            this.BuildClock.Restart();
        }
        this.LiveBuilding=true;
        // 3D 画面が見えていなくても、「実行」が長くかかる理由と工程を伝える。
        this.Status.Text=this.CurrentBuildNotice();
        this.ShowViewState();
    }
    /// <summary>ほかの道具でビルドした後にも行うので、理由を 1 つに決めつけない。</summary>
    private static string BuildingNotice=>T("裏でビルドしています。初めてのときと、素材や設定が変わったときに行います…","Building in the background. This happens the first time and when assets or settings change…","Compilando en segundo plano. Ocurre la primera vez y al cambiar recursos o ajustes…","正在后台构建。首次以及素材或设置变化时进行…","백그라운드에서 빌드 중입니다. 처음이거나 에셋·설정이 바뀌면 합니다…");
    private void CloseLive(){
        // 待っている先回りの起動も、前のゲームのものなのでやめる。
        this.PreparedCount++;
        this.CodeWatcher?.Dispose();
        this.CodeWatcher=null;
        this.Live?.Live.Dispose();
        this.Live=null;
        this.CloseBrowserLive();
        this.DropPrepared();
        this.DetachLiveSync();
        // 前のゲームの誤りを、次のゲームのものに見せない。
        this.ForgetLogProblem();
    }
    private Task<GameVersion> LatestVersion(string Name,Dictionary<string,string> Unsaved,CancellationToken Token)=>this.LatestVersion(this.LiveFor(Name),Unsaved,Token,ToRun:false);
    /// <summary>動かす版を用意する。すぐ作れるなら、3D 画面のための仕事が終わるのを待たない。</summary>
    private async Task<GameVersion> LatestToRun(LiveGame Live,CancellationToken Token)=>await Live.Soon(new Dictionary<string,string>(),Token)??await this.LatestVersion(Live,[],Token,ToRun:true);
    /// <summary>今の版を用意する。普通のビルドになることがあるので、ほかのビルドとは順番に行う。</summary>
    private async Task<GameVersion> LatestVersion(LiveGame Live,Dictionary<string,string> Unsaved,CancellationToken Token,bool ToRun){
        await this.BuildTurn.WaitAsync(Token);
        var Succeeded=false;
        try{
            var Result=await Live.Latest(Unsaved,Token,ToRun);
            Succeeded=true;
            return Result;
        }finally{
            var WasBuilding=this.LiveBuilding;
            this.LiveBuilding=false;
            TimeSpan Elapsed;
            lock(this.BuildLogSync){
                this.BuildClock.Stop();
                Elapsed=this.BuildClock.Elapsed;
            }
            this.FlushBuildProgress(ForceLog:WasBuilding);
            if(WasBuilding&&this.Status.Text.StartsWith(T("裏ビルド中","Background build","Compilando en segundo plano","后台构建中","백그라운드 빌드 중"),StringComparison.Ordinal)){
                this.Status.Text=Succeeded
                    ?T($"裏ビルド完了 ({(int)Elapsed.TotalSeconds}s)",$"Background build done ({(int)Elapsed.TotalSeconds}s)",$"Compilación en segundo plano lista ({(int)Elapsed.TotalSeconds}s)",$"后台构建完成 ({(int)Elapsed.TotalSeconds}s)",$"백그라운드 빌드 완료 ({(int)Elapsed.TotalSeconds}s)")
                    :T("ビルドに失敗しました。下部のログを確認してください。","Build failed. Check the log below.","Error de compilación. Revise el registro inferior.","构建失败。请查看下方日志。","빌드에 실패했습니다. 아래 로그를 확인하세요.");
            }
            this.ShowViewState();
            this.BuildTurn.Release();
        }
    }

    // ---- 先回りの準備 ----

    /// <summary>最初のコンパイルは時間がかかるので、3D 画面が出て落ち着いた頃に済ませておく。</summary>
    private async void WarmLater(LiveGame For){
        await this.Quietly(async()=>{
            await Task.Delay(TimeSpan.FromSeconds(4),this.Lifetime.Token);
            if(this.Live?.Live==For&&HasRoom){await For.Prepare(new Dictionary<string,string>(),this.Lifetime.Token);}
        });
    }
    /// <summary>中身がゲームの dll に入るファイル。</summary>
    private static bool IsBuilt(Document Doc)=>Doc.Path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)||IsScenePath(Doc.Path);
    /// <summary>次の「実行」を待たせないように、保存していない編集も入れて作っておく。</summary>
    private async void PrepareEdit(){
        var Edit=++this.CodeEdits;
        await this.Quietly(async()=>{
            await Task.Delay(TypingPause,this.Lifetime.Token);
            if(Edit!=this.CodeEdits||this.Game is not {} Name||!HasRoom){return;}
            var Edited=new Dictionary<string,string>();
            if(this.HasChanges&&this.Current is {} Doc&&IsBuilt(Doc)){Edited[Doc.Path]=this.Code.Text;}
            // 次に動かす版を先に作る。3D 画面もデスクトップ用の版を使うので、ブラウザーで動かすときも両方を作る。
            if(this.SelectedTarget==("Browser",false)&&this.BrowserLive is {} Browser){await Browser.Prepare(Edited,this.Lifetime.Token);}
            if(Edit==this.CodeEdits){await this.LiveFor(Name).Prepare(Edited,this.Lifetime.Token);}
        });
    }
    /// <summary>先回りの準備は、できなくても困らない。理由は、本番のときに出る。</summary>
    private async Task Quietly(Func<Task> Work){
        try{await Work();}
        catch(OperationCanceledException){
            // 画面を閉じたか、要らなくなった。
        }catch(Exception Error)when(Error is ObjectDisposedException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception){
            Trace.WriteLine(Error.Message);
        }
    }

    /// <summary>Studio の中と外の、どちらで保存しても、3D 画面を合わせる。</summary>
    private void WatchCode(string Name){
        var Folder=this.Workspace.GameDirectory(Name);
        var Watcher=new FileSystemWatcher(Folder){IncludeSubdirectories=true,InternalBufferSize=64*1024,NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size};
        foreach(var Filter in new[]{"*.cs","*.csproj","*.props","*.targets"}){Watcher.Filters.Add(Filter);}
        var Waiting=0;
        void Changed(object Sender,FileSystemEventArgs Args){
            var Top=Path.GetRelativePath(Folder,Args.FullPath).Split('\\','/')[0];
            if(Top is not ("bin" or "obj")&&!Top.StartsWith('.')){Tell();}
        }
        void Tell(){
            if(Interlocked.Exchange(ref Waiting,1)==1){return;}
            this.DispatcherQueue.TryEnqueue(async()=>{
                await Task.Delay(150);
                Volatile.Write(ref Waiting,0);
                if(this.CodeWatcher==Watcher){this.CodeSaved();}
            });
        }
        Watcher.Changed+=Changed;
        Watcher.Created+=Changed;
        Watcher.Deleted+=Changed;
        Watcher.Renamed+=(Sender,Args)=>Changed(Sender,Args);
        // 一度に多くのファイルが変わり、どれが変わったか分からなくなった。
        Watcher.Error+=(_,_)=>Tell();
        Watcher.EnableRaisingEvents=true;
        this.CodeWatcher=Watcher;
    }
    private void CodeSaved(){
        this.RefreshGameView();
        this.PrepareEdit();
    }
    private void RefreshTypes(){
        this.ReadCatalog();
        this.RefreshDetailInPlace();
    }
    private void RefreshDetailInPlace(){
        var InDetail=Contains(this.ComponentView,this.FocusedElement());
        this.RefreshDetail();
        if(InDetail&&!this.DetailWaiting){this.FocusDetail();}
    }
    /// <summary>動かした後に届く、普通のビルドと同じ検査の結果。書いている途中のものは出さない。</summary>
    private void ShowCheck(LiveCompilation Found,LogSource From){
        // 書いている途中の古い結果は、違うノードに付くので使わない。
        if(!this.HasChanges){this.ShowGraphDiagnostics(Found.Diagnostics);}
        var Errors=Found.Diagnostics.Count(Item=>Item.Severity=="error");
        if(Errors==0){this.SolveLogProblem(From);}
        if(Errors==0||(this.HasChanges&&this.Current?.Path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)==true)){return;}
        this.ShowLogProblem(WithErrorsFirst(Found.Output),From);
        var Where=T("配布用のビルド","release build","la compilación de distribución","发布构建","배포용 빌드");
        if(From==LogSource.BrowserCheck){Where=T("ブラウザーへ配布するビルド","browser build","la compilación para navegador","浏览器发布构建","브라우저 배포용 빌드");}
        this.Status.Text=T($"動きますが、{Where}では誤りになる所が {Errors} 件あります。下部のログを確認してください。",$"It runs, but {Errors} places would be errors in the {Where}. Check the log below.",$"Funciona, pero hay {Errors} errores en {Where}. Revise el registro inferior.",$"可以运行，但在{Where}中有 {Errors} 处会出错。请查看下方日志。",$"동작하지만 {Where}에서는 오류가 되는 곳이 {Errors}건 있습니다. 아래 로그를 확인하세요.");
    }

    /// <summary>前の版の Studio が残した、もう使わない写しを片付ける。開いた直後の読み込みの邪魔をしない。</summary>
    private async void TidyLater(GameWorkspace In,string Name)=>await this.Quietly(async()=>{
        await Task.Delay(TimeSpan.FromSeconds(20),this.Lifetime.Token);
        if(this.Game!=Name){return;}
        var Freed=await Task.Run(()=>GameLeftovers.Remove(In,Name));
        if(Freed>0){Trace.WriteLine(T($"使わなくなった生成物を片付けた {Freed>>20} MB",$"Cleaned up unused build outputs {Freed>>20} MB",$"Archivos generados sin usar eliminados {Freed>>20} MB",$"已清理不再使用的生成物 {Freed>>20} MB",$"사용하지 않는 생성물을 정리함 {Freed>>20} MB"));}
    });

    // ---- 「実行」用のプロセス ----

    private void PrepareRun(GameVersion Version){
        if(this.SelectedTarget.Platform!="Windows"||!HasRoom){return;}
        var Count=++this.PreparedCount;
        _=this.Quietly(async()=>{
            if(this.Prepared?.Fits(Version)!=true){
                this.DropPrepared();
                // 3D 画面の始まりを遅くしない。
                await Task.Delay(TimeSpan.FromSeconds(3),this.Lifetime.Token);
                if(Count!=this.PreparedCount||!File.Exists(Version.AssemblyPath)){return;}
                this.StartPrepared(Version);
            }
            await Task.Delay(PreparedLife,this.Lifetime.Token);
            if(Count==this.PreparedCount){this.DropPrepared();}
        });
    }
    private void StartPrepared(GameVersion Version){
        this.PreparedWatch=NewWatchFile();
        var Sync=this.CreatePreparedLiveSync();
        this.Prepared=PreparedGame.Start(ViewHost,Version.AssemblyPath,Info=>{
            Info.Environment[BehaviorGraphWatchFile.Variable]=this.PreparedWatch;
            Info.Environment[AIGameEngine.Runtime.Windows.LiveSyncProtocol.PipeVariable]=Sync.PipeName;
        });
    }
    private void DropPrepared(){
        this.Prepared?.Dispose();
        this.Prepared=null;
        this.DropPreparedLiveSync();
    }
    private async Task StartGame(LiveGame Live,string Name,GameVersion Version,CancellationToken Token){
        Token.ThrowIfCancellationRequested();
        this.PreparedCount++;
        if(this.Prepared?.Fits(Version)!=true){
            this.DropPrepared();
            this.StartPrepared(Version);
        }
        // 渡すのを待つ間に、次の用意が始まることがある。
        var (Used,Watched,Sync)=(this.Prepared!,this.PreparedWatch,this.PreparedLiveSync);
        this.Prepared=null;
        this.PreparedLiveSync=null;
        var Child=await Used.Run(Version);
        var Same=this.Game==Name;
        var Started=new StartedGame(Live,Name,++this.RunCount);
        this.RunningGame=Child;
        this.RunningGameNumber=Started.Number;
        this.BeginPlayModeRevert();
        this.AttachLiveSync(Sync);
        this.ShowRunButton(true);
        if(Same){this.WatchGraph(Watched);}
        this.WatchGame(Started,Child,Used.Errors,Version,Watched,Warm:true);
        // 渡す間に、別のゲームへ切り替わった。その画面には、もう触らない。
        if(!Same){throw new OperationCanceledException(Token);}
        this.PrepareRun(Version);
        // 急いで作った版は、検査も型の一覧も済んでいない。3D 画面を使っていなくても、続けて行う。
        if(Version.Code!=null){_=this.Quietly(()=>Live.Prepare(new Dictionary<string,string>(),this.Lifetime.Token));}
    }
    private sealed record StartedGame(LiveGame Live,string Name,int Number);
    /// <summary>ゲームが誤りで終わったら、理由をログに出す。</summary>
    /// <param name="Warm">準備の描画をするプロセスで始めた。</param>
    private async void WatchGame(StartedGame Game,Process Child,Task<string> Errors,GameVersion Version,string Watched,bool Warm){
        await this.Quietly(async()=>{
            using(Child){
                await Child.WaitForExitAsync(this.Lifetime.Token);
                var Shown=this.GraphWatched==Watched;
                this.StopGraphWatch(Watched);
                var WasActive=this.RunningGameNumber==Game.Number&&ReferenceEquals(this.RunningGame,Child);
                if(WasActive){
                    this.RunningGame=null;
                    this.DetachLiveSync();
                    this.ShowRunButton(false);
                }
                if(Child.ExitCode==0){
                    if(WasActive&&this.EndPlayModeAndRevert()){
                        this.Status.Text=T("ゲームを停止し、実行中の変更を取り消しました","Stopped the game and reverted changes made while running","Juego detenido; cambios de la ejecución descartados","已停止游戏，撤销了运行中的更改","게임을 멈추고 실행 중 변경을 취소했습니다");
                    }
                    // 動いている間に書いた注意は、ブラウザーと同じように、ログに載せるだけにする。
                    if(Game.Number==this.RunCount&&this.Game==Game.Name&&!this.ShowsLogProblem&&await Errors is {Length:>0} Notes){this.Inspector.Text=Notes;}
                    return;
                }
                // 同じ番号を、ゲームが自分で返すこともある。始め直しは、その理由がありうるときだけにする。
                var NeedsWhole=Child.ExitCode==PreparedGame.NeedsWhole&&Version.Code?.Delta!=null;
                if(NeedsWhole||(Child.ExitCode==PreparedGame.NeverReady&&Warm)){
                    Trace.WriteLine(T($"渡したゲームを始められなかったので、始め直す（番号 {Child.ExitCode}）",$"The delivered game could not start; starting again (code {Child.ExitCode})",$"El juego entregado no pudo arrancar; se reinicia (código {Child.ExitCode})",$"交付的游戏无法启动，重新启动（代码 {Child.ExitCode}）",$"전달한 게임을 시작하지 못해 다시 시작합니다(코드 {Child.ExitCode})"));
                    // 別のゲームを開いた後なら、もう始めない。
                    if(this.Live?.Live!=Game.Live){return;}
                    // 作ってある版に、終わらない処理がある。準備をせずに、渡した版だけを始める。
                    try{
                        // 違いだけの版を当てられなかった。全体を作った版に替える。
                        if(NeedsWhole){
                            Trace.WriteLine(await Errors);
                            Version=await this.LatestVersion(Game.Live,[],this.Lifetime.Token,ToRun:true);
                            if(this.Live?.Live!=Game.Live){return;}
                        }
                        var Again=NewWatchFile();
                        var NextSync=new LiveSyncServer();
                        var Cold=PreparedGame.Start(ViewHost,Version.AssemblyPath,Info=>{
                            Info.Environment[BehaviorGraphWatchFile.Variable]=Again;
                            Info.Environment[AIGameEngine.Runtime.Windows.LiveSyncProtocol.PipeVariable]=NextSync.PipeName;
                        },Warm:false);
                        var Next=await Cold.Run(Version);
                        this.RunningGame=Next;
                        this.RunningGameNumber=Game.Number;
                        this.AttachLiveSync(NextSync);
                        this.ShowRunButton(true);
                        // 待つ間に別の実行を見張り始めていたら、そちらを続ける。
                        if(Shown&&this.GraphWatched==null){this.WatchGraph(Again);}
                        this.WatchGame(Game,Next,Cold.Errors,Version,Again,Warm:false);
                    }catch(Exception)when(this.Live?.Live!=Game.Live){
                        // 待つ間に閉じたゲームの失敗を、今の画面に出さない。
                    }catch(GameBuildException Error){
                        this.ShowBuildErrors(Error.Output);
                    }catch(Exception Error)when(Error is IOException or InvalidOperationException or System.ComponentModel.Win32Exception){this.ShowError(Error);}
                    return;
                }
                if(WasActive){this.EndPlayModeAndRevert();}
                if(Game.Number!=this.RunCount||this.Game!=Game.Name){
                    // 直した後の今の版が止まったように見せない。
                    this.Status.Text=T($"前に始めた「{Game.Name}」が誤りで終わりました。",$"The previously started “{Game.Name}” ended with an error.",$"«{Game.Name}», iniciado antes, terminó con error.",$"之前启动的“{Game.Name}”出错结束。",$"앞서 시작한 ‘{Game.Name}’이(가) 오류로 끝났습니다.");
                    return;
                }
                this.Inspector.Text=await Errors;
                this.Docks.Show(LogPane);
                this.ShowError(new IOException(T("ゲームが誤りで終わりました。理由は下部のログにあります。","The game ended with an error. See the log below.","El juego terminó con error. Vea el registro inferior.","游戏出错结束。原因见下方日志。","게임이 오류로 끝났습니다. 이유는 아래 로그에 있습니다.")));
            }
        });
    }
}
