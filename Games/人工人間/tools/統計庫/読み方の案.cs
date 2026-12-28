using System.Globalization;
using System.Text.RegularExpressions;

namespace 統計庫;

/// <summary>公式の表の見出しが変わった時の、読み替えの 1 つの案。見出しだけを読み替え、値は 1 つも書けない。</summary>
internal sealed record 案(int 番号,string 資料,string 書いてある見出し,string 読む時の見出し,string わけ,string 作った人,string 作った日,string 認めた人,string 認めた日){
    internal bool 認めたか=>this.認めた人.Length>0;
}

/// <summary>読み替えの案の一覧。人が認めるまで、取り込みには使わない。</summary>
internal sealed partial class 読み方の案 {
    private static readonly string[]見出し=["番号","資料","書いてある見出し","読む時の見出し","わけ","案を作った人","案の日","認めた人","認めた日"];
    private readonly string 所;
    internal readonly List<案>全部=[];

    [GeneratedRegex(@"\d{4}")]private static partial Regex 年の形();
    [GeneratedRegex(@"_総覧(_\d\d[^_]*)?$")]private static partial Regex 県の形();

    internal 読み方の案(string 帳簿の所){
        this.所=Path.Combine(帳簿の所,"読み方の案.csv");
        if(!File.Exists(this.所)){ return; }
        表 元=new(this.所);
        this.全部.AddRange(元.行.Select(static 行=>new 案(int.Parse(行[0],CultureInfo.InvariantCulture),行[1],行[2],行[3],行[4],行[5],行[6],行[7],行[8])));
        if(!元.見出し.SequenceEqual(見出し)){ throw new InvalidDataException("読み方の案の見出しが違う"); }
    }

    /// <summary>年と県を除いた、表の種類。同じ種類の、後の年の表にも同じ読み替えを当てる。</summary>
    internal static string 種類(string 資料)=>年の形().Replace(県の形().Replace(見張り.幹(資料),"_総覧"),"");

    /// <summary>その表に当てる読み替え。案を作った表の年から後だけに当てる。</summary>
    internal IReadOnlyDictionary<string,string>当てる物(帳簿 帳,資料 表,bool 案も)=>this.全部.Where(一つ=>(案も||一つ.認めたか)&&種類(一つ.資料)==種類(表.名)&&帳.資料.TryGetValue(一つ.資料,out var 元)&&元.終わり<=表.終わり).GroupBy(static 一つ=>表の形.整える(一つ.書いてある見出し)).ToDictionary(static 組=>組.Key,static 組=>組.Last().読む時の見出し);

    /// <summary>見出しの文字だけを置き換える。ほかの文字には触らない。</summary>
    internal static IEnumerable<string[]>当てる(IEnumerable<string[]>行,IReadOnlyDictionary<string,string>替え){
        if(替え.Count==0){ return 行; }
        return 行.Select(値=>値.Select(文=>替え.GetValueOrDefault(表の形.整える(文),文)).ToArray());
    }

    /// <summary>数の読み替えと、知らない見出しへの読み替えは断る。</summary>
    internal 案 出す(string 資料,string 書いてある見出し,string 読む時の見出し,string わけ,string 作った人,DateOnly 日){
        if(訂正の帳簿.数か(表の形.整える(書いてある見出し))||書いてある見出し.Trim().Length==0){ throw new InvalidDataException("読み替えられるのは見出しだけ。数や空の欄は読み替えない。値の直しには「訂正する」を使う"); }
        if(!出来事の表.知っている見出し.Contains(読む時の見出し)){ throw new InvalidDataException($"「{読む時の見出し}」は、この道具が読む見出しでない。使えるのは {string.Join('、',出来事の表.知っている見出し)}"); }
        if(new[]{ 資料,わけ,作った人 }.Any(string.IsNullOrWhiteSpace)){ throw new InvalidDataException("資料、わけ、だれのどれかが空"); }
        案 新しい=new(this.全部.Select(static 一つ=>一つ.番号).DefaultIfEmpty(0).Max()+1,資料,書いてある見出し,読む時の見出し,わけ,作った人,文(日),"","");
        this.全部.Add(新しい);
        this.書く();
        return 新しい;
    }

    internal 案 認める(int 番号,string だれ,DateOnly 日){
        var 位=this.全部.FindIndex(一つ=>一つ.番号==番号&&!一つ.認めたか);
        if(位<0||string.IsNullOrWhiteSpace(だれ)){ throw new InvalidDataException($"案 {番号} がないか、もう認めてあるか、認める人の名前が空"); }
        this.全部[位]=this.全部[位] with{ 認めた人=だれ,認めた日=文(日) };
        this.書く();
        return this.全部[位];
    }

    /// <summary>まだ認めていない案だけを消す。</summary>
    internal void 捨てる(int 番号){
        if(this.全部.RemoveAll(一つ=>一つ.番号==番号&&!一つ.認めたか)==0){ throw new InvalidDataException($"案 {番号} がないか、もう認めてある"); }
        this.書く();
    }

    private static string 文(DateOnly 日)=>日.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);

    private void 書く()=>表.書く(this.所,見出し,this.全部.Select(static 一つ=>new[]{ 一つ.番号.ToString(CultureInfo.InvariantCulture),一つ.資料,一つ.書いてある見出し,一つ.読む時の見出し,一つ.わけ,一つ.作った人,一つ.作った日,一つ.認めた人,一つ.認めた日 }));

    /// <summary>値の始まる前の行だけを、見出しとして返す。数だけの欄は、隠す。</summary>
    internal static IEnumerable<string>見出しだけ(IEnumerable<string[]>行){
        foreach(var 値 in 行.Take(20)){
            var 欄=値.Select(表の形.整える).ToArray();
            // 年と項目の番号のほかの数が並ぶか、地域の番号と名前で始まれば、値の行。
            var 数たち=欄.Where(訂正の帳簿.数か).ToArray();
            if(地域の行().IsMatch(欄.FirstOrDefault(static 文=>文.Length>0)??"")||数たち.Count(static 文=>!年の形().IsMatch(文)||文.Length!=4)>=2){ yield break; }
            var 出す=欄.Select((文,列)=>(文,列)).Where(static 一つ=>一つ.文.Length>0).Select(static 一つ=>{
                if(訂正の帳簿.数か(一つ.文)&&一つ.文.Length!=4){ return $"{一つ.列+1} 列目「（数）」"; }
                return $"{一つ.列+1} 列目「{一つ.文}」";
            }).ToArray();
            if(出す.Length>0){ yield return string.Join('、',出す); }
        }
    }

    [GeneratedRegex(@"^(\d{2,5}\D|全国)")]private static partial Regex 地域の行();
}
