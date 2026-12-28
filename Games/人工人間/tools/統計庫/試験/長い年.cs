namespace 統計庫;

public class 時系列の試験 {
    /// <summary>作り物の、市区町村の年齢 3 区分の 1 枚のシート。値は、総数、男、女の順に人数を渡す。</summary>
    internal static List<string[]>三区分(int 年,string 印,params (string コード,string 名,int 男,int 女)[]市){
        static string[]四つ(int 数)=>[$"{数*6}",$"{数}",$"{数*3}",$"{数*2}"];
        string[]空=["","","",""];
        return [
            ["国勢調査　時系列データ"],[$"第６表　年齢（3区分），男女別人口（{年}）{印}"],
            ["年次（西暦）","年次（和暦）","","地域","人口"],
            [..空,"総数","","","","男","","","","女","","",""],
            [..空,..Enumerable.Repeat(new[]{ "総数","15歳未満","15～64歳","65歳以上" },3).SelectMany(static 一つ=>一つ)],
            [..空,..Enumerable.Repeat("（人）",12)],
            ..市.Select(一つ=>new[]{ $"{年}年","",一つ.コード,一つ.名 }.Concat(四つ(一つ.男+一つ.女)).Concat(四つ(一つ.男)).Concat(四つ(一つ.女)).ToArray()),
            [""],
        ];
    }

    internal static List<string[]>県の五歳(params (int 年,string 印)[]年){
        string[]二つ=["",""];
        string[]年齢=["総数","0～4歳","80～84歳（80歳以上）","（再掲）15歳未満"];
        return [
            ["第３表"],
            ["地域","年齢（5歳階級）",..年.SelectMany(static 一つ=>new[]{ $"{一つ.年}年","","","","","","" })],
            [..二つ,..年.SelectMany(static _=>new[]{ "人口","","","年齢，男女別割合","","","人口性比" })],
            [..二つ,..年.SelectMany(static _=>new[]{ "総数","男","女","総数","男","女","" })],
            [..二つ,..年.SelectMany(static 一つ=>Enumerable.Repeat(一つ.印,7))],
            [..二つ,..年.SelectMany(static _=>new[]{ "（人）","（人）","（人）","（％）","（％）","（％）","-" })],
            ..年齢.Select((齢,番)=>new[]{ "23000_愛知県",齢 }.Concat(年.SelectMany(_=>new[]{ $"{(番+1)*2}",$"{番+1}",$"{番+1}","1","1","1","1" })).ToArray()),
        ];
    }

    [Fact]public void 三区分の表(){
        var 値=時系列.三区分の表(三区分(1980,"",("23203","一宮市",2,3))).ToArray();
        Assert.Equal(12,値.Length);
        Assert.Contains(new 年の値(1980,時系列.数えた値,"23203","一宮市","女","15～64歳","","9"),値);
        {
            //公式の推計のシートには、その印が付く
            Assert.All(時系列.三区分の表(三区分(2020,"【不詳補完値】",("23203","一宮市",2,3))),static 一つ=>Assert.Equal(時系列.補った値,一つ.扱い));
        }
        {
            //列が入れ替わった表は、読まずに止まる
            var 違う=三区分(1980,"",("23203","一宮市",2,3));
            違う[4][5]="65歳以上";
            Assert.Throws<InvalidDataException>(()=>時系列.三区分の表(違う).ToArray());
        }
    }

    [Fact]public void 県の五歳の表(){
        var 年=Enumerable.Range(0,20).Select(static 番=>(1920+番*5,"")).Append((2020,"※")).ToArray();
        var 値=時系列.県の五歳の表(県の五歳(年)).ToArray();
        Assert.Contains(new 年の値(1920,時系列.数えた値,"23000","愛知県","男","0～4歳","","2"),値);
        Assert.Contains(new 年の値(2020,時系列.補った値,"23000","愛知県","総数","総数","","2"),値);
        Assert.Throws<InvalidDataException>(()=>時系列.県の五歳の表(県の五歳((1920,""))).ToArray());
    }

    [Fact]public void 全国の配偶関係の表(){
        List<string[]>行=[["年次（西暦）","","男女","年齢（5歳階級）","※","実数"],["","","","","","総数","未婚","有配偶","死別","離別"],["","","","","","（人）"],["1920年","","男","15～19歳","","9","4","3","1","1"],["2020年","","男","15～19歳","※","9","4","3","1","1"]];
        var 値=時系列.全国の配偶関係の表(行).ToArray();
        Assert.Equal(10,値.Length);
        Assert.Contains(new 年の値(1920,時系列.数えた値,"00000","全国","男","15～19歳","未婚","4"),値);
        Assert.Contains(new 年の値(2020,時系列.補った値,"00000","全国","男","15～19歳","離別","1"),値);
    }
}

public class 長い年の試験 {
    private static readonly 帳簿 帳=new(作り物.帳簿の所);

    [Fact]public void 入れる(){
        using 仮の所 所=new();
        長い年 先=new(Path.Combine(所.根,"普段"),Path.Combine(所.根,"保管"));
        var 名=長い年.三区分+"23愛知県";
        {
            //封印した市の値は、保管場所の側にだけ入る
            var 値=時系列.三区分の表(時系列の試験.三区分(1980,"",("23203","一宮市",2,3),("23206","春日井市",4,5)));
            Assert.Equal((12,12),先.入れる(名,値,帳.封印));
            using var 線=new DuckDB.NET.Data.DuckDBConnection("Data Source=:memory:");
            線.Open();
            Assert.Equal(["23203"],庫.文の列(線,$"select distinct 地域コード from read_parquet({庫.文字(Path.Combine(先.ふつう,名+".parquet"))})"));
            Assert.Equal(["23206"],庫.文の列(線,$"select distinct 地域コード from read_parquet({庫.文字(Path.Combine(先.保管,名+".parquet"))})"));
        }
        {
            //前と違う物では、上書きしないで止まる
            Assert.Throws<InvalidDataException>(()=>先.入れる(名,時系列.三区分の表(時系列の試験.三区分(1980,"",("23203","一宮市",2,4))),帳.封印));
        }
    }
}
