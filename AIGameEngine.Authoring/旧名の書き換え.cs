using System.Text;
using System.Text.RegularExpressions;
namespace AIGameEngine.Authoring;
/// <summary>既存のゲームのシーン（Scenes/**/*.json）と C# にある旧名（CSharpGameEngine.*）を、<see cref="旧名対応表"/>で今の名前に書き換える。
/// SDK の更新（<see cref="GameProjectUpgrade.Apply"/>）からだけ呼ぶ。表に無い旧名は書き換えずに残し、ビルドのエラーで利用者に知らせる。</summary>
internal static class 旧名の書き換え{
    private static readonly Regex 完全名=new(@"(?<![\w.])(?<global>global::)?(?<名前>CSharpGameEngine(?:\.[A-Za-z_]\w*)+)",RegexOptions.CultureInvariant);
    private static readonly Regex using行=new(@"^(?<字下げ>\s*)(?<global>global\s+)?using\s+(?<名前空間>CSharpGameEngine(?:\.\w+)+)\s*;(?<残り>.*)$",RegexOptions.CultureInvariant);
    private static readonly Regex 識別子=new(@"\b[A-Za-z_]\w*\b",RegexOptions.CultureInvariant);
    /// <summary>Android とブラウザーのビルドにだけ含まれる名前空間。using はその条件で囲む。</summary>
    private const string 携帯向け名前空間="AIGameEngine.Runtime.Portable";
    private static readonly Dictionary<string,Dictionary<string,string>>旧名前空間の型=作る旧名前空間の型();
    private static readonly Dictionary<string,string>主な行き先=作る主な行き先();
    /// <summary>書き換えたファイルのパス（ゲームのフォルダーからの相対）を返す。bin・obj・.cge は対象外。</summary>
    internal static IReadOnlyList<string>ゲームを書き換える(string ゲームのフォルダー){
        var 書き換えたもの=new List<string>();
        foreach(var ファイル in Directory.EnumerateFiles(ゲームのフォルダー,"*",SearchOption.AllDirectories).OrderBy(項目=>項目,StringComparer.Ordinal)){
            var 相対=Path.GetRelativePath(ゲームのフォルダー,ファイル).Replace('\\','/');
            if(除外か(相対)){
                continue;
            }
            var C_Sharpか=相対.EndsWith(".cs",StringComparison.OrdinalIgnoreCase);
            var シーンか=相対.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)&&相対.EndsWith(".json",StringComparison.OrdinalIgnoreCase);
            if(!C_Sharpか&&!シーンか){
                continue;
            }
            var 元=File.ReadAllText(ファイル);
            if(!元.Contains(旧名対応表.旧製品名,StringComparison.Ordinal)){
                continue;
            }
            var 新=文章を書き換える(元,C_Sharpか);
            if(新!=元){
                File.WriteAllText(ファイル,新,new UTF8Encoding(false));
                書き換えたもの.Add(相対);
            }
        }
        return 書き換えたもの;
    }
    /// <summary>完全名は型ごとに、using は使っている型の行き先ごとに書き換える。決められない旧名はそのまま残す。</summary>
    internal static string 文章を書き換える(string 文章,bool C_Sharpか){
        if(!C_Sharpか){
            return 完全名.Replace(文章,完全名を置き換える);
        }
        var 使う名前=本文の識別子(文章);
        var 結果=new StringBuilder();
        foreach(var 行 in 文章.Split('\n')){
            var 一致=using行.Match(行.TrimEnd('\r'));
            if(一致.Success&&旧名前空間の型.ContainsKey(一致.Groups["名前空間"].Value)){
                foreach(var 名前空間 in 行き先(一致.Groups["名前空間"].Value,使う名前)){
                    var 文="";
                    if(一致.Groups["global"].Success){
                        文="global ";
                    }
                    var 改行前="";
                    if(行.EndsWith('\r')){
                        改行前="\r";
                    }
                    var 新しい行=一致.Groups["字下げ"].Value+文+"using "+名前空間+";"+一致.Groups["残り"].Value+改行前;
                    if(名前空間==携帯向け名前空間){
                        結果.Append("#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER\n").Append(新しい行).Append('\n').Append("#endif\n");
                    }else{
                        結果.Append(新しい行).Append('\n');
                    }
                }
                continue;
            }
            結果.Append(完全名.Replace(行,完全名を置き換える)).Append('\n');
        }
        結果.Length--;
        return 結果.ToString();
    }
    private static string 完全名を置き換える(Match 一致){
        var 部分=一致.Groups["名前"].Value.Split('.');
        for(var 長さ=部分.Length;長さ>=2;長さ--){
            var 候補=string.Join(".",部分,0,長さ);
            if(旧名対応表.型.TryGetValue(候補,out var 型の新名)){
                return 一致.Groups["global"].Value+型の新名+残り(部分,長さ);
            }
        }
        for(var 長さ=部分.Length;長さ>=2;長さ--){
            var 候補=string.Join(".",部分,0,長さ);
            if(主な行き先.TryGetValue(候補,out var 名前空間の新名)){
                return 一致.Groups["global"].Value+名前空間の新名+残り(部分,長さ);
            }
        }
        return 一致.Value;
    }
    private static string 残り(string[]部分,int 長さ){
        if(長さ==部分.Length){
            return "";
        }
        return "."+string.Join(".",部分,長さ,部分.Length-長さ);
    }
    /// <summary>旧名前空間の型のうち本文で使っているものの行き先。使っている型が無ければ、いちばん多くの型が移った名前空間。</summary>
    private static IEnumerable<string>行き先(string 旧名前空間,HashSet<string>使う名前){
        var 結果=new SortedSet<string>(StringComparer.Ordinal);
        foreach(var 組 in 旧名前空間の型[旧名前空間]){
            if(使う名前.Contains(組.Key)){
                結果.Add(組.Value);
            }
        }
        if(結果.Count==0){
            結果.Add(主な行き先[旧名前空間]);
        }
        return 結果;
    }
    /// <summary>using・namespace の行、コメント、文字列を除いた本文の識別子。名前空間の名前に型名が一致しても、使っているとは数えない。</summary>
    private static HashSet<string>本文の識別子(string 文章){
        var 結果=new HashSet<string>(StringComparer.Ordinal);
        foreach(var 行 in 文章.Split('\n')){
            var 中身=行.Trim();
            if(中身.StartsWith("using ",StringComparison.Ordinal)||中身.StartsWith("global using ",StringComparison.Ordinal)||中身.StartsWith("namespace ",StringComparison.Ordinal)||中身.StartsWith("//",StringComparison.Ordinal)){
                continue;
            }
            foreach(Match 一致 in 識別子.Matches(Regex.Replace(行,"\"(?:[^\"\\\\]|\\\\.)*\"",""))){
                結果.Add(一致.Value);
            }
        }
        return 結果;
    }
    private static bool 除外か(string 相対){
        foreach(var 部分 in 相対.Split('/')){
            if(部分=="bin"||部分=="obj"||部分==".cge"){
                return true;
            }
        }
        return false;
    }
    private static Dictionary<string,Dictionary<string,string>>作る旧名前空間の型(){
        var 結果=new Dictionary<string,Dictionary<string,string>>(StringComparer.Ordinal);
        foreach(var 組 in 旧名対応表.型){
            var 旧名前空間=組.Key.Substring(0,組.Key.LastIndexOf('.'));
            if(!結果.TryGetValue(旧名前空間,out var 型一覧)){
                型一覧=new Dictionary<string,string>(StringComparer.Ordinal);
                結果.Add(旧名前空間,型一覧);
            }
            型一覧[組.Key.Substring(組.Key.LastIndexOf('.')+1)]=組.Value.Substring(0,組.Value.LastIndexOf('.'));
        }
        return 結果;
    }
    private static Dictionary<string,string>作る主な行き先(){
        var 結果=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var 組 in 旧名前空間の型){
            結果.Add(組.Key,組.Value.Values.GroupBy(値=>値,StringComparer.Ordinal).OrderByDescending(群=>群.Count()).ThenBy(群=>群.Key,StringComparer.Ordinal).First().Key);
        }
        return 結果;
    }
}
