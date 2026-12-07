using AIGameEngine.Runtime.Physics;
using PhysicsComponents=AIGameEngine.Runtime.Components.Physics;
using Fixed192=AIGameEngine.Numerics.FixedScalar<AIGameEngine.Numerics.Q96_96>;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed partial class Physics{
    [Theory,Trait("Category","Unit")][InlineData(1,1)][InlineData(2,0)][InlineData(3,-1)]public void CorrectsBothSignsOfDistanceErrorWithoutChangingTangentialVelocity(double InitialLength,double ExpectedImpulse){
        var First=new PhysicsComponents.Physics<double>.Velocity(0,2,0);
        var Second=new PhysicsComponents.Physics<double>.Velocity(0,3,0);
        var FirstRest=default(PhysicsComponents.Physics<double>.LinearImpulseRemainder);
        var SecondRest=default(PhysicsComponents.Physics<double>.LinearImpulseRemainder);
        Assert.True(Physics<double>.TryApplyDistanceConstraint<FloatingPointMath<double>>(
            ref First,ref Second,ref FirstRest,ref SecondRest,default,new(InitialLength,0,0),
            new(new(2)),new(new(2)),new(2,1),1,out var Impulse));
        Assert.Equal(ExpectedImpulse,Impulse);
        Assert.Equal((-Impulse/2,2d,0d),(First.R,First.U,First.F));
        Assert.Equal((Impulse/2,3d,0d),(Second.R,Second.U,Second.F));
        Assert.Equal(default,FirstRest);
        Assert.Equal(default,SecondRest);
    }
    [Fact,Trait("Category","Unit")]public void DistantConstraintKeepsReactionInTheHeavierBodyWhenItsVelocityCannotChange(){
        var One=Fixed192.One;
        var Two=Fixed192.FromInt64(2);
        var Mass=Fixed192.FromInt64(1L<<60)*Fixed192.FromInt64(1L<<33);
        var Origin=Fixed192.FromInt64(1L<<61)*Fixed192.FromInt64(1L<<28);
        var RestLength=One/Fixed192.FromInt64(1024);
        var First=new PhysicsComponents.Physics<Fixed192>.Velocity(One,default,default);
        var Second=new PhysicsComponents.Physics<Fixed192>.Velocity(One,default,default);
        var FirstRest=default(PhysicsComponents.Physics<Fixed192>.LinearImpulseRemainder);
        var SecondRest=default(PhysicsComponents.Physics<Fixed192>.LinearImpulseRemainder);
        Assert.True(Physics<Fixed192>.TryApplyDistanceConstraint<Fixed192>(
            ref First,ref Second,ref FirstRest,ref SecondRest,new(Origin,default,default),new(Origin+RestLength*Two,default,default),
            new(new(Mass)),new(new(One)),new(RestLength,One),One,out var Impulse));
        Assert.Equal(One,First.R);
        Assert.Equal(Fixed192.Zero-RestLength,Impulse);
        Assert.Equal(Fixed192.Zero-Impulse,FirstRest.R);
        Assert.Equal(One+Impulse,Second.R);
        Assert.Equal(default,SecondRest);
    }
    [Fact,Trait("Category","Unit")]public void FailureOnTheSecondVelocityLeavesBothBodiesIntact(){
        var First=new PhysicsComponents.Physics<double>.Velocity(double.MaxValue,2,0);
        var Second=new PhysicsComponents.Physics<double>.Velocity(double.MaxValue,3,0);
        var FirstRest=default(PhysicsComponents.Physics<double>.LinearImpulseRemainder);
        var SecondRest=default(PhysicsComponents.Physics<double>.LinearImpulseRemainder);
        Assert.False(Physics<double>.TryApplyDistanceConstraint<FloatingPointMath<double>>(
            ref First,ref Second,ref FirstRest,ref SecondRest,default,new(1,0,0),
            new(new(1)),new(new(1)),new(double.MaxValue/2,1),1,out var Impulse));
        Assert.Equal(0,Impulse);
        Assert.Equal((double.MaxValue,2d,0d),(First.R,First.U,First.F));
        Assert.Equal((double.MaxValue,3d,0d),(Second.R,Second.U,Second.F));
        Assert.Equal(default,FirstRest);
        Assert.Equal(default,SecondRest);
    }
    [Fact,Trait("Category","Unit")]public void OffCenterAnchorsShareTheCorrectionBetweenLinearAndAngularMotion(){
        var First=new Physics<double>.DistanceAnchor(default,new(0,0,0,1),new(0,1,0),new(new(2)),new(1,1,1));
        var Second=new Physics<double>.DistanceAnchor(new(3,0,0),new(1,0,0,0),new(0,-1,0),new(new(2)),new(1,1,1));
        var FirstMotion=default(Physics<double>.DistanceAnchorMotion);
        var SecondMotion=default(Physics<double>.DistanceAnchorMotion);
        Assert.True(Physics<double>.TryApplyAnchoredDistanceConstraint<FloatingPointMath<double>>(
            ref FirstMotion,ref SecondMotion,First,Second,new(2,1),1,out var Impulse));
        Assert.Equal(-1d/3,Impulse,14);
        Assert.Equal(1d/6,FirstMotion.Linear.R,14);
        Assert.Equal(-1d/6,SecondMotion.Linear.R,14);
        Assert.Equal(-1d/3,FirstMotion.Angular.F,14);
        Assert.Equal(1d/3,SecondMotion.Angular.F,14);
        Assert.Equal(1d,FirstMotion.Linear.R-FirstMotion.Angular.F-SecondMotion.Linear.R+SecondMotion.Angular.F,14);
    }
    [Fact,Trait("Category","Unit")]public void LargeCommonOriginKeepsTheSmallOffsetAndTheExpectedAngularImpulse(){
        var One=Fixed192.One;
        var Two=Fixed192.FromInt64(2);
        var Three=Fixed192.FromInt64(3);
        var Half=One/Two;
        var Quarter=Half/Two;
        var Origin=Fixed192.FromInt64(1L<<61)*Fixed192.FromInt64(1L<<28);
        var First=new Physics<Fixed192>.DistanceAnchor(new(Origin,default,default),new(default,default,default,One),
            new(default,One,default),new(new(Two)),new(Two,Two,Two));
        var Second=First with{Center=new(Origin+Three,default,default)};
        var FirstMotion=default(Physics<Fixed192>.DistanceAnchorMotion);
        var SecondMotion=default(Physics<Fixed192>.DistanceAnchorMotion);
        Assert.True(Physics<Fixed192>.TryApplyAnchoredDistanceConstraint<Fixed192>(
            ref FirstMotion,ref SecondMotion,First,Second,new(Two,One),One,out var Impulse));
        Assert.Equal(Fixed192.Zero-Half,Impulse);
        Assert.Equal(Quarter,FirstMotion.Linear.R);
        Assert.Equal(Fixed192.Zero-Quarter,FirstMotion.Angular.F);
        Assert.Equal(Fixed192.Zero-Quarter,SecondMotion.Linear.R);
        Assert.Equal(Quarter,SecondMotion.Angular.F);
    }
    [Fact,Trait("Category","Unit")]public void InvalidPrincipalInertiaLeavesBothAnchorMotionsUnchanged(){
        var First=new Physics<double>.DistanceAnchor(default,new(0,0,0,1),new(0,1,0),new(new(2)),new(1,1,1));
        var Second=First with{Center=new(3,0,0),Inertia=default};
        var FirstMotion=new Physics<double>.DistanceAnchorMotion(new(2,3,4),new(0,0,1),default,default);
        var SecondMotion=new Physics<double>.DistanceAnchorMotion(new(1,0,0),default,default,default);
        var OriginalFirst=FirstMotion;
        var OriginalSecond=SecondMotion;
        Assert.False(Physics<double>.TryApplyAnchoredDistanceConstraint<FloatingPointMath<double>>(
            ref FirstMotion,ref SecondMotion,First,Second,new(2,1),1,out var Impulse));
        Assert.Equal(0,Impulse);
        Assert.Equal(OriginalFirst,FirstMotion);
        Assert.Equal(OriginalSecond,SecondMotion);
    }
    [Theory,Trait("Category","Unit")][InlineData(false)][InlineData(true)]public void FixedAnchorUsesItsPoseAndOnlyChangesTheDynamicBody(bool FixedFirst){
        var Fixed=new Physics<double>.DistanceAnchor(default,new(1,0,0,0),new(0,-1,0),default,default){IsFixed=true};
        var Moving=new Physics<double>.DistanceAnchor(new(3,0,0),new(0,0,0,1),new(0,1,0),new(new(1)),new(1,1,1));
        var FixedState=new Physics<double>.DistanceAnchorMotion(new(9,0,0),new(0,0,7),new(8,0,0),new(0,0,6));
        var OriginalFixedState=FixedState;
        var Motion=default(Physics<double>.DistanceAnchorMotion);
        bool Solved;
        double Impulse;
        if(FixedFirst){
            Solved=Physics<double>.TryApplyAnchoredDistanceConstraint<FloatingPointMath<double>>(
                ref FixedState,ref Motion,Fixed,Moving,new(2,1),1,out Impulse);
        }else{
            Solved=Physics<double>.TryApplyAnchoredDistanceConstraint<FloatingPointMath<double>>(
                ref Motion,ref FixedState,Moving,Fixed,new(2,1),1,out Impulse);
        }
        Assert.True(Solved);
        Assert.Equal(-.5,Impulse);
        Assert.Equal(-.5,Motion.Linear.R);
        Assert.Equal(.5,Motion.Angular.F);
        Assert.Equal(OriginalFixedState,FixedState);
    }
    [Fact,Trait("Category","Unit")]public void TwoFixedAnchorsDoNotInventAnImpulseOrChangeEitherState(){
        var First=new Physics<double>.DistanceAnchor(default,new(0,0,0,1),default,default,default){IsFixed=true};
        var Second=First with{Center=new(3,0,0)};
        var FirstMotion=default(Physics<double>.DistanceAnchorMotion);
        var SecondMotion=default(Physics<double>.DistanceAnchorMotion);
        Assert.False(Physics<double>.TryApplyAnchoredDistanceConstraint<FloatingPointMath<double>>(
            ref FirstMotion,ref SecondMotion,First,Second,new(2,1),1,out var Impulse));
        Assert.Equal(0,Impulse);
        Assert.Equal(default,FirstMotion);
        Assert.Equal(default,SecondMotion);
    }
    [Fact,Trait("Category","Unit")]public void RepeatedSweepsShareMotionAcrossAChainAndKeepTotalMomentum(){
        Physics<double>.DistanceConstraintBody[]Bodies=[
            new(default,new(0,0,0,1),new(new(1)),new(1,1,1)),
            new(new(2,0,0),new(0,0,0,1),new(new(1)),new(1,1,1)),
            new(new(4,0,0),new(0,0,0,1),new(new(1)),new(1,1,1))
        ];
        Physics<double>.DistanceConstraintLink[]Links=[
            new(10,0,1,default,default,new(1,1)),
            new(20,1,2,default,default,new(1,1))
        ];
        var SingleSweep=new Physics<double>.DistanceAnchorMotion[Bodies.Length];
        var MultipleSweeps=new Physics<double>.DistanceAnchorMotion[Bodies.Length];
        var Repeat=new Physics<double>.DistanceAnchorMotion[Bodies.Length];
        var Working=new Physics<double>.DistanceAnchorMotion[Bodies.Length];
        Assert.True(Physics<double>.TrySolveDistanceConstraints<FloatingPointMath<double>>(Bodies,SingleSweep,Links,Working,1,1));
        Assert.Equal((.5d,.25d,-.75d),(SingleSweep[0].Linear.R,SingleSweep[1].Linear.R,SingleSweep[2].Linear.R));
        Assert.True(Physics<double>.TrySolveDistanceConstraints<FloatingPointMath<double>>(Bodies,MultipleSweeps,Links,Working,1,8));
        Assert.True(Physics<double>.TrySolveDistanceConstraints<FloatingPointMath<double>>(Bodies,Repeat,Links,Working,1,8));
        Assert.Equal(MultipleSweeps,Repeat);
        Assert.InRange(MultipleSweeps[0].Linear.R-MultipleSweeps[1].Linear.R,.9999,1d);
        Assert.Equal(1d,MultipleSweeps[1].Linear.R-MultipleSweeps[2].Linear.R);
        Assert.Equal(0d,MultipleSweeps.Sum(static Body=>Body.Linear.R+Body.LinearRemainder.R));
    }
    [Fact,Trait("Category","Unit")]public void AFailureOnTheSecondLinkDoesNotCommitAnEarlierCorrection(){
        var Body=new Physics<double>.DistanceConstraintBody(default,new(0,0,0,1),new(new(1)),new(1,1,1));
        Physics<double>.DistanceConstraintBody[]Bodies=[Body,Body with{Center=new(2,0,0)},Body with{Center=new(2,0,0)}];
        Physics<double>.DistanceConstraintLink[]Links=[
            new(10,0,1,default,default,new(1,1)),
            new(20,1,2,default,default,new(1,1))
        ];
        var Motion=new Physics<double>.DistanceAnchorMotion[Bodies.Length];
        var Working=new Physics<double>.DistanceAnchorMotion[Bodies.Length];
        Assert.False(Physics<double>.TrySolveDistanceConstraints<FloatingPointMath<double>>(Bodies,Motion,Links,Working,1,2));
        Assert.Equal(.5,Working[0].Linear.R);
        Assert.All(Motion,static State=>Assert.Equal(default,State));
        Links[1]=new(10,2,0,default,default,new(1,1));
        Assert.False(Physics<double>.TrySolveDistanceConstraints<FloatingPointMath<double>>(Bodies,Motion,Links,Working,1,2));
        Assert.False(Physics<double>.TrySolveDistanceConstraints<FloatingPointMath<double>>(Bodies,Motion,Links.AsSpan(0,1),Motion,1,2));
        Assert.All(Motion,static State=>Assert.Equal(default,State));
    }
}
