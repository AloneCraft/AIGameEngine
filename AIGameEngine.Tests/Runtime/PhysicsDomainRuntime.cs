using AIGameEngine.Contracts;
using AIGameEngine.Runtime.Physics;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed class PhysicsDomainRuntime{
    [Fact,Trait("Category","Unit")]public void FixedAnchorAffectsNormalPhysicsTicksAndResetClearsRegistration(){
        var Frame=ReferenceFrameId.Root;
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(_=>true);
        Registry.SetFrame(Frame);
        var Domain=Registry.Get(Frame);
        var Fixed=new Entity(1,1);
        var Moving=new Entity(2,1);
        var Half=new Logical.Vector3(LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2));
        var FixedBody=PhysicsBodyDescription.CreateStaticBox(Fixed,default,Half);
        var MovingBody=PhysicsBodyDescription.CreateStaticBox(Moving,new(3,0,0),Half)
            with{RigidBody=new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false}};
        Registry.ConfigureDistanceJoints(Frame,[new(10,Fixed,Moving,default,default,2,1)]);
        Assert.Null(Registry.GetLastDistanceJointSolve(Frame));
        Tick(1);
        Assert.True(Registry.GetLastDistanceJointSolve(Frame));
        Assert.True(Domain.World.TryGetBodyState(Moving,out var First));
        Assert.Equal(new Logical.Vector3(-1,0,0),First.Velocity.Linear);
        Tick(2);
        Assert.True(Registry.GetLastDistanceJointSolve(Frame));
        Assert.True(Domain.World.TryGetBodyState(Moving,out var Second));
        Assert.Equal(new Logical.Vector3(2,0,0),Second.Position);
        Assert.Equal(default,Second.Velocity.Linear);
        Assert.True(Domain.World.TryGetBodyState(Fixed,out var Anchor));
        Assert.Equal(default,Anchor.Position);
        Registry.ConfigureDistanceJoints(Frame,[]);
        Domain.MutableWorld.Clear();
        Tick(3);
        Assert.Null(Registry.GetLastDistanceJointSolve(Frame));
        void Tick(ulong Tick){
            Registry.BeginSynchronization();
            Domain.ApplyBody(FixedBody);
            Domain.ApplyBody(MovingBody);
            Registry.Step(Tick,1,true);
        }
    }
    [Fact,Trait("Category","Unit")]public void MissingEndpointDoesNotApplyOtherJointsInTheBatch(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Fixed=new Entity(1,1);
        var Moving=new Entity(2,1);
        var Missing=new Entity(3,1);
        var Half=new Logical.Vector3(LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(PhysicsBodyDescription.CreateStaticBox(Fixed,default,Half)));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(PhysicsBodyDescription.CreateStaticBox(Moving,new(3,0,0),Half)
            with{RigidBody=new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false}}));
        World.ConfigureDistanceJoints([new(30,Moving,Missing,default,default,2,1),new(10,Fixed,Moving,default,default,2,1)]);
        World.Step(1,1);
        Assert.False(World.LastDistanceJointSolve);
        Assert.True(World.TryGetBodyState(Moving,out var State));
        Assert.Equal(default,State.Velocity.Linear);
    }
    [Fact,Trait("Category","Unit")]public void RestoredJointResolvesThePersistentTargetWithDifferentEntityHandles(){
        var Cell=WorldCellId.Parse("10000000-0000-5000-8000-000000000001");
        var OwnerId=PersistentEntityId.Parse("10000000-0000-5000-8000-000000000002");
        var AnchorId=PersistentEntityId.Parse("10000000-0000-5000-8000-000000000003");
        var Frame=ReferenceFrameId.Root;
        var Joint=new DistanceJoint{Target=AnchorId,RestLength=2,Stabilization=1};
        var OwnerPose=new Entities.Transform{Position=new(3,0,0)};
        var Body=new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false};
        using var Original=new Engine<LogicalScalar>();
        using var Restored=new Engine<LogicalScalar>();
        var OriginalOwner=Original.World.AttachToCell(Cell,OwnerId,Original.World.Create(OwnerPose,Joint));
        var OriginalTarget=Original.World.AttachToCell(Cell,AnchorId,Original.World.Create(new Entities.Transform(),Body));
        var EventHash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(ReadOnlySpan<byte>.Empty));
        var Snapshot=Original.World.CaptureSnapshot(0,EventHash);
        Restored.World.Create(new Entities.Transform(),Body);
        Restored.World.Create(new Entities.Transform(),Body);
        var Target=Restored.World.AttachToCell(Cell,AnchorId,Restored.World.Create(new Entities.Transform(),Body));
        var Owner=Restored.World.AttachToCell(Cell,OwnerId,Restored.World.Create(new Entities.Transform(),new DistanceJoint()));
        Assert.NotEqual(OriginalOwner,Owner);
        Assert.NotEqual(OriginalTarget,Target);
        var Restore=Restored.World.RestoreSnapshot(Snapshot);
        Assert.True(Restore.Succeeded,Restore.Error.Message);
        Assert.True(Restored.World.TryGetComponent(Owner,out DistanceJoint Saved));
        Assert.Equal(AnchorId,Saved.Target);
        Assert.True(Restored.World.TryResolve(AnchorId,out var Resolved));
        Assert.Equal(Target,Resolved);
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(_=>true);
        Registry.SetFrame(Frame);
        var Domain=Registry.Get(Frame);
        var Half=new Logical.Vector3(LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2));
        Registry.BeginSynchronization();
        Domain.ApplyBody(PhysicsBodyDescription.CreateStaticBox(Target,default,Half));
        Domain.ApplyBody(PhysicsBodyDescription.CreateStaticBox(Owner,OwnerPose.Position,Half)with{RigidBody=Body});
        Domain.StageDistanceJoint(Owner,Saved,ref Restored.World);
        Registry.Step(1,1,true);
        Assert.True(Registry.GetLastDistanceJointSolve(Frame));
        Assert.True(Domain.World.TryGetBodyState(Owner,out var After));
        Assert.Equal(new Logical.Vector3(-1,0,0),After.Velocity.Linear);
        Assert.True(Restored.World.UnloadCell(Cell));
        Registry.BeginSynchronization();
        Domain.StageDistanceJoint(Owner,Saved,ref Restored.World);
        Registry.Step(2,1,true);
        Assert.Equal(1,Registry.GetSceneDistanceJointFailureCount(Frame));
        Assert.Null(Registry.GetLastDistanceJointSolve(Frame));
    }
    [Fact,Trait("Category","Unit")]public void SceneJsonResolvesItsOwnAnchorAcrossImmediateAndDeferredInstances(){
        var State=new State(new Entities.World());
        ref var World=ref State.World;
        var A=DistanceJointSceneFixture.Instantiate(ref World);
        var B=DistanceJointSceneFixture.InstantiateDeferred(ref World);
        var TargetId=Guid.Parse("12000000-0000-5000-8000-000000000002");
        Assert.False(World.TryResolveSceneNode(B,TargetId,out _));
        World.PlaybackStructuralChanges(ref State);
        Assert.True(World.TryResolveSceneNode(A,TargetId,out var AnchorA));
        Assert.True(World.TryResolveSceneNode(B,TargetId,out var AnchorB));
        Assert.NotEqual(AnchorA,AnchorB);
        var OwnerA=World.GetSceneRoot(A);
        var OwnerB=World.GetSceneRoot(B);
        Assert.True(World.TryGetComponent(OwnerA,out DistanceJoint JointA));
        Assert.True(World.TryGetComponent(OwnerB,out DistanceJoint JointB));
        var Frame=ReferenceFrameId.Root;
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(_=>true);
        Registry.SetFrame(Frame);
        var Domain=Registry.Get(Frame);
        Registry.BeginSynchronization();
        var Half=new Logical.Vector3(LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2));
        var Body=new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false};
        Domain.ApplyBody(PhysicsBodyDescription.CreateStaticBox(AnchorA,default,Half)with{StableId=Runtime.Physics.PhysicsDomainRuntime.ResolveStableId(AnchorA,World)});
        Domain.ApplyBody(PhysicsBodyDescription.CreateStaticBox(AnchorB,new(100,0,0),Half)with{StableId=Runtime.Physics.PhysicsDomainRuntime.ResolveStableId(AnchorB,World)});
        Domain.ApplyBody(PhysicsBodyDescription.CreateStaticBox(OwnerA,new(3,0,0),Half)with{RigidBody=Body,StableId=Runtime.Physics.PhysicsDomainRuntime.ResolveStableId(OwnerA,World)});
        Domain.ApplyBody(PhysicsBodyDescription.CreateStaticBox(OwnerB,new(103,0,0),Half)with{RigidBody=Body,StableId=Runtime.Physics.PhysicsDomainRuntime.ResolveStableId(OwnerB,World)});
        Domain.StageDistanceJoint(OwnerA,JointA,ref World);
        Domain.StageDistanceJoint(OwnerB,JointB,ref World);
        Registry.Step(1,1,true);
        Assert.True(Registry.GetLastDistanceJointSolve(Frame));
        Assert.Equal(0,Registry.GetSceneDistanceJointFailureCount(Frame));
        Assert.True(Domain.World.TryGetBodyState(OwnerA,out var ResultA));
        Assert.True(Domain.World.TryGetBodyState(OwnerB,out var ResultB));
        Assert.Equal(new Logical.Vector3(-1,0,0),ResultA.Velocity.Linear);
        Assert.Equal(ResultA.Velocity.Linear,ResultB.Velocity.Linear);
        World.UnloadScene(A);
        Assert.False(World.TryResolveSceneNode(A,TargetId,out _));
        Assert.True(World.TryResolveSceneNode(B,TargetId,out var StillAlive));
        Assert.Equal(AnchorB,StillAlive);
    }
}
// Register the same scene component types as the hosted physics synchronization system.
[RunsAfter(typeof(HealthSpawn))]
internal struct ZDistanceJointSnapshotFixtureSystem:ISystem{
    public void Update(in Entities.Transform Transform,in DistanceJoint Joint){}
}
