using System.Diagnostics;
using AIGameEngine.Authoring;

namespace AIGameEngine.Studio;

/// <summary>
/// 開いているゲームの、今の版を用意する。3D 画面と「実行」が同じ版を使う。
/// 書いている間に裏で作っておき、保存や「実行」のときに待たせないようにする。
/// </summary>
public sealed partial class StudioPage {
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
    /// <summary>素材や設定が変わったので、普通のビルドをしている。</summary>
    private bool LiveBuilding;

    private static bool HasRoom{
        get{
            var Now=GC.GetGCMemoryInfo();
            // 一度も回収していない間は 0 になる。
            if(Now.TotalAvailableMemoryBytes==0){
                GC.Collect(0);
                Now=GC.GetGCMemoryInfo();
            }
            return Now.TotalAvailableMemoryBytes-Now.MemoryLoadBytes>RoomToPrepare;
        }
    }

    private void InitializeLive(){
        if(!OperatingSystem.IsWindows()){return;}
        this.Code.TextChanged+=(_,_)=>{
            if(this.HasChanges&&this.Current is { } Doc&&IsBuilt(Doc)){this.PrepareEdit();}
        };
    }
    private static string GameCompiler=>Path.Combine(AppContext.BaseDirectory,"game-compiler","AIGameEngine.GameCompiler.dll");
    private LiveGame LiveFor(string Name){
        if(this.Live is { } Active&&Active.Name==Name&&Active.Workspace==this.Workspace){return Active.Live;}
        this.CloseLive();
        var Made=new LiveGame(GameCompiler,this.Workspace,Name);
        this.Live=(Made,this.Workspace,Name);
        void OnLive(Action Then)=>this.DispatcherQueue.TryEnqueue(()=>{if(this.Live?.Live==Made){Then();}});
        Made.Building+=()=>{
            // 画面のスレッドから届いたら、その場で出す。後に回すと、すぐに失敗したときの理由を上書きする。
            if(this.DispatcherQueue.HasThreadAccess){this.ShowBuilding(Made);}else{OnLive(()=>this.ShowBuilding(Made));}
        };
        Made.TypesChanged+=()=>OnLive(this.RefreshTypes);
        Made.Checked+=Found=>OnLive(()=>this.ShowCheck(Found));
        this.WatchCode(Name);
        this.WarmLater(Made);
        return Made;
    }
    private void ShowBuilding(LiveGame From){
        if(this.Live?.Live!=From){return;}
        this.LiveBuilding=true;
        this.ShowViewState();
    }
    private void CloseLive(){
        // 待っている先回りの起動も、前のゲームのものなのでやめる。
        this.PreparedCount++;
        this.CodeWatcher?.Dispose();
        this.CodeWatcher=null;
        this.Live?.Live.Dispose();
        this.Live=null;
        this.CloseBrowserLive();
        this.DropPrepared();
    }
    private Task<GameVersion> LatestVersion(string Name,Dictionary<string,string> Unsaved,CancellationToken Token)=>this.LatestVersion(this.LiveFor(Name),Unsaved,Token,ToRun:false);
    /// <summary>今の版を用意する。普通のビルドになることがあるので、ほかのビルドとは順番に行う。</summary>
    private async Task<GameVersion> LatestVersion(LiveGame Live,Dictionary<string,string> Unsaved,CancellationToken Token,bool ToRun){
        await this.BuildTurn.WaitAsync(Token);
        try{return await Live.Latest(Unsaved,Token,ToRun);}
        finally{
            this.LiveBuilding=false;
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
            if(Edit!=this.CodeEdits||this.Game is not { } Name||!HasRoom){return;}
            var Edited=new Dictionary<string,string>();
            if(this.HasChanges&&this.Current is { } Doc&&IsBuilt(Doc)){Edited[Doc.Path]=this.Code.Text;}
            // 3D 画面もデスクトップ用の版を使うので、ブラウザーで動かすときも両方を作る。
            await this.LiveFor(Name).Prepare(Edited,this.Lifetime.Token);
            if(Edit==this.CodeEdits&&this.SelectedTarget==("Browser",false)&&this.BrowserLive is { } Browser){await Browser.Prepare(Edited,this.Lifetime.Token);}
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
    private void ShowCheck(LiveCompilation Found){
        // 書いている途中の古い結果は、違うノードに付くので使わない。
        if(!this.HasChanges){this.ShowGraphDiagnostics(Found.Diagnostics);}
        var Errors=Found.Diagnostics.Count(Item=>Item.Severity=="error");
        if(Errors==0||(this.HasChanges&&this.Current?.Path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)==true)){return;}
        this.Inspector.Text=WithErrorsFirst(Found.Output);
        this.Status.Text=$"動きますが、配布用のビルドでは誤りになる所が {Errors} 件あります。下部のログを確認してください。";
    }

    /// <summary>前の版の Studio が残した、もう使わない写しを片付ける。開いた直後の読み込みの邪魔をしない。</summary>
    private async void TidyLater(GameWorkspace In,string Name)=>await this.Quietly(async()=>{
        await Task.Delay(TimeSpan.FromSeconds(20),this.Lifetime.Token);
        if(this.Game!=Name){return;}
        var Freed=await Task.Run(()=>GameLeftovers.Remove(In,Name));
        if(Freed>0){Trace.WriteLine($"使わなくなった生成物を片付けた {Freed>>20} MB");}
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
        this.Prepared=PreparedGame.Start(ViewHost,Version.AssemblyPath,Info=>Info.Environment[BehaviorGraphWatchFile.Variable]=this.PreparedWatch);
    }
    private void DropPrepared(){
        this.Prepared?.Dispose();
        this.Prepared=null;
    }
    private async Task StartGame(string Name,GameVersion Version,CancellationToken Token){
        Token.ThrowIfCancellationRequested();
        this.PreparedCount++;
        if(this.Prepared?.Fits(Version)!=true){
            this.DropPrepared();
            this.StartPrepared(Version);
        }
        // 渡すのを待つ間に、次の用意が始まることがある。
        var (Used,Watched)=(this.Prepared!,this.PreparedWatch);
        this.Prepared=null;
        var Child=await Used.Run(Version);
        var Same=this.Game==Name;
        if(Same){this.WatchGraph(Watched);}
        this.WatchGame(Child,Used.Errors,Version,Watched);
        // 渡す間に、別のゲームへ切り替わった。その画面には、もう触らない。
        if(!Same){throw new OperationCanceledException(Token);}
        this.PrepareRun(Version);
    }
    /// <summary>ゲームが誤りで終わったら、理由をログに出す。</summary>
    private async void WatchGame(Process Child,Task<string> Errors,GameVersion Version,string Watched){
        await this.Quietly(async()=>{
            using(Child){
                await Child.WaitForExitAsync(this.Lifetime.Token);
                var Shown=this.GraphWatched==Watched;
                this.StopGraphWatch(Watched);
                if(Child.ExitCode==0){return;}
                if(Child.ExitCode==PreparedGame.NeverReady){
                    // 作ってある版に、終わらない処理がある。準備をせずに、渡した版だけを始める。
                    try{
                        var Again=NewWatchFile();
                        var Cold=PreparedGame.Start(ViewHost,Version.AssemblyPath,Info=>Info.Environment[BehaviorGraphWatchFile.Variable]=Again,Warm:false);
                        var Next=await Cold.Run(Version);
                        // 待つ間に別の実行を見張り始めていたら、そちらを続ける。
                        if(Shown&&this.GraphWatched==null){this.WatchGraph(Again);}
                        this.WatchGame(Next,Cold.Errors,Version,Again);
                    }catch(Exception Error)when(Error is IOException or InvalidOperationException or System.ComponentModel.Win32Exception){this.ShowError(Error);}
                    return;
                }
                this.Inspector.Text=await Errors;
                this.LogTab.IsChecked=true;
                this.ShowError(new IOException("ゲームが誤りで終わりました。理由は下部のログにあります。"));
            }
        });
    }
}
