using System.Text;

namespace 統計庫;

public class 市の一式の試験 {
    private const string 出生率="人口動態統計2013から2017_母の年齢と出生率";
    private const string 町="国勢調査2020_町と年齢";
    private static readonly 対象の市 村=new("31301","ある村");
    private static readonly 対象の市 県=new("31000","ある県");
    private static readonly 帳簿 帳=new(作り物.帳簿の所);

    private static void 書く(string 所,IEnumerable<string[]>行){
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        File.WriteAllLines(所,行.Select(static 一つ=>string.Join(',',一つ.Select(static 欄=>"\""+欄+"\""))),Encoding.GetEncoding(932));
    }

    private static List<string[]>見出し(string 名)=>[..作り物.読む(作り物.見本(名)).TakeWhile(static 行=>!行.Any(static 欄=>欄.Contains("23203",StringComparison.Ordinal)))];

    [Fact,Trait("Category","Unit")]public void 作る(){
        //封印した市は、原本を開く前に断る
        Assert.Throws<InvalidOperationException>(()=>市の一式.作る(帳,static _=>throw new IOException("開いてはいけない"),new("23206","春日井市"),new("23000","愛知県"),0.1));
    }

    [Fact,Trait("Category","Unit")]public void 読む(){
        using 仮の所 仮=new();
        var 所=Path.Combine(仮.根,"原本.csv");
        string[]一行(string 名,params string[]率)=>[名,"1.5",..率,"1.5",..Enumerable.Repeat("9",7)];
        List<string[]>行=[..見出し(出生率),一行("31ある県","1","2","3","4","5","6","7"),一行("31301ある村","…","20","30","40","…","60","70")];
        {
            //数を出していない欄だけ、県の率を借りて、その数を印に書く
            書く(所,行);
            var 出=市の一式.読む(帳,_=>所,出生率,村,県,0.1)!.Value;
            var 率=出.表.値.Select(static 欄=>欄.文字).ToArray();
            Assert.Contains("20",率);
            Assert.DoesNotContain("…",率);
            Assert.Contains("1",率);
            Assert.Contains("5",率);
            Assert.StartsWith("出していない 2 欄だけ",出.印,StringComparison.Ordinal);
        }
        {
            //市の行がなければ、県の率をそのまま借りる。率なので、人口の割合を掛けない
            書く(所,行[..^1]);
            var 出=市の一式.読む(帳,_=>所,出生率,村,県,0.1)!.Value;
            Assert.Equal("県の率を借りた",出.印);
            Assert.Contains("7",出.表.値.Select(static 欄=>欄.文字));
        }
        {
            //県の行もなければ、ないと答える
            書く(所,行[..^2]);
            Assert.Null(市の一式.読む(帳,_=>所,出生率,村,県,0.1));
        }
        string[]町の行(int 番,string 市の番号,string 町の番号,string 秘匿,string 市,string 名,string 数)=>[$"{番}","総数",市の番号,町の番号,"2",秘匿,"","","ある県",市,名,"",..Enumerable.Repeat(数,31)];
        {
            //伏せた町の行は、印のない物も外し、合わせた先の町だけを残す
            書く(所,[..見出し(町),町の行(6,"31301","0010","秘匿地域","ある村","一の町","X"),町の行(7,"31301","0020","合算地域あり","ある村","二の町","30"),町の行(8,"31301","0030","","ある村","三の町","X")]);
            var 出=市の一式.読む(帳,_=>所,町,村,県,0.1)!.Value;
            Assert.All(出.表.値,static 欄=>Assert.Equal("30",欄.文字));
            Assert.Contains("伏せた 2 の町",出.印,StringComparison.Ordinal);
        }
        {
            //区に分かれる市は、区の行を集めて、町の名前の前に区の名前を付ける。ほかの市の区は入れない
            書く(所,[..見出し(町),町の行(6,"31101","0010","","ある市東区","一の町","1"),町の行(7,"31102","0010","","ある市西区","一の町","2"),町の行(8,"31131","0010","","別の市北区","一の町","3")]);
            var 出=市の一式.読む(帳,_=>所,町,new("31100","ある市"),県,0.1)!.Value;
            Assert.Equal(["ある市東区 一の町","ある市西区 一の町"],出.表.左.Where(static 一つ=>一つ.軸=="大字・町名").Select(static 一つ=>一つ.文字));
        }
    }
}

public class 対象の市の試験 {
    [Fact,Trait("Category","Unit")]public void 区の行か(){
        対象の市 特別区=new("13100","特別区部");
        Assert.True(特別区.区の行か(["13101"]));
        Assert.True(特別区.区の行か(["13123"]));
        Assert.False(特別区.区の行か(["13201"]));
    }

    [Fact,Trait("Category","Unit")]public void 番号と名前か(){
        {
            //ふつうの市町村は、番号と名前の両方が合う時だけ
            対象の市 町=new("05366","井川町");
            Assert.True(町.番号と名前か("05366井川町"));
            Assert.False(町.番号と名前か("井川町"));
        }
        {
            //「ヶ」と「ケ」は、同じ字とみなす
            対象の市 村=new("13402","青ヶ島村");
            Assert.True(村.番号と名前か("13402青ケ島村"));
            Assert.True(村.番号と名前か("13402青ヶ島村"));
        }
        {
            //県は、2 桁の番号か、名前だけ
            対象の市 県=new("05000","秋田県");
            Assert.True(県.番号と名前か("05秋田県"));
            Assert.False(県.番号と名前か("0531秋田市保健所"));
        }
        {
            //政令指定都市は、名前だけか、前の番号。保健所と区は違う
            対象の市 市=new("43100","熊本市");
            Assert.True(市.番号と名前か("熊本市"));
            Assert.True(市.番号と名前か("43201熊本市"));
            Assert.False(市.番号と名前か("4301熊本市"));
            Assert.False(市.番号と名前か("43101熊本市中央区"));
        }
    }

    [Fact,Trait("Category","Unit")]public void 名前がある(){
        {
            //同じ名前の市は、番号で分ける
            対象の市 市=new("13206","府中市");
            Assert.True(市.名前がある(["13206_府中市"]));
            Assert.False(市.名前がある(["34208_府中市"]));
        }
        {
            //名前だけの古い表では、人口の数を、別の市の番号と取り違えない
            Assert.True(対象の市.一宮.名前がある(["一宮市","375434"]));
            Assert.False(new 対象の市("13206","府中市").名前がある(["府中市","375434"]));
        }
        {
            //5 桁の番号のない表は、県の 2 桁に 1 桁を足した番号で見る
            対象の市 市=new("31201","鳥取市");
            Assert.True(市.名前がある(["311_鳥取市"]));
            Assert.False(市.名前がある(["31_鳥取県"]));
        }
    }
}
