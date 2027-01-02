using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AIGameEngine.Compiler;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

/// <summary>
/// メモリの中で作ったゲームのアセンブリ。<paramref name="Delta"/> があれば、<paramref name="Assembly"/> を読み込んだ後、何も動かす前に当てる。
/// </summary>
public sealed record LiveAssembly(byte[] Assembly,byte[] Symbols,LiveDelta? Delta=null);
/// <summary>変わったメソッドの中身だけを書いたもの。</summary>
public sealed record LiveDelta(byte[] Metadata,byte[] Code,byte[] Symbols);
/// <summary>
/// コンパイルの結果。<paramref name="Built"/> が null なら失敗で、<paramref name="Output"/> に普通のビルドと同じ形の理由がある。
/// </summary>
public sealed record LiveCompilation(LiveAssembly? Built,CompilerDiagnostic[] Diagnostics,string Output,TimeSpan Took);

/// <summary>
/// コンパイルの設定を取り出せないか、設定にあるファイルが足りない。普通のビルドは、パッケージの復元とファイルの生成から行うので、直ることがある。
/// </summary>
internal sealed class CompilerSettingsException(string Message):IOException(Message);
/// <summary>
/// 1 つのゲームのための、常駐するコンパイラー。別のプロセスに前の状態を持たせ、変わった分だけを作り直す。
/// 結果はメモリで受け取り、ファイルへは書かない。素材やシェーダーは扱わないので、普通のビルドが一度は要る（<see cref="BuildNeed"/>）。
/// </summary>
public sealed partial class LiveCompiler:IDisposable{
    private readonly string Tool;
    private readonly LivePlatform Platform;
    private readonly GameWorkspace Workspace;
    private readonly string Game;
    private readonly string Name;
    private readonly string EngineRoot;
    private readonly SemaphoreSlim Turn=new(1,1);
    private readonly CancellationTokenSource Lifetime=new();
    /// <summary>1 つの頼み。返事は、番号と送った先の両方が合うときだけ渡す。</summary>
    private sealed record Ask(int Id,Process To,bool Ahead,TaskCompletionSource<(CompileReply,LiveAssembly?)> Answer);
    /// <summary>コンパイラーが返事の前に終わった。起動し直せば続けられる。</summary>
    private sealed class CompilerEndedException():IOException(T("コンパイラーが途中で終わりました。もう一度実行してください。","The compiler ended unexpectedly. Run it again.","El compilador terminó antes de tiempo. Vuelva a ejecutarlo.","编译器中途结束。请重新运行。","컴파일러가 도중에 끝났습니다. 다시 실행하세요."));
    /// <summary><see cref="Child"/>、<see cref="Waiting"/>、<see cref="Ended"/> を守る。</summary>
    private readonly Lock Gate=new();
    private Process? Child;
    /// <summary>返事を待つ頼み。急ぐ頼みは、ほかの頼みと並んで待つ。</summary>
    private readonly Dictionary<int,Ask> Waiting=[];
    /// <summary>急がない頼みのうち、最後の番号。検査の結果は、これに合うものだけを知らせる。</summary>
    private int LastWhole;
    private bool Ended;
    /// <summary>先回りの仕事が終わるのを、人が待っている。</summary>
    private bool Hurried;
    /// <summary>コンパイラーが、作った後の検査をしている。</summary>
    private bool Checking;
    /// <summary>今のプロセスが、全体を一度は作り終えた。</summary>
    private bool Whole;
    private int Id;
    /// <summary>頼みを送っている処理。途中でやめた頼みでも、最後まで送る。残りに次の頼みを混ぜると、相手が読めなくなる。</summary>
    private Task Sending=Task.CompletedTask;
    /// <summary>送った頼みの番号と、そのときの C# の様子。</summary>
    private readonly Dictionary<int,string> Stamps=[];
    /// <summary>部品の既定値を読む間にコンパイラーが止まった頼みの、C# の様子。同じ C# では、もう一覧を作らない。</summary>
    private volatile string? TypesFailed;

    /// <param name="Tool">AIGameEngine.GameCompiler.dll の場所。</param>
    public LiveCompiler(string Tool,GameWorkspace Workspace,string Name,LivePlatform Platform=LivePlatform.Windows){
        this.Platform=Platform;
        (this.Tool,this.Workspace,this.Name,this.Game,this.EngineRoot)=(Path.GetFullPath(Tool),Workspace,Name,Workspace.GameDirectory(Name),Workspace.EngineRoot);
    }
    /// <summary>作った後に裏で行う、普通のビルドと同じ検査が終わった。専用のスレッドから呼ぶ。</summary>
    public event Action<LiveCompilation>? Checked;
    /// <summary>作った版の、部品の型の一覧がファイルにそろった。中身が変わったなら真。専用のスレッドから呼ぶ。</summary>
    public event Action<bool>? TypesWritten;
    /// <summary>動いているプロセス。まだなら null。</summary>
    public int? ProcessId{
        get{
            lock(this.Gate){return this.Child is {HasExited:false} Active?Active.Id:null;}
        }
    }

    /// <param name="Unsaved">保存していない編集。ゲームのフォルダーからの相対の名前と、今の文字。</param>
    public async Task<LiveCompilation> Compile(IReadOnlyDictionary<string,string> Unsaved,CancellationToken Token,bool Ahead=false){
        using var Either=CancellationTokenSource.CreateLinkedTokenSource(Token,this.Lifetime.Token);
        await this.Turn.WaitAsync(Either.Token);
        try{
            var Edited=Unsaved.ToDictionary(Item=>Item.Key,Item=>this.AsSaved(Item.Key,Item.Value));
            var (Lines,Mark,Key)=await this.Kept(Either.Token);
            if(Key!=null&&!await Task.Run(()=>this.Relist(Lines,Mark,Key),Either.Token)){await this.Capture(Lines,Mark,Key,Either.Token);}
            var Stamp=await Task.Run(()=>this.CodeStamp(Edited),Either.Token);
            for(var Again=false;;Again=true){
                // ここで読めないファイルがあれば、頼む前に失敗させる。
                var Request=await Task.Run(()=>new CompileRequest(0,Lines,this.Game,this.TypesFailed==Stamp?"":this.References(),this.ResourcesFrom(),Edited,Ahead),Either.Token);
                // 途中でやめても、プロセスは作り終える。次の頼みは、その結果を使い回す。
                try{return await this.Answer(Request,Stamp,Either.Token);}
                catch(CompilerEndedException)when(!Again){
                    // 前の頼みの後か、この頼みの間に落ちた。一度だけ起動し直す。
                }
            }
        }finally{this.Turn.Release();}
    }
    /// <summary>
    /// 動かす直前の版。作っている途中の頼みに割り込む。変わったのがメソッドの中身だけなら、前の版との違いで返るので、全体を作るより速い。
    /// すぐには頼めないときは null。そのときは <see cref="Compile"/> を使う。
    /// 検査と型の一覧は行わないので、動かし始めたら、同じ中身を <see cref="Compile"/> でも頼む。
    /// </summary>
    public async Task<LiveCompilation?> CompileQuick(IReadOnlyDictionary<string,string> Unsaved,CancellationToken Token){
        using var Either=CancellationTokenSource.CreateLinkedTokenSource(Token,this.Lifetime.Token);
        lock(this.Gate){
            // 起動してから全体を一度作るまでは、割り込んでも速くならない。
            if(!this.Whole||this.Child is not {HasExited:false}){return null;}
        }
        string Lines;
        string? Key;
        try{(Lines,_,Key)=await this.Kept(Either.Token);}
        catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){
            // ほかの処理が、設定を書いている。
            Trace.WriteLine(Error.Message);
            return null;
        }
        if(Key!=null){return null;}
        var Edited=Unsaved.ToDictionary(Item=>Item.Key,Item=>this.AsSaved(Item.Key,Item.Value));
        var Request=await Task.Run(()=>new CompileRequest(0,Lines,this.Game,"",this.ResourcesFrom(),Edited,Ahead:false,Quick:true),Either.Token);
        try{
            var Made=await this.Answer(Request,null,Either.Token);
            // C# の誤りではなく、コンパイラーの都合で作れなかった。
            if(Made is {Built:null,Diagnostics.Length:0}){
                Trace.WriteLine(Made.Output);
                return null;
            }
            return Made;
        }catch(CompilerEndedException){return null;}
    }
    private async Task<LiveCompilation> Answer(CompileRequest Request,string? Stamp,CancellationToken Token){
        var Now=this.Begin(Request,Stamp);
        try{
            var (Reply,Built)=await Now.Answer.Task.WaitAsync(Token);
            return Describe(Reply,Built);
        }finally{
            lock(this.Gate){
                this.Waiting.Remove(Now.Id);
                this.Rank();
            }
        }
    }
    /// <summary>保存したときと同じ改行にする。違うと、先に作った版が、保存した後に別の中身と見なされる。</summary>
    private string AsSaved(string Relative,string Text){
        var PathName=Path.Combine(this.Game,Relative);
        if(!File.Exists(PathName)){return Text;}
        return GameWorkspace.WithBreaksOf(File.ReadAllText(PathName),Text);
    }
    private string CodeStamp(Dictionary<string,string> Edited)=>string.Join('\n',BuildFreshness.Files(new(this.Game)).Where(File=>File.Extension.Equals(".cs",StringComparison.OrdinalIgnoreCase))
        .Select(File=>File.FullName+'|'+File.LastWriteTimeUtc.Ticks+'|'+File.Length).Order(StringComparer.Ordinal)
        .Concat(Edited.Where(Item=>Item.Key.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)).OrderBy(Item=>Item.Key,StringComparer.Ordinal).Select(Item=>Item.Key+'|'+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Item.Value))))));
    /// <summary>ビルドした dll のあるフォルダー。まだなければ空。型の一覧は Windows 版から 1 つだけ作るので、ブラウザー版でも空。</summary>
    private string References(){
        if(this.Platform!=LivePlatform.Windows){return "";}
        try{return Path.GetDirectoryName(Playtest.AssemblyPath(this.Workspace,this.Name))!;}
        catch(FileNotFoundException){return "";}
    }
    /// <summary>ブラウザー版のゲームは、モデルと音を dll の中に持つ。素材が変わったら普通のビルドになるので、最後の dll のものを使える。</summary>
    private string ResourcesFrom()=>this.Platform==LivePlatform.Browser?this.Workspace.BrowserLiveAssembly(this.Name)??"":"";
    private static LiveCompilation Describe(CompileReply Reply,LiveAssembly? Built)=>new(Built,
        [..Reply.Diagnostics.Select(Item=>new CompilerDiagnostic(Item.Path,Item.Line,Item.Column,Item.IsError?"error":"warning",Item.Id,Item.Message))],
        Reply.Failure.Length>0?Reply.Failure:string.Join(Environment.NewLine,Reply.Diagnostics.Select(Item=>Item.ToString())),
        TimeSpan.FromMilliseconds(Reply.Milliseconds));

    /// <summary>動いているコンパイラーを選ぶか起動し、頼みを送り始める。</summary>
    /// <param name="Stamp">頼むときの C# の様子。型の一覧を作らない頼みでは null。</param>
    private Ask Begin(CompileRequest Request,string? Stamp){
        lock(this.Gate){
            ObjectDisposedException.ThrowIf(this.Ended,this);
            if(this.Child is not {HasExited:false}){
                this.Stop();
                var Info=new ProcessStartInfo("dotnet"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,WorkingDirectory=Path.GetDirectoryName(this.Tool)!};
                Info.ArgumentList.Add(this.Tool);
                if(string.Equals(Path.GetFileNameWithoutExtension(this.Tool),"Studio.Desktop",StringComparison.OrdinalIgnoreCase)){Info.ArgumentList.Add("--game-compiler");}
                var Made=Process.Start(Info)??throw new IOException(T("コンパイラーを起動できません。","Cannot start the compiler.","No se puede iniciar el compilador.","无法启动编译器。","컴파일러를 시작할 수 없습니다."));
                this.Child=Made;
                _=Task.Run(()=>this.Read(Made));
            }
            var Now=new Ask(++this.Id,this.Child!,Request.Ahead,new(TaskCreationOptions.RunContinuationsAsynchronously));
            if(Stamp!=null){this.Stamps[Now.Id]=Stamp;}
            if(!Request.Quick){this.LastWhole=Now.Id;}
            this.Waiting[Now.Id]=Now;
            this.Checking=false;
            // 待っていた人の頼みが来た。この後は、頼みそのものが急ぐかを表す。
            if(!Request.Ahead){this.Hurried=false;}
            this.Rank();
            // 相手が読むのを待つことがあるので、呼び出し側の画面のスレッドでは書かない。前の頼みを送り終えてから送る。
            this.Sending=this.Sending.ContinueWith(_=>this.Send(Now,Request with{Id=Now.Id}),CancellationToken.None,TaskContinuationOptions.None,TaskScheduler.Default);
            return Now;
        }
    }
    private void Send(Ask Now,CompileRequest Request){
        try{CompilerWire.Write(Now.To.StandardInput.BaseStream,Request);}
        catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            // どんな失敗でも、待っている頼みに知らせる。知らせないと、待ちが終わらない。
            Trace.WriteLine(Error.Message);
            this.Lose(Now.To);
        }
    }
    /// <summary>このプロセスとは、もうやり取りできない。止めて、待っている頼みに知らせる。</summary>
    private void Lose(Process From){
        lock(this.Gate){
            foreach(var Left in this.Waiting.Values.Where(Item=>Item.To==From)){Left.Answer.TrySetException(new CompilerEndedException());}
            if(this.Child==From){this.Stop();}
        }
    }
    private static void Tell(Action Then){
        try{Then();}
        catch(Exception Error)when(Error is not OutOfMemoryException){Trace.WriteLine(Error.Message);}
    }
    private async Task Read(Process From){
        // 部品の既定値を読んでいる頼みの、C# の様子。読んでいなければ null。
        string? Reading=null;
        try{
            var Stream=From.StandardOutput.BaseStream;
            while(await CompilerWire.Read<CompileReply>(Stream).ConfigureAwait(false) is {} Reply){
                var Blobs=new byte[Reply.Lengths.Length][];
                for(var Index=0;Index<Blobs.Length;Index++){Blobs[Index]=await CompilerWire.ReadBytes(Stream,Reply.Lengths[Index]).ConfigureAwait(false);}
                Ask? Now;
                bool Newest;
                lock(this.Gate){
                    Now=this.Waiting.GetValueOrDefault(Reply.Id);
                    Newest=this.Child==From&&this.LastWhole==Reply.Id;
                    if(this.Stamps.ContainsKey(Reply.Id)){
                        foreach(var Old in this.Stamps.Keys.Where(Key=>Key<Reply.Id).ToArray()){this.Stamps.Remove(Old);}
                    }
                    if(this.Child==From&&Reply.Stage==CompileStage.Built&&Reply.Succeeded){this.Whole=true;}
                    // 次の頼みを送った後に届いた、前の版の知らせでは変えない。
                    if(Newest&&Reply.Stage==CompileStage.Checking){
                        this.Checking=true;
                        this.Rank();
                    }
                }
                switch(Reply.Stage){
                    case CompileStage.Built:Now?.Answer.TrySetResult((Reply,Reply.Succeeded?Assemble(Blobs):null));break;
                    case CompileStage.ReadingTypes:lock(this.Gate){Reading=this.Stamps.GetValueOrDefault(Reply.Id);}break;
                    // 一覧はファイルに書いてあるので、新しい版を頼んだ後に届いても役に立つ。前の版の検査は、もう意味がない。
                    case CompileStage.Types:
                        Reading=null;
                        if(Reply.Failure.Length==0){Tell(()=>this.TypesWritten?.Invoke(Reply.Succeeded));}
                        break;
                    case CompileStage.Checked when Newest:Tell(()=>this.Checked?.Invoke(Describe(Reply,null)));break;
                }
            }
        }catch(Exception Error)when(Error is not OutOfMemoryException){Trace.WriteLine(Error.Message);}
        finally{
            lock(this.Gate){
                if(this.Ended){Reading=null;}
            }
            // 同じ C# で何度も落ちないようにする。
            if(Reading!=null){this.TypesFailed=Reading;}
            this.Lose(From);
            if(Reading!=null){Tell(()=>this.Checked?.Invoke(new(null,[new("",0,0,"error","AIGE010",TypesFailure)],"error AIGE010: "+TypesFailure,TimeSpan.Zero)));}
        }
    }
    private static LiveAssembly Assemble(byte[][] Blobs)=>new(Blobs[0],Blobs[1],Blobs.Length>2?new(Blobs[2],Blobs[3],Blobs[4]):null);
    internal static string TypesFailure=>T("部品の既定値を読めませんでした。部品のコンストラクターか初期値に、終わらない処理があります。詳細の欄は、前の一覧のままです。","Could not read the default values of components. A constructor or initializer never finishes. The Details panel keeps the previous list.","No se pudieron leer los valores predeterminados de los componentes. Un constructor o inicializador no termina. El panel Detalles conserva la lista anterior.","无法读取组件默认值。某个构造函数或初始值存在不会结束的处理。详细信息面板保留之前的列表。","컴포넌트의 기본값을 읽지 못했습니다. 생성자나 초기값에 끝나지 않는 처리가 있습니다. 상세 패널은 이전 목록을 유지합니다.");
    /// <summary>先回りの仕事を、人が待ち始めた。その人の頼みが来るまで、優先度を下げない。</summary>
    public void Hurry(){
        lock(this.Gate){
            this.Hurried=true;
            this.Rank();
        }
    }
    /// <summary>
    /// 人が待つ間は普通の優先度にし、先回りと裏の検査では編集とゲームの表示を優先する。<see cref="Gate"/> の中で呼ぶ。
    /// コンパイラー自身には決めさせない。低いままコアが混むと、次の頼みを読むことも遅れ、自分では戻せない。
    /// </summary>
    private void Rank(){
        var Level=ProcessPriorityClass.Normal;
        if(!this.Hurried&&this.Waiting.Values.All(static Item=>Item.Ahead)&&(this.Checking||this.Waiting.Count>0)){Level=ProcessPriorityClass.BelowNormal;}
        try{if(this.Child is {HasExited:false} Now){Now.PriorityClass=Level;}}
        catch(Exception Error)when(Error is InvalidOperationException or System.ComponentModel.Win32Exception){Trace.WriteLine(Error.Message);}
    }
    /// <summary><see cref="Gate"/> の中で呼ぶ。</summary>
    private void Stop(){
        if(this.Child is not {} Old){return;}
        this.Child=null;
        (this.Whole,this.Checking)=(false,false);
        try{if(!Old.HasExited){Old.Kill();}}
        catch(Exception Error)when(Error is InvalidOperationException or System.ComponentModel.Win32Exception){Trace.WriteLine(Error.Message);}
        Old.Dispose();
    }
    public void Dispose(){
        this.Lifetime.Cancel();
        lock(this.Gate){
            this.Ended=true;
            foreach(var Left in this.Waiting.Values){Left.Answer.TrySetCanceled();}
            this.Stop();
        }
    }

    // ---- コンパイラーの引数 ----

    /// <summary>取り出した引数が、何から作ったものかを書いたファイル。消すと、次に取り直す。</summary>
    internal static string CapturedMark(string Game,LivePlatform Platform){
        var Folder="live";
        if(Platform==LivePlatform.Browser){Folder="live-browser";}
        return Path.Combine(Directory.CreateDirectory(Path.Combine(Game,".cge",Folder)).FullName,"compiler.key");
    }
    /// <summary>普通のビルドがコンパイラーへ渡す引数のファイル。1 行に 1 つ。</summary>
    internal async Task<string> Arguments(CancellationToken Token){
        var (Lines,Mark,Key)=await this.Kept(Token);
        if(Key!=null){await this.Capture(Lines,Mark,Key,Token);}
        return Lines;
    }
    /// <summary>取り出してある引数のファイルと、その印。取り直すなら、<c>Key</c> に新しい印の中身が入る。</summary>
    private async Task<(string Lines,string Mark,string? Key)> Kept(CancellationToken Token){
        var Mark=CapturedMark(this.Game,this.Platform);
        var Lines=Path.Combine(Path.GetDirectoryName(Mark)!,"compiler.rsp");
        var Key=await Task.Run(this.InputKey,Token);
        if(File.Exists(Lines)&&this.Marked(Mark)==Key&&await Task.Run(()=>this.Missing(File.ReadLines(Lines)),Token)==null){return (Lines,Mark,null);}
        return (Lines,Mark,Key);
    }
    /// <summary>
    /// 普通のビルドと同じ引数を、一度だけ取り出して使い続ける。設定が変わったときと、<see cref="Relist"/> で直せないときに取り直す。
    /// コンパイルそのものは行わないが、空きコアが少ないと 20 秒近くかかる。
    /// </summary>
    private async Task Capture(string Lines,string Mark,string Key,CancellationToken Token){
        var Info=new ProcessStartInfo("dotnet"){WorkingDirectory=this.Game,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        Info.Environment["DOTNET_CLI_FORCE_UTF8_ENCODING"]="1";
        // 常駐する MSBuild を残さない。残ると、エンジンの dll をつかんだままになる。
        Info.Environment["MSBUILDDISABLENODEREUSE"]="1";
        var Targets=Path.Combine(Path.GetDirectoryName(this.Tool)!,"CaptureCompilation.targets");
        foreach(var Item in new[]{
            "msbuild",this.Name+".csproj","-nologo","-v:q","-t:AigeCaptureCompilation","-p:CustomAfterMicrosoftCommonTargets="+Escape(Targets),"-p:AigeCompilationFile="+Escape(Lines),
            "-p:DesignTimeBuild=true","-p:SkipCompilerExecution=true","-p:ProvideCommandLineArgs=true","-p:BuildProjectReferences=false",@"-p:NonExistentFile=__NonExistentSubDir__\__NonExistentFile__",
        }){Info.ArgumentList.Add(Item);}
        if(this.Platform==LivePlatform.Browser){
            foreach(var Item in GameWorkspace.BrowserLiveSettings){Info.ArgumentList.Add(Item);}
        }
        lock(this.Marking){File.Delete(Mark);}
        using var Active=Process.Start(Info)??throw new IOException(T("dotnet を起動できません。","Cannot start dotnet.","No se puede iniciar dotnet.","无法启动 dotnet。","dotnet을 시작할 수 없습니다."));
        using var Stopping=Active.KillWith(Token);
        var (Output,Error)=(Active.StandardOutput.ReadToEndAsync(CancellationToken.None),Active.StandardError.ReadToEndAsync(CancellationToken.None));
        try{await Active.WaitForExitAsync(Token);}
        catch(OperationCanceledException){
            if(!Active.HasExited){Active.Kill(true);}
            throw;
        }
        if(Active.ExitCode!=0||!File.Exists(Lines)){throw new CompilerSettingsException(T("コンパイルの設定を取り出せません。\n","Cannot get the compile settings.\n","No se pueden obtener los ajustes de compilación.\n","无法取得编译设置。\n","컴파일 설정을 가져올 수 없습니다.\n")+await Output+await Error);}
        if(await Task.Run(()=>this.Missing(File.ReadLines(Lines)),Token) is {} Gone){throw new CompilerSettingsException(T("コンパイルに使うファイルがありません。 ","A file used for compiling is missing. ","Falta un archivo usado para compilar. ","缺少编译用的文件。","컴파일에 쓰는 파일이 없습니다. ")+Gone);}
        lock(this.Marking){File.WriteAllText(Mark,Key);}
    }
    /// <summary>
    /// ゲームの C# のファイルが増減しただけなら、取り出してある引数の一覧を直す。MSBuild を動かさずに済む。
    /// MSBuild と同じ一覧になると言い切れないときは、何もせずに偽を返す。
    /// </summary>
    private bool Relist(string Lines,string Mark,string Key){
        if(this.Marked(Mark) is not {} Before||!File.Exists(Lines)){return false;}
        var (Old,New)=(Before.Split('\n'),Key.Split('\n'));
        if(Old[0]!=New[0]||this.ChoosesSources()){return false;}
        var List=File.ReadAllLines(Lines).ToList();
        string Folder(string Name)=>Path.GetDirectoryName(Name)!;
        var Known=Old.Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var Now=New.Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var Place in Known.Except(Now).Concat(Now.Except(Known)).Select(Folder).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()){
            // 同じフォルダーの C# が、前はすべて、名前の順に続けて並んでいたか。違えば、設定が選んでいるか、並びの決まりが分からない。
            bool Here(string? Name)=>Name!=null&&Name.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)&&Folder(Name).Equals(Place,StringComparison.OrdinalIgnoreCase);
            string[] Sorted(IEnumerable<string> Names)=>[..Names.Where(Here).Order(StringComparer.OrdinalIgnoreCase)];
            var First=List.FindIndex(Line=>Here(this.InputOf(Line)));
            var Were=Sorted(Known);
            if(First<0||List.Count(Line=>Here(this.InputOf(Line)))!=Were.Length
                ||!List.Skip(First).Take(Were.Length).Select(this.InputOf).SequenceEqual(Were,StringComparer.OrdinalIgnoreCase)){return false;}
            var Next=Sorted(Now);
            // フォルダーが空になったら、次に足すときの場所が分からなくなる。
            if(Next.Length==0){return false;}
            List.RemoveRange(First,Were.Length);
            List.InsertRange(First,Next.Select(File=>Path.GetRelativePath(this.Game,File)));
        }
        // 参照する dll なども消えている。MSBuild でなければ、今の場所が分からない。
        if(this.Missing(List)!=null){return false;}
        lock(this.Marking){File.Delete(Mark);}
        File.WriteAllLines(Lines,List,Encoding.UTF8);
        lock(this.Marking){File.WriteAllText(Mark,Key);}
        return true;
    }
    /// <summary>作者の設定が、コンパイルする C# を自分で選んでいる。</summary>
    private bool ChoosesSources()=>Directory.EnumerateFiles(this.Game).Where(IsSetting).Concat(BuildFreshness.ParentSettings(this.Game))
        .Concat(new BuildFreshness(this.Workspace,this.Name,this.Platform).Taken().Where(IsSetting)).Select(File.ReadAllText)
        .Any(Text=>Text.Contains("<Compile ",StringComparison.OrdinalIgnoreCase)||Text.Contains("DefaultItem",StringComparison.OrdinalIgnoreCase)||Text.Contains("DefaultCompileItems",StringComparison.OrdinalIgnoreCase));
    /// <summary>作者の設定が、シーンのフォルダーから自分でファイルを選んでいるかもしれない。</summary>
    private bool TakesFromScenes()=>Directory.EnumerateFiles(this.Game).Where(IsSetting).Concat(BuildFreshness.ParentSettings(this.Game))
        .Concat(new BuildFreshness(this.Workspace,this.Name,this.Platform).Taken().Where(IsSetting)).Where(File=>!this.OfEngine(File))
        .Any(static File=>ScenePattern().IsMatch(System.IO.File.ReadAllText(File)));
    /// <summary>シーンのフォルダーか、深さを問わない選び方を書いた設定。SceneSchema のような別の名前とは区別する。</summary>
    [GeneratedRegex(@"\bScenes\b|\*\*",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex ScenePattern();
    /// <summary>エンジン自身の設定。シーンのフォルダーから使うのは json だけと分かっている。</summary>
    private bool OfEngine(string File){
        var Inside=Path.GetRelativePath(this.EngineRoot,File).Replace('\\','/');
        return !Inside.Contains('/')||Inside.StartsWith("build/",StringComparison.OrdinalIgnoreCase)
            ||Inside.StartsWith("plugins/",StringComparison.OrdinalIgnoreCase)||Inside.StartsWith("src/",StringComparison.OrdinalIgnoreCase);
    }
    /// <summary>印を読み書きする短い間だけ守る。急ぐ頼みは、ほかの頼みが印を書き直す間にも読む。</summary>
    private readonly Lock Marking=new();
    private string? Marked(string Mark){
        lock(this.Marking){
            if(!File.Exists(Mark)){return null;}
            return File.ReadAllText(Mark);
        }
    }
    /// <summary>引数にあるのに、残っていないファイルの 1 つ。なければ null。SDK の更新や、パッケージの置き場の掃除でなくなることがある。</summary>
    private string? Missing(IEnumerable<string> Lines)=>Lines.Select(this.InputOf).FirstOrDefault(Name=>Name!=null&&!File.Exists(Name));
    /// <summary>引数の 1 行が入力のファイルなら、その場所。</summary>
    private string? InputOf(string Line){
        var Name=Line;
        if(Line.StartsWith('/')){
            var Kind=new[]{"/reference:","/analyzer:","/analyzerconfig:"}.FirstOrDefault(Item=>Line.StartsWith(Item,StringComparison.Ordinal));
            if(Kind==null){return null;}
            Name=Line[Kind.Length..];
        }
        Name=Name.Trim().Trim('"');
        if(Name.Length==0){return null;}
        return Path.GetFullPath(Name,this.Game);
    }
    /// <summary>入っている .NET SDK の版。更新すると、参照する dll と生成器が替わる。</summary>
    private static IEnumerable<string> SdkVersions(){
        // <dotnet>/shared/Microsoft.NETCore.App/<版>/ から、<dotnet>/sdk を探す。
        var Folder=Path.GetFullPath(Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(),"..","..","..","sdk"));
        return Directory.Exists(Folder)?Directory.EnumerateDirectories(Folder).Order(StringComparer.Ordinal):[];
    }
    /// <summary>MSBuild が特別に扱う文字を、値として渡す。</summary>
    private static string Escape(string Value)=>Value.Replace("%","%25").Replace(";","%3B").Replace("$","%24").Replace("@","%40").Replace("'","%27");
    private static bool IsSetting(string File)=>Path.GetExtension(File).ToLowerInvariant() is ".csproj" or ".props" or ".targets" or ".projitems"||Path.GetFileName(File)==".editorconfig";
    /// <summary>
    /// 引数を変えるもの: 入力のファイルの名前と、プロジェクトの設定の中身。C# とシーンの中身は含めない。
    /// 1 行目がゲームの C# の名前のほかをまとめた値で、2 行目からがゲームの C# の名前。
    /// </summary>
    private string InputKey(){
        var Text=new StringBuilder();
        void Names(string Folder,Func<string,bool> Take){
            if(!Directory.Exists(Folder)){return;}
            foreach(var File in Directory.EnumerateFiles(Folder).Where(Take).Order(StringComparer.Ordinal)){Text.AppendLine(File);}
            foreach(var Child in Directory.EnumerateDirectories(Folder).Order(StringComparer.Ordinal)){
                if(Path.GetFileName(Child) is not ("bin" or "obj")&&!Path.GetFileName(Child).StartsWith('.')){Names(Child,Take);}
            }
        }
        void Contents(IEnumerable<string> Files){
            foreach(var File in Files.Order(StringComparer.Ordinal)){Text.Append(File).Append(' ').AppendLine(Convert.ToHexString(SHA256.HashData(System.IO.File.ReadAllBytes(File))));}
        }
        Text.AppendLine(this.Tool);
        if(this.Platform==LivePlatform.Browser){Text.AppendLine(string.Join(' ',GameWorkspace.BrowserLiveSettings));}
        foreach(var Version in SdkVersions()){Text.AppendLine(Version);}
        foreach(var Folder in new[]{"Assets","Plugins"}){Names(Path.Combine(this.Game,Folder),_=>true);}
        // エンジンの設定が使うのは json だけ。ほかの道具が隣に置く控えや一時ファイルでは、取り直さない。
        var AllScenes=this.TakesFromScenes();
        Names(Path.Combine(this.Game,"Scenes"),File=>AllScenes||File.EndsWith(".json",StringComparison.OrdinalIgnoreCase));
        if(TemplateAssets.SourceDirectory(this.Game) is {} Shared){Names(Path.Combine(Shared,"Assets"),_=>true);}
        Contents(Directory.EnumerateFiles(this.Game).Where(IsSetting));
        Contents(BuildFreshness.ParentSettings(this.Game));
        // プロジェクトが、ほかの場所から取り込むファイル。
        foreach(var File in new BuildFreshness(this.Workspace,this.Name,this.Platform).Taken()){Text.AppendLine(File);}
        if(Directory.Exists(Path.Combine(this.EngineRoot,"build"))){Contents(Directory.EnumerateFiles(Path.Combine(this.EngineRoot,"build")).Where(IsSetting));}
        foreach(var ProjectFile in new[]{
            Path.Combine(this.EngineRoot,"src","Runtime.Core","Runtime.Core.csproj"),
            Path.Combine(this.EngineRoot,"src","Runtime.Ui","Runtime.Ui.csproj"),
            Path.Combine(this.EngineRoot,"src","Physics","Physics.csproj"),
            Path.Combine(this.EngineRoot,"src","Effects","Effects.csproj"),
        }){
            if(File.Exists(ProjectFile)){Contents([ProjectFile]);}
        }
        Names(Path.Combine(this.EngineRoot,"src","Entities"),File=>File.EndsWith(".cs",StringComparison.OrdinalIgnoreCase));
        var Rest=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Text.ToString())));
        Text.Clear();
        Names(this.Game,File=>Path.GetExtension(File).Equals(".cs",StringComparison.OrdinalIgnoreCase));
        return (Rest+'\n'+Text.ToString().ReplaceLineEndings("\n")).TrimEnd('\n');
    }
}
