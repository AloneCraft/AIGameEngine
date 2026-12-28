using System.Globalization;
using DuckDB.NET.Data;

namespace 統計庫;

/// <summary>元の値の 1 つの直し。元の値は書き換えず、データベースを作る時に重ねる。取り消した直しも、行は残す。</summary>
internal sealed record 訂正(int 番号,string 資料,IReadOnlyDictionary<string,string>欄,string 元の文字,string 直した文字,string 理由,string 根拠,string だれ,string 日,string 取り消した日){
    internal bool 効くか=>this.取り消した日.Length==0;
    internal string 欄の文=>訂正の帳簿.欄を書く(this.欄);
}

/// <summary>元の値の置き場。鍵の列の全部を決めると、値が 1 つに決まる。</summary>
internal sealed record 入り口(string 名,string フォルダー,bool ファイルの名が資料か,string[]鍵);

/// <summary>直した値の一覧。だれが、いつ、なぜ直したかを、元の値と分けて持つ。</summary>
internal sealed class 訂正の帳簿 {
    internal static readonly string[]見出し=["番号","資料","欄","元の文字","直した文字","理由","根拠","だれ","日","取り消した日"];
    internal static readonly 入り口 全国の表=new("2020年の全国の表","元_全国",true,["地域コード","鍵","列"]);
    internal static readonly 入り口 長い年の表=new("国勢調査の時系列","元_長い年",true,["年","扱い","地域コード","性","年齢","配偶関係"]);
    internal static readonly 入り口 世界の表=new("世界の表","元_世界",true,["国","年","時点","項目","性","年齢の下限","年齢の上限"]);
    internal static readonly 入り口 内訳の表=new("産業、配偶関係、学歴の表","元_内訳",false,["問い","年","地域コード","年齢の下限","区分"]);
    internal static readonly 入り口 出来事の表=new("出来事、世帯、所得の表","元_出来事",false,["何","年","地域コード"]);
    private static readonly 入り口[]入り口たち=[全国の表,長い年の表,世界の表,内訳の表,出来事の表];
    private readonly string 所;
    internal readonly List<訂正>全部=[];

    internal 訂正の帳簿(string 帳簿の所){
        this.所=Path.Combine(帳簿の所,"訂正.csv");
        if(!File.Exists(this.所)){ return; }
        表 元=new(this.所);
        this.全部.AddRange(元.行.Select(行=>new 訂正(int.Parse(元.値(行,"番号"),CultureInfo.InvariantCulture),元.値(行,"資料"),欄を読む(元.値(行,"欄")),元.値(行,"元の文字"),元.値(行,"直した文字"),元.値(行,"理由"),元.値(行,"根拠"),元.値(行,"だれ"),元.値(行,"日"),元.値(行,"取り消した日"))));
    }

    internal IReadOnlyList<訂正>効く物=>[..this.全部.Where(static 一つ=>一つ.効くか)];

    internal static string 欄を書く(IEnumerable<KeyValuePair<string,string>>欄)=>string.Join(';',欄.Select(static 一つ=>一つ.Key+"="+一つ.Value));

    /// <summary>「年=2010;何=出生;地域コード=23203」の形。鍵の順は問わない。</summary>
    internal static IReadOnlyDictionary<string,string>欄を読む(string 文){
        Dictionary<string,string>欄=[];
        foreach(var 一つ in 文.Split(';')){
            var 位=一つ.IndexOf('=');
            if(位<=0||!欄.TryAdd(一つ[..位],一つ[(位+1)..])){ throw new InvalidDataException($"訂正の欄「{文}」が読めない。「年=2010;何=出生;地域コード=23203」の形で書く"); }
        }
        return 欄;
    }

    internal static bool 数か(string 文)=>文=="-"||decimal.TryParse(文,NumberStyles.AllowDecimalPoint|NumberStyles.AllowThousands,CultureInfo.InvariantCulture,out _);

    /// <summary>ファイルを開かなくても分かる間違いを並べる。</summary>
    internal List<string>確かめる(帳簿 帳){
        List<string>悪い=[..this.全部.GroupBy(static 一つ=>一つ.番号).Where(static 組=>組.Count()>1).Select(static 組=>$"訂正 {組.Key}: 同じ番号が 2 つ以上ある")];
        foreach(var 一つ in this.全部){
            var 頭=$"訂正 {一つ.番号}: ";
            if(!帳.資料.ContainsKey(一つ.資料)){ 悪い.Add($"{頭}知らない資料 {一つ.資料}"); }
            if(new[]{ 一つ.理由,一つ.根拠,一つ.だれ,一つ.日 }.Any(string.IsNullOrWhiteSpace)){ 悪い.Add(頭+"理由、根拠、だれ、日のどれかが空"); }
            if(!数か(一つ.直した文字)){ 悪い.Add($"{頭}直した文字「{一つ.直した文字}」が数でない"); }
            if(一つ.元の文字==一つ.直した文字){ 悪い.Add(頭+"元の文字と同じ"); }
            if(new[]{ 一つ.日,一つ.取り消した日 }.Any(static 日=>日.Length>0&&!DateOnly.TryParseExact(日,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _))){ 悪い.Add(頭+"日の書き方が違う"); }
            if(帳.封印.封印した地域か([..一つ.欄.Values])){ 悪い.Add(頭+"封印した市の値は直せない"); }
        }
        foreach(var 組 in this.効く物.GroupBy(static 一つ=>(一つ.資料,欄を書く(一つ.欄.OrderBy(static 欄=>欄.Key,StringComparer.Ordinal)))).Where(static 組=>組.Count()>1)){ 悪い.Add($"訂正 {string.Join('、',組.Select(static 一つ=>一つ.番号))}: 同じ値を 2 回直している"); }
        return 悪い;
    }

    /// <summary>元の値の置き場を、そのまま読む文。値の列はどれも「文字」。</summary>
    internal static string 元(入り口 口,string 庫の所){
        var 所=庫.文字(Path.Combine(庫の所,口.フォルダー,"*.parquet"));
        if(口.ファイルの名が資料か){ return $"select parse_filename(filename,true) 資料,* exclude(filename) from read_parquet({所},filename=true)"; }
        return $"select * from read_parquet({所})";
    }

    private static string 条件(入り口 口,訂正 一つ)=>$"資料={庫.文字(一つ.資料)} and "+string.Join(" and ",口.鍵.Select(列=>$"coalesce(\"{列}\"::varchar,'')={庫.文字(一つ.欄[列])}"));

    /// <summary>直した値を重ねて読む文。直す物がなければ、元のまま読む。</summary>
    internal static string 重ねる(入り口 口,string 庫の所,IReadOnlyList<訂正>直し){
        var 文=元(口,庫の所);
        var 当たる=直し.Where(一つ=>置き場(庫の所,一つ.資料,一つ.欄)==口).ToArray();
        if(当たる.Length==0){ return 文; }
        return $"select * replace(case {string.Join(' ',当たる.Select(一つ=>$"when {条件(口,一つ)} then {庫.文字(一つ.直した文字)}"))} else 文字 end as 文字) from ({文})";
    }

    /// <summary>資料の名前と、書いてある鍵から、置き場を決める。</summary>
    internal static 入り口?置き場(string 庫の所,string 資料,IReadOnlyDictionary<string,string>欄)=>入り口たち.FirstOrDefault(口=>口.鍵.Length==欄.Count&&口.鍵.All(欄.ContainsKey)&&(!口.ファイルの名が資料か||File.Exists(Path.Combine(庫の所,口.フォルダー,資料+".parquet"))));

    /// <summary>1 つの直しが当たる値を探し、今の文字を返す。1 つに決まらなければ止まる。</summary>
    internal static string 今の文字(DuckDBConnection 線,string 庫の所,訂正 一つ){
        if(置き場(庫の所,一つ.資料,一つ.欄) is not { } 口){ throw new InvalidDataException($"訂正 {一つ.番号}: 「{一つ.資料}」に、欄「{一つ.欄の文}」の形の値はない。「元の値を探す」が表示する資料と欄を、そのまま使う"); }
        var 値=庫.文の列(線,$"select 文字 from ({元(口,庫の所)}) where {条件(口,一つ)} limit 2");
        if(値.Count!=1){
            var 数の文="2 つ以上ある";
            if(値.Count==0){ 数の文="ない"; }
            throw new InvalidDataException($"訂正 {一つ.番号}: 当たる値が、{数の文}（{一つ.資料}、{一つ.欄の文}）");
        }
        return 値[0];
    }

    /// <summary>公式の表が入れ替わった後に、古い直しを黙って重ねないための確かめ。値は表示しない。</summary>
    internal void 今も合うか(DuckDBConnection 線,string 庫の所){
        foreach(var 一つ in this.効く物){
            if(今の文字(線,庫の所,一つ)!=一つ.元の文字){ throw new InvalidDataException($"訂正 {一つ.番号}: 直す前の値が、今の表の値と違う。表が直されたかもしれないので、訂正を取り消すか、書き直す"); }
        }
    }

    /// <summary>ある地域と年の、元の値の全部。訂正の時に、そのまま使える欄を付ける。</summary>
    internal static IEnumerable<(string 資料,string 欄,string 文字)>探す(DuckDBConnection 線,string 庫の所,string 地域コード,int 年){
        foreach(var 口 in 入り口たち){
            var フォルダー=Path.Combine(庫の所,口.フォルダー);
            if(!Directory.Exists(フォルダー)||!Directory.EnumerateFiles(フォルダー,"*.parquet").Any()){ continue; }
            var 欄=string.Join("||';'||",口.鍵.Select(static 列=>$"'{列}='||coalesce(\"{列}\"::varchar,'')"));
            var 地域の列="地域コード";
            if(口==世界の表){ 地域の列="国"; }
            var 年の条件=$" and 年={年}";
            if(口==全国の表){
                if(年!=2020){ continue; }
                年の条件="";
            }
            foreach(var 行 in 庫.行(線,$"select 資料,{欄},文字 from ({元(口,庫の所)}) where \"{地域の列}\"={庫.文字(地域コード)}{年の条件} order by 1,2")){ yield return (行[0],行[1],行[2]); }
        }
    }

    /// <summary>新しい直しを足して書く。元の文字は、今の表から取る。</summary>
    internal 訂正 足す(DuckDBConnection 線,string 庫の所,帳簿 帳,string 資料,string 欄,string 直した文字,string 理由,string 根拠,string だれ,DateOnly 日){
        訂正 新しい=new(this.全部.Select(static 一つ=>一つ.番号).DefaultIfEmpty(0).Max()+1,資料,欄を読む(欄),"",直した文字,理由,根拠,だれ,日.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),"");
        // 封印した地域は、値を探しに行く前に断る。
        if(帳.封印.封印した地域か([..新しい.欄.Values])){ throw new InvalidDataException("封印した市の値は直せない"); }
        新しい=新しい with{ 元の文字=今の文字(線,庫の所,新しい) };
        this.全部.Add(新しい);
        var 悪い=this.確かめる(帳);
        if(悪い.Count>0){ throw new InvalidDataException("訂正を足せない。\n"+string.Join('\n',悪い)); }
        this.書く();
        return 新しい;
    }

    internal void 取り消す(int 番号,DateOnly 日){
        var 位=this.全部.FindIndex(一つ=>一つ.番号==番号&&一つ.効くか);
        if(位<0){ throw new InvalidDataException($"訂正 {番号} がないか、もう取り消してある"); }
        this.全部[位]=this.全部[位] with{ 取り消した日=日.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture) };
        this.書く();
    }

    private void 書く()=>表.書く(this.所,見出し,this.全部.Select(static 一つ=>new[]{ 一つ.番号.ToString(CultureInfo.InvariantCulture),一つ.資料,一つ.欄の文,一つ.元の文字,一つ.直した文字,一つ.理由,一つ.根拠,一つ.だれ,一つ.日,一つ.取り消した日 }));

    /// <summary>1 つの市の表に、その市の直しを重ねる。2020 年の全国の表の、同じ行と列を直す。重ねた番号を返す。</summary>
    internal static List<int>市の表に重ねる(読んだ表 表,string 資料,string 地域コード,IReadOnlyList<訂正>直し){
        List<int>重ねた=[];
        var 当たる=直し.Where(一つ=>一つ.資料==資料&&全国の表.鍵.Length==一つ.欄.Count&&全国の表.鍵.All(一つ.欄.ContainsKey)&&一つ.欄["地域コード"]==地域コード).ToArray();
        if(当たる.Length==0){ return 重ねた; }
        var 鍵=表.左.Where(static 一つ=>一つ.軸!="地域名").GroupBy(static 一つ=>一つ.行).ToDictionary(static 組=>組.Key,static 組=>string.Join('|',組.OrderBy(static 一つ=>一つ.軸,StringComparer.Ordinal).Select(static 一つ=>一つ.文字)));
        foreach(var 一つ in 当たる){
            var 位=表.値.FindIndex(欄=>鍵.GetValueOrDefault(欄.行,"")==一つ.欄["鍵"]&&欄.列.ToString(CultureInfo.InvariantCulture)==一つ.欄["列"]);
            if(位<0||表.値[位].文字!=一つ.元の文字){ throw new InvalidDataException($"訂正 {一つ.番号}: 市の表の中に、直す値が見つからない"); }
            表.値[位]=表.値[位] with{ 文字=一つ.直した文字 };
            重ねた.Add(一つ.番号);
        }
        return 重ねた;
    }
}
