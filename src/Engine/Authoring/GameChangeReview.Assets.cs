using System.Security.Cryptography;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

/// <param name="Path">ゲームのフォルダーからの場所。</param>
public sealed record AssetChange(string Path,bool IsNew,long Bytes);

/// <summary>
/// AI の作業コピーの素材（Assets）。AI が道具で作ったモデルや音は文書ではないので、別に写して、別に取り込む。
/// </summary>
public sealed partial class GameChangeReview{
    /// <summary>これより大きい素材は写さない。毎回の依頼で、写すのを待たせないため。</summary>
    private const long MostAssetBytes=32L<<20;
    private const long MostCopiedBytes=512L<<20;
    /// <summary>作業コピーの置き場の名前の頭。</summary>
    private const string StagePrefix=".ai-review-";
    /// <summary>写したときの中身の印。</summary>
    private readonly Dictionary<string,string> AssetStamps=new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> Uncopied=[];

    /// <summary>作業コピーに写さなかった、大きい素材。AI からは見えない。</summary>
    public IReadOnlyList<string> UncopiedAssets=>this.Uncopied;

    /// <summary>そのゲームの置き場が、AI の作業コピーか。</summary>
    internal static bool IsStage(string GamesRoot)=>Path.GetFileName(Path.TrimEndingDirectorySeparator(GamesRoot)).StartsWith(StagePrefix,StringComparison.Ordinal);

    private string StageDirectory=>Path.Combine(this.Options.Games,this.Name);

    private static IEnumerable<(string Relative,FileInfo File)> AssetsOf(string GameDirectory){
        var Root=new DirectoryInfo(Path.Combine(GameDirectory,"Assets"));
        if(!Root.Exists){return [];}
        // つなぎ（リンク）の先はゲームの外なので、たどらない。「.」で始まる物は作業用の一時ファイル。
        return Root.EnumerateFiles("*",new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint})
            .Select(File_=>(Path.GetRelativePath(GameDirectory,File_.FullName).Replace('\\','/'),File_))
            .Where(static Entry=>!Entry.Item1.Split('/').Any(static Part=>Part[0]=='.'));
    }

    private static string StampOf(string PathName){
        using var Stream=File.OpenRead(PathName);
        return Convert.ToHexString(SHA256.HashData(Stream));
    }

    private void CopyAssets(string Source){
        long Copied=0;
        foreach(var (Relative,Item) in AssetsOf(Source).OrderBy(static Entry=>Entry.File.Length)){
            if(this.Baseline.ContainsKey(Relative)){continue;}
            if(Item.Length>MostAssetBytes||Copied+Item.Length>MostCopiedBytes){
                this.Uncopied.Add(Relative);
                continue;
            }
            var Target=Path.Combine(this.StageDirectory,Relative);
            Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
            File.Copy(Item.FullName,Target);
            Copied+=Item.Length;
            this.AssetStamps.Add(Relative,StampOf(Target));
        }
    }

    /// <summary>AI が作ったか変えた素材。消した素材は、元のゲームに残す。</summary>
    public AssetChange[] AssetChanges()=>[..AssetsOf(this.StageDirectory)
        .Where(Entry=>!this.Baseline.ContainsKey(Entry.Relative)&&!this.Documents().Contains(Entry.Relative))
        .Where(Entry=>this.AssetStamps.GetValueOrDefault(Entry.Relative)!=StampOf(Entry.File.FullName))
        .Select(Entry=>new AssetChange(Entry.Relative,!this.AssetStamps.ContainsKey(Entry.Relative)&&!this.Uncopied.Contains(Entry.Relative,StringComparer.OrdinalIgnoreCase),Entry.File.Length))
        .OrderBy(static Change=>Change.Path,StringComparer.Ordinal)];

    private HashSet<string>? KnownDocuments;
    private HashSet<string> Documents()=>this.KnownDocuments??=[..this.Options.Open().Inspect(this.Name).Files];

    /// <summary>選んだ文書と素材を、元のゲームに取り込む。1 つでも取り込めなければ、何も変えない。</summary>
    public void Apply(IReadOnlyList<(Document Before,string After)> Changes,IReadOnlyList<AssetChange> Assets){
        var Root=this.Original.GameDirectory(this.Name);
        foreach(var Asset in Assets){
            var Target=Path.Combine(Root,Asset.Path);
            var Now=File.Exists(Target)?StampOf(Target):null;
            if(Now!=this.AssetStamps.GetValueOrDefault(Asset.Path)){
                throw new IOException(T("AI が作業している間に、元の素材が変わりました。何も取り込んでいません。 ","The original assets changed while the AI was working. Nothing was imported. ","Los recursos originales cambiaron mientras la IA trabajaba. No se importó nada. ","AI 工作期间原素材发生了变化。未导入任何内容。","AI가 작업하는 동안 원본 소재가 바뀌었습니다. 아무것도 가져오지 않았습니다. ")+Asset.Path);
            }
        }
        var Done=new List<(string Target,string? Backup)>();
        var Backups=Path.Combine(this.Options.Games,".backup");
        try{
            foreach(var Asset in Assets){
                var Target=Path.Combine(Root,Asset.Path);
                string? Backup=null;
                if(File.Exists(Target)){
                    Backup=Path.Combine(Backups,Done.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    Directory.CreateDirectory(Backups);
                    File.Copy(Target,Backup,true);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
                Done.Add((Target,Backup));
                File.Copy(Path.Combine(this.StageDirectory,Asset.Path),Target,true);
            }
            this.Apply(Changes);
        }catch{
            foreach(var (Target,Backup) in Enumerable.Reverse(Done)){
                if(Backup==null){File.Delete(Target);}
                else{File.Copy(Backup,Target,true);}
            }
            throw;
        }
    }
}
