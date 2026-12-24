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
    private Process? Child;
    private Task Reading=Task.CompletedTask;
    private volatile TaskCompletionSource<(CompileReply,LiveAssembly?)>? Waiting;
    private int Id;

    /// <param name="Tool">AIGameEngine.GameCompiler.dll の場所。</param>
    public LiveCompiler(string Tool,GameWorkspace Workspace,string Name,LivePlatform Platform=LivePlatform.Windows){
        this.Platform=Platform;
        (this.Tool,this.Workspace,this.Name,this.Game,this.EngineRoot)=(Path.GetFullPath(Tool),Workspace,Name,Workspace.GameDirectory(Name),Workspace.EngineRoot);
    }
    /// <summary>作った後に裏で行う、普通のビルドと同じ検査が終わった。専用のスレッドから呼ぶ。</summary>
    public event Action<LiveCompilation>? Checked;
    /// <summary>部品の型の一覧が新しくなった。専用のスレッドから呼ぶ。</summary>
    public event Action? TypesChanged;
    /// <summary>動いているプロセス。まだなら null。</summary>
    public int? ProcessId=>this.Child is { HasExited:false } Active?Active.Id:null;

    /// <param name="Unsaved">保存していない編集。ゲームのフォルダーからの相対の名前と、今の文字。</param>
    public async Task<LiveCompilation> Compile(IReadOnlyDictionary<string,string> Unsaved,CancellationToken Token){
        using var Either=CancellationTokenSource.CreateLinkedTokenSource(Token,this.Lifetime.Token);
        await this.Turn.WaitAsync(Either.Token);
        try{
            var Lines=await this.Capture(Either.Token);
            for(var Again=false;;Again=true){
                var Answer=new TaskCompletionSource<(CompileReply,LiveAssembly?)>(TaskCreationOptions.RunContinuationsAsynchronously);
                this.Waiting=Answer;
                try{
                    var Active=this.Start();
                    CompilerWire.Write(Active.StandardInput.BaseStream,new CompileRequest(++this.Id,Lines,this.Game,this.References(),this.ResourcesFrom(),new(Unsaved)));
                }catch(IOException)when(!Again){
                    // 前の頼みの後に落ちていた。一度だけ起動し直す。
                    this.Stop();
                    continue;
                }
                // 途中でやめても、プロセスは作り終える。次の頼みは、その結果を使い回す。
                var (Reply,Built)=await Answer.Task.WaitAsync(Either.Token);
                return Describe(Reply,Built);
            }
        }finally{this.Turn.Release();}
    }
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

    private Process Start(){
        if(this.Child is { HasExited:false } Active){return Active;}
        this.Stop();
        var Info=new ProcessStartInfo("dotnet"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,WorkingDirectory=Path.GetDirectoryName(this.Tool)!};
        Info.ArgumentList.Add(this.Tool);
        var Made=Process.Start(Info)??throw new IOException("コンパイラーを起動できません。");
        this.Child=Made;
        this.Reading=Task.Run(()=>this.Read(Made));
        return Made;
    }
    private async Task Read(Process From){
        try{
            var Stream=From.StandardOutput.BaseStream;
            while(await CompilerWire.Read<CompileReply>(Stream).ConfigureAwait(false) is { } Reply){
                var Built=Reply.AssemblyLength>0?new LiveAssembly(await CompilerWire.ReadBytes(Stream,Reply.AssemblyLength).ConfigureAwait(false),await CompilerWire.ReadBytes(Stream,Reply.SymbolsLength).ConfigureAwait(false)):null;
                // 前の版の検査は、新しい版を頼んだ後に届いても意味がない。
                if(Reply.Id!=this.Id){continue;}
                switch(Reply.Stage){
                    case CompileStage.Built:this.Waiting?.TrySetResult((Reply,Built));break;
                    case CompileStage.Types:this.TypesChanged?.Invoke();break;
                    case CompileStage.Checked:this.Checked?.Invoke(Describe(Reply,null));break;
                }
            }
        }catch(Exception Error)when(Error is IOException or ObjectDisposedException or InvalidOperationException){Trace.WriteLine(Error.Message);}
        if(this.Child==From){this.Waiting?.TrySetException(new IOException("コンパイラーが途中で終わりました。もう一度実行してください。"));}
    }
    private void Stop(){
        if(this.Child is not { } Old){return;}
        this.Child=null;
        try{if(!Old.HasExited){Old.Kill();}}
        catch(Exception Error)when(Error is InvalidOperationException or System.ComponentModel.Win32Exception){Trace.WriteLine(Error.Message);}
        Old.Dispose();
    }
    public void Dispose(){
        this.Lifetime.Cancel();
        this.Waiting?.TrySetCanceled();
        this.Stop();
    }

    // ---- コンパイラーの引数 ----

    /// <summary>
    /// 普通のビルドと同じ引数を、一度だけ取り出して使い続ける。ファイルが増減したときと、設定が変わったときに取り直す。
    /// コンパイルそのものは行わないので、1 秒ほどで終わる。
    /// </summary>
    private async Task<string> Capture(CancellationToken Token){
        var Kept=Directory.CreateDirectory(Path.Combine(this.Game,".cge",this.Platform==LivePlatform.Windows?"live":"live-browser")).FullName;
        var (Lines,Mark)=(Path.Combine(Kept,"compiler.rsp"),Path.Combine(Kept,"compiler.key"));
        var Key=await Task.Run(this.InputKey,Token);
        if(File.Exists(Lines)&&File.Exists(Mark)&&await File.ReadAllTextAsync(Mark,Token)==Key){return Lines;}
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
        if(Active.ExitCode!=0||!File.Exists(Lines)){throw new IOException("コンパイルの設定を取り出せません。\n"+await Output+await Error);}
        await File.WriteAllTextAsync(Mark,Key,Token);
        return Lines;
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
        Names(this.Game,File=>Path.GetExtension(File).Equals(".cs",StringComparison.OrdinalIgnoreCase));
        foreach(var Folder in new[]{"Scenes","Assets","Plugins"}){Names(Path.Combine(this.Game,Folder),_=>true);}
        Contents(Directory.EnumerateFiles(this.Game).Where(Setting));
        // 親のフォルダーの設定も、自動で読み込まれる。
        for(var Parent=Directory.GetParent(this.Game);Parent!=null;Parent=Parent.Parent){
            Contents(new[]{"Directory.Build.props","Directory.Build.targets","Directory.Packages.props","global.json",".editorconfig"}.Select(File=>Path.Combine(Parent.FullName,File)).Where(File.Exists));
        }
        if(Directory.Exists(Path.Combine(this.EngineRoot,"build"))){Contents(Directory.EnumerateFiles(Path.Combine(this.EngineRoot,"build")).Where(Setting));}
        if(File.Exists(Path.Combine(this.EngineRoot,"src","Runtime","Runtime.projitems"))){Contents([Path.Combine(this.EngineRoot,"src","Runtime","Runtime.projitems")]);}
        Names(Path.Combine(this.EngineRoot,"src","Entities"),File=>File.EndsWith(".cs",StringComparison.OrdinalIgnoreCase));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Text.ToString())));
    }
}
