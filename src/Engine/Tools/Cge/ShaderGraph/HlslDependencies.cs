using System.Security.Cryptography;
using System.Text.RegularExpressions;
namespace AIGameEngine.ShaderGraph.Cli;
/// <summary>HLSL が <c>#include "…"</c> で取り込むファイル。元のファイルだけを見ると、取り込む側が変わったことに気付けない。</summary>
internal static partial class HlslDependencies{
    [GeneratedRegex(@"^[ \t]*#[ \t]*include[ \t]+""([^""\r\n]+)""",RegexOptions.Multiline)]
    private static partial Regex Include();
    /// <summary>元のファイルと、取り込みの先までたどったすべてのファイルの中身から作る値。</summary>
    internal static string Hash(string SourcePath){
        using var Text=new MemoryStream();
        foreach(var Place in Files(SourcePath)){Text.Write(SHA256.HashData(File.ReadAllBytes(Place)));}
        return Convert.ToHexString(SHA256.HashData(Text.ToArray()));
    }
    /// <summary>出てくる順。探す場所は翻訳器と同じで、取り込む側の隣、次に元のファイルの隣。無いファイルは、翻訳器が誤りとして知らせる。</summary>
    internal static IReadOnlyList<string> Files(string SourcePath){
        var Source=Path.GetFullPath(SourcePath);
        List<string>Found=[Source];
        for(var Index=0;Index<Found.Count;Index++){
            foreach(Match Item in Include().Matches(File.ReadAllText(Found[Index]))){
                var Name=Item.Groups[1].Value;
                var Place=new[]{Found[Index],Source}.Select(From=>Path.GetFullPath(Path.Combine(Path.GetDirectoryName(From)!,Name))).FirstOrDefault(File.Exists);
                if(Place is not null&&!Found.Contains(Place,StringComparer.OrdinalIgnoreCase)){Found.Add(Place);}
            }
        }
        return Found;
    }
}
