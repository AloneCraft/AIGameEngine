using System.Globalization;
using System.Text.RegularExpressions;

namespace 統計庫;

/// <summary>市区町村のコードの移り変わり。「一部」は、元の町村が 2 つ以上に分かれたことを表す。</summary>
internal readonly record struct 移り(string 日,string 元,string 先,string 入り方);

/// <summary>公式の廃置分合の一覧の、改正事由の文を読む。知らない書き方があれば、推測せずに止める。</summary>
internal static partial class 合併 {
    [GeneratedRegex(@"(?<名>[^、()（）がのと]*)(?:\(|（[^、]*、|\([^、()]*、)(?<コード>\d{5})\)")]private static partial Regex 地域();
    [GeneratedRegex(@"^(?<元>.*?)が(?:合併|統合)し、(?<先>[^、]+)を新設$")]private static partial Regex 新設();
    [GeneratedRegex(@"^(?<元>.*)が(?<先>[^が]+)に編入$")]private static partial Regex 編入();
    [GeneratedRegex(@"が.*に(?:町制施行|市制施行|名称変更|区域変更|郡の区域変更)$")]private static partial Regex 変更();
    [GeneratedRegex(@"^[^の]+の[^の]+への政令指定都市(?:施行|移行)$")]private static partial Regex 政令();
    /// <summary>コードの引き継ぎに関わらない物。郡の廃止、区の新設、特例市などへの移行、区を分ける時（市の合計は変わらない）。</summary>
    [GeneratedRegex(@"(?:の廃止|の新設|市に移行|市へ移行)$|から分離し、.*を新設$|^[^、]*区\(\d{5}\)を分割し、.*を新設$")]private static partial Regex 関わらない();

    private static (string 名,string コード)[]並び(string 文)=>[..地域().Matches(文).Select(static 合う=>(合う.Groups["名"].Value,合う.Groups["コード"].Value))];

    /// <param name="行">見出しを除いた、公式の一覧の行。</param>
    internal static List<移り>読む(IEnumerable<string[]>行){
        List<移り>出=[];
        foreach(var (日,文) in 行.SelectMany(static 一行=>一行[7].Split('\n').Select(文=>(日:一行[6],文:文.Trim()))).Where(static 組=>組.文.Length>0).Distinct().Order()){ 出.AddRange(一文(日,文)); }
        return [..出.Where(static 移=>移.元!=移.先).Distinct()];
    }

    /// <summary>調べた日より後の移り変わりをたどり、最後のコードを返す。途中で分かれた物は、行き先の全部に印を付けて返す。</summary>
    internal static IEnumerable<(string コード,bool 分かれた)>たどる(string コード,string 日,ILookup<string,移り>移り,bool 分かれた=false,int 深さ=0){
        if(深さ>30){ throw new InvalidDataException($"{コード}: 移り変わりが、ぐるぐる回っている"); }
        // 同じ日に 2 つ続けて変わることがある。2 つ目からは、同じ日の物も見る。
        var 次=移り[コード].Where(一つ=>string.CompareOrdinal(一つ.日,日) is var 差&&(差>0||差==0&&深さ>0)).OrderBy(static 一つ=>一つ.日,StringComparer.Ordinal).ToArray();
        if(次.Length==0){ return [(コード,分かれた)]; }
        return 次.TakeWhile(一つ=>一つ.日==次[0].日).SelectMany(一つ=>たどる(一つ.先,一つ.日,移り,分かれた||一つ.入り方=="一部",深さ+1)).Distinct();
    }

    internal static IEnumerable<移り>一文(string 日,string 文){
        if(!DateOnly.TryParseExact(日,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _)){ throw new InvalidDataException($"廃置分合の日付「{日}」が読めない"); }
        // 上九一色村は、大字ごとに 2 つの市町へ分かれた。同じ日の別の文にも出てくる。
        if(文.Contains("大字",StringComparison.Ordinal)){
            foreach(var 句 in 文.Split("し、")){
                var 組=並び(句);
                var 分かれた=並び(文).First(static 一つ=>一つ.名.Contains("上九一色村",StringComparison.Ordinal)).コード;
                foreach(var (_,コード) in 組.SkipLast(1).Append((名:"",コード:分かれた)).DistinctBy(static 一つ=>一つ.Item2)){
                    var 入り方="全部";
                    if(コード==分かれた){ 入り方="一部"; }
                    yield return new(日,コード,組[^1].コード,入り方);
                }
            }
            yield break;
        }
        if(新設().Match(文) is { Success:true } 新){
            var 元=並び(新.Groups["元"].Value);
            var 先=並び(新.Groups["先"].Value);
            string 先のコード;
            if(先.Length==1){
                先のコード=先[0].コード;
            }else{
                // 元の 1 つと同じ名前の市町村を新設した時は、コードが書いてない。
                var 同じ名=元.Where(一つ=>一つ.名==新.Groups["先"].Value).ToArray();
                if(同じ名.Length!=1){ throw new InvalidDataException($"新設した市町村のコードが分からない: {日} {文}"); }
                先のコード=同じ名[0].コード;
            }
            foreach(var (_,コード) in 元){ yield return new(日,コード,先のコード,"全部"); }
        }else if(編入().Match(文) is { Success:true } 編){
            var 先=並び(編.Groups["先"].Value);
            if(先.Length!=1){ throw new InvalidDataException($"編入の先が 1 つでない: {日} {文}"); }
            foreach(var (_,コード) in 並び(編.Groups["元"].Value)){ yield return new(日,コード,先[0].コード,"全部"); }
        }else if(変更().IsMatch(文)||政令().IsMatch(文)){
            // 「甲(1)、乙(2)が甲(3)、乙(4)に」のように、前半と後半が同じ数だけ並ぶ。コードが 1 つだけなら、変わっていない。
            var 組=並び(文);
            if(組.Length==1){ yield break; }
            if(組.Length%2!=0||組.Length==0){ throw new InvalidDataException($"変わる前と後の数が違う: {日} {文}"); }
            for(var 番=0;番<組.Length/2;番++){ yield return new(日,組[番].コード,組[番+組.Length/2].コード,"全部"); }
        }else if(!関わらない().IsMatch(文)){
            throw new InvalidDataException($"知らない書き方の改正事由: {日} {文}");
        }
    }
}
