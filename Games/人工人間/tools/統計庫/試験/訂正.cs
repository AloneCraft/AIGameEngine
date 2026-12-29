using DuckDB.NET.Data;

namespace 統計庫;

public class 訂正の帳簿の試験 {
    private const string 欄="何=出生;年=2010;地域コード=23203";
    private static readonly 帳簿 帳=new(作り物.帳簿の所);
    private static readonly DateOnly 今日=new(2026,12,28);

    private static 訂正の帳簿 書く(string 根,params string[]行){
        File.WriteAllLines(Path.Combine(根,"訂正.csv"),[string.Join(',',訂正の帳簿.見出し),..行]);
        return new(根);
    }

    /// <summary>一宮市の出生 3 人だけの、小さな元の値の置き場。</summary>
    private static string 置き場(string 根){
        var 先=Path.Combine(根,"庫");
        new 出来事(先,Path.Combine(根,"保管")).入れる([("人口動態統計2010_総覧",static ()=>[new("出生",2010,"23000","愛知県","5"),new("出生",2010,"23203","一宮市","3"),new("出生",2010,"23206","春日井市","2")])],帳.封印);
        return 先;
    }

    private static DuckDBConnection 空の線(){
        var 線=new DuckDBConnection("Data Source=:memory:");
        線.Open();
        return 線;
    }

    [Fact,Trait("Category","Unit")]public void 欄を読む(){
        Assert.Equal("0_総数|男",訂正の帳簿.欄を読む("地域コード=23203;鍵=0_総数|男;列=4")["鍵"]);
        Assert.Equal("",訂正の帳簿.欄を読む("年=1980;配偶関係=")["配偶関係"]);
        Assert.Throws<InvalidDataException>(static ()=>訂正の帳簿.欄を読む("地域コード"));
        Assert.Throws<InvalidDataException>(static ()=>訂正の帳簿.欄を読む("年=1;年=2"));
    }

    [Fact,Trait("Category","Unit")]public void 確かめる(){
        using 仮の所 所=new();
        {
            //まだ 1 つも直していない帳簿も、帳簿がない時も、直す所はない
            Assert.Empty(new 訂正の帳簿(所.根).確かめる(帳));
            Assert.Empty(書く(所.根,$"1,人口動態統計2010_総覧,{欄},3,4,誤植,本の正誤表,作者,2026-12-28,").確かめる(帳));
        }
        {
            //理由、根拠、だれ、日の、どれが欠けても見つかる
            foreach(var 欠け in new[]{ ",本の正誤表,作者,2026-12-28","誤植,,作者,2026-12-28","誤植,本の正誤表,,2026-12-28","誤植,本の正誤表,作者," }){
                Assert.Contains(書く(所.根,$"1,人口動態統計2010_総覧,{欄},3,4,{欠け},").確かめる(帳),static 文=>文.Contains("どれかが空"));
            }
        }
        {
            //数でない値、同じ値、知らない資料、日の書き方、同じ番号、封印した市
            var 悪い=書く(所.根,$"1,人口動態統計2010_総覧,{欄},3,約4,理,根,者,2026-12-28,",$"1,知らない表,{欄},3,3,理,根,者,12月28日,","2,人口動態統計2010_総覧,何=出生;年=2010;地域コード=23206,3,4,理,根,者,2026-12-28,").確かめる(帳);
            foreach(var 文 in new[]{ "数でない","知らない資料","元の文字と同じ","日の書き方","同じ番号","封印した市" }){ Assert.Contains(悪い,一つ=>一つ.Contains(文)); }
        }
        {
            //同じ値は、欄の順が違っても 2 回は直せない。取り消した直しは数えない
            string 二つ目(string 取り消した日)=>$"2,人口動態統計2010_総覧,地域コード=23203;年=2010;何=出生,3,5,理,根,者,2026-12-28,{取り消した日}";
            var 一つ目=$"1,人口動態統計2010_総覧,{欄},3,4,理,根,者,2026-12-28,";
            Assert.Contains(書く(所.根,一つ目,二つ目("")).確かめる(帳),static 文=>文.Contains("2 回直している"));
            Assert.Empty(書く(所.根,一つ目,二つ目("2026-12-28")).確かめる(帳));
        }
    }

    [Fact,Trait("Category","Unit")]public void 重ねる(){
        using 仮の所 所=new();
        var 庫の所=置き場(所.根);
        using var 線=空の線();
        var 直し=書く(所.根,$"1,人口動態統計2010_総覧,{欄},3,4,理,根,者,2026-12-28,").効く物;
        Assert.Equal(["5","4"],庫.文の列(線,$"select 文字 from ({訂正の帳簿.重ねる(訂正の帳簿.出来事の表,庫の所,直し)}) order by 地域コード"));
        Assert.Equal(["5","3"],庫.文の列(線,$"select 文字 from ({訂正の帳簿.重ねる(訂正の帳簿.出来事の表,庫の所,[])}) order by 地域コード"));
    }

    [Fact,Trait("Category","Unit")]public void 足す(){
        using 仮の所 所=new();
        var 庫の所=置き場(所.根);
        using var 線=空の線();
        訂正の帳簿 直し=書く(所.根);
        {
            //「探す」が見せる資料と欄をそのまま使えば直せる。元の文字は、今の表から取る
            var 一つ=Assert.Single(訂正の帳簿.探す(線,庫の所,"23203",2010));
            Assert.Equal("3",一つ.文字);
            Assert.Equal("3",直し.足す(線,庫の所,帳,一つ.資料,一つ.欄,"4","理","根","者",今日).元の文字);
            new 訂正の帳簿(所.根).今も合うか(線,庫の所);
        }
        {
            //封印した市、ない値、足りない欄は断り、何も書かない
            foreach(var (悪い欄,わけ) in new[]{ ("何=出生;年=2010;地域コード=23206","封印"),("何=出生;年=2011;地域コード=23203","当たる値が、ない"),("何=出生;年=2010","形の値はない") }){
                Assert.Contains(わけ,Assert.Throws<InvalidDataException>(()=>直し.足す(線,庫の所,帳,"人口動態統計2010_総覧",悪い欄,"4","理","根","者",今日)).Message);
            }
            Assert.Single(new 訂正の帳簿(所.根).全部);
        }
        {
            //取り消しても、行は残る。2 回は取り消せない
            直し.取り消す(1,今日);
            Assert.Equal("2026-12-28",Assert.Single(new 訂正の帳簿(所.根).全部).取り消した日);
            Assert.Empty(new 訂正の帳簿(所.根).効く物);
            Assert.Throws<InvalidDataException>(()=>直し.取り消す(1,今日));
        }
    }

    [Fact,Trait("Category","Unit")]public void 市の表に重ねる(){
        読んだ表 表=new();
        表.左.AddRange([(8,"地域名","23203_一宮市"),(8,"男女","1_男"),(8,"国籍","0_総数"),(9,"地域名","23203_一宮市"),(9,"男女","2_女"),(9,"国籍","0_総数")]);
        表.値.AddRange([new(8,4,"3"),new(9,4,"3")]);
        訂正 直し=new(7,"ある表",訂正の帳簿.欄を読む("地域コード=23203;鍵=0_総数|2_女;列=4"),"3","5","理","根","者","2026-12-28","");
        Assert.Empty(訂正の帳簿.市の表に重ねる(表,"ほかの表","23203",[直し]));
        Assert.Equal([7],訂正の帳簿.市の表に重ねる(表,"ある表","23203",[直し]));
        Assert.Equal(["3","5"],表.値.Select(static 一つ=>一つ.文字));
        Assert.Throws<InvalidDataException>(()=>訂正の帳簿.市の表に重ねる(表,"ある表","23203",[直し]));
    }
}
