using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using CSharpGameEngine.ProjectTemplates;

namespace AIGameEngine.Authoring;

/// <summary>エンジンに付いているデモ。<paramref name="Title"/> は、何を見せるデモか。</summary>
public sealed record DemoInfo(string Name,string Title);
public sealed record GameInfo(string Name,string Template,string[] Files,bool AssetsAvailable);
public sealed record CompilerDiagnostic(string File,int Line,int Column,string Severity,string Code,string Message);
public sealed record BuildResult(int ExitCode,string Output) {
    public CompilerDiagnostic[] Diagnostics {
        get{
            var Pattern=@"^(?<file>.+?)\((?<line>\d+),(?<col>\d+)(?:,\d+,\d+)?\):\s*(?<severity>error|warning)\s+(?<code>[A-Z]+\d+):\s*(?<message>.+?)(?:\s+\[[^\]]+\])?\r?$";
            return System.Text.RegularExpressions.Regex.Matches(this.Output,Pattern,System.Text.RegularExpressions.RegexOptions.Multiline)
                .Select(m=>new CompilerDiagnostic(m.Groups["file"].Value.Trim(),int.Parse(m.Groups["line"].Value),int.Parse(m.Groups["col"].Value),m.Groups["severity"].Value,m.Groups["code"].Value,m.Groups["message"].Value.Trim())).Distinct().ToArray();
        }
    }
}

public sealed partial class GameWorkspace {
    private const string DemoTemplate="Demo";
    private const string OwnAssetsTemplate="Own";
    private string DemosRoot=>Path.Combine(this.EngineRoot,"tests");
    public string EngineRoot { get; }
    public string GamesRoot { get; }
    public string? AssetRoot { get; }
    public string? TemplateAssetDirectory(string Name)=>TemplateAssets.SourceDirectory(this.Open(Name));
    public IReadOnlyList<string> Templates=>GameProjectGenerator.TemplateNames;
    public GameWorkspace(string EngineRoot,string GamesRoot,string? AssetRoot){
        this.EngineRoot=Path.GetFullPath(EngineRoot);
        this.GamesRoot=Path.GetFullPath(GamesRoot);
        this.AssetRoot=AssetRoot is null?null:Path.GetFullPath(AssetRoot);
        if(!File.Exists(Path.Combine(this.EngineRoot,"AIGameEngine.slnx"))){
            throw new DirectoryNotFoundException("AIGameEngine.slnx のあるエンジンフォルダーを指定してください。");
        }
        Directory.CreateDirectory(this.GamesRoot);
    }
    public string[] Games()=>Directory.EnumerateDirectories(this.GamesRoot)
        .Where(PathIsOrdinary).Where(p=>File.Exists(Path.Combine(p,"game.json")))
        .Select(p=>Path.GetFileName(p)).Where(n=>!n.StartsWith('.')).Order().ToArray();
    /// <summary>
    /// エンジンの試験を兼ねるデモ。<c>tests</c> の下で、<c>game.json</c> の <c>template</c> が <c>Demo</c> のフォルダー。
    /// 写しを作らず元の場所を開くので、編集はエンジンの試験に反映される。同じ名前のゲームがあれば、そちらを優先して出さない。
    /// </summary>
    public DemoInfo[] Demos(){
        if(!Directory.Exists(this.DemosRoot)){return [];}
        return Directory.EnumerateDirectories(this.DemosRoot).Where(Dir=>File.Exists(Path.Combine(Dir,"game.json"))).Select(Dir=>Path.GetFileName(Dir)).Where(this.IsDemo).Order(StringComparer.Ordinal)
            .Select(Name=>new DemoInfo(Name,ReadManifest(Path.Combine(this.DemosRoot,Name)).Title??Name)).ToArray();
    }
    public bool IsDemo(string Name)=>this.IsDemoDirectory(this.GameDirectory(Name));
    private bool IsDemoDirectory(string Dir)=>Path.GetDirectoryName(Dir)==this.DemosRoot;
    private static (string? Template,string? Title) ReadManifest(string Dir){
        using var Manifest=JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir,"game.json")));
        var Title=Manifest.RootElement.TryGetProperty("title",out var Value)?Value.GetString():null;
        return (Manifest.RootElement.GetProperty("template").GetString(),Title);
    }
    public string GameDirectory(string Name){
        if(string.IsNullOrWhiteSpace(Name)||Name.Trim()!=Name||Name.Length>80
            ||Name.Any(c=>!char.IsLetterOrDigit(c)&&c!=' '&&c!='-'&&c!='_')
            ||System.Text.RegularExpressions.Regex.IsMatch(Name,@"^(CON|PRN|AUX|NUL|(?:COM|LPT)[0-9])$",System.Text.RegularExpressions.RegexOptions.IgnoreCase)){
            throw new ArgumentException("ゲーム名には文字、数字、空白、ハイフン、下線を使用してください。");
        }
        var Dir=Path.Combine(this.GamesRoot,Name);
        if(!Directory.Exists(Dir)){
            var Demo=Path.Combine(this.DemosRoot,Name);
            if(File.Exists(Path.Combine(Demo,"game.json"))&&ReadManifest(Demo).Template==DemoTemplate){Dir=Demo;}
        }
        if(Directory.Exists(Dir)&&!PathIsOrdinary(Dir)){throw new IOException("ゲームのルートは通常のフォルダーにしてください。");}
        return Dir;
    }
    public GameInfo Create(string Name,string Template){
        if(!this.Templates.Contains(Template)){throw new ArgumentException("未知のテンプレートです。");}
        var Destination=this.GameDirectory(Name);
        if(Directory.Exists(Destination)||File.Exists(Destination)){throw new IOException("同名のゲームが存在します。");}
        var Stage=Directory.CreateDirectory(Path.Combine(this.GamesRoot,".creating-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            var Feed=Path.Combine(this.EngineRoot,".artifacts","packages");
            var Version=this.AvailableSdkVersion();
            GameProjectGenerator.Generate(Path.Combine(this.EngineRoot,"Templates",Template),Stage,Name,Version,Feed,Template);
            if(Template=="TopDown"){TemplateAssets.ApplyTopDownCollision(Stage);}
            File.Copy(Path.Combine(this.EngineRoot,"global.json"),Path.Combine(Stage,"global.json"));
            // A generated game may live under the engine checkout. It needs the package's build imports only.
            File.WriteAllText(Path.Combine(Stage,"Directory.Build.props"),GameProjectUpgrade.CreateBuildProps());
            File.WriteAllText(Path.Combine(Stage,"Directory.Build.targets"),"<Project />");
            File.WriteAllText(Path.Combine(Stage,".gitignore"),"bin/\nobj/\n.cge/\n.aige.local.props\n.authoring.lock\n");
            File.WriteAllText(Path.Combine(Stage,"game.json"),JsonSerializer.Serialize(new { template=Template }));
            File.Delete(Path.Combine(Stage,"nuget.config"));
            TemplateAssets.Configure(Stage,this.EngineRoot,this.AssetRoot==null?null:Path.Combine(this.AssetRoot,Template));
            Directory.Move(Stage,Destination);
        }finally{
            if(Directory.Exists(Stage)){
                Directory.Delete(Stage,true);
            }
        }
        return this.Inspect(Name);
    }
    private string AvailableSdkVersion(){
        var Version=XDocument.Load(Path.Combine(this.EngineRoot,"build","CSharpGameEngine.Version.props")).Descendants("AigeSdkVersion").Single().Value;
        if(Version.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
            !File.Exists(Path.Combine(this.EngineRoot,".artifacts","packages",$"AIGameEngine.Sdk.{Version}.nupkg"))){
            throw new FileNotFoundException("ゲーム SDK を生成してください。dotnet pack packaging/Sdk/Sdk.csproj -c Release");
        }
        return Version;
    }
    public string UpgradeGameSdk(string Name){
        if(this.IsDemo(Name)){throw new InvalidOperationException("デモはエンジンのソースを直接使うので、SDK の更新は要りません。");}
        var Version=this.AvailableSdkVersion();
        var Directory=this.Open(Name);
        var Cache=System.IO.Directory.CreateDirectory(Path.Combine(Directory,".cge"));
        using var BuildLease=OpenBuildLock(Path.Combine(Cache.FullName,"build.lock"));
        using var EditLease=new FileStream(Path.Combine(Directory,".authoring.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        GameProjectUpgrade.Apply(Directory,Name,Version);
        return Version;
    }
    public void BindAssets(string Name){
        if(this.IsDemo(Name)){throw new InvalidOperationException("デモはテンプレートの素材を使いません。");}
        var Dir=this.Open(Name);
        if(this.AssetRoot==null){throw new InvalidOperationException("--assets にテンプレート素材の親フォルダーを指定してください。");}
        var Template=Path.Combine(this.AssetRoot,this.TemplateOf(Dir));
        if(!Directory.Exists(Path.Combine(Template,"Assets"))){throw new DirectoryNotFoundException(Template);}
        TemplateAssets.Configure(Dir,this.EngineRoot,Template);
    }
    public GameInfo ImportArchive(Stream Archive,CancellationToken Token=default,IProgress<int>? Progress=null){
        var Stage=Path.GetFullPath(Path.Combine(this.GamesRoot,".importing-"+Guid.NewGuid().ToString("N")));
        if(Path.GetDirectoryName(Stage)!=Path.TrimEndingDirectorySeparator(this.GamesRoot)){throw new IOException("展開先を作成できません。");}
        Directory.CreateDirectory(Stage);
        try{
            var Name=GameArchive.Extract(Archive,Stage,Token,Progress);
            var Destination=this.GameDirectory(Name);
            if(Directory.Exists(Destination)||File.Exists(Destination)){throw new IOException("同名のゲームが存在します。");}
            var Template=this.TemplateOf(Stage);
            var Source=this.AssetRoot!=null&&Directory.Exists(Path.Combine(this.AssetRoot,Template,"Assets"))
                ?Path.Combine(this.AssetRoot,Template)
                :Directory.Exists(Path.Combine(Stage,"Assets"))?Destination:null;
            TemplateAssets.Configure(Stage,this.EngineRoot,Source);
            Token.ThrowIfCancellationRequested();
            Directory.Move(Stage,Destination);
            return this.Inspect(Name);
        }finally{
            if(Directory.Exists(Stage)){Directory.Delete(Stage,true);}
        }
    }
    public GameInfo Inspect(string Name){
        var Dir=this.Open(Name);
        var Files=new List<string>();
        void Visit(string Folder){
            foreach(var PathName in Directory.EnumerateFileSystemEntries(Folder)){
                if(!PathIsOrdinary(PathName)){continue;}
                if(Directory.Exists(PathName)){
                    if(Path.GetFileName(PathName) is "bin" or "obj" or "Assets" or "Generated"||Path.GetFileName(PathName).StartsWith('.')){continue;}
                    Visit(PathName);
                }else{
                    var Relative=Path.GetRelativePath(Dir,PathName).Replace('\\','/');
                    if(IsDocument(Relative)){Files.Add(Relative);}
                }
            }
        }
        Visit(Dir);
        return new(Name,this.TemplateOf(Dir),Files.Order().ToArray(),this.AssetsAvailable(Dir));
    }
    public Document Read(string Name,string Relative){
        var PathName=this.DocumentPath(Name,Relative);
        var Bytes=File.ReadAllBytes(PathName);
        using var Reader=new StreamReader(new MemoryStream(Bytes),Encoding.UTF8,true);
        return new(Relative,Reader.ReadToEnd(),Convert.ToHexString(SHA256.HashData(Bytes)));
    }
    /// <summary>画面の文字の改行を、元のファイルと同じ形にそろえる。</summary>
    public static string WithBreaksOf(string Original,string Text){
        var Break=Original.IndexOfAny(['\r','\n']);
        if(Break<0){return Text.ReplaceLineEndings("\n");}
        if(Original.AsSpan(Break).StartsWith("\r\n")){return Text.ReplaceLineEndings("\r\n");}
        return Text.ReplaceLineEndings(Original[Break].ToString());
    }
    public Document Save(string Name,string Relative,string Text,string Revision){
        var PathName=this.DocumentPath(Name,Relative);
        var Folder=Directory.CreateDirectory(Path.GetDirectoryName(PathName)!).FullName;
        using var Lock=new FileStream(Path.Combine(this.Open(Name),".authoring.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        var Actual=File.Exists(PathName)?this.Read(Name,Relative).Revision:"new";
        if(Actual!=Revision){throw new IOException("他の編集が保存されています。再読込して変更を統合してください。");}
        if(Relative.EndsWith(".json",StringComparison.OrdinalIgnoreCase)){using var Parsed=JsonDocument.Parse(Text);}
        var Temporary=Path.Combine(Folder,"."+Guid.NewGuid().ToString("N")+".tmp");
        try{
            File.WriteAllText(Temporary,Text,new UTF8Encoding(false));
            File.Move(Temporary,PathName,true);
        }finally{File.Delete(Temporary);}
        return this.Read(Name,Relative);
    }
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
        return File.Exists(PathName)?PathName:null;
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
        using var Lease=OpenBuildLock(Path.Combine(Directory.CreateDirectory(Path.Combine(Dir,".cge")).FullName,"build.lock"));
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
        if(Target is not ("Windows" or "Android" or "Browser")){throw new ArgumentException("Windows、Android、Browser からビルド対象を選んでください。",nameof(Target));}
        if(Aot&&Target=="Windows"){throw new ArgumentException("AOT 構成は Android とブラウザーで利用できます。",nameof(Target));}
        if(Target=="Windows"&&!OperatingSystem.IsWindows()){throw new PlatformNotSupportedException("Windows 版のゲームと D3D12 ランタイムのビルドには Windows が必要です。");}
        var Dir=this.Open(Name);
        if(Target!="Windows"&&this.IsDemoDirectory(Dir)){throw new InvalidOperationException("デモは Windows で動かしてください。");}
        if(!this.AssetsAvailable(Dir)){throw new IOException("テンプレートの素材を登録してください。");}
        var Cache=Directory.CreateDirectory(Path.Combine(Dir,".cge"));
        using var Lease=OpenBuildLock(Path.Combine(Cache.FullName,"build.lock"));
        if(Recompile){RemoveCompiled(Name,Dir,Target);}
        var Info=new ProcessStartInfo("dotnet"){WorkingDirectory=Dir,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,CreateNoWindow=true};
        Info.Environment["DOTNET_CLI_FORCE_UTF8_ENCODING"]="1";
        // コンパイラーだけは常駐させる。2 回目からのコンパイルが 4 分の 1 ほどの時間になる。解析器の dll は写しを読むので、つかまない。
        // 実測に合わせた最適化のやり直しは、数回しかコンパイルしないうちは、かえって CPU を使う。編集中のコンパイラーと同じく切る。
        Info.Environment.TryAdd("DOTNET_TieredPGO","0");
        // MSBuild は常駐させない。タスクの dll をつかみ、出力の終わりも待てなくなる。
        foreach(var Arg in new[]{Target=="Browser"?"publish":"build",Name+".csproj","-nodeReuse:false","--nologo","--tl:off"}){Info.ArgumentList.Add(Arg);}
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
        var Freshness=Live?new BuildFreshness(this,Name,LivePlatform.Browser):Target=="Windows"&&!Release?new BuildFreshness(this,Name):null;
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
        var Out=Child.StandardOutput.ReadToEndAsync();
        var Error=Child.StandardError.ReadToEndAsync();
        try{await Child.WaitForExitAsync(Token);}catch(OperationCanceledException){if(!Child.HasExited){Child.Kill(true);}await Child.WaitForExitAsync();throw;}
        if(Child.ExitCode==0&&Freshness!=null){
            var Made=Built()??throw new FileNotFoundException("ビルドしたゲームの dll がありません。");
            // 設定が変わったかもしれないので、常駐するコンパイラーの引数は取り直す。
            File.Delete(LiveCompiler.CapturedMark(Dir,Live?LivePlatform.Browser:LivePlatform.Windows));
            // 取り込む場所が分からないときは記録を残さず、次も普通のビルドにする。
            if(await TakenSources(Freshness,Dir,Name,Live,Token) is { } Taken){Freshness.Finish(Before!,Made,Taken);}
        }
        return new(Child.ExitCode,await Out+await Error);
    }
    /// <summary>シーンから作るデータを、ファイルの時刻によらず作り直させる。環境変数で渡すと、参照するエンジンの作り方は変わらない。</summary>
    private const string ForceCook="CgeForceSceneCook";
    /// <summary>設定が、決まったフォルダーの外から取り込む場所を MSBuild に尋ねる。分からなければ null。</summary>
    private static async Task<BuildFreshness.Source[]?> TakenSources(BuildFreshness Freshness,string Dir,string Name,bool Live,CancellationToken Token){
        var Sources=Freshness.Sources();
        var Settings=Live?BrowserLiveSettings:[];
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
        await AskMsBuild(Path.Combine(Dir,Name+".csproj"),[..Live?BrowserLiveSettings:[],"-t:Clean","-v:q"],Token);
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
            if(Item is not DirectoryInfo {Name:"cge-content"} Content){return [Item];}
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
        return Child.ExitCode==0?await Out:null;
    }
    public void SaveRefactoring(string Name,IReadOnlyList<(Document Before,string After)> Changes){
        if(Changes.Any(C=>!C.Before.Path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase))){
            throw new IOException("リファクタリングの対象は C# ファイルです。");
        }
        this.SaveChanges(Name,Changes);
    }
    public void SaveChanges(string Name,IReadOnlyList<(Document Before,string After)> Changes){
        using var Lease=new FileStream(Path.Combine(this.Open(Name),".authoring.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        var Staged=new List<(string Path,string Temp,string? Backup)>();
        int Applied=0;
        try{
            var Paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var Change in Changes){
                var PathName=this.DocumentPath(Name,Change.Before.Path);
                var Revision=File.Exists(PathName)?this.Read(Name,Change.Before.Path).Revision:"new";
                if(!Paths.Add(PathName)||Revision!=Change.Before.Revision){
                    throw new IOException("変更元のファイルが更新されています。読み直してください。 "+Change.Before.Path);
                }
                if(PathName.EndsWith(".json",StringComparison.OrdinalIgnoreCase)){using var Parsed=JsonDocument.Parse(Change.After);}
                Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
                var Temp=Path.Combine(Path.GetDirectoryName(PathName)!,"."+Guid.NewGuid().ToString("N"));
                Staged.Add((PathName,Temp,Revision=="new"?null:Temp+".bak"));
                File.WriteAllText(Temp,Change.After,new UTF8Encoding(false));
            }
            foreach(var FileEdit in Staged){
                if(FileEdit.Backup==null){File.Move(FileEdit.Temp,FileEdit.Path);}
                else{File.Replace(FileEdit.Temp,FileEdit.Path,FileEdit.Backup);}
                Applied++;
            }
        }catch{
            for(var Index=Applied-1;Index>=0;Index--){
                var Edit=Staged[Index];
                if(Edit.Backup==null){File.Delete(Edit.Path);}
                else{File.Move(Edit.Backup,Edit.Path,true);}
            }
            throw;
        }finally{
            foreach(var FileEdit in Staged){File.Delete(FileEdit.Temp);}
        }
        foreach(var FileEdit in Staged){if(FileEdit.Backup!=null){File.Delete(FileEdit.Backup);}}
    }
    /// <summary>ビルドの鍵。ほかでビルドしていれば null。</summary>
    internal static FileStream? TryBuildLock(string Cache){
        try{return OpenBuildLock(Path.Combine(Cache,"build.lock"));}
        catch(IOException){return null;}
    }
    private static FileStream OpenBuildLock(string PathName){
        try{return new FileStream(PathName,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
        catch(IOException E)when((E.HResult&0xffff) is 32 or 33){throw new IOException("このゲームは別のクライアントがビルド中です。",E);}
    }
    private string Open(string Name){
        var Dir=this.GameDirectory(Name);
        if(!File.Exists(Path.Combine(Dir,"game.json"))){throw new IOException("ゲームが見つかりません。");}
        return Dir;
    }
    /// <summary>デモと、素材を自分で持つゲーム（template が <see cref="OwnAssetsTemplate"/>）は、テンプレートの素材が要らない。</summary>
    private bool AssetsAvailable(string Dir)=>this.IsDemoDirectory(Dir)||ReadManifest(Dir).Template==OwnAssetsTemplate||TemplateAssets.Available(Dir);
    private string TemplateOf(string Dir){
        var Name=ReadManifest(Dir).Template;
        if(Name==DemoTemplate&&this.IsDemoDirectory(Dir)){return Name;}
        if(Name==OwnAssetsTemplate){return Name;}
        return GameProjectGenerator.TemplateNames.Contains(Name)?Name!:throw new IOException($"ゲーム「{Path.GetFileName(Dir)}」の game.json の template「{Name}」は使えません。Demo は tests の下のデモ専用です。素材を自分で持つゲームは Own にしてください。");
    }
    private static bool PathIsOrdinary(string Value)=>(File.GetAttributes(Value)&FileAttributes.ReparsePoint)==0;
    private static bool IsDocument(string Relative)=>Relative.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)
        ||(Relative.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)&&Relative.EndsWith(".json",StringComparison.OrdinalIgnoreCase))
        ||IsPlanning(Relative);
    /// <summary>企画書。ゲームの「企画」フォルダーの Markdown で、ビルドにも動きにも使わない。</summary>
    internal static bool IsPlanning(string Relative)=>Relative.StartsWith("企画/",StringComparison.Ordinal)&&Relative.EndsWith(".md",StringComparison.OrdinalIgnoreCase);
    private string DocumentPath(string Name,string Relative){
        Relative=Relative.Replace('\\','/');
        var Parts=Relative.Split('/');
        if(!IsDocument(Relative)||Parts.Any(p=>p.Length==0||p.StartsWith('.')||p.TrimEnd(' ','.')!=p||p.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
            ||new[]{"bin","obj","Assets","Generated"}.Contains(Parts[0],StringComparer.OrdinalIgnoreCase)){
            throw new ArgumentException("ゲーム内の C#、Scenes 以下の JSON、企画 以下の Markdown のどれかを指定してください。");
        }
        var Current=this.Open(Name);
        foreach(var Part in Parts){
            Current=Path.Combine(Current,Part);
            if(new FileInfo(Current).LinkTarget!=null){throw new IOException("リンク先の編集はできません。");}
        }
        return Current;
    }
}
