using Fixed192=CSharpGameEngine.Numerics.FixedScalar<CSharpGameEngine.Numerics.Q96_96>;

namespace CSharpGameEngine.Entities.Tests;

public sealed class GenericEngineSpec {
    [Fact]
    public void StandaloneLogicalEngineReadsTheGamesAuthoritativeTransform(){
        using var Engine=new Engine<LogicalScalar>();
        var R=LogicalScalar.FromInt64(1L<<26)+LogicalScalar.FromRatio(1,65536);
        var Pose=new Transform {Position=new(R,-LogicalScalar.One,LogicalScalar.One)};
        var Entity=Engine.World.Create(Pose);
        Engine.Update(1,60);
        Assert.True(Engine.TryGetPosition(Entity,out var Position));
        Assert.Equal(R,Position.R);
        Assert.Equal(Pose.Position.U,Position.U);
        Assert.Equal(Pose.Position.F,Position.F);
    }

    [Fact]
    public void PackedTransformSuppliesPositionWithoutASeparatePositionComponent(){
        using var Engine=new Engine<long>();
        var Origin=(1L<<60)+1;
        var Entity=Engine.World.Create(new Space<long>.Transform(new(Origin,-2,3),new(0,0,0,1),new(2,2,2)));
        Assert.True(Engine.TryGetPosition(Entity,out var Before));
        Assert.Equal(Origin,Before.R);
        Engine.Update(1,60);
        Assert.True(Engine.TryGetPosition(Entity,out var After));
        Assert.Equal(Origin+1,After.R);
        Assert.Equal(-2L,After.U);
        var Other=Engine.World.Create(new Space<double>.Position(10,0,0));
        Assert.False(Engine.TryGetPosition(Other,out var Missing));
        Assert.Equal(default,Missing);
    }

    [Fact]
    public void EnginesAdvanceTheirOwnWorldAndRetainIndependentSystemState(){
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
internal struct GenericEnginePositionSystem:ISystem {
    private int DoubleUpdates;

    public void Spawn(ref Transform Pose){}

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
