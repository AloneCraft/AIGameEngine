using System.Diagnostics;
using System.Text.RegularExpressions;
using AIGameEngine.Content.Models;
namespace AIGameEngine.ContentCompiler;
/// <summary>
/// モデルの変換が残した、もう使わない中間ファイルを片付ける。素材や道具が変わるたびに、前の版の全部が残るため。
/// 消すのは、道具が自分で付けた名前のファイルのうち、どの記録にも番地がなく、しばらく書かれていない物だけ。
/// </summary>
internal static partial class ModelCacheCleanup{
    /// <summary>ほかの取り込みが、中身を書いてから記録を書くまでの間に消さないための間。</summary>
    private static readonly TimeSpan Settled=TimeSpan.FromHours(1);
    /// <summary>変換の途中で落ちた作業用のフォルダーを残しておく間。</summary>
    private static readonly TimeSpan Abandoned=TimeSpan.FromDays(1);

    /// <param name="Cache">ゲームの <c>obj/cge-content</c>。</param>
    /// <param name="Previous">1 つ前の一覧。重なって動いているビルドが、まだ写しているかもしれないので残す。</param>
    internal static void Remove(string Cache,string ContentDirectory,ModelContentIndex Previous,DateTime Now){
        try{
            // 記録ごとに形が違うので、番地の形をした文字をすべて使用中とみなす。余分に残すことはあっても、使う物は消さない。
            var Used=Previous.Entries.Select(static Entry=>Entry.Address).ToHashSet(StringComparer.OrdinalIgnoreCase);
            // 取り込み（FBX など）の一覧も、保管場所のすぐ下にある。
            foreach(var Record in Directory.EnumerateFiles(ContentDirectory,"*.json")
                .Concat(Directory.EnumerateFiles(Cache,"model-state-*.json"))
                .Concat(Directory.EnumerateDirectories(Cache,"prepared-*").SelectMany(static Folder=>Directory.EnumerateFiles(Folder,"*.json")))){AddAddresses(Record,Used);}
            // 一覧は、元のファイルごとの目録を番地で指す。今も使う目録と、書かれたばかりの目録にある番地も、使用中とみなす。
            Used.UnionWith(ModelContentCatalog.PartAddresses(Previous));
            var Parts=Path.Combine(ContentDirectory,ModelContentCatalog.PartFolder);
            RemoveFiles(Parts,"*.json",Used,Now-Settled,SearchOption.TopDirectoryOnly);
            if(Directory.Exists(Parts)){foreach(var Part in Directory.EnumerateFiles(Parts,"*.json")){AddAddresses(Part,Used);}}
            RemoveFiles(Path.Combine(ContentDirectory,"objects"),"*.cgea",Used,Now-Settled);
            var Documents=Path.Combine(Cache,"ir-cache");
            if(!Directory.Exists(Documents)){return;}
            var UsedDocuments=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var Record in Directory.EnumerateFiles(Documents,"*.import.json")){AddAddresses(Record,UsedDocuments);}
            RemoveFiles(Documents,"*.cgex",UsedDocuments,Now-Settled,SearchOption.TopDirectoryOnly);
            var Workers=new DirectoryInfo(Path.Combine(Documents,"workers"));
            if(!Workers.Exists){return;}
            foreach(var Folder in Workers.EnumerateDirectories().Where(Folder=>Guid.TryParseExact(Folder.Name,"N",out _)&&Folder.LinkTarget==null&&Folder.LastWriteTimeUtc<Now-Abandoned).ToArray()){
                try{Folder.Delete(true);}
                catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){Trace.WriteLine(Error.Message);}
            }
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){
            // 記録を 1 つでも読めなければ、何が使用中か分からない。消さずに、次の変換で試す。
            Trace.WriteLine(Error.Message);
        }
    }
    private static void AddAddresses(string Record,HashSet<string>Used){
        var Text=File.ReadAllText(Record);
        foreach(var Found in Address().EnumerateMatches(Text)){Used.Add(Text.Substring(Found.Index,Found.Length));}
    }
    private static void RemoveFiles(string Folder,string Pattern,HashSet<string>Used,DateTime Before,SearchOption Depth=SearchOption.AllDirectories){
        if(!Directory.Exists(Folder)){return;}
        foreach(var Item in new DirectoryInfo(Folder).EnumerateFiles(Pattern,Depth)){
            var Name=Path.GetFileNameWithoutExtension(Item.Name);
            if(Name.Length!=64||!Address().IsMatch(Name)||Used.Contains(Name)||Item.LastWriteTimeUtc>=Before){continue;}
            try{Item.Delete();}
            catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){Trace.WriteLine(Error.Message);}
        }
    }
    [GeneratedRegex("[0-9a-fA-F]{64}")]private static partial Regex Address();
}
