using System.Text;
using CSharpGameEngine.Ui;
namespace CSharpGameEngine.Tests;
/// <summary>画面ファイルの読み込み。書き間違いは <see cref="UiCommandSpec"/> の見本で確かめる。</summary>
public class UiScreenDocumentSpec{
    [Fact,Trait("Category","Unit")]
    public void Read(){
        var Screen=Samples.Screen(Samples.Text("メニュー.cgeui"));
        {
            //設計書の見本を、書いた順に全部読む
            Assert.Equal(["メニュー画面","主メニュー","ファイル","新規作成","別の窓で開く","残す","上書き保存","開き直す","自動","UTF-8","道具","道具の行","設定","所持金"],Screen.Parts.Select(Part=>Part.Name));
            Assert.Equal(UiKind.Group,Screen.Find("残す")!.Kind);
            Assert.Equal(10,Screen.Find("上書き保存")!.Location.Line);
            Assert.Equal("上書き保存する",Screen.Find("上書き保存")!.Values["action"].Text);
            Assert.Equal("""{"event":"道具を使う","道具":"{行}"}""",Screen.Find("道具の行")!.Values["action"].ToJson());
            Assert.Null(Screen.Find("無い名前"));
        }
        {
            //段は、一番外側のメニューの中が 1、入れ子に入るごとに 1 増える。まとまりでは増えない
            Assert.Equal((1,1,2,2,3,1),(Screen.Find("ファイル")!.Level,Screen.Find("設定")!.Level,Screen.Find("上書き保存")!.Level,Screen.Find("開き直す")!.Level,Screen.Find("自動")!.Level,Screen.Find("所持金")!.Level));
        }
        {
            //押せるのは、項目と、入れ子のメニューと、action のある文章
            Assert.Equal(["ファイル","新規作成","別の窓で開く","上書き保存","開き直す","自動","UTF-8","道具","道具の行","設定"],Screen.Parts.Where(Part=>Part.IsPressable).Select(Part=>Part.Name));
            Assert.True(Samples.Screen(Samples.Text("会話画面.cgeui")).Find("会話")!.IsPressable);
            Assert.DoesNotContain(Samples.Screen(Samples.Text("戦いの表示.cgeui")).Parts,Part=>Part.IsPressable);
        }
        {
            //先頭に BOM があっても同じに読む
            var Problems=new UiProblems();
            Assert.NotNull(UiScreenDocument.Read((byte[])[.. Encoding.UTF8.Preamble,.. Encoding.UTF8.GetBytes(Samples.Text("会話画面.cgeui"))],"a.cgeui",Problems));
            Assert.Empty(Problems.Items);
        }
    }

    [Theory,Trait("Category","Unit")]
    [InlineData("メニュー.cgeui")]
    [InlineData("戦いの表示.cgeui")]
    [InlineData("会話画面.cgeui")]
    public void どの値を壊してもその行で見つかる(string File){
        foreach(var(Json,Line,Path)in Samples.Broken(Samples.Text(File))){
            var Problems=new UiProblems();
            UiScreenDocument.Read(Encoding.UTF8.GetBytes(Json),"画面.cgeui",Problems);
            Assert.True(Problems.Items.Any(Problem=>Math.Abs(Problem.Location.Line-Line)<=1),Path+"\n"+string.Join("\n",Problems.Items));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void Parse(){
        {
            //字と値のつなぎ
            Assert.Equal([new("残り ","",""),new("","勇者","体力"),new("/","",""),new("","行",""),new(" 個","","")],UiTemplate.Parse("残り {勇者.体力}/{行} 個",out var Reason)!);
            Assert.Equal("",Reason);
            Assert.Empty(UiTemplate.Parse("",out _)!);
        }
        foreach(var Broken in (string[])["{","}","{勇者","{勇者.体力","{勇者}","{}","{勇者.}","{.体力}","{勇者.体力.今}","{{勇者.体力}}","{1者.体力}","{勇 者.体力}"]){
            //式や、途中で切れた書き方は断る
            Assert.Null(UiTemplate.Parse(Broken,out var Reason));
            Assert.NotEqual("",Reason);
        }
    }
}
