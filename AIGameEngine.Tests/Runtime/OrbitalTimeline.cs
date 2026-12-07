using AIGameEngine.Contracts;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Physics;
using AIGameEngine.Numerics.World;
using AIGameEngine.Numerics.World.Terrain;
using System.Buffers.Binary;
using System.Security.Cryptography;
using Orbit=AIGameEngine.Runtime.Physics.Physics<AIGameEngine.Numerics.LogicalScalar>;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed class OrbitalTimeline{
    [Theory,Trait("Category","Unit")][InlineData(false)][InlineData(true)]public void SimulationCheckpointRoundTripsSphereContactAndAdaptiveSubsteps(bool RequireWidePrecision){
        if(RequireWidePrecision&&!ProfileScalarMath.UsesQ96_96){return;}
        var Root=ReferenceFrameId.Root;
        var Frame=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000071");
        var Cell=WorldCellId.Parse("30000000-0000-5000-8000-000000000001");
        var AnchorId=PersistentEntityId.Parse("40000000-0000-5000-8000-000000000001");
        var BallId=PersistentEntityId.Parse("40000000-0000-5000-8000-000000000002");
        LogicalScalar Tiny;
        if(RequireWidePrecision){
            Tiny=LogicalScalar.One/LogicalScalar.FromInt64(1L<<40)/LogicalScalar.FromInt64(1L<<40);
        }else{
            Tiny=default;
        }
        var Position=new Logical.Vector3(1+Tiny,LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2));
        var Body=new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false};
        var Source=new State(new Entities.World());
        var Restored=new State(new Entities.World());
        var(Anchor,Ball)=Populate(ref Source);
        var(RestoredAnchor,RestoredBall)=Populate(ref Restored);
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(Frame,Root,FramePose.Identity);
        Assert.True(Graph.TryInitialize(out _,out var Error),Error.Message);
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(_=>true);
        Registry.ConfigureOrbitalTimeline(Graph,Create([new(1,1,new(10,0,0),default)],0,16),[new(Root,Anchor,new(Frame,0))]);
        Registry.ConfigureFrameAdaptiveSubsteps(Root,1,4);
        Synchronize(Registry,Anchor,Ball,Position);
        Registry.Step(1,64,true);
        List<Runtime.Physics.DeterministicPhysicsWorld.CheckpointContact>Contacts=[];
        Registry.Active.MutableWorld.CollectCheckpointContacts(Contacts,_=>true);
        Assert.Equal(RequireWidePrecision,Assert.Single(Contacts).RetainHighSpherePrecision);
        Source.SetSimulationTiming(2,64,SystemPhase.FixedSimulation);
        Restored.SetSimulationTiming(1,64,SystemPhase.FixedSimulation);
        var EventHash=Convert.ToHexStringLower(SHA256.HashData("sphere contact"u8));
        var Artifact=Registry.CaptureOrbitalCheckpoint(ref Source,EventHash);
        ReadOnlySpan<byte>選んだ値;
        if(RequireWidePrecision){
            選んだ値="CGEOPS07"u8;
        }else{
            選んだ値="CGEOPS06"u8;
        }
        Assert.True(Artifact.AsSpan().StartsWith(選んだ値));
        using var Target=new Runtime.Physics.PhysicsDomainRegistry(_=>true);
        Assert.Equal(OrbitalSimulationRestoreStatus.Success,Target.RestoreOrbitalCheckpoint(Artifact,ref Restored,out var RestoredGraph));
        Assert.Equal(1UL,RestoredGraph?.Current.Tick);
        Assert.Equal(2UL,Restored.FixedTick);
        Assert.Equal(Artifact,Target.CaptureOrbitalCheckpoint(ref Restored,EventHash));
        var LocalPosition=new Logical.Vector3(1,Position.U,Position.F);
        Synchronize(Registry,Anchor,Ball,Position);
        Synchronize(Target,RestoredAnchor,RestoredBall,Position);
        var Velocity=new Logical.Vector3(-Tiny*64,0,0);
        Registry.Commands(Root).SetVelocity(2,1,0,Ball,Velocity,default);
        Target.Commands(Root).SetVelocity(2,1,0,RestoredBall,Velocity,default);
        Registry.Step(2,64,true);
        Target.Step(2,64,true);
        Assert.True(Registry.World(Root).TryGetBodyState(Ball,out var BodyState));
        Assert.True(Target.World(Root).TryGetBodyState(RestoredBall,out var RestoredBodyState));
        Assert.Equal(LocalPosition,BodyState.Position);
        Assert.Equal(LocalPosition,RestoredBodyState.Position);
        Contacts.Clear();
        Target.Active.MutableWorld.CollectCheckpointContacts(Contacts,_=>true);
        Assert.Equal(RequireWidePrecision,Assert.Single(Contacts).RetainHighSpherePrecision);
        Assert.DoesNotContain(Target.Active.MutableWorld.Events,Event=>Event.Type==PhysicsEventType.TriggerBegin);
        Source.SetSimulationTiming(3,64,SystemPhase.FixedSimulation);
        Restored.SetSimulationTiming(3,64,SystemPhase.FixedSimulation);
        Assert.Equal(Registry.CaptureOrbitalCheckpoint(ref Source,EventHash),Target.CaptureOrbitalCheckpoint(ref Restored,EventHash));
        (Entity Anchor,Entity Ball)Populate(ref State State){
            var Anchor=State.World.Create(new Entities.Transform(),Body);
            State.World.AttachToCell(Cell,AnchorId,Anchor);
            var Ball=State.World.Create(new Entities.Transform{Position=Position},Body);
            State.World.AttachToCell(Cell,BallId,Ball);
            return(Anchor,Ball);
        }
        void Synchronize(Runtime.Physics.PhysicsDomainRegistry Registry,Entity Anchor,Entity Ball,Logical.Vector3 Position){
            Registry.BeginSynchronization();
            var Domain=Registry.Active;
            Domain.ApplyBody(new(Anchor,1,new Collider{
                Shape=ColliderShape.Sphere,Radius=1,IsTrigger=true,
            },null,default,LogicalQuaternion.Identity,default));
            Domain.ApplyBody(new(Ball,2,new Collider{
                Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(3,4),
            },Body,Position,LogicalQuaternion.Identity,default));
        }
    }
    [Fact,Trait("Category","Unit")]public void RestoredFrameGraphAndOrbitPublishIdenticalNextTicks(){
        var Root=ReferenceFrameId.Root;
        var OrbitFrame=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000071");
        var Surface=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000072");
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(Surface,OrbitFrame,FramePose.Identity);
        Graph.Add(OrbitFrame,Root,FramePose.Identity);
        Assert.True(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitF,LogicalScalar.FromRatio(3,2),out var Rotation));
        Graph.SetPose(Surface,new(new(10,2,3),Rotation,Logical.Vector3.One),
            new(new(1,2,3),new(0,1,0)),new(new(0,2,0),new(1,0,0)));
        Assert.True(Graph.TryInitialize(out _,out var Error),Error.Message);
        var Timeline=Create([new(1,1,new(100_000_000,0,0),new(new(2,0,0),default))],0,16);
        OrbitalFrameBinding[]Bindings=[new(OrbitFrame,0)];
        var Samples=new OrbitalFrameSample[1];
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Enqueue(Graph,Root,1,Bindings,Samples));
        Assert.Throws<InvalidOperationException>(()=>Graph.CaptureCheckpoint());
        Assert.True(Graph.TryCommit(1,out _,out Error),Error.Message);
        var FrameBytes=Graph.CaptureCheckpoint();
        Assert.Equal(LogicalCheckpointStatus.Success,ReferenceFrameGraph.RestoreCheckpoint(FrameBytes,out var Restored));
        Assert.NotNull(Restored);
        Assert.Equal(FrameBytes,Restored.CaptureCheckpoint());
        Assert.Equal(Graph.Current.Tick,Restored.Current.Tick);
        Assert.Equal(Graph.Current.Version,Restored.Current.Version);
        Assert.Equal(Graph.Current.GetPose(Surface),Restored.Current.GetPose(Surface));
        Assert.True(Restored.Current.TryGetParent(Surface,out var Parent));
        Assert.Equal(OrbitFrame,Parent);
        Assert.Equal(OrbitalCheckpointStatus.Success,Runtime.Physics.OrbitalTimeline.RestoreCheckpoint(Timeline.CaptureCheckpoint(),out var RestoredOrbit));
        Assert.NotNull(RestoredOrbit);
        for(ulong Tick=2;Tick<=34;Tick++){
            Assert.Equal(OrbitalStepStatus.Success,Timeline.Enqueue(Graph,Root,Tick,Bindings,Samples));
            Assert.Equal(OrbitalStepStatus.Success,RestoredOrbit.Enqueue(Restored,Root,Tick,Bindings,Samples));
            Assert.True(Graph.TryCommit(Tick,out var OriginalFrame,out Error),Error.Message);
            Assert.True(Restored.TryCommit(Tick,out var ResumedFrame,out Error),Error.Message);
            var Local=new Logical.Vector3(1,2,3);
            var Motion=new Numerics.World.FrameMotion(new(4,5,6),new(1,0,0));
            Assert.True(OriginalFrame.TryTransformRigidMotion(Local,Motion,Surface,Root,out var Position,out var Orientation,out var Velocity));
            Assert.True(ResumedFrame.TryTransformRigidMotion(Local,Motion,Surface,Root,out var ResumedPosition,out var ResumedOrientation,out var ResumedVelocity));
            Assert.Equal((Position,Orientation,Velocity),(ResumedPosition,ResumedOrientation,ResumedVelocity));
            Assert.True(OriginalFrame.TryGetFrameDynamics(Surface,out var Dynamics));
            Assert.True(ResumedFrame.TryGetFrameDynamics(Surface,out var ResumedDynamics));
            Assert.Equal(Dynamics,ResumedDynamics);
        }
        Assert.Equal(Graph.CaptureCheckpoint(),Restored.CaptureCheckpoint());
    }
    [Fact,Trait("Category","Unit")]public void FrameCheckpointRejectsDamagedDataAndAValidDigestWithCyclicTopology(){
        var Root=ReferenceFrameId.Root;
        var Child=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000075");
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(Child,Root,FramePose.Identity);
        Assert.True(Graph.TryCommit(2,out _,out var Error),Error.Message);
        var Artifact=Graph.CaptureCheckpoint();
        Assert.Equal(LogicalCheckpointStatus.InvalidData,ReferenceFrameGraph.RestoreCheckpoint(Artifact.AsSpan()[..^1],out var Truncated));
        Assert.Null(Truncated);
        var OtherProfile=(byte[])Artifact.Clone();
        OtherProfile[9]^=1;
        LogicalCheckpointCodec.Seal(OtherProfile);
        Assert.Equal(LogicalCheckpointStatus.NumericProfileMismatch,ReferenceFrameGraph.RestoreCheckpoint(OtherProfile,out var Incompatible));
        Assert.Null(Incompatible);
        var Cyclic=(byte[])Artifact.Clone();
        int ChildRecord=9+Cyclic[8]+36+32+22*LogicalScalar.SerializedSize;
        Cyclic.AsSpan(ChildRecord,16).CopyTo(Cyclic.AsSpan(ChildRecord+16,16));
        LogicalCheckpointCodec.Seal(Cyclic);
        Assert.Equal(LogicalCheckpointStatus.InvalidData,ReferenceFrameGraph.RestoreCheckpoint(Cyclic,out var Invalid));
        Assert.Null(Invalid);
    }
    [Fact,Trait("Category","Unit")]public void CheckpointResumesThePublishedIntervalAndSignedImpulseRemainderExactly(){
        var Quantum=LogicalNumeric.PrecisionStep;
        Orbit.OrbitalBody[]Bodies=[new(1,1,new(10,0,0),new(new(1+Quantum*3,0,0),default))];
        Assert.Equal(OrbitalStepStatus.Success,Runtime.Physics.OrbitalTimeline.Create(Bodies,100,64,32,3,out var Original));
        Assert.NotNull(Original);
        Assert.Equal(OrbitalStepStatus.Success,Original.ApplyPhysicalImpulses(116,[new(0,2,new(12,0,0))]));
        var SmallImpulse=new OrbitalPhysicalImpulse(0,3,new(Quantum,0,0));
        Assert.Equal(OrbitalStepStatus.Success,Original.ApplyPhysicalImpulses(120,[SmallImpulse]));
        Assert.Equal(SmallImpulse.Impulse,Original.GetDeferredPhysicalImpulse(0));
        var Artifact=Original.CaptureCheckpoint();
        Assert.Equal(OrbitalCheckpointStatus.Success,Runtime.Physics.OrbitalTimeline.RestoreCheckpoint(Artifact,out var Restored));
        Assert.NotNull(Restored);
        Assert.Equal(Artifact,Restored.CaptureCheckpoint());
        Assert.Equal(Original.StartTick,Restored.StartTick);
        Assert.Equal(Original.EndTick,Restored.EndTick);
        Assert.Equal(Original.GetDeferredPhysicalImpulse(0),Restored.GetDeferredPhysicalImpulse(0));
        Assert.Equal(OrbitalStepStatus.OutsideRetainedInterval,Restored.ApplyPhysicalImpulses(119,[SmallImpulse]));
        AssertSameSamples(Original,Restored,116,120,1);
        var NextImpulse=SmallImpulse with{Impulse=new(Quantum*14,0,0)};
        Assert.Equal(OrbitalStepStatus.Success,Original.ApplyPhysicalImpulses(121,[NextImpulse]));
        Assert.Equal(OrbitalStepStatus.Success,Restored.ApplyPhysicalImpulses(121,[NextImpulse]));
        Assert.Equal(Original.GetDeferredPhysicalImpulse(0),Restored.GetDeferredPhysicalImpulse(0));
        AssertSameSamples(Original,Restored,121,200,1);
        Assert.Equal(Original.CaptureCheckpoint(),Restored.CaptureCheckpoint());
    }
    [Fact,Trait("Category","Unit")]public void CheckpointReplaysMutualGravityAcrossMultipleIntegrationWindows(){
        var Original=Create([
            new(1,1,new(-2,0,0),new(new(0,0,-LogicalScalar.FromRatio(1,4)),default)),
            new(2,1,new(2,0,0),new(new(0,0,LogicalScalar.FromRatio(1,4)),default))],10,16);
        Assert.Equal(OrbitalStepStatus.Success,Original.Sample(42,1,out _));
        var Artifact=Original.CaptureCheckpoint();
        Assert.Equal(OrbitalCheckpointStatus.Success,Runtime.Physics.OrbitalTimeline.RestoreCheckpoint(Artifact,out var Restored));
        Assert.NotNull(Restored);
        AssertSameSamples(Original,Restored,Original.StartTick,90,2);
        Assert.Equal(Original.CaptureCheckpoint(),Restored.CaptureCheckpoint());
    }
    [Fact,Trait("Category","Unit")]public void CheckpointRejectsCorruptionMismatchedProfileAndInvalidRecordCount(){
        var Artifact=Create(Pair(),5,16).CaptureCheckpoint();
        Assert.Equal(OrbitalCheckpointStatus.InvalidData,Runtime.Physics.OrbitalTimeline.RestoreCheckpoint(Artifact.AsSpan()[..^1],out var Truncated));
        Assert.Null(Truncated);
        var Corrupted=(byte[])Artifact.Clone();
        Corrupted[^33]^=1;
        Assert.Equal(OrbitalCheckpointStatus.InvalidData,Runtime.Physics.OrbitalTimeline.RestoreCheckpoint(Corrupted,out var Damaged));
        Assert.Null(Damaged);
        var OtherProfile=(byte[])Artifact.Clone();
        OtherProfile[9]^=1;
        SHA256.HashData(OtherProfile.AsSpan()[..^32],OtherProfile.AsSpan()[^32..]);
        Assert.Equal(OrbitalCheckpointStatus.NumericProfileMismatch,Runtime.Physics.OrbitalTimeline.RestoreCheckpoint(OtherProfile,out var Incompatible));
        Assert.Null(Incompatible);
        var WrongCount=(byte[])Artifact.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(WrongCount.AsSpan(9+WrongCount[8]+24),int.MaxValue);
        SHA256.HashData(WrongCount.AsSpan()[..^32],WrongCount.AsSpan()[^32..]);
        Assert.Equal(OrbitalCheckpointStatus.InvalidData,Runtime.Physics.OrbitalTimeline.RestoreCheckpoint(WrongCount,out var Incomplete));
        Assert.Null(Incomplete);
    }
    private static void AssertSameSamples(Runtime.Physics.OrbitalTimeline Original,Runtime.Physics.OrbitalTimeline Restored,ulong Start,ulong End,int Count){
        for(ulong Tick=Start;Tick<=End;Tick++){
            for(int BodyIndex=0;BodyIndex<Count;BodyIndex++){
                Assert.Equal(OrbitalStepStatus.Success,Original.Sample(Tick,BodyIndex,out var Expected));
                Assert.Equal(OrbitalStepStatus.Success,Restored.Sample(Tick,BodyIndex,out var Actual));
                Assert.Equal(Expected,Actual);
            }
        }
    }
    [Fact,Trait("Category","Unit")]public void InitialFramesCanBePublishedBeforeTheFirstTickAndKeepTheirSpin(){
        var Root=ReferenceFrameId.Root;
        var Frame=ReferenceFrameId.Parse("00000000-0000-5000-8000-00000000006a");
        var Graph=new ReferenceFrameGraph(Root);
        var Spin=new Logical.Vector3(0,2,0);
        var SpinAcceleration=new Logical.Vector3(0,3,0);
        Graph.Add(Frame,Root,FramePose.Identity);
        Graph.SetPose(Frame,FramePose.Identity,new(default,Spin),new(default,SpinAcceleration));
        Assert.True(Graph.TryInitialize(out var Initial,out var Error),Error.Message);
        Assert.Equal(0UL,Initial.Tick);
        Assert.False(Graph.TryInitialize(out _,out Error));
        Assert.Equal(ReferenceFrameErrorCode.StaleTick,Error.Code);
        Assert.False(Graph.TryCommit(0,out _,out Error));
        Orbit.OrbitalBody[]Bodies=[new(1,1,default,new(new(1,0,0),default))];
        var Timeline=Create(Bodies,0,32);
        Span<OrbitalFrameSample>Samples=stackalloc OrbitalFrameSample[1];
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Enqueue(Graph,Root,1,[new(Frame,0)],Samples));
        Assert.True(Graph.TryCommit(1,out var Next,out Error),Error.Message);
        Assert.True(Next.TryGetLocalKinematics(Frame,out var Motion,out var Acceleration));
        Assert.Equal(Samples[0].Velocity,Motion.Linear);
        Assert.Equal(Spin,Motion.Angular);
        Assert.Equal(SpinAcceleration,Acceleration.Angular);
    }
    [Fact,Trait("Category","Unit")]public void PhysicalReactionRestartsTheOrbitAtTheSampledPosition(){
        Orbit.OrbitalBody[]Bodies=[new(1,2,new(100,0,0),new(new(16,0,0),default))];
        var Timeline=Create(Bodies,100,32);
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(116,0,out var Before));
        Assert.Equal(OrbitalStepStatus.Success,Timeline.ApplyPhysicalImpulses(116,[new(0,3,new(12,0,0))]));
        Assert.Equal(116UL,Timeline.StartTick);
        Assert.Equal(148UL,Timeline.EndTick);
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(116,0,out var After));
        Assert.Equal(Before.Position,After.Position);
        Assert.Equal(Before.Velocity+new Logical.Vector3(4,0,0),After.Velocity);
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(148,0,out var Future));
        Assert.Equal(new Logical.Vector3(108,0,0),Future.Position);
        Assert.Equal(OrbitalStepStatus.OutsideRetainedInterval,Timeline.Sample(115,0,out _));
    }
    [Fact,Trait("Category","Unit")]public void PhysicalImpulsesBelowTheOrbitalQuantumKeepTheirSignedRemainder(){
        Orbit.OrbitalBody[]Bodies=[new(1,1,default,default)];
        var Timeline=Create(Bodies,1,32);
        var Quantum=LogicalScalar.FromSingle(MathF.ScaleB(1,-LogicalScalar.FractionalBits));
        var Kick=new Logical.Vector3(Quantum,0,0);
        Assert.Equal(OrbitalStepStatus.Success,Timeline.ApplyPhysicalImpulses(9,[new(0,3,Kick)]));
        Assert.Equal(1UL,Timeline.StartTick);
        Assert.Equal(Kick,Timeline.GetDeferredPhysicalImpulse(0));
        Assert.Equal(OrbitalStepStatus.OutsideRetainedInterval,Timeline.ApplyPhysicalImpulses(8,[new(0,3,Kick)]));
        Assert.Equal(Kick,Timeline.GetDeferredPhysicalImpulse(0));
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(9,0,out var Before));
        Assert.Equal(default,Before.Velocity);
        Assert.Equal(OrbitalStepStatus.Success,Timeline.ApplyPhysicalImpulses(10,[new(0,3,Kick)]));
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(10,0,out var After));
        Assert.Equal(Kick,After.Velocity);
        Assert.Equal(-Kick,Timeline.GetDeferredPhysicalImpulse(0));
        Assert.Equal(Kick*2,After.Velocity*3+Timeline.GetDeferredPhysicalImpulse(0));
    }
    [Fact,Trait("Category","Unit")]public void PhysicalImpulseUsesMetresEvenWhenTheOrbitUsesKilometres(){
        Orbit.OrbitalBody[]Bodies=[new(1,5,new(1,0,0),default)];
        Assert.Equal(OrbitalStepStatus.Success,Runtime.Physics.OrbitalTimeline.Create(Bodies,1,64,32,1000,out var Timeline));
        Assert.NotNull(Timeline);
        Assert.Equal(OrbitalStepStatus.Success,Timeline.ApplyPhysicalImpulses(17,[new(0,2,new(4000,0,0))]));
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(17,0,out var AtImpact));
        Assert.Equal(new Logical.Vector3(1000,0,0),AtImpact.Position);
        Assert.Equal(new Logical.Vector3(2000,0,0),AtImpact.Velocity);
        Assert.Equal(default,Timeline.GetDeferredPhysicalImpulse(0));
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(49,0,out var Predicted));
        Assert.Equal(new Logical.Vector3(2000,0,0),Predicted.Position);
    }
    [Fact,Trait("Category","Unit")]public void FailedImpulsePredictionKeepsTheCurrentWindowAndRemainder(){
        Orbit.OrbitalBody[]Bodies=[new(1,1,new(LogicalScalar.MaxValue-2,0,0),default)];
        var Timeline=Create(Bodies,1,32);
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(17,0,out var Before));
        Assert.Equal(OrbitalStepStatus.OutOfRange,Timeline.ApplyPhysicalImpulses(17,[new(0,1,new(10,0,0))]));
        Assert.Equal(1UL,Timeline.StartTick);
        Assert.Equal(33UL,Timeline.EndTick);
        Assert.Equal(default,Timeline.GetDeferredPhysicalImpulse(0));
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(17,0,out var After));
        Assert.Equal(Before,After);
    }
    [Fact,Trait("Category","Unit")]public void SamplesAtFineTicksWithoutAdvancingTheOrbitUntilTheBoundary(){
        long 選んだ値;
        var 定数の条件2=LogicalScalar.TotalBits==64;
        if(定数の条件2){
            選んだ値=100_000_000;
        }else{
            選んだ値=149_597_870_700;
        }
        var Distant=LogicalScalar.FromInt64(選んだ値);
        Orbit.OrbitalBody[]Bodies=[new(1,2,new(Distant,0,0),new(new(16,0,0),default))];
        var Timeline=Create(Bodies,1000,32);
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(1016,0,out var Inside));
        Assert.Equal(Distant+2,Inside.Position.R);
        Assert.Equal(new Logical.Vector3(8,0,0),Inside.Velocity);
        Assert.Equal(default,Inside.Acceleration);
        Assert.Equal(1032UL,Timeline.EndTick);
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(1056,0,out var Later));
        Assert.Equal(Distant+7,Later.Position.R);
        Assert.Equal(1032UL,Timeline.StartTick);
        Assert.Equal(1064UL,Timeline.EndTick);
        Assert.Equal(OrbitalStepStatus.OutsideRetainedInterval,Timeline.Sample(1031,0,out _));
    }
    [Fact,Trait("Category","Unit")]public void SamplesPositionVelocityAndAccelerationContinuouslyAcrossAnOrbitalStep(){
        const int Boundary=17;
        var Bodies=Pair();
        var Timeline=Create(Bodies,1,16);
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(Boundary-1,0,out var Before));
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(Boundary,0,out var Edge));
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(Boundary+1,0,out var After));
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(Boundary,0,out var Retained));
        Assert.Equal(Edge,Retained);
        var Scratch=new Orbit.OrbitalBody[Bodies.Length];
        Assert.Equal(OrbitalStepStatus.Success,Orbit.StepOrbitalGravity<ProfileScalarMath>(Bodies,LogicalScalar.FromRatio(1,4),Scratch));
        Assert.Equal(Bodies[0].Position.R,Edge.Position.R);
        Assert.Equal(OrbitalStepStatus.Success,Orbit.GetOrbitalAcceleration<ProfileScalarMath>(Bodies,0,out var Acceleration));
        Assert.Equal(Acceleration.R,Edge.Acceleration.R);
        Near((After.Position.R-Before.Position.R)*32,Edge.Velocity.R,LogicalScalar.FromRatio(1,1000));
        Near((After.Velocity.R-Before.Velocity.R)*32,Edge.Acceleration.R,LogicalScalar.FromRatio(1,1000));
    }
    [Fact,Trait("Category","Unit")]public void LocalPhysicsReadsFineFrameSamplesFromTheSameOrbitalWindow(){
        var Root=ReferenceFrameId.Root;
        var First=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000091");
        var Second=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000092");
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(First,Root,FramePose.Identity);
        Graph.Add(Second,Root,FramePose.Identity);
        Assert.True(Graph.TryCommit(1,out _,out var Error),Error.Message);
        var Timeline=Create(Pair(),2,16);
        OrbitalFrameBinding[]Bindings=[new(First,0),new(Second,1)];
        var Samples=new OrbitalFrameSample[2];
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Body=new Entity(1,1);
        LogicalScalar Anchor=default;
        for(ulong Tick=2;Tick<=34;Tick++){
            Assert.Equal(OrbitalStepStatus.Success,Timeline.Enqueue(Graph,Root,Tick,Bindings,Samples));
            Assert.True(Graph.TryCommit(Tick,out var Frames,out Error),Error.Message);
            Assert.Equal(Samples[1].Position,Frames.GetPose(Second).Position);
            Assert.True(Frames.TryGetFrameDynamics(First,out var Dynamics));
            Assert.Equal(Samples[0].Acceleration,Dynamics.Acceleration.Linear);
            if(Tick==2){
                Anchor=Samples[0].Position.R;
                var Setup=PhysicsBodyDescription.CreateDynamicBox(Body,default,Logical.Vector3.One,1)with{
                    RigidBody=new RigidBody{GravityFactor=0,AllowSleep=false},Velocity=new(){Linear=-Samples[0].Velocity},
                };
                Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Setup));
            }
            if(Tick==34){
                Assert.True(World.TryGetBodyState(Body,out var End));
                Assert.True(Frames.TryTransformRigidMotion(End.Position,new(End.Velocity.Linear,default),First,Root,
                    out var Position,out _,out var Motion));
                Near(Position.R,Anchor,LogicalScalar.FromRatio(1,200));
                Near(Motion.Linear.R,default,LogicalScalar.FromRatio(1,200));
                break;
            }
            World.ConfigureFrameDynamics(Dynamics);
            World.Step(Tick,64);
        }
        Assert.Equal(18UL,Timeline.StartTick);
        Assert.Equal(34UL,Timeline.EndTick);
    }
    [Theory,Trait("Category","Unit")][InlineData(false)][InlineData(true)]public void RoutedTerrainContactPublishesOrbitalRecoilAndPreservesInertialVelocity(bool DistantChild){
        var Root=ReferenceFrameId.Root;
        var OrbitFrame=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000094");
        var Surface=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000095");
        var Graph=new ReferenceFrameGraph(Root);
        LogicalScalar 選んだ値2;
        if(DistantChild){
            選んだ値2=LogicalScalar.MaxValue-512;
        }else{
            選んだ値2=100;
        }
        var OrbitOrigin=new Logical.Vector3(選んだ値2,0,0);
        var OrbitVelocity=new Logical.Vector3(2,0,0);
        var OrbitPose=FramePose.Identity with{Position=OrbitOrigin};
        Graph.Add(OrbitFrame,Root,OrbitPose);
        Graph.SetPose(OrbitFrame,OrbitPose,new(OrbitVelocity,default));
        Graph.Add(Surface,OrbitFrame,FramePose.Identity);
        var ProbeFrame=Surface;
        if(DistantChild){
            ProbeFrame=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000096");
            Graph.Add(ProbeFrame,OrbitFrame,FramePose.Identity with{Position=new(1024,0,0),Rotation=new(1,0,0,0)});
        }
        Assert.True(Graph.TryInitialize(out var Initial,out var Error),Error.Message);
        Assert.Equal(!DistantChild,Initial.TryTransformRigidPoint(default,ProbeFrame,Root,out _,out _));
        var Timeline=Create([new(1,1,new(OrbitOrigin.R,OrbitOrigin.U,OrbitOrigin.F),
            new(new(OrbitVelocity.R,OrbitVelocity.U,OrbitVelocity.F),default))],0,16);
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(1,0,out var Predicted));
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frame=>Graph.Current.Contains(Frame));
        Registry.ConfigureFrameSubsteps(Surface,1);
        if(DistantChild){Registry.ConfigureFrameSubsteps(ProbeFrame,1);}
        Registry.ConfigureCrossFrameContacts(()=>Graph.Current,1);
        Registry.BeginSynchronization();
        var Owner=new Entity(1,1);
        var Ball=new Entity(2,1);
        var Probe=new Entity(3,1);
        var Cell=new Entity(4,1);
        const int OwnerMass=8;
        var RootDomain=Registry.Get(Root);
        RootDomain.ApplyBody(new(Owner,1,new Collider{
            Shape=ColliderShape.Sphere,Radius=10,CollidesWith=PhysicsLayerMask.None
        },new RigidBody{Mass=OwnerMass,GravityFactor=0,AllowSleep=false},
            OrbitOrigin+new Logical.Vector3(0,-10,0),LogicalQuaternion.Identity,default));
        Registry.ConfigureOrbitalTimeline(Graph,Timeline,[new(Root,Owner,new(OrbitFrame,0))]);
        var BallBody=new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.Discrete};
        RootDomain.ApplyBody(new(Ball,2,new Collider{Shape=ColliderShape.Sphere},BallBody,
            OrbitOrigin+new Logical.Vector3(1,LogicalScalar.FromRatio(1,2),0),LogicalQuaternion.Identity,new(){Linear=new(2,-1,0)}));
        var SurfaceDomain=Registry.Get(Surface);
        Registry.Get(ProbeFrame).ApplyBody(new(Probe,3,new Collider{Shape=ColliderShape.Sphere,CollidesWith=PhysicsLayerMask.None},
            BallBody,new(50,20,0),LogicalQuaternion.Identity,default));
        const string TileId="orbital-recoil-tile";
        SurfaceDomain.MutableWorld.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh(TileId,
            [new(-8,0,-4),new(-8,0,4),new(8,0,4),new(8,0,-4)],[0,1,2,0,2,3]));
        Assert.Equal(PhysicsUpdateStatus.Success,Registry.SynchronizeMovingTerrainCell(Surface,
            new(Cell,4,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=TileId,
                Material=new PhysicsMaterial{Friction=0}},null,default,LogicalQuaternion.Identity,default),
            Initial,Surface,Root,Owner));
        Registry.Step(1,64,true);
        var Reaction=Assert.Single(Registry.LastTerrainReactions.ToArray());
        var Jump=new Logical.Vector3(0,LogicalScalar.FromRatio(-1,OwnerMass),0);
        Assert.Equal(new Logical.Vector3(0,-1,0),Reaction.LinearImpulse);
        Assert.True(Registry.World(Root).TryGetBodyState(Ball,out var Settled));
        Assert.Equal(OrbitVelocity,Settled.Velocity.Linear);
        Assert.True(Registry.World(Root).TryGetBodyState(Owner,out var Receiver));
        Assert.Equal(Jump,Receiver.Velocity.Linear);
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(1,0,out var Replanned));
        Assert.Equal(Predicted.Position,Replanned.Position);
        Assert.Equal(OrbitVelocity+Jump,Replanned.Velocity);
        Assert.Equal(1UL,Graph.Current.Tick);
        Assert.Equal(Replanned.Position,Graph.Current.GetPose(OrbitFrame).Position);
        Assert.True(Graph.Current.TryGetLocalKinematics(OrbitFrame,out var Kinematics,out _));
        Assert.Equal(Replanned.Velocity,Kinematics.Linear);
        Assert.True(Registry.World(ProbeFrame).TryGetBodyState(Probe,out var After));
        Logical.Vector3 選んだ値3;
        if(DistantChild){
            選んだ値3=Jump;
        }else{
            選んだ値3=-Jump;
        }
        Assert.Equal(選んだ値3,After.Velocity.Linear);
        Assert.True(Graph.Current.TryTransformRigidMotionRelativeTo(After.Position,new(After.Velocity.Linear,After.Velocity.Angular),
            ProbeFrame,Root,OrbitOrigin,out _,out _,out var Inertial));
        Assert.Equal(OrbitVelocity,Inertial.Linear);
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(2,0,out var Next));
        Assert.Equal(Replanned.Position+Replanned.Velocity/64,Next.Position);
        Assert.True(RootDomain.MutableWorld.Remove(Ball));
        Registry.Step(2,64,true);
        Assert.Empty(Registry.LastTerrainReactions.ToArray());
        Assert.Equal(Next.Position,Graph.Current.GetPose(OrbitFrame).Position);
        Assert.True(Graph.Current.TryGetLocalKinematics(OrbitFrame,out var NextKinematics,out _));
        Assert.Equal(Replanned.Velocity,NextKinematics.Linear);
    }
    [Fact,Trait("Category","Unit")]public void OrbitalTerrainCoverageFollowsAnIntegratedBodyAcrossCells(){
        var Root=ReferenceFrameId.Root;
        var Earth=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000097");
        var Graph=new ReferenceFrameGraph(Root);
        long 選んだ値4;
        var 定数の条件1=LogicalScalar.TotalBits==64;
        if(定数の条件1){
            選んだ値4=100_000_000;
        }else{
            選んだ値4=149_597_870_700;
        }
        var Distance=LogicalScalar.FromInt64(選んだ値4);
        var OrbitPose=FramePose.Identity with{Position=new(Distance,0,0)};
        Graph.Add(Earth,Root,OrbitPose);
        Graph.SetPose(Earth,OrbitPose,new(new(24,0,0),default));
        Assert.True(Graph.TryInitialize(out _,out var Error),Error.Message);
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frame=>Graph.Current.Contains(Frame));
        var Planet=new Entity(1,1);
        var Ball=new Entity(2,1);
        var Timeline=Create([new(1,1,new(Distance,0,0),new(new(24,0,0),default))],0,8);
        Registry.ConfigureOrbitalTimeline(Graph,Timeline,[new(Root,Planet,new(Earth,0))]);
        Registry.ConfigureFrameSubsteps(Earth,1);
        Registry.ConfigureCrossFrameContacts(()=>Graph.Current,1);
        Registry.BeginSynchronization();
        var Radius=LogicalScalar.FromInt64(6_371_000);
        Registry.Get(Root).ApplyBody(new(Planet,1,new Collider{Shape=ColliderShape.Sphere,Radius=Radius,CollidesWith=PhysicsLayerMask.None},
            new RigidBody{Mass=1_000_000,GravityFactor=0,AllowSleep=false},OrbitPose.Position,LogicalQuaternion.Identity,default));
        var BallDomain=Registry.Get(Earth);
        BallDomain.ApplyBody(new(Ball,2,new Collider{Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,200),Layer=new(2)},
            new RigidBody{Mass=LogicalScalar.FromRatio(41,10_000),GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousDynamic},
            new(1,Radius+1,-2),LogicalQuaternion.Identity,new(){Linear=new(1024,0,0)}));
        var Settings=new TerrainSettings(TerrainShape.Sphere,default,Radius,8,20,HeightRangeMeters:0);
        var Entities=new Dictionary<TerrainCellKey,Entity>();
        using var Region=new PhysicsTerrainRegion(Registry,Earth,Settings,FlatTerrainHeightField.Instance,"orbit/sweep",
            Key=>{
                if(!Entities.TryGetValue(Key,out var Entity)){Entities.Add(Key,Entity=new Entity(100+Entities.Count,1));}
                return Entity;
            },32,new PhysicsMaterial());
        HashSet<ulong>HitCells=[];
        Entity[]Focus=[Ball];
        Region.AttachToFixedStep(()=>Graph.Current,()=>Focus);
        var World=BallDomain.MutableWorld;
        for(ulong Tick=1;Tick<=128;Tick++){
            Registry.Step(Tick,64,true);
            Assert.Equal((Tick,PhysicsUpdateStatus.Success),Region.LastFixedStepSynchronization!.Value);
            Assert.Equal(Tick,Graph.Current.Tick);
            Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(Tick,0,out var Sample));
            Assert.Equal(OrbitPose.Position+new Logical.Vector3(24*LogicalScalar.FromRatio((long)Tick,64),0,0),Sample.Position);
            Assert.Equal(Sample.Position,Graph.Current.GetPose(Earth).Position);
            Assert.True(World.TryGetBodyState(Ball,out var State));
            Assert.Equal((long)Tick*16+1,State.Position.R);
            List<PhysicsRayHit>Hits=[];
            Assert.Equal(PhysicsQueryStatus.Success,World.Raycast(new(State.Position,-Logical.Vector3.UnitU,2),
                PhysicsLayerMask.FromLayer(0),Hits).Status);
            HitCells.Add(Assert.Single(Hits).StableId);
            Assert.Equal(Region.ActiveCellCount,World.Shapes.Count);
            Assert.Equal(Region.ActiveCellCount+1,World.BodyCount);
        }
        Assert.True(HitCells.Count>100);
        Assert.Equal(128UL,Timeline.EndTick);
    }
    [Fact,Trait("Category","Unit")]public void AnInvalidFrameRegistrationDoesNotQueueAnyOfTheBatch(){
        var Root=ReferenceFrameId.Root;
        var Frame=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000093");
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(Frame,Root,FramePose.Identity);
        Assert.True(Graph.TryCommit(1,out _,out var Error),Error.Message);
        var Timeline=Create(Pair(),2,16);
        OrbitalFrameBinding[]Bindings=[new(Frame,0),new(Frame,1)];
        Assert.Equal(OrbitalStepStatus.InvalidInput,Timeline.Enqueue(Graph,Root,10,Bindings,new OrbitalFrameSample[2]));
        Assert.True(Graph.TryCommit(10,out var Snapshot,out Error),Error.Message);
        Assert.Equal(FramePose.Identity,Snapshot.GetPose(Frame));
    }
    private static Runtime.Physics.OrbitalTimeline Create(Orbit.OrbitalBody[]Bodies,ulong Start,int StepTicks){
        Assert.Equal(OrbitalStepStatus.Success,Runtime.Physics.OrbitalTimeline.Create(Bodies,Start,64,StepTicks,1,out var Timeline));
        return Assert.IsType<Runtime.Physics.OrbitalTimeline>(Timeline);
    }
    private static Orbit.OrbitalBody[]Pair()=>[new(1,1,new(2,0,0),default),new(2,4,new(6,0,0),default)];
    private static void Near(LogicalScalar Value,LogicalScalar Expected,LogicalScalar Limit)=>
        Assert.True(Value>=Expected-Limit&&Value<=Expected+Limit,$"Expected {Expected} ± {Limit}, actual {Value}.");
}
[RunsAfter(typeof(PhysicsStableIdSpawn))]
internal struct OrbitalCheckpointBodySpawn:ISystem{
    public void Spawn(ref Entities.Transform Pose,ref RigidBody Body){}
}
