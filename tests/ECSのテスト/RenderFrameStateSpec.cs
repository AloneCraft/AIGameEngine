using CSharpGameEngine.Rendering.Server;
using Xunit;

public sealed class RenderFrameStateSpec{
    [Fact]
    public void Reset(){
        var Frame=new RenderFrameState(0);
        Assert.True(Frame.IsEmpty);
        Frame.RecordEffects(null);
        Assert.False(Frame.IsEmpty);
        Frame.Reset();
        Assert.True(Frame.IsEmpty);
        Frame.RecordGpuEffects([],[]);
        Assert.False(Frame.IsEmpty);
        Frame.Reset();
        Assert.True(Frame.IsEmpty);
    }
}
