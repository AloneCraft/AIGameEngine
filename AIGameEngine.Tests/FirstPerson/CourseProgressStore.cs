namespace AIGameEngine.Tests;
public sealed class CourseProgressStore{
    [Fact,Trait("Category","Integration")]public void SaveImmediatelyAfterPickupThenLoadNewLoad(){
        const string Setting="CGE_GAME_SAVE_DIRECTORY";
        var Previous=Environment.GetEnvironmentVariable(Setting);
        var Root=Path.Combine(AppContext.BaseDirectory,"course-progress-"+Guid.NewGuid().ToString("N"));
        var Slot=Path.Combine(Root,"CgeFirstPerson.checkpoint-course");
        var PathName=Path.Combine(Slot,"progress.msgpack");
        try{
            Environment.SetEnvironmentVariable(Setting,Root);
            var Store=new CgeFirstPerson.CourseProgressStore();
            var Course=new CgeFirstPerson.CheckpointCourse{RequiredCount=2};
            Assert.False(Store.Load(ref Course));
            Assert.True(Course.TryCollect(2,Logical.Vector3.Zero,Logical.Vector3.Zero,Logical.Vector3.One));
            Store.Save(Course);
            Assert.Null(Store.Error);
            Assert.Equal(new byte[]{0x93,1,2,0xc2},File.ReadAllBytes(PathName));
            var New=new CgeFirstPerson.CheckpointCourse{RequiredCount=2};
            Assert.True(new CgeFirstPerson.CourseProgressStore().Load(ref New));
            Assert.Equal(2,New.CollectedMask);
            Assert.False(New.TryCollect(2,Logical.Vector3.Zero,Logical.Vector3.Zero,Logical.Vector3.One));
            New=new CgeFirstPerson.CheckpointCourse{RequiredCount=1};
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
