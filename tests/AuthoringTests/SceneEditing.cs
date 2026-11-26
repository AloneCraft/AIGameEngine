using System.Text.Json.Nodes;
using Target=AIGameEngine.Authoring.SceneEditing;

namespace AIGameEngine.Authoring.Tests;

public sealed class SceneEditing{
    private const string Type="CSharpGameEngine.Runtime.Animation.Locomotion";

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
            //部品がない編集は、競合として扱う
            Assert.Throws<IOException>(()=>Target.EditMembers(Scene,"hero",[new("Missing.Type","Walk",null,"x.glb")]));
        }
    }
}
