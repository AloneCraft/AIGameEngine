using Target=AIGameEngine.Authoring.SceneComposition;

namespace AIGameEngine.Authoring.Tests;

public sealed class SceneComposition{
    private const string Chair="""{"schemaVersion":3,"namespace":"家","className":"椅子","root":{"id":"seat","name":"座面","components":[{"type":"A.Color","members":{"R":1}}],"children":[{"id":"leg","name":"脚","components":[]}]}}""";
    private const string Room="""{"schemaVersion":3,"namespace":"家","className":"部屋","root":{"id":"room","children":[{"id":"a","scene":"家.椅子"},{"id":"b","scene":"家.椅子","components":[{"type":"A.Color","members":{"R":2}}]}]}}""";

    [Fact,Trait("Category","Unit")]public void UsesScenes(){
        Assert.True(Target.UsesScenes(Room));
        Assert.False(Target.UsesScenes(Chair));
    }

    [Fact,Trait("Category","Unit")]public void Expand(){
        {
            //中の物は「置いた物の id/中の id」になり、置いた側で変えた値が効く
            var Scene=new Document("Scenes/部屋.json",Target.Expand(Room,[new("Scenes/椅子.json",Chair)]),"r1");
            Assert.Equal(["room","a","a/leg","b","b/leg"],AIGameEngine.Authoring.SceneEditing.Outline(Scene).Select(Entry=>Entry.Id));
            Assert.Equal(2,(int?)AIGameEngine.Authoring.SceneEditing.Inspect(Scene,"b")["components"]![0]!["members"]!["R"]);
        }
        {
            //ほかの場面を置いていなければ、文は変わらない
            Assert.Same(Chair,Target.Expand(Chair,[]));
        }
        {
            //見つからない場面があっても、ほかの物は残る
            Assert.Contains("\"room\"",Target.Expand(Room,[]));
        }
        {
            //ゲームとプラグインのフォルダーから場面を集める
            var Folder=Directory.CreateTempSubdirectory("scene-composition-");
            try{
                var Plugin=Folder.CreateSubdirectory("Plugins/家具/Scenes/居間");
                File.WriteAllText(Path.Combine(Plugin.FullName,"椅子.json"),Chair);
                Assert.Contains("\"a/leg\"",Target.Expand(Room,Folder.FullName));
            }finally{Folder.Delete(true);}
        }
    }

    [Fact,Trait("Category","Unit")]public void Placed(){
        Assert.Equal("a",Target.Placed("a/leg/foot"));
        Assert.Equal("room",Target.Placed("room"));
    }
}
