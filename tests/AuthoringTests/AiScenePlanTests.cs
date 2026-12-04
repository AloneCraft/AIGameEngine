using System.Text.Json;
using AIGameEngine.Studio;
using Editing=AIGameEngine.Authoring.SceneEditing;

namespace AIGameEngine.Authoring.Tests;

public sealed class AiScenePlanTests {
    private static readonly Document Scene=new("Scenes/Lvl.json",
        """{"root":{"id":"root","name":"Room","children":[],"components":[]}}""","revision");

    [Fact,Trait("Category","Unit")]
    public void OneHistoryStepRestoresAllPlacementsAndDoorLinks(){
        const string Response="""
            {"message":"入口を作る","operations":[
              {"op":"create_entity","name":"目印","ref":"marker","position":[2,1,0],"size":[2,1,3]},
              {"op":"add_box_collider","entity":"@marker","size":[2,1,3]},
              {"op":"create_door_course","ref":"first","position":[0,0,4]},
              {"op":"create_door_course","ref":"second","position":[3,0,4]},
              {"op":"set_door_property","entity":"@first.switch","member":"Activation","value":"Enter"},
              {"op":"wire_door","entity":"@first.switch","target":"@second.door"}
            ]}
            """;
        var Plan=Editing.PreviewAiPlan(Scene,"root",[],Response);
        var After=Scene with{Text=Plan.Text};
        var Mark=Assert.Single(Editing.Outline(After),Entry=>Entry.Name=="目印");
        Assert.Equal(2m,(decimal)Editing.Inspect(After,Mark.Id)["components"]![0]!["members"]!["Position"]!["R"]!);
        Assert.Equal(1.5m,(decimal)Editing.Inspect(After,Mark.Id)["components"]![1]!["members"]!["HalfExtents"]!["F"]!);
        Assert.Equal(2,Editing.DoorTargets(After).Length);
        var OtherDoor=Editing.DoorTargets(After)[1].Id;
        var Switch=Editing.Inspect(After,Plan.Selection!);
        Assert.Equal("Enter",(string?)Switch["components"]!.AsArray().Single(Part=>(string?)Part!["type"]==Editing.DoorSwitchType)!["members"]!["Activation"]);
        Assert.Equal(OtherDoor,Editing.DoorTargetId(Switch));

        var History=new SceneEditHistory();
        History.Open("game",Scene.Path);
        History.Record(Scene.Text,Plan.Text,"root",Plan.Selection);
        var Undo=Assert.IsType<SceneEditHistory.Draft>(History.Move(Plan.Text,false));
        Assert.Equal(Scene.Text,Undo.Text);
        Assert.Equal("root",Undo.Selection);
        Assert.False(History.CanUndo(Undo.Text));
        var Redo=Assert.IsType<SceneEditHistory.Draft>(History.Move(Undo.Text,true));
        Assert.Equal(Plan.Text,Redo.Text);
        Assert.Equal(OtherDoor,Editing.DoorTargetId(Editing.Inspect(Scene with{Text=Redo.Text},Redo.Selection!)));
    }

    [Theory,Trait("Category","Unit")]
    [InlineData("""{"op":"transform_entity","entity":"missing","position":[1,2,3]}""")]
    [InlineData("""{"op":"transform_entity","entity":"@box","scale":[1,0,1]}""")]
    [InlineData("""{"op":"create_entity","name":"Bad","ref":"box","position":[1,"2",3]}""")]
    [InlineData("""{"op":"wire_door","entity":"@course.switch","target":"@box"}""")]
    [InlineData("""{"op":"destroy_entity","entity":"@course.door"}""")]
    [InlineData("""{"op":"set_door_property","entity":"@course.door","member":"DurationTicks","value":0}""")]
    [InlineData("""{"op":"set_door_property","entity":"@course.switch","member":"SoundPath","value":"Assets/missing.wav"}""")]
    [InlineData("""{"op":"place_mesh","asset":"../elsewhere.glb","ref":"bad"}""")]
    public void RejectsInvalidFinalStepWithoutChangingOriginal(string InvalidStep){
        const string Prefix="""
            {"message":"候補","operations":[
              {"op":"create_entity","name":"箱","ref":"box","size":[1,1,1]},
              {"op":"create_door_course","ref":"course"},
            """;
        Assert.ThrowsAny<Exception>(()=>Editing.PreviewAiPlan(Scene,"root",[],Prefix+InvalidStep+"]}"));
        Assert.Single(Editing.Outline(Scene));
    }

    [Fact,Trait("Category","Unit")]
    public void RejectsOperationCountBeforeProcessing(){
        var Response=JsonSerializer.Serialize(new{message="too many",operations=Enumerable.Repeat(new{op="create_door_course",@ref="course"},25)});
        Assert.Throws<InvalidDataException>(()=>Editing.PreviewAiPlan(Scene,"root",[],Response));
    }

    [Fact,Trait("Category","Unit")]
    public void ScenePartInstancesRemapReferencesAndKeepAssetDependencies(){
        const string PathName="Parts/door.part.json";
        var Course=Editing.AddSwitchCourse(Scene,0,0,0);
        var Authored=Scene with{Text=Course.Text};
        var Switch=Editing.Outline(Authored).Single(Node=>Node.Name=="Switch");
        var WithAudio=Editing.EditMembers(Authored,Switch.Id,[new(Editing.DoorSwitchType,"SoundPath","","Assets/Bell.wav")]);
        var Part=new Document(PathName,Editing.CapturePart(Authored with{Text=WithAudio},Course.Id),"part-revision");
        var Catalog=new AiSceneAsset[]{new(PathName,"Door part","scene_part")};
        const string Response="""
            {"message":"部品を配置","operations":[
              {"op":"place_scene_part","ref":"first","asset":"Parts/door.part.json"},
              {"op":"place_scene_part","ref":"second","asset":"Parts/door.part.json","position":[4,0,2]}
            ]}
            """;
        var Preview=Editing.PreviewAiPlan(Scene,"root",Catalog,Response,_=>Part,PathName=>PathName=="Assets/Bell.wav");
        Assert.Equal(Part,Assert.Single(Preview.Parts));
        Assert.Equal("Assets/Bell.wav",Assert.Single(Preview.PartAssets));
        var After=Scene with{Text=Preview.Text};
        var Entries=Editing.Outline(After);
        var Instances=Entries.Where(Node=>Node.Name=="Switch and door").ToArray();
        Assert.Equal(2,Instances.Length);
        Assert.Equal(4m,(decimal)Editing.Inspect(After,Instances[1].Id)["components"]![0]!["members"]!["Position"]!["R"]!);
        foreach(var Instance in Instances){
            var Door=Entries.Single(Node=>Node.Parent==Instance.Id&&Node.Name=="Door");
            foreach(var Owner in Entries.Where(Node=>Node.Parent==Instance.Id&&Node.Name is "Switch" or "Exit")){
                Assert.Equal(Door.Id,Editing.DoorTargetId(Editing.Inspect(After,Owner.Id)));
            }
        }
        Assert.Throws<InvalidDataException>(()=>Editing.PreviewAiPlan(Scene,"root",Catalog,Response,_=>Part,_=>false));
        var WrongFormat=Part with{Text=Part.Text.Replace("Assets/Bell.wav","Assets/Bell.glb",StringComparison.Ordinal)};
        Assert.Throws<InvalidDataException>(()=>Editing.PreviewAiPlan(Scene,"root",Catalog,Response,_=>WrongFormat,_=>true));
    }

    [Fact,Trait("Category","Unit")]
    public void CannotLoadAFileOutsideTheScenePartCatalog(){
        const string Response="""
            {"message":"部品を配置","operations":[{"op":"place_scene_part","ref":"a","asset":"Parts/../Scenes/Lvl.json"}]}
            """;
        Assert.Throws<InvalidDataException>(()=>Editing.PreviewAiPlan(Scene,"root",[],Response,
            _=>throw new Exception("An unlisted path must never be read.")));
    }

    [Fact,Trait("Category","Unit")]
    public void PlacesCatalogMeshAndSetsTypedRotationScaleAndAudio(){
        var Assets=new AiSceneAsset[]{
            new("Assets/Imported/block.glb","Block","mesh"),
            new("Assets/Imported/bell.wav","Bell","audio")
        };
        const string Response="""
            {"message":"素材と扉を配置","operations":[
              {"op":"place_mesh","asset":"Assets/Imported/block.glb","ref":"block","position":[3,1,2]},
              {"op":"transform_entity","entity":"@block","rotation":[0,0.25,0],"scale":[2,3,4]},
              {"op":"create_door_course","ref":"course"},
              {"op":"set_door_property","entity":"@course.switch","member":"SoundPath","value":"Assets/Imported/bell.wav"}
            ]}
            """;
        var Preview=Editing.PreviewAiPlan(Scene,"root",Assets,Response);
        var Draft=Scene with{Text=Preview.Text};
        var Block=Assert.Single(Editing.Outline(Draft),Entry=>Entry.Name=="Block");
        var Elements=Editing.Inspect(Draft,Block.Id)["components"]!.AsArray();
        Assert.Equal("Assets/Imported/block.glb",(string?)Elements[1]!["members"]!["AssetPath"]);
        Assert.Equal(3m,(decimal)Elements[0]!["members"]!["Position"]!["R"]!);
        Assert.Equal(.25m,(decimal)Elements[0]!["members"]!["Rotation"]!["EulerRuf"]!["U"]!);
        Assert.Equal(4m,(decimal)Elements[0]!["members"]!["Scale"]!["F"]!);
        var Switch=Editing.Inspect(Draft,Preview.Selection!);
        var Members=Assert.Single(Switch["components"]!.AsArray(),Item=>(string?)Item?["type"]==Editing.DoorSwitchType)!["members"];
        Assert.Equal("Assets/Imported/bell.wav",(string?)Members?["SoundPath"]);
    }

    [Fact,Trait("Category","Unit")]
    public void LargeScenePrioritizesSelectionNamedNodesAndRequestedAsset(){
        var Children=Enumerable.Range(0,430).Select(Index=>new{id=$"node{Index}",name=$"Object {Index}"});
        var Large=Scene with{Text=JsonSerializer.Serialize(new{root=new{id="root",name="Room",children=Children}})};
        var Assets=Enumerable.Range(0,230).Select(Index=>new AiSceneAsset($"Assets/model-{Index}.glb",$"Mesh {Index}","mesh")).ToArray();
        var Request=Editing.DescribeAiRequest(Large,"node429",Assets,"Object 425 の隣に Assets/model-229.glb を配置して。");
        using var Context=JsonDocument.Parse(Request[(Request.LastIndexOf('\n')+1)..]);
        var Root=Context.RootElement;
        Assert.True(Root.GetProperty("nodesTruncated").GetBoolean());
        Assert.True(Root.GetProperty("assetsTruncated").GetBoolean());
        Assert.Equal("node429",Root.GetProperty("nodes")[0].GetProperty("id").GetString());
        Assert.Contains(Root.GetProperty("nodes").EnumerateArray(),Node=>Node.GetProperty("id").GetString()=="node425");
        Assert.Equal("Assets/model-229.glb",Root.GetProperty("assets")[0].GetProperty("Path").GetString());
    }
}
