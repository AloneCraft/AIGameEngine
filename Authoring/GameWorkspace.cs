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
    internal static readonly string[] BrowserLiveSettings=["-p:Platform=Browser","-p:PublishTrimmed=false","-p:WasmEnableWebcil=false","-p:CompressionEnabled=false","-p:WasmFingerprintAssets=false"];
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

    private async Task<BuildResult> InvokeSdk(string Name,CancellationToken Token,string Target,bool LaunchAndroid=false,string? PublishDirectory=null,bool Aot=false,bool Release=false,bool Live=false){
        if(Target is not ("Windows" or "Android" or "Browser")){throw new ArgumentException("Windows、Android、Browser からビルド対象を選んでください。",nameof(Target));}
        if(Aot&&Target=="Windows"){throw new ArgumentException("AOT 構成は Android とブラウザーで利用できます。",nameof(Target));}
        if(Target=="Windows"&&!OperatingSystem.IsWindows()){throw new PlatformNotSupportedException("Windows 版のゲームと D3D12 ランタイムのビルドには Windows が必要です。");}
        var Dir=this.Open(Name);
        if(Target!="Windows"&&this.IsDemoDirectory(Dir)){throw new InvalidOperationException("デモは Windows で動かしてください。");}
        if(!this.AssetsAvailable(Dir)){throw new IOException("テンプレートの素材を登録してください。");}
        var Cache=Directory.CreateDirectory(Path.Combine(Dir,".cge"));
        using var Lease=OpenBuildLock(Path.Combine(Cache.FullName,"build.lock"));
        var Info=new ProcessStartInfo("dotnet"){WorkingDirectory=Dir,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,CreateNoWindow=true};
        Info.Environment["DOTNET_CLI_FORCE_UTF8_ENCODING"]="1";
        // コンパイラーだけは常駐させる。2 回目からのコンパイルが 4 分の 1 ほどの時間になる。解析器の dll は写しを読むので、つかまない。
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
        // Studio や MCP が次に「変更なし」を見分けられるように、始める前のファイルの様子を残す。
        var Freshness=Live?new BuildFreshness(this,Name,LivePlatform.Browser):Target=="Windows"&&!Release?new BuildFreshness(this,Name):null;
        var Before=Freshness?.Take();
        using var Child=Process.Start(Info)??throw new IOException("dotnet を起動できません。");
        using var Stopping=Child.KillWith(Token);
        var Out=Child.StandardOutput.ReadToEndAsync();
        var Error=Child.StandardError.ReadToEndAsync();
        try{await Child.WaitForExitAsync(Token);}catch(OperationCanceledException){if(!Child.HasExited){Child.Kill(true);}await Child.WaitForExitAsync();throw;}
        if(Child.ExitCode==0&&Freshness!=null){Freshness.Save(Before!,Live?this.BrowserLiveAssembly(Name)??throw new FileNotFoundException("発行したブラウザー版に、ゲームの dll がありません。"):Playtest.AssemblyPath(this,Name));}
        return new(Child.ExitCode,await Out+await Error);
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
        ||(Relative.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)&&Relative.EndsWith(".json",StringComparison.OrdinalIgnoreCase));
    private string DocumentPath(string Name,string Relative){
        Relative=Relative.Replace('\\','/');
        var Parts=Relative.Split('/');
        if(!IsDocument(Relative)||Parts.Any(p=>p.Length==0||p.StartsWith('.')||p.TrimEnd(' ','.')!=p||p.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
            ||new[]{"bin","obj","Assets","Generated"}.Contains(Parts[0],StringComparer.OrdinalIgnoreCase)){
            throw new ArgumentException("ゲーム内の C# または Scenes 以下の JSON を指定してください。");
        }
        var Current=this.Open(Name);
        foreach(var Part in Parts){
            Current=Path.Combine(Current,Part);
            if(new FileInfo(Current).LinkTarget!=null){throw new IOException("リンク先の編集はできません。");}
        }
        return Current;
    }
}
