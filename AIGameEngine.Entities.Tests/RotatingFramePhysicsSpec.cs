using AIGameEngine.Contracts;
using AIGameEngine.Runtime.Physics;
using AIGameEngine.Numerics.World;
using Xunit.Abstractions;
namespace AIGameEngine.Entities.Tests;
public sealed class RotatingFramePhysicsSpec(ITestOutputHelper Output){
    private static readonly ReferenceFrameId MovingFrame=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000051");
    private static readonly ReferenceFrameId Child=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000052");
    [Fact,Trait("Category","Unit")]public void NestedFramesComposeTheirOriginAndAngularAccelerations(){
        var Root=ReferenceFrameId.Root;
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(MovingFrame,Root,FramePose.Identity);
        Graph.Add(Child,MovingFrame,FramePose.Identity);
        Graph.SetPose(MovingFrame,FramePose.Identity with{Position=FarOrigin()},new(default,new(0,2,0)),
            new(new(0,3,0),new(0,LogicalScalar.FromRatio(1,2),0)));
        Graph.SetPose(Child,FramePose.Identity with{Position=new(4,0,0)},new(new(0,0,1),new(1,0,0)),
            new(new(0,0,4),new(0,0,3)));
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        Assert.True(Frames.TryGetFrameDynamics(Child,out var Dynamics));
        Assert.Equal(new Logical.Vector3(1,2,0),Dynamics.AngularVelocity);
        Assert.Equal(new Logical.Vector3(-12,3,2),Dynamics.Acceleration.Linear);
        Assert.Equal(new Logical.Vector3(0,LogicalScalar.FromRatio(1,2),1),Dynamics.Acceleration.Angular);
        Graph.SetPose(Child,FramePose.Identity with{Scale=new(2,1,1)});
        Assert.True(Graph.TryCommit(2,out Frames,out Error),Error.Message);
        Assert.False(Frames.TryGetFrameDynamics(Child,out _));
        Assert.False(Frames.TryGetFrameDynamics(default,out _));
    }
    [Fact,Trait("Category","Unit")]public void ForceFreeSphereFollowsTheSameInertialTrajectoryInAnAcceleratingRotatingDomain(){
        var Root=ReferenceFrameId.Root;
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(MovingFrame,Root,FramePose.Identity);
        var InitialFrameVelocity=new Logical.Vector3(2,LogicalScalar.FromRatio(1,2),-1);
        var LinearAcceleration=new Logical.Vector3(LogicalScalar.FromRatio(3,10),LogicalScalar.FromRatio(2,10),LogicalScalar.FromRatio(-1,10));
        var Spin=LogicalScalar.FromRatio(1,4);
        var AngularAcceleration=LogicalScalar.FromRatio(1,5);
        const int Rate=240;
        var Start=FarOrigin()+new Logical.Vector3(2,4,6);
        var Velocity=new Logical.Vector3(LogicalScalar.FromRatio(3,2),LogicalScalar.FromRatio(1,4),LogicalScalar.FromRatio(-3,4));
        var Ball=new Entity(1,1);
        var Shape=new Collider{Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,2)};
        var Rigid=new RigidBody{GravityFactor=0,AllowSleep=false};
        var Moving=new DeterministicPhysicsWorld();
        var Inertial=new DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,Inertial.Upsert(new(Ball,1,Shape,Rigid,Start,LogicalQuaternion.Identity,
            new PhysicsVelocity{Linear=Velocity})));
        Assert.True(Inertial.TryGetBodyState(Ball,out var Initial));
        var Frames=Sample(0);
        Assert.True(Initial.TryExpressInMovingFrame(Frames,Root,MovingFrame,out var Expressed));
        Assert.Equal(PhysicsUpdateStatus.Success,Moving.Upsert(new(Ball,1,Shape,Rigid,Expressed.Position,Expressed.Rotation,Expressed.Velocity)));
        for(var Step=0;Step<Rate;Step++){
            Assert.True(Frames.TryGetFrameDynamics(MovingFrame,out var Dynamics));
            Moving.ConfigureFrameDynamics(Dynamics);
            Moving.Step((ulong)Step+1,Rate);
            Inertial.Step((ulong)Step+1,Rate);
            Assert.DoesNotContain(Moving.Events,Item=>Item.Type==PhysicsEventType.Fault);
            Frames=Sample(Step+1);
        }
        Assert.True(Moving.TryGetBodyState(Ball,out var Local));
        Assert.True(Inertial.TryGetBodyState(Ball,out var Expected));
        Assert.True(Local.TryExpressInMovingFrame(Frames,MovingFrame,Root,out var Actual));
        var Limit=LogicalScalar.FromRatio(1,100);
        Close(Actual.Position-Expected.Position,Limit);
        Close(Actual.Velocity.Linear-Expected.Velocity.Linear,Limit);
        Close(Actual.Velocity.Angular,Limit);
        Assert.True(Actual.Rotation.TryRotate(Logical.Vector3.UnitF,out var Heading));
        Close(Heading-Logical.Vector3.UnitF,Limit);
        Output.WriteLine($"Logical{LogicalScalar.TotalBits}: position error {MaxComponent(Actual.Position-Expected.Position)} m, "
            +$"velocity error {MaxComponent(Actual.Velocity.Linear-Expected.Velocity.Linear)} m/s, "
            +$"angular velocity error {MaxComponent(Actual.Velocity.Angular)} rad/s.");
        ReferenceFrameSnapshot Sample(int Index){
            var Time=LogicalScalar.FromRatio(Index,Rate);
            var Angle=Spin*Time+AngularAcceleration*Time*Time/2;
            Assert.True(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitU,Angle,out var Rotation));
            var Position=FarOrigin()+InitialFrameVelocity*Time+LinearAcceleration*Time*Time/2;
            Graph.SetPose(MovingFrame,new FramePose(Position,Rotation,Logical.Vector3.One),
                new(InitialFrameVelocity+LinearAcceleration*Time,new(0,Spin+AngularAcceleration*Time,0)),
                new(LinearAcceleration,new(0,AngularAcceleration,0)));
            Assert.True(Graph.TryCommit((ulong)Index+1,out var Snapshot,out var Error),Error.Message);
            return Snapshot;
        }
    }
    [Fact,Trait("Category","Unit")]public void DeferredImpulsesFollowTheRotatingAxesWithoutChangingTheirInertialDirection(){
        var World=new DeterministicPhysicsWorld();
        var Entity=new Entity(1,1);
        var Body=PhysicsBodyDescription.CreateDynamicBox(Entity,default,Logical.Vector3.One,1)
            with{RigidBody=new RigidBody{GravityFactor=0}};
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Body));
        Assert.True(World.TryGetBodyState(Entity,out var State));
        State=State with{DeferredLinearImpulse=Logical.Vector3.UnitR,DeferredAngularImpulse=Logical.Vector3.UnitF};
        Assert.True(World.TryApplyCacheFrame(new PhysicsCacheFrame(0,[State],[]),out var Error),Error);
        World.ConfigureFrameDynamics(new FrameDynamics(Logical.Vector3.UnitU,default));
        World.Step(1,256);
        Assert.True(World.TryGetBodyState(Entity,out var After));
        Assert.True(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitU,LogicalScalar.FromRatio(1,256),out var Rotation));
        Assert.True(Rotation.TryRotate(After.DeferredLinearImpulse,out var Linear));
        Assert.True(Rotation.TryRotate(After.DeferredAngularImpulse,out var Angular));
        var Limit=LogicalScalar.FromRatio(1,1_000_000);
        Close(Linear-Logical.Vector3.UnitR,Limit);
        Close(Angular-Logical.Vector3.UnitF,Limit);
    }
    [Fact,Trait("Category","Unit")]public void DomainTransferOfSleepingBodyPreservesItsInertialMotionAndWakesIt(){
        var Root=ReferenceFrameId.Root;
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(MovingFrame,Root,FramePose.Identity);
        Graph.SetPose(MovingFrame,FramePose.Identity with{Position=new(20,0,0)},new(new(5,0,0),new(0,1,0)));
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        var Source=new DeterministicPhysicsWorld();
        var Destination=new DeterministicPhysicsWorld();
        Assert.True(Frames.TryGetFrameDynamics(MovingFrame,out var Dynamics));
        Source.ConfigureFrameDynamics(Dynamics);
        var Body=new Entity(1,1);
        Assert.Equal(PhysicsUpdateStatus.Success,Source.Upsert(PhysicsBodyDescription.CreateDynamicBox(Body,new(3,0,0),Logical.Vector3.One,1)
            with{RigidBody=new RigidBody{GravityFactor=0}}));
        Source.Commands.Sleep(1,10,1,Body);
        Source.Step(1);
        Assert.True(Source.TryGetBodyState(Body,out var Initial));
        Assert.True(Initial.IsSleeping);
        Assert.True(Source.TryTransferRigidBody(Body,Destination,Frames,MovingFrame,Root,out var Converted,out var TransferError),TransferError);
        Assert.Equal(new Logical.Vector3(23,0,0),Converted.Position);
        Assert.Equal(new Logical.Vector3(5,0,-3),Converted.Velocity.Linear);
        Assert.Equal(new Logical.Vector3(0,1,0),Converted.Velocity.Angular);
        Assert.False(Converted.IsSleeping);
        Assert.True(Destination.TryGetBodyState(Body,out var Stored));
        Assert.Equal(Converted,Stored);
        Assert.False(Source.TryGetBodyState(Body,out _));
    }
    [Theory,Trait("Category","Unit")][InlineData(1)][InlineData(-1)][InlineData(0)]public void OrbitalDynamicsEvaluatesTheCentripetalAccelerationInSiUnits(int TimeScale){
        var Root=ReferenceFrameId.Root;
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(MovingFrame,Root,FramePose.Identity);
        Assert.True(Graph.TryCommit(1,out _,out var Error),Error.Message);
        var Axis=FarOrigin().R;
        var Eccentricity=LogicalScalar.FromRatio(1,4);
        var MeanMotion=LogicalScalar.ParseInvariant("0.00000000332");
        var Provider=new KeplerFramePoseProvider(MovingFrame,new(Axis,Eccentricity,0,0,0,0,MeanMotion,2));
        Assert.True(Provider.TryEnqueueDynamics(Graph,new(2,LogicalScalar.FromInt64(TimeScale)),60,out _,out var OrbitError),OrbitError.Message);
        Assert.True(Graph.TryCommit(2,out var Frames,out Error),Error.Message);
        Assert.True(Frames.TryGetFrameDynamics(MovingFrame,out var Dynamics));
        double Double(LogicalScalar Value)=>double.Parse(Value.ToStringInvariant(),System.Globalization.CultureInfo.InvariantCulture);
        var Expected=-Double(Axis)*Math.Pow(Double(MeanMotion)*60*TimeScale,2)/Math.Pow(1-Double(Eccentricity),2);
        double Limit;
        var 精度=LogicalScalar.TotalBits;
        if(精度==64){
            Limit=1e-8;
        }else{
            Limit=1e-10;
        }
        Assert.InRange(Double(Dynamics.Acceleration.Linear.R),Expected-Limit,Expected+Limit);
        Assert.Equal(LogicalScalar.Zero,Dynamics.Acceleration.Linear.U);
        Assert.Equal(LogicalScalar.Zero,Dynamics.Acceleration.Linear.F);
        Assert.Equal(default,Dynamics.Acceleration.Angular);
    }
    private static Logical.Vector3 FarOrigin(){
        long 選んだ値;
        var 定数の条件1=LogicalScalar.TotalBits==64;
        if(定数の条件1){
            選んだ値=100_000_000;
        }else{
            選んだ値=149_597_870_700;
        }
        return new(LogicalScalar.FromInt64(選んだ値),0,0);
    }
    private static LogicalScalar MaxComponent(Logical.Vector3 Value){
        static LogicalScalar Abs(LogicalScalar X){
            if(X<0){
                return-X;
            }else{
                return X;
            }
        }
        var R=Abs(Value.R);var U=Abs(Value.U);var F=Abs(Value.F);
        LogicalScalar Largest;
        if(R>U){
            Largest=R;
        }else{
            Largest=U;
        }
        if(Largest>F){
            return Largest;
        }else{
            return F;
        }
    }
    private static void Close(Logical.Vector3 Difference,LogicalScalar Limit){
        Assert.True(Difference.R>=-Limit&&Difference.R<=Limit&&Difference.U>=-Limit&&Difference.U<=Limit&&
            Difference.F>=-Limit&&Difference.F<=Limit,$"Error {Difference} exceeds {Limit}.");
    }
}
