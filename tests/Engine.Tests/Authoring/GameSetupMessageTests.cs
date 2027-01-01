using Target=AIGameEngine.Authoring.GameWorkspace;

namespace AIGameEngine.Authoring.Tests;

/// <summary>素材の接続を断るとき、何が足りないかが日本語で分かる。</summary>
public sealed class GameSetupMessageTests{
    [Fact,Trait("Category","Unit")]public void BindAssets(){
        var Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-bind-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            File.WriteAllText(Path.Combine(Root,"AIGameEngine.slnx"),"");
            var Games=Path.Combine(Root,"Games");
            Put("Mine","Own");
            Put("Top","TopDown");
            var Library=Path.Combine(Root,"素材");
            {
                //素材を自分で持つゲームは、接続が要らないと伝える
                var Error=Assert.Throws<InvalidOperationException>(()=>new Target(Root,Games,Library).BindAssets("Mine"));
                Assert.Contains("素材を自分で持つ",Error.Message);
            }
            {
                //指定したフォルダーがない
                var Error=Assert.Throws<DirectoryNotFoundException>(()=>new Target(Root,Games,Library).BindAssets("Top"));
                Assert.Contains("ありません",Error.Message);
                Assert.Contains(Library,Error.Message);
            }
            {
                //フォルダーはあるが、このゲームの素材がない
                Directory.CreateDirectory(Path.Combine(Library,"Vehicle","Assets"));
                var Error=Assert.Throws<DirectoryNotFoundException>(()=>new Target(Root,Games,Library).BindAssets("Top"));
                Assert.Contains(Path.Combine("TopDown","Assets"),Error.Message);
                Assert.Contains("FirstPerson",Error.Message);
            }
            {
                //テンプレートのフォルダーそのものを指定した
                Directory.CreateDirectory(Path.Combine(Library,"TopDown","Assets"));
                var Error=Assert.Throws<DirectoryNotFoundException>(()=>new Target(Root,Games,Path.Combine(Library,"TopDown")).BindAssets("Top"));
                Assert.Contains("1 つ上",Error.Message);
            }
        }finally{Directory.Delete(Root,true);}
        void Put(string Name,string Template){
            var Dir=Directory.CreateDirectory(Path.Combine(Root,"Games",Name)).FullName;
            File.WriteAllText(Path.Combine(Dir,"game.json"),$$"""{"template":"{{Template}}"}""");
        }
    }
}
