using System.Text.Json.Nodes;
using SceneCommands=AIGameEngine.Authoring.SceneEditing;
using SceneForms=AIGameEngine.Authoring.ComponentForms;
namespace AIGameEngine.Tests;
using AIGameEngine.Authoring;
public sealed partial class SceneEditing{
    [Fact,Trait("Category","Unit")]public void ImportedClipUpdatesOnlyTheSelectedMovementSlot(){
        var Scene=new Document("Scenes/Hero.json","""
            {
              "root": {
                "id": "hero", "name": "Hero", "children": [],
                "components": [
                  {
                    "type": "AIGameEngine.Runtime.Animation.SkeletalMesh",
                    "members": { "AssetPath": "Assets/Hero.glb" }
                  },
                  {
                    "type": "AIGameEngine.Runtime.Animation.Locomotion",
                    "members": { "Idle": "Assets/Hero.glb:Idle", "Walk": "Assets/Hero.glb:Walk" }
                  }
                ]
              }
            }
            ""","test");
        var Updated=SceneCommands.ApplyImportedAsset(Scene,"hero",Path=>Path+":SideStep",
            Animation:true,AnimationSlot:"WalkLeft");
        var Node=SceneCommands.Inspect(Scene with{Text=Updated},"hero");
        var Motion=Node["components"]!.AsArray().OfType<JsonObject>()
            .Single(Item=>(string?)Item["type"]==SceneForms.LocomotionType)["members"]!;
        Assert.Equal("Assets/Hero.glb:SideStep",(string?)Motion["WalkLeft"]);
        Assert.Equal("Assets/Hero.glb:Idle",(string?)Motion["Idle"]);
        Assert.Equal("Assets/Hero.glb:Walk",(string?)Motion["Walk"]);
    }
    [Fact,Trait("Category","Unit")]public void PlaybackEditsKeepClipReferencesAndRejectInvalidValues(){
        var Scene=new Document("Scenes/Hero.json","""
            {"root":{"id":"hero","name":"Hero","children":[],"components":[
                {"type":"AIGameEngine.Runtime.Animation.Locomotion","members":{"Idle":"Assets/Hero.glb:Idle"}}
            ]}}
            ""","test");
        var Type=SceneForms.LocomotionType;
        var Changed=SceneCommands.EditMembers(Scene,"hero",[
            new(Type,"PlaybackRate",null,JsonValue.Create(2)),
            new(Type,"LoopIdle",null,JsonValue.Create(false)),
            new(Type,"IdleToMoveSeconds",null,JsonValue.Create(.4f)),
            new(Type,"MoveToIdleSeconds",null,JsonValue.Create(0))]);
        var Saved=Scene with{Text=Changed};
        var Members=SceneCommands.Inspect(Saved,"hero")["components"]![0]!["members"]!;
        Assert.Equal("Assets/Hero.glb:Idle",(string?)Members["Idle"]);
        Assert.Equal(2,(int?)Members["PlaybackRate"]);
        Assert.False((bool?)Members["LoopIdle"]);
        Assert.Equal(.4f,(float?)Members["IdleToMoveSeconds"]);
        Assert.Equal(0,(int?)Members["MoveToIdleSeconds"]);
        Assert.Throws<InvalidDataException>(()=>SceneCommands.EditMembers(Saved,"hero",[
            new(Type,"PlaybackRate",JsonValue.Create(2),JsonValue.Create(0))]));
        Assert.Throws<InvalidDataException>(()=>SceneCommands.EditMembers(Saved,"hero",[
            new(Type,"IdleToMoveSeconds",JsonValue.Create(.4f),JsonValue.Create(-1))]));
        Assert.Throws<InvalidDataException>(()=>SceneCommands.EditMembers(Saved,"hero",[
            new(Type,"LoopIdle",JsonValue.Create(false),JsonValue.Create("false"))]));
    }
}
