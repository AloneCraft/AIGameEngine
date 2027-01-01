using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AIGameEngine.ProjectTemplates;

namespace AIGameEngine.Authoring;

/// <summary>エンジンに付いているデモ。<paramref name="Title"/> は、何を見せるデモか。</summary>
public sealed record DemoInfo(string Name,string Title);
public sealed record GameInfo(string Name,string Template,string[] Files,bool AssetsAvailable);
public sealed record CompilerDiagnostic(string File,int Line,int Column,string Severity,string Code,string Message);
public sealed partial record BuildResult(int ExitCode,string Output){
    [GeneratedRegex(@"^(?<file>.+?)\((?<line>\d+),(?<col>\d+)(?:,\d+,\d+)?\):\s*(?<severity>error|warning)\s+(?<code>[A-Z]+\d+):\s*(?<message>.+?)(?:\s+\[[^\]]+\])?\r?$",RegexOptions.Multiline)]
    private static partial Regex DiagnosticPattern();
    public CompilerDiagnostic[] Diagnostics{
        get{
            return DiagnosticPattern().Matches(this.Output)
                .Select(Match=>new CompilerDiagnostic(Match.Groups["file"].Value.Trim(),int.Parse(Match.Groups["line"].Value),int.Parse(Match.Groups["col"].Value),Match.Groups["severity"].Value,Match.Groups["code"].Value,Match.Groups["message"].Value.Trim())).Distinct().ToArray();
        }
    }
}

public sealed partial class GameWorkspace{
    private const string DemoTemplate="Demo";
    private const string OwnAssetsTemplate="Own";
    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|(?:COM|LPT)[0-9])$",RegexOptions.IgnoreCase)]
    private static partial Regex ReservedDeviceNamePattern();
    private string DemosRoot=>Path.Combine(this.EngineRoot,"tests");
    public string EngineRoot{get;}
    public string GamesRoot{get;}
    public string? AssetRoot{get;}
    public string? TemplateAssetDirectory(string Name)=>TemplateAssets.SourceDirectory(this.Open(Name));
    public IReadOnlyList<string> Templates=>GameProjectGenerator.TemplateNames;
    public GameWorkspace(string EngineRoot,string GamesRoot,string? AssetRoot){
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
    public string[] Games()=>Directory.EnumerateDirectories(this.GamesRoot)
        .Where(PathIsOrdinary).Where(Dir=>File.Exists(Path.Combine(Dir,"game.json")))
        .Select(Dir=>Path.GetFileName(Dir)).Where(Name=>!Name.StartsWith('.')).Order().ToArray();
    /// <summary>
    /// エンジンの試験を兼ねるデモ。<c>tests</c> の下で、<c>game.json</c> の <c>template</c> が <c>Demo</c> のフォルダー。
    /// 写しを作らず元の場所を開くので、編集はエンジンの試験に反映される。同じ名前のゲームがあれば、そちらを優先して出さない。
    /// </summary>
    public DemoInfo[] Demos(){
        var Result=new List<DemoInfo>();
        var Seen=new HashSet<string>(StringComparer.Ordinal);
        if(Directory.Exists(this.GamesRoot)){
            foreach(var Dir in Directory.EnumerateDirectories(this.GamesRoot).Where(PathIsOrdinary).Where(Dir=>File.Exists(Path.Combine(Dir,"game.json"))).Order(StringComparer.Ordinal)){
                var Name=Path.GetFileName(Dir);
                if(Name.StartsWith('.')){continue;}
                var Manifest=ReadManifest(Dir);
                if(Manifest.Demo&&Seen.Add(Name)){Result.Add(new(Name,Manifest.Title??Name));}
            }
        }
        if(Directory.Exists(this.DemosRoot)){
            foreach(var Dir in Directory.EnumerateDirectories(this.DemosRoot).Where(Dir=>File.Exists(Path.Combine(Dir,"game.json"))).Order(StringComparer.Ordinal)){
                var Name=Path.GetFileName(Dir);
                if(this.IsDemo(Name)&&Seen.Add(Name)){Result.Add(new(Name,ReadManifest(Dir).Title??Name));}
            }
        }
        return Result.ToArray();
    }
    public bool IsDemo(string Name)=>this.IsDemoDirectory(this.GameDirectory(Name));
    private bool IsDemoDirectory(string Dir)=>Path.GetDirectoryName(Dir)==this.DemosRoot;
    private static (string? Template,string? Title,bool Demo) ReadManifest(string Dir){
        using var Manifest=JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir,"game.json")));
        string? Title=null;
        if(Manifest.RootElement.TryGetProperty("title",out var Value)){Title=Value.GetString();}
        var Demo=Manifest.RootElement.TryGetProperty("demo",out var DemoValue)&&DemoValue.ValueKind==JsonValueKind.True;
        return (Manifest.RootElement.GetProperty("template").GetString(),Title,Demo);
    }
    public string GameDirectory(string Name){
        if(string.IsNullOrWhiteSpace(Name)||Name.Trim()!=Name||Name.Length>80
            ||Name.Any(Ch=>!char.IsLetterOrDigit(Ch)&&Ch!=' '&&Ch!='-'&&Ch!='_')
            ||ReservedDeviceNamePattern().IsMatch(Name)){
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
            GameProjectGenerator.Generate(Path.Combine(this.EngineRoot,"Templates",Template),Stage,Name,Template);
            if(Template=="TopDown"){TemplateAssets.ApplyTopDownCollision(Stage);}
            File.Copy(Path.Combine(this.EngineRoot,"global.json"),Path.Combine(Stage,"global.json"));
            // ゲームはエンジンのソースを直接使う。どこに置いても同じになるように、読み込む共通設定はここで決める。
            File.WriteAllText(Path.Combine(Stage,"Directory.Build.props"),GameProjectUpgrade.CreateBuildProps());
            File.WriteAllText(Path.Combine(Stage,"Directory.Build.targets"),GameProjectUpgrade.CreateBuildTargets());
            File.WriteAllText(Path.Combine(Stage,".gitignore"),"bin/\nobj/\n.cge/\n.aige.local.props\n.authoring.lock\n");
            File.WriteAllText(Path.Combine(Stage,"game.json"),JsonSerializer.Serialize(new{template=Template}));
            string? TemplateSource=null;
            if(this.AssetRoot!=null){TemplateSource=Path.Combine(this.AssetRoot,Template);}
            TemplateAssets.Configure(Stage,this.EngineRoot,TemplateSource);
            FolderMove.Run(Stage,Destination);
        }finally{
            if(Directory.Exists(Stage)){
                Directory.Delete(Stage,true);
            }
        }
        return this.Inspect(Name);
    }
    /// <returns>書き換える前の設定ファイルを控えたフォルダー（ゲームの <c>.cge</c> の中）。</returns>
    public string UseEngineSource(string Name){
        if(this.IsDemo(Name)){throw new InvalidOperationException("デモは、もともとエンジンのソースを直接使っています。");}
        var Dir=this.Open(Name);
        var Cache=Directory.CreateDirectory(Path.Combine(Dir,".cge"));
        using var BuildLease=WorkspaceLock.AcquireBuildLock(Path.Combine(Cache.FullName,"build.lock"));
        using var EditLease=WorkspaceLock.AcquireEditLock(Dir);
        var Backup=GameProjectUpgrade.Backup(Dir,Name);
        try{
            GameProjectUpgrade.Apply(Dir,Name);
            TemplateAssets.Configure(Dir,this.EngineRoot,TemplateAssets.SourceDirectory(Dir));
        }catch{
            // 何も書き換えていない失敗では、控えを残さない。
            if(GameProjectUpgrade.Unchanged(Dir,Backup)){Directory.Delete(Backup,true);}
            throw;
        }
        return Backup;
    }
    public void BindAssets(string Name){
        if(this.IsDemo(Name)){throw new InvalidOperationException("デモはテンプレートの素材を使いません。");}
        var Dir=this.Open(Name);
        var Template=this.TemplateOf(Dir);
        if(Template==OwnAssetsTemplate){throw new InvalidOperationException("このゲームは素材を自分で持つので、素材の接続は要りません。ゲームの Assets フォルダーに入れた素材を、そのまま使います。");}
        if(this.AssetRoot==null){throw new InvalidOperationException("素材フォルダーが指定されていません。テンプレートの素材を入れたフォルダーを指定してください（コマンドでは --assets）。");}
        if(!Directory.Exists(this.AssetRoot)){throw new DirectoryNotFoundException($"素材フォルダー「{this.AssetRoot}」はありません。");}
        var Source=Path.Combine(this.AssetRoot,Template);
        if(!Directory.Exists(Path.Combine(Source,"Assets"))){throw new DirectoryNotFoundException(this.MissingAssets(Template));}
        TemplateAssets.Configure(Dir,this.EngineRoot,Source);
    }
    /// <summary>素材を自分で持つゲーム。テンプレートの素材を接続しない。</summary>
    internal bool HasOwnAssets(string Name)=>!this.IsDemo(Name)&&this.TemplateOf(this.Open(Name))==OwnAssetsTemplate;
    private string MissingAssets(string Template){
        var Root=Path.TrimEndingDirectorySeparator(this.AssetRoot!);
        var Reason=$"素材フォルダー「{Root}」に、このゲーム（{Template}）の素材がありません。{Path.Combine(Template,"Assets")} を入れたフォルダーを指定してください。";
        if(string.Equals(Path.GetFileName(Root),Template,StringComparison.OrdinalIgnoreCase)&&Directory.Exists(Path.Combine(Root,"Assets"))){
            return Reason+$"指定したのは {Template} のフォルダーです。1 つ上のフォルダーを指定してください。";
        }
        return Reason+$"素材フォルダーは、テンプレート（{string.Join("、",GameProjectGenerator.TemplateNames)}）ごとのフォルダーを並べた場所です。";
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
            string? Source=null;
            if(this.AssetRoot!=null&&Directory.Exists(Path.Combine(this.AssetRoot,Template,"Assets"))){
                Source=Path.Combine(this.AssetRoot,Template);
            }else if(Directory.Exists(Path.Combine(Stage,"Assets"))){
                Source=Destination;
            }
            TemplateAssets.Configure(Stage,this.EngineRoot,Source);
            Token.ThrowIfCancellationRequested();
            FolderMove.Run(Stage,Destination);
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
    /// <summary>コンテンツブラウザに出すファイル。素材も含め、ビルドの出力、生成物、「.」で始まる物、リンク先は省く。</summary>
    internal string[] ContentFiles(string Name,CancellationToken Token){
        var Dir=this.Open(Name);
        var Files=new List<string>();
        Visit(Dir,"");
        return Files.ToArray();
        void Visit(string Folder,string Place){
            foreach(var Entry in new DirectoryInfo(Folder).EnumerateFileSystemInfos()){
                Token.ThrowIfCancellationRequested();
                if(Entry.Name.StartsWith('.')||(Entry.Attributes&FileAttributes.ReparsePoint)!=0){continue;}
                if(Entry is FileInfo){
                    Files.Add(Place+Entry.Name);
                }else if(Entry.Name is not ("bin" or "obj" or "Generated")){
                    Visit(Entry.FullName,Place+Entry.Name+"/");
                }
            }
        }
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
        if(GameProjectGenerator.TemplateNames.Contains(Name)){return Name!;}
        throw new IOException($"ゲーム「{Path.GetFileName(Dir)}」の game.json の template「{Name}」は使えません。Demo は tests の下のデモ専用です。素材を自分で持つゲームは Own にしてください。");
    }
    private static bool PathIsOrdinary(string Value)=>(File.GetAttributes(Value)&FileAttributes.ReparsePoint)==0;
}
