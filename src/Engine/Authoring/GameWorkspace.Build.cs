using System.Diagnostics;
using System.Text;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

public sealed partial class GameWorkspace{
    /// <summary>ビルド中に子プロセスから届いた 1 行。背景スレッドから呼ばれることがある。</summary>
    public event Action<string>? BuildLine;
    /// <summary>シーンから作るデータを、ファイルの時刻によらず作り直させる。環境変数で渡すと、参照するエンジンの作り方は変わらない。</summary>
    private const string ForceCook="CgeForceSceneCook";
    public Task<BuildResult> Build(string Name,CancellationToken Token=default,string Target="Windows")=>
        this.Build(Name,Token,Target,Aot:false);
    public Task<BuildResult> Build(string Name,CancellationToken Token,string Target,bool Aot)=>
        this.InvokeSdk(Name,Token,Target,Aot:Aot);
    /// <summary>速さを測るための、最適化した Windows 版を作る。</summary>
    internal Task<BuildResult> BuildRelease(string Name,CancellationToken Token)=>
        this.InvokeSdk(Name,Token,"Windows",Release:true);
    /// <summary>変更がなくてもゲームの C# をコンパイルし直す。警告は、コンパイルしたときにしか出ない。</summary>
    internal Task<BuildResult> Recompile(string Name,CancellationToken Token,string Target)=>
        this.InvokeSdk(Name,Token,Target,Recompile:true);
    public Task<BuildResult> DeployAndroid(string Name,CancellationToken Token=default)=>
        this.DeployAndroid(Name,Token,Aot:false);
    public Task<BuildResult> DeployAndroid(string Name,CancellationToken Token,bool Aot)=>
        this.InvokeSdk(Name,Token,"Android",LaunchAndroid:true,Aot:Aot);
    public Task<BuildResult> PublishBrowserPreview(string Name,string Output,CancellationToken Token=default)=>
        this.PublishBrowserPreview(Name,Output,Token,Aot:false);
    public Task<BuildResult> PublishBrowserPreview(string Name,string Output,CancellationToken Token,bool Aot)=>
        this.InvokeSdk(Name,Token,"Browser",PublishDirectory:Output,Aot:Aot);
    /// <summary>
    /// 編集中にブラウザーで動かすための土台。ゲームの dll だけを後から差し替えるので、使われていない API も削らずに残す。
    /// 手元で配るだけなので圧縮はしない。名前に中身の印を付けると、作るたびに古いファイルが残るので付けない。
    /// </summary>
    internal static readonly string[] BrowserLiveSettings=["-p:Platform=Browser","-p:Configuration=Release","-p:PublishTrimmed=false","-p:WasmEnableWebcil=false","-p:CompressionEnabled=false","-p:WasmFingerprintAssets=false"];
    private string BrowserLiveDirectory(string Name)=>Path.Combine(this.GameDirectory(Name),".cge","browser-live");
    /// <summary>土台の、ブラウザーへ配るフォルダー。</summary>
    public string BrowserLiveRoot(string Name)=>Path.Combine(this.BrowserLiveDirectory(Name),"wwwroot");
    /// <summary>土台の中の、ゲームの dll。まだなければ null。</summary>
    public string? BrowserLiveAssembly(string Name){
        var PathName=Path.Combine(this.BrowserLiveRoot(Name),"_framework",Name+".dll");
        if(File.Exists(PathName)){return PathName;}
        return null;
    }
    internal Task<BuildResult> PublishBrowserLive(string Name,CancellationToken Token)=>
        this.InvokeSdk(Name,Token,"Browser",PublishDirectory:this.BrowserLiveDirectory(Name),Live:true);
    /// <summary>
    /// シーンから作るデータだけを作り直し、ゲームの隣へ置く。C# や素材の工程を通らないので、普通のビルドより短い。
    /// 前に作ったときの命令が残っていて、道具も変わっていなければ、MSBuild も通さずに、その命令だけを行う。
    /// </summary>
    internal Task<BuildResult> Bake(string Name,int[] Bakes,string Scenes,CancellationToken Token)=>
        Task.Run(()=>this.RunBake(Name,Bakes,Scenes,Token),CancellationToken.None);
    private async Task<BuildResult> RunBake(string Name,int[] Bakes,string Scenes,CancellationToken Token){
        var Dir=this.Open(Name);
        using var Lease=WorkspaceLock.AcquireBuildLock(Path.Combine(Directory.CreateDirectory(Path.Combine(Dir,".cge")).FullName,"build.lock"));
        var Steps=Bakes.Select(Index=>BuildFreshness.Bakes[Index]).ToArray();
        var To=Path.GetDirectoryName(Playtest.AssemblyPath(this,Name))!;
        var Kept=Steps.Select(Step=>BakeCommand.Read(Dir,To,Step.Target)).OfType<BakeCommand>().ToArray();
        if(Kept.Length==Steps.Length&&new BuildFreshness(this,Name).HasBakeTools(Scenes)){
            var Said="";
            foreach(var (Command,Step) in Kept.Zip(Steps)){
                var Ended=await Command.Run(Dir,Step.Part,Token);
                Said+=Ended.Output;
                if(Ended.ExitCode!=0){return new(Ended.ExitCode,Said);}
                Place(Command.Made,To);
            }
            new BuildFreshness(this,Name).SaveBaked(Scenes);
            return new(0,Said);
        }
        var Info=new ProcessStartInfo("dotnet"){WorkingDirectory=Dir,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,CreateNoWindow=true};
        Info.Environment["DOTNET_CLI_FORCE_UTF8_ENCODING"]="1";
        Info.Environment[ForceCook]="true";
        foreach(var Arg in new[]{"msbuild",Name+".csproj","-nodeReuse:false","-nologo","-v:q","-t:"+string.Join(';',Steps.Select(Step=>Step.Target)),"-getItem:"+string.Join(',',Steps.Select(Step=>Step.Output))}){Info.ArgumentList.Add(Arg);}
        using var Child=ChildProcess.Start(Info,Token,out var Stopping);
        using var Registered=Stopping;
        var (Out,Error)=(Child.StandardOutput.ReadToEndAsync(CancellationToken.None),Child.StandardError.ReadToEndAsync(CancellationToken.None));
        try{await Child.WaitForExitAsync(Token);}catch(OperationCanceledException){if(!Child.HasExited){Child.Kill(true);}await Child.WaitForExitAsync(CancellationToken.None);throw;}
        var Output=await Out+await Error;
        if(Child.ExitCode!=0){return new(Child.ExitCode,Output);}
        using var Items=JsonDocument.Parse(await Out);
        Place(Items.RootElement.GetProperty("Items").EnumerateObject().SelectMany(Group=>Group.Value.EnumerateArray()).Select(Item=>Item.GetProperty("FullPath").GetString()!),To);
        new BuildFreshness(this,Name).SaveBaked(Scenes);
        return new(0,Output);
    }
    private static void Place(IEnumerable<string> Made,string To){
        foreach(var From in Made){
            // 作る工程は、ゲームの隣に置くときと同じ形で、中間のフォルダーに書く。
            var At=From.LastIndexOf(Path.DirectorySeparatorChar+"Assets"+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
            var Placed=Path.Combine(To,From[(At+1)..]);
            Directory.CreateDirectory(Path.GetDirectoryName(Placed)!);
            File.Copy(From,Placed,overwrite:true);
        }
    }
    /// <summary>
    /// ビルドの前後には、ゲームとエンジンの多くのファイルを読み書きする。ディスクが混んでいると数分かかるので、呼んだ画面のスレッドでは行わない。
    /// </summary>
    private Task<BuildResult> InvokeSdk(string Name,CancellationToken Token,string Target,bool LaunchAndroid=false,string? PublishDirectory=null,bool Aot=false,bool Release=false,bool Live=false,bool Recompile=false)=>
        Task.Run(()=>this.RunSdk(Name,Token,Target,LaunchAndroid,PublishDirectory,Aot,Release,Live,Recompile),CancellationToken.None);
    private async Task<BuildResult> RunSdk(string Name,CancellationToken Token,string Target,bool LaunchAndroid,string? PublishDirectory,bool Aot,bool Release,bool Live,bool Recompile){
        if(Target is not ("Windows" or "Android" or "Browser")){throw new ArgumentException(T("Windows、Android、Browser からビルド対象を選んでください。","Choose the build target from Windows, Android or Browser.","Elija el destino entre Windows, Android o Browser.","请从 Windows、Android、Browser 中选择构建目标。","Windows, Android, Browser 중에서 빌드 대상을 고르세요."),nameof(Target));}
        if(Aot&&Target=="Windows"){throw new ArgumentException(T("AOT 構成は Android とブラウザーで利用できます。","AOT configurations are available for Android and browsers.","La configuración AOT está disponible en Android y navegadores.","AOT 配置可用于 Android 和浏览器。","AOT 구성은 Android와 브라우저에서 쓸 수 있습니다."),nameof(Target));}
        if(Target=="Windows"&&!OperatingSystem.IsWindows()){throw new PlatformNotSupportedException(T("Windows 版のゲームと D3D12 ランタイムのビルドには Windows が必要です。","Windows is required to build the Windows game and D3D12 runtime.","Se necesita Windows para compilar el juego de Windows y el runtime D3D12.","构建 Windows 版游戏和 D3D12 运行时需要 Windows。","Windows용 게임과 D3D12 런타임 빌드에는 Windows가 필요합니다."));}
        var Dir=this.Open(Name);
        if(Target!="Windows"&&this.IsDemoDirectory(Dir)){throw new InvalidOperationException(T("デモは Windows で動かしてください。","Run the demo on Windows.","Ejecute la demo en Windows.","请在 Windows 上运行演示。","데모는 Windows에서 실행하세요."));}
        if(!this.AssetsAvailable(Dir)){throw new IOException(T("テンプレートの素材を登録してください。","Register the template assets.","Registre los recursos de la plantilla.","请登记模板素材。","템플릿 소재를 등록하세요."));}
        var Cache=Directory.CreateDirectory(Path.Combine(Dir,".cge"));
        using var Lease=WorkspaceLock.AcquireBuildLock(Path.Combine(Cache.FullName,"build.lock"));
        if(Recompile){RemoveCompiled(Name,Dir,Target);}
        var Info=new ProcessStartInfo("dotnet"){WorkingDirectory=Dir,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,CreateNoWindow=true};
        Info.Environment["DOTNET_CLI_FORCE_UTF8_ENCODING"]="1";
        // コンパイラーだけは常駐させる。2 回目からのコンパイルが 4 分の 1 ほどの時間になる。解析器の dll は写しを読むので、つかまない。
        // 実測に合わせた最適化のやり直しは、数回しかコンパイルしないうちは、かえって CPU を使う。編集中のコンパイラーと同じく切る。
        Info.Environment.TryAdd("DOTNET_TieredPGO","0");
        // MSBuild は常駐させない。タスクの dll をつかみ、出力の終わりも待てなくなる。
        string Verb="build";
        if(Target=="Browser"){Verb="publish";}
        foreach(var Arg in new[]{Verb,Name+".csproj","-nodeReuse:false","--nologo","--tl:off"}){Info.ArgumentList.Add(Arg);}
        if(Live){
            foreach(var Setting in BrowserLiveSettings){Info.ArgumentList.Add(Setting);}
        }else if(Target!="Windows"){Info.ArgumentList.Add("-p:Platform="+Target);}
        if(Aot||Release){
            Info.ArgumentList.Add("-c");
            Info.ArgumentList.Add("Release");
        }
        if(Aot){
            Info.ArgumentList.Add("-p:RunAOTCompilation=true");
            if(Target=="Android"){Info.ArgumentList.Add("-p:AndroidEnableProfiledAot=false");}
        }
        if(LaunchAndroid){Info.ArgumentList.Add("-t:Run");}
        if(PublishDirectory!=null){Info.ArgumentList.Add("-o");Info.ArgumentList.Add(PublishDirectory);}
        // Studio や MCP が次に「変更なし」を見分けられるように、始める前のファイルの様子を残す。途中で止まったら、次は必ず作り直す。
        // 記録は、読み始める前の様子で残す。
        BuildFreshness? Freshness=null;
        if(Live){Freshness=new BuildFreshness(this,Name,LivePlatform.Browser);}
        else if(Target=="Windows"&&!Release){Freshness=new BuildFreshness(this,Name);}
        string? Built(){
            if(Live){return this.BrowserLiveAssembly(Name);}
            try{return Playtest.AssemblyPath(this,Name);}
            catch(FileNotFoundException){return null;}
        }
        var Before=Freshness?.Begin(Built());
        if(Before is {Unknown:true}){await this.RemoveOutputs(Name,Dir,Live,Token);}
        if(Before is {Recook:true}){Info.Environment[ForceCook]="true";}
        using var Child=ChildProcess.Start(Info,Token,out var Stopping);
        using var Registered=Stopping;
        var Out=new StringBuilder();
        var Error=new StringBuilder();
        var Sync=new object();
        async Task Drain(StreamReader Reader,StringBuilder Target){
            while(await Reader.ReadLineAsync() is {} Line){
                lock(Sync){Target.AppendLine(Line);}
                if(Line.Length>0){this.BuildLine?.Invoke(Line);}
            }
        }
        var Draining=Task.WhenAll(Drain(Child.StandardOutput,Out),Drain(Child.StandardError,Error));
        try{await Child.WaitForExitAsync(Token);}catch(OperationCanceledException){if(!Child.HasExited){Child.Kill(true);}await Child.WaitForExitAsync();throw;}
        await Draining;
        if(Child.ExitCode==0&&Freshness!=null){
            var Made=Built()??throw new FileNotFoundException(T("ビルドしたゲームの dll がありません。","The dll of the built game is missing.","Falta la dll del juego compilado.","找不到已构建游戏的 dll。","빌드한 게임의 dll이 없습니다."));
            // 設定が変わったかもしれないので、常駐するコンパイラーの引数は取り直す。
            var Platform=LivePlatform.Windows;
            if(Live){Platform=LivePlatform.Browser;}
            File.Delete(LiveCompiler.CapturedMark(Dir,Platform));
            // 取り込む場所が分からないときは記録を残さず、次も普通のビルドにする。
            if(await TakenSources(Freshness,Dir,Name,Live,Token) is {} Taken){Freshness.Finish(Before!,Made,Taken);}
        }
        string Output;
        lock(Sync){Output=Out.ToString()+Error.ToString();}
        return new(Child.ExitCode,Output);
    }
    /// <summary>設定が、決まったフォルダーの外から取り込む場所を MSBuild に尋ねる。分からなければ null。</summary>
    private static async Task<BuildFreshness.Source[]?> TakenSources(BuildFreshness Freshness,string Dir,string Name,bool Live,CancellationToken Token){
        var Sources=Freshness.Sources();
        string[] Settings=[];
        if(Live){Settings=BrowserLiveSettings;}
        if(!Sources.NeedAsking()){return [];}
        try{return await Sources.Find(Path.Combine(Dir,Name+".csproj"),Ask);}
        catch(Exception Problem)when(Problem is JsonException or KeyNotFoundException or IOException or UnauthorizedAccessException){return null;}
        async Task<(JsonElement,string)?> Ask(string Project,string[] Properties){
            var Expanded=Path.Combine(Dir,".cge","imports-"+Guid.NewGuid().ToString("N")+".xml");
            try{
                var Answers=await Task.WhenAll(
                    AskMsBuild(Project,[..Settings,"-getItem:"+string.Join(',',ProjectSources.Items),"-getProperty:"+string.Join(',',Properties)],Token),
                    AskMsBuild(Project,[..Settings,"-preprocess:"+Expanded],Token));
                if(Answers.Any(Answer=>Answer==null)){return null;}
                using var Found=JsonDocument.Parse(Answers[0]!);
                return (Found.RootElement.Clone(),await File.ReadAllTextAsync(Expanded,Token));
            }finally{File.Delete(Expanded);}
        }
    }
    /// <summary>途中の dll だけを消して、次のビルドにコンパイルをやり直させる。ほかの対象のものは残す。</summary>
    private static void RemoveCompiled(string Name,string Dir,string Target){
        var Intermediate=new DirectoryInfo(Path.Combine(Dir,"obj"));
        if(!Intermediate.Exists){return;}
        foreach(var Folder in Intermediate.EnumerateDirectories()){
            var Owner="Windows";
            if(Folder.Name is "Browser" or "Android"){Owner=Folder.Name;}
            if(Owner!=Target){continue;}
            foreach(var Item in Folder.EnumerateFiles(Name+".dll",SearchOption.AllDirectories)){
                BuildFreshness.Patiently(()=>{Item.Delete();return true;});
            }
        }
    }
    /// <summary>出力を何から作ったか分からない。途中のファイルと出力を消して、次のビルドに全部を作らせる。</summary>
    private async Task RemoveOutputs(string Name,string Dir,bool Live,CancellationToken Token){
        // ほかの対象の途中のファイルは、その対象のビルドが使う。
        var Intermediate=new DirectoryInfo(Path.Combine(Dir,"obj"));
        if(!Intermediate.Exists){return;}
        // 出力に写したファイルと、参照するプロジェクトの出力は、MSBuild が場所を覚えている。
        string[] CleanSettings=[];
        if(Live){CleanSettings=BrowserLiveSettings;}
        await AskMsBuild(Path.Combine(Dir,Name+".csproj"),[..CleanSettings,"-p:BuildProjectReferences=false","-t:Clean","-v:q"],Token);
        var Mine=new DirectoryInfo(Path.Combine(Intermediate.FullName,"Browser"));
        FileSystemInfo[] Old=[Mine,new DirectoryInfo(this.BrowserLiveDirectory(Name))];
        if(!Live){Old=[..Unsure(Intermediate)];}
        await Task.Run(()=>{
            foreach(var Item in Old){
                BuildFreshness.Patiently(()=>{
                    if(Item is DirectoryInfo Folder&&Directory.Exists(Folder.FullName)){Folder.Delete(true);}
                    else if(File.Exists(Item.FullName)){Item.Delete();}
                    return true;
                });
            }
        },Token);
    }
    /// <summary>
    /// 何から作ったか分からないときに消す、Windows 用の途中のファイル。変換したモデルは、素材、設定、道具の中身が同じときだけ使われるので残す。
    /// 作り直すと、ほかのビルド全体と同じくらい時間がかかる。
    /// </summary>
    internal static IEnumerable<FileSystemInfo> Unsure(DirectoryInfo Intermediate)=>
        Intermediate.EnumerateFileSystemInfos().Where(static Item=>Item.Name is not ("Browser" or "Android")).SelectMany(static Item=>{
            if(Item is not DirectoryInfo{Name:"cge-content"} Content){return [Item];}
            return Content.EnumerateFileSystemInfos().Where(static Part=>Part.Name is not ("models" or "ir-cache" or "registry")
                &&!Part.Name.StartsWith("prepared-",StringComparison.Ordinal)&&!Part.Name.StartsWith("model-state-",StringComparison.Ordinal));
        });
    /// <summary>MSBuild に尋ね、答えを返す。できなければ null。</summary>
    private static async Task<string?> AskMsBuild(string Project,string[] Questions,CancellationToken Token){
        var Info=new ProcessStartInfo("dotnet"){WorkingDirectory=Path.GetDirectoryName(Project)!,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,CreateNoWindow=true};
        Info.Environment["DOTNET_CLI_FORCE_UTF8_ENCODING"]="1";
        foreach(var Arg in new[]{"msbuild",Path.GetFileName(Project),"-nodeReuse:false","-nologo"}.Concat(Questions)){Info.ArgumentList.Add(Arg);}
        using var Child=ChildProcess.Start(Info,Token,out var Stopping);
        using var Registered=Stopping;
        var (Out,Error)=(Child.StandardOutput.ReadToEndAsync(CancellationToken.None),Child.StandardError.ReadToEndAsync(CancellationToken.None));
        try{await Child.WaitForExitAsync(Token);}catch(OperationCanceledException){if(!Child.HasExited){Child.Kill(true);}await Child.WaitForExitAsync(CancellationToken.None);throw;}
        await Error;
        if(Child.ExitCode==0){return await Out;}
        return null;
    }
    /// <summary>ビルドの鍵。ほかでビルドしていれば null。</summary>
    internal static FileStream? TryBuildLock(string Cache)=>WorkspaceLock.TryAcquireBuildLock(Cache);
}
