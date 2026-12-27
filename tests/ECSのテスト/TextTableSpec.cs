using CSharpGameEngine.Ui;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>言語ごとの文の表と、字幕の区間。</summary>
public sealed class TextTableSpec {
    private static TextTable Table()=>TextTable.Parse("""{"ja":{"start":"始める","quit":"やめる"},"en":{"start":"Start"}}"""u8.ToArray());

    [Fact,Trait("Category","Unit")]public void Parse(){
        {
            //言語の順は、書いた順
            Assert.Equal(["ja","en"],Table().Languages);
        }
        {
            //先頭の BOM は読み飛ばす
            Assert.Equal("a",TextTable.Parse([0xEF,0xBB,0xBF,.."""{"ja":{"k":"a"}}"""u8]).Get("ja","k"));
        }
        {
            //形の違う中身は断る
            Assert.Throws<FormatException>(()=>TextTable.Parse("[1]"u8.ToArray()));
            Assert.Throws<FormatException>(()=>TextTable.Parse("""{"ja":{"k":1}}"""u8.ToArray()));
            Assert.Throws<FormatException>(()=>TextTable.Parse("{"u8.ToArray()));
        }
    }
    [Fact,Trait("Category","Unit")]public void Get(){
        var Value=Table();
        {
            //言語と名前で引く
            Assert.Equal("始める",Value.Get("ja","start"));
            Assert.Equal("Start",Value.Get("en","start"));
        }
        {
            //地域の付いた言語は、言語の文を使う
            Assert.Equal("Start",Value.Get("en-GB","start"));
        }
        {
            //無い言語と無い文は、先頭の言語の文を使う
            Assert.Equal("始める",Value.Get("fr","start"));
            Assert.Equal("やめる",Value.Get("en","quit"));
            Assert.Equal("始める",Value.Get("","start"));
        }
        {
            //どこにも無ければ、名前をそのまま出す
            Assert.Equal("missing",Value.Get("ja","missing"));
        }
    }
    [Fact,Trait("Category","Unit")]public void Cues(){
        var Value=SubtitleCues.Parse("3-5=b; 0-2.5=a ;4-4.5=c;bad;2-1=x;=y;1-2=");
        {
            //区間の中の名前を返す。始まりは含み、終わりは含まない
            Assert.Equal("a",Value.At(0));
            Assert.Equal("a",Value.At(2.4f));
            Assert.Null(Value.At(2.5f));
            Assert.Equal("b",Value.At(3));
            Assert.Null(Value.At(5));
        }
        {
            //重なる所は、後から始まる方
            Assert.Equal("c",Value.At(4.2f));
            Assert.Equal("b",Value.At(4.7f));
        }
        {
            //読めない区間は捨てる
            Assert.Equal(3,Value.Count);
            Assert.Equal(0,SubtitleCues.Parse("").Count);
        }
    }
}
