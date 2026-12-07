using System.Text.Json.Nodes;
using Target=AIGameEngine.Authoring.SceneEditing;
namespace AIGameEngine.Tests;
using AIGameEngine.Authoring;
public sealed partial class SceneEditing{
    private const string Type="AIGameEngine.Runtime.Animation.Locomotion";
    [Fact,Trait("Category","Unit")]public void MetaballPlacementKeepsEmitterParentsAndDistinctIdentitiesOnReload(){
        var Scene=new Document("Scenes/Lvl.json",
            """{"root":{"id":"root","children":[{"id":"keep","name":"Existing"}]}}""","r1");
        var Placement=Target.AddMetaball(Scene);
        var Extra=Target.AddMetaballEmitter(Scene with{Text=Placement.Text},Placement.Id);
        var Reloaded=Scene with{Text=Extra.Text};
        var Owner=Target.Inspect(Reloaded,Placement.Id);
        var Emitters=Owner["children"]!.AsArray();
        Assert.Equal(3,Emitters.Count);
        Assert.Equal(3,Emitters.Select(Emitter=>(string?)Emitter?["id"]).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(Extra.Id,(string?)Emitters[2]?["id"]);
        Assert.Equal(new[]{-.4m,.4m,0},Emitters.Select(Emitter=>(decimal)Emitter!["components"]![0]!["members"]!["Position"]!["R"]!));
        Assert.Equal("Existing",(string?)Target.Inspect(Reloaded,"keep")["name"]);
        Assert.Throws<InvalidOperationException>(()=>Target.AddMetaballEmitter(Reloaded,"keep"));
        {
            //ビューで選んだ面の上に置く。原点はプレイヤーの出現位置と重なり、置いた表面が隠れる。
            var OnSurface=Target.AddMetaball(Scene,4m,0.5m,-3m);
            var Position=Target.Inspect(Scene with{Text=OnSurface.Text},OnSurface.Id)["components"]![0]!["members"]!["Position"]!;
            Assert.Equal(new[]{4m,1.5m,-3m},new[]{(decimal)Position["R"]!,(decimal)Position["U"]!,(decimal)Position["F"]!});
        }
    }
    [Fact,Trait("Category","Unit")]public void AddParticleBurstPreservesExistingNodesAndCreatesDistinctEmitters(){
        var Scene=new Document("Scenes/Lvl.json",
            """{"root":{"id":"root","children":[{"id":"existing","name":"Existing"}]}}""","r1");
        var First=Target.AddParticleBurst(Scene);
        var Second=Target.AddParticleBurst(Scene with{Text=First.Text});
        var Updated=Scene with{Text=Second.Text};
        Assert.NotEqual(First.Id,Second.Id);
        Assert.Equal("Existing",(string?)Target.Inspect(Updated,"existing")["name"]);
        foreach(var Id in new[]{First.Id,Second.Id}){
            var Parts=Target.Inspect(Updated,Id)["components"]!.AsArray();
            var Transform=Assert.Single(Parts,Part=>(string?)Part?["type"]=="AIGameEngine.Entities.Transform");
            Assert.Equal(1,(int?)Transform!["members"]!["Position"]!["U"]);
            var Burst=Assert.Single(Parts,Part=>(string?)Part?["type"]==global::AIGameEngine.Authoring.ComponentForms.ParticleBurstType);
            Assert.InRange((int)Burst!["members"]!["Count"]!,1,256);
            Assert.True((decimal)Burst["members"]!["Speed"]!>0);
        }
    }
    [Fact,Trait("Category","Unit")]public void EditMembers(){
        var Scene=new Document("Scenes/Lvl.json",
            """{"root":{"id":"root","children":[{"id":"hero","components":[{"type":"AIGameEngine.Runtime.Animation.Locomotion","members":{"Walk":"walk.glb"}}]}]}}""","r1");
        JsonNode?Members(string Text)=>JsonNode.Parse(Text)!["root"]!["children"]![0]!["components"]![0]!["members"];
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
    [Fact,Trait("Category","Unit")]public void DistanceJointPickerUsesIdsAndKeepsExistingPhysicalSettings(){
        const string Owner="92000000-0000-5000-8000-000000000002";
        const string Anchor="92000000-0000-5000-8000-000000000003";
        const string Other="92000000-0000-5000-8000-000000000004";
        const string Unusable="92000000-0000-5000-8000-000000000005";
        const string Transform="AIGameEngine.Entities.Transform";
        const string Collider="AIGameEngine.Runtime.Physics.Collider";
        const string Body="AIGameEngine.Runtime.Physics.RigidBody";
        var Scene=new Document("Scenes/Joints.json",new JsonObject{
            ["root"]=new JsonObject{
                ["id"]="92000000-0000-5000-8000-000000000001",["name"]="Level",
                ["children"]=new JsonArray(
                    Endpoint(Owner,"Body",Transform,Collider,Body),
                    Endpoint(Anchor,"Anchor",Transform,Collider),
                    Endpoint(Other,"Other",Transform,Collider),
                    Endpoint(Unusable,"Marker",Transform))
            }
        }.ToJsonString(),"rev");
        Assert.Equal(new[]{Anchor,Other},Target.DistanceJointTargets(Scene,Owner).Select(TargetNode=>TargetNode.Id));
        Assert.Equal("Level / Anchor",Target.DistanceJointTargets(Scene,Owner)[0].Name);
        Assert.Throws<InvalidOperationException>(()=>Target.SetDistanceJointTarget(Scene,Owner,Owner));
        Assert.Throws<InvalidOperationException>(()=>Target.SetDistanceJointTarget(Scene,Owner,Unusable));
        Assert.Throws<InvalidOperationException>(()=>Target.SetDistanceJointTarget(Scene,Anchor,Other));
        var Added=Scene with{Text=Target.SetDistanceJointTarget(Scene,Owner,Anchor)};
        var Tuned=Added with{Text=Target.EditMembers(Added,Owner,[new(Target.DistanceJointType,"RestLength",1,2.5m)])};
        var Edited=Tuned with{Text=Target.SetDistanceJointTarget(Tuned,Owner,Other)};
        var Node=Target.Inspect(Edited,Owner);
        Assert.Equal(Other,Target.DistanceJointTarget(Node));
        var Joint=Assert.Single(Node["components"]!.AsArray().OfType<JsonObject>(),C=>(string?)C["type"]==Target.DistanceJointType);
        Assert.Equal(2.5m,Joint["members"]!["RestLength"]!.GetValue<decimal>());
        Assert.Equal(0,Joint["members"]!["LocalOffset"]!["R"]!.GetValue<int>());
        static JsonObject Endpoint(string Id,string Name,params string[]Types)=>new(){
            ["id"]=Id,["name"]=Name,
            ["components"]=new JsonArray(Types.Select(Type=>(JsonNode)new JsonObject{["type"]=Type}).ToArray())
        };
    }
}
