using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;

namespace CSharpGameEngine.Entities.Tests;

public sealed class SphereContactSpec {
    [Fact]
    public void StoredTransverseDifferenceCanSeparateSpheresWhoseRoundedDistanceLooksTangent(){
        var Earth=LogicalScalar.FromInt64(6_371_000);
        var Small=LogicalScalar.FromRatio(1,200);
        var Origin=LogicalScalar.FromInt64(LogicalScalar.TotalBits==64?100_000_000:149_597_870_700);
        var Tiny=LogicalScalar.FromSingle(MathF.ScaleB(1,-LogicalScalar.FractionalBits));
        Assert.Equal(SphereContactStatus.Separated,Physics<LogicalScalar>.EvaluateSpheres<ProfileScalarMath>(
            new(Origin,0,0),new(Earth),new(Origin+Earth+Small,Tiny,0),new(Small),out _,out var Arithmetic));
        Assert.Equal(SphereContactArithmetic.WideFixed,Arithmetic);
    }

    [Fact]
    public void FixedSphereIntersectionCanBeRepresentableEvenWhenItsCenterDistanceIsNot(){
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

    [Fact]
    public void TangentSpheresKeepTheContactPointWhenTheRadiusSumDoesNotFit(){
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

    [Fact]
    public void ExactOverlapSmallerThanTheDepthGridIsReportedAsInsufficientPrecision(){
        var Fraction=LogicalScalar.FractionalBits;
        var Quantum=LogicalScalar.FromSingle(MathF.ScaleB(1,-Fraction));
        var Side=LogicalScalar.FromSingle(Fraction%2==0?MathF.ScaleB(7,-Fraction/2-2):MathF.ScaleB(5,-(Fraction+1)/2-1));
        Assert.Equal(SphereContactStatus.InsufficientPrecision,Physics<LogicalScalar>.EvaluateSpheres<ProfileScalarMath>(
            default,new(1),new(2-Quantum,Side,0),new(1),out var Contact,out var Arithmetic));
        Assert.Equal(SphereContactArithmetic.WideFixed,Arithmetic);
        Assert.Equal(default,Contact);
    }

    [Fact]
    public void MicroscopicFixedSpheresTouchAtTheThreeFourFiveDistance(){
        var Unit=LogicalScalar.FromSingle(MathF.ScaleB(1,-LogicalScalar.FractionalBits/2-1));
        var Three=LogicalScalar.FromInt64(3)*Unit;
        var Four=LogicalScalar.FromInt64(4)*Unit;
        var Status=Physics<LogicalScalar>.EvaluateSpheres<ProfileScalarMath>(default,new(Three),
            new(-Three,Four,default),new(Unit+Unit),out var Contact);
        Assert.Equal(SphereContactStatus.Touching,Status);
        Assert.Equal(LogicalScalar.Zero,Contact.Penetration);
    }

    [Fact]
    public void SubnormalIntermediateSquaresDoNotChangeSinglePrecisionContact(){
        var Unit=MathF.ScaleB(1,-75);
        var Status=Physics<float>.EvaluateSpheres<FloatingPointMath<float>>(default,new(3*Unit),
            new(-3*Unit,4*Unit,0),new(2*Unit),out var Contact);
        Assert.Equal(SphereContactStatus.Touching,Status);
        Assert.Equal(new Space<float>.Vector3(-.6f,.8f,0),Contact.Normal);
    }

    [Fact]
    public void SmallBallOverlapsEarthInDoubleButItsAltitudeIsLostInSingle(){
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

    [Theory]
    [InlineData(1e-2,true,true)]
    [InlineData(1e-3,true,true)]
    [InlineData(1e-6,true,false)]
    [InlineData(1e-9,false,false)]
    public void DoubleReportsWhenEarthSurfaceSeparationIsFinerThanCoordinateSpacing(double Diameter,bool LocalResolved,bool DistantResolved){
        const double Earth=6_371_000;
        const double Orbit=149_597_870_700;
        var Small=Diameter/2;
        foreach(var (Origin,Resolved) in new[]{(0d,LocalResolved),(Orbit,DistantResolved)}){
            var Status=Physics<double>.EvaluateSpheres<FloatingPointMath<double>>(
                new(Origin,0,0),new(Earth),new(Origin+Earth+.9*Small,0,0),new(Small),out _,out var Arithmetic);
            Assert.Equal(Resolved?SphereContactStatus.Overlapping:SphereContactStatus.InsufficientPrecision,Status);
            Assert.Equal(SphereContactArithmetic.Storage,Arithmetic);
            Assert.Equal(SphereContactStatus.Separated,Physics<double>.EvaluateSpheres<FloatingPointMath<double>>(
                new(Origin,0,0),new(Earth),new(Origin+Earth+1,0,0),new(Small),out _));
        }
    }

    [Fact]
    public void FixedPointDistinguishesMillimetersAfterMovingTheOrigin(){
        var Earth=LogicalScalar.FromInt64(6_371_000);
        var Small=LogicalScalar.FromRatio(5,1000);
        var Altitude=LogicalScalar.FromRatio(3,1000);
        var Zero=LogicalScalar.Zero;
        var Origin=LogicalScalar.FromInt64(LogicalScalar.TotalBits==64?1L<<28:1L<<56);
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

    [Fact]
    public void ExplicitFixedPrecisionsUseTheSameSphereContactKernel(){
        AssertSphereContact<Q64_64>();
        AssertSphereContact<Q96_96>();
    }

    private static void AssertSphereContact<TFormat>() where TFormat:unmanaged,IFixedCoordinateFormat<TFormat> {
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

    [Fact]
    public void OrdinarySpheresDistinguishTouchingAndCoincidentCenters(){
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
