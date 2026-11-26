using CSharpGameEngine.Contracts;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.World;

namespace CSharpGameEngine.Entities.Tests;

public sealed class PhysicsReferenceFrameSpec {
    private static readonly ReferenceFrameId Parent=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000002");
    private static readonly ReferenceFrameId Source=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000003");
    private static readonly ReferenceFrameId Target=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000004");
    private static readonly LogicalQuaternion HalfTurn=new(0,1,0,0);

    [Fact]
    public void DistantSiblingFrames_PreservePositionAndMomentumInTheSameTick(){
        var Frames=CreateFrames(Logical.Vector3.One);
        var Fraction=LogicalScalar.FromRatio(1,1024);
        var Original=new PhysicsBodyState(new Entity(1,1),42,PhysicsMotionType.Dynamic,new(Fraction,2,3),
            LogicalQuaternion.Identity,new PhysicsVelocity { Linear=new(4,5,6),Angular=new(7,8,9) },true,11) {
            DeferredLinearImpulse=new(10,11,12),
            DeferredAngularImpulse=new(13,14,15)
        };

        Assert.True(Original.TryExpressInFrame(Frames,Source,Target,out var Converted));
        Assert.Equal(new Logical.Vector3(4-Fraction,2,-3),Converted.Position);
        Assert.Equal(HalfTurn.Conjugate(),Converted.Rotation);
        Assert.Equal(new Logical.Vector3(-4,5,-6),Converted.Velocity.Linear);
        Assert.Equal(new Logical.Vector3(-7,8,-9),Converted.Velocity.Angular);
        Assert.Equal(new Logical.Vector3(-10,11,-12),Converted.DeferredLinearImpulse);
        Assert.Equal(new Logical.Vector3(-13,14,-15),Converted.DeferredAngularImpulse);
        Assert.True(Converted.TryExpressInFrame(Frames,Target,Source,out var Returned));
        Assert.Equal(Original,Returned);
    }

    [Fact]
    public void ScaledAndMissingFrames_CannotExpressRigidBodyState(){
        var Frames=CreateFrames(new(2,1,1));
        var Body=new PhysicsBodyState(new Entity(1,1),42,PhysicsMotionType.Dynamic,default,
            new LogicalQuaternion(0,0,0,1-LogicalScalar.FromRatio(1,1L<<Math.Min(40,LogicalScalar.FractionalBits))),PhysicsVelocity.Zero,false,0);

        Assert.False(Body.TryExpressInFrame(Frames,Source,Target,out _));
        Assert.False(Body.TryExpressInFrame(Frames,Source,default,out _));
        Assert.True(Body.TryExpressInFrame(Frames,Source,Source,out var Same));
        Assert.Equal(Body,Same);
    }

    [Fact]
    public void Transfer_LeavesSourceIntactUntilCommandsAreApplied_AndContinuesInDestination(){
        var Frames=CreateFrames(Logical.Vector3.One);
        var SourceWorld=new DeterministicPhysicsWorld();
        var TargetWorld=new DeterministicPhysicsWorld();
        var Entity=new Entity(1,1);
        var Body=PhysicsBodyDescription.CreateDynamicBox(Entity,new(0,2,3),Logical.Vector3.One,1) with {
            RigidBody=new RigidBody { GravityFactor=0,AllowSleep=false },
            Velocity=new PhysicsVelocity { Linear=new(4,0,0),Angular=new(0,1,0) }
        };
        Assert.Equal(PhysicsUpdateStatus.Success,SourceWorld.Upsert(Body));
        SourceWorld.Step(1,64);
        TargetWorld.Step(1,64);
        SourceWorld.Commands.Impulse(2,Body.StableId,0,Entity,new(2,0,0));
        Assert.True(SourceWorld.TryGetBodyState(Entity,out var BeforeCommand));
        Assert.False(SourceWorld.TryTransferRigidBody(Entity,TargetWorld,Frames,Source,Target,out _,out _));
        Assert.True(SourceWorld.TryGetBodyState(Entity,out var StillInSource));
        Assert.Equal(BeforeCommand,StillInSource);
        Assert.False(TargetWorld.TryGetBodyState(Entity,out _));

        SourceWorld.Step(2,64);
        TargetWorld.Step(2,64);
        Assert.True(SourceWorld.TryGetBodyState(Entity,out var BeforeTransfer));
        Assert.True(BeforeTransfer.TryExpressInFrame(Frames,Source,Target,out var Expected));
        Assert.True(SourceWorld.TryTransferRigidBody(Entity,TargetWorld,Frames,Source,Target,out var Transferred,out var Error),Error);
        Assert.False(SourceWorld.TryGetBodyState(Entity,out _));
        Assert.True(TargetWorld.TryGetBodyState(Entity,out var InTarget));
        Assert.Equal(Expected,Transferred);
        Assert.Equal(Transferred,InTarget);

        TargetWorld.Step(3,64);
        Assert.True(TargetWorld.TryGetBodyState(Entity,out var Next));
        Assert.Equal(new Logical.Vector3(-6,0,0),Next.Velocity.Linear);
        Assert.Equal(Transferred.Position+Transferred.Velocity.Linear*LogicalScalar.FromRatio(1,64),Next.Position);
        TargetWorld.Reset(4);
        Assert.True(TargetWorld.TryGetBodyState(Entity,out var Reset));
        Assert.Equal(new Logical.Vector3(4,2,-3),Reset.Position);
        Assert.Equal(new Logical.Vector3(-4,0,0),Reset.Velocity.Linear);
    }

    [Fact]
    public void Transfer_CanInsertRepresentableBoundsWhenTheTreeAreaOverflows(){
        var Graph=new ReferenceFrameGraph(ReferenceFrameId.Root);
        Graph.Add(Source,ReferenceFrameId.Root,FramePose.Identity);
        // 64 ビットでも位置は表現でき、木の面積だけが範囲を超える距離を選ぶ。
        var Distance=1L<<(LogicalScalar.TotalBits==64?28:50);
        Graph.Add(Target,ReferenceFrameId.Root,FramePose.Identity with { Position=new(Distance,Distance,0) });
        Assert.True(Graph.TryCommit(1,out var Frames,out var FrameError),FrameError.Message);
        var SourceWorld=new DeterministicPhysicsWorld();
        var TargetWorld=new DeterministicPhysicsWorld();
        var Entity=new Entity(1,1);
        Assert.Equal(PhysicsUpdateStatus.Success,SourceWorld.Upsert(
            PhysicsBodyDescription.CreateDynamicBox(Entity,default,Logical.Vector3.One,1)));
        Assert.Equal(PhysicsUpdateStatus.Success,TargetWorld.Upsert(
            PhysicsBodyDescription.CreateStaticBox(new Entity(2,1),default,Logical.Vector3.One)));
        Assert.Equal(PhysicsUpdateStatus.Success,TargetWorld.Upsert(
            PhysicsBodyDescription.CreateStaticBox(new Entity(3,1),new(5,0,0),Logical.Vector3.One)));

        Assert.True(SourceWorld.TryTransferRigidBody(Entity,TargetWorld,Frames,Source,Target,out var Moved,out var Error),Error);
        Assert.False(SourceWorld.TryGetBodyState(Entity,out _));
        Assert.Equal(3,TargetWorld.BodyCount);
        var Hits=new List<PhysicsOverlapHit>();
        var Query=new PhysicsAabb(Moved.Position-Logical.Vector3.One,Moved.Position+Logical.Vector3.One);
        Assert.Equal(PhysicsQueryStatus.Success,TargetWorld.Overlap(Query,PhysicsLayerMask.All,Hits).Status);
        Assert.Equal(Entity,Assert.Single(Hits).Entity);
    }

    private static ReferenceFrameSnapshot CreateFrames(Logical.Vector3 TargetScale){
        var Graph=new ReferenceFrameGraph(ReferenceFrameId.Root);
        var Distance=1L<<(LogicalScalar.TotalBits==64?29:60);
        Graph.Add(Parent,ReferenceFrameId.Root,FramePose.Identity with { Position=new(Distance,0,0) });
        Graph.Add(Source,Parent,FramePose.Identity with { Position=new(3,0,0) });
        Graph.Add(Target,Parent,new FramePose(new(7,0,0),HalfTurn,TargetScale));
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        return Frames;
    }
}
