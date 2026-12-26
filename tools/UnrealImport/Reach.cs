using System.Text.RegularExpressions;
namespace AIGameEngine.UnrealImport;
/// <summary>選んだマップから、参照をたどって着く素材だけを集める。小さなゲームで確かめるとき、使わない Blueprint を組み立てに入れないために使う。</summary>
internal static partial class Reach{
    [GeneratedRegex(@"/[A-Za-z][\w\-]*(?:/[\w\-]+)+")]
    private static partial Regex Paths();
    /// <param name="Maps">始めのマップ。ほかのマップの中へは進まない。</param>
    internal static HashSet<string> From(Source Source,IEnumerable<string> Maps,IReadOnlySet<string> AllMaps){
        var Found=new HashSet<string>(StringComparer.Ordinal);
        var Waiting=new Queue<string>(Maps);
        var First=Waiting.ToHashSet(StringComparer.Ordinal);
        while(Waiting.TryDequeue(out var Package)){
            if(AllMaps.Contains(Package)&&!First.Contains(Package)||Package.StartsWith("/Script/",StringComparison.Ordinal)||!Found.Add(Package)){ continue; }
            var File_=Source.File(Package,"");
            var Folder=Path.GetDirectoryName(File_)!;
            if(!Directory.Exists(Folder)){ continue; }
            foreach(var Name in Directory.EnumerateFiles(Folder,Path.GetFileName(File_)+".*")){
                if(!Name.EndsWith(".t3d",StringComparison.Ordinal)&&!Name.EndsWith(".json",StringComparison.Ordinal)){ continue; }
                foreach(Match Item in Paths().Matches(UnrealText.ReadFile(Name))){
                    if(!Found.Contains(Item.Value)){ Waiting.Enqueue(Item.Value); }
                }
            }
        }
        return Found;
    }
}
