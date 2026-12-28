using System.Globalization;

namespace 統計庫;

internal enum 扱い { ふつう,保管場所だけ,取らない }

/// <summary>見てはいけない物の決まり。名前と条件だけを持ち、値は持たない。</summary>
internal sealed class 封印 {
    private readonly record struct 条件(string 種類,string 資料,string 調査,int?年から,string 細かさ,string 地域コード,string 地域の名前);

    private readonly 条件[]一覧;

    internal 封印(表 元){
        this.一覧=[..元.行.Select(行=>new 条件(元.値(行,"種類"),元.値(行,"資料"),元.値(行,"調査"),年(元.値(行,"対象の年から")),元.値(行,"細かさ"),元.値(行,"地域コード"),元.値(行,"地域の名前")))];
        foreach(var 一つ in this.一覧){
            var 書き方=一つ.種類 switch{
                "取らない"=>一つ.調査.Length>0&&一つ.年から is not null&&一つ.細かさ.Length>0,
                "資料"=>一つ.資料.Length>0,
                "地域"=>一つ.地域コード.Length==5&&一つ.地域の名前.Length>0,
                _=>false,
            };
            if(!書き方){ throw new InvalidDataException($"封印の一覧の「{一つ.種類}」の行に、足りない欄があるか、知らない種類である"); }
        }
    }

    private static int?年(string 文){
        if(文.Length==0){ return null; }
        return int.Parse(文,CultureInfo.InvariantCulture);
    }

    /// <summary>ダウンロードの前に調べる。</summary>
    internal 扱い 調べる(資料 表){
        if(this.一覧.Any(一つ=>一つ.種類=="取らない"&&一つ.調査==表.調査&&表.終わり.Year>=一つ.年から&&一つ.細かさ==表.細かさ)){ return 扱い.取らない; }
        if(this.一覧.Any(一つ=>一つ.種類=="資料"&&一つ.資料==表.名)){ return 扱い.保管場所だけ; }
        return 扱い.ふつう;
    }

    /// <summary>封印した地域の番号と名前。値は含まない。</summary>
    internal string[]地域の名たち=>[..this.一覧.Where(static 一つ=>一つ.種類=="地域").SelectMany(static 一つ=>new[]{ 一つ.地域コード,一つ.地域の名前,一つ.地域の名前+"市" }).Distinct()];

    /// <summary>行のどこかに、封印した地域のコードか名前があるか。古い表は、名前の字の間に空白がある。</summary>
    internal bool 封印した地域か(ReadOnlySpan<string>行){
        foreach(var 一つ in this.一覧){
            if(一つ.種類!="地域"){ continue; }
            foreach(var 元の値 in 行){
                var 値=表の形.整える(元の値);
                if(値.Contains(一つ.地域の名前,StringComparison.Ordinal)||値.StartsWith(一つ.地域コード,StringComparison.Ordinal)){ return true; }
            }
        }
        return false;
    }
}

/// <summary>原本と封印した物を置く、リポジトリの外のフォルダー。</summary>
internal sealed class 保管場所 {
    internal const string 変数="STATISTICS_VAULT";
    internal readonly string 根;

    internal 保管場所(string?根){
        if(string.IsNullOrWhiteSpace(根)){ throw new InvalidOperationException($"環境変数 {変数} に、リポジトリの外の保管場所を書く"); }
        this.根=Path.GetFullPath(根);
        // リンクの先がリポジトリの中という置き方も止める。まだない所は、リポジトリの外だと確かめてから作る。
        var 本当=this.根;
        var まだない=!Directory.Exists(this.根);
        if(!まだない&&new DirectoryInfo(this.根).ResolveLinkTarget(true) is { } 先){ 本当=先.FullName; }
        for(var 上=new DirectoryInfo(本当);上 is not null;上=上.Parent){
            if(Path.Exists(Path.Combine(上.FullName,".git"))){ throw new InvalidOperationException($"保管場所 {this.根} が、Git のリポジトリの中にある"); }
        }
        if(まだない){
            Directory.CreateDirectory(this.根);
            Console.Error.WriteLine($"保管場所がなかったので作った: {this.根}");
        }
    }

    /// <summary>1 つの表に 1 つのフォルダー。</summary>
    internal string 原本の所(資料 表)=>Path.Combine(this.根,"原本",表.名);

    internal string 原本(資料 表)=>Path.Combine(this.原本の所(表),"原本");

    internal string 取っておく=>Path.Combine(this.根,"取っておく");
}
