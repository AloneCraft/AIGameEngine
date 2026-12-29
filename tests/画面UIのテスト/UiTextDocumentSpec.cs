using System.Text;
using CSharpGameEngine.Ui;
namespace CSharpGameEngine.Tests;

public sealed class UiTextDocumentSpec{
    private const string Source="{\n  \"schema\": \"x\",\n  \"values\": { \"赤\": \"#E60012\", \"白\": \"#FFF\" },\n  \"rules\": {\n    \"item\": { \"x\": [1, 2, 3] },\n    \"menu\": {}\n  }\n}\n";
    private static UiTextDocument New(string Text=Source)=>new(Encoding.UTF8.GetBytes(Text),"見本.cgeuitheme");
    private static string Text(UiTextDocument Document)=>Encoding.UTF8.GetString(Document.Current);

    [Fact,Trait("Category","Unit")]public void Set(){
        {
            //値の字だけが変わる
            var Document=New();
            Document.Set("\"#000000\"","values","赤");
            Assert.Equal(Source.Replace("#E60012","#000000"),Text(Document));
        }
        {
            //BOM があっても、位置がずれない
            var Document=New("﻿"+Source);
            Document.Set("9","rules","item","x",1);
            Assert.Equal("﻿"+Source.Replace("[1, 2, 3]","[1, 9, 3]"),Text(Document));
        }
        {
            //同じ値なら、変更にならない
            var Document=New();
            Document.Set("\"x\"","schema");
            Assert.False(Document.IsChanged);
            Assert.False(Document.CanUndo);
        }
        {
            //無い鍵は、最後の値の後ろへ同じ並べ方で足す
            var Document=New();
            Document.Set("5","rules","item","gap");
            Document.Set("\"#111\"","values","黒");
            Document.Set("2","rules","group","gap");
            Assert.Equal(Source.Replace("[1, 2, 3] }","[1, 2, 3], \"gap\": 5 }").Replace("\"#FFF\" }","\"#FFF\", \"黒\": \"#111\" }").Replace("\"menu\": {}\n","\"menu\": {},\n    \"group\": { \"gap\": 2 }\n"),Text(Document));
        }
        {
            //空の入れ物と、並びの後ろ
            var Document=New();
            Document.Set("1","rules","menu","gap");
            Document.Set("4","rules","item","x",3);
            Assert.Equal(Source.Replace("\"menu\": {}","\"menu\": { \"gap\": 1 }").Replace("[1, 2, 3]","[1, 2, 3, 4]"),Text(Document));
        }
        {
            //JSON でない字は断る
            var Document=New();
            Assert.ThrowsAny<System.Text.Json.JsonException>(()=>Document.Set("#000","values","赤"));
            Assert.Equal(Source,Text(Document));
        }
    }

    [Fact,Trait("Category","Unit")]public void Insert(){
        {
            //途中に足すと、足した値の字だけが増える
            var Document=New();
            Document.Insert("9","rules","item","x",1);
            Assert.Equal(Source.Replace("[1, 2, 3]","[1, 9, 2, 3]"),Text(Document));
        }
        {
            //個数と同じ番号は後ろへ足し、並びでない所と離れた番号は断る
            var Document=New();
            Document.Insert("4","rules","item","x",3);
            Assert.Equal(Source.Replace("[1, 2, 3]","[1, 2, 3, 4]"),Text(Document));
            Assert.Throws<ArgumentException>(()=>Document.Insert("1","rules","item",0));
            Assert.Throws<ArgumentException>(()=>Document.Insert("1","rules","item","x",9));
        }
    }

    [Fact,Trait("Category","Unit")]public void Remove(){
        {
            //先頭、末尾、唯一の値
            var Document=New();
            Document.Remove("values","赤");
            Assert.Equal(Source.Replace("\"赤\": \"#E60012\", ",""),Text(Document));
            Document.Remove("values","白");
            Assert.Equal("{}",Document.Find("values")!.ToJson());
            Document.Remove("rules","item","x",2);
            Assert.Equal("[1,2]",Document.Find("rules","item","x")!.ToJson());
        }
        {
            //無い道は何もしない
            var Document=New();
            Document.Remove("values","緑");
            Assert.False(Document.IsChanged);
        }
    }

    [Fact,Trait("Category","Unit")]public void Undo(){
        var Document=New();
        Document.Set("7","seed");
        var Edited=Text(Document);
        Document.Undo();
        Assert.Equal(Source,Text(Document));
        Assert.False(Document.IsChanged);
        Document.Redo();
        Assert.Equal(Edited,Text(Document));
    }

    [Fact,Trait("Category","Unit")]public void Save(){
        var Path=System.IO.Path.GetTempFileName();
        try{
            File.WriteAllText(Path,Source);
            var Document=new UiTextDocument(File.ReadAllBytes(Path),Path);
            Document.Set("\"y\"","schema");
            {
                //外で変わっていたら書かない
                File.WriteAllText(Path,"{}");
                Assert.False(Document.Save());
                Assert.Equal("{}",File.ReadAllText(Path));
            }
            {
                File.WriteAllText(Path,Source);
                Assert.True(Document.Save());
                Assert.Equal(Source.Replace("\"x\",","\"y\","),File.ReadAllText(Path));
                Assert.False(Document.IsChanged);
            }
        }finally{File.Delete(Path);}
    }
}
