using System.Globalization;

namespace 統計庫;

/// <summary>1 つの統計表の、1 つの版。</summary>
internal sealed record 資料(string 名,string 調査,string 題,string 番号,int 種別,DateOnly 始まり,DateOnly 終わり,DateOnly?公表,string 公表の確かさ,string 細かさ,string 読み方){
    internal string 場所{
        get{
            // 統計表の番号がない公式の一覧は、取る先をそのまま書く。
            if(this.番号.StartsWith("https://www.e-stat.go.jp/",StringComparison.Ordinal)){ return this.番号; }
            return $"https://www.e-stat.go.jp/stat-search/file-download?statInfId={this.番号}&fileKind={this.種別}";
        }
    }
}

internal sealed record 控え(string 名,long 大きさ,string 指紋,string 取った日);

/// <summary>Git に置く、出典などの帳簿。値は 1 つも持たない。</summary>
internal sealed class 帳簿 {
    internal readonly string 所;
    internal readonly Dictionary<string,資料>資料;
    internal readonly Dictionary<string,控え>控え;
    internal readonly 封印 封印;
    /// <summary>資料ごとの、登録した見出しの形。</summary>
    internal readonly Dictionary<string,表の形[]>形;

    internal 帳簿(string 所){
        this.所=所;
        var 元=this.開く("資料");
        this.資料=元.行.Select(行=>new 資料(元.値(行,"資料"),元.値(行,"調査"),元.値(行,"題"),元.値(行,"統計表の番号"),int.Parse(元.値(行,"ファイルの種別"),CultureInfo.InvariantCulture),日(元.値(行,"対象の始まり")),日(元.値(行,"対象の終わり")),日か(元.値(行,"公表の日")),元.値(行,"公表の日の確かさ"),元.値(行,"細かさ"),元.値(行,"読み方"))).ToDictionary(static 一つ=>一つ.名);
        var 写し=this.開く("ファイル");
        this.控え=写し.行.Select(行=>new 控え(写し.値(行,"資料"),long.Parse(写し.値(行,"大きさ"),CultureInfo.InvariantCulture),写し.値(行,"指紋"),写し.値(行,"取った日"))).ToDictionary(static 一つ=>一つ.名);
        this.封印=new(this.開く("封印の一覧"));
        var 形=this.開く("表の形");
        this.形=形.行.Select(行=>new 表の形(形,行)).GroupBy(static 一つ=>一つ.資料).ToDictionary(static 組=>組.Key,static 組=>組.ToArray());
    }

    internal 表 開く(string 名)=>new(Path.Combine(this.所,名+".csv"));

    internal void 控えを書く()=>表.書く(Path.Combine(this.所,"ファイル.csv"),["資料","大きさ","指紋","取った日"],this.控え.Values.OrderBy(static 一つ=>一つ.名,StringComparer.Ordinal).Select(static 一つ=>new[]{ 一つ.名,一つ.大きさ.ToString(CultureInfo.InvariantCulture),一つ.指紋,一つ.取った日 }));

    private static DateOnly 日(string 文)=>DateOnly.ParseExact(文,"yyyy-MM-dd",CultureInfo.InvariantCulture);

    private static DateOnly?日か(string 文){
        if(文.Length==0){ return null; }
        return 日(文);
    }

    /// <summary>帳簿のつじつまを調べ、直すべき所を並べる。統計の根がある時は、CSV の全部に出典があるかも調べる。</summary>
    internal List<string>確かめる(string?統計の根){
        List<string>悪い=[];
        foreach(var 一つ in this.資料.Values){
            if(一つ.終わり<一つ.始まり){ 悪い.Add($"資料 {一つ.名}: 対象の期間が逆"); }
            if(一つ.公表 is { } 公表&&公表<一つ.終わり){ 悪い.Add($"資料 {一つ.名}: 公表の日が対象の期間より前"); }
            if((一つ.公表 is null)!=(一つ.公表の確かさ=="不明")){ 悪い.Add($"資料 {一つ.名}: 公表の日と、その確かさが合わない"); }
            if(一つ.公表の確かさ is not ("確かめた" or "概況の日" or "不明")){ 悪い.Add($"資料 {一つ.名}: 知らない確かさ {一つ.公表の確かさ}"); }
            if(this.封印.調べる(一つ)==扱い.取らない){ 悪い.Add($"資料 {一つ.名}: 取らないと決めた表が帳簿にある"); }
        }
        foreach(var 名 in this.控え.Keys.Where(名=>!this.資料.ContainsKey(名))){ 悪い.Add($"ファイル {名}: 資料の帳簿にない"); }
        var 書き出し=this.開く("書き出し");
        HashSet<string>出典あり=[];
        foreach(var 行 in 書き出し.行){
            出典あり.Add(書き出し.値(行,"CSV"));
            var 名=書き出し.値(行,"資料");
            if(!this.資料.ContainsKey(名)){ 悪い.Add($"書き出し {書き出し.値(行,"CSV")}: 知らない資料 {名}"); }
        }
        // 「どの CSV にも出典がある」だけでは、一部の年の出典の抜けを見つけられない。書き出しに使う資料の全部を調べる。
        var 出典=書き出し.行.Select(行=>(書き出し.値(行,"CSV"),書き出し.値(行,"資料"))).ToHashSet();
        var 作り方=this.開く("CSVの形");
        foreach(var 行 in 作り方.行){
            foreach(var 名 in 作り方.値(行,"資料").Split(';')){
                if(!出典.Contains((作り方.値(行,"CSV"),名))){ 悪い.Add($"CSV {作り方.値(行,"CSV")}: 資料 {名} の出典の行がない"); }
            }
        }
        if(統計の根 is null){ return 悪い; }
        var ある=Directory.EnumerateFiles(統計の根,"*.csv",SearchOption.AllDirectories).Select(所=>Path.GetRelativePath(統計の根,所).Replace('\\','/')).Where(static 名=>!名.StartsWith("庫/",StringComparison.Ordinal)&&!名.StartsWith("印/",StringComparison.Ordinal)).ToHashSet();
        悪い.AddRange(ある.Where(名=>!出典あり.Contains(名)).Order(StringComparer.Ordinal).Select(static 名=>$"CSV {名}: 出典の行がない"));
        // 取っておく表は、保管場所へ移した後は、ここにないのが正しい。
        悪い.AddRange(出典あり.Where(名=>!ある.Contains(名)&&!名.StartsWith("取っておく/",StringComparison.Ordinal)).Order(StringComparer.Ordinal).Select(static 名=>$"CSV {名}: 帳簿にあるが、ファイルがない"));
        return 悪い;
    }
}
