using System.Numerics;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
using AIGameEngine.Engine.Rendering.Pipeline;
namespace AIGameEngine.Tests;
using AIGameEngine.Engine;
public sealed partial class VirtualShadowPageWindow{
    [Fact,Trait("Category","Unit")]public void ColdPortableWindowRendersOnlyPagesPublishedToItsTwoShaderTables(){
        var Window=new Engine.Rendering.VirtualShadowPageWindow();
        Window.Plan(default,Vector3.Zero,Vector3.UnitY,75,.001f,[],10,Vector3.Zero,8);
        var Published=Window.PageSlots.ToArray().Concat(Window.DetailPageSlots.ToArray()).Where(Slot=>Slot!=0).ToHashSet();
        Assert.Equal(Engine.Rendering.VirtualShadowPageWindow.SlotCount+Engine.Rendering.VirtualShadowPageWindow.DetailSlotCount,Published.Count);
        Assert.Equal(Published.Count,Window.PagesToRender.Count);
        Assert.All(Window.PagesToRender,Page=>Assert.Contains(Page.PhysicalIndex+1,Published));
        Assert.False(Window.HasPendingPages);
    }
    [Fact,Trait("Category","Unit")]public void FullPageTableStillPublishesACoarseFallback(){
        var Planner=new Engine.Rendering.VirtualShadowMapPlanner();
        Planner.Plan(default,Vector3.Zero,Vector3.UnitY,[],[new(0,0,0)],2);
        Assert.Collection(Planner.PagesToRender,
            Coarse=>Assert.Equal(Engine.Rendering.VirtualShadowMapPlanner.CoarseRequestLevels,Coarse.Key.Level),
            Fine=>Assert.Equal(0,Fine.Key.Level));
        Assert.Equal(2,Planner.Statistics.Ready);
    }
    [Fact,Trait("Category","Unit")]public void LocalPerspectivePagesPreserveDepthAndMeetInsideTheGutter(){
        var Projection=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/2f,1f,.1f,20f);
        var Left=LocalShadowPages.ProjectionForPage(Projection,0);
        var Right=LocalShadowPages.ProjectionForPage(Projection,1);
        var Boundary=new Vector4(-1.5f,1.75f,-2f,1f);
        var Original=Vector4.Transform(Boundary,Projection);
        var A=Vector4.Transform(Boundary,Left);
        var B=Vector4.Transform(Boundary,Right);
        var Inner=(float)LocalShadowPages.Interior/LocalShadowPages.PhysicalSize;
        Assert.InRange(MathF.Abs(A.X/A.W-Inner),0f,1e-6f);
        Assert.InRange(MathF.Abs(B.X/B.W+Inner),0f,1e-6f);
        Assert.Equal(Original.Z,A.Z);
        Assert.Equal(Original.W,A.W);
        Assert.Equal(Original.Z,B.Z);
        Assert.Equal(Original.W,B.W);
        Assert.Equal(ShadowAtlasTile.FromIndex(1).X+PhysicalShadowAtlasPlan.TileSizePixels-LocalShadowPages.PhysicalSize,
            LocalShadowPages.PhysicalTile(ShadowAtlasTile.FromIndex(1),LocalShadowPages.Count-1).X);
    }
    [Fact,Trait("Category","Unit")]public void WideViewKeepsDetailPagesFinerThanTheSceneMap(){
        const float CoarseTexelMeters=.04f;
        var Window=new Engine.Rendering.VirtualShadowPageWindow();
        var Light=Vector3.Normalize(new Vector3(.3f,1,.6f));
        VirtualShadowBounds[]Casters=[new(1,new Vector3(-1),new Vector3(1),true,true)];
        Window.Plan(default,Vector3.Zero,Light,75,.005f,Casters);
        var WideTexelMeters=TexelWidth(Window.Projection);
        Assert.True(WideTexelMeters>CoarseTexelMeters);
        var MaximumLevel=Engine.Rendering.VirtualShadowMapPlanner.LevelForFootprint(CoarseTexelMeters);
        Window.Plan(default,Vector3.Zero,Light,75,.005f,Casters,MaximumLevel);
        Assert.True(TexelWidth(Window.Projection)<CoarseTexelMeters);
        Assert.Contains(Window.PagesToRender,Page=>Page.Key.Level==MaximumLevel);
        var Outside=Vector3.Transform(new Vector3(100,0,0),Window.Projection);
        Assert.True(MathF.Max(MathF.Abs(Outside.X),MathF.Abs(Outside.Y))>1);
    }
    private static float TexelWidth(in Matrix4x4 Projection)=>
        2/(new Vector3(Projection.M11,Projection.M21,Projection.M31).Length()*
            Engine.Rendering.VirtualShadowPageWindow.Side*Engine.Rendering.VirtualShadowPageWindow.PageTexels);
    [Fact,Trait("Category","Unit")]public void MovedCasterDoesNotExposeStalePagesWhileUpdatesArePending(){
        const float HalfWidth=.12f;
        var Window=new Engine.Rendering.VirtualShadowPageWindow();
        var RenderedCenters=new float[Engine.Rendering.VirtualShadowPageWindow.Capacity];
        var Pending=false;
        var Samples=0;
        for(int Frame=0;Frame<17;Frame++){
            float Center=(Math.Min(Frame,12)-6)*.08f;
            VirtualShadowBounds[]Casters=[new(1,new(Center-HalfWidth,0,-HalfWidth),new(Center+HalfWidth,1.8f,HalfWidth),true,true)];
            Window.Plan(default,Vector3.Zero,Vector3.UnitY,1f,.001f,Casters,10,Vector3.Zero,1);
            Pending|=Window.HasPendingPages;
            foreach(var Page in Window.PagesToRender){RenderedCenters[Page.PhysicalIndex]=Center;}
            // The caster and light define the expected ground shadow at each receiver.
            // Skip tile gutters, where the shader blends adjacent representations.
            for(int I=-35;I<=35;I++){
                var Receiver=new Vector3(I*.0237f+.0019f,0,.0143f);
                int Slot;
                if(Window.DetailBias>=0){
                    Slot=SlotAt(Window.DetailProjection,Window.DetailPageSlots,Engine.Rendering.VirtualShadowPageWindow.DetailSide,Receiver);
                }else{
                    Slot=0;
                }
                if(Slot==0){Slot=SlotAt(Window.Projection,Window.PageSlots,Engine.Rendering.VirtualShadowPageWindow.Side,Receiver);}
                if(Slot==0){continue;}
                bool CurrentShadow=MathF.Abs(Receiver.X-Center)<HalfWidth;
                bool CachedShadow=MathF.Abs(Receiver.X-RenderedCenters[Slot-1])<HalfWidth;
                Assert.True(CurrentShadow==CachedShadow,$"Frame {Frame}, receiver {Receiver}, physical slot {Slot}");
                Samples++;
            }
        }
        Assert.True(Pending);
        Assert.True(Samples>0);
    }
    private static int SlotAt(in Matrix4x4 Projection,ReadOnlySpan<int>Slots,int Side,Vector3 Receiver){
        var Clip=Vector3.Transform(Receiver,Projection);
        float X=(Clip.X*.5f+.5f)*Side,Y=(Clip.Y*.5f+.5f)*Side;
        if(X<0||Y<0||X>=Side||Y>=Side||Clip.Z<0||Clip.Z>1){return 0;}
        float InTileX=X-(int)X,InTileY=Y-(int)Y;
        if(InTileX<.02f||InTileX>.98f||InTileY<.02f||InTileY>.98f){return 0;}
        return Slots[(int)Y*Side+(int)X];
    }
    [Fact,Trait("Category","Unit")]public void FocusedPagesShareTheAtlasAndKeepTheOriginalOuterProjection(){
        var Window=new Engine.Rendering.VirtualShadowPageWindow();
        var Light=Vector3.Normalize(new Vector3(.3f,1,.6f));
        VirtualShadowBounds[]Casters=[new(1,new(-1),new(1),true,true)];
        var Receiver=new Vector3(.037f,.014f,-.023f);
        Window.Plan(default,Vector3.Zero,Light,75,.005f,Casters,5);
        var Before=Window.Projection;
        var OuterSlots=Window.PageSlots.ToArray();
        Assert.All(OuterSlots,Entry=>Assert.InRange(Entry,1,Engine.Rendering.VirtualShadowPageWindow.Capacity));
        Assert.Equal(-1,Window.DetailBias);
        for(var Frame=0;Frame<3;Frame++){
            Window.Plan(default,Vector3.Zero,Light,75,.005f,Casters,5,Receiver,2);
            Assert.Equal(Before,Window.Projection);
            Assert.Equal(OuterSlots,Window.PageSlots.ToArray());
        }
        Assert.Empty(Window.PagesToRender);
        var DetailSlots=Window.DetailPageSlots.ToArray();
        Assert.All(DetailSlots,Entry=>Assert.InRange(Entry,1,Engine.Rendering.VirtualShadowPageWindow.Capacity));
        Assert.Equal(52,OuterSlots.Concat(DetailSlots).Distinct().Count());
        Assert.InRange(Vector3.Transform(Receiver,Window.DetailProjection).X,-1f,1f);
        Assert.Empty(OuterSlots.Intersect(DetailSlots));
        Window.Plan(default,Vector3.Zero,Light,75,.005f,Casters,5,Receiver,5);
        Assert.Equal(-1,Window.DetailBias);
        Assert.All(Window.DetailPageSlots.ToArray(),Entry=>Assert.Equal(0,Entry));
        Assert.Equal(Before,Window.Projection);
    }
    [Theory,Trait("Category","Unit")][InlineData(.30f)][InlineData(.95f)][InlineData(1.7f)]public void ReceiverFootprintFollowsRasterSizeAndIsInvariantUnderHandedness(float Fov){
        static bool Plane(Vector3 Ray,float Near,float Far,out float Depth){
            Depth=10;
            return Depth>=Near&&Depth<=Far;
        }
        var Light=Vector3.Normalize(new Vector3(.2f,.6f,.77f));
        var Mirror=new Vector3(1,1,-1);
        Assert.True(VirtualShadowReceiverPixels.TrySelect(800,600,4f/3,Fov,.04f,100,Light,Plane,out var Center,out var Footprint,out var Level));
        Assert.True(VirtualShadowReceiverPixels.TrySelect(800,600,4f/3,Fov,.04f,100,Light*Mirror,Plane,out var Other,out var Flipped,out var MirroredLevel,false));
        Assert.Equal(Center*Mirror,Other);
        Assert.Equal(Footprint,Flipped);
        Assert.Equal(Level,MirroredLevel);
        Assert.True(VirtualShadowReceiverPixels.TrySelect(1600,1200,4f/3,Fov,.04f,100,Light,Plane,out _,out var Finer,out var FineLevel));
        Assert.InRange(Finer/Footprint,.499f,.501f);
        Assert.Equal(Level-1,FineLevel);
        Assert.False(VirtualShadowReceiverPixels.TrySelect(0,600,4f/3,Fov,.04f,100,Light,Plane,out _,out _,out _));
    }
}
