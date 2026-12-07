using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Physics;
using PhysicsComponents=AIGameEngine.Runtime.Components.Physics;
using Fixed192=AIGameEngine.Numerics.FixedScalar<AIGameEngine.Numerics.Q96_96>;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed partial class Physics{
    [Fact,Trait("Category","Unit")]public void ResidualMomentumCanDriveAContactBelowBothStoredSpeedQuanta(){
        const double Cruise=1L<<55;
        var FirstSpeed=new PhysicsComponents.Physics<float>.Velocity((float)Cruise,0,0);
        var SecondSpeed=new PhysicsComponents.Physics<double>.Velocity(Cruise,0,0);
        var FirstRest=new PhysicsComponents.Physics<double>.LinearImpulseRemainder(.25,0,0);
        var SecondRest=default(PhysicsComponents.Physics<double>.LinearImpulseRemainder);
        var Contact=new Physics<double>.Contact(default,new(1,0,0),0);
        var FirstBody=new PhysicsComponents.Physics<float>.RigidBody(new(1));
        var SecondBody=new PhysicsComponents.Physics<double>.RigidBody(new(1));
        Assert.True(Physics<double>.TryApplyCentralImpactFrom<float,double,FloatingCoordinateEncoding<float>,
            FloatingCoordinateEncoding<double>,FloatingCoordinateEncoding<double>,FloatingPointMath<double>>(
                ref FirstSpeed,ref SecondSpeed,ref FirstRest,ref SecondRest,FirstBody,SecondBody,Contact,1,out var Impulse));
        Assert.Equal(.25,Impulse);
        Assert.Equal((float)Cruise,FirstSpeed.R);
        Assert.Equal(Cruise,SecondSpeed.R);
        Assert.Equal(default,FirstRest);
        Assert.Equal(new PhysicsComponents.Physics<double>.LinearImpulseRemainder(.25,0,0),SecondRest);
        Assert.False(Physics<double>.TryApplyCentralImpactFrom<float,double,FloatingCoordinateEncoding<float>,
            FloatingCoordinateEncoding<double>,FloatingCoordinateEncoding<double>,FloatingPointMath<double>>(
                ref FirstSpeed,ref SecondSpeed,ref FirstRest,ref SecondRest,FirstBody,SecondBody,Contact,1,out _));
    }
    [Fact,Trait("Category","Unit")]public void ResidualMomentumCanShowThatApparentlyClosingBodiesAreAlreadySeparating(){
        const float Cruise=1_073_741_824f;
        var FirstSpeed=new PhysicsComponents.Physics<float>.Velocity(Cruise,0,0);
        var SecondSpeed=new PhysicsComponents.Physics<double>.Velocity(Cruise-.25d,0,0);
        var FirstRest=new PhysicsComponents.Physics<double>.LinearImpulseRemainder(-1,0,0);
        var SecondRest=default(PhysicsComponents.Physics<double>.LinearImpulseRemainder);
        Assert.False(Physics<double>.TryApplyCentralImpactFrom<float,double,FloatingCoordinateEncoding<float>,
            FloatingCoordinateEncoding<double>,FloatingCoordinateEncoding<double>,FloatingPointMath<double>>(
                ref FirstSpeed,ref SecondSpeed,ref FirstRest,ref SecondRest,new(new(1)),new(new(1)),
                new(default,new(1,0,0),0),1,out var Impulse));
        Assert.Equal(0d,Impulse);
        Assert.Equal(Cruise,FirstSpeed.R);
        Assert.Equal(Cruise-.25d,SecondSpeed.R);
        Assert.Equal(new PhysicsComponents.Physics<double>.LinearImpulseRemainder(-1,0,0),FirstRest);
        Assert.Equal(default,SecondRest);
    }
    [Fact,Trait("Category","Unit")]public void MixedPrecisionContactAndResponsePreserveEqualAndOppositeMomentum(){
        var Radius=Fixed192.One/Fixed192.FromInt64(200);
        var EarthRadius=Fixed192.FromInt64(6_371_000);
        var HalfRadius=Radius/Fixed192.FromInt64(2);
        Assert.Equal(SphereContactStatus.Overlapping,
            Physics<Fixed192>.EvaluateSpheresFrom<float,Fixed192,FloatingCoordinateEncoding<float>,Fixed192,Fixed192,Fixed192>(
                default,new(6_371_000),new(EarthRadius+HalfRadius,default,default),new(Radius),out var Contact,out _));
        var Planet=new PhysicsComponents.Physics<float>.RigidBody(new(float.ScaleB(1f,82)));
        var BallMass=Fixed192.FromInt64(41)/Fixed192.FromInt64(10_000);
        var Ball=new PhysicsComponents.Physics<Fixed192>.RigidBody(new(BallMass));
        var PlanetSpeed=new PhysicsComponents.Physics<float>.Velocity(1_000f,0,0);
        var Incoming=Fixed192.FromInt64(990);
        var BallSpeed=new PhysicsComponents.Physics<Fixed192>.Velocity(Incoming,default,default);
        var PlanetRest=default(PhysicsComponents.Physics<Fixed192>.LinearImpulseRemainder);
        var BallRest=default(PhysicsComponents.Physics<Fixed192>.LinearImpulseRemainder);
        Assert.True(Physics<Fixed192>.TryApplyCentralImpactFrom<float,Fixed192,FloatingCoordinateEncoding<float>,Fixed192,Fixed192,Fixed192>(
            ref PlanetSpeed,ref BallSpeed,ref PlanetRest,ref BallRest,Planet,Ball,Contact,Fixed192.One,out var Impulse));
        Assert.Equal(1_000f,PlanetSpeed.R);
        Assert.Equal(default(Fixed192)-Impulse,PlanetRest.R);
        Assert.Equal(Impulse,(BallSpeed.R-Incoming)*BallMass+BallRest.R);
        Assert.True(Fixed192.Compare(BallSpeed.R,Fixed192.FromInt64(1_009))>0);
    }
    [Fact,Trait("Category","Unit")]public void SecondVelocityOutOfRangeDoesNotCommitTheFirstSide(){
        var FirstSpeed=new PhysicsComponents.Physics<double>.Velocity(float.MaxValue*2d,0,0);
        var SecondSpeed=new PhysicsComponents.Physics<float>.Velocity(float.MaxValue,0,0);
        var FirstRest=new PhysicsComponents.Physics<double>.LinearImpulseRemainder(0,.125,0);
        var SecondRest=new PhysicsComponents.Physics<double>.LinearImpulseRemainder(0,-.125,0);
        Assert.False(Physics<double>.TryApplyCentralImpactFrom<double,float,FloatingCoordinateEncoding<double>,
            FloatingCoordinateEncoding<float>,FloatingCoordinateEncoding<double>,FloatingPointMath<double>>(
                ref FirstSpeed,ref SecondSpeed,ref FirstRest,ref SecondRest,new(new(3)),new(new(1)),
                new(default,new(1,0,0),0),1,out var Impulse));
        Assert.Equal(float.MaxValue*2d,FirstSpeed.R);
        Assert.Equal(0d,FirstSpeed.U);
        Assert.Equal(float.MaxValue,SecondSpeed.R);
        Assert.Equal(0f,SecondSpeed.U);
        Assert.Equal(new PhysicsComponents.Physics<double>.LinearImpulseRemainder(0,.125,0),FirstRest);
        Assert.Equal(new PhysicsComponents.Physics<double>.LinearImpulseRemainder(0,-.125,0),SecondRest);
        Assert.Equal(0d,Impulse);
    }
    [Fact,Trait("Category","Unit")]public void APlanetKeepsAReactionSmallerThanOneUlpOfItsExistingMomentum(){
        const double Planet=5.97e24;
        const double Ball=.0041;
        const double Speed=10;
        const double CruiseSpeed=29_800;
        const double Existing=Planet*CruiseSpeed;
        var InitialPlanet=new Physics<double>.LinearMomentum(new(Existing,0,0),default);
        var InitialBall=new Physics<double>.LinearMomentum(new(Ball*(CruiseSpeed-Speed),0,0),default);
        Assert.Equal(SphereContactStatus.Overlapping,Physics<double>.EvaluateSpheres<FloatingPointMath<double>>(
            default,new(6_371_000),new(6_371_000.003,0,0),new(.005),out var Contact));
        Assert.True(Physics<double>.TrySolveCentralImpact<FloatingPointMath<double>>(
            Planet,Ball,Speed,1,Contact.Normal,InitialPlanet,InitialBall,out var Impact));
        Assert.Equal(Existing,Impact.First.Primary.R);
        Assert.Equal(-Impact.Impulse,Impact.First.Residual.R);
        var BallChange=(Impact.Second.Primary.R-InitialBall.Primary.R)+Impact.Second.Residual.R;
        Assert.Equal(Impact.Impulse,BallChange);
        Assert.InRange((Impact.Second.Primary.R+Impact.Second.Residual.R)/Ball-CruiseSpeed,9.999999999,10.000000001);
        Assert.InRange(Impact.Impulse,.081999999999,.082000000001);
    }
    [Fact,Trait("Category","Unit")]public void RepeatedImpulsesAccumulateBelowTheResolutionOfThePrimaryMomentum(){
        const double PlanetMass=5.97e24;
        const double Primary=1.25e29;
        var Planet=new Physics<double>.LinearMomentum(new(Primary,0,0),default);
        var Projectiles=default(Physics<double>.LinearMomentum);
        for(var Index=0;Index<128;Index++){
            Assert.True(Physics<double>.TrySolveCentralImpact<FloatingPointMath<double>>(
                PlanetMass,.125,2,0,new(1,0,0),Planet,Projectiles,out var Impact));
            Planet=Impact.First;
            Projectiles=Impact.Second;
        }
        Assert.Equal(Primary,Planet.Primary.R);
        Assert.Equal(-32d,Planet.Residual.R);
        Assert.Equal(32d,Projectiles.Primary.R+Projectiles.Residual.R);
    }
    [Fact,Trait("Category","Unit")]public void LargeMassesNeedNeitherTheProductNorTheInverseOfTheMasses(){
        Assert.True(Physics<double>.TrySolveCentralImpact<FloatingPointMath<double>>(
            1e308,1e308,1,0,new(1,0,0),default,default,out var Impact));
        Assert.Equal(5e307,Impact.Impulse);
        Assert.Equal(-Impact.Impulse,Impact.First.Primary.R);
        Assert.Equal(Impact.Impulse,Impact.Second.Primary.R);
        var Full=new Physics<double>.LinearMomentum(new(double.MaxValue,0,0),default);
        Assert.False(Physics<double>.TrySolveCentralImpact<FloatingPointMath<double>>(
            1e308,1e308,2,0,new(1,0,0),default,Full,out var Failed));
        Assert.Equal(default,Failed);
    }
    [Fact,Trait("Category","Unit")]public void OrdinaryFixedPointCollisionExchangesEqualAndOppositeMomentum(){
        var One=LogicalScalar.One;
        var Two=LogicalScalar.FromInt64(2);
        var Zero=LogicalScalar.Zero;
        Assert.True(Physics<LogicalScalar>.TrySolveCentralImpact<ProfileScalarMath>(
            Two,Two,Two,One,new(Zero,One,Zero),default,default,out var Impact));
        Assert.Equal(LogicalScalar.FromInt64(4),Impact.Impulse);
        Assert.Equal(-Impact.Impulse,Impact.First.Primary.U);
        Assert.Equal(Impact.Impulse,Impact.Second.Primary.U);
        Assert.Equal(Zero,Impact.First.Residual.U);
        Assert.Equal(Zero,Impact.Second.Residual.U);
    }
}
