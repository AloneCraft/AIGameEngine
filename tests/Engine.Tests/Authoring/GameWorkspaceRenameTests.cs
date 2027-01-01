using System.Text;
using Workspaces=global::AIGameEngine.Authoring.GameWorkspace;

namespace AIGameEngine.Authoring.Tests;

public sealed class GameWorkspaceRenameTests{
    [Fact,Trait("Category","Unit")]public void NameSuffix(){
        Assert.Equal(".json",Workspaces.NameSuffix("起動.json"));
        Assert.Equal(".material.json",Workspaces.NameSuffix("壁.material.json"));
        Assert.Equal(".cs",Workspaces.NameSuffix("Player.cs"));
        //編集データの種類は保つ。番号は名前の一部とみなす。
        Assert.Equal(".shape.json",Workspaces.NameSuffix("城.shape.json"));
        Assert.Equal(".a11y.json",Workspaces.NameSuffix("城.a11y.json"));
        Assert.Equal(".json",Workspaces.NameSuffix("城.v2.json"));
        Assert.Equal(".json",Workspaces.NameSuffix(".shape.json"));
    }

    [Fact,Trait("Category","Unit")]public void CanRenameFile(){
        Assert.True(Workspaces.CanRenameFile("Assets/石壁.material.json"));
        Assert.False(Workspaces.CanRenameFile("game.json"));
        Assert.False(Workspaces.CanRenameFile("試し.csproj"));
        Assert.False(Workspaces.CanRenameFile("Assets/a.glb.meta"));
        Assert.False(Workspaces.CanRenameFile("Assets/Imported/abc/mesh-0.glb"));
        Assert.False(Workspaces.CanRenameFile("Generated/a.cs"));
    }

    [Fact,Trait("Category","Unit")]public void UseEngineSourceTwice(){
        //相対の場所でエンジンの設定を読むゲームは、すでに直接使っていると知らせる。
        var Temporary=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"source-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            File.WriteAllText(Path.Combine(Temporary,"Sample.csproj"),"""<Project><Import Project="..\..\build\AIGameEngine.Game.props"/></Project>""");
            Assert.Throws<InvalidOperationException>(()=>GameProjectUpgrade.Apply(Temporary,"Sample"));
        }finally{Directory.Delete(Temporary,true);}
    }

    [Fact,Trait("Category","Unit")]public void RenameFile(){
        var Temporary=Path.Combine(Path.GetTempPath(),"rename-"+Guid.NewGuid().ToString("N"));
        var Engine=new DirectoryInfo(AppContext.BaseDirectory);
        while(!File.Exists(Path.Combine(Engine!.FullName,"AIGameEngine.slnx"))){Engine=Engine.Parent;}
        var Workspace=new Workspaces(Engine.FullName,Temporary,null);
        var Game=Path.Combine(Temporary,"Sample");
        try{
            Write("game.json","""{"template":"Own"}""");
            Write("Assets/石壁.material.json","""{"Roughness":1}""");
            Write("Assets/子.material.json","""{"Parent":"Assets/石壁.material.json"}""");
            Write("Assets/石壁.material.json.bak.json","""{"Path":"Other/Assets/石壁.material.json"}""");
            Write("Assets/Characters/箱.glb","x");
            Write("Assets/Characters/箱.glb.meta",System.Text.Json.JsonSerializer.Serialize(new{sourceUri="Assets/Characters/箱.glb"}));
            File.WriteAllText(Path.Combine(Game,"Load.cs"),"var a=\"Assets/石壁.material.json\";//石壁\n",new UTF8Encoding(true));
            {
                //場所で参照しているファイルを直し、後ろの部分と BOM を保つ。
                var Done=Workspace.RenameFile("Sample","Assets/石壁.material.json","白壁");
                Assert.Equal("Assets/白壁.material.json",Done.Path);
                Assert.Equal(["Assets/子.material.json","Load.cs"],Done.Updated.Order(StringComparer.Ordinal).ToArray());
                Assert.Contains("Assets/白壁.material.json",Read("Assets/子.material.json"));
                Assert.Contains("Other/Assets/石壁.material.json",Read("Assets/石壁.material.json.bak.json"));
                Assert.Equal(Encoding.UTF8.Preamble.ToArray(),File.ReadAllBytes(Path.Combine(Game,"Load.cs"))[..3]);
                //名前だけの記述は直さず、知らせる。
                Assert.Contains("Load.cs",Done.Mentions);
            }
            {
                //.meta は一緒に動き、\uXXXX で書かれた場所も直る。
                Workspace.RenameFile("Sample","Assets/Characters/箱.glb","丸");
                Assert.True(File.Exists(Path.Combine(Game,"Assets/Characters/丸.glb.meta")));
                Assert.Contains(System.Text.Json.JsonSerializer.Serialize("Assets/Characters/丸.glb"),Read("Assets/Characters/丸.glb.meta"));
            }
            {
                //編集データと書き出した物は、どちらから変えても、まとめて変わる。
                Write("Assets/Models/城.shape.json","{}");
                Write("Assets/Models/城.glb","x");
                Write("Assets/Models/城門.glb","x");
                Write("Assets/Scenes/村.json","""{"Mesh":"Assets/Models/城.glb"}""");
                var Done=Workspace.RenameFile("Sample","Assets/Models/城.glb","砦");
                Assert.Equal([("Assets/Models/城.glb","Assets/Models/砦.glb"),("Assets/Models/城.shape.json","Assets/Models/砦.shape.json")],Done.Moved);
                Assert.True(File.Exists(Path.Combine(Game,"Assets/Models/砦.shape.json"))&&File.Exists(Path.Combine(Game,"Assets/Models/城門.glb")));
                Assert.Contains("Assets/Models/砦.glb",Read("Assets/Scenes/村.json"));
                //片方でも名前が重なるなら断り、何も変えない。
                Write("Assets/Models/塔.glb","x");
                Assert.Throws<IOException>(()=>Workspace.RenameFile("Sample","Assets/Models/砦.shape.json","塔"));
                Assert.True(File.Exists(Path.Combine(Game,"Assets/Models/砦.shape.json"))&&File.Exists(Path.Combine(Game,"Assets/Models/砦.glb")));
            }
            {
                //同じ名前、使えない文字、守るファイルは断り、何も変えない。
                Assert.Throws<IOException>(()=>Workspace.RenameFile("Sample","Assets/子.material.json","白壁"));
                Assert.Throws<ArgumentException>(()=>Workspace.RenameFile("Sample","Assets/子.material.json","a/b"));
                Assert.Throws<IOException>(()=>Workspace.RenameFile("Sample","game.json","x"));
                Assert.True(File.Exists(Path.Combine(Game,"Assets/子.material.json")));
            }
        }finally{
            if(Directory.Exists(Temporary)){Directory.Delete(Temporary,true);}
        }
        void Write(string Relative,string Text){
            var PathName=Path.Combine(Game,Relative);
            Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
            File.WriteAllText(PathName,Text);
        }
        string Read(string Relative)=>File.ReadAllText(Path.Combine(Game,Relative));
    }
}
