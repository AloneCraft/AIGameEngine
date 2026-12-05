using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
namespace AIGameEngine.Authoring;
public sealed record GameInfo(string Name,string Template,string[]Files,bool AssetsAvailable);
public sealed record CompilerDiagnostic(string File,int Line,int Column,string Severity,string Code,string Message);
public sealed record BuildResult(int ExitCode,string Output){
    public CompilerDiagnostic[]Diagnostics{
        get{
            var Pattern=@"^(?<file>.+?)\((?<line>\d+),(?<col>\d+)(?:,\d+,\d+)?\):\s*(?<severity>error|warning)\s+(?<code>[A-Z]+\d+):\s*(?<message>.+?)(?:\s+\[[^\]]+\])?\r?$";
            return System.Text.RegularExpressions.Regex.Matches(this.Output,Pattern,System.Text.RegularExpressions.RegexOptions.Multiline)
                .Select(m=>new CompilerDiagnostic(m.Groups["file"].Value.Trim(),int.Parse(m.Groups["line"].Value),int.Parse(m.Groups["col"].Value),m.Groups["severity"].Value,m.Groups["code"].Value,m.Groups["message"].Value.Trim())).Distinct().ToArray();
        }
    }
}
public sealed partial class GameWorkspace{
    public string EngineRoot{get;}
    public string GamesRoot{get;}
    public string?AssetRoot{get;}
    public string?TemplateAssetDirectory(string Name)=>TemplateAssets.SourceDirectory(this.Open(Name));
    public IReadOnlyList<string>Templates=>GameProjectGenerator.TemplateNames;
    public string TemplateStartupScene(string Template){
        if(this.Templates.Contains(Template)){
            return GameProjectGenerator.StartupSceneOf(Template);
        }else{
            throw new ArgumentException("未知のテンプレートです。",nameof(Template));
        }
    }
    public GameWorkspace(string EngineRoot,string GamesRoot,string?AssetRoot){
        this.EngineRoot=Path.GetFullPath(EngineRoot);
        this.GamesRoot=Path.GetFullPath(GamesRoot);
        if(AssetRoot is null){
            this.AssetRoot=null;
        }else{
            this.AssetRoot=Path.GetFullPath(AssetRoot);
        }
        if(!File.Exists(Path.Combine(this.EngineRoot,"AIGameEngine.slnx"))){
            throw new DirectoryNotFoundException("AIGameEngine.slnx のあるエンジンフォルダーを指定してください。");
        }
        Directory.CreateDirectory(this.GamesRoot);
    }
    public string[]Games()=>Directory.EnumerateDirectories(this.GamesRoot)
        .Where(PathIsOrdinary).Where(p=>File.Exists(Path.Combine(p,"game.json")))
        .Select(p=>Path.GetFileName(p)).Where(n=>!n.StartsWith('.')).Order().ToArray();
    public string GameDirectory(string Name){
        if(string.IsNullOrWhiteSpace(Name)||Name.Trim()!=Name||Name.Length>80
            ||Name.Any(c=>!char.IsLetterOrDigit(c)&&c!=' '&&c!='-'&&c!='_')
            ||System.Text.RegularExpressions.Regex.IsMatch(Name,@"^(CON|PRN|AUX|NUL|(?:COM|LPT)[0-9])$",System.Text.RegularExpressions.RegexOptions.IgnoreCase)){
            throw new ArgumentException("ゲーム名には文字、数字、空白、ハイフン、下線を使用してください。");
        }
        var Dir=Path.Combine(this.GamesRoot,Name);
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
            File.WriteAllText(Path.Combine(Stage,"game.json"),JsonSerializer.Serialize(new{template=Template}));
            File.Delete(Path.Combine(Stage,"nuget.config"));
            string?選んだ値;
            if(this.AssetRoot==null){
                選んだ値=null;
            }else{
                選んだ値=Path.Combine(this.AssetRoot,Template);
            }
            TemplateAssets.Configure(Stage,this.EngineRoot,選んだ値);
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
            throw new FileNotFoundException("ゲーム SDK を生成してください。dotnet pack AIGameEngine.Sdk/AIGameEngine.Sdk.csproj -c Release");
        }
        return Version;
    }
    public string UpgradeGameSdk(string Name){
        var Version=this.AvailableSdkVersion();
        var Directory=this.Open(Name);
        var Cache=System.IO.Directory.CreateDirectory(Path.Combine(Directory,".cge"));
        using var BuildLease=OpenBuildLock(Path.Combine(Cache.FullName,"build.lock"));
        using var EditLease=new FileStream(Path.Combine(Directory,".authoring.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        GameProjectUpgrade.Apply(Directory,Name,Version);
        return Version;
    }
    public bool EnableDestruction(string Name){
        var Directory=this.Open(Name);
        var Cache=System.IO.Directory.CreateDirectory(Path.Combine(Directory,".cge"));
        using var BuildLease=OpenBuildLock(Path.Combine(Cache.FullName,"build.lock"));
        using var EditLease=new FileStream(Path.Combine(Directory,".authoring.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        var ProjectPath=Path.Combine(Directory,Name+".csproj");
        if(!PathIsOrdinary(ProjectPath)){throw new IOException("プロジェクトファイルのリンク先は変更できません。");}
        return GameProjectUpgrade.EnableDestruction(ProjectPath);
    }
    public void BindAssets(string Name){
        var Dir=this.Open(Name);
        if(this.AssetRoot==null){throw new InvalidOperationException("--assets にテンプレート素材の親フォルダーを指定してください。");}
        var Template=Path.Combine(this.AssetRoot,TemplateOf(Dir));
        if(!Directory.Exists(Path.Combine(Template,"Assets"))){throw new DirectoryNotFoundException(Template);}
        TemplateAssets.Configure(Dir,this.EngineRoot,Template);
    }
    public GameInfo ImportArchive(Stream Archive,CancellationToken Token=default,IProgress<int>?Progress=null){
        var Stage=Path.GetFullPath(Path.Combine(this.GamesRoot,".importing-"+Guid.NewGuid().ToString("N")));
        if(Path.GetDirectoryName(Stage)!=Path.TrimEndingDirectorySeparator(this.GamesRoot)){throw new IOException("展開先を作成できません。");}
        Directory.CreateDirectory(Stage);
        try{
            var Name=GameArchive.Extract(Archive,Stage,Token,Progress);
            var Destination=this.GameDirectory(Name);
            if(Directory.Exists(Destination)||File.Exists(Destination)){throw new IOException("同名のゲームが存在します。");}
            var Template=TemplateOf(Stage);
            string?Source;
            if(this.AssetRoot!=null&&Directory.Exists(Path.Combine(this.AssetRoot,Template,"Assets"))){
                Source=Path.Combine(this.AssetRoot,Template);
            }else if(Directory.Exists(Path.Combine(Stage,"Assets"))){
                Source=Destination;
            }else{
                Source=null;
            }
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
                    if(Path.GetFileName(PathName)is"bin"or"obj"or"Assets"or"Generated"||Path.GetFileName(PathName).StartsWith('.')){continue;}
                    Visit(PathName);
                }else{
                    var Relative=Path.GetRelativePath(Dir,PathName).Replace('\\','/');
                    if(IsDocument(Relative)){Files.Add(Relative);}
                }
            }
        }
        Visit(Dir);
        return new(Name,TemplateOf(Dir),Files.Order().ToArray(),TemplateAssets.Available(Dir));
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
        string Actual;
        if(File.Exists(PathName)){
            Actual=this.Read(Name,Relative).Revision;
        }else{
            Actual="new";
        }
        if(Actual!=Revision){throw new IOException("他の編集が保存されています。再読込して変更を統合してください。");}
        if(Relative.EndsWith(".json",StringComparison.OrdinalIgnoreCase)){using var Parsed=JsonDocument.Parse(Text);}
        var Temporary=Path.Combine(Folder,"."+Guid.NewGuid().ToString("N")+".tmp");
        try{
            File.WriteAllText(Temporary,Text,new UTF8Encoding(false));
            File.Move(Temporary,PathName,true);
        }finally{File.Delete(Temporary);}
        return this.Read(Name,Relative);
    }
    public Task<BuildResult>Build(string Name,CancellationToken Token=default,string Target="Windows")=>
        this.Build(Name,Token,Target,Aot:false);
    public Task<BuildResult>Build(string Name,CancellationToken Token,string Target,bool Aot)=>
        this.InvokeSdk(Name,Token,Target,Aot:Aot);
    public Task<BuildResult>DeployAndroid(string Name,CancellationToken Token=default)=>
        this.DeployAndroid(Name,Token,Aot:false);
    public Task<BuildResult>DeployAndroid(string Name,CancellationToken Token,bool Aot)=>
        this.DeployAndroid(Name,Token,Aot,Vulkan:false);
    public Task<BuildResult>DeployAndroid(string Name,CancellationToken Token,bool Aot,bool Vulkan){
        string 選んだ値;
        if(Vulkan){
            選んだ値="AndroidVulkan";
        }else{
            選んだ値="Android";
        }
        return this.InvokeSdk(Name,Token,選んだ値,LaunchAndroid:true,Aot:Aot);
    }
    public Task<BuildResult>PublishBrowserPreview(string Name,string Output,CancellationToken Token=default)=>
        this.PublishBrowserPreview(Name,Output,Token,Aot:false);
    public Task<BuildResult>PublishBrowserPreview(string Name,string Output,CancellationToken Token,bool Aot)=>
        this.InvokeSdk(Name,Token,"Browser",PublishDirectory:Output,Aot:Aot);
    private async Task<BuildResult>InvokeSdk(string Name,CancellationToken Token,string Target,bool LaunchAndroid=false,string?PublishDirectory=null,bool Aot=false){
        bool Vulkan=Target=="AndroidVulkan";
        if(Vulkan){Target="Android";}
        if(Target is not("Windows"or"Android"or"Browser")){throw new ArgumentException("Windows、Android、AndroidVulkan、Browser からビルド対象を選んでください。",nameof(Target));}
        if(Aot&&Target=="Windows"){throw new ArgumentException("AOT 構成は Android とブラウザーで利用できます。",nameof(Target));}
        if(!OperatingSystem.IsWindows()){throw new PlatformNotSupportedException("現在のゲーム SDK と D3D12 ランタイムのビルドには Windows が必要です。");}
        var Dir=this.Open(Name);
        if(!TemplateAssets.Available(Dir)){throw new IOException("テンプレートの素材を登録してください。");}
        var Cache=Directory.CreateDirectory(Path.Combine(Dir,".cge"));
        using var Lease=OpenBuildLock(Path.Combine(Cache.FullName,"build.lock"));
        var Info=new ProcessStartInfo("dotnet"){WorkingDirectory=Dir,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,CreateNoWindow=true};
        Info.Environment["DOTNET_CLI_FORCE_UTF8_ENCODING"]="1";
        Info.Environment.Remove("OPENAI_API_KEY");
        string 選んだ値2;
        if(Target=="Browser"){
            選んだ値2="publish";
        }else{
            選んだ値2="build";
        }
        foreach(var Arg in new[]{選んだ値2,Name+".csproj","--disable-build-servers","--nologo","--tl:off"}){Info.ArgumentList.Add(Arg);}
        string 選んだ値3;
        if(Vulkan){
            選んだ値3="AndroidVulkan";
        }else{
            選んだ値3=Target;
        }
        string 選んだ値;
        if(Aot){
            選んだ値="Aot";
        }else{
            選んだ値="";
        }
        var IndexFlavor=選んだ値3+選んだ値;
        File.Delete(Path.Combine(Directory.CreateDirectory(Path.Combine(Cache.FullName,"inspector")).FullName,IndexFlavor+".index"));
        Info.ArgumentList.Add("-p:CgeStudioIndexFlavor="+IndexFlavor);
        if(Target!="Windows"){Info.ArgumentList.Add("-p:Platform="+Target);}
        if(Aot){
            Info.ArgumentList.Add("-c");
            Info.ArgumentList.Add("Release");
            Info.ArgumentList.Add("-p:RunAOTCompilation=true");
            if(Target=="Android"){Info.ArgumentList.Add("-p:AndroidEnableProfiledAot=false");}
        }
        if(Vulkan){
            Info.ArgumentList.Add("-p:CgeAndroidVulkanShaders=true");
            Info.ArgumentList.Add("-p:CgeAndroidVulkanDefault=true");
            string 選んだ値6;
            if(LaunchAndroid){
                選んだ値6="-t:CgeRunAndroidVulkan";
            }else{
                選んだ値6="-t:CgeBuildAndroidVulkan";
            }
            Info.ArgumentList.Add(選んだ値6);
        }else if(LaunchAndroid){Info.ArgumentList.Add("-t:Run");}
        if(PublishDirectory!=null){Info.ArgumentList.Add("-o");Info.ArgumentList.Add(PublishDirectory);}
        using var Child=Process.Start(Info)??throw new IOException("dotnet を起動できません。");
        var Out=Child.StandardOutput.ReadToEndAsync();
        var Error=Child.StandardError.ReadToEndAsync();
        try{await Child.WaitForExitAsync(Token);}catch(OperationCanceledException){if(!Child.HasExited){Child.Kill(true);}await Child.WaitForExitAsync();throw;}
        var Output=await Out+await Error;
        string 選んだ値4;
        if(LaunchAndroid){
            選んだ値4="CgeRunAndroidVulkan";
        }else{
            選んだ値4="CgeBuildAndroidVulkan";
        }
        if(Vulkan&&Child.ExitCode!=0&&Output.Contains("MSB4057",StringComparison.Ordinal)&&
            Output.Contains(選んだ値4,StringComparison.Ordinal)){
            Output="このゲームの SDK は Android · Vulkan に対応していません。Studio の設定から SDK を更新してください。"+Environment.NewLine+Output;
        }
        return new(Child.ExitCode,Output);
    }
    public void SaveRefactoring(string Name,IReadOnlyList<(Document Before,string After)>Changes){
        if(Changes.Any(C=>!C.Before.Path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase))){
            throw new IOException("リファクタリングの対象は C# ファイルです。");
        }
        this.SaveChanges(Name,Changes);
    }
    public void SaveChanges(string Name,IReadOnlyList<(Document Before,string After)>Changes){
        using var Lease=new FileStream(Path.Combine(this.Open(Name),".authoring.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        var Staged=new List<(string Path,string Temp,string?Backup)>();
        int Applied=0;
        try{
            var Paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var Change in Changes){
                var PathName=this.DocumentPath(Name,Change.Before.Path);
                string Revision;
                if(File.Exists(PathName)){
                    Revision=this.Read(Name,Change.Before.Path).Revision;
                }else{
                    Revision="new";
                }
                if(!Paths.Add(PathName)||Revision!=Change.Before.Revision){
                    throw new IOException("変更元のファイルが更新されています。読み直してください。 "+Change.Before.Path);
                }
                if(PathName.EndsWith(".json",StringComparison.OrdinalIgnoreCase)){using var Parsed=JsonDocument.Parse(Change.After);}
                Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
                var Temp=Path.Combine(Path.GetDirectoryName(PathName)!,"."+Guid.NewGuid().ToString("N"));
                string?選んだ値5;
                if(Revision=="new"){
                    選んだ値5=null;
                }else{
                    選んだ値5=Temp+".bak";
                }
                Staged.Add((PathName,Temp,選んだ値5));
                File.WriteAllText(Temp,Change.After,new UTF8Encoding(false));
            }
            foreach(var FileEdit in Staged){
                if(FileEdit.Backup==null){File.Move(FileEdit.Temp,FileEdit.Path);}else{File.Replace(FileEdit.Temp,FileEdit.Path,FileEdit.Backup);}
                Applied++;
            }
        }catch{
            for(var Index=Applied-1;Index>=0;Index--){
                var Edit=Staged[Index];
                if(Edit.Backup==null){File.Delete(Edit.Path);}else{File.Move(Edit.Backup,Edit.Path,true);}
            }
            throw;
        }finally{
            foreach(var FileEdit in Staged){File.Delete(FileEdit.Temp);}
        }
        foreach(var FileEdit in Staged){if(FileEdit.Backup!=null){File.Delete(FileEdit.Backup);}}
    }
    private static FileStream OpenBuildLock(string PathName){
        try{return new FileStream(PathName,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}catch(IOException E)when((E.HResult&0xffff)is 32 or 33){throw new IOException("このゲームは別のクライアントがビルド中です。",E);}
    }
    private string Open(string Name){
        var Dir=this.GameDirectory(Name);
        if(!File.Exists(Path.Combine(Dir,"game.json"))){throw new IOException("ゲームが見つかりません。");}
        return Dir;
    }
    private static string TemplateOf(string Dir){
        using var Manifest=JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir,"game.json")));
        var Name=Manifest.RootElement.GetProperty("template").GetString();
        if(GameProjectGenerator.TemplateNames.Contains(Name)){
            return Name!;
        }else{
            throw new IOException("ゲームのテンプレートが不明です。");
        }
    }
    private static bool PathIsOrdinary(string Value)=>(File.GetAttributes(Value)&FileAttributes.ReparsePoint)==0;
    private static bool IsDocument(string Relative)=>Relative.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)
        ||Relative.EndsWith(".md",StringComparison.OrdinalIgnoreCase)
        ||SceneEditing.IsPartPath(Relative)
        ||(Relative.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)&&Relative.EndsWith(".json",StringComparison.OrdinalIgnoreCase));
    private string DocumentPath(string Name,string Relative){
        Relative=Relative.Replace('\\','/');
        var Parts=Relative.Split('/');
        if(!IsDocument(Relative)||Parts.Any(p=>p.Length==0||p.StartsWith('.')||p.TrimEnd(' ','.')!=p||p.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
            ||new[]{"bin","obj","Assets","Generated"}.Contains(Parts[0],StringComparer.OrdinalIgnoreCase)){
            throw new ArgumentException("ゲーム内の C#、Markdown、シーン JSON、部品ファイルのいずれかを指定してください。");
        }
        var Current=this.Open(Name);
        foreach(var Part in Parts){
            Current=Path.Combine(Current,Part);
            if(new FileInfo(Current).LinkTarget!=null){throw new IOException("リンク先の編集はできません。");}
        }
        return Current;
    }
}
