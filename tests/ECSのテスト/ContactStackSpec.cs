using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Simulation;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>積んだ箱が、支えを失わずに止まって眠ること。</summary>
public sealed class ContactStackSpec {
    [Fact]public void AlignedBoxesStayStacked(){
        foreach(var (Levels,Sleeps) in new[]{(4,true),(10,false)}){
            var World=new DeterministicPhysicsWorld();
            Add(World,1,null,new(0,LogicalScalar.FromRatio(-1,4),0),new(20,LogicalScalar.FromRatio(1,4),20));
            for(var Level=0;Level<Levels;Level++){ Add(World,Level+2,2,new(0,LogicalScalar.FromRatio(1+2*Level,4),0),new(LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,4),LogicalScalar.FromRatio(1,2))); }
            for(var Tick=1UL;Tick<=300;Tick++){ World.Step(Tick); }
            for(var Level=0;Level<Levels;Level++){
                Assert.True(World.TryGetBodyState(new Entity(Level+2,1),out var State));
                Near(0,State.Position.R,0.08);
                Near(0.25+0.5*Level,State.Position.U,0.08);
                Near(0,State.Position.F,0.08);
                if(Sleeps){ Assert.True(State.IsSleeping); }
            }
        }
    }
    [Fact]public void AFlatBoxTouchesTheGroundWithAllFourCornersFromTheFirstTick(){
        var World=new DeterministicPhysicsWorld();
        Add(World,1,null,new(0,-1,0),new(20,1,20));
        Add(World,2,2,new(0,LogicalScalar.FromRatio(1,2),0),new(LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2)));
        var Contacts=new List<PhysicsContactManifold>();
        World.Step(1);
        World.CollectContactManifolds(Contacts);
        Assert.Equal(4,Assert.Single(Contacts).Points.Count);
    }
    [Fact]public void FrictionHoldsABoxOnASlopeAndLetsASlipperyOneSlide(){
        foreach(var (Friction,Slides) in new[]{(0.8f,false),(0.05f,true)}){
            var World=new DeterministicPhysicsWorld();
            Assert.True(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitR,LogicalScalar.FromSingle(0.35f),out var Tilt));
            Assert.True(Tilt.TryRotate(new(0,LogicalScalar.FromRatio(3,4),0),out var Resting));
            Add(World,1,null,default,new(10,LogicalScalar.FromRatio(1,4),10),Tilt,Friction);
            Add(World,2,2,Resting,new(LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2)),Tilt,Friction);
            for(var Tick=1UL;Tick<=120;Tick++){ World.Step(Tick); }
            Assert.True(World.TryGetBodyState(new Entity(2,1),out var State));
            Assert.True((State.Position-Resting).LengthSquared.TryToSingle(out var Moved));
            if(Slides){ Assert.True(Moved>4f); } else { Assert.True(Moved<0.0025f,$"{Moved}"); }
        }
    }
    private static void Near(double Expected,LogicalScalar Actual,double Tolerance){
        Assert.True(Actual.TryToSingle(out var Value));
        Assert.InRange(Value,Expected-Tolerance,Expected+Tolerance);
    }
    private static void Add(DeterministicPhysicsWorld World,int Id,int?Mass,Logical.Vector3 Position,Logical.Vector3 Half,LogicalQuaternion?Rotation=null,float Friction=0.5f){
        RigidBody?Rigid=null;
        if(Mass is{ }Value){ Rigid=new RigidBody { MotionType=PhysicsMotionType.Dynamic,Mass=Value,GravityFactor=1,AllowSleep=true }; }
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(new Entity(Id,1),(ulong)Id,
            new Collider { Shape=ColliderShape.Box,HalfExtents=Half,Material=new PhysicsMaterial { Friction=LogicalScalar.FromSingle(Friction),Restitution=0 } },
            Rigid,Position,Rotation??LogicalQuaternion.Identity,PhysicsVelocity.Zero)));
    }
}
