using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace 統計庫;

/// <summary>e-Stat の一覧に並ぶ、1 つの表の案内。値は 1 つも含まない。</summary>
internal sealed record 表の案内(string 表の番号,string 題,string 小さい題,int 年,DateOnly 公開,string 番号,int[]種別);

/// <summary>e-Stat の一覧に並ぶ、統計の 1 冊か、分類の 1 つ。</summary>
internal sealed record 本の案内(string 題,DateOnly?公開,string 場所);

/// <summary>e-Stat の一覧のページを読む。表のファイルは開かない。形が思っていた物と違えば、「ない」とせずに止まる。</summary>
internal sealed partial class 一覧(HttpClient 網) {
    private const string 頭="https://www.e-stat.go.jp";
    private const string ない印="統計データはありませんでした";
    private const int ページの上限=50;
    private readonly SemaphoreSlim 枠=new(3);
    private readonly Dictionary<string,Task<string>>読んだ=[];

    [GeneratedRegex(@"<(script|style)\b.*?</\1>|<!--.*?-->",RegexOptions.Singleline)]private static partial Regex 要らない所();
    [GeneratedRegex(@"<[^>]+>")]private static partial Regex 札();
    [GeneratedRegex(@"[\s\u00A0]+")]private static partial Regex 空き();
    [GeneratedRegex(@"<article class=""stat-dataset_list-item"">(.*?)</article>",RegexOptions.Singleline)]private static partial Regex 一つの表();
    [GeneratedRegex(@"^(.*?)(<a\b[^>]*\bjs-data\b[^>]*>)(.*?)</a>(.*)$",RegexOptions.Singleline)]private static partial Regex 表の名();
    [GeneratedRegex(@"^表番号 ?(\S+) ?(.*)$")]private static partial Regex 番号と題();
    [GeneratedRegex(@"調査年月 ?(\d{4})年.*?公開（更新）日 ?(\d{4}-\d{2}-\d{2})")]private static partial Regex 年と公開();
    [GeneratedRegex(@"file-download\?statInfId=(\d{12})&(?:amp;)?fileKind=(\d)")]private static partial Regex 取る先();
    [GeneratedRegex(@"class=""stat-title(?:-has-child)?""[^>]*>((?:(?!class=""stat-title).)*?)<span class=""stat-pc"">((?:(?!class=""stat-title).)*)",RegexOptions.Singleline)]private static partial Regex 一つの本();
    [GeneratedRegex(@"公開（更新）日(?:&nbsp;|\s)*</span>\s*(\d{4}-\d{2}-\d{2})")]private static partial Regex 公開の日();
    [GeneratedRegex(@"<a (?:tabindex=""\d+"" )?href=""(/stat-search/files\?[^""]*)""")]private static partial Regex つなぎ();
    [GeneratedRegex(@"stat-paginate-index[^>]*>\s*\d+/(\d+)ページ")]private static partial Regex ページの数();

    private static string 文にする(string 元)=>空き().Replace(WebUtility.HtmlDecode(札().Replace(元," "))," ").Trim();

    private static DateOnly 日(string 文)=>DateOnly.ParseExact(文,"yyyy-MM-dd",CultureInfo.InvariantCulture);

    /// <summary>表が並ぶページを読む。まだ 1 つも公開されていない時だけ、空で返す。</summary>
    internal static List<表の案内>表たち(string 紙){
        紙=要らない所().Replace(紙,"");
        List<表の案内>答え=[];
        foreach(Match 一つ in 一つの表().Matches(紙)){
            // 「上巻」のような、区切りだけの行がある。
            if(取る先().Matches(一つ.Value) is not { Count:>0 } 先){ continue; }
            var 名=表の名().Match(一つ.Groups[1].Value);
            var (番号,題)=("",文にする(名.Groups[1].Value));
            // 解説や正誤情報には、表の番号がない。
            if(番号と題().Match(題) is { Success:true } 左){ (番号,題)=(左.Groups[1].Value,左.Groups[2].Value); }
            var 右=年と公開().Match(文にする(名.Groups[4].Value));
            if(!名.Success){ throw new InvalidDataException("一覧の形が変わった。表の題が読めない"); }
            // 月ごとの表のように、年と公開の日の書き方が違う物は、探す物ではない。
            if(!右.Success){ continue; }
            var 小さい題=文にする(名.Groups[3].Value);
            if(題.Length==0){ (題,小さい題)=(小さい題,""); }
            答え.Add(new(番号,題,小さい題,int.Parse(右.Groups[1].ValueSpan,CultureInfo.InvariantCulture),日(右.Groups[2].Value),先[0].Groups[1].Value,[..先.Select(static 口=>int.Parse(口.Groups[2].ValueSpan,CultureInfo.InvariantCulture))]));
        }
        if(答え.Count==0&&!紙.Contains(ない印,StringComparison.Ordinal)){ throw new InvalidDataException("一覧の形が変わった。表が 1 つも読めない"); }
        return 答え;
    }

    /// <summary>統計の本か、分類が並ぶページを読む。</summary>
    internal static List<本の案内>本たち(string 紙){
        紙=要らない所().Replace(紙,"");
        List<本の案内>答え=[];
        foreach(Match 一つ in 一つの本().Matches(紙)){
            var 場所="";
            // 見出しだけの分類には、つなぎがない。題のすぐ前のつなぎを使う。
            var 前=つなぎ().Matches(紙[..一つ.Index]);
            if(前.Count>0){ 場所=頭+WebUtility.HtmlDecode(前[^1].Groups[1].Value); }
            // 分類だけの見出しには、公開の日がない。
            DateOnly?公開=null;
            if(公開の日().Match(一つ.Groups[2].Value) is { Success:true } 日付){ 公開=日(日付.Groups[1].Value); }
            答え.Add(new(文にする(一つ.Groups[1].Value).TrimStart('■'),公開,場所));
        }
        if(答え.Count==0){ throw new InvalidDataException("一覧の形が変わった。統計の名前が 1 つも読めない"); }
        return 答え;
    }

    /// <summary>1 冊の中の、表が並ぶページの場所。</summary>
    internal static List<string>枝たち(string 紙){
        List<string>答え=[..つなぎ().Matches(要らない所().Replace(紙,"")).Select(static 一つ=>WebUtility.HtmlDecode(一つ.Groups[1].Value)).Where(static 所=>所.Contains("layout=datalist",StringComparison.Ordinal)&&所.Contains("tclass1=",StringComparison.Ordinal)).Select(static 所=>場所だけ(頭+所)).Distinct()];
        if(答え.Count==0){ throw new InvalidDataException("一覧の形が変わった。本の中の分類が読めない"); }
        return 答え;
    }

    internal async Task<List<string>>枝たちを読む(string 場所)=>枝たち(await this.読む($"{頭}/stat-search/files?page=1&{場所}"));

    private Task<string>読む(string 場所){
        lock(this.読んだ){
            if(!this.読んだ.TryGetValue(場所,out var 紙)){
                紙=this.取る(場所);
                this.読んだ.Add(場所,紙);
            }
            return 紙;
        }
    }

    private async Task<string>取る(string 場所){
        if(!場所.StartsWith(頭+"/stat-search/files?",StringComparison.Ordinal)){ throw new InvalidDataException($"一覧のページでない所は開かない: {場所}"); }
        await this.枠.WaitAsync();
        try{
            for(var 回=1;;回++){
                try{
                    return await 網.GetStringAsync(場所);
                }catch(HttpRequestException)when(回<3){
                    await Task.Delay(TimeSpan.FromSeconds(3*回));
                }
            }
        }finally{
            this.枠.Release();
        }
    }

    private async Task<List<T>>全部<T>(string 場所,Func<string,List<T>>分ける){
        var 初め=await this.読む($"{頭}/stat-search/files?page=1&{場所}");
        List<T>答え=分ける(初め);
        var 数=1;
        if(ページの数().Match(初め) is { Success:true } 合う){ 数=int.Parse(合う.Groups[1].ValueSpan,CultureInfo.InvariantCulture); }
        if(数>ページの上限){ throw new InvalidDataException($"一覧が {数} ページもある。見張りの場所をもっと絞る"); }
        for(var 番=2;番<=数;番++){ 答え.AddRange(分ける(await this.読む($"{頭}/stat-search/files?page={番}&{場所}"))); }
        return 答え;
    }

    /// <param name="場所">一覧の住所の、ページの番号より後ろ。</param>
    internal Task<List<表の案内>>表たちを読む(string 場所)=>this.全部(場所,表たち);

    internal Task<List<本の案内>>本たちを読む(string 場所)=>this.全部(場所,本たち);

    /// <summary>つなぎの住所から、ページの番号を外す。</summary>
    internal static string 場所だけ(string 住所)=>string.Join('&',new Uri(住所).Query.TrimStart('?').Split('&').Where(static 一つ=>!一つ.StartsWith("page=",StringComparison.Ordinal)));
}
