namespace AIGameEngine.Authoring;

/// <summary>編集中の版を作る相手。</summary>
public enum LivePlatform {
    Windows,
    /// <summary>ブラウザー。一度だけ発行した土台に、ゲームの dll だけを差し替えて配る。</summary>
    Browser,
}

/// <summary>動かせるゲーム。<paramref name="Code"/> が null なら、<paramref name="AssemblyPath"/> の dll がそのまま今の版。</summary>
public sealed record GameVersion(string AssemblyPath,LiveAssembly? Code);

/// <summary>ゲームを作れなかった。<see cref="Output"/> に、コンパイラーかビルドの出力がある。</summary>
public sealed class GameBuildException(string Output):IOException("ビルドに失敗しました。理由はログにあります。") {
    public string Output{get;}=Output;
}

/// <summary>
/// 開いているゲームの、今の版を用意する。変わっていなければ何もせず、コードとシーンの変更はメモリの中で作り、
/// 素材や設定の変更だけ普通のビルドを行う。画面と実行が同じものを使うので、作るのは 1 回で済む。
/// </summary>
public sealed class LiveGame:IDisposable {
    /// <summary>使わないままこの時間がたったら、コンパイラーを終わらせてメモリを返す。次に要るときは起動し直す。</summary>
    public static readonly TimeSpan IdleLimit=TimeSpan.FromMinutes(10);
    private readonly GameWorkspace Workspace;
    private readonly string Tool;
    private readonly string Name;
    private readonly LivePlatform Platform;
    private readonly SemaphoreSlim Turn=new(1,1);
    private readonly Timer Idle;
    private readonly Lock Gate=new();
    private LiveCompiler? Compiler;
    private bool Ended;
    /// <summary>コンパイラーを動かした回数。試験で、要らないときに動かしていないことを確かめる。</summary>
    internal int Compilations{get;private set;}
    internal int? CompilerProcessId=>this.Compiler?.ProcessId;

    /// <param name="Tool">AIGameEngine.GameCompiler.dll の場所。</param>
    public LiveGame(string Tool,GameWorkspace Workspace,string Name,LivePlatform Platform=LivePlatform.Windows){
        (this.Tool,this.Workspace,this.Name,this.Platform)=(Tool,Workspace,Name,Platform);
        this.Idle=new Timer(_=>this.Rest(),null,Timeout.Infinite,Timeout.Infinite);
    }
    /// <summary>メモリの中で作った版を、普通のビルドと同じ検査にかけた結果。動かした後に、裏のスレッドから届く。</summary>
    public event Action<LiveCompilation>? Checked;
    /// <summary>部品の型の一覧が新しくなった。裏のスレッドから届く。</summary>
    public event Action? TypesChanged;
    /// <summary>普通のビルドを始める。長くかかるので、画面に知らせるために使う。</summary>
    public event Action? Building;

    /// <summary>作ってある dll。なければ null。</summary>
    private string? Built(){
        if(this.Platform==LivePlatform.Browser){return this.Workspace.BrowserLiveAssembly(this.Name);}
        try{return Playtest.AssemblyPath(this.Workspace,this.Name);}
        catch(FileNotFoundException){return null;}
    }
    /// <summary>
    /// 最後のビルドの dll。素材や設定がその後に変わっていなければ、少し古くても、これを出してから新しい版に替えられる。なければ null。
    /// </summary>
    public string? Shown()=>this.Freshness().Check(this.Built())==BuildNeed.Full?null:this.Built();

    private BuildFreshness Freshness()=>new(this.Workspace,this.Name,this.Platform);

    /// <summary>今の版を用意する。作れなければ <see cref="GameBuildException"/>。</summary>
    /// <param name="Unsaved">保存していない編集。ゲームのフォルダーからの相対の名前と、今の文字。</param>
    public async Task<GameVersion> Latest(IReadOnlyDictionary<string,string> Unsaved,CancellationToken Token){
        await this.Turn.WaitAsync(Token);
        try{
            var Edited=Unsaved.Where(Item=>!this.IsSaved(Item.Key,Item.Value)).ToDictionary();
            var Need=await Task.Run(()=>this.Freshness().Check(this.Built()),Token);
            if(Need==BuildNeed.Full){
                this.Building?.Invoke();
                // エンジンや SDK が替わることがあるので、今のコンパイラーは使い続けない。
                this.Rest();
                var Result=this.Platform==LivePlatform.Browser?await this.Workspace.PublishBrowserLive(this.Name,Token):await this.Workspace.Build(this.Name,Token);
                if(Result.ExitCode!=0){throw new GameBuildException(Result.Output);}
                Need=BuildNeed.None;
                this.TypesChanged?.Invoke();
            }
            var Path=this.Built()??throw new FileNotFoundException("ビルドしたゲームが見つかりません。");
            if(Need==BuildNeed.None&&Edited.Count==0){return new(Path,null);}
            this.Compilations++;
            var Clock=System.Diagnostics.Stopwatch.StartNew();
            var Made=await this.Start().Compile(Edited,Token);
            System.Diagnostics.Trace.WriteLine($"版を作った {Clock.ElapsedMilliseconds} ms（うちコンパイラー {Made.Took.TotalMilliseconds:0}）");
            return new(Path,Made.Built??throw new GameBuildException(Made.Output));
        }finally{
            this.Turn.Release();
            this.Wait();
        }
    }
    /// <summary>
    /// 次の編集がすぐ作れるように、裏でコンパイラーを温めておく。最初の 1 回は時間がかかるためである。
    /// 誤りがあっても、ここでは知らせない。
    /// </summary>
    public async Task Prepare(IReadOnlyDictionary<string,string> Unsaved,CancellationToken Token){
        await this.Turn.WaitAsync(Token);
        try{
            if(this.Built() is { } Path&&await Task.Run(()=>this.Freshness().Check(Path),Token)!=BuildNeed.Full){
                this.Compilations++;
                var Clock=System.Diagnostics.Stopwatch.StartNew();
                await this.Start().Compile(Unsaved,Token);
                System.Diagnostics.Trace.WriteLine($"先回りで作った {Clock.ElapsedMilliseconds} ms");
            }
        }finally{
            this.Turn.Release();
            this.Wait();
        }
    }
    private bool IsSaved(string Relative,string Text){
        var PathName=Path.Combine(this.Workspace.GameDirectory(this.Name),Relative);
        // 画面の文字は改行が 1 種類にそろっているので、改行の違いだけでは作り直さない。
        return File.Exists(PathName)&&File.ReadAllText(PathName).ReplaceLineEndings("\n")==Text.ReplaceLineEndings("\n");
    }
    private LiveCompiler Start(){
        lock(this.Gate){
            ObjectDisposedException.ThrowIf(this.Ended,this);
            if(this.Compiler is { } Active){return Active;}
            var Made=new LiveCompiler(this.Tool,this.Workspace,this.Name,this.Platform);
            Made.Checked+=Found=>this.Checked?.Invoke(Found);
            Made.TypesChanged+=()=>this.TypesChanged?.Invoke();
            return this.Compiler=Made;
        }
    }
    private void Wait(){
        lock(this.Gate){
            if(!this.Ended){this.Idle.Change(IdleLimit,Timeout.InfiniteTimeSpan);}
        }
    }
    private void Rest(){
        lock(this.Gate){
            this.Compiler?.Dispose();
            this.Compiler=null;
        }
    }
    public void Dispose(){
        lock(this.Gate){
            this.Ended=true;
            this.Idle.Dispose();
        }
        this.Rest();
    }
}
