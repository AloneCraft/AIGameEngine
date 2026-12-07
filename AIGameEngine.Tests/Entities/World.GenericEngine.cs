using Fixed192=AIGameEngine.Numerics.FixedScalar<AIGameEngine.Numerics.Q96_96>;
using AIGameEngine.Contracts;
namespace AIGameEngine.Tests;
using AIGameEngine.Entities;
public sealed partial class World{
    [Fact,Trait("Category","Unit")]public void RenderingReadsEcsPositionsBeforeRoundingToSinglePrecision(){
        using var Single=new Engine<float>();
        using var Double=new Engine<double>();
        using var Wide=new Engine<Fixed192>();
        float LocalOrigin=1024f;
        double DistantOrigin=Math.ScaleB(1d,41);
        var FixedOrigin=Fixed192.FromInt64(1L<<60);
        var FixedOffset=new Fixed192(new(1UL<<63,0,0));
        var A=Single.World.Create(new Space<float>.Position(LocalOrigin+.125f,0f,0f));
        var B=Double.World.Create(new Space<double>.Position(DistantOrigin+.125d,0d,0d));
        var C=Wide.World.Create(new Space<Fixed192>.Position(FixedOrigin+FixedOffset,default,default));
        Assert.True(Single.TryProjectPositionRelativeTo<FloatingPointMath<float>>(A,new(LocalOrigin,0f,0f),out var RelativeA));
        Assert.True(Double.TryProjectPositionRelativeTo<FloatingPointMath<double>>(B,new(DistantOrigin,0d,0d),out var RelativeB));
        Assert.True(Wide.TryProjectPositionRelativeTo<Fixed192>(C,new(FixedOrigin,default,default),out var RelativeC));
        Assert.Equal(.125f,RelativeA.X);
        Assert.Equal(.125f,RelativeB.X);
        Assert.Equal(MathF.ScaleB(1f,-33),RelativeC.X);
    }
    [Fact,Trait("Category","Unit")]public void StandaloneLogicalEngineReadsTheGamesAuthoritativeTransform(){
        using var Engine=new Engine<LogicalScalar>();
        var R=LogicalScalar.FromInt64(1L<<26)+LogicalScalar.FromRatio(1,65536);
        var Pose=new Entities.Transform{Position=new(R,-LogicalScalar.One,LogicalScalar.One)};
        var Entity=Engine.World.Create(Pose);
        Engine.Update(1,60);
        Assert.True(Engine.TryGetPosition(Entity,out var Position));
        Assert.Equal(R,Position.R);
        Assert.Equal(Pose.Position.U,Position.U);
        Assert.Equal(Pose.Position.F,Position.F);
        var Frame=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000201");
        Pose.Frame=Frame;
        Assert.True(Engine.World.TrySetComponent(Entity,Pose));
        Assert.True(Engine.TryGetTransform(Entity,out var Local,out var ReadFrame));
        Assert.Equal(Frame,ReadFrame);
        Assert.Equal(R,Local.Position.R);
        Local.Position.F=LogicalScalar.FromInt64(-7);
        Local.Rotation=new(0,1,0,0);
        Local.Scale=new(2,3,4);
        Assert.True(Engine.TrySetTransform(Entity,Local));
        Assert.True(Engine.World.TryGetComponent(Entity,out Entities.Transform Updated));
        Assert.Equal(Frame,Updated.Frame);
        Assert.Equal(new Logical.Vector3(R,-LogicalScalar.One,-7),Updated.Position);
        Assert.Equal(new LogicalQuaternion(0,1,0,0),Updated.Rotation);
        Assert.Equal(new Logical.Vector3(2,3,4),Updated.Scale);
    }
    [Fact,Trait("Category","Unit")]public void PackedTransformSuppliesPositionWithoutASeparatePositionComponent(){
        using var Engine=new Engine<long>();
        var Origin=(1L<<60)+1;
        var Entity=Engine.World.Create(new Space<long>.Transform(new(Origin,-2,3),new(0,0,0,1),new(2,2,2)));
        Assert.True(Engine.TryGetPosition(Entity,out var Before));
        Assert.Equal(Origin,Before.R);
        Engine.Update(1,60);
        Assert.True(Engine.TryGetPosition(Entity,out var After));
        Assert.Equal(Origin+1,After.R);
        Assert.Equal(-2L,After.U);
        Assert.True(Engine.TryGetTransform(Entity,out var Packed,out var Frame));
        Assert.Equal(ReferenceFrameId.Root,Frame);
        Assert.Equal(Origin+1,Packed.Position.R);
        Packed.Rotation=new(0,1,0,0);
        Packed.Scale=new(3,4,5);
        Assert.True(Engine.TrySetTransform(Entity,Packed));
        Assert.True(Engine.World.TryGetComponent(Entity,out Space<long>.Transform Stored));
        Assert.Equal(1L,Stored.Rotation.U);
        Assert.Equal(5L,Stored.Scale.F);
        var Other=Engine.World.Create(new Space<double>.Position(10,0,0));
        Assert.False(Engine.TryGetPosition(Other,out var Missing));
        Assert.Equal(default,Missing);
        Assert.False(Engine.TryGetTransform(Other,out var MissingTransform,out var MissingFrame));
        Assert.Equal(default,MissingTransform);
        Assert.Equal(default,MissingFrame);
        Assert.False(Engine.TrySetTransform(Other,Packed));
        Assert.True(Engine.World.TryGetComponent(Other,out Space<double>.Position Unchanged));
        Assert.Equal(10d,Unchanged.R);
    }
    [Fact,Trait("Category","Unit")]public void EnginesAdvanceTheirOwnWorldAndRetainIndependentSystemState(){
        using var Single=new Engine<float>();
        using var Double=new Engine<double>(120);
        using var Wide=new Engine<Fixed192>(30);
        var SingleEntity=Single.World.Create(new Space<float>.Position());
        var DoubleEntity=Double.World.Create(new Space<double>.Position(10d,0,0));
        var WideEntity=Wide.World.Create(new Space<Fixed192>.Position(Fixed192.FromInt64(1L<<56),default,default));
        Single.Update(1,120);
        Double.Update(1,120);
        Wide.Update(4,120);
        Assert.Equal(0UL,Single.FixedTick);
        Assert.Equal(1UL,Double.FixedTick);
        Assert.Equal(1UL,Wide.FixedTick);
        Assert.True(Double.TryGetPosition(DoubleEntity,out var DoublePosition));
        Assert.Equal(11d,DoublePosition.R);
        Assert.True(Wide.TryGetPosition(WideEntity,out var WidePosition));
        Assert.Equal(new Fixed192(new(1,0,1L<<24)),WidePosition.R);
        Double.PauseSimulation();
        Double.Update(1,120);
        Single.Update(1,120);
        Assert.Equal(1UL,Single.FixedTick);
        Assert.Equal(1UL,Double.FixedTick);
        Assert.True(Single.TryGetPosition(SingleEntity,out var SinglePosition));
        Assert.Equal(1f,SinglePosition.R);
        Wide.Dispose();
        Double.ResumeSimulation();
        Double.Update(1,120);
        Assert.Equal(2UL,Double.FixedTick);
        Assert.True(Double.TryGetPosition(DoubleEntity,out DoublePosition));
        Assert.Equal(13d,DoublePosition.R);
        Assert.Throws<ObjectDisposedException>(()=>Wide.Update(4,120));
    }
}
[RunsAfter(typeof(SnapshotSpaceSpawn))]
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct GenericEnginePositionSystem:ISystem{
    private int DoubleUpdates;
    public void Spawn(ref Entities.Transform Pose){}
    public bool Update(Entity Entity,ref Space<long>.Transform Transform,ref State State){
        Transform.Position.R++;
        return true;
    }
    public bool Update(Entity Entity,ref Space<float>.Position Position,ref State State){
        Position.R+=1f;
        return true;
    }
    public bool Update(Entity Entity,ref Space<double>.Position Position,ref State State){
        Position.R+=++this.DoubleUpdates;
        return true;
    }
    public bool Update(Entity Entity,ref Space<Fixed192>.Position Position,ref State State){
        if(Fixed192.TryAdd(Position.R,new(new(1,0,0)),out var Value)){Position.R=Value;}
        return true;
    }
}
