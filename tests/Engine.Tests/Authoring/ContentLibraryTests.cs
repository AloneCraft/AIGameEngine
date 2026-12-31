using AIGameEngine.Studio;

namespace AIGameEngine.Authoring.Tests;

public sealed class ContentLibraryTests{
    private static readonly string[] Files=[
        "LogicalPrecision.cs","game.json","Scenes/起動.json","Scenes/Maps/00_ロビー.json","Scenes/Maps/01_照明.json",
        "Scenes/Blueprints/家.json","Gameplay/Player.cs","Assets/絵/ロビー.png","Assets/絵/水面.cgesurface","Assets/Imported/abc/mesh-0.glb",
    ];
    private static ContentLibrary Sample()=>new(Files,[("abc","crate.gltf",[new("m0","Crate",ContentType.Mesh),new("t0","木目",ContentType.Texture)])]);
    private static string[] Names(IEnumerable<ContentItem> Items)=>Items.Select(Item=>Item.Name).ToArray();

    [Fact,Trait("Category","Unit")]public void Subfolders(){
        Assert.Equal(["コンテンツ","取り込んだアセット"],Names(Sample().Subfolders(ContentLibrary.Root)));
        Assert.Equal(["Assets","Gameplay","Scenes"],Names(Sample().Subfolders("Game")));
        //取り込みの作業用の置き場は見せない。
        Assert.Equal(["絵"],Names(Sample().Subfolders("Game/Assets")));
        Assert.Equal(["crate.gltf"],Names(Sample().Subfolders("Imported")));
        //素材がなければ、取り込みのフォルダーを出さない。
        Assert.Equal(["コンテンツ"],Names(new ContentLibrary(Files,[]).Subfolders(ContentLibrary.Root)));
        //空のゲームでも、コンテンツは残る。
        Assert.Empty(new ContentLibrary([],[]).List("Game"));
    }

    [Fact,Trait("Category","Unit")]public void Crumbs(){
        Assert.Equal(["すべて","コンテンツ","Scenes","Maps"],Names(Sample().Crumbs("Game/Scenes/Maps")));
        Assert.Equal(["すべて"],Names(Sample().Crumbs(ContentLibrary.Root)));
        Assert.Equal("Game/Scenes",Sample().Nearest("Game/Scenes/なくなった/中"));
    }

    [Fact,Trait("Category","Unit")]public void List(){
        var Library=Sample();
        {
            //フォルダーを先に出し、数は下の全部を数える。
            var Items=Library.List("Game/Scenes");
            Assert.Equal(["Blueprints","Maps","起動.json"],Names(Items));
            Assert.Equal(2,Items[1].Count);
            Assert.Equal(["起動.json"],Names(Library.List("Game/Scenes",WithFolders:false)));
        }
        {
            //検索では、下のフォルダーの中と、フォルダーの名前からも探す。
            Assert.Equal(["00_ロビー.json","ロビー.png"],Names(Library.List("Game","ロビー")));
            Assert.Equal(["00_ロビー.json"],Names(Library.List("Game/Scenes","ロビー")));
            Assert.Equal(["Maps"],Names(Library.List("Game","maps")));
        }
        {
            //種類で絞り込む間は、下のフォルダーの中から探し、フォルダーは出さない。
            Assert.Equal(["LogicalPrecision.cs","Player.cs"],Names(Library.List("Game",Types:new HashSet<ContentType>{ContentType.Code})));
            Assert.Equal(["Crate"],Names(Library.List(ContentLibrary.Root,Types:new HashSet<ContentType>{ContentType.Mesh})));
        }
        {
            //種類の順に並べる。
            Assert.Equal(["Assets","Gameplay","Scenes","LogicalPrecision.cs","game.json"],Names(Library.List("Game",ByType:true)));
            Assert.Equal(["Assets","Gameplay","Scenes","game.json","LogicalPrecision.cs"],Names(Library.List("Game")));
        }
        {
            //取り込んだ素材は、元ファイルの名前のフォルダーに入る。
            Assert.Equal(["Crate","木目"],Names(Library.List("Imported/abc")));
            Assert.Equal("Imported/abc/m0",Library.List("Imported/abc")[0].Path);
        }
    }

    [Fact,Trait("Category","Unit")]public void Find(){
        Assert.Equal(ContentType.Level,Sample().Find("Game/Scenes/Maps/00_ロビー.json")!.Type);
        Assert.True(Sample().Find("Game/Scenes")!.IsFolder);
        Assert.Null(Sample().Find("Game/ない/a.cs"));
        Assert.Equal("Gameplay/Player.cs",ContentLibrary.FileOf("Game/Gameplay/Player.cs"));
        Assert.Null(ContentLibrary.FileOf("Imported/abc/m0"));
    }

    [Fact,Trait("Category","Unit")]public void Tree(){
        var Rows=Sample().Tree(new HashSet<string>{"Game","Game/Scenes"});
        Assert.Equal(["すべて","コンテンツ","Assets","Gameplay","Scenes","Blueprints","Maps","取り込んだアセット"],Names(Rows.Select(Row=>Row.Item)));
        Assert.Equal([0,1,2,2,2,3,3,1],Rows.Select(Row=>Row.Depth));
        Assert.Equal([true,true,true,false,true,false,false,true],Rows.Select(Row=>Row.HasFolders));
    }

    [Fact,Trait("Category","Unit")]public void Of(){
        Assert.Equal(ContentType.Blueprint,ContentType.Of("Scenes/Blueprints/家.json"));
        Assert.Equal(ContentType.Level,ContentType.Of("Scenes/a.json"));
        Assert.Equal(ContentType.Data,ContentType.Of("Assets/a.JSON"));
        Assert.Equal(ContentType.Texture,ContentType.Of("Assets/a.PNG"));
        Assert.Equal(ContentType.Other,ContentType.Of("名前だけ"));
    }
}

public sealed class ContentTrailTests{
    [Fact,Trait("Category","Unit")]public void Go(){
        var Trail=new ContentTrail();
        Assert.False(Trail.CanGoBack);
        Trail.Go("Game/A");
        Trail.Go("Game/A");
        Trail.Go("Game/B");
        Trail.Back();
        Assert.Equal("Game/A",Trail.Current);
        Assert.True(Trail.CanGoForward);
        Trail.Forward();
        Assert.Equal("Game/B",Trail.Current);
        Trail.Back();
        //別の場所へ進むと、「進む」の先は消える。
        Trail.Go("Game/C");
        Assert.False(Trail.CanGoForward);
        Trail.Clear("Game");
        Assert.Equal("Game",Trail.Current);
        Assert.False(Trail.CanGoBack);
    }
}
