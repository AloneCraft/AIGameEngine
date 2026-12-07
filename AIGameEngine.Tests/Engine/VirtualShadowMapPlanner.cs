using System.Numerics;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
namespace AIGameEngine.Tests;
using AIGameEngine.Engine;
public sealed class VirtualShadowMapPlanner{
    [Fact,Trait("Category","Unit")]public void PlannerDistinguishesPagesWaitingForDepthFromUnallocatedPages(){
        var Planner=new Engine.Rendering.VirtualShadowMapPlanner();
        int Level=Engine.Rendering.VirtualShadowMapPlanner.LevelCount-1;
        var Caster=new VirtualShadowBounds(1,new(90,0,90),new(110,3,110),true,true);
        var Light=Vector3.UnitY;
        var A=Engine.Rendering.VirtualShadowMapPlanner.PageOf(Level,new(100,0,100),default,Light);
        var B=A with{X=A.X+1};
        var C=A with{X=A.X+2};
        var D=A with{X=A.X+3};
        Planner.Plan(default,Vector3.Zero,Light,[Caster],[A,B,C],4);
        Assert.Equal(3,Planner.Statistics.Ready);
        Planner.Plan(default,Vector3.Zero,Light,[Caster with{Deforming=true}],[A,B,C,D],4,0);
        var Pending=Planner.Statistics;
        Assert.Equal(4,Pending.Requested);
        Assert.Equal(3,Pending.Resident);
        Assert.Equal(2,Pending.Ready);
        Assert.Equal(1,Pending.AwaitingRefresh);
        Assert.Equal(1,Pending.Missing);
        Assert.Equal(2,Pending.Unavailable);
        Assert.Equal(2,Planner.PageTable.ToArray().Count(Slot=>Slot!=0));
        Planner.Plan(default,Vector3.Zero,Light,[Caster],[A,B,C,D],4,2);
        Assert.Equal(4,Planner.Statistics.Ready);
        Assert.Equal(0,Planner.Statistics.Unavailable);
    }
    [Fact,Trait("Category","Unit")]public void EarlierNewRequestCannotEvictAnAlreadyResidentRequestInTheSameFrame(){
        var Planner=new Engine.Rendering.VirtualShadowMapPlanner();
        int Level=Engine.Rendering.VirtualShadowMapPlanner.LevelCount-1;
        var Keep=new VirtualShadowPageKey(Level,1,0);
        var EarlierNewRequest=new VirtualShadowPageKey(Level,0,0);
        Planner.Plan(default,Vector3.Zero,Vector3.UnitY,[],[Keep],1);
        Planner.Plan(default,Vector3.Zero,Vector3.UnitY,[],[EarlierNewRequest,Keep],1,1);
        Assert.Empty(Planner.PagesToRender);
        Assert.Equal(1,Planner.Statistics.Reused);
        Assert.Equal(1,Planner.Statistics.Missing);
    }
    [Fact,Trait("Category","Unit")]public void FinePagesRefreshOnTheLastSubMillimeterStep(){
        var Planner=new Engine.Rendering.VirtualShadowMapPlanner();
        var Light=Vector3.UnitZ;
        var Center=new Vector3(1023.49f,2.1f,1026.46f);
        var Extent=new Vector3(.15f,.15f,.15f);
        var Fine=Engine.Rendering.VirtualShadowMapPlanner.PageOf(3,Center,default,Light);
        var Coarse=Engine.Rendering.VirtualShadowMapPlanner.PageOf(8,Center,default,Light);
        void Plan(Vector3 Position,params VirtualShadowPageKey[]Requests){
            var Caster=new VirtualShadowBounds(1,Position-Extent,Position+Extent,true,true);
            Planner.Plan(default,Center,Light,[Caster],Requests,8);
        }
        Plan(Center,Fine,Coarse);
        Plan(Center+new Vector3(.00012f,0,0),Fine,Coarse);
        Assert.Empty(Planner.PagesToRender);
        var Stopped=Center+new Vector3(.00085f,0,0);
        Plan(Stopped,Coarse);
        Assert.Contains(Planner.PagesToRender,Page=>Page.Key==Coarse);
        Assert.DoesNotContain(Planner.PagesToRender,Page=>Page.Key==Fine);
        Plan(Stopped,Fine,Coarse);
        Assert.Contains(Planner.PagesToRender,Page=>Page.Key==Fine);
        Plan(Stopped,Fine,Coarse);
        Assert.Empty(Planner.PagesToRender);
    }
    [Fact,Trait("Category","Unit")]public void SlowCasterMovesItsShadowAndClearsItsOldPosition(){
        const float HalfWidth=.003f;
        var Window=new Engine.Rendering.VirtualShadowPageWindow();
        var CentersInAtlas=new float[Engine.Rendering.VirtualShadowPageWindow.Capacity];
        void Render(float Center){
            var Caster=new VirtualShadowBounds(1,new(Center-HalfWidth,0,-HalfWidth),new(Center+HalfWidth,1.8f,HalfWidth),true,true);
            Window.Plan(default,Vector3.Zero,Vector3.UnitY,1,.001f,[Caster],0);
            foreach(var Page in Window.PagesToRender){CentersInAtlas[Page.PhysicalIndex]=Center;}
        }
        bool SamplesShadow(float X){
            var P=Vector3.Transform(new Vector3(X,0,0),Window.Projection);
            int I=(int)((P.X*.5f+.5f)*Engine.Rendering.VirtualShadowPageWindow.Side);
            int J=(int)((P.Y*.5f+.5f)*Engine.Rendering.VirtualShadowPageWindow.Side);
            int Slot=Window.PageSlots[J*Engine.Rendering.VirtualShadowPageWindow.Side+I];
            Assert.InRange(Slot,1,Engine.Rendering.VirtualShadowPageWindow.Capacity);
            return MathF.Abs(X-CentersInAtlas[Slot-1])<HalfWidth;
        }
        Render(0);
        for(int I=0;I<5;I++){
            float 選んだ値;
            if(I%2==0){
                選んだ値=.0003f;
            }else{
                選んだ値=-.0003f;
            }
            Render(選んだ値);
            Assert.Empty(Window.PagesToRender);
        }
        Assert.True(SamplesShadow(0));
        for(int I=1;I<=60;I++){Render(I*.0004f);}
        Assert.True(SamplesShadow(.024f));
        Assert.False(SamplesShadow(0));
        Render(.024f);
        Assert.Empty(Window.PagesToRender);
    }
}
