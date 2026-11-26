using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;

namespace CSharpGameEngine.Entities.Tests;

public sealed class CentralImpactSpec {
    [Fact]
    public void APlanetKeepsAReactionSmallerThanOneUlpOfItsExistingMomentum(){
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

    [Fact]
    public void RepeatedImpulsesAccumulateBelowTheResolutionOfThePrimaryMomentum(){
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

    [Fact]
    public void LargeMassesNeedNeitherTheProductNorTheInverseOfTheMasses(){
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

    [Fact]
    public void OrdinaryFixedPointCollisionExchangesEqualAndOppositeMomentum(){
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
