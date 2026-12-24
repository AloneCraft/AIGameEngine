using System.Diagnostics;
using AIGameEngine.Authoring;

namespace AIGameEngine.Studio;

/// <summary>
/// 開いているゲームの、今の版を用意する。3D 画面と「実行」が同じ版を使う。
/// 書いている間に裏で作っておき、保存や「実行」のときに待たせないようにする。
/// </summary>
public sealed partial class StudioPage {
    /// <summary>書くのが止まってから、裏で作り始めるまでの時間。</summary>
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
            if(this.HasChanges&&this.Current?.Path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)==true){this.PrepareEdit();}
        };
    }
    private static string GameCompiler=>Path.Combine(AppContext.BaseDirectory,"game-compiler","AIGameEngine.GameCompiler.dll");
    private LiveGame LiveFor(string Name){
        if(this.Live is { } Active&&Active.Name==Name&&Active.Workspace==this.Workspace){return Active.Live;}
        this.CloseLive();
        var Made=new LiveGame(GameCompiler,this.Workspace,Name);
        this.Live=(Made,this.Workspace,Name);
        void OnLive(Action Then)=>this.DispatcherQueue.TryEnqueue(()=>{if(this.Live?.Live==Made){Then();}});
        Made.Building+=()=>OnLive(()=>{
            this.LiveBuilding=true;
            this.ShowViewNotice("素材か設定が変わったので、裏でビルドしています…");
        });
        Made.TypesChanged+=()=>OnLive(this.RefreshTypes);
        Made.Checked+=Found=>OnLive(()=>this.ShowCheck(Found));
        this.WatchCode(Name);
        this.WarmLater(Made);
        return Made;
    }
    private void CloseLive(){
        this.CodeWatcher?.Dispose();
        this.CodeWatcher=null;
        this.Live?.Live.Dispose();
        this.Live=null;
        this.CloseBrowserLive();
        this.DropPrepared();
    }
    private Task<GameVersion> LatestVersion(string Name,Dictionary<string,string> Unsaved,CancellationToken Token)=>this.LatestVersion(this.LiveFor(Name),Unsaved,Token);
    /// <summary>今の版を用意する。普通のビルドになることがあるので、ほかのビルドとは順番に行う。</summary>
    private async Task<GameVersion> LatestVersion(LiveGame Live,Dictionary<string,string> Unsaved,CancellationToken Token){
        await this.BuildTurn.WaitAsync(Token);
        try{return await Live.Latest(Unsaved,Token);}
        finally{
            this.LiveBuilding=false;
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
    private async void PrepareEdit(){
        var Edit=++this.CodeEdits;
        await this.Quietly(async()=>{
            await Task.Delay(TypingPause,this.Lifetime.Token);
            if(Edit!=this.CodeEdits||this.Game is not { } Name||this.Current is not { } Doc||!this.HasChanges){return;}
            var Edited=new Dictionary<string,string>{[Doc.Path]=this.Code.Text};
            await this.LiveFor(Name).Prepare(Edited,this.Lifetime.Token);
            if(Edit==this.CodeEdits&&this.SelectedTarget==("Browser",false)&&this.BrowserLive is { } Browser){await Browser.Prepare(Edited,this.Lifetime.Token);}
        });
    }
    /// <summary>先回りの準備は、できなくても困らない。理由は、本番のときに出る。</summary>
    private async Task Quietly(Func<Task> Work){
        try{await Work();}
        catch(Exception Error)when(Error is OperationCanceledException or ObjectDisposedException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception){
            Trace.WriteLine(Error.Message);
        }
    }

    /// <summary>Studio の中と外の、どちらで保存しても、3D 画面を合わせる。</summary>
    private void WatchCode(string Name){
        var Folder=this.Workspace.GameDirectory(Name);
        var Watcher=new FileSystemWatcher(Folder){IncludeSubdirectories=true,NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size};
        foreach(var Filter in new[]{"*.cs","*.csproj","*.props","*.targets"}){Watcher.Filters.Add(Filter);}
        var Waiting=0;
        void Changed(object Sender,FileSystemEventArgs Args){
            var Top=Path.GetRelativePath(Folder,Args.FullPath).Split('\\','/')[0];
            if(Top is "bin" or "obj"||Top.StartsWith('.')||Interlocked.Exchange(ref Waiting,1)==1){return;}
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
        Watcher.EnableRaisingEvents=true;
        this.CodeWatcher=Watcher;
    }
    private void CodeSaved(){
        if(this.ViewTarget==null){return;}
        // 前の失敗の理由が C# にあったかもしれないので、最初から試す。
        if(this.ViewStart==null){this.RestartGameView();}
        else{this.MatchVersion();}
    }
    private void RefreshTypes(){
        var InDetail=Contains(this.ComponentView,this.FocusedElement());
        this.ReadCatalog();
        this.RefreshDetail();
        if(InDetail){this.FocusDetail();}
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
    private void StartGame(GameVersion Version){
        this.PreparedCount++;
        if(this.Prepared?.Fits(Version)!=true){
            this.DropPrepared();
            this.StartPrepared(Version);
        }
        var Used=this.Prepared!;
        this.Prepared=null;
        this.WatchGame(Used.Run(Version),Used.Errors,this.PreparedWatch);
        this.WatchGraph(this.PreparedWatch);
        this.PrepareRun(Version);
    }
    /// <summary>ゲームが誤りで終わったら、理由をログに出す。</summary>
    private async void WatchGame(Process Child,Task<string> Errors,string Watched){
        await this.Quietly(async()=>{
            using(Child){
                await Child.WaitForExitAsync(this.Lifetime.Token);
                this.StopGraphWatch(Watched);
                if(Child.ExitCode==0){return;}
                this.Inspector.Text=await Errors;
                this.LogTab.IsChecked=true;
                this.ShowError(new IOException("ゲームが誤りで終わりました。理由は下部のログにあります。"));
            }
        });
    }
}
