using System.Text;
using System.Text.RegularExpressions;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public enum DccAssetUse{
    /// <summary>場面、C#、ほかの素材が、この素材を指している。</summary>
    Used,
    /// <summary>道具で続きを編集するための元データ。ゲームは読まないが、片付けてはいけない。</summary>
    EditingSource,
    /// <summary>使っているか、機械では決められない。人が確かめる。</summary>
    Unknown,
    /// <summary>どこからも指されていない。</summary>
    Unused,
}

/// <param name="Reason">そう決めた理由。</param>
public sealed record DccAssetUseEntry(string RelativePath,DccAssetUse Use,string Reason);

public sealed record DccAssetDependencyEdge(string SourceRelativePath,string TargetRelativePath,bool TargetExists);

/// <param name="SuggestedRepairPath">同じ名前の素材が 1 つだけあれば、その場所。</param>
/// <param name="Problem">自動で直せない理由。直せるなら空。</param>
public sealed record DccBrokenReference(string SourceRelativePath,string MissingRelativePath,string? SuggestedRepairPath,string Problem=""){
    public bool CanRepair=>this.Problem.Length==0;
}

/// <param name="UnreadFiles">読めなかったファイル。1 つでもあれば、未使用とは言わない。</param>
public sealed record DccAssetDependencyReport(
    int TotalAssets,
    int TotalEdges,
    IReadOnlyList<DccAssetDependencyEdge> Edges,
    IReadOnlyList<DccBrokenReference> BrokenReferences,
    IReadOnlyList<DccAssetUseEntry> Assets,
    IReadOnlyList<string> UnreadFiles,
    string Summary){
    public IReadOnlyList<string> UnusedAssets=>this.PathsOf(DccAssetUse.Unused);
    public IReadOnlyList<string> UnknownAssets=>this.PathsOf(DccAssetUse.Unknown);
    public IReadOnlyList<string> PathsOf(DccAssetUse Use)=>[..this.Assets.Where(Item=>Item.Use==Use).Select(static Item=>Item.RelativePath)];
}

/// <summary>
/// ゲームの素材を、どこから使っているか調べる。場面、素材、ゲームの C#、作業用のスクリプトを読む。
/// 使っていないと言い切れる物だけを「未使用」にし、少しでも疑わしい物は「不明」にする。調べるだけで、何も書き換えない。
/// </summary>
public static partial class DccAssetDependencyAnalyzer{
    private const long LongestText=64L*1024*1024;
    private static readonly string[] SkippedFolders=["bin","obj","Exports","node_modules"];
    /// <summary>中に素材の名前を持たない形式。説明の文書も、ゲームは読まない。</summary>
    private static readonly HashSet<string> Leaves=new([".png",".jpg",".jpeg",".hdr",".dds",".wav",".ogg",".mp3",".ttf",".otf",".cgeplaces",".cgehair",".cgesdf",".md",".dll",".exe",".pdb",".zip",".7z",".mp4",".blend",".psd",".ico"],StringComparer.OrdinalIgnoreCase);
    /// <summary>どう使うかが分かっていて、指している所がなければ「未使用」と言える形式。</summary>
    private static readonly string[] Judged=[".glb",".gltf",".fbx",".png",".jpg",".jpeg",".hdr",".dds",".wav",".ogg",".mp3",".ttf",".otf",".cgefont",".cgeui",".cgeuitheme",".cgesurface",".cgecompute",".cgeplaces",".cgehair",".cgecloth",".cgetileset",".cgemap",".cgeasset",".hlsl",".material.json",DccTimelineDocument.RuntimeSuffix];
    private static readonly string[] EditingSuffixes=[".a11y.json",".adaptive.json",".balance.json",".boss.json",".camrail.json",".dialogue.json",".dungeon.json",".foliage.json",".gamefeel.json",".graph.json",".locale.json",".locomotion.json",".look.json",".lookdev.json",".matlayers.json",".music.json",".navflow.json",".optimize.json",".performance.json",".pixel.json",".pose.json",".postprocess.json",".quest.json",".rig.json",".shadergraph.json",".shape.json",".style.json",".terrain.json",".texstudio.json",".text.json",DccTimelineDocument.Suffix,".vfx.json"];
    /// <summary>組み立ての途中で、プラグインが作るファイル。ゲームのフォルダーになくてもよい。</summary>
    private static readonly string[] Cooked=[".cgefracture",".cgemotion",".cgesdf",".cgeshaderartifact"];

    /// <param name="Unsaved">編集中で、まだ保存していないファイルの場所と中身。ここから指している素材も「使用中」にする。</param>
    public static DccAssetDependencyReport Scan(string GameDirectory,(string RelativePath,string Text)? Unsaved=null){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        if(!Directory.Exists(GameDirectory)){throw new DirectoryNotFoundException(T("ゲームのフォルダーがありません。","The game folder does not exist.","No existe la carpeta del juego.","没有游戏文件夹。","게임 폴더가 없습니다."));}
        var Root=Path.GetFullPath(GameDirectory);
        var Graph=new UseGraph(Root,[..Files(Root,"Assets").Select(File_=>Relative(Root,File_)).Order(StringComparer.Ordinal)]);
        foreach(var File_ in Sources(Root)){Graph.Read(File_);}
        if(Unsaved is {} Open){Graph.ReadUnsaved(Open.RelativePath.Replace('\\','/'),Open.Text);}
        return Graph.Finish();
    }

    internal static bool IsEditingSource(string RelativePath,string? Text=null)=>
        RelativePath.StartsWith("Assets/Editor/",StringComparison.OrdinalIgnoreCase)
        ||EditingSuffixes.Any(Suffix=>RelativePath.EndsWith(Suffix,StringComparison.OrdinalIgnoreCase))
        ||Text!=null&&RelativePath.EndsWith(".json",StringComparison.OrdinalIgnoreCase)&&WrittenList().IsMatch(Text);

    private static string Relative(string Root,string FullPath)=>Path.GetRelativePath(Root,FullPath).Replace('\\','/');

    private static IEnumerable<string> Files(string Root,string Folder){
        var Full=Path.Combine(Root,Folder);
        return Directory.Exists(Full)?Walk(Full):[];
    }

    private static IEnumerable<string> Walk(string Folder){
        foreach(var File_ in Directory.EnumerateFiles(Folder)){yield return File_;}
        foreach(var Child in Directory.EnumerateDirectories(Folder)){
            var Name=Path.GetFileName(Child);
            if(Name.StartsWith('.')||SkippedFolders.Contains(Name,StringComparer.OrdinalIgnoreCase)){continue;}
            foreach(var File_ in Walk(Child)){yield return File_;}
        }
    }

    /// <summary>素材を指しているかもしれないファイル。ゲームが使う、ゲームの外のプロジェクトの C# も読む。</summary>
    private static IEnumerable<string> Sources(string Root){
        foreach(var File_ in Walk(Root)){
            if(!Leaves.Contains(Path.GetExtension(File_))){yield return File_;}
        }
        foreach(var Project in Directory.EnumerateFiles(Root,"*.csproj")){
            foreach(Match Found in Reference().Matches(File.ReadAllText(Project))){
                var Folder=Path.GetDirectoryName(Path.GetFullPath(Path.Combine(Root,Found.Groups[1].Value.Replace('\\','/'))))!;
                if(!Directory.Exists(Folder)||Folder.StartsWith(Root,StringComparison.OrdinalIgnoreCase)||IsEngine(Folder)){continue;}
                foreach(var File_ in Walk(Folder)){
                    if(File_.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)){yield return File_;}
                }
            }
        }
    }

    /// <summary>エンジンのソースか。エンジンは、ゲームの素材を名前で指さない。</summary>
    private static bool IsEngine(string Folder){
        for(var Above=Directory.GetParent(Folder);Above!=null;Above=Above.Parent){
            if(!File.Exists(Path.Combine(Above.FullName,"AIGameEngine.slnx"))){continue;}
            return Relative(Above.FullName,Folder).Split('/')[0] is "src" or "plugins" or "tools" or "build";
        }
        return false;
    }

    [GeneratedRegex("<ProjectReference[^>]*Include=\"([^\"]+)\"")]
    private static partial Regex Reference();

    [GeneratedRegex("\"written\"\\s*:\\s*\\{")]
    private static partial Regex WrittenList();

    /// <summary>「Assets/」で始まり、素材の末尾で終わる所まで。</summary>
    [GeneratedRegex(@"^Assets/[^""'<>|*?\u0001\r\n]*?\.(?:glb|gltf|fbx|png|jpe?g|hdr|dds|wav|ogg|mp3|ttf|otf|json|hlsl|cge[a-z]+)(?![\w.])",RegexOptions.IgnoreCase)]
    private static partial Regex WholePath();

    [GeneratedRegex(@"[^\s""'<>|*?:;,()\[\]{}/\\\u0000-\u001f\ufffd]+\.[A-Za-z0-9]+")]
    private static partial Regex FileName();
}
