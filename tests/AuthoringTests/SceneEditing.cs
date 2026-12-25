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

    [Fact,Trait("Category","Unit")]public void SetTransform(){
        using var Value=System.Text.Json.JsonDocument.Parse("""{"R":3,"U":0,"F":0}""");
        {
            //置いた場面に置き方が書いていなければ、足す
            var Scene=new Document("Scenes/Lvl.json","""{"root":{"id":"root","children":[{"id":"chair","scene":"家.椅子"}]}}""","r1");
            var Text=Target.SetTransform(Scene,"chair","Position",Value.RootElement);
            var Component=Target.Inspect(Scene with{Text=Text},"chair")["components"]!.AsArray().Single()!;
            Assert.Equal("CSharpGameEngine.Entities.Transform",(string?)Component["type"]);
            Assert.Equal(3,(int?)Component["members"]!["Position"]!["R"]);
        }
        {
            //場面を置いた物でなければ、置き方のない物は動かせない
            var Scene=new Document("Scenes/Lvl.json","""{"root":{"id":"root","components":[]}}""","r1");
            Assert.Throws<InvalidOperationException>(()=>Target.SetTransform(Scene,"root","Position",Value.RootElement));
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
    private static Document NodeDocument(string Text)=>new("Scenes/試し.json",Text,"");
    private static string NodeRoot(Document Doc)=>AIGameEngine.Authoring.SceneEditing.Outline(Doc)[0].Id;

    [Fact,Trait("Category","Unit")]public void BuildScene(){
        var Doc=NodeDocument(AIGameEngine.Authoring.SceneEditing.NewScene("試し.場面","試し"));
        var Root=NodeRoot(Doc);
        var (WithRoom,Room)=AIGameEngine.Authoring.SceneEditing.AddNode(Doc,Root,"部屋");
        Doc=NodeDocument(WithRoom);
        var (WithBox,Box)=AIGameEngine.Authoring.SceneEditing.AddNode(Doc,Room,"箱");
        Doc=NodeDocument(AIGameEngine.Authoring.SceneEditing.AddComponent(NodeDocument(WithBox),Box,"CSharpGameEngine.Runtime.Windows.PrimitiveMesh"));
        {
            //足した物と部品が並ぶ
            Assert.Equal(new[]{"試し","部屋","箱"},AIGameEngine.Authoring.SceneEditing.Outline(Doc).Select(Entry=>Entry.Name));
            Assert.Equal(2,AIGameEngine.Authoring.SceneEditing.ComponentTypes(Doc)[Box].Length);
            Assert.Throws<InvalidOperationException>(()=>AIGameEngine.Authoring.SceneEditing.AddComponent(Doc,Box,"CSharpGameEngine.Runtime.Windows.PrimitiveMesh"));
        }
        {
            //起動順を指定して、消せる
            var Ordered=NodeDocument(AIGameEngine.Authoring.SceneEditing.SetStartupOrder(Doc,2));
            Assert.Equal(2,(int)JsonNode.Parse(Ordered.Text)!["startupOrder"]!);
            Assert.Null(JsonNode.Parse(AIGameEngine.Authoring.SceneEditing.SetStartupOrder(Ordered,null))!["startupOrder"]);
        }
        {
            //子ごと複製し、新しい id を振る
            var (Text,Copy)=AIGameEngine.Authoring.SceneEditing.DuplicateNode(Doc,Room);
            var Entries=AIGameEngine.Authoring.SceneEditing.Outline(NodeDocument(Text));
            Assert.Equal(5,Entries.Length);
            Assert.NotEqual(Room,Copy);
            AIGameEngine.Authoring.SceneEditing.ValidateEntityIds(NodeDocument(Text));
        }
        {
            //自分の子の下へは移せない
            Assert.Throws<InvalidOperationException>(()=>AIGameEngine.Authoring.SceneEditing.MoveNode(Doc,Room,Box));
            var Moved=AIGameEngine.Authoring.SceneEditing.Outline(NodeDocument(AIGameEngine.Authoring.SceneEditing.MoveNode(Doc,Box,Root)));
            Assert.Equal(Root,Moved.Single(Entry=>Entry.Id==Box).Parent);
        }
        {
            //部品と物を取り除く。一番上の物は残す
            var Without=NodeDocument(AIGameEngine.Authoring.SceneEditing.RemoveComponent(Doc,Box,"CSharpGameEngine.Runtime.Windows.PrimitiveMesh"));
            Assert.Single(AIGameEngine.Authoring.SceneEditing.ComponentTypes(Without)[Box]);
            Assert.Single(AIGameEngine.Authoring.SceneEditing.ComponentTypes(NodeDocument(AIGameEngine.Authoring.SceneEditing.RemoveComponent(Doc,Box,"CSharpGameEngine.Entities.Transform")))[Box]);
            Assert.Single(AIGameEngine.Authoring.SceneEditing.Outline(NodeDocument(AIGameEngine.Authoring.SceneEditing.RemoveNode(Doc,Room))));
            Assert.Throws<InvalidOperationException>(()=>AIGameEngine.Authoring.SceneEditing.RemoveNode(Doc,Root));
        }
    }
}
