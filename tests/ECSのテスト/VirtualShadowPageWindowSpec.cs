using System.Numerics;
using CSharpGameEngine.Rendering;

namespace CSharpGameEngine.Entities.Tests;

public sealed class VirtualShadowPageWindowSpec {
    [Fact]
    public void WideViewKeepsDetailPagesFinerThanTheSceneMap(){
        const float CoarseTexelMeters=.04f;
        var Window=new VirtualShadowPageWindow();
        var Light=Vector3.Normalize(new Vector3(.3f,1,.6f));
        VirtualShadowBounds[] Casters=[new(1,new Vector3(-1),new Vector3(1),true,true)];

        Window.Plan(default,Vector3.Zero,Light,75,.005f,Casters);
        var WideTexelMeters=TexelWidth(Window.Projection);
        Assert.True(WideTexelMeters>CoarseTexelMeters);

        var MaximumLevel=VirtualShadowMapPlanner.LevelForFootprint(CoarseTexelMeters);
        Window.Plan(default,Vector3.Zero,Light,75,.005f,Casters,MaximumLevel);
        Assert.True(TexelWidth(Window.Projection)<CoarseTexelMeters);
        Assert.Contains(Window.PagesToRender,Page=>Page.Key.Level==MaximumLevel);
        var Outside=Vector3.Transform(new Vector3(100,0,0),Window.Projection);
        Assert.True(MathF.Max(MathF.Abs(Outside.X),MathF.Abs(Outside.Y))>1);
    }

    private static float TexelWidth(in Matrix4x4 Projection)=>
        2/(new Vector3(Projection.M11,Projection.M21,Projection.M31).Length()*
            VirtualShadowPageWindow.Side*VirtualShadowPageWindow.PageTexels);

    [Fact]
    public void FocusedPagesShareTheAtlasAndKeepTheOriginalOuterProjection(){
        var Window=new VirtualShadowPageWindow();
        var Light=Vector3.Normalize(new Vector3(.3f,1,.6f));
        VirtualShadowBounds[] Casters=[new(1,new(-1),new(1),true,true)];
        var Receiver=new Vector3(.037f,.014f,-.023f);
        Window.Plan(default,Vector3.Zero,Light,75,.005f,Casters,5);
        var Before=Window.Projection;
        var OuterSlots=Window.PageSlots.ToArray();
        Assert.All(OuterSlots,Entry=>Assert.InRange(Entry,1,VirtualShadowPageWindow.Capacity));
        Assert.Equal(-1,Window.DetailBias);
        for(var Frame=0;Frame<3;Frame++){
            Window.Plan(default,Vector3.Zero,Light,75,.005f,Casters,5,Receiver,2);
            Assert.Equal(Before,Window.Projection);
            Assert.Equal(OuterSlots,Window.PageSlots.ToArray());
        }
        Assert.Empty(Window.PagesToRender);
        var DetailSlots=Window.DetailPageSlots.ToArray();
        Assert.All(DetailSlots,Entry=>Assert.InRange(Entry,1,VirtualShadowPageWindow.Capacity));
        Assert.Equal(52,OuterSlots.Concat(DetailSlots).Distinct().Count());
        Assert.InRange(Vector3.Transform(Receiver,Window.DetailProjection).X,-1f,1f);
        Assert.Empty(OuterSlots.Intersect(DetailSlots));
        Window.Plan(default,Vector3.Zero,Light,75,.005f,Casters,5,Receiver,5);
        Assert.Equal(-1,Window.DetailBias);
        Assert.All(Window.DetailPageSlots.ToArray(),Entry=>Assert.Equal(0,Entry));
        Assert.Equal(Before,Window.Projection);
    }

    [Fact,Trait("Category","Unit")]
    public void 正投影の受影点は奥行きによらず画素の大きさが同じ(){
        // 縦 12 m を 600 点で描くので、1 点は 2 cm。光が正面から当たるので、光の平面でも 2 cm になる。
        foreach(var Distance in new[]{1f,10f,90f}){
            Assert.True(VirtualShadowReceiverPixels.TrySelect(800,600,4f/3,0,.04f,100,-Vector3.UnitZ,
                (Vector3 Origin,Vector3 Ray,float Near,float Far,out float Depth)=>{Depth=Distance;return Ray==Vector3.UnitZ;},
                out var Center,out var Footprint,out _,OrthographicSize:12));
            Assert.Equal(new Vector3(.01f,-.01f,Distance),Center,(A,B)=>Vector3.Distance(A,B)<1e-5f);
            Assert.Equal(.02f,Footprint,1e-5f);
        }
    }

    [Theory]
    [InlineData(.30f)]
    [InlineData(.95f)]
    [InlineData(1.7f)]
    public void ReceiverFootprintFollowsRasterSizeAndIsInvariantUnderHandedness(float Fov){
        static bool Plane(Vector3 Origin,Vector3 Ray,float Near,float Far,out float Depth){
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
