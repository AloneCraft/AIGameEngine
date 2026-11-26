using CSharpGameEngine.Contracts;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.World;
using System.Buffers.Binary;
using System.Security.Cryptography;
using Orbit=CSharpGameEngine.Runtime.Physics.Physics<CSharpGameEngine.Numerics.LogicalScalar>;

namespace CSharpGameEngine.Entities.Tests;

public sealed class OrbitalTimelineSpec {
    [Fact]
    public void RestoredFrameGraphAndOrbitPublishIdenticalNextTicks(){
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
        OrbitalFrameBinding[] Bindings=[new(OrbitFrame,0)];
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

        Assert.Equal(OrbitalCheckpointStatus.Success,OrbitalTimeline.RestoreCheckpoint(Timeline.CaptureCheckpoint(),out var RestoredOrbit));
        Assert.NotNull(RestoredOrbit);
        for(ulong Tick=2;Tick<=34;Tick++){
            Assert.Equal(OrbitalStepStatus.Success,Timeline.Enqueue(Graph,Root,Tick,Bindings,Samples));
            Assert.Equal(OrbitalStepStatus.Success,RestoredOrbit.Enqueue(Restored,Root,Tick,Bindings,Samples));
            Assert.True(Graph.TryCommit(Tick,out var OriginalFrame,out Error),Error.Message);
            Assert.True(Restored.TryCommit(Tick,out var ResumedFrame,out Error),Error.Message);
            var Local=new Logical.Vector3(1,2,3);
            var Motion=new FrameMotion(new(4,5,6),new(1,0,0));
            Assert.True(OriginalFrame.TryTransformRigidMotion(Local,Motion,Surface,Root,out var Position,out var Orientation,out var Velocity));
            Assert.True(ResumedFrame.TryTransformRigidMotion(Local,Motion,Surface,Root,out var ResumedPosition,out var ResumedOrientation,out var ResumedVelocity));
            Assert.Equal((Position,Orientation,Velocity),(ResumedPosition,ResumedOrientation,ResumedVelocity));
            Assert.True(OriginalFrame.TryGetFrameDynamics(Surface,out var Dynamics));
            Assert.True(ResumedFrame.TryGetFrameDynamics(Surface,out var ResumedDynamics));
            Assert.Equal(Dynamics,ResumedDynamics);
        }
        Assert.Equal(Graph.CaptureCheckpoint(),Restored.CaptureCheckpoint());
    }

    [Fact]
    public void FrameCheckpointRejectsDamagedDataAndAValidDigestWithCyclicTopology(){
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

    [Fact]
    public void CheckpointResumesThePublishedIntervalAndSignedImpulseRemainderExactly(){
        var Quantum=LogicalNumeric.PrecisionStep;
        Orbit.OrbitalBody[] Bodies=[new(1,1,new(10,0,0),new(new(1+Quantum*3,0,0),default))];
        Assert.Equal(OrbitalStepStatus.Success,OrbitalTimeline.Create(Bodies,100,64,32,3,out var Original));
        Assert.NotNull(Original);
        Assert.Equal(OrbitalStepStatus.Success,Original.ApplyPhysicalImpulses(116,[new(0,2,new(12,0,0))]));
        var SmallImpulse=new OrbitalPhysicalImpulse(0,3,new(Quantum,0,0));
        Assert.Equal(OrbitalStepStatus.Success,Original.ApplyPhysicalImpulses(120,[SmallImpulse]));
        Assert.Equal(SmallImpulse.Impulse,Original.GetDeferredPhysicalImpulse(0));

        var Artifact=Original.CaptureCheckpoint();
        Assert.Equal(OrbitalCheckpointStatus.Success,OrbitalTimeline.RestoreCheckpoint(Artifact,out var Restored));
        Assert.NotNull(Restored);
        Assert.Equal(Artifact,Restored.CaptureCheckpoint());
        Assert.Equal(Original.StartTick,Restored.StartTick);
        Assert.Equal(Original.EndTick,Restored.EndTick);
        Assert.Equal(Original.GetDeferredPhysicalImpulse(0),Restored.GetDeferredPhysicalImpulse(0));
        Assert.Equal(OrbitalStepStatus.OutsideRetainedInterval,Restored.ApplyPhysicalImpulses(119,[SmallImpulse]));
        AssertSameSamples(Original,Restored,116,120,1);

        var NextImpulse=SmallImpulse with {Impulse=new(Quantum*14,0,0)};
        Assert.Equal(OrbitalStepStatus.Success,Original.ApplyPhysicalImpulses(121,[NextImpulse]));
        Assert.Equal(OrbitalStepStatus.Success,Restored.ApplyPhysicalImpulses(121,[NextImpulse]));
        Assert.Equal(Original.GetDeferredPhysicalImpulse(0),Restored.GetDeferredPhysicalImpulse(0));
        AssertSameSamples(Original,Restored,121,200,1);
        Assert.Equal(Original.CaptureCheckpoint(),Restored.CaptureCheckpoint());
    }

    [Fact]
    public void CheckpointReplaysMutualGravityAcrossMultipleIntegrationWindows(){
        var Original=Create([
            new(1,1,new(-2,0,0),new(new(0,0,-LogicalScalar.FromRatio(1,4)),default)),
            new(2,1,new(2,0,0),new(new(0,0,LogicalScalar.FromRatio(1,4)),default))],10,16);
        Assert.Equal(OrbitalStepStatus.Success,Original.Sample(42,1,out _));
        var Artifact=Original.CaptureCheckpoint();
        Assert.Equal(OrbitalCheckpointStatus.Success,OrbitalTimeline.RestoreCheckpoint(Artifact,out var Restored));
        Assert.NotNull(Restored);
        AssertSameSamples(Original,Restored,Original.StartTick,90,2);
        Assert.Equal(Original.CaptureCheckpoint(),Restored.CaptureCheckpoint());
    }

    [Fact]
    public void CheckpointRejectsCorruptionMismatchedProfileAndInvalidRecordCount(){
        var Artifact=Create(Pair(),5,16).CaptureCheckpoint();
        Assert.Equal(OrbitalCheckpointStatus.InvalidData,OrbitalTimeline.RestoreCheckpoint(Artifact.AsSpan()[..^1],out var Truncated));
        Assert.Null(Truncated);
        var Corrupted=(byte[])Artifact.Clone();
        Corrupted[^33]^=1;
        Assert.Equal(OrbitalCheckpointStatus.InvalidData,OrbitalTimeline.RestoreCheckpoint(Corrupted,out var Damaged));
        Assert.Null(Damaged);

        var OtherProfile=(byte[])Artifact.Clone();
        OtherProfile[9]^=1;
        SHA256.HashData(OtherProfile.AsSpan()[..^32],OtherProfile.AsSpan()[^32..]);
        Assert.Equal(OrbitalCheckpointStatus.NumericProfileMismatch,OrbitalTimeline.RestoreCheckpoint(OtherProfile,out var Incompatible));
        Assert.Null(Incompatible);

        var WrongCount=(byte[])Artifact.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(WrongCount.AsSpan(9+WrongCount[8]+24),int.MaxValue);
        SHA256.HashData(WrongCount.AsSpan()[..^32],WrongCount.AsSpan()[^32..]);
        Assert.Equal(OrbitalCheckpointStatus.InvalidData,OrbitalTimeline.RestoreCheckpoint(WrongCount,out var Incomplete));
        Assert.Null(Incomplete);
    }

    private static void AssertSameSamples(OrbitalTimeline Original,OrbitalTimeline Restored,ulong Start,ulong End,int Count){
        for(ulong Tick=Start;Tick<=End;Tick++){
            for(int BodyIndex=0;BodyIndex<Count;BodyIndex++){
                Assert.Equal(OrbitalStepStatus.Success,Original.Sample(Tick,BodyIndex,out var Expected));
                Assert.Equal(OrbitalStepStatus.Success,Restored.Sample(Tick,BodyIndex,out var Actual));
                Assert.Equal(Expected,Actual);
            }
        }
    }

    [Fact]
    public void InitialFramesCanBePublishedBeforeTheFirstTickAndKeepTheirSpin(){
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

        Orbit.OrbitalBody[] Bodies=[new(1,1,default,new(new(1,0,0),default))];
        var Timeline=Create(Bodies,0,32);
        Span<OrbitalFrameSample> Samples=stackalloc OrbitalFrameSample[1];
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Enqueue(Graph,Root,1,[new(Frame,0)],Samples));
        Assert.True(Graph.TryCommit(1,out var Next,out Error),Error.Message);
        Assert.True(Next.TryGetLocalKinematics(Frame,out var Motion,out var Acceleration));
        Assert.Equal(Samples[0].Velocity,Motion.Linear);
        Assert.Equal(Spin,Motion.Angular);
        Assert.Equal(SpinAcceleration,Acceleration.Angular);
    }

    [Fact]
    public void PhysicalReactionRestartsTheOrbitAtTheSampledPosition(){
        Orbit.OrbitalBody[] Bodies=[new(1,2,new(100,0,0),new(new(16,0,0),default))];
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

    [Fact]
    public void PhysicalImpulsesBelowTheOrbitalQuantumKeepTheirSignedRemainder(){
        Orbit.OrbitalBody[] Bodies=[new(1,1,default,default)];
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

    [Fact]
    public void PhysicalImpulseUsesMetresEvenWhenTheOrbitUsesKilometres(){
        Orbit.OrbitalBody[] Bodies=[new(1,5,new(1,0,0),default)];
        Assert.Equal(OrbitalStepStatus.Success,OrbitalTimeline.Create(Bodies,1,64,32,1000,out var Timeline));
        Assert.NotNull(Timeline);

        Assert.Equal(OrbitalStepStatus.Success,Timeline.ApplyPhysicalImpulses(17,[new(0,2,new(4000,0,0))]));
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(17,0,out var AtImpact));
        Assert.Equal(new Logical.Vector3(1000,0,0),AtImpact.Position);
        Assert.Equal(new Logical.Vector3(2000,0,0),AtImpact.Velocity);
        Assert.Equal(default,Timeline.GetDeferredPhysicalImpulse(0));
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(49,0,out var Predicted));
        Assert.Equal(new Logical.Vector3(2000,0,0),Predicted.Position);
    }

    [Fact]
    public void FailedImpulsePredictionKeepsTheCurrentWindowAndRemainder(){
        Orbit.OrbitalBody[] Bodies=[new(1,1,new(LogicalScalar.MaxValue-2,0,0),default)];
        var Timeline=Create(Bodies,1,32);
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(17,0,out var Before));
        Assert.Equal(OrbitalStepStatus.OutOfRange,Timeline.ApplyPhysicalImpulses(17,[new(0,1,new(10,0,0))]));
        Assert.Equal(1UL,Timeline.StartTick);
        Assert.Equal(33UL,Timeline.EndTick);
        Assert.Equal(default,Timeline.GetDeferredPhysicalImpulse(0));
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(17,0,out var After));
        Assert.Equal(Before,After);
    }
    [Fact]
    public void SamplesAtFineTicksWithoutAdvancingTheOrbitUntilTheBoundary(){
        var Distant=LogicalScalar.FromInt64(LogicalScalar.TotalBits==64?100_000_000:149_597_870_700);
        Orbit.OrbitalBody[] Bodies=[new(1,2,new(Distant,0,0),new(new(16,0,0),default))];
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

    [Fact]
    public void SamplesPositionVelocityAndAccelerationContinuouslyAcrossAnOrbitalStep(){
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

    [Fact]
    public void LocalPhysicsReadsFineFrameSamplesFromTheSameOrbitalWindow(){
        var Root=ReferenceFrameId.Root;
        var First=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000091");
        var Second=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000092");
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(First,Root,FramePose.Identity);
        Graph.Add(Second,Root,FramePose.Identity);
        Assert.True(Graph.TryCommit(1,out _,out var Error),Error.Message);
        var Timeline=Create(Pair(),2,16);
        OrbitalFrameBinding[] Bindings=[new(First,0),new(Second,1)];
        var Samples=new OrbitalFrameSample[2];
        var World=new DeterministicPhysicsWorld();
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
                var Setup=PhysicsBodyDescription.CreateDynamicBox(Body,default,Logical.Vector3.One,1) with {
                    RigidBody=new RigidBody{GravityFactor=0,AllowSleep=false},Velocity=new() {Linear=-Samples[0].Velocity},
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

    [Fact]
    public void AnInvalidFrameRegistrationDoesNotQueueAnyOfTheBatch(){
        var Root=ReferenceFrameId.Root;
        var Frame=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000093");
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(Frame,Root,FramePose.Identity);
        Assert.True(Graph.TryCommit(1,out _,out var Error),Error.Message);
        var Timeline=Create(Pair(),2,16);
        OrbitalFrameBinding[] Bindings=[new(Frame,0),new(Frame,1)];
        Assert.Equal(OrbitalStepStatus.InvalidInput,Timeline.Enqueue(Graph,Root,10,Bindings,new OrbitalFrameSample[2]));
        Assert.True(Graph.TryCommit(10,out var Snapshot,out Error),Error.Message);
        Assert.Equal(FramePose.Identity,Snapshot.GetPose(Frame));
    }

    private static OrbitalTimeline Create(Orbit.OrbitalBody[] Bodies,ulong Start,int StepTicks){
        Assert.Equal(OrbitalStepStatus.Success,OrbitalTimeline.Create(Bodies,Start,64,StepTicks,1,out var Timeline));
        return Assert.IsType<OrbitalTimeline>(Timeline);
    }

    private static Orbit.OrbitalBody[] Pair()=>[new(1,1,new(2,0,0),default),new(2,4,new(6,0,0),default)];

    private static void Near(LogicalScalar Value,LogicalScalar Expected,LogicalScalar Limit)=>
        Assert.True(Value>=Expected-Limit&&Value<=Expected+Limit,$"Expected {Expected} ± {Limit}, actual {Value}.");
}
