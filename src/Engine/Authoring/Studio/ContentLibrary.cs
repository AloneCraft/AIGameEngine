using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Studio;

/// <summary>コンテンツブラウザで見分ける種類。<paramref name="Color"/> は、タイルの下の線の色。</summary>
internal sealed record ContentType(Func<string>Label,string Icon,string Color){
    /// <summary>今の表示言語の呼び名。</summary>
    internal string Name=>this.Label();
    internal static readonly ContentType Folder=new(()=>T("フォルダー","Folder","Carpeta","文件夹","폴더"),"folder","#D9A441");
    internal static readonly ContentType Level=new(()=>T("レベル","Level","Nivel","关卡","레벨"),"level","#E8873A");
    internal static readonly ContentType Blueprint=new(()=>T("ブループリント","Blueprint","Blueprint","蓝图","블루프린트"),"blueprint","#3F7EF2");
    internal static readonly ContentType Code=new(()=>T("C# クラス","C# class","Clase C#","C# 类","C# 클래스"),"cs","#4FB3D9");
    internal static readonly ContentType Mesh=new(()=>T("スタティックメッシュ","Static mesh","Malla estática","静态网格","스태틱 메시"),"mesh","#2FC7C7");
    internal static readonly ContentType Texture=new(()=>T("テクスチャ","Texture","Textura","纹理","텍스처"),"texture","#D6474D");
    internal static readonly ContentType Material=new(()=>T("マテリアル","Material","Material","材质","머티리얼"),"material","#52C456");
    internal static readonly ContentType Animation=new(()=>T("アニメーション","Animation","Animación","动画","애니메이션"),"film","#4F9A57");
    internal static readonly ContentType Sound=new(()=>T("サウンド","Sound","Sonido","声音","사운드"),"sound","#7C6CF2");
    internal static readonly ContentType Screen=new(()=>T("ゲーム画面","Game screen","Pantalla del juego","游戏画面","게임 화면"),"widget","#3C6FD6");
    internal static readonly ContentType Font=new(()=>T("フォント","Font","Fuente","字体","글꼴"),"text","#C9B24A");
    internal static readonly ContentType Placement=new(()=>T("置き方","Placement","Disposición","摆放","배치 방식"),"layers","#7FBF7F");
    internal static readonly ContentType Hair=new(()=>T("髪","Hair","Pelo","头发","머리카락"),"motion","#B98A6A");
    internal static readonly ContentType Data=new(()=>T("データ","Data","Datos","数据","데이터"),"json","#5F8FA8");
    internal static readonly ContentType Document=new(()=>T("文書","Document","Documento","文档","문서"),"file","#A7A1B8");
    internal static readonly ContentType Other=new(()=>T("その他","Other","Otros","其他","기타"),"file","#6E6880");
    /// <summary>絞り込みの一覧に出す順番。</summary>
    internal static readonly ContentType[] All=[Level,Blueprint,Code,Mesh,Texture,Material,Animation,Sound,Screen,Font,Placement,Hair,Data,Document,Other];

    /// <summary>ゲームのフォルダーからの相対パスで決める。中身は読まない。</summary>
    internal static ContentType Of(string Relative){
        if(Relative.EndsWith(".json",StringComparison.OrdinalIgnoreCase)){
            if(Relative.StartsWith("Scenes/Blueprints/",StringComparison.OrdinalIgnoreCase)){return Blueprint;}
            if(Relative.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)){return Level;}
            return Data;
        }
        return Types.GetValueOrDefault(Path.GetExtension(Relative),Other);
    }
    private static readonly Dictionary<string,ContentType> Types=new (ContentType Type,string Extensions)[]{
        (Code,".cs"),(Mesh,".glb .gltf .fbx .blend .obj"),(Texture,".png .jpg .jpeg .dds .hdr .tga .bmp .raw .ktx2"),
        (Material,".cgesurface .hlsl .hlsli .wgsl"),(Sound,".wav .ogg .mp3 .flac"),(Screen,".cgeui .cgeuitheme"),
        (Font,".cgefont .ttf .otf"),(Placement,".cgeplaces"),(Hair,".cgehair"),(Document,".md .txt .csv"),(Data,".xml .csproj .slnx .props .targets"),
    }.SelectMany(static Item=>Item.Extensions.Split(' ').Select(Extension=>(Extension,Item.Type)))
        .ToDictionary(static Item=>Item.Extension,static Item=>Item.Type,StringComparer.OrdinalIgnoreCase);
}

/// <summary>一覧の 1 つ。<paramref name="Path"/> は <see cref="ContentLibrary"/> の中の場所で、ディスクのパスとは限らない。</summary>
internal sealed record ContentItem(string Path,string Name,ContentType Type,int Count=0){
    internal bool IsFolder=>ReferenceEquals(this.Type,ContentType.Folder);
}

/// <summary>
/// コンテンツブラウザの中身。ゲームのファイルと、取り込んだ素材を、1 つのフォルダーの木にまとめる。
/// 一番上は「すべて」で、その下に「コンテンツ」と、素材があれば「取り込んだアセット」がある。
/// </summary>
internal sealed class ContentLibrary{
    internal const string Root="",Game="Game",Imported="Imported";
    /// <summary>取り込みの作業用の置き場。中身は「取り込んだアセット」として見せるので、ここでは省く。</summary>
    private const string ImportStore="Assets/Imported/";
    private sealed class Folder(string Name){
        internal readonly string Name=Name;
        internal readonly SortedSet<string> Folders=new(StringComparer.OrdinalIgnoreCase);
        internal readonly List<ContentItem> Files=[];
        internal int Count;
    }
    private readonly Dictionary<string,Folder> Folders=new(StringComparer.OrdinalIgnoreCase){[Root]=new(T("すべて","All","Todo","全部","전체")),[Game]=new(T("コンテンツ","Content","Contenido","内容","콘텐츠"))};

    /// <param name="Files">ゲームのフォルダーからの相対パス。</param>
    /// <param name="Sources">取り込んだ元ファイルの番号と名前、その中身。</param>
    internal ContentLibrary(IEnumerable<string> Files,IEnumerable<(string Id,string Name,ContentItem[] Items)> Sources){
        this.Folders[Root].Folders.Add(Game);
        foreach(var Relative in Files){
            if(Relative.StartsWith(ImportStore,StringComparison.OrdinalIgnoreCase)){continue;}
            this.Add(new(Game+"/"+Relative,ShownName(NameOf(Relative)),ContentType.Of(Relative)));
        }
        foreach(var (Id,Name,Items) in Sources){
            var Place=Imported+"/"+Id;
            this.Open(Imported,T("取り込んだアセット","Imported assets","Recursos importados","导入的资产","가져온 에셋"));
            this.Open(Place,Name);
            foreach(var Item in Items){this.Add(Item with{Path=Place+"/"+Item.Path});}
        }
        foreach(var Item in this.Folders.Values){Item.Files.Sort(static(First,Second)=>StringComparer.OrdinalIgnoreCase.Compare(First.Name,Second.Name));}
    }
    private static string NameOf(string Path)=>Path[(Path.LastIndexOf('/')+1)..];
    /// <summary>JSON の後ろの部分は出さない。種類はタイルの 3 行目で分かる。</summary>
    internal static string ShownName(string FileName){
        if(!FileName.EndsWith(".json",StringComparison.OrdinalIgnoreCase)){return FileName;}
        return FileName[..^AIGameEngine.Authoring.GameWorkspace.NameSuffix(FileName).Length];
    }
    private static string ParentOf(string Path)=>Path.LastIndexOf('/') is >0 and var Slash?Path[..Slash]:Root;
    private void Add(ContentItem File){
        var Place=ParentOf(File.Path);
        this.Open(Place,NameOf(Place)).Files.Add(File);
        for(var Up=Place;;Up=ParentOf(Up)){
            this.Folders[Up].Count++;
            if(Up==Root){break;}
        }
    }
    private Folder Open(string Path,string Name){
        if(this.Folders.TryGetValue(Path,out var Found)){return Found;}
        var Made=this.Folders[Path]=new(Name);
        this.Open(ParentOf(Path),NameOf(ParentOf(Path))).Folders.Add(Path);
        return Made;
    }

    /// <summary>「コンテンツ」の中のファイルなら、ゲームのフォルダーからの相対パス。</summary>
    internal static string? FileOf(string Path)=>Path.StartsWith(Game+"/",StringComparison.OrdinalIgnoreCase)?Path[(Game.Length+1)..]:null;
    internal static string PathOf(string Relative)=>Game+"/"+Relative.Replace('\\','/');

    internal bool HasFolder(string Path)=>this.Folders.ContainsKey(Path);
    internal string FolderName(string Path)=>this.Folders[Path].Name;
    /// <summary>今あるフォルダーのうち、いちばん近い親。</summary>
    internal string Nearest(string Path){
        while(!this.HasFolder(Path)){Path=ParentOf(Path);}
        return Path;
    }
    internal ContentItem[] Subfolders(string Path)=>this.Folders[Path].Folders.Select(this.FolderItem).ToArray();
    private ContentItem FolderItem(string Path)=>new(Path,this.Folders[Path].Name,ContentType.Folder,this.Folders[Path].Count);
    /// <summary>一番上から今のフォルダーまで。</summary>
    internal ContentItem[] Crumbs(string Path){
        var Found=new List<ContentItem>();
        for(var Up=Path;;Up=ParentOf(Up)){
            Found.Insert(0,this.FolderItem(Up));
            if(Up==Root){return [..Found];}
        }
    }
    internal ContentItem? Find(string Path)=>this.HasFolder(Path)?this.FolderItem(Path):
        this.Folders.GetValueOrDefault(ParentOf(Path))?.Files.FirstOrDefault(File=>string.Equals(File.Path,Path,StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// フォルダーの中身。フォルダーを先に出す。検索しているか種類で絞り込んでいる間は、下のフォルダーの中からも探す。
    /// </summary>
    internal ContentItem[] List(string Path,string Query="",IReadOnlySet<ContentType>? Types=null,bool ByType=false,bool WithFolders=true){
        var Words=Query.Split([' ','　'],StringSplitOptions.RemoveEmptyEntries);
        var Narrow=Types is {Count:>0};
        var Deep=Words.Length>0||Narrow;
        var Files=(Deep?this.Below(Path):this.Folders[Path].Files).Where(Fits);
        if(Narrow){Files=Files.Where(File=>Types!.Contains(File.Type));}
        if(ByType){Files=Files.OrderBy(static File=>Array.IndexOf(ContentType.All,File.Type)).ThenBy(static File=>File.Name,StringComparer.OrdinalIgnoreCase);}
        else if(Deep){Files=Files.OrderBy(static File=>File.Name,StringComparer.OrdinalIgnoreCase);}
        if(Narrow||!WithFolders){return [..Files];}
        var Found=Words.Length>0?this.FoldersBelow(Path).Select(this.FolderItem).Where(Fits):this.Subfolders(Path);
        return [..Found,..Files];
        bool Fits(ContentItem Item)=>Words.All(Word=>Item.Name.Contains(Word,StringComparison.OrdinalIgnoreCase));
    }
    private IEnumerable<ContentItem> Below(string Path)=>this.Folders[Path].Files.Concat(this.FoldersBelow(Path).SelectMany(Item=>this.Folders[Item].Files));
    private IEnumerable<string> FoldersBelow(string Path){
        foreach(var Item in this.Folders[Path].Folders){
            yield return Item;
            foreach(var Deeper in this.FoldersBelow(Item)){yield return Deeper;}
        }
    }
    /// <summary>左の木に出す行。閉じたフォルダーの中は出さない。</summary>
    internal (ContentItem Item,int Depth,bool HasFolders)[] Tree(IReadOnlySet<string> Expanded){
        var Rows=new List<(ContentItem,int,bool)>();
        Visit(Root,0);
        return [..Rows];
        void Visit(string Path,int Depth){
            Rows.Add((this.FolderItem(Path),Depth,this.Folders[Path].Folders.Count>0));
            if(Path!=Root&&!Expanded.Contains(Path)){return;}
            foreach(var Item in this.Folders[Path].Folders){Visit(Item,Depth+1);}
        }
    }
}

/// <summary>見てきたフォルダーの記録。「戻る」と「進む」に使う。</summary>
internal sealed class ContentTrail{
    private readonly List<string> Places=[ContentLibrary.Game];
    private int At;

    internal string Current=>this.Places[this.At];
    internal bool CanGoBack=>this.At>0;
    internal bool CanGoForward=>this.At+1<this.Places.Count;
    internal void Go(string Path){
        if(Path==this.Current){return;}
        this.Places.RemoveRange(this.At+1,this.Places.Count-this.At-1);
        this.Places.Add(Path);
        this.At++;
    }
    internal void Back(){if(this.CanGoBack){this.At--;}}
    internal void Forward(){if(this.CanGoForward){this.At++;}}
    internal void Clear(string Path){
        this.Places.Clear();
        this.Places.Add(Path);
        this.At=0;
    }
}
