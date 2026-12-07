namespace AIGameEngine.Tests;
using AIGameEngine.Authoring;
public sealed partial class SceneEditing{
    [Fact,Trait("Category","Unit")]public void HierarchicalPartsAllocateFreshChildIdsAndValidateNestedReferences(){
        var Scene=new Document("Scenes/Level.json","""{"root":{"id":"root","name":"Level","children":[]}}""","r0");
        var Part=new Document("Parts/Course.part.json",
            """{"version":2,"name":"Course","components":[],"children":[{"name":"Checkpoint","components":[{"type":"Test.Marker","members":{"Number":1}}]}]}""","r0");
        var First=global::AIGameEngine.Authoring.SceneEditing.PlacePart(Scene,Part);
        var Second=global::AIGameEngine.Authoring.SceneEditing.PlacePart(Scene with{Text=First.Text},Part);
        var Nodes=global::AIGameEngine.Authoring.SceneEditing.Outline(Scene with{Text=Second.Text});
        var Markers=Nodes.Where(Node=>Node.Name=="Checkpoint").ToArray();
        Assert.Equal(2,Markers.Length);
        Assert.NotEqual(Markers[0].Id,Markers[1].Id);
        Assert.True(Markers.Select(Node=>Node.Parent).ToHashSet().SetEquals([First.Id,Second.Id]));
        Assert.Throws<InvalidDataException>(()=>global::AIGameEngine.Authoring.SceneEditing.PlacePart(Scene,
            Part with{Text=Part.Text.Replace("\"Number\":1","\"TargetNodeId\":\"missing\"",StringComparison.Ordinal)}));
        Assert.Throws<InvalidDataException>(()=>global::AIGameEngine.Authoring.SceneEditing.PlacePart(Scene,
            Part with{Text=Part.Text.Replace("Test.Marker","AIGameEngine.Entities.Transform",StringComparison.Ordinal)}));
    }
    [Fact,Trait("Category","Unit")]public void CapturedPartsRemapReferencesBetweenTheirOwnChildren(){
        var Scene=new Document("Scenes/Room.json","""
            {"root":{"id":"root","name":"Room","children":[{"id":"group","name":"Puzzle","components":[],"children":[
                {"id":"switch","name":"Switch","components":[{"type":"Test.Switch","members":{"TargetNodeId":"door"}}]},
                {"id":"door","name":"Door","components":[]}
            ]}]}}
            ""","r0");
        var Text=global::AIGameEngine.Authoring.SceneEditing.CapturePart(Scene,"group");
        var Part=new Document("Parts/Puzzle.part.json",Text,"p0");
        var First=global::AIGameEngine.Authoring.SceneEditing.PlacePart(Scene,Part);
        var Second=global::AIGameEngine.Authoring.SceneEditing.PlacePart(Scene with{Text=First.Text},Part);
        var Level=Scene with{Text=Second.Text};
        var Nodes=global::AIGameEngine.Authoring.SceneEditing.Outline(Level);
        AssertLink(First.Id);
        AssertLink(Second.Id);
        Assert.Throws<InvalidDataException>(()=>global::AIGameEngine.Authoring.SceneEditing.CapturePart(Scene,"switch"));
        void AssertLink(string Group){
            var Door=Assert.Single(Nodes,Node=>Node.Parent==Group&&Node.Name=="Door");
            var Switch=Assert.Single(Nodes,Node=>Node.Parent==Group&&Node.Name=="Switch");
            Assert.NotEqual("door",Door.Id);
            Assert.Equal(Door.Id,(string?)global::AIGameEngine.Authoring.SceneEditing.Inspect(Level,Switch.Id)["components"]![0]!["members"]!["TargetNodeId"]);
        }
    }
}
