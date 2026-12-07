namespace AIGameEngine.Tests;
public sealed class CheckpointCourse{
    [Theory,Trait("Category","Unit")][InlineData(1,2)][InlineData(2,1)]public void OverlappingCheckpointsAcceptBothOrdersAndIgnoreReentry(int First,int Second){
        var Course=new CgeFirstPerson.CheckpointCourse{RequiredCount=2};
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
}
