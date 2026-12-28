using System.Text;
using CSharpGameEngine.Ui;
namespace CSharpGameEngine.Tests;

public sealed class UiLookEditorSpec{
    private const string Base="""{"schema":"cge-ui-theme/2","values":{"赤":"#E60012"},"rules":{"item":{"height":40,"color":"$赤"}}}""";
    private const string Own="""{"schema":"cge-ui-theme/2","base":"Assets/土台.cgeuitheme","rules":{"item":{"size":24}}}""";
    private static UiLookEditor New(string Text=Own)=>new(new(Encoding.UTF8.GetBytes(Text),"見本.cgeuitheme"),Path=>Path=="Assets/土台.cgeuitheme"?Encoding.UTF8.GetBytes(Base):null);
    private static string Text(UiLookEditor Editor)=>Encoding.UTF8.GetString(Editor.Document.Current);

    [Fact,Trait("Category","Unit")]public void TrySet(){
        {
            //正しい値は受け付ける
            var Editor=New();
            Assert.Empty(Editor.TrySet("32","rules","item","size"));
            Assert.Equal(Own.Replace("24","32"),Text(Editor));
        }
        {
            //間違った値は、理由と場所を返して、中身を変えない
            var Editor=New();
            var Problems=Editor.TrySet("\"赤くない\"","rules","item","size");
            Assert.NotEmpty(Problems);
            Assert.Equal("見本.cgeuitheme",Problems[0].Location.FilePath);
            Assert.Equal(Own,Text(Editor));
            Assert.False(Editor.Document.CanUndo);
        }
        {
            //土台から来た値は、自分のファイルに足し、土台は変えない
            var Editor=New();
            Assert.Empty(Editor.TrySet("\"#000000\"","values","赤"));
            Assert.Contains("\"values\": { \"赤\": \"#000000\" }",Text(Editor));
        }
        {
            //ここだけ変える時は、$名前の代わりに色を書く
            var Editor=New();
            Assert.Empty(Editor.TrySet("\"#111111\"","rules","item","color"));
            Assert.Null(Editor.Document.Find("values"));
            Assert.Equal("#111111",Editor.Document.Find("rules","item","color")!.Text);
        }
    }

    [Fact,Trait("Category","Unit")]public void TryRemove(){
        var Editor=New();
        Assert.Empty(Editor.TryRemove("rules","item","size"));
        Assert.Null(Editor.Document.Find("rules","item","size"));
        //無いと困る鍵は消せない
        Assert.NotEmpty(Editor.TryRemove("schema"));
    }
}
