namespace 統計庫;

public class 全国の庫の試験 {
    private static readonly 帳簿 帳=new(作り物.帳簿の所);
    private static readonly 表の形 形=帳.形[作り物.配偶].Single();

    /// <summary>作り物の、小さな全国。愛知県は 1 つの市を隠し、県の値には隠した市の分も入る。</summary>
    private static List<string[]>表(int 愛知県の数=6,string 隠す市="23206_春日井市"){
        List<string[]>行=作り物.配偶の表(6+愛知県の数,"00000_全国");
        foreach(var (数,名) in new[]{ (6,"01000_北海道"),(6,"01100_札幌市"),(2,"01101_札幌市中央区"),(4,"01102_札幌市北区"),(愛知県の数,"23000_愛知県"),(1,"23203_一宮市"),(5,隠す市) }){ 行.AddRange(作り物.配偶の表(数,名).TakeLast(15)); }
        return 行;
    }

    /// <summary>1980 年には、一宮市は 3 つの市町だった。</summary>
    private static List<string[]>昔の表(int 愛知県の男=6)=>時系列の試験.三区分(1980,"",("23000","愛知県",愛知県の男,6),("23203","一宮市",1,1),("23218","尾西市",1,2),("23381","木曽川町",2,1),("23206","春日井市",2,2),("01000","北海道",3,3),("01201","札幌市",3,3));

    /// <summary>紙の表の作り物。1960 年は、木曽川町の値が確かめられない。</summary>
    private const string 紙の表="1970,1970,23203,3,機械が読んだ\n1970,1970,23218,3,機械が読んだ\n1970,1970,23381,2,機械が読んだ\n1965,1960,23203,2,機械が読んだ\n1965,1960,23218,1,機械が読んだ\n";

    private static 全国の庫 作り物の全国(string 根,List<string[]>行,List<string[]>?昔=null,string 紙=紙の表,string?訂正=null){
        var 普段の所=Path.Combine(根,"普段");
        庫 一宮=new(普段の所);
        一宮.入れる(作り物.配偶,1,形.読む(作り物.配偶の表(1),帳.封印));
        一宮.作る(帳);
        全国の庫 出=new(普段の所,Path.Combine(根,"保管"));
        出.入れる(作り物.配偶,形,行,帳.封印);
        長い年 長い=new(普段の所,Path.Combine(根,"保管"));
        長い.入れる(長い年.三区分+"23愛知県",時系列.三区分の表(昔??昔の表()),帳.封印);
        var 帳簿の所=Directory.CreateDirectory(Path.Combine(根,"帳簿")).FullName;
        File.WriteAllText(Path.Combine(帳簿の所,"廃置分合.csv"),"日,元,先,入り方\n1990-04-01,01201,01100,全部\n2005-04-01,23218,23203,全部\n2005-04-01,23381,23203,全部\n");
        File.WriteAllText(Path.Combine(帳簿の所,"廃置分合の補い.csv"),"日,元,先,入り方,根拠\n");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(根,"読み取り")).FullName,"紙の表.csv"),"本の年,年,コード,人口,読み方\n"+紙);
        if(訂正 is not null){ File.WriteAllText(Path.Combine(帳簿の所,"訂正.csv"),string.Join(',',訂正の帳簿.見出し)+"\n"+訂正); }
        出.作る(Path.Combine(普段の所,"統計.duckdb"),帳簿の所);
        return 出;
    }

    [Fact]public void 入れる(){
        {
            //封印した行は、ふつうの側に 1 行も出ず、保管場所の側にだけ入る
            using 仮の所 所=new();
            全国の庫 先=new(Path.Combine(所.根,"普段"),Path.Combine(所.根,"保管"));
            var 分け=先.入れる(作り物.配偶,形,表(),帳.封印);
            Assert.Equal((105,15,0),(分け.ふつうの行,分け.封印した行,分け.分からない行));
            using var 線=new DuckDB.NET.Data.DuckDBConnection("Data Source=:memory:");
            線.Open();
            Assert.Equal(0,庫.数(線,$"select count(*) from read_parquet({庫.文字(Path.Combine(所.根,"普段","元_全国","*.parquet"))}) where 地域コード='23206' or 地域名 like '%春日井%'"));
            Assert.Equal(["23206"],庫.文の列(線,$"select distinct 地域コード from read_parquet({庫.文字(Path.Combine(所.根,"保管","元_全国","*.parquet"))})"));
        }
        {
            //同じ物は何度でも入れられ、違う物では上書きしない
            using 仮の所 所=new();
            全国の庫 先=new(Path.Combine(所.根,"普段"),Path.Combine(所.根,"保管"));
            先.入れる(作り物.配偶,形,表(),帳.封印);
            先.入れる(作り物.配偶,形,表(),帳.封印);
            Assert.Throws<InvalidDataException>(()=>先.入れる(作り物.配偶,形,表(7),帳.封印));
        }
        {
            //どの地域か分からない行は、ふつうの側へ入れないで止まる
            using 仮の所 所=new();
            全国の庫 先=new(Path.Combine(所.根,"普段"),Path.Combine(所.根,"保管"));
            var 失敗=Assert.Throws<InvalidDataException>(()=>先.入れる(作り物.配偶,形,表(6,"どこかの市"),帳.封印));
            Assert.Contains("15 ある",失敗.Message);
            Assert.False(File.Exists(Path.Combine(所.根,"普段","元_全国",作り物.配偶+".parquet")));
        }
        {
            //今の市町村の中身である、2000 年の範囲の行は、二重に数えない
            using 仮の所 所=new();
            全国の庫 先=new(Path.Combine(所.根,"普段"),Path.Combine(所.根,"保管"));
            Assert.Equal(15,先.入れる(作り物.配偶,形,[..表(),..作り物.配偶の表(1,"23203_（旧：一宮市）").TakeLast(15)],帳.封印).使わない行);
        }
    }

    [Fact]public void 作る(){
        using 仮の所 所=new();
        using var 線=作り物の全国(所.根,表()).開く();
        {
            //一宮市で確かめた見出しの意味で、ほかの市の値も読める
            Assert.Equal(["4"],庫.文の列(線,"select 値 from 使う where 地域名='札幌市北区' and 性='男' and 配偶関係='未婚' and 年齢の下限=20 and 年齢の上限=25"));
            Assert.Equal(["全国","区","区","市町村","政令指定都市","都道府県","都道府県"],庫.文の列(線,"select 段 from 地域.市区町村 order by 段"));
        }
        {
            //隠した市は出てこない。県の合計には、隠した市があるという印が付く
            Assert.Equal(0,庫.数(線,"select count(*) from 使う where 地域コード='23206'"));
            Assert.Equal(["23000"],庫.文の列(線,"select distinct 地域コード from 使う where 隠した市がある"));
        }
    }

    [Fact]public void 作る長い年(){
        {
            //合併の前の 3 つの市町を、今の一宮市にまとめる。封印した市は、昔の年にも出てこない
            using 仮の所 所=new();
            using var 線=作り物の全国(所.根,表()).開く();
            Assert.Equal(["24,3"],庫.行(線,"select 値,元の市町村の数 from 長い年.今の市町村 where 地域名='一宮市' and 年=1980 and 性='男' and 年齢の下限 is null").Select(static 行=>string.Join(',',行)));
            Assert.Equal(0,庫.数(線,"select count(*) from 長い年.使う where 地域コード='23206'"));
        }
        {
            //行き先の分からない市町村があれば止まる
            using 仮の所 所=new();
            var 昔=昔の表();
            昔.Insert(昔.Count-1,時系列の試験.三区分(1980,"",("23999","消えた町",0,0))[6]);
            var 失敗=Assert.Throws<InvalidDataException>(()=>作り物の全国(所.根,表(),昔));
            Assert.Contains("消えた町",失敗.Message);
        }
        {
            //紙の表も今の一宮市にまとめる。確かめられない町が 1 つでもあれば、欠けがある印が付く
            using 仮の所 所=new();
            using var 線=作り物の全国(所.根,表()).開く();
            Assert.Equal(["1960,3,3,True","1970,8,3,False"],庫.行(線,"select 年,値,元の市町村の数,欠けがある from 長い年.紙の今の市町村 order by 年").Select(static 行=>string.Join(',',行)));
        }
        {
            //紙の表に同じ町が 2 回あれば止まる
            using 仮の所 所=new();
            Assert.Contains("同じ鍵",Assert.Throws<InvalidDataException>(()=>作り物の全国(所.根,表(),null,紙の表+"1970,1970,23218,4,機械が読んだ\n")).Message);
        }
        {
            //県の値が違う時は、保管場所の中の検算で見つかる
            using 仮の所 所=new();
            Assert.Contains(作り物の全国(所.根,表(),昔の表(7)).和を確かめる(Path.Combine(所.根,"帳簿")),static 一つ=>一つ.資料.StartsWith("長い年",StringComparison.Ordinal)&&一つ.合わない数>0);
        }
    }

    [Fact]public void 作る訂正(){
        const string 欄="年=1980;扱い=数えた値;地域コード=23218;性=男;年齢=";
        static string 直し(int 番号,string 年齢,string 元,string 新)=>$"{番号},{長い年.三区分}23愛知県,{欄}{年齢};配偶関係=,{元},{新},誤植,本の正誤表,作者,2026-12-28,\n";
        {
            //直した値が答えに重なり、元の値の置き場は変わらない。直した所の一覧には、理由が残る
            using 仮の所 所=new();
            var 直す前=作り物の全国(所.根,表());
            var (元の総数,元の若い)=("","");
            using(var 線=直す前.開く()){
                元の総数=庫.文の列(線,"select 値::bigint from 長い年.値 where 年=1980 and 地域コード='23218' and 性='男' and 年齢の下限 is null").Single();
                元の若い=庫.文の列(線,"select 値::bigint from 長い年.値 where 年=1980 and 地域コード='23218' and 性='男' and 年齢の下限=0").Single();
                Assert.Equal(0,庫.数(線,"select count(*) from 訂正.一覧"));
            }
            //男女の和が総数と合わなくなる直しだけでは、検算で止まる
            using 仮の所 片方=new();
            Assert.Contains("男女の和",Assert.Throws<InvalidDataException>(()=>作り物の全国(片方.根,表(),訂正:直し(1,"総数",元の総数,"9"))).Message);
            //取り消した直しは重ねない
            using 仮の所 取り消し=new();
            using(var 線=作り物の全国(取り消し.根,表(),訂正:直し(1,"総数",元の総数,"9").Replace(",\n",",2026-12-28\n")).開く()){ Assert.Equal(元の総数,庫.文の列(線,"select 値::bigint from 長い年.値 where 年=1980 and 地域コード='23218' and 性='男' and 年齢の下限 is null").Single()); }
            //全部をそろえて直せば通る
            using 仮の所 全部=new();
            static string 総数の直し(int 番号,string 年齢,string 元,string 新)=>直し(番号,年齢,元,新).Replace("性=男","性=総数");
            string 値(string 性,string 下限){
                using var 線=直す前.開く();
                return 庫.文の列(線,$"select 値::bigint from 長い年.値 where 年=1980 and 地域コード='23218' and 性='{性}' and 年齢の下限 is not distinct from {下限}").Single();
            }
            static string 足す(string 数)=>(long.Parse(数,System.Globalization.CultureInfo.InvariantCulture)+5).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var 文=直し(1,"総数",元の総数,足す(元の総数))+直し(2,"15歳未満",元の若い,足す(元の若い))+総数の直し(3,"総数",値("総数","null"),足す(値("総数","null")))+総数の直し(4,"15歳未満",値("総数","0"),足す(値("総数","0")));
            using(var 線=作り物の全国(全部.根,表(),訂正:文).開く()){
                Assert.Equal(足す(元の総数),庫.文の列(線,"select 値::bigint from 長い年.値 where 年=1980 and 地域コード='23218' and 性='男' and 年齢の下限 is null").Single());
                Assert.Equal(["1,誤植"],庫.行(線,"select 番号,理由 from 訂正.一覧 where 番号=1").Select(static 行=>string.Join(',',行)));
            }
            using DuckDB.NET.Data.DuckDBConnection 別=new("Data Source=:memory:");
            別.Open();
            Assert.Equal([元の総数],庫.文の列(別,$"select 文字 from read_parquet({庫.文字(Path.Combine(全部.根,"普段","元_長い年","*.parquet"))}) where 年=1980 and 地域コード='23218' and 性='男' and 年齢='総数'"));
        }
        {
            //公式の表が入れ替わって、直す前の値が違っていれば止まる
            using 仮の所 所=new();
            Assert.Contains("直す前の値が、今の表の値と違う",Assert.Throws<InvalidDataException>(()=>作り物の全国(所.根,表(),訂正:直し(1,"総数","999","9"))).Message);
        }
    }

    [Fact]public void 和を確かめる(){
        {
            //隠した市も足して、保管場所の中では合う
            using 仮の所 所=new();
            Assert.All(作り物の全国(所.根,表()).和を確かめる(Path.Combine(所.根,"帳簿")),static 一つ=>Assert.Equal(0,一つ.合わない数));
        }
        {
            //県の値が 1 人分違えば見つかる
            using 仮の所 所=new();
            Assert.Contains(作り物の全国(所.根,表(7)).和を確かめる(Path.Combine(所.根,"帳簿")),static 一つ=>一つ.段=="市区町村の和と県"&&一つ.合わない数>0);
        }
    }
}
