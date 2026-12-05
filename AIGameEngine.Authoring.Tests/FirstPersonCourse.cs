using CgeFirstPerson;
namespace AIGameEngine.Authoring.Tests;
[CollectionDefinition("Course storage",DisableParallelization=true)]
public sealed class CourseStorageCollection{}
[Collection("Course storage")]
public sealed class FirstPersonCourse{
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
    [Theory,Trait("Category","Unit")][InlineData(1,2)][InlineData(2,1)]public void OverlappingCheckpointsAcceptBothOrdersAndIgnoreReentry(int First,int Second){
        var Course=new CheckpointCourse{RequiredCount=2};
        var Center=Logical.Vector3.Zero;
        var Extents=Logical.Vector3.One;
        var Edge=new Logical.Vector3(1,-1,1);
        Assert.False(Course.ExitOpen);
        Assert.False(Course.TryCollect(First,new Logical.Vector3(1,-1,2),Center,Extents));
        Assert.True(Course.TryCollect(First,Edge,Center,Extents));
        Assert.False(Course.TryCollect(First,Edge,Center,Extents));
        Assert.Equal(1,Course.Count);
        Assert.False(Course.ExitOpen);
        Assert.True(Course.TryCollect(Second,Edge,Center,Extents));
        Assert.True(Course.ExitOpen);
        Assert.False(Course.TryCollect(Second,Center,Center,Extents));
        Assert.Equal(2,Course.Count);
    }
    [Fact,Trait("Category","Integration")]public void SaveImmediatelyAfterPickupThenLoadNewLoad(){
        const string Setting="CGE_GAME_SAVE_DIRECTORY";
        var Previous=Environment.GetEnvironmentVariable(Setting);
        var Root=Path.Combine(AppContext.BaseDirectory,"course-progress-"+Guid.NewGuid().ToString("N"));
        var Slot=Path.Combine(Root,"CgeFirstPerson.checkpoint-course");
        var PathName=Path.Combine(Slot,"progress.msgpack");
        try{
            Environment.SetEnvironmentVariable(Setting,Root);
            var Store=new CourseProgressStore();
            var Course=new CheckpointCourse{RequiredCount=2};
            Assert.False(Store.Load(ref Course));
            Assert.True(Course.TryCollect(2,Logical.Vector3.Zero,Logical.Vector3.Zero,Logical.Vector3.One));
            Store.Save(Course);
            Assert.Null(Store.Error);
            Assert.Equal(new byte[]{0x93,1,2,0xc2},File.ReadAllBytes(PathName));
            var New=new CheckpointCourse{RequiredCount=2};
            Assert.True(new CourseProgressStore().Load(ref New));
            Assert.Equal(2,New.CollectedMask);
            Assert.False(New.TryCollect(2,Logical.Vector3.Zero,Logical.Vector3.Zero,Logical.Vector3.One));
            New=new CheckpointCourse{RequiredCount=1};
            Assert.Equal(0,New.Count);
            Assert.True(Store.Load(ref New));
            Assert.True(New.ExitOpen);
            Assert.Equal(1,New.RequiredCount);
            File.WriteAllBytes(PathName,[0x93,1,4,0xc3]);
            Assert.False(Store.Load(ref New));
            Assert.NotNull(Store.Error);
            Assert.Equal(2,New.CollectedMask);
        }finally{
            Environment.SetEnvironmentVariable(Setting,Previous);
            if(File.Exists(PathName)){File.Delete(PathName);}
            if(Directory.Exists(Slot)){Directory.Delete(Slot);}
            if(Directory.Exists(Root)){Directory.Delete(Root);}
        }
    }
}
