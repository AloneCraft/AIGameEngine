using DuckDB.NET.Data;

namespace 統計庫;

public class 出来事の表の試験 {
    private static readonly string[]件数の見出し=["","出生数","死亡数","婚姻件数","離婚件数"];

    [Fact,Trait("Category","Unit")]public void 総覧(){
        {
            //政令指定都市は、名前だけの全体の行を使い、区の行は使わない。番号のない保健所の行も使わない
            var 値=出来事の表.総覧([件数の見出し,["01 北海道","9","8","7","6"],["札幌市","5","4","3","2"],["01101中央区","5","4","3","2"],["小樽市","1","1","1","1"],["01203小樽市","4","4","4","4"]],2010,1).ToArray();
            Assert.Equal([("01000","9"),("01203","4"),("01100","5")],値.Where(static 一つ=>一つ.何=="出生").Select(static 一つ=>(一つ.コード,一つ.文字)));
            Assert.Equal(new 出来事の値("離婚",2010,"01100","札幌市","2"),値[^1]);
        }
        {
            //県の番号が違えば止まる
            Assert.Throws<InvalidDataException>(()=>出来事の表.総覧([件数の見出し,["02 青森県","9","8","7","6"]],2010,1).ToArray());
        }
    }

    [Fact,Trait("Category","Unit")]public void 年ごとの全国(){
        static string[]行(int 年)=>[年.ToString(System.Globalization.CultureInfo.InvariantCulture),"4","3","2","1"];
        {
            //戦災で資料のない 1944 年から 1946 年だけは、抜けていてよい
            var 値=出来事の表.年ごとの全国([件数の見出し,..Enumerable.Range(1899,45).Select(行),行(1947)]).ToArray();
            Assert.Equal(46*4,値.Length);
            Assert.Equal(new 出来事の値("離婚",1947,"00000","全国","1"),値[^1]);
        }
        {
            //ほかの年が抜けていれば止まる
            Assert.Throws<InvalidDataException>(()=>出来事の表.年ごとの全国([件数の見出し,行(1899),行(1901)]).ToArray());
        }
    }

    [Fact,Trait("Category","Unit")]public void 県ごとの年次(){
        string[]見出し=["","1947",..Enumerable.Range(0,10).Select(static 番=>(1950+番*5).ToString(System.Globalization.CultureInfo.InvariantCulture))];
        static string[]県(int 番号)=>[$"{番号:00} 県",..Enumerable.Range(0,11).Select(static 番=>番.ToString(System.Globalization.CultureInfo.InvariantCulture))];
        {
            //起きた場所で数えた 1947 年は使わない
            var 値=出来事の表.県ごとの年次([見出し,["全国","1"],..Enumerable.Range(1,47).Select(県)],"出生").ToArray();
            Assert.Equal(47*10,値.Length);
            Assert.Equal(new 出来事の値("出生",1950,"01000","県","1"),値[0]);
        }
        {
            //県が足りなければ止まる
            Assert.Throws<InvalidDataException>(()=>出来事の表.県ごとの年次([見出し,県(1)],"出生").ToArray());
        }
    }

    [Fact,Trait("Category","Unit")]public void 寿命(){
        string[]見出し=["年齢(x)","","","","","","平均余命"];
        {
            //0 歳の行だけを使い、区は使わない
            var 値=出来事の表.寿命([["表31201","鳥取県鳥取市"],見出し,["男"],["0","","","","","","81.7"],["1","","","","","","80.9"],["女"],["0","","","","","","88.0"],["表01101","北海道札幌市中央区"],見出し,["男"],["0","","","","","","82"]],2020).ToArray();
            Assert.Equal([new("寿命_男",2020,"31201","鳥取市","81.7"),new 出来事の値("寿命_女",2020,"31201","鳥取市","88.0")],値);
        }
        {
            //平均余命の列がなければ止まる
            Assert.Throws<InvalidDataException>(()=>出来事の表.寿命([["表31201","鳥取県鳥取市"],["年齢(x)","","","","","","生存数"]],2020).ToArray());
        }
    }

    [Fact,Trait("Category","Unit")]public void すがた(){
        (string,string,int)[]項目=[("A4101","出生",2005)];
        {
            //古い版は左の端に番号がある。県の番号を 5 桁に直し、注の印を外し、区は使わない
            var 値=出来事の表.すがた([["","","A1101","A4101"],["","","(人)","(人)"],["","","2005","2005"],["1","北海道","9","8"],["01101","中央区","9","1"],["19201","甲府市　注2）","9","7"]],項目).ToArray();
            Assert.Equal([new("出生",2005,"01000","北海道","8"),new 出来事の値("出生",2005,"19201","甲府市","7")],値);
        }
        {
            //新しい版は、番号の左にほかの番号が並び、名前の右に英語の名前がある
            var 値=出来事の表.すがた([["","","","","","A4101"],["","","","","","2005"],["301","01000","A","01","北海道","Hokkaido","8"],["301","31201","A","31201","鳥取市","5"]],項目).ToArray();
            Assert.Equal(("31201","鳥取市","5"),(値[^1].コード,値[^1].地域,値[^1].文字));
        }
        {
            //値の年が違えば止まる
            Assert.Throws<InvalidDataException>(()=>出来事の表.すがた([["","","A4101"],["","","2006"],["1","北海道","8"]],項目).ToArray());
        }
    }

    [Fact,Trait("Category","Unit")]public void 世帯の種類(){
        string[]年=["地域","1960年","昭和35年","","","","",""];
        {
            //人口集中地区の行は使わない
            var 値=出来事の表.世帯の種類([年,["","総数","","一般世帯"],["","世帯数","世帯人員","世帯数"],["00000_全国","9","30","8"],["00000_全国（人口集中地区）","5","9","4"],["31000_鳥取県","3","9","2"]],"一般世帯").ToArray();
            Assert.Equal([new("世帯_一般",1960,"00000","全国","8"),new 出来事の値("世帯_一般",1960,"31000","鳥取県","2")],値);
        }
        {
            //種類の列が違えば止まる
            Assert.Throws<InvalidDataException>(()=>出来事の表.世帯の種類([年,["","総数","","普通世帯"]],"一般世帯").ToArray());
        }
    }

    [Fact,Trait("Category","Unit")]public void 世帯の人数(){
        //左が一般世帯、右が普通世帯。総数と 1 人だけを使う
        var 値=出来事の表.世帯の人数([["表章項目","世帯人員の人数","","一般世帯","（参考）普通世帯"],["","","","2020年","1920年"],["世帯数","総数","（世帯）","10","5"],["世帯数","1人","（世帯）","4","1"],["世帯数","2人","（世帯）","3","2"],["世帯人員","総数","（人）","20","9"]]).ToArray();
        Assert.Equal([("人数_総数_一般",2020,"10"),("人数_総数_普通",1920,"5"),("人数_1人_一般",2020,"4"),("人数_1人_普通",1920,"1")],値.Select(static 一つ=>(一つ.何,一つ.年,一つ.文字)));
        Assert.Throws<InvalidDataException>(()=>出来事の表.世帯の人数([["表章項目","世帯人員の人数","","一般世帯","（参考）普通世帯"]]).ToArray());
    }
}

public class 出来事の試験 {
    private static List<出来事の値>県(string 隠した市の値,string 県の値)=>[new("出生",2010,"23000","愛知県",県の値),new("出生",2010,"23203","一宮市","3"),new("出生",2010,"23206","春日井市",隠した市の値)];

    [Fact,Trait("Category","Unit")]public void 入れる(){
        var 帳=new 帳簿(作り物.帳簿の所);
        var 根=Directory.CreateTempSubdirectory().FullName;
        try{
            {
                //封印した市は保管場所の側だけに入り、ふつうの側には 1 行も出ない
                var 分け=new 出来事(Path.Combine(根,"ふつう"),Path.Combine(根,"保管")).入れる([("人口動態統計2010_総覧",()=>県("2","5"))],帳.封印);
                Assert.Equal((2,1),分け);
                using var 線=new DuckDBConnection("Data Source=:memory:");
                線.Open();
                Assert.Equal(["23000","23203"],庫.文の列(線,$"select 地域コード from read_parquet({庫.文字(Path.Combine(根,"ふつう","元_出来事","値.parquet"))}) order by 1"));
                Assert.Equal(["23206"],庫.文の列(線,$"select 地域コード from read_parquet({庫.文字(Path.Combine(根,"保管","元_出来事","値.parquet"))})"));
            }
            {
                //何度入れ直しても同じ。新しい年を足せるが、前からある値が変わっていれば止まり、前のまま残る
                var 先=new 出来事(Path.Combine(根,"ふつう"),Path.Combine(根,"保管"));
                var 所=Path.Combine(根,"ふつう","元_出来事","値.parquet");
                var 前=File.ReadAllBytes(所);
                先.入れる([("人口動態統計2010_総覧",()=>県("2","5"))],帳.封印);
                Assert.Equal(前,File.ReadAllBytes(所));
                Assert.Throws<InvalidDataException>(()=>先.入れる([("人口動態統計2010_総覧",()=>県("4","7"))],帳.封印));
                Assert.Equal(前,File.ReadAllBytes(所));
                先.入れる([("人口動態統計2011_総覧",()=>県("4","7"))],帳.封印,new HashSet<string>{ "人口動態統計2010_総覧" });
                using var 線=new DuckDBConnection("Data Source=:memory:");
                線.Open();
                Assert.Equal(4,庫.数(線,$"select count(*) from read_parquet({庫.文字(所)})"));
                Assert.Throws<InvalidDataException>(()=>先.入れる([("人口動態統計2011_総覧",()=>県("4","7"))],帳.封印,new HashSet<string>{ "人口動態統計2009_総覧" }));
            }
            {
                //市区町村の和が県と違えば止まり、何も書かない
                var 先=Path.Combine(根,"違う");
                Assert.Throws<InvalidDataException>(()=>new 出来事(先,先).入れる([("人口動態統計2010_総覧",()=>県("2","6"))],帳.封印));
                Assert.Throws<InvalidDataException>(()=>new 出来事(先,先).入れる([("統計でみる市区町村のすがた2010_人口世帯",()=>県("2","9"))],帳.封印));
                Assert.False(File.Exists(Path.Combine(先,"元_出来事","値.parquet")));
            }
        }finally{
            Directory.Delete(根,true);
        }
    }
}
