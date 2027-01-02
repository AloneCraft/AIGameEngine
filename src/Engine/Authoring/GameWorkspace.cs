using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AIGameEngine.ProjectTemplates;
using static AIGameEngine.Contracts.UiText;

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
            throw new DirectoryNotFoundException(T("AIGameEngine.slnx のあるエンジンフォルダーを指定してください。","Specify the engine folder that contains AIGameEngine.slnx.","Indique la carpeta del motor que contiene AIGameEngine.slnx.","请指定包含 AIGameEngine.slnx 的引擎文件夹。","AIGameEngine.slnx가 있는 엔진 폴더를 지정하세요."));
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
            throw new ArgumentException(T("ゲーム名には文字、数字、空白、ハイフン、下線を使用してください。","Use letters, digits, spaces, hyphens and underscores in the game name.","Use letras, dígitos, espacios, guiones y guiones bajos en el nombre del juego.","游戏名称请使用文字、数字、空格、连字符和下划线。","게임 이름에는 문자, 숫자, 공백, 하이픈, 밑줄을 사용하세요."));
        }
        var Dir=Path.Combine(this.GamesRoot,Name);
        if(!Directory.Exists(Dir)){
            var Demo=Path.Combine(this.DemosRoot,Name);
            if(File.Exists(Path.Combine(Demo,"game.json"))&&ReadManifest(Demo).Template==DemoTemplate){Dir=Demo;}
        }
        if(Directory.Exists(Dir)&&!PathIsOrdinary(Dir)){throw new IOException(T("ゲームのルートは通常のフォルダーにしてください。","The game root must be a normal folder.","La raíz del juego debe ser una carpeta normal.","游戏根目录必须是普通文件夹。","게임 루트는 일반 폴더여야 합니다."));}
        return Dir;
    }
    public GameInfo Create(string Name,string Template){
        if(!this.Templates.Contains(Template)){throw new ArgumentException(T("未知のテンプレートです。","Unknown template.","Plantilla desconocida.","未知模板。","알 수 없는 템플릿입니다."));}
        var Destination=this.GameDirectory(Name);
        if(Directory.Exists(Destination)||File.Exists(Destination)){throw new IOException(T("同名のゲームが存在します。","A game with the same name exists.","Ya existe un juego con ese nombre.","已存在同名游戏。","같은 이름의 게임이 있습니다."));}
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
        if(this.IsDemo(Name)){throw new InvalidOperationException(T("デモは、もともとエンジンのソースを直接使っています。","The demo already uses the engine source directly.","La demo ya usa directamente el código del motor.","演示本来就直接使用引擎源代码。","데모는 원래 엔진 소스를 직접 사용합니다."));}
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
        if(this.IsDemo(Name)){throw new InvalidOperationException(T("デモはテンプレートの素材を使いません。","The demo does not use template assets.","La demo no usa recursos de plantilla.","演示不使用模板素材。","데모는 템플릿 소재를 사용하지 않습니다."));}
        var Dir=this.Open(Name);
        var Template=this.TemplateOf(Dir);
        if(Template==OwnAssetsTemplate){throw new InvalidOperationException(T("このゲームは素材を自分で持つので、素材の接続は要りません。ゲームの Assets フォルダーに入れた素材を、そのまま使います。","This game owns its assets, so connecting assets is unnecessary. Assets in the game's Assets folder are used as they are.","Este juego tiene sus propios recursos; no hace falta conectarlos. Se usan los de la carpeta Assets del juego.","此游戏自带素材，无需连接素材。游戏 Assets 文件夹中的素材会直接使用。","이 게임은 소재를 직접 가지므로 소재 연결이 필요 없습니다. 게임의 Assets 폴더 소재를 그대로 사용합니다."));}
        if(this.AssetRoot==null){throw new InvalidOperationException(T("素材フォルダーが指定されていません。テンプレートの素材を入れたフォルダーを指定してください（コマンドでは --assets）。","No asset folder specified. Specify the folder with the template assets (--assets in commands).","No se indicó la carpeta de recursos. Indique la carpeta con los recursos de la plantilla (--assets en comandos).","未指定素材文件夹。请指定放有模板素材的文件夹（命令中用 --assets）。","소재 폴더를 지정하지 않았습니다. 템플릿 소재가 있는 폴더를 지정하세요(명령에서는 --assets)."));}
        if(!Directory.Exists(this.AssetRoot)){throw new DirectoryNotFoundException(T($"素材フォルダー「{this.AssetRoot}」はありません。",$"Asset folder “{this.AssetRoot}” does not exist.",$"No existe la carpeta de recursos «{this.AssetRoot}».",$"素材文件夹“{this.AssetRoot}”不存在。",$"소재 폴더 ‘{this.AssetRoot}’이(가) 없습니다."));}
        var Source=Path.Combine(this.AssetRoot,Template);
        if(!Directory.Exists(Path.Combine(Source,"Assets"))){throw new DirectoryNotFoundException(this.MissingAssets(Template));}
        TemplateAssets.Configure(Dir,this.EngineRoot,Source);
    }
    /// <summary>素材を自分で持つゲーム。テンプレートの素材を接続しない。</summary>
    internal bool HasOwnAssets(string Name)=>!this.IsDemo(Name)&&this.TemplateOf(this.Open(Name))==OwnAssetsTemplate;
    private string MissingAssets(string Template){
        var Root=Path.TrimEndingDirectorySeparator(this.AssetRoot!);
        var Reason=T($"素材フォルダー「{Root}」に、このゲーム（{Template}）の素材がありません。{Path.Combine(Template,"Assets")} を入れたフォルダーを指定してください。",$"Asset folder “{Root}” has no assets for this game ({Template}). Specify the folder containing {Path.Combine(Template,"Assets")}.",$"La carpeta de recursos «{Root}» no tiene los de este juego ({Template}). Indique la carpeta que contenga {Path.Combine(Template,"Assets")}.",$"素材文件夹“{Root}”中没有此游戏（{Template}）的素材。请指定包含 {Path.Combine(Template,"Assets")} 的文件夹。",$"소재 폴더 ‘{Root}’에 이 게임({Template})의 소재가 없습니다. {Path.Combine(Template,"Assets")}이(가) 있는 폴더를 지정하세요.");
        if(string.Equals(Path.GetFileName(Root),Template,StringComparison.OrdinalIgnoreCase)&&Directory.Exists(Path.Combine(Root,"Assets"))){
            return Reason+T($"指定したのは {Template} のフォルダーです。1 つ上のフォルダーを指定してください。",$" You specified the folder for {Template}. Specify the folder one level up.",$" Ha indicado la carpeta de {Template}. Indique la carpeta superior.",$" 指定的是 {Template} 的文件夹。请指定上一级文件夹。",$" 지정한 것은 {Template} 폴더입니다. 한 단계 위 폴더를 지정하세요.");
        }
        return Reason+T($"素材フォルダーは、テンプレート（{string.Join("、",GameProjectGenerator.TemplateNames)}）ごとのフォルダーを並べた場所です。",$" The asset folder is a place holding one folder per template ({string.Join("、",GameProjectGenerator.TemplateNames)}).",$" La carpeta de recursos reúne una carpeta por plantilla ({string.Join("、",GameProjectGenerator.TemplateNames)}).",$" 素材文件夹是按模板（{string.Join("、",GameProjectGenerator.TemplateNames)}）分别放置文件夹的位置。",$" 소재 폴더는 템플릿({string.Join("、",GameProjectGenerator.TemplateNames)})별 폴더를 모아 둔 곳입니다.");
    }
    public GameInfo ImportArchive(Stream Archive,CancellationToken Token=default,IProgress<int>? Progress=null){
        var Stage=Path.GetFullPath(Path.Combine(this.GamesRoot,".importing-"+Guid.NewGuid().ToString("N")));
        if(Path.GetDirectoryName(Stage)!=Path.TrimEndingDirectorySeparator(this.GamesRoot)){throw new IOException(T("展開先を作成できません。","Cannot create the destination.","No se puede crear el destino.","无法创建解压位置。","압축 해제 위치를 만들 수 없습니다."));}
        Directory.CreateDirectory(Stage);
        try{
            var Name=GameArchive.Extract(Archive,Stage,Token,Progress);
            var Destination=this.GameDirectory(Name);
            if(Directory.Exists(Destination)||File.Exists(Destination)){throw new IOException(T("同名のゲームが存在します。","A game with the same name exists.","Ya existe un juego con ese nombre.","已存在同名游戏。","같은 이름의 게임이 있습니다."));}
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
        if(!File.Exists(Path.Combine(Dir,"game.json"))){throw new IOException(T("ゲームが見つかりません。","The game was not found.","No se encontró el juego.","找不到游戏。","게임을 찾을 수 없습니다."));}
        return Dir;
    }
    /// <summary>デモと、素材を自分で持つゲーム（template が <see cref="OwnAssetsTemplate"/>）は、テンプレートの素材が要らない。</summary>
    private bool AssetsAvailable(string Dir)=>this.IsDemoDirectory(Dir)||ReadManifest(Dir).Template==OwnAssetsTemplate||TemplateAssets.Available(Dir);
    private string TemplateOf(string Dir){
        var Name=ReadManifest(Dir).Template;
        if(Name==DemoTemplate&&this.IsDemoDirectory(Dir)){return Name;}
        if(Name==OwnAssetsTemplate){return Name;}
        if(GameProjectGenerator.TemplateNames.Contains(Name)){return Name!;}
        throw new IOException(T($"ゲーム「{Path.GetFileName(Dir)}」の game.json の template「{Name}」は使えません。Demo は tests の下のデモ専用です。素材を自分で持つゲームは Own にしてください。",$"Template “{Name}” in game.json of game “{Path.GetFileName(Dir)}” cannot be used. Demo is only for demos under tests. Games with their own assets should use Own.",$"No se puede usar la plantilla «{Name}» en game.json del juego «{Path.GetFileName(Dir)}». Demo es solo para las demos de tests. Los juegos con recursos propios usan Own.",$"游戏“{Path.GetFileName(Dir)}”的 game.json 中的 template“{Name}”无法使用。Demo 仅用于 tests 下的演示。自带素材的游戏请使用 Own。",$"게임 ‘{Path.GetFileName(Dir)}’의 game.json의 template ‘{Name}’은(는) 쓸 수 없습니다. Demo는 tests 아래 데모 전용입니다. 소재를 직접 가지는 게임은 Own으로 하세요."));
    }
    private static bool PathIsOrdinary(string Value)=>(File.GetAttributes(Value)&FileAttributes.ReparsePoint)==0;
}
