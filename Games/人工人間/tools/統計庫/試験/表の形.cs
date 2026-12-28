namespace 統計庫;

public class 表の形の試験 {
    private static readonly 帳簿 帳=new(作り物.帳簿の所);
    private static readonly 表の形 形=帳.形[作り物.配偶].Single();

    private static readonly string[]名の列=[..Directory.GetFiles(Path.Combine(AppContext.BaseDirectory,"見本")).Select(static 所=>Path.GetFileName(所)[..^6]).Order(StringComparer.Ordinal)];

    public static TheoryData<string>見本の名()=>new(名の列);

    /// <summary>Git に見本のある形を、全部読めるか。見出しは、公式の表のままである。</summary>
    [Theory,MemberData(nameof(見本の名))]public void 見本を読む(string 名){
        var 一つ=帳.形[名].Single();
        var 結果=一つ.読む(作り物.読む(作り物.見本(名)),帳.封印);
        Assert.Equal(一つ.指紋,結果.指紋);
        Assert.NotEmpty(結果.値);
    }

    [Fact]public void 見本がそろう(){
        var ある=名の列.Select(static 名=>帳.形[名].Single().指紋).ToHashSet();
        Assert.All(帳.形.Values.SelectMany(static 組=>組),一つ=>Assert.Contains(一つ.指紋,ある));
    }

    [Fact]public void 読む(){
        var 正しい=作り物.配偶の表(1);
        var 元=形.読む(正しい,帳.封印);
        {
            Assert.Equal(形.指紋,元.指紋);
            Assert.Equal(15,元.行の数);
        }
        {
            //見出しの位置だけが動いた表は、そのまま読める
            List<string[]>動いた=[["新しい注"],[""],..正しい];
            var 結果=形.読む(動いた,帳.封印);
            Assert.Equal(元.指紋,結果.指紋);
            Assert.Equal(元.値.Select(static 欄=>欄.文字),結果.値.Select(static 欄=>欄.文字));
        }
        {
            //春日井市の行は、数だけを数える
            List<string[]>混ざった=[..正しい,..作り物.配偶の表(7654321,"23206_春日井市").TakeLast(15)];
            var 結果=形.読む(混ざった,帳.封印);
            Assert.Equal(15,結果.封印した行の数);
            Assert.DoesNotContain(結果.値,static 欄=>欄.文字.Contains("7654321"));
            Assert.DoesNotContain(結果.左,static 欄=>欄.文字.Contains("春日井"));
        }
        {
            //人数が、たまたま封印した市の番号と同じでも、一宮市の行を落とさない
            var 同じ数=正しい.Select(static 行=>行.ToArray()).ToList();
            同じ数[^1][10]="23206";
            Assert.Equal(15,形.読む(同じ数,帳.封印).行の数);
        }
    }

    [Fact]public void 合う形で読む(){
        using 仮の所 所=new();
        string 書く(List<string[]>行){
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            var 名=Path.Combine(所.根,Path.GetRandomFileName());
            File.WriteAllText(名,string.Concat(行.Select(static 値=>string.Join(',',値.Select(表.囲む))+"\n")),System.Text.Encoding.GetEncoding(932));
            return 名;
        }
        var 正しい=作り物.配偶の表(7654321);
        {
            Assert.Equal(形.指紋,表の形.合う形で読む(作り物.配偶,[形],書く(正しい),帳.封印).指紋);
        }
        {
            //区切りが変わったら止まる。止まる時の文に、値を出さない
            var 変わった=正しい.Select(static 行=>行.ToArray()).ToList();
            var 列=Array.FindIndex(変わった[^18],static 値=>値.Contains("15～19歳"));
            変わった[^18][列]="01_15～17歳";
            var 失敗=Assert.Throws<InvalidDataException>(()=>表の形.合う形で読む(作り物.配偶,[形],書く(変わった),帳.封印));
            Assert.DoesNotContain("7654321",失敗.Message);
        }
        {
            //合う形が 2 つあっても、選ばずに止まる
            Assert.Throws<InvalidDataException>(()=>表の形.合う形で読む(作り物.配偶,[形,形],書く(正しい),帳.封印));
        }
    }

    [Fact]public void 整える(){
        Assert.Equal("15~19歳",表の形.整える("　１５～19 歳"));
        Assert.Equal("年齢(x)",表の形.整える("年齢（ｘ）"));
    }
}
