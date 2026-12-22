using System.Text.Json.Nodes;
using Target=AIGameEngine.Authoring.SceneEditing;

namespace AIGameEngine.Authoring.Tests;

public sealed class SceneEditing{
    private const string Type="CSharpGameEngine.Runtime.Animation.Locomotion";

    [Fact,Trait("Category","Unit")]public void ComponentTypes(){
        var Types=Target.ComponentTypes(new Document("Scenes/Lvl.json",
            """{"root":{"id":"root","children":[{"id":"hero","components":[{"type":"A.One"},{"type":"A.Two"}]}]}}""","r1"));
        //部品の欄がないノードも、空として返す
        Assert.Empty(Types["root"]);
        //部品はシーンに書いた順で返す
        Assert.Equal(["A.One","A.Two"],Types["hero"]);
    }

    [Fact,Trait("Category","Unit")]public void RenameNode(){
        var Scene=new Document("Scenes/Lvl.json",
            """{"root":{"id":"root","name":"Root","children":[{"id":"hero","name":"Hero","components":[]},{"id":"rock","name":"Rock","components":[]}]}}""","r1");
        {
            //指定した物の名前だけを変え、id は保つ
            var Text=Target.RenameNode(Scene,"hero","主人公");
            Assert.Equal([new("root",null,"Root"),new("hero","root","主人公"),new("rock","root","Rock")],Target.Outline(Scene with{Text=Text}));
        }
        {
            //ほかの物と同じ名前にできる
            Assert.Equal("Rock",(string?)JsonNode.Parse(Target.RenameNode(Scene,"hero","Rock"))!["root"]!["children"]![0]!["name"]);
        }
        {
            //同じ名前なら、文字の並びも変えない
            Assert.Same(Scene.Text,Target.RenameNode(Scene,"hero","Hero"));
        }
        {
            //空の名前は受け付けない
            Assert.Throws<ArgumentException>(()=>Target.RenameNode(Scene,"hero"," "));
        }
    }

    [Fact,Trait("Category","Unit")]public void EditMembers(){
        var Scene=new Document("Scenes/Lvl.json",
            """{"root":{"id":"root","children":[{"id":"hero","components":[{"type":"CSharpGameEngine.Runtime.Animation.Locomotion","members":{"Walk":"walk.glb"}}]}]}}""","r1");
        JsonNode? Members(string Text)=>JsonNode.Parse(Text)!["root"]!["children"]![0]!["components"]![0]!["members"];
        {
            //シーンにないメンバーは、変更前が null なら追加する
            var Text=Target.EditMembers(Scene,"hero",[new(Type,"WalkRight",null,"right.glb")]);
            Assert.Equal("right.glb",(string?)Members(Text)!["WalkRight"]);
            Assert.Equal("walk.glb",(string?)Members(Text)!["Walk"]);
        }
        {
            //シーンにないメンバーを null のままにする編集では、項目を書き足さない
            var Text=Target.EditMembers(Scene,"hero",[new(Type,"WalkRight",null,null)]);
            Assert.False(Members(Text)!.AsObject().ContainsKey("WalkRight"));
        }
        {
            //シーンにないメンバーに変更前の値を期待する編集は、競合として扱う
            Assert.Throws<IOException>(()=>Target.EditMembers(Scene,"hero",[new(Type,"WalkRight","old.glb","right.glb")]));
        }
        {
            //既存のメンバーの値が変更前と異なる編集は、競合として扱う
            Assert.Throws<IOException>(()=>Target.EditMembers(Scene,"hero",[new(Type,"Walk","other.glb","right.glb")]));
        }
        {
            //取り除く編集では、項目そのものを消して C# の既定値に任せる
            var Text=Target.EditMembers(Scene,"hero",[new(Type,"Walk","walk.glb",null,true)]);
            Assert.False(Members(Text)!.AsObject().ContainsKey("Walk"));
        }
        {
            //取り除く編集でも、変更前と異なれば競合として扱う
            Assert.Throws<IOException>(()=>Target.EditMembers(Scene,"hero",[new(Type,"Walk","other.glb",null,true)]));
        }
        {
            //部品がない編集は、競合として扱う
            Assert.Throws<IOException>(()=>Target.EditMembers(Scene,"hero",[new("Missing.Type","Walk",null,"x.glb")]));
        }
    }
}
