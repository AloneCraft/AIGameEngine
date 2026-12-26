using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using AIGameEngine.Compiler;

namespace AIGameEngine.Authoring;

/// <summary>メモリの中で作ったゲームのアセンブリ。</summary>
public sealed record LiveAssembly(byte[] Assembly,byte[] Symbols);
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
public sealed class LiveCompiler:IDisposable {
    private readonly string Tool;
    private readonly LivePlatform Platform;
    private readonly GameWorkspace Workspace;
    private readonly string Game;
    private readonly string Name;
    private readonly string EngineRoot;
    private readonly SemaphoreSlim Turn=new(1,1);
    private readonly CancellationTokenSource Lifetime=new();
    /// <summary>1 つの頼み。返事は、番号と送った先の両方が合うときだけ渡す。</summary>
    private sealed record Ask(int Id,Process To,TaskCompletionSource<(CompileReply,LiveAssembly?)> Answer);
    /// <summary>コンパイラーが返事の前に終わった。起動し直せば続けられる。</summary>
    private sealed class CompilerEndedException():IOException("コンパイラーが途中で終わりました。もう一度実行してください。");
    /// <summary><see cref="Child"/>、<see cref="Waiting"/>、<see cref="Ended"/> を守る。</summary>
    private readonly Lock Gate=new();
    private Process? Child;
    private Ask? Waiting;
    private bool Ended;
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
            lock(this.Gate){return this.Child is { HasExited:false } Active?Active.Id:null;}
        }
    }

    /// <param name="Unsaved">保存していない編集。ゲームのフォルダーからの相対の名前と、今の文字。</param>
    public async Task<LiveCompilation> Compile(IReadOnlyDictionary<string,string> Unsaved,CancellationToken Token,bool Ahead=false){
        using var Either=CancellationTokenSource.CreateLinkedTokenSource(Token,this.Lifetime.Token);
        await this.Turn.WaitAsync(Either.Token);
        try{
            var Edited=Unsaved.ToDictionary(Item=>Item.Key,Item=>this.AsSaved(Item.Key,Item.Value));
            var Lines=await this.Capture(Either.Token);
            var Stamp=await Task.Run(()=>this.CodeStamp(Edited),Either.Token);
            for(var Again=false;;Again=true){
                await this.Sending.WaitAsync(Either.Token);
                Either.Token.ThrowIfCancellationRequested();
                // ここで読めないファイルがあれば、頼む前に失敗させる。
                var Request=await Task.Run(()=>new CompileRequest(0,Lines,this.Game,this.TypesFailed==Stamp?"":this.References(),this.ResourcesFrom(),Edited,Ahead),Either.Token);
                var Now=this.Begin(Stamp);
                // 相手が作っている間は読まないので、書き込みが止まることがある。呼び出し側の画面のスレッドでは書かない。
                this.Sending=Task.Run(()=>this.Send(Now,Request with {Id=Now.Id}),CancellationToken.None);
                try{
                    // 途中でやめても、プロセスは作り終える。次の頼みは、その結果を使い回す。
                    var (Reply,Built)=await Now.Answer.Task.WaitAsync(Either.Token);
                    return Describe(Reply,Built);
                }catch(CompilerEndedException)when(!Again){
                    // 前の頼みの後か、この頼みの間に落ちた。一度だけ起動し直す。
                }
            }
        }finally{this.Turn.Release();}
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

    /// <summary>動いているコンパイラーを選ぶか起動し、次の返事を待つ相手にする。</summary>
    private Ask Begin(string Stamp){
        lock(this.Gate){
            ObjectDisposedException.ThrowIf(this.Ended,this);
            if(this.Child is not { HasExited:false }){
                this.Stop();
                var Info=new ProcessStartInfo("dotnet"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,WorkingDirectory=Path.GetDirectoryName(this.Tool)!};
                Info.ArgumentList.Add(this.Tool);
                var Made=Process.Start(Info)??throw new IOException("コンパイラーを起動できません。");
                this.Child=Made;
                _=Task.Run(()=>this.Read(Made));
            }
            this.Stamps[++this.Id]=Stamp;
            return this.Waiting=new(this.Id,this.Child!,new(TaskCreationOptions.RunContinuationsAsynchronously));
        }
    }
    private void Send(Ask Now,CompileRequest Request){
        try{CompilerWire.Write(Now.To.StandardInput.BaseStream,Request);}
        catch(Exception Error){
            // どんな失敗でも、待っている頼みに知らせる。知らせないと、待ちが終わらない。
            Trace.WriteLine(Error.Message);
            this.Lose(Now.To);
        }
    }
    /// <summary>このプロセスとは、もうやり取りできない。止めて、待っている頼みに知らせる。</summary>
    private void Lose(Process From){
        lock(this.Gate){
            if(this.Waiting?.To==From){this.Waiting.Answer.TrySetException(new CompilerEndedException());}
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
            while(await CompilerWire.Read<CompileReply>(Stream).ConfigureAwait(false) is { } Reply){
                var Built=Reply.AssemblyLength>0?new LiveAssembly(await CompilerWire.ReadBytes(Stream,Reply.AssemblyLength).ConfigureAwait(false),await CompilerWire.ReadBytes(Stream,Reply.SymbolsLength).ConfigureAwait(false)):null;
                Ask? Now;
                lock(this.Gate){
                    Now=this.Waiting;
                    foreach(var Old in this.Stamps.Keys.Where(Key=>Key<Reply.Id).ToArray()){this.Stamps.Remove(Old);}
                }
                var Same=Now!=null&&Now.To==From&&Now.Id==Reply.Id;
                switch(Reply.Stage){
                    case CompileStage.Built when Same:Now!.Answer.TrySetResult((Reply,Built));break;
                    case CompileStage.ReadingTypes:lock(this.Gate){Reading=this.Stamps.GetValueOrDefault(Reply.Id);}break;
                    // 一覧はファイルに書いてあるので、新しい版を頼んだ後に届いても役に立つ。前の版の検査は、もう意味がない。
                    case CompileStage.Types:
                        Reading=null;
                        if(Reply.Failure.Length==0){Tell(()=>this.TypesWritten?.Invoke(Reply.Succeeded));}
                        break;
                    case CompileStage.Checked when Same:Tell(()=>this.Checked?.Invoke(Describe(Reply,null)));break;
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
    internal const string TypesFailure="部品の既定値を読めませんでした。部品のコンストラクターか初期値に、終わらない処理があります。詳細の欄は、前の一覧のままです。";
    /// <summary>先回りの仕事を、人が待ち始めた。低くした優先度を戻す。</summary>
    internal void Hurry(){
        lock(this.Gate){
            try{if(this.Child is {HasExited:false} Now){Now.PriorityClass=ProcessPriorityClass.Normal;}}
            catch(Exception Error)when(Error is InvalidOperationException or System.ComponentModel.Win32Exception){Trace.WriteLine(Error.Message);}
        }
    }
    /// <summary><see cref="Gate"/> の中で呼ぶ。</summary>
    private void Stop(){
        if(this.Child is not { } Old){return;}
        this.Child=null;
        try{if(!Old.HasExited){Old.Kill();}}
        catch(Exception Error)when(Error is InvalidOperationException or System.ComponentModel.Win32Exception){Trace.WriteLine(Error.Message);}
        Old.Dispose();
    }
    public void Dispose(){
        this.Lifetime.Cancel();
        lock(this.Gate){
            this.Ended=true;
            this.Waiting?.Answer.TrySetCanceled();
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
    /// <summary>
    /// 普通のビルドと同じ引数を、一度だけ取り出して使い続ける。ファイルが増減したときと、設定が変わったときに取り直す。
    /// コンパイルそのものは行わないので、1 秒ほどで終わる。
    /// </summary>
    private async Task<string> Capture(CancellationToken Token){
        var Mark=CapturedMark(this.Game,this.Platform);
        var Kept=Directory.CreateDirectory(Path.GetDirectoryName(Mark)!).FullName;
        var Lines=Path.Combine(Kept,"compiler.rsp");
        var Key=await Task.Run(this.InputKey,Token);
        if(File.Exists(Lines)&&File.Exists(Mark)&&await File.ReadAllTextAsync(Mark,Token)==Key&&await Task.Run(()=>this.Missing(Lines),Token)==null){return Lines;}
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
        File.Delete(Mark);
        using var Active=Process.Start(Info)??throw new IOException("dotnet を起動できません。");
        using var Stopping=Active.KillWith(Token);
        var (Output,Error)=(Active.StandardOutput.ReadToEndAsync(CancellationToken.None),Active.StandardError.ReadToEndAsync(CancellationToken.None));
        try{await Active.WaitForExitAsync(Token);}
        catch(OperationCanceledException){
            if(!Active.HasExited){Active.Kill(true);}
            throw;
        }
        if(Active.ExitCode!=0||!File.Exists(Lines)){throw new CompilerSettingsException("コンパイルの設定を取り出せません。\n"+await Output+await Error);}
        if(await Task.Run(()=>this.Missing(Lines),Token) is { } Gone){throw new CompilerSettingsException("コンパイルに使うファイルがありません。 "+Gone);}
        await File.WriteAllTextAsync(Mark,Key,Token);
        return Lines;
    }
    /// <summary>引数にあるのに、残っていないファイルの 1 つ。なければ null。SDK の更新や、パッケージの置き場の掃除でなくなることがある。</summary>
    private string? Missing(string Lines)=>File.ReadLines(Lines).Select(this.InputOf).FirstOrDefault(Name=>Name!=null&&!File.Exists(Name));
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
    /// <summary>引数を変えるもの: 入力のファイルの名前と、プロジェクトの設定の中身。C# とシーンの中身は含めない。</summary>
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
        static bool Setting(string File)=>Path.GetExtension(File).ToLowerInvariant() is ".csproj" or ".props" or ".targets" or ".projitems"||Path.GetFileName(File)==".editorconfig";
        Text.AppendLine(this.Tool);
        if(this.Platform==LivePlatform.Browser){Text.AppendLine(string.Join(' ',GameWorkspace.BrowserLiveSettings));}
        foreach(var Version in SdkVersions()){Text.AppendLine(Version);}
        Names(this.Game,File=>Path.GetExtension(File).Equals(".cs",StringComparison.OrdinalIgnoreCase));
        foreach(var Folder in new[]{"Scenes","Assets","Plugins"}){Names(Path.Combine(this.Game,Folder),_=>true);}
        if(TemplateAssets.SourceDirectory(this.Game) is { } Shared){Names(Path.Combine(Shared,"Assets"),_=>true);}
        Contents(Directory.EnumerateFiles(this.Game).Where(Setting));
        Contents(BuildFreshness.ParentSettings(this.Game));
        // プロジェクトが、ほかの場所から取り込むファイル。
        foreach(var File in new BuildFreshness(this.Workspace,this.Name,this.Platform).Taken()){Text.AppendLine(File);}
        if(Directory.Exists(Path.Combine(this.EngineRoot,"build"))){Contents(Directory.EnumerateFiles(Path.Combine(this.EngineRoot,"build")).Where(Setting));}
        if(File.Exists(Path.Combine(this.EngineRoot,"src","Runtime","Runtime.projitems"))){Contents([Path.Combine(this.EngineRoot,"src","Runtime","Runtime.projitems")]);}
        Names(Path.Combine(this.EngineRoot,"src","Entities"),File=>File.EndsWith(".cs",StringComparison.OrdinalIgnoreCase));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Text.ToString())));
    }
}
