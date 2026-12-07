using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Physics;
using Fixed192=AIGameEngine.Numerics.FixedScalar<AIGameEngine.Numerics.Q96_96>;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed partial class Physics{
    [Theory,Trait("Category","Unit")][InlineData(-1)][InlineData(1)]public void AdaptiveContactChoosesPrecisionFromLocalGeometryAtAnOriginOutsideQ64Range(int Sign){
        var Origin=Fixed192.FromInt64(Sign*(1L<<60))*Fixed192.FromInt64(1024);
        var A=new Space<Fixed192>.Position(Origin,Origin,Origin);
        var B=new Space<Fixed192>.Position(Origin+Fixed192.One,Origin,Origin);
        Assert.Equal(SphereContactStatus.Overlapping,FixedSphereContact.Evaluate<Fixed192,Fixed192,Fixed192,Fixed192>(
            A,new(Fixed192.One),B,new(Fixed192.One),out var Contact,out var Precision,out var Arithmetic));
        Assert.Equal(FixedSphereContactPrecision.Q64_64,Precision);
        Assert.Equal(SphereContactArithmetic.Storage,Arithmetic);
        Assert.Equal(new Space<Fixed192>.Position(Origin+Fixed192.One/Fixed192.FromInt64(2),Origin,Origin),Contact.Point);
        Assert.Equal(new Space<Fixed192>.Vector3(Fixed192.One,default,default),Contact.Normal);
        Assert.Equal(Fixed192.One,Contact.Penetration);
    }
    [Fact,Trait("Category","Unit")]public void AdaptiveContactFallsBackWhenEvenTheWideStoredCenterDeltaOverflows(){
        var Span=Fixed192.FromInt64(1L<<60)*Fixed192.FromInt64(1L<<34);
        var A=new Space<Fixed192>.Position(default(Fixed192)-Span,default,default);
        var B=new Space<Fixed192>.Position(Span,default,default);
        Assert.False(Fixed192.TrySubtract(B.R,A.R,out _));
        Assert.Equal(SphereContactStatus.Separated,FixedSphereContact.Evaluate<Fixed192,Fixed192,Fixed192,Fixed192>(
            A,new(Fixed192.One),B,new(Fixed192.One),out var Contact,out var Precision,out var Arithmetic));
        Assert.Equal(FixedSphereContactPrecision.Q96_96,Precision);
        Assert.Equal(SphereContactArithmetic.WideFixed,Arithmetic);
        Assert.Equal(default,Contact);
    }
    [Fact,Trait("Category","Unit")]public void AdaptiveFixedContactUsesQ64ForAnOrdinaryPairAndQ96AtTheBoundary(){
        Assert.Equal(SphereContactStatus.Overlapping,
            FixedSphereContact.Evaluate<float,double,FloatingCoordinateEncoding<float>,FloatingCoordinateEncoding<double>>(
                default,new(1),new(1,0,0),new(1),out var Overlap,out var FirstPrecision,out var FirstArithmetic));
        Assert.Equal(FixedSphereContactPrecision.Q64_64,FirstPrecision);
        Assert.Equal(SphereContactArithmetic.Storage,FirstArithmetic);
        Assert.Equal(Fixed192.One,Overlap.Penetration);
        Assert.Equal(Fixed192.One/Fixed192.FromInt64(2),Overlap.Point.R);
        Assert.Equal(SphereContactStatus.Touching,
            FixedSphereContact.Evaluate<float,double,FloatingCoordinateEncoding<float>,FloatingCoordinateEncoding<double>>(
                default,new(1),new(2,0,0),new(1),out var Contact,out var Precision,out var Arithmetic));
        Assert.Equal(FixedSphereContactPrecision.Q96_96,Precision);
        Assert.Equal(SphereContactArithmetic.WideFixed,Arithmetic);
        Assert.Equal(Fixed192.One,Contact.Point.R);
        Assert.Equal(default,Contact.Penetration);
    }
    [Fact,Trait("Category","Unit")]public void AdaptiveFixedContactPromotesWithoutRoundingTheSourceGeometry(){
        var Divisor=Fixed192.FromInt64(1L<<40);
        var Depth=Fixed192.One/Divisor/Divisor;
        var Center=new Space<Fixed192>.Position(Fixed192.FromInt64(2)-Depth,default,default);
        Assert.Equal(SphereContactStatus.Overlapping,
            FixedSphereContact.Evaluate<float,Fixed192,FloatingCoordinateEncoding<float>,Fixed192>(
                default,new(1),Center,new(Fixed192.One),out var Contact,out var Precision,out _));
        Assert.Equal(FixedSphereContactPrecision.Q96_96,Precision);
        Assert.Equal(Depth,Contact.Penetration);
    }
    [Fact,Trait("Category","Unit")]public void MixedPrecisionSpheresKeepATinyOverlapAtADistantOrigin(){
        const float Earth=6_371_000;
        const long Origin=1L<<40;
        var Anchor=Fixed192.FromInt64(Origin);
        var Radius=Fixed192.FromInt64(1)/Fixed192.FromInt64(200);
        var Overlap=Fixed192.One/Fixed192.FromInt64(1L<<50);
        var Large=new Space<float>.Position(Origin,0,0);
        var Small=new Space<Fixed192>.Position(Anchor+Fixed192.FromInt64((long)Earth)+Radius-Overlap,default,default);
        Assert.Equal(SphereContactStatus.Overlapping,
            Physics<Fixed192>.EvaluateSpheresFrom<float,Fixed192,FloatingCoordinateEncoding<float>,Fixed192,Fixed192,Fixed192>(
                Large,new(Earth),Small,new(Radius),out var Result,out _));
        Assert.Equal(Overlap,Result.Penetration);
        Assert.Equal(new Space<Fixed192>.Vector3(Fixed192.One,default,default),Result.Normal);
        Assert.Equal(Anchor+Fixed192.FromInt64((long)Earth)-Overlap/Fixed192.FromInt64(2),Result.Point.R);
        Assert.Equal(SphereContactStatus.Overlapping,
            Physics<Fixed192>.EvaluateSpheresFrom<Fixed192,float,Fixed192,FloatingCoordinateEncoding<float>,Fixed192,Fixed192>(
                Small,new(Radius),Large,new(Earth),out var Reverse,out _));
        Assert.Equal(Result.Point,Reverse.Point);
        Assert.Equal(Result.Penetration,Reverse.Penetration);
        Assert.Equal(default(Fixed192)-Fixed192.One,Reverse.Normal.R);
    }
    [Fact,Trait("Category","Unit")]public void MixedPrecisionRejectsAnInexactGeometryConversion(){
        var Status=Physics<Fixed192>.EvaluateSpheresFrom<float,Fixed192,FloatingCoordinateEncoding<float>,Fixed192,Fixed192,Fixed192>(
            default,new(float.Epsilon),default,new(Fixed192.One),out var Result,out _);
        Assert.Equal(SphereContactStatus.InsufficientPrecision,Status);
        Assert.Equal(default,Result);
    }
    [Fact,Trait("Category","Unit")]public void FloatDoesNotReportOverlapWhenTheRoundedDiagonalIsShorter(){
        const float Small=0.16421355307102203f;
        // 保存された半径和の二乗は 2 - 118490767 / 4503599627370496。
        var Status=Physics<float>.EvaluateSpheres<FloatingPointMath<float>>(
            default,new(1.25f),new(1,1,0),new(Small),out _,out var Arithmetic);
        Assert.Equal(SphereContactStatus.Separated,Status);
        Assert.Equal(SphereContactArithmetic.WideBinary,Arithmetic);
    }
    [Fact,Trait("Category","Unit")]public void DoubleDoesNotMissOverlapWhenTheRoundedDiagonalIsLonger(){
        const double Small=0.16421356237309512;
        // 保存された半径和の二乗は 2 + 253030651426819441 / 1298074214633706907132624082305024。
        var Status=Physics<double>.EvaluateSpheres<FloatingPointMath<double>>(
            default,new(1.25),new(1,1,0),new(Small),out var Contact,out var Arithmetic);
        Assert.Equal(SphereContactStatus.Overlapping,Status);
        Assert.Equal(SphereContactArithmetic.WideBinary,Arithmetic);
        Assert.InRange(Contact.Penetration,6.8e-17,7.0e-17);
    }
    [Fact,Trait("Category","Unit")]public void StoredTransverseDifferenceCanSeparateSpheresWhoseRoundedDistanceLooksTangent(){
        var Earth=LogicalScalar.FromInt64(6_371_000);
        var Small=LogicalScalar.FromRatio(1,200);
        long 選んだ値;
        var 定数の条件2=LogicalScalar.TotalBits==64;
        if(定数の条件2){
            選んだ値=100_000_000;
        }else{
            選んだ値=149_597_870_700;
        }
        var Origin=LogicalScalar.FromInt64(選んだ値);
        var Tiny=LogicalScalar.FromSingle(MathF.ScaleB(1,-LogicalScalar.FractionalBits));
        Assert.Equal(SphereContactStatus.Separated,Physics<LogicalScalar>.EvaluateSpheres<ProfileScalarMath>(
            new(Origin,0,0),new(Earth),new(Origin+Earth+Small,Tiny,0),new(Small),out _,out var Arithmetic));
        Assert.Equal(SphereContactArithmetic.WideFixed,Arithmetic);
    }
    [Fact,Trait("Category","Unit")]public void FixedSphereIntersectionCanBeRepresentableEvenWhenItsCenterDistanceIsNot(){
        var Half=LogicalScalar.MaxValue/2;
        var Center=Half+Half/2;
        var Margin=Half/8;
        var Radius=Center+Margin;
        var Status=Physics<LogicalScalar>.EvaluateSpheres<ProfileScalarMath>(new(-Center,0,0),new(Radius),
            new(Center,0,0),new(Radius),out var Contact,out var Arithmetic);
        Assert.Equal(SphereContactStatus.Overlapping,Status);
        Assert.Equal(SphereContactArithmetic.WideFixed,Arithmetic);
        Assert.Equal(default,Contact.Point);
        Assert.Equal(new Space<LogicalScalar>.Vector3(1,0,0),Contact.Normal);
        Assert.Equal(Margin*2,Contact.Penetration);
    }
    [Fact,Trait("Category","Unit")]public void TangentSpheresKeepTheContactPointWhenTheRadiusSumDoesNotFit(){
        var Half=LogicalScalar.MaxValue/2;
        var Center=Half+Half/2;
        var First=new Space<LogicalScalar>.Position(-Center,0,0);
        var Second=new Space<LogicalScalar>.Position(Center,0,0);
        var FirstRadius=new Physics<LogicalScalar>.SphereCollider(Center+3);
        var SecondRadius=new Physics<LogicalScalar>.SphereCollider(Center-3);
        Assert.False(LogicalScalar.TryAdd(FirstRadius.Radius,SecondRadius.Radius,out _));
        var Status=Physics<LogicalScalar>.EvaluateSpheres<ProfileScalarMath>(First,FirstRadius,Second,SecondRadius,out var Contact,out var Arithmetic);
        Assert.Equal(SphereContactStatus.Touching,Status);
        Assert.Equal(SphereContactArithmetic.WideFixed,Arithmetic);
        Assert.Equal(new Space<LogicalScalar>.Position(3,0,0),Contact.Point);
        Assert.Equal(new Space<LogicalScalar>.Vector3(1,0,0),Contact.Normal);
        Assert.Equal(LogicalScalar.Zero,Contact.Penetration);
        Assert.Equal(Status,Physics<LogicalScalar>.EvaluateSpheres<ProfileScalarMath>(Second,SecondRadius,First,FirstRadius,out var Reverse));
        Assert.Equal(Contact.Point,Reverse.Point);
        Assert.Equal(new Space<LogicalScalar>.Vector3(-1,0,0),Reverse.Normal);
        Assert.Equal(LogicalScalar.Zero,Reverse.Penetration);
    }
    [Fact,Trait("Category","Unit")]public void ExactOverlapSmallerThanTheDepthGridIsReportedAsInsufficientPrecision(){
        var Fraction=LogicalScalar.FractionalBits;
        var Quantum=LogicalScalar.FromSingle(MathF.ScaleB(1,-Fraction));
        float 選んだ値2;
        if(Fraction%2==0){
            選んだ値2=MathF.ScaleB(7,-Fraction/2-2);
        }else{
            選んだ値2=MathF.ScaleB(5,-(Fraction+1)/2-1);
        }
        var Side=LogicalScalar.FromSingle(選んだ値2);
        Assert.Equal(SphereContactStatus.InsufficientPrecision,Physics<LogicalScalar>.EvaluateSpheres<ProfileScalarMath>(
            default,new(1),new(2-Quantum,Side,0),new(1),out var Contact,out var Arithmetic));
        Assert.Equal(SphereContactArithmetic.WideFixed,Arithmetic);
        Assert.Equal(default,Contact);
    }
    [Fact,Trait("Category","Unit")]public void MicroscopicFixedSpheresTouchAtTheThreeFourFiveDistance(){
        var Unit=LogicalScalar.FromSingle(MathF.ScaleB(1,-LogicalScalar.FractionalBits/2-1));
        var Three=LogicalScalar.FromInt64(3)*Unit;
        var Four=LogicalScalar.FromInt64(4)*Unit;
        var Status=Physics<LogicalScalar>.EvaluateSpheres<ProfileScalarMath>(default,new(Three),
            new(-Three,Four,default),new(Unit+Unit),out var Contact);
        Assert.Equal(SphereContactStatus.Touching,Status);
        Assert.Equal(LogicalScalar.Zero,Contact.Penetration);
    }
    [Fact,Trait("Category","Unit")]public void SubnormalIntermediateSquaresDoNotChangeSinglePrecisionContact(){
        var Unit=MathF.ScaleB(1,-75);
        var Status=Physics<float>.EvaluateSpheres<FloatingPointMath<float>>(default,new(3*Unit),
            new(-3*Unit,4*Unit,0),new(2*Unit),out var Contact);
        Assert.Equal(SphereContactStatus.Touching,Status);
        Assert.Equal(new Space<float>.Vector3(-.6f,.8f,0),Contact.Normal);
    }
    [Fact,Trait("Category","Unit")]public void SinglePrecisionUsesTheStoredCentresToDistinguishTheThreeSidesOfContact(){
        var Tiny=MathF.ScaleB(1,-26);
        Assert.Equal(SphereContactStatus.Separated,Physics<float>.EvaluateSpheres<FloatingPointMath<float>>(
            new(-Tiny,0,0),new(1),new(2,0,0),new(1),out _));
        Assert.Equal(SphereContactStatus.Separated,Physics<float>.EvaluateSpheres<FloatingPointMath<float>>(
            default,new(1),new(2,Tiny,0),new(1),out _));
        Assert.Equal(SphereContactStatus.Touching,Physics<float>.EvaluateSpheres<FloatingPointMath<float>>(
            default,new(1),new(2,0,0),new(1),out _));
        Assert.Equal(SphereContactStatus.Overlapping,Physics<float>.EvaluateSpheres<FloatingPointMath<float>>(
            new(Tiny,0,0),new(1),new(2,0,0),new(1),out var Contact));
        Assert.Equal(Tiny,Contact.Penetration);
        Assert.Equal(1f,Contact.Normal.R);
        Assert.Equal(SphereContactStatus.Overlapping,Physics<float>.EvaluateSpheres<FloatingPointMath<float>>(
            new(float.Epsilon,0,0),new(1),new(2,0,0),new(1),out var Subnormal));
        Assert.Equal(float.Epsilon,Subnormal.Penetration);
    }
    [Fact,Trait("Category","Unit")]public void DoublePrecisionKeepsAnOverlapBelowTheSpacingOfTheCentreDistance(){
        var Tiny=Math.ScaleB(1,-54);
        Assert.Equal(SphereContactStatus.Overlapping,Physics<double>.EvaluateSpheres<FloatingPointMath<double>>(
            new(Tiny,0,0),new(1),new(2,0,0),new(1),out var Contact));
        Assert.Equal(Tiny,Contact.Penetration);
        Assert.Equal(SphereContactStatus.Separated,Physics<double>.EvaluateSpheres<FloatingPointMath<double>>(
            default,new(1),new(2,Tiny,0),new(1),out _));
        Assert.Equal(SphereContactStatus.Overlapping,Physics<double>.EvaluateSpheres<FloatingPointMath<double>>(
            new(double.Epsilon,0,0),new(1),new(2,0,0),new(1),out var Subnormal));
        Assert.Equal(double.Epsilon,Subnormal.Penetration);
    }
    [Fact,Trait("Category","Unit")]public void SinglePrecisionDistinguishesContactsWhoseCentreDistanceOverflows(){
        var Centre=MathF.ScaleB(3f,126);
        var Larger=MathF.BitIncrement(Centre);
        var Smaller=MathF.BitDecrement(Centre);
        var First=new Space<float>.Position(-Centre,0,0);
        var Second=new Space<float>.Position(Centre,0,0);
        Assert.Equal(SphereContactStatus.Separated,Physics<float>.EvaluateSpheres<FloatingPointMath<float>>(
            First,new(Smaller),Second,new(Centre),out _));
        Assert.Equal(SphereContactStatus.Touching,Physics<float>.EvaluateSpheres<FloatingPointMath<float>>(
            First,new(Larger),Second,new(Smaller),out var Touch));
        Assert.Equal(Larger-Centre,Touch.Point.R);
        Assert.Equal(1f,Touch.Normal.R);
        Assert.Equal(0f,Touch.Penetration);
        Assert.Equal(SphereContactStatus.Overlapping,Physics<float>.EvaluateSpheres<FloatingPointMath<float>>(
            First,new(Larger),Second,new(Centre),out var Overlap));
        Assert.Equal((Larger-Centre)/2,Overlap.Point.R);
        Assert.Equal(Larger-Centre,Overlap.Penetration);
    }
    [Fact,Trait("Category","Unit")]public void DoublePrecisionUsesTheWidePathWhenOnlyTheNormOverflows(){
        var Unit=Math.ScaleB(1d,1021);
        var First=new Space<double>.Position(-2.625*Unit,-2*Unit,0);
        var Second=new Space<double>.Position(2.625*Unit,5*Unit,0);
        Assert.Equal(SphereContactStatus.Separated,Physics<double>.EvaluateSpheres<FloatingPointMath<double>>(
            First,new(4*Unit),Second,new(4*Unit),out _));
        Assert.Equal(SphereContactStatus.Touching,Physics<double>.EvaluateSpheres<FloatingPointMath<double>>(
            First,new(5.25*Unit),Second,new(3.5*Unit),out var Touch));
        Assert.Equal(new Space<double>.Vector3(.6d,.8d,0),Touch.Normal);
        Assert.InRange(Touch.Point.R/Unit,.525d-1e-15,.525d+1e-15);
        Assert.InRange(Touch.Point.U/Unit,2.2d-1e-15,2.2d+1e-15);
        Assert.Equal(SphereContactStatus.Overlapping,Physics<double>.EvaluateSpheres<FloatingPointMath<double>>(
            First,new(6.25*Unit),Second,new(3.5*Unit),out var Overlap));
        Assert.Equal(Unit,Overlap.Penetration);
        var Diagonal=new Space<double>.Position(6*Unit,6*Unit,0);
        Assert.Equal(SphereContactStatus.Overlapping,Physics<double>.EvaluateSpheres<FloatingPointMath<double>>(
            Diagonal,new(4*Unit),default,new(5*Unit),out var NonIntegralDistance));
        var ExpectedDepth=9-Math.Sqrt(72);
        var ExpectedPoint=3+.5*Math.Sqrt(.5);
        Assert.InRange(NonIntegralDistance.Penetration/Unit,ExpectedDepth-1e-14,ExpectedDepth+1e-14);
        Assert.InRange(NonIntegralDistance.Point.R/Unit,ExpectedPoint-1e-14,ExpectedPoint+1e-14);
        Assert.InRange(NonIntegralDistance.Normal.R,-Math.Sqrt(.5)-1e-14,-Math.Sqrt(.5)+1e-14);
        Assert.Equal(SphereContactStatus.OutOfRange,Physics<double>.EvaluateSpheres<FloatingPointMath<double>>(
            default,new(double.MaxValue),default,new(double.MaxValue),out _));
    }
    [Fact,Trait("Category","Unit")]public void WideBinaryContactPreservesBothEndsOfTheDoubleExponentRange(){
        var Extreme=double.MaxValue;
        var Tiny=double.Epsilon;
        var First=new Space<double>.Position(-Extreme,0,Tiny);
        Assert.Equal(SphereContactStatus.Touching,Physics<double>.EvaluateSpheres<FloatingPointMath<double>>(
            First,new(Extreme),new(Extreme,0,Tiny),new(Extreme),out var Contact));
        Assert.Equal(new Space<double>.Position(0,0,Tiny),Contact.Point);
        Assert.Equal(new Space<double>.Vector3(1,0,0),Contact.Normal);
        Assert.Equal(SphereContactStatus.Separated,Physics<double>.EvaluateSpheres<FloatingPointMath<double>>(
            First,new(Extreme),new(Extreme,Tiny,Tiny),new(Extreme),out _));
    }
    [Fact,Trait("Category","Unit")]public void SmallBallOverlapsEarthInDoubleButItsAltitudeIsLostInSingle(){
        const double Earth=6_371_000;
        const double Small=.005;
        var Status=Physics<double>.EvaluateSpheres<FloatingPointMath<double>>(
            default,new(Earth),new(Earth+.003,0,0),new(Small),out var Contact);
        Assert.Equal(SphereContactStatus.Overlapping,Status);
        Assert.InRange(Contact.Penetration,.001999999,.002000001);
        Assert.InRange(Contact.Point.R,Earth-.001000001,Earth-.000999999);
        Assert.Equal(1d,Contact.Normal.R);
        Assert.Equal(SphereContactStatus.Separated,Physics<double>.EvaluateSpheres<FloatingPointMath<double>>(
            default,new(Earth),new(Earth+.006,0,0),new(Small),out _));
        var SingleCenter=(float)(Earth+.003);
        Assert.Equal((float)(Earth+.006),SingleCenter);
        Assert.Equal(SphereContactStatus.InsufficientPrecision,Physics<float>.EvaluateSpheres<FloatingPointMath<float>>(
            default,new((float)Earth),new(SingleCenter,0,0),new((float)Small),out _));
    }
    [Theory,Trait("Category","Unit")][InlineData(1e-2,true,true)][InlineData(1e-3,true,true)][InlineData(1e-6,true,false)][InlineData(1e-9,false,false)]public void DoubleReportsWhenEarthSurfaceSeparationIsFinerThanCoordinateSpacing(double Diameter,bool LocalResolved,bool DistantResolved){
        const double Earth=6_371_000;
        const double Orbit=149_597_870_700;
        var Small=Diameter/2;
        foreach(var(Origin,Resolved)in new[]{(0d,LocalResolved),(Orbit,DistantResolved)}){
            var Status=Physics<double>.EvaluateSpheres<FloatingPointMath<double>>(
                new(Origin,0,0),new(Earth),new(Origin+Earth+.9*Small,0,0),new(Small),out _,out var Arithmetic);
            SphereContactStatus 選んだ値3;
            if(Resolved){
                選んだ値3=SphereContactStatus.Overlapping;
            }else{
                選んだ値3=SphereContactStatus.InsufficientPrecision;
            }
            Assert.Equal(選んだ値3,Status);
            Assert.Equal(SphereContactArithmetic.Storage,Arithmetic);
            Assert.Equal(SphereContactStatus.Separated,Physics<double>.EvaluateSpheres<FloatingPointMath<double>>(
                new(Origin,0,0),new(Earth),new(Origin+Earth+1,0,0),new(Small),out _));
        }
    }
    [Fact,Trait("Category","Unit")]public void FixedPointDistinguishesMillimetersAfterMovingTheOrigin(){
        var Earth=LogicalScalar.FromInt64(6_371_000);
        var Small=LogicalScalar.FromRatio(5,1000);
        var Altitude=LogicalScalar.FromRatio(3,1000);
        var Zero=LogicalScalar.Zero;
        long 選んだ値4;
        var 定数の条件1=LogicalScalar.TotalBits==64;
        if(定数の条件1){
            選んだ値4=1L<<28;
        }else{
            選んだ値4=1L<<56;
        }
        var Origin=LogicalScalar.FromInt64(選んだ値4);
        var Local=Physics<LogicalScalar>.EvaluateSpheres<ProfileScalarMath>(
            default,new(Earth),new(Earth+Altitude,Zero,Zero),new(Small),out var LocalContact);
        var Distant=Physics<LogicalScalar>.EvaluateSpheres<ProfileScalarMath>(
            new(Origin,Zero,Zero),new(Earth),new(Origin+Earth+Altitude,Zero,Zero),new(Small),out var DistantContact);
        Assert.Equal(SphereContactStatus.Overlapping,Local);
        Assert.Equal(Local,Distant);
        Assert.Equal(LocalContact.Penetration,DistantContact.Penetration);
        Assert.Equal(LocalContact.Point.R,DistantContact.Point.R-Origin);
        Assert.Equal(LogicalScalar.One,DistantContact.Normal.R);
        Assert.True(LogicalScalar.FromRatio(19,10000)<DistantContact.Penetration);
        Assert.True(DistantContact.Penetration<LogicalScalar.FromRatio(21,10000));
    }
    [Fact,Trait("Category","Unit")]public void ExplicitFixedPrecisionsUseTheSameSphereContactKernel(){
        AssertSphereContact<Q64_64>();
        AssertSphereContact<Q96_96>();
    }
    private static void AssertSphereContact<TFormat>()where TFormat:unmanaged,IFixedCoordinateFormat<TFormat>{
        var Origin=FixedScalar<TFormat>.FromInt64(1L<<56);
        Assert.True(FixedScalar<TFormat>.TryAdd(Origin,FixedScalar<TFormat>.FromInt64(7),out var OtherCenter));
        var Status=Physics<FixedScalar<TFormat>>.EvaluateSpheres<FixedScalar<TFormat>>(
            new(Origin,default,default),new(FixedScalar<TFormat>.FromInt64(6)),
            new(OtherCenter,default,default),new(FixedScalar<TFormat>.FromInt64(2)),out var Contact);
        Assert.Equal(SphereContactStatus.Overlapping,Status);
        Assert.Equal(FixedScalar<TFormat>.One,Contact.Penetration);
        Assert.Equal(FixedScalar<TFormat>.One,Contact.Normal.R);
        Assert.True(FixedScalar<TFormat>.TryAdd(Origin,FixedScalar<TFormat>.FromInt64(8),out OtherCenter));
        Assert.True(FixedScalar<TFormat>.TryCreateFixedInteger(WideFixedInteger.One,out var Quantum));
        Assert.Equal(SphereContactStatus.Separated,Physics<FixedScalar<TFormat>>.EvaluateSpheres<FixedScalar<TFormat>>(
            new(Origin,default,default),new(FixedScalar<TFormat>.FromInt64(6)),
            new(OtherCenter,Quantum,default),new(FixedScalar<TFormat>.FromInt64(2)),out _,out var Arithmetic));
        Assert.Equal(SphereContactArithmetic.WideFixed,Arithmetic);
    }
    [Fact,Trait("Category","Unit")]public void OrdinarySpheresDistinguishTouchingAndCoincidentCenters(){
        Assert.Equal(SphereContactStatus.Touching,Physics<float>.EvaluateSpheres<FloatingPointMath<float>>(
            default,new(1),new(2,0,0),new(1),out var Touch));
        Assert.Equal(0f,Touch.Penetration);
        Assert.Equal(1f,Touch.Point.R);
        Assert.Equal(SphereContactStatus.Overlapping,Physics<float>.EvaluateSpheres<FloatingPointMath<float>>(
            default,new(1),default,new(1),out var Overlap));
        Assert.Equal(2f,Overlap.Penetration);
        Assert.Equal(1f,Overlap.Normal.U);
        Assert.Equal(SphereContactStatus.InvalidGeometry,Physics<float>.EvaluateSpheres<FloatingPointMath<float>>(
            default,new(float.NaN),default,new(1),out _));
    }
}
