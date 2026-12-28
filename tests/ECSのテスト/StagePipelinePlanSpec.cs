using AIGameEngine.Rendering;
using AIGameEngine.Rendering.Pipeline;

namespace AIGameEngine.ECSのテスト;

public sealed class StagePipelinePlanSpec {
    [Fact]
    public void BuildPopulatesRealResourceDimensionsInRenderGraph(){
        var Inputs=new StageFrameInputs(
            RenderPresentationMode.Lit,
            HasSelection:false,
            ShadowComparison:false,
            Atmosphere:true,
            AutoExposure:true,
            Hold:StageSceneHold.None,
            RenderWidth:1280,
            RenderHeight:720,
            OutputWidth:1920,
            OutputHeight:1080,
            ShadowAtlasSize:4096);
        var Plan=StagePipelinePlanner.Build(new StagePipelinePlanKey(Inputs,Capture:false));
        Assert.Same(Plan,StagePipelinePlanner.Build(new StagePipelinePlanKey(Inputs,Capture:false)));

        var Resources=Plan.Graph.Resources.ToDictionary(Resource=>Resource.Name,StringComparer.Ordinal);
        Assert.Equal((1280u,720u,"rgba16f"),(Resources["HdrColor"].Descriptor.Width,Resources["HdrColor"].Descriptor.Height,Resources["HdrColor"].Descriptor.Format));
        Assert.Equal((1280u,720u,"r32f"),(Resources["SceneDistance"].Descriptor.Width,Resources["SceneDistance"].Descriptor.Height,Resources["SceneDistance"].Descriptor.Format));
        Assert.Equal((1280u,720u,"d32"),(Resources["Depth"].Descriptor.Width,Resources["Depth"].Descriptor.Height,Resources["Depth"].Descriptor.Format));
        Assert.Equal((1920u,1080u,"rgba8"),(Resources["BackBuffer"].Descriptor.Width,Resources["BackBuffer"].Descriptor.Height,Resources["BackBuffer"].Descriptor.Format));
        Assert.Equal((4096u,4096u,"d32"),(Resources["ShadowAtlas"].Descriptor.Width,Resources["ShadowAtlas"].Descriptor.Height,Resources["ShadowAtlas"].Descriptor.Format));
        Assert.NotEmpty(Plan.Graph.Transitions);
    }

    [Fact]
    public void BuildHeldSceneUsesOutputDimensionsAndMinimalPasses(){
        var Inputs=new StageFrameInputs(
            RenderPresentationMode.Lit,
            HasSelection:false,
            ShadowComparison:false,
            Atmosphere:false,
            AutoExposure:false,
            Hold:StageSceneHold.Show,
            RenderWidth:640,
            RenderHeight:360,
            OutputWidth:1280,
            OutputHeight:720);
        var Plan=StagePipelinePlanner.Build(new StagePipelinePlanKey(Inputs,Capture:true));
        Assert.Contains(StagePass.HeldScene,Plan.Passes);
        Assert.Contains(StagePass.Capture,Plan.Passes);
        Assert.DoesNotContain(StagePass.MainPass,Plan.Passes);
        var Resources=Plan.Graph.Resources.ToDictionary(Resource=>Resource.Name,StringComparer.Ordinal);
        Assert.Equal((1280u,720u),(Resources["HeldScene"].Descriptor.Width,Resources["HeldScene"].Descriptor.Height));
        Assert.Equal((1280u,720u),(Resources["BackBuffer"].Descriptor.Width,Resources["BackBuffer"].Descriptor.Height));
    }
}
