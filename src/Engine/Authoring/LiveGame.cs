using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring;

/// <summary>編集中の版を作る相手。</summary>
public enum LivePlatform{
    Windows,
    /// <summary>ブラウザー。一度だけ発行した土台に、ゲームの dll だけを差し替えて配る。</summary>
    Browser,
}

/// <summary>動かせるゲーム。<paramref name="Code"/> が null なら、<paramref name="AssemblyPath"/> の dll がそのまま今の版。</summary>
public sealed record GameVersion(string AssemblyPath,LiveAssembly? Code){
    /// <summary>
    /// ゲームの隣にある、すべての dll の時刻と大きさ。普通のビルドでどれかが替わると変わる。
    /// エンジンの dll だけが替わることもあるので、ゲームの dll だけを見て「同じ」としない。
    /// </summary>
    public string BuiltStamp()=>string.Join('\n',new DirectoryInfo(Path.GetDirectoryName(this.AssemblyPath)!).EnumerateFiles("*.dll")
        .OrderBy(File=>File.Name,StringComparer.Ordinal).Select(File=>$"{File.Name} {File.Length} {File.LastWriteTimeUtc.Ticks}"));
}

/// <summary>ゲームを作れなかった。<see cref="Output"/> に、コンパイラーかビルドの出力がある。</summary>
public sealed class GameBuildException(string Output):IOException(T("ビルドに失敗しました。理由はログにあります。","The build failed. See the log for the reason.","La compilación falló. El motivo está en el registro.","构建失败。原因见日志。","빌드에 실패했습니다. 이유는 로그에 있습니다.")){
    public string Output{get;}=Output;
}

/// <summary>
/// 開いているゲームの、今の版を用意する。変わっていなければ何もせず、コードとシーンの変更はメモリの中で作り、
/// 素材や設定の変更だけ普通のビルドを行う。画面と実行が同じものを使うので、作るのは 1 回で済む。
/// </summary>
public sealed class LiveGame:IDisposable{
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
    /// <summary>始めた普通のビルドの数。</summary>
    private int Builds;
    /// <summary>最後の普通のビルドが失敗したときの出力と、終わった時刻。成功したら null。</summary>
    private (string Output,DateTime At)? Failure;
    /// <summary>コンパイラーを動かした回数。試験で、要らないときに動かしていないことを確かめる。</summary>
    internal int Compilations{get;private set;}
    internal int? CompilerProcessId=>this.Compiler?.ProcessId;

    /// <param name="Tool">AIGameEngine.GameCompiler.dll の場所。</param>
    public LiveGame(string Tool,GameWorkspace Workspace,string Name,LivePlatform Platform=LivePlatform.Windows){
        (this.Tool,this.Workspace,this.Name,this.Platform)=(Tool,Workspace,Name,Platform);
        this.Idle=new Timer(_=>this.RestIfIdle(),null,Timeout.Infinite,Timeout.Infinite);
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
    /// 最後のビルドの dll。素材・シェーダー・エンジンがその後に変わっていても、まずはキャッシュ済み表示をすぐに出し、
    /// 裏ビルド完了後に最新版へ差し替える（UE/Unity と同じ段階表示）。読めなければビュー側が閉じて最新ビルドを待つ。
    /// </summary>
    public string? Shown()=>this.Built() is {} Path&&File.Exists(Path)?Path:null;

    private BuildFreshness Freshness()=>new(this.Workspace,this.Name,this.Platform);

    /// <summary>今の版を用意する。作れなければ <see cref="GameBuildException"/>。</summary>
    /// <param name="Unsaved">保存していない編集。ゲームのフォルダーからの相対の名前と、今の文字。</param>
    /// <param name="ToRun">ゲームを動かす。経路の地図など、シーンから普通のビルドが作るデータも新しくする。</param>
    public async Task<GameVersion> Latest(IReadOnlyDictionary<string,string> Unsaved,CancellationToken Token,bool ToRun=false){
        // 裏の準備は長くかかることがある。何も作らなくてよいなら、終わるのを待たない。
        // 途中のビルドは「作りかけ」の印を残すので、ここで終わったものとは見なさない。
        if(await Task.Run(()=>this.Unchanged(Unsaved,ToRun),Token) is {} Same){return Same;}
        var AskedAt=DateTime.UtcNow;
        lock(this.Gate){this.Compiler?.Hurry();}
        await this.Turn.WaitAsync(Token);
        try{
            var Edited=this.Edits(Unsaved);
            var Need=await Task.Run(()=>this.Freshness().Check(this.Built()),Token);
            var (Bakes,Scenes)=ToRun&&Need!=BuildNeed.Full?await Task.Run(this.Freshness().CheckBakes,Token):([],"");
            // ブラウザー版はデータを dll に埋め込むので、土台から作り直す。
            if(Bakes.Length>0&&this.Platform==LivePlatform.Browser){(Need,Bakes)=(BuildNeed.Full,[]);}
            if(Need==BuildNeed.Full){
                // 同じ入力のビルドが失敗したばかりなら、結果を分け合う。「実行」を押し直したときは、ファイルのほかの原因が直ったかもしれないので、作り直す。
                if(this.Failure is {} Known&&(!ToRun||AskedAt<Known.At)&&await Task.Run(this.Freshness().IsAsBegun,Token)){throw new GameBuildException(Known.Output);}
                await this.BuildFully(Token);
                return await this.Compile(BuildNeed.None,Edited,Token);
            }
            try{return await this.BakeAndCompile(Need,Edited,Bakes,Scenes,Token);}
            catch(CompilerSettingsException Error){
                // 消えたパッケージなどは、普通のビルドが戻す。戻せなければ、その理由が普通のビルドの出力に出る。
                System.Diagnostics.Trace.WriteLine(Error.Message);
                await this.BuildFully(Token);
                return await this.Compile(BuildNeed.None,Edited,Token);
            }
        }finally{
            this.Turn.Release();
            this.Wait();
        }
    }
    /// <summary>
    /// 動かすための今の版を、すぐに用意できるなら返す。裏の準備や 3D 画面のための仕事が途中でも、終わるのを待たない。
    /// 普通のビルドやデータの作り直しが要るときは null。そのときは <see cref="Latest"/> を使う。
    /// </summary>
    public async Task<GameVersion?> Soon(IReadOnlyDictionary<string,string> Unsaved,CancellationToken Token){
        if(await Task.Run(()=>this.Unchanged(Unsaved,ToRun:true),Token) is {} Same){return Same;}
        // ブラウザーのページは、dll を丸ごと受け取る。
        if(this.Platform==LivePlatform.Browser){return null;}
        var Before=Volatile.Read(ref this.Builds);
        LiveCompiler? Active;
        lock(this.Gate){Active=this.Compiler;}
        if(Active==null||this.Built() is not {} Path){return null;}
        if(await Task.Run(()=>this.Freshness().Check(Path)==BuildNeed.Full||this.Freshness().CheckBakes().Bakes.Length>0,Token)){return null;}
        Active.Hurry();
        LiveCompilation? Made;
        // 使わない時間が続くと、コンパイラーは閉じられる。
        try{Made=await Active.CompileQuick(this.Edits(Unsaved),Token);}
        catch(Exception Error)when(!Token.IsCancellationRequested&&Error is ObjectDisposedException or OperationCanceledException){return null;}
        finally{this.Wait();}
        // 途中で普通のビルドが始まったら、隣に置く dll や素材が替わるので、終わってから作る。
        if(Made==null||Before!=Volatile.Read(ref this.Builds)){return null;}
        this.Compilations++;
        System.Diagnostics.Trace.WriteLine(T($"すぐ動かす版を作った {Made.Took.TotalMilliseconds:0} ms、違いだけ {Made.Built?.Delta!=null}",$"Built a quick-run version {Made.Took.TotalMilliseconds:0} ms, delta only {Made.Built?.Delta!=null}",$"Versión de ejecución rápida creada {Made.Took.TotalMilliseconds:0} ms, solo diferencias {Made.Built?.Delta!=null}",$"已生成快速运行版本 {Made.Took.TotalMilliseconds:0} ms，仅差异 {Made.Built?.Delta!=null}",$"바로 실행용 버전을 만들었습니다 {Made.Took.TotalMilliseconds:0} ms, 차이만 {Made.Built?.Delta!=null}"));
        return new(Path,Made.Built??throw new GameBuildException(Made.Output));
    }
    /// <summary>普通のビルドを行う。失敗したら <see cref="GameBuildException"/>。</summary>
    private async Task BuildFully(CancellationToken Token){
        this.Building?.Invoke();
        // コンパイラーは閉じない。引数はビルドの後に取り直し、エンジンや SDK が替わっていれば、コンパイラーが自分で状態を作り直す。
        Interlocked.Increment(ref this.Builds);
        var Result=this.Platform==LivePlatform.Browser?await this.Workspace.PublishBrowserLive(this.Name,Token):await this.Workspace.Build(this.Name,Token);
        if(Result.ExitCode!=0){
            this.Failure=(Result.Output,DateTime.UtcNow);
            throw new GameBuildException(Result.Output);
        }
        this.Failure=null;
        // 型の一覧も、普通のビルドが書いた。
        if(this.Platform==LivePlatform.Windows&&File.Exists(this.TypesMark)){File.Delete(this.TypesMark);}
        this.TypesChanged?.Invoke();
    }
    private async Task<GameVersion> BakeAndCompile(BuildNeed Need,Dictionary<string,string> Edited,int[] Bakes,string Scenes,CancellationToken Token){
        if(Bakes.Length==0){return await this.Compile(Need,Edited,Token);}
        // コンパイルと並べて進める。どちらかに失敗したら、もう片方も止める。
        using var Both=CancellationTokenSource.CreateLinkedTokenSource(Token);
        var Baking=this.Workspace.Bake(this.Name,Bakes,Scenes,Both.Token);
        try{
            var Made=await this.Compile(Need,Edited,Token);
            if(await Baking is {ExitCode:not 0} Bad){throw new GameBuildException(Bad.Output);}
            return Made;
        }finally{
            Both.Cancel();
            // 途中のプロセスが終わるまで、次のビルドを始めない。
            await Baking.ContinueWith(static Ended=>Ended.Exception,CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
        }
    }
    private Dictionary<string,string> Edits(IReadOnlyDictionary<string,string> Unsaved)=>Unsaved.Where(Item=>!this.IsSaved(Item.Key,Item.Value)).ToDictionary();
    private GameVersion? Unchanged(IReadOnlyDictionary<string,string> Unsaved,bool ToRun){
        if(this.Built() is not {} Path||this.Edits(Unsaved).Count>0||this.Freshness().Check(Path)!=BuildNeed.None||(ToRun&&this.Freshness().CheckBakes().Bakes.Length>0)){return null;}
        this.RestoreTypes();
        return new(Path,null);
    }
    private async Task<GameVersion> Compile(BuildNeed Need,Dictionary<string,string> Edited,CancellationToken Token){
        var Path=this.Built()??throw new FileNotFoundException(T("ビルドしたゲームが見つかりません。","The built game was not found.","No se encontró el juego compilado.","找不到已构建的游戏。","빌드한 게임을 찾을 수 없습니다."));
        if(Need==BuildNeed.None&&Edited.Count==0){
            this.RestoreTypes();
            return new(Path,null);
        }
        this.Compilations++;
        var Clock=System.Diagnostics.Stopwatch.StartNew();
        var Made=await this.Start().Compile(Edited,Token);
        System.Diagnostics.Trace.WriteLine(T($"版を作った {Clock.ElapsedMilliseconds} ms（うちコンパイラー {Made.Took.TotalMilliseconds:0}）",$"Built a version {Clock.ElapsedMilliseconds} ms (compiler {Made.Took.TotalMilliseconds:0})",$"Versión creada {Clock.ElapsedMilliseconds} ms (compilador {Made.Took.TotalMilliseconds:0})",$"已生成版本 {Clock.ElapsedMilliseconds} ms（其中编译器 {Made.Took.TotalMilliseconds:0}）",$"버전을 만들었습니다 {Clock.ElapsedMilliseconds} ms(그중 컴파일러 {Made.Took.TotalMilliseconds:0})"));
        return new(Path,Made.Built??throw new GameBuildException(Made.Output));
    }
    /// <summary>
    /// 次の編集がすぐ作れるように、裏でコンパイラーを温めておく。最初の 1 回は時間がかかるためである。
    /// 誤りがあっても、ここでは知らせない。
    /// </summary>
    public async Task Prepare(IReadOnlyDictionary<string,string> Unsaved,CancellationToken Token){
        await this.Turn.WaitAsync(Token);
        try{
            if(this.Built() is {} Path&&await Task.Run(()=>this.Freshness().Check(Path),Token)!=BuildNeed.Full){
                this.Compilations++;
                var Clock=System.Diagnostics.Stopwatch.StartNew();
                var Made=await this.Start().Compile(Unsaved,Token,Ahead:true);
                System.Diagnostics.Trace.WriteLine(T($"先回りで作った {Clock.ElapsedMilliseconds} ms（うちコンパイラー {Made.Took.TotalMilliseconds:0}）",$"Built ahead {Clock.ElapsedMilliseconds} ms (compiler {Made.Took.TotalMilliseconds:0})",$"Creada por adelantado {Clock.ElapsedMilliseconds} ms (compilador {Made.Took.TotalMilliseconds:0})",$"已提前生成 {Clock.ElapsedMilliseconds} ms（其中编译器 {Made.Took.TotalMilliseconds:0}）",$"미리 만들었습니다 {Clock.ElapsedMilliseconds} ms(그중 컴파일러 {Made.Took.TotalMilliseconds:0})"));
                if(Made.Built==null){System.Diagnostics.Trace.WriteLine(T("先回りでは作れなかった ","Could not build ahead: ","No se pudo crear por adelantado: ","无法提前生成：","미리 만들지 못했습니다: ")+Made.Output);}
            }else{
                System.Diagnostics.Trace.WriteLine(T($"普通のビルドが要るので、先回りでは作らない（{this.Platform}）",$"A normal build is needed, so nothing is built ahead ({this.Platform})",$"Hace falta una compilación normal, así que no se crea por adelantado ({this.Platform})",$"需要普通构建，因此不提前生成（{this.Platform}）",$"일반 빌드가 필요하므로 미리 만들지 않습니다({this.Platform})"));
            }
        }finally{
            this.Turn.Release();
            this.Wait();
        }
    }
    /// <summary>
    /// メモリの中の版から型の一覧を書いた印。編集を元に戻してビルドの版へ戻ると、コンパイルが要らないので、一覧だけが古いまま残る。
    /// その前に Studio を閉じることもあるので、ファイルで残す。
    /// </summary>
    private string TypesMark=>Path.Combine(this.Workspace.GameDirectory(this.Name),".cge","live","types-from-memory");
    private int Restoring;
    private void RestoreTypes(){
        if(this.Platform!=LivePlatform.Windows||!File.Exists(this.TypesMark)||Interlocked.Exchange(ref this.Restoring,1)==1){return;}
        // 一覧を書くのはコンパイラーなので、今の版を裏で一度作る。待たせない。印は、書き終えたときに消える。
        _=Task.Run(async()=>{
            try{await this.Prepare(new Dictionary<string,string>(),CancellationToken.None);}
            catch(Exception Error)when(Error is not OutOfMemoryException){System.Diagnostics.Trace.WriteLine(Error.Message);}
            finally{Volatile.Write(ref this.Restoring,0);}
        });
    }
    private void TypesWritten(bool Changed){
        try{
            // 作った版がビルドの版と同じなら、一覧も合っている。
            if(this.Freshness().Check(this.Built())==BuildNeed.None){File.Delete(this.TypesMark);}
            else{File.WriteAllText(this.TypesMark,"");}
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){System.Diagnostics.Trace.WriteLine(Error.Message);}
        if(Changed){this.TypesChanged?.Invoke();}
    }
    private bool IsSaved(string Relative,string Text){
        var PathName=Path.Combine(this.Workspace.GameDirectory(this.Name),Relative);
        // 画面の文字は改行が 1 種類にそろっているので、改行の違いだけでは作り直さない。
        return File.Exists(PathName)&&File.ReadAllText(PathName).ReplaceLineEndings("\n")==Text.ReplaceLineEndings("\n");
    }
    private LiveCompiler Start(){
        lock(this.Gate){
            ObjectDisposedException.ThrowIf(this.Ended,this);
            if(this.Compiler is {} Active){return Active;}
            var Made=new LiveCompiler(this.Tool,this.Workspace,this.Name,this.Platform);
            Made.Checked+=Found=>this.Checked?.Invoke(Found);
            Made.TypesWritten+=this.TypesWritten;
            return this.Compiler=Made;
        }
    }
    private void Wait(){
        lock(this.Gate){
            if(!this.Ended){this.Idle.Change(IdleLimit,Timeout.InfiniteTimeSpan);}
        }
    }
    /// <summary>時間が来た。使っている最中なら何もしない。終わったときに、次の時刻を決め直す。</summary>
    private void RestIfIdle(){
        if(!this.Turn.Wait(0)){return;}
        try{this.Rest();}
        finally{this.Turn.Release();}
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
