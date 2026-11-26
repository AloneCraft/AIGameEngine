using System.Numerics;
using CSharpGameEngine.Numerics;

namespace CSharpGameEngine.Entities.Tests;

public sealed class GenericSpaceSpec {
    [Fact]
    public void FixedScalarsShareStandardArithmeticConstraintsWithFloatingPoint(){
        Assert.Equal(7f,Evaluate(4f,2f,1f));
        Assert.Equal(7d,Evaluate(4d,2d,1d));
        Assert.Equal(LogicalScalar.FromInt64(7),Evaluate(LogicalScalar.FromInt64(4),LogicalScalar.FromInt64(2),LogicalScalar.One));
        VerifyFixed<Q64_64>();
        VerifyFixed<Q96_96>();

        static void VerifyFixed<TFormat>() where TFormat:unmanaged,IFixedCoordinateFormat<TFormat> {
            var Four=FixedScalar<TFormat>.FromInt64(4);
            var Two=FixedScalar<TFormat>.FromInt64(2);
            Assert.Equal(FixedScalar<TFormat>.FromInt64(7),Evaluate(Four,Two,FixedScalar<TFormat>.One));
            Assert.Equal(FixedScalar<TFormat>.FromInt64(-2),FixedScalar<TFormat>.FromInt64(-4)/Two);
            Assert.Throws<DivideByZeroException>(()=>{_ = Four/FixedScalar<TFormat>.Zero;});
            var Highest=WideFixedInteger.PowerOfTwo(FixedScalar<TFormat>.TotalBits-1)-WideFixedInteger.One;
            Assert.True(FixedScalar<TFormat>.TryCreateFixedInteger(Highest,out var Maximum));
            Assert.Throws<OverflowException>(()=>{_ = Maximum*Two;});
        }

        static T Evaluate<T>(T A,T B,T C) where T:IAdditionOperators<T,T,T>,ISubtractionOperators<T,T,T>,
            IMultiplyOperators<T,T,T>,IDivisionOperators<T,T,T> => (A*B+A/B)-(B+C);
    }

    [Fact]
    public void WideDivisionUsesNearestEvenForShortAndPowerOfTwoDivisors(){
        var One=WideFixedInteger.One;
        var Two=WideFixedInteger.PowerOfTwo(1);
        var Three=Two+One;
        var Six=Three+Three;
        var Ten=Six+Two+Two;
        var NegativeSix=default(WideFixedInteger)-Six;
        Assert.True(WideFixedInteger.Divide(One,Two,0).IsZero);
        Assert.Equal(0,WideFixedInteger.Divide(Three,Two,0).CompareTo(Two));
        Assert.Equal(0,WideFixedInteger.Divide(Ten,Six,0).CompareTo(Two));
        Assert.Equal(0,WideFixedInteger.Divide(Ten,NegativeSix,0).CompareTo(default(WideFixedInteger)-Two));
        Assert.Equal(0,WideFixedInteger.SquareRoot(One,0).CompareTo(One));
    }
    [Fact]
    public void Fixed192AdditionPropagatesCarryAndRejectsSignedOverflow(){
        FixedScalar<Q96_96> LeastBit=new(new(1,0,0));
        FixedScalar<Q96_96> TwoWords=new(new(ulong.MaxValue,ulong.MaxValue,0));
        Assert.True(FixedScalar<Q96_96>.TryAdd(TwoWords,LeastBit,out var Sum));
        Assert.Equal(new Q96_96(0,0,1),Sum.Raw);

        FixedScalar<Q96_96> Maximum=new(new(ulong.MaxValue,ulong.MaxValue,long.MaxValue));
        FixedScalar<Q96_96> Minimum=new(new(0,0,long.MinValue));
        FixedScalar<Q96_96> NegativeLeastBit=new(new(ulong.MaxValue,ulong.MaxValue,-1));
        Assert.False(FixedScalar<Q96_96>.TryAdd(Maximum,LeastBit,out Sum));
        Assert.Equal(default,Sum);
        Assert.False(FixedScalar<Q96_96>.TryAdd(Minimum,NegativeLeastBit,out Sum));
        Assert.Equal(default,Sum);
        Assert.True(FixedScalar<Q96_96>.TryAdd(Minimum,Maximum,out Sum));
        Assert.Equal(NegativeLeastBit,Sum);
    }

    [Fact]
    public void DirectionKeepsItsPrecisionAtTheSmallestRepresentableDisplacement(){
        // 各成分は最小値。物理単位に戻した長さでは単位ベクトルを復元できない。
        var Vector=new Space<float>.Vector3(float.Epsilon,-float.Epsilon,0);
        Assert.True(Space<float>.TryLengthAndDirection<FloatingPointMath<float>>(Vector,out var Length,out Vector));
        Assert.Equal(float.Epsilon,Length);
        Assert.InRange(Vector.R,.7071067f,.7071069f);
        Assert.Equal(-Vector.R,Vector.U);
        Assert.Equal(0f,Vector.F);
    }

    [Fact]
    public void LengthHandlesZeroAndRangeLimitsWithoutPartialOutputs(){
        Assert.True(Space<double>.TryLengthAndDirection<FloatingPointMath<double>>(default,out var Length,out var Unit));
        Assert.Equal(0d,Length);
        Assert.Equal(default,Unit);
        Assert.True(Space<double>.TryLength<FloatingPointMath<double>>(new(0,-double.MaxValue,0),out Length));
        Assert.Equal(double.MaxValue,Length);
        Assert.False(Space<double>.TryLengthAndDirection<FloatingPointMath<double>>(new(double.MaxValue,double.MaxValue,0),out Length,out Unit));
        Assert.Equal(0d,Length);
        Assert.Equal(default,Unit);
        Assert.False(Space<double>.TryLength<FloatingPointMath<double>>(new(0,0,double.NaN),out Length));
        Assert.Equal(0d,Length);
    }

    [Fact]
    public void CameraRelativePositionPreservesSmallDistancesAtLargeCoordinates(){
        var Origin=LogicalScalar.FromInt64(LogicalScalar.TotalBits==64?1L<<29:1L<<56);
        var Unit=LogicalScalar.One;
        var Point=Origin+Unit;
        Assert.True(Origin.TryToSingle(out var ProjectedOrigin));
        Assert.True(Point.TryToSingle(out var ProjectedPoint));
        Assert.Equal(ProjectedOrigin,ProjectedPoint);

        Assert.True(Space<LogicalScalar>.TryRelativeTo<ProfileScalarMath>(
            new(Point,Origin-Unit,Origin),new(Origin,Origin,Origin),out var Relative));
        Assert.Equal(Unit,Relative.R);
        Assert.Equal(-Unit,Relative.U);
        Assert.Equal(LogicalScalar.Zero,Relative.F);
    }

    [Fact]
    public void RelativeCoordinatesRejectAnUnrepresentableDifference(){
        Assert.False(Space<LogicalScalar>.TryRelativeTo<ProfileScalarMath>(
            new(LogicalScalar.One,LogicalScalar.MaxValue,default),new(default,LogicalScalar.MinValue,default),out var FixedRelative));
        Assert.Equal(default,FixedRelative.R);
        Assert.False(Space<float>.TryRelativeTo<FloatingPointMath<float>>(
            new(1,float.MaxValue,0),new(0,-float.MaxValue,0),out var SingleRelative));
        Assert.Equal(0f,SingleRelative.R);
        Assert.False(Space<double>.TryRelativeTo<FloatingPointMath<double>>(
            new(1,double.NaN,0),default,out var DoubleRelative));
        Assert.Equal(0d,DoubleRelative.R);
    }

    [Fact]
    public void StandardFloatingPointAndFixedPointUseTheSameArithmeticContract(){
        Assert.Equal(2f,Compute<FloatingPointMath<float>,float>());
        Assert.Equal(2d,Compute<FloatingPointMath<double>,double>());
        Assert.Equal(LogicalScalar.FromInt64(2),Compute<ProfileScalarMath,LogicalScalar>());
        Assert.False(FloatingPointMath<double>.TryDivide(1,double.PositiveInfinity,out var Invalid));
        Assert.Equal(0d,Invalid);
    }

    private static T Compute<TMath,T>() where TMath:struct,IScalarMath<T> where T:unmanaged {
        Assert.True(TMath.TryAdd(TMath.One,TMath.One,out var Two));
        Assert.True(TMath.TryMultiply(Two,Two,out var Four));
        Assert.True(TMath.TrySquareRoot(Four,out var Root));
        Assert.True(TMath.TryDivide(Root,TMath.One,out var Result));
        Assert.False(TMath.TryDivide(Root,TMath.Zero,out _));
        return Result;
    }
}
