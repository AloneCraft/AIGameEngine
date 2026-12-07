using AIGameEngine.Runtime.Components.Physics;
using AIGameEngine.Contracts;
using Fixed128=AIGameEngine.Numerics.FixedScalar<AIGameEngine.Numerics.Q64_64>;
using Fixed192=AIGameEngine.Numerics.FixedScalar<AIGameEngine.Numerics.Q96_96>;
using RuntimePhysics=AIGameEngine.Runtime.Physics;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed partial class Physics{
    [Fact,Trait("Category","Unit")]public void GenericRotationRetainsTheLogicalAxisAngleResultForForwardAndBackwardSteps(){
        var Half=LogicalScalar.FromRatio(1,2);
        var Initial=new LogicalQuaternion(Half,Half,Half,Half);
        var Angular=new Logical.Vector3(1,2,-3);
        Assert.True(LogicalScalar.TrySquareRoot(Angular.LengthSquared,out var Speed));
        Assert.True(Angular.TryNormalize(out var Axis));
        foreach(var Seconds in new[]{Half,-Half,LogicalScalar.Zero}){
            Assert.True(LogicalQuaternion.TryCreateAxisAngle(Axis,Speed*Seconds,out var Delta));
            Assert.True(LogicalQuaternion.TryMultiply(Delta,Initial,out var Unnormalized));
            Assert.True(Unnormalized.TryNormalize(out var Expected));
            var Rotation=new Space<LogicalScalar>.Rotation(Initial.R,Initial.U,Initial.F,Initial.W);
            Assert.True(Physics<LogicalScalar>.TryAdvanceRotation<ProfileScalarMath>(ref Rotation,new(1,2,-3),Seconds));
            Assert.Equal(Expected,new LogicalQuaternion(Rotation.R,Rotation.U,Rotation.F,Rotation.W));
        }
    }
    [Fact,Trait("Category","Unit")]public void GenericAngularStepAdvancesTheOrientationUsingTheDampedSpeed(){
        var Pose=new Space<double>.Rotation(0,0,0,1);
        var Velocity=new Physics<double>.AngularVelocity(0,0,0);
        var Remainder=default(Physics<double>.AngularImpulseRemainder);
        Assert.True(Physics<double>.TryAdvanceAngular<FloatingPointMath<double>>(
            ref Pose,ref Velocity,ref Remainder,new(2,2,2),new(0,8,0),.5,.5));
        Assert.Equal(new Physics<double>.AngularVelocity(0,1.5,0),Velocity);
        Assert.InRange(Pose.U,Math.Sin(.375)-1e-14,Math.Sin(.375)+1e-14);
        Assert.InRange(Pose.W,Math.Cos(.375)-1e-14,Math.Cos(.375)+1e-14);
        var Single=new Space<float>.Rotation(0,0,0,1);
        Assert.True(Physics<float>.TryAdvanceRotation<FloatingPointMath<float>>(ref Single,new(0,1.5f,0),.5f));
        Assert.InRange(Single.U,(float)Pose.U-1e-6f,(float)Pose.U+1e-6f);
        Assert.InRange(Single.W,(float)Pose.W-1e-6f,(float)Pose.W+1e-6f);
    }
    [Fact,Trait("Category","Unit")]public void IndependentFixedFormatsAdvanceAndReverseAroundTheSameAxis(){
        Verify<Fixed128,Fixed128>(Fixed128.One/Fixed128.FromInt64(2),Fixed128.FromInt64(2));
        Verify<Fixed192,Fixed192>(Fixed192.One/Fixed192.FromInt64(2),Fixed192.FromInt64(2));
        static void Verify<T,TMath>(T Half,T Two)where T:unmanaged where TMath:struct,IScalarMath<T>{
            var Rotation=new Space<T>.Rotation(TMath.Zero,TMath.Zero,TMath.Zero,TMath.One);
            var Velocity=default(Physics<T>.AngularVelocity);
            var Remainder=default(Physics<T>.AngularImpulseRemainder);
            Assert.True(Physics<T>.TryAdvanceAngular<TMath>(ref Rotation,ref Velocity,ref Remainder,
                new(TMath.One,TMath.One,TMath.One),new(TMath.Zero,Two,TMath.Zero),TMath.Zero,Half));
            Assert.Equal(new Physics<T>.AngularVelocity(TMath.Zero,TMath.One,TMath.Zero),Velocity);
            Assert.True(TMath.TryToSingle(Rotation.U,out var Sine));
            Assert.True(TMath.TryToSingle(Rotation.W,out var Cosine));
            Assert.Equal(MathF.Sin(.25f),Sine,6);
            Assert.Equal(MathF.Cos(.25f),Cosine,6);
            Assert.True(TMath.TrySubtract(TMath.Zero,Half,out var Backward));
            Assert.True(Physics<T>.TryAdvanceRotation<TMath>(ref Rotation,Velocity,Backward));
            Assert.True(TMath.TryToSingle(Rotation.U,out var ReturnedAxis));
            Assert.True(TMath.TryToSingle(Rotation.W,out var ReturnedScalar));
            Assert.Equal(0,ReturnedAxis,6);
            Assert.Equal(1,ReturnedScalar,6);
        }
    }
    [Fact,Trait("Category","Unit")]public void Fixed192CanReduceAnglesBeyondTheRangeOfTheDefaultWorldType(){
        var Angle=new Fixed192(new(ulong.MaxValue,ulong.MaxValue,long.MaxValue));
        Assert.True(Fixed192.TrySinCos(Angle,out var Sin,out var Cos));
        Assert.True(Fixed192.TryToSingle(Sin,out var ProjectedSine));
        Assert.True(Fixed192.TryToSingle(Cos,out var ProjectedCosine));
        // The stored angle differs from 2^95 by one Q96.96 unit, which is below this tolerance.
        var Limit=Math.ScaleB(1,95);
        Assert.Equal((float)Math.Sin(Limit),ProjectedSine,6);
        Assert.Equal((float)Math.Cos(Limit),ProjectedCosine,6);
    }
    [Fact,Trait("Category","Unit")]public void FixedRotationOverflowDoesNotCommitPartialTorqueUpdates(){
        var One=Fixed192.One;
        var Rotation=new Space<Fixed192>.Rotation(default,default,default,One);
        var Original=Rotation;
        var LargeSpeed=Fixed192.FromInt64(1L<<50);
        var OriginalVelocity=new Physics<Fixed192>.AngularVelocity(LargeSpeed,default,default);
        var Velocity=OriginalVelocity;
        var Remainder=default(Physics<Fixed192>.AngularImpulseRemainder);
        Assert.False(Physics<Fixed192>.TryAdvanceAngular<Fixed192>(ref Rotation,ref Velocity,ref Remainder,
            new(One,One,One),new(One,default,default),default,One));
        Assert.Equal(Original,Rotation);
        Assert.Equal(OriginalVelocity,Velocity);
        Assert.Equal(default,Remainder);
    }
    [Fact,Trait("Category","Unit")]public void ContinuousTorqueAndDampingUseTheSameRufAxesAcrossScalarFamilies(){
        Verify<float,FloatingPointMath<float>>(.5f,2,4,8,16);
        Verify<double,FloatingPointMath<double>>(.5d,2,4,8,16);
        Verify<LogicalScalar,ProfileScalarMath>(LogicalScalar.FromRatio(1,2),2,4,8,16);
        Verify<Fixed192,Fixed192>(Fixed192.One/Fixed192.FromInt64(2),Fixed192.FromInt64(2),
            Fixed192.FromInt64(4),Fixed192.FromInt64(8),Fixed192.FromInt64(16));
        static void Verify<T,TMath>(T Half,T Two,T Four,T Eight,T Sixteen)
            where T:unmanaged where TMath:struct,IScalarMath<T>{
            var Speed=default(Physics<T>.AngularVelocity);
            var Remainder=default(Physics<T>.AngularImpulseRemainder);
            Assert.True(Physics<T>.TryAdvanceAngularVelocity<TMath>(ref Speed,ref Remainder,
                new(Two,Four,Eight),new(Half,Half,Half,Half),new(Sixteen,Four,Eight),Half,Half));
            Assert.True(TMath.TryDivide(TMath.One,Four,out var Quarter));
            Assert.True(TMath.TrySubtract(TMath.One,Quarter,out var Expected));
            Assert.Equal(new Physics<T>.AngularVelocity(Expected,Expected,Expected),Speed);
            Assert.Equal(default,Remainder);
        }
    }
    [Fact,Trait("Category","Unit")]public void DampingScalesDeferredAngularMomentumAndInvalidUpdatesAreAtomic(){
        var Speed=new Physics<float>.AngularVelocity(16_777_216,0,0);
        var Remainder=default(Physics<float>.AngularImpulseRemainder);
        var Inertia=new Physics<float>.PrincipalInertia(4,1,2);
        var Identity=new Space<float>.Rotation(0,0,0,1);
        Assert.True(Physics<float>.TryAdvanceAngularVelocity<FloatingPointMath<float>>(ref Speed,ref Remainder,
            Inertia,Identity,new(2,0,0),1,.5f));
        Assert.Equal(new Physics<float>.AngularVelocity(8_388_608,0,0),Speed);
        Assert.Equal(new Physics<float>.AngularImpulseRemainder(.5f,0,0),Remainder);
        Assert.False(Physics<float>.TryAdvanceAngularVelocity<FloatingPointMath<float>>(ref Speed,ref Remainder,
            Inertia,default,new(2,0,0),1,.5f));
        Assert.False(Physics<float>.TryAdvanceAngularVelocity<FloatingPointMath<float>>(ref Speed,ref Remainder,
            Inertia,Identity,new(float.MaxValue,0,0),0,2));
        Assert.Equal(new Physics<float>.AngularVelocity(8_388_608,0,0),Speed);
        Assert.Equal(new Physics<float>.AngularImpulseRemainder(.5f,0,0),Remainder);
    }
    [Fact,Trait("Category","Unit")]public void GenericTorqueStepMatchesTheGameWorldAngularVelocityAndRemainder(){
        var Id=new Entity(1,1);
        var World=new RuntimePhysics.DeterministicPhysicsWorld();
        var Body=RuntimePhysics.PhysicsBodyDescription.CreateDynamicBox(Id,default,Logical.Vector3.One,3)with{
            RigidBody=new RuntimePhysics.RigidBody{Mass=3,AngularDamping=1,GravityFactor=0,AllowSleep=false},
        };
        Assert.Equal(RuntimePhysics.PhysicsUpdateStatus.Success,World.Upsert(Body));
        World.Commands.Torque(1,1,0,Id,new(12,6,-3));
        World.Step(1,8);
        Assert.True(World.TryGetBodyState(Id,out var Observed));
        var Moment=(LogicalScalar.One/3)*3*2;
        var Velocity=default(Physics<LogicalScalar>.AngularVelocity);
        var Remainder=default(Physics<LogicalScalar>.AngularImpulseRemainder);
        Assert.True(Physics<LogicalScalar>.TryAdvanceAngularVelocity<ProfileScalarMath>(ref Velocity,ref Remainder,
            new(Moment,Moment,Moment),new(0,0,0,1),new(12,6,-3),1,LogicalScalar.FromRatio(1,8)));
        Assert.Equal(new Logical.Vector3(Velocity.R,Velocity.U,Velocity.F),Observed.Velocity.Angular);
        Assert.Equal(new Logical.Vector3(Remainder.R,Remainder.U,Remainder.F),Observed.DeferredAngularImpulse);
    }
    [Fact,Trait("Category","Unit")]public void RotatedBodyKeepsAngularImpulseInDoubleUntilItsFloatSpeedCanRepresentTheChange(){
        const float InitialSpin=1_073_741_824f;
        var Speed=new Physics<float>.AngularVelocity(InitialSpin,0,0);
        var Remainder=new Physics<double>.AngularImpulseRemainder(16_777_216d,0,0);
        var Inertia=new Physics<double>.PrincipalInertia(2,4,1_048_576d);
        var Rotation=new Space<double>.Rotation(.5,.5,.5,.5);
        Assert.True(Physics<float>.TryApplyAngularImpulse<double,FloatingPointMath<double>,
            FloatingCoordinateEncoding<float>,FloatingCoordinateEncoding<double>>(ref Speed,ref Remainder,Inertia,Rotation,new(1,0,0)));
        Assert.Equal(new Physics<float>.AngularVelocity(InitialSpin,0,0),Speed);
        Assert.Equal(new Physics<double>.AngularImpulseRemainder(16_777_217d,0,0),Remainder);
        Assert.True(Physics<float>.TryApplyAngularImpulse<double,FloatingPointMath<double>,
            FloatingCoordinateEncoding<float>,FloatingCoordinateEncoding<double>>(ref Speed,ref Remainder,Inertia,Rotation,new(117_440_511d,0,0)));
        Assert.Equal(new Physics<float>.AngularVelocity(InitialSpin+128,0,0),Speed);
        Assert.Equal(default,Remainder);
    }
    [Fact,Trait("Category","Unit")]public void RotatedInertiaProjectsReferenceImpulseThroughTheCorrectLocalAxes(){
        var Half=LogicalScalar.FromRatio(1,2);
        var Speed=default(Physics<LogicalScalar>.AngularVelocity);
        var Remainder=default(Physics<LogicalScalar>.AngularImpulseRemainder);
        Assert.True(Physics<LogicalScalar>.TryApplyAngularImpulse<ProfileScalarMath>(
            ref Speed,ref Remainder,new(2,4,8),new(Half,Half,Half,Half),new(8,2,4)));
        Assert.Equal(new Physics<LogicalScalar>.AngularVelocity(1,1,1),Speed);
        Assert.Equal(default,Remainder);
    }
    [Fact,Trait("Category","Unit")]public void ReferenceAngularRemainderKeepsItsDirectionWhenTheBodyRotates(){
        const float InitialSpin=16_777_216f;
        var Speed=new Physics<float>.AngularVelocity(InitialSpin,0,0);
        var Remainder=default(Physics<float>.AngularImpulseRemainder);
        var Inertia=new Physics<float>.PrincipalInertia(4,1,2);
        Assert.True(Physics<float>.TryApplyAngularImpulse<FloatingPointMath<float>>(
            ref Speed,ref Remainder,Inertia,new(0,0,0,1),new(2,0,0)));
        Assert.Equal(new Physics<float>.AngularVelocity(InitialSpin,0,0),Speed);
        Assert.Equal(new Physics<float>.AngularImpulseRemainder(2,0,0),Remainder);
        Assert.False(Physics<float>.TryApplyAngularImpulse<FloatingPointMath<float>>(
            ref Speed,ref Remainder,Inertia,default,new(2,0,0)));
        Assert.Equal(new Physics<float>.AngularVelocity(InitialSpin,0,0),Speed);
        Assert.Equal(new Physics<float>.AngularImpulseRemainder(2,0,0),Remainder);
        Assert.True(Physics<float>.TryApplyAngularImpulse<FloatingPointMath<float>>(
            ref Speed,ref Remainder,Inertia,new(.5f,.5f,.5f,.5f),new(2,0,0)));
        Assert.Equal(new Physics<float>.AngularVelocity(InitialSpin+2,0,0),Speed);
        Assert.Equal(default,Remainder);
    }
    [Fact,Trait("Category","Unit")]public void OffCenterImpulseUsesEachPrincipalMomentInRufOrder(){
        Assert.True(Physics<LogicalScalar>.TryGetAngularImpulse<ProfileScalarMath>(new(1,2,3),new(4,-5,6),out var Impulse));
        Assert.Equal(new Physics<LogicalScalar>.AngularImpulse(27,6,-13),Impulse);
        var Speed=new Physics<LogicalScalar>.AngularVelocity(1,1,1);
        var Remainder=default(Physics<LogicalScalar>.AngularImpulseRemainder);
        Assert.True(Physics<LogicalScalar>.TryApplyPrincipalAngularImpulse<ProfileScalarMath>(
            ref Speed,ref Remainder,new(3,2,13),Impulse));
        Assert.Equal(new Physics<LogicalScalar>.AngularVelocity(10,4,0),Speed);
        Assert.Equal(default,Remainder);
    }
    [Fact,Trait("Category","Unit")]public void RoundedAngularImpulseAndInvalidInertiaPreserveUnappliedMomentum(){
        var Speed=new Physics<float>.AngularVelocity(16_777_216f,0,0);
        var Remainder=default(Physics<float>.AngularImpulseRemainder);
        Assert.True(Physics<float>.TryApplyPrincipalAngularImpulse<FloatingPointMath<float>>(
            ref Speed,ref Remainder,new(2,1,1),new(1,0,0)));
        Assert.Equal(new Physics<float>.AngularVelocity(16_777_216f,0,0),Speed);
        Assert.Equal(new Physics<float>.AngularImpulseRemainder(1,0,0),Remainder);
        Assert.False(Physics<float>.TryApplyPrincipalAngularImpulse<FloatingPointMath<float>>(
            ref Speed,ref Remainder,new(2,1,0),new(4,3,2)));
        Assert.Equal(new Physics<float>.AngularVelocity(16_777_216f,0,0),Speed);
        Assert.Equal(new Physics<float>.AngularImpulseRemainder(1,0,0),Remainder);
    }
    [Fact,Trait("Category","Unit")]public void DoubleAccumulatorPreservesAChangeTooSmallForFloatMomentumAndSpeed(){
        var Speed=new Physics<float>.Velocity(1_073_741_824f,0,0);
        var Remainder=new Physics<double>.LinearImpulseRemainder(16_777_216d,0,0);
        Assert.True(Physics<float>.TryApplyLinearImpulse<double,FloatingPointMath<double>,
            FloatingCoordinateEncoding<float>,FloatingCoordinateEncoding<double>>(ref Speed,ref Remainder,
            new(new(1_048_576f)),new(1d,0,0)));
        Assert.Equal(1_073_741_824f,Speed.R);
        Assert.Equal(16_777_217d,Remainder.R);
    }
    [Fact,Trait("Category","Unit")]public void WiderFixedAccumulatorKeepsImpulseSmallerThanTheVelocityGrid(){
        var Speed=new Physics<Fixed128>.Velocity(Fixed128.One,default,default);
        var Remainder=default(Physics<Fixed192>.LinearImpulseRemainder);
        var Divisor=Fixed192.FromInt64(1L<<40);
        var Impulse=Fixed192.One/Divisor/Divisor;
        Assert.True(Physics<Fixed128>.TryApplyLinearImpulse<Fixed192,Fixed192,Fixed128,Fixed192>(
            ref Speed,ref Remainder,new(new(Fixed128.One)),new(Impulse,default,default)));
        Assert.Equal(Fixed128.One,Speed.R);
        Assert.Equal(Impulse,Remainder.R);
    }
    [Fact,Trait("Category","Unit")]public void InexactWideningOfTheLastAxisKeepsAllStoredState(){
        var Tiny=double.ScaleB(1d,-100);
        var Speed=new Physics<double>.Velocity(4,5,Tiny);
        var Remainder=new Physics<Fixed128>.LinearImpulseRemainder(Fixed128.One,default,default);
        var OriginalRemainder=Remainder;
        Assert.False(Physics<double>.TryApplyLinearImpulse<Fixed128,Fixed128,FloatingCoordinateEncoding<double>,Fixed128>(
            ref Speed,ref Remainder,new(new(1)),new(Fixed128.One,default,default)));
        Assert.Equal((4d,5d,Tiny),(Speed.R,Speed.U,Speed.F));
        Assert.Equal(OriginalRemainder,Remainder);
    }
    [Fact,Trait("Category","Unit")]public void FloatImpulseAccumulatesWhenItCannotChangeTheStoredSpeed(){
        const float InitialSpeed=16_777_216f;
        var Speed=new Physics<float>.Velocity(InitialSpeed,-InitialSpeed,0);
        var Remainder=default(Physics<float>.LinearImpulseRemainder);
        var Body=new Physics<float>.RigidBody(new(2));
        var Impulse=new Physics<float>.LinearImpulse(1,-1,0);
        for(var Count=1;Count<=4;Count++){
            Assert.True(Physics<float>.TryApplyLinearImpulse<FloatingPointMath<float>>(
                ref Speed,ref Remainder,Body,Impulse));
            Assert.Equal((float)Count,(Speed.R-InitialSpeed)*2+Remainder.R);
            Assert.Equal((float)-Count,(Speed.U+InitialSpeed)*2+Remainder.U);
            if(Count<=2){Assert.Equal(InitialSpeed,Speed.R);}
        }
        Assert.Equal(InitialSpeed+2,Speed.R);
        Assert.Equal(-InitialSpeed-2,Speed.U);
        Assert.Equal(default,Remainder);
    }
    [Fact,Trait("Category","Unit")]public void ImpulseOverflowOnTheLastAxisPreservesSpeedAndRemainder(){
        var Speed=new Physics<double>.Velocity(4,5,double.MaxValue);
        var Remainder=new Physics<double>.LinearImpulseRemainder(.25,-.25,0);
        Assert.False(Physics<double>.TryApplyLinearImpulse<FloatingPointMath<double>>(ref Speed,ref Remainder,
            new(new(1)),new(1,2,double.MaxValue)));
        Assert.Equal((4d,5d,double.MaxValue),(Speed.R,Speed.U,Speed.F));
        Assert.Equal(new Physics<double>.LinearImpulseRemainder(.25,-.25,0),Remainder);
    }
    [Theory,Trait("Category","Unit")][InlineData(0)][InlineData(3)][InlineData(256)]public void ConstantForceGravityAndDampingMatchTheFixedSolver(int Damping){
        const int Rate=64,Substeps=4;
        var Body=new Entity(1,1);
        var World=new RuntimePhysics.DeterministicPhysicsWorld();
        var Mass=LogicalScalar.FromRatio(7,3);
        var InitialPosition=new Logical.Vector3(100,20,-30);
        var InitialVelocity=new Logical.Vector3(3,-2,1);
        var AppliedForce=new Logical.Vector3(7,-11,13);
        var GravityFactor=LogicalScalar.FromRatio(3,2);
        Assert.Equal(RuntimePhysics.PhysicsUpdateStatus.Success,World.Upsert(new(
            Body,1,new RuntimePhysics.Collider{
                Shape=RuntimePhysics.ColliderShape.Sphere,Radius=1,
            },new RuntimePhysics.RigidBody{
                Mass=Mass,GravityFactor=GravityFactor,LinearDamping=Damping,AllowSleep=false,
            },InitialPosition,LogicalQuaternion.Identity,new(){Linear=InitialVelocity})));
        World.Commands.Force(1,1,0,Body,AppliedForce);
        World.Step(1,Rate,Substeps);
        var Position=new Space<LogicalScalar>.Position(InitialPosition.R,InitialPosition.U,InitialPosition.F);
        var Velocity=new Physics<LogicalScalar>.Velocity(InitialVelocity.R,InitialVelocity.U,InitialVelocity.F);
        var GenericBody=new Physics<LogicalScalar>.RigidBody(new(Mass));
        var Force=new Physics<LogicalScalar>.Force(AppliedForce.R,AppliedForce.U,AppliedForce.F);
        var Acceleration=new Physics<LogicalScalar>.Acceleration(0,LogicalScalar.FromSingle(-9.80665f)*GravityFactor,0);
        for(var Step=0;Step<Substeps;Step++){
            Assert.True(Physics<LogicalScalar>.TryAdvanceLinear<ProfileScalarMath>(
                ref Position,ref Velocity,GenericBody,Force,Acceleration,Damping,LogicalScalar.FromRatio(1,Rate*Substeps)));
        }
        Assert.True(World.TryGetBodyState(Body,out var State));
        Assert.Equal(new Logical.Vector3(Position.R,Position.U,Position.F),State.Position);
        Assert.Equal(new Logical.Vector3(Velocity.R,Velocity.U,Velocity.F),State.Velocity.Linear);
    }
    [Fact,Trait("Category","Unit")]public void GeneratedSystemsAdvanceBodiesInThreeNumericTypes(){
        using var Single=new Engine<float>(2);
        using var Double=new Engine<double>(2);
        using var Wide=new Engine<Fixed192>(2);
        double DoubleOrigin=1L<<40;
        var WideOrigin=Fixed192.FromInt64(1L<<60)+Fixed192.One/Fixed192.FromInt64(1L<<22);
        var A=Single.World.Create(new Space<float>.Transform(new(1024,0,0),default,default),
            new Physics<float>.Velocity(1,0,0),new Physics<float>.RigidBody(new(2)),new Physics<float>.Force(4,-8,0));
        var B=Double.World.Create(new Space<double>.Transform(new(DoubleOrigin,0,0),default,default),
            new Physics<double>.Velocity(1,0,0),new Physics<double>.RigidBody(new(2)),new Physics<double>.Force(4,-8,0));
        var C=Wide.World.Create(new Space<Fixed192>.Transform(new(WideOrigin,default,default),default,default),
            new Physics<Fixed192>.Velocity(Fixed192.One,default,default),new Physics<Fixed192>.RigidBody(new(Fixed192.FromInt64(2))),
            new Physics<Fixed192>.Force(Fixed192.FromInt64(4),Fixed192.FromInt64(-8),default));
        Single.Update(1,2);
        Double.Update(2,2);
        Wide.Update(2,2);
        Assert.True(Single.TryGetPosition(A,out var PositionA));
        Assert.True(Double.TryGetPosition(B,out var PositionB));
        Assert.True(Wide.TryGetPosition(C,out var PositionC));
        Assert.Equal((1025f,-1f,0f),(PositionA.R,PositionA.U,PositionA.F));
        Assert.Equal((DoubleOrigin+2.5,-3d,0d),(PositionB.R,PositionB.U,PositionB.F));
        Assert.Equal(WideOrigin+Fixed192.FromInt64(5)/Fixed192.FromInt64(2),PositionC.R);
        Assert.Equal(Fixed192.FromInt64(-3),PositionC.U);
        Assert.True(Wide.World.TryGetComponent(C,out Physics<Fixed192>.Velocity VelocityC));
        Assert.Equal(Fixed192.FromInt64(3),VelocityC.R);
        Assert.Equal(Fixed192.FromInt64(-4),VelocityC.U);
        var Cell=WorldCellId.Parse("30000000-0000-5000-8000-000000000004");
        var Identity=PersistentEntityId.Parse("40000000-0000-5000-8000-000000000004");
        var EventHash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(ReadOnlySpan<byte>.Empty));
        Wide.World.AttachToCell(Cell,Identity,C);
        var Snapshot=Wide.World.CaptureSnapshot(Wide.FixedTick,EventHash);
        using var Restored=new Engine<Fixed192>(2);
        var RestoredEntity=Restored.World.AttachToCell(Cell,Identity,Restored.World.Create(default(Space<Fixed192>.Transform),
            default(Physics<Fixed192>.Velocity),default(Physics<Fixed192>.RigidBody),default(Physics<Fixed192>.Force)));
        var Result=Restored.World.RestoreSnapshot(Snapshot);
        Assert.True(Result.Succeeded,Result.Error.Message);
        Assert.True(Restored.World.TryGetComponent(RestoredEntity,out Physics<Fixed192>.RigidBody RestoredBody));
        Assert.Equal(Fixed192.FromInt64(2),RestoredBody.Mass.Value);
        Assert.Equal(Snapshot,Restored.World.CaptureSnapshot(Wide.FixedTick,EventHash));
    }
    [Fact,Trait("Category","Unit")]public void GeneratedFixedUpdatePersistsTranslationAndRotationInTheSameBody(){
        using var Engine=new Engine<Fixed128>(2);
        using var Restored=new Engine<Fixed128>(2);
        var One=Fixed128.One;
        var Two=Fixed128.FromInt64(2);
        var Quarter=One/Fixed128.FromInt64(4);
        var Origin=Fixed128.FromInt64(1L<<60);
        var Cell=WorldCellId.Parse("30000000-0000-5000-8000-000000000005");
        var Identity=PersistentEntityId.Parse("40000000-0000-5000-8000-000000000005");
        var Source=Engine.World.AttachToCell(Cell,Identity,Create(ref Engine.World));
        var Target=Restored.World.AttachToCell(Cell,Identity,Create(ref Restored.World));
        Engine.Update(1,2);
        Assert.Equal(1UL,Engine.FixedTick);
        Assert.True(Engine.World.TryGetComponent(Source,out Space<Fixed128>.Transform Pose));
        Assert.Equal(Origin+Quarter,Pose.Position.R);
        Assert.Equal(Two,Pose.Scale.R);
        Assert.True(Fixed128.TrySinCos(Quarter,out var Sine,out _));
        Assert.True(Fixed128.TryToSingle(Sine,out var Expected));
        Assert.True(Fixed128.TryToSingle(Pose.Rotation.U,out var Actual));
        Assert.Equal(Expected,Actual,6);
        Assert.True(Engine.World.TryGetComponent(Source,out Physics<Fixed128>.AngularVelocity Angular));
        Assert.Equal(new Physics<Fixed128>.AngularVelocity(default,One,default),Angular);
        var EventHash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(ReadOnlySpan<byte>.Empty));
        var Snapshot=Engine.World.CaptureSnapshot(Engine.FixedTick,EventHash);
        var Result=Restored.World.RestoreSnapshot(Snapshot);
        Assert.True(Result.Succeeded,Result.Error.Message);
        Assert.True(Restored.World.TryGetComponent(Target,out Space<Fixed128>.Transform RestoredPose));
        Assert.Equal(Pose.Position,RestoredPose.Position);
        Assert.Equal(Pose.Rotation,RestoredPose.Rotation);
        Assert.True(Restored.World.TryGetComponent(Target,out Physics<Fixed128>.AngularVelocity RestoredAngular));
        Assert.Equal(Angular,RestoredAngular);
        Assert.Equal(Snapshot,Restored.World.CaptureSnapshot(Engine.FixedTick,EventHash));
        Entity Create(ref Entities.World World)=>World.Create(
            new Space<Fixed128>.Transform(new(Origin,default,default),new(default,default,default,One),new(Two,Two,Two)),
            default(Physics<Fixed128>.Velocity),default(Physics<Fixed128>.AngularVelocity),
            default(Physics<Fixed128>.AngularImpulseRemainder),new Physics<Fixed128>.RigidBody(new(One)),
            new Physics<Fixed128>.PrincipalInertia(One,One,One),
            new Physics<Fixed128>.Force(One,default,default),new Physics<Fixed128>.Torque(default,Two,default));
    }
    [Fact,Trait("Category","Unit")]public void AngularFailureDoesNotCommitTheSuccessfulTranslation(){
        var Original=new Space<double>.Transform(new(4,5,6),new(0,0,0,1),new(2,2,2));
        var Transform=Original;
        var Velocity=new Physics<double>.Velocity(1,2,3);
        var OriginalAngular=new Physics<double>.AngularVelocity(1e160,0,0);
        var Angular=OriginalAngular;
        var Remainder=default(Physics<double>.AngularImpulseRemainder);
        Assert.False(Physics<double>.TryAdvanceBody<FloatingPointMath<double>>(ref Transform,ref Velocity,ref Angular,ref Remainder,
            new(new(1)),new(1,1,1),new(2,0,0),default,default,0,0,.5));
        Assert.Equal(Original,Transform);
        Assert.Equal(new Physics<double>.Velocity(1,2,3),Velocity);
        Assert.Equal(OriginalAngular,Angular);
        Assert.Equal(default,Remainder);
    }
    [Fact,Trait("Category","Unit")]public void AFailureOnTheLastAxisKeepsAllPositionAndVelocityComponents(){
        var Position=new Space<double>.Position(4,5,double.MaxValue);
        var Velocity=new Physics<double>.Velocity(1,-1,double.MaxValue);
        var Body=new Physics<double>.RigidBody(new(2));
        var Force=new Physics<double>.Force(4,8,0);
        Assert.False(Physics<double>.TryAdvanceLinear<FloatingPointMath<double>>(ref Position,ref Velocity,Body,Force,.5));
        Assert.Equal((4d,5d,double.MaxValue),(Position.R,Position.U,Position.F));
        Assert.Equal((1d,-1d,double.MaxValue),(Velocity.R,Velocity.U,Velocity.F));
    }
    [Theory,Trait("Category","Unit")][InlineData(0,.5)][InlineData(-2,.5)][InlineData(double.PositiveInfinity,.5)][InlineData(2,0)][InlineData(2,-.5)][InlineData(2,double.NaN)]public void RejectsInvalidMassOrTime(double Mass,double Seconds){
        var Position=new Space<double>.Position(1,2,3);
        var Velocity=new Physics<double>.Velocity(4,5,6);
        Assert.False(Physics<double>.TryAdvanceLinear<FloatingPointMath<double>>(ref Position,ref Velocity,new(new(Mass)),default,Seconds));
        Assert.Equal((1d,2d,3d),(Position.R,Position.U,Position.F));
        Assert.Equal((4d,5d,6d),(Velocity.R,Velocity.U,Velocity.F));
    }
}
[SystemPhase(SystemPhase.PhysicsSimulation)]
internal struct GenericLinearBodyMotionTestSystem:ISystem{
    public void Update(ref Space<float>.Transform Pose,ref Physics<float>.Velocity Velocity,
        in Physics<float>.RigidBody Body,in Physics<float>.Force Force,ref State State){
        Assert.True(Physics<float>.TryAdvanceLinear<FloatingPointMath<float>>(ref Pose.Position,ref Velocity,Body,Force,1f/State.FixedTickRate));
    }
    public void Update(ref Space<double>.Transform Pose,ref Physics<double>.Velocity Velocity,
        in Physics<double>.RigidBody Body,in Physics<double>.Force Force,ref State State){
        Assert.True(Physics<double>.TryAdvanceLinear<FloatingPointMath<double>>(ref Pose.Position,ref Velocity,Body,Force,1d/State.FixedTickRate));
    }
    public void Update(ref Space<Fixed192>.Transform Pose,ref Physics<Fixed192>.Velocity Velocity,
        in Physics<Fixed192>.RigidBody Body,in Physics<Fixed192>.Force Force,ref State State){
        var Seconds=Fixed192.One/Fixed192.FromInt64(State.FixedTickRate);
        Assert.True(Physics<Fixed192>.TryAdvanceLinear<Fixed192>(ref Pose.Position,ref Velocity,Body,Force,Seconds));
    }
}
[SystemPhase(SystemPhase.PhysicsSimulation)]
internal struct GenericRigidBodyMotionTestSystem:ISystem{
    public void Update(ref Space<Fixed128>.Transform Pose,ref Physics<Fixed128>.Velocity Velocity,
        ref Physics<Fixed128>.AngularVelocity Angular,ref Physics<Fixed128>.AngularImpulseRemainder Remainder,
        in Physics<Fixed128>.RigidBody Body,in Physics<Fixed128>.PrincipalInertia Inertia,
        in Physics<Fixed128>.Force Force,in Physics<Fixed128>.Torque Torque,ref State State){
        var Seconds=Fixed128.One/Fixed128.FromInt64(State.FixedTickRate);
        Assert.True(Physics<Fixed128>.TryAdvanceBody<Fixed128>(ref Pose,ref Velocity,ref Angular,ref Remainder,
            Body,Inertia,Force,Torque,default,default,default,Seconds));
    }
}
