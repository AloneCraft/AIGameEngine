using System.Numerics;
using CSharpGameEngine.Rendering;

namespace CSharpGameEngine.Entities.Tests;

public sealed class VirtualShadowMovementSpec {
    [Fact]
    public void SlowCasterMovesItsShadowAndClearsItsOldPosition(){
        const float HalfWidth=.003f;
        var Window=new VirtualShadowPageWindow();
        var CentersInAtlas=new float[VirtualShadowPageWindow.Capacity];

        void Render(float Center){
            var Caster=new VirtualShadowBounds(1,new(Center-HalfWidth,0,-HalfWidth),new(Center+HalfWidth,1.8f,HalfWidth),true,true);
            Window.Plan(default,Vector3.Zero,Vector3.UnitY,1,.001f,[Caster],0);
            foreach(var Page in Window.PagesToRender){CentersInAtlas[Page.PhysicalIndex]=Center;}
        }
        bool SamplesShadow(float X){
            var P=Vector3.Transform(new Vector3(X,0,0),Window.Projection);
            int I=(int)((P.X*.5f+.5f)*VirtualShadowPageWindow.Side);
            int J=(int)((P.Y*.5f+.5f)*VirtualShadowPageWindow.Side);
            int Slot=Window.PageSlots[J*VirtualShadowPageWindow.Side+I];
            Assert.InRange(Slot,1,VirtualShadowPageWindow.Capacity);
            return MathF.Abs(X-CentersInAtlas[Slot-1])<HalfWidth;
        }

        Render(0);
        for(int I=0;I<5;I++){
            Render(I%2==0?.0003f:-.0003f);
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
