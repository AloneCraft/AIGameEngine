using System.Numerics;
using AIGameEngine.Numerics;
using Fixed192=AIGameEngine.Numerics.FixedScalar<AIGameEngine.Numerics.Q96_96>;
namespace AIGameEngine.Tests;
using AIGameEngine.Numerics;
public sealed partial class Space{
    [Fact,Trait("Category","Unit")]public void RenderMatrixPreservesFractionalTranslationAndAffineBasis(){
        var Origin=Fixed192.FromInt64(1L<<60);
        var Offset=new Fixed192(new(1UL<<63,0,0));
        var Two=Fixed192.FromInt64(2);
        var Three=Fixed192.FromInt64(3);
        var Four=Fixed192.FromInt64(4);
        var Pose=new Space<Fixed192>.AffineTransform(new(Two,default,default),new(Three,Four,default),
            new(default,default,Two),new(Origin+Offset,Origin-Offset,Origin));
        Assert.True(AIGameEngine.Numerics.Rendering<Fixed192>.TryCreateCameraRelativeMatrix<Fixed192>(
            Pose,new(Origin,Origin,Origin),out var Matrix));
        Assert.Equal(new Matrix4x4(2,0,0,0,3,4,0,0,0,0,2,0,MathF.ScaleB(1f,-33),-MathF.ScaleB(1f,-33),0,1),Matrix);
        var InvalidBasis=new Space<double>.AffineTransform(new(1,0,0),new(0,double.MaxValue,0),new(0,0,1),default);
        Assert.False(AIGameEngine.Numerics.Rendering<double>.TryCreateCameraRelativeMatrix<FloatingPointMath<double>>(
            InvalidBasis,default,out var Rejected));
        Assert.Equal(default,Rejected);
    }
    [Fact,Trait("Category","Unit")]public void TypedAffineTransformsComposeScaleRotationAndTranslation(){
        Check<float,FloatingPointMath<float>>(static Value=>Value);
        Check<double,FloatingPointMath<double>>(static Value=>Value);
        Check<Fixed192,Fixed192>(static Value=>Fixed192.FromInt64(Value));
        static void Check<T,TMath>(Func<int,T>Number)where T:unmanaged where TMath:struct,IScalarMath<T>{
            var Zero=Number(0);
            var First=new Space<T>.Transform(new(Number(10),Number(3),Number(-1)),
                new(Zero,Number(2),Zero,Zero),new(Number(2),Number(3),Number(-4)));
            var Second=new Space<T>.Transform(new(Number(1),Number(2),Number(3)),
                new(Zero,Zero,Zero,Number(1)),new(Number(3),Number(-1),Number(2)));
            Assert.True(Space<T>.TryCreateAffineTransform<TMath>(First,out var A));
            Assert.True(Space<T>.TryCreateAffineTransform<TMath>(Second,out var B));
            var Point=new Space<T>.Position(Number(1),Number(2),Number(3));
            var Direction=new Space<T>.Vector3(Point.R,Point.U,Point.F);
            Assert.True(A.TryTransformVector<TMath>(Direction,out Direction));
            Assert.Equal(new Space<T>.Vector3(Number(-2),Number(6),Number(12)),Direction);
            Assert.True(A.TryTransformPoint<TMath>(Point,out var Sequential));
            Assert.True(B.TryTransformPoint<TMath>(Sequential,out Sequential));
            Assert.True(A.TryThen<TMath>(B,out B));
            Assert.True(B.TryTransformPoint<TMath>(Point,out Point));
            Assert.Equal(new Space<T>.Position(Number(25),Number(-7),Number(25)),Point);
            Assert.Equal(Sequential,Point);
        }
    }
    [Fact,Trait("Category","Unit")]public void AffineTransformRejectsNonFiniteInputAndDoesNotPublishAnOverflowingPoint(){
        var Pose=new Space<double>.Transform(new(double.PositiveInfinity,0,0),new(0,0,0,1),new(1,1,1));
        Assert.False(Space<double>.TryCreateAffineTransform<FloatingPointMath<double>>(Pose,out var Affine));
        Assert.Equal(default,Affine);
        Pose.Position=new(double.MaxValue,0,0);
        Assert.True(Space<double>.TryCreateAffineTransform<FloatingPointMath<double>>(Pose,out Affine));
        Assert.False(Affine.TryTransformPoint<FloatingPointMath<double>>(new(double.MaxValue,2,3),out var Point));
        Assert.Equal(default,Point);
    }
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
    [Fact,Trait("Category","Unit")]public void GameProfileProjectsOppositeStorageEndpoints(){
        var Point=new Space<LogicalScalar>.Position(LogicalScalar.MaxValue,LogicalScalar.MinValue,LogicalScalar.One);
        var Origin=new Space<LogicalScalar>.Position(LogicalScalar.MinValue,LogicalScalar.MaxValue,default);
        Assert.True(Space<LogicalScalar>.TryProjectRelativeToSingle<ProfileScalarMath>(Point,Origin,out var Relative));
        var Magnitude=MathF.ScaleB(1f,LogicalScalar.TotalBits-LogicalScalar.FractionalBits);
        Assert.Equal(new System.Numerics.Vector3(Magnitude,-Magnitude,1f),Relative);
    }
#endif
    [Fact,Trait("Category","Unit")]public void RenderingDifferenceCanExceedEitherFixedPointEndpoint(){
        var Maximum=new Fixed192(new(ulong.MaxValue,ulong.MaxValue,long.MaxValue));
        var Minimum=new Fixed192(new(0,0,long.MinValue));
        var Point=new Space<Fixed192>.Position(Maximum,Minimum,Fixed192.One);
        var Origin=new Space<Fixed192>.Position(Minimum,Maximum,default);
        Assert.False(Space<Fixed192>.TryRelativeTo<Fixed192>(Point,Origin,out _));
        Assert.True(Space<Fixed192>.TryProjectRelativeToSingle<Fixed192>(Point,Origin,out var Relative));
        Assert.Equal(new System.Numerics.Vector3(MathF.ScaleB(1f,96),-MathF.ScaleB(1f,96),1f),Relative);
    }
    [Fact,Trait("Category","Unit")]public void RenderingDifferenceRejectsNonfiniteSinglePrecisionWithoutPartialOutput(){
        Assert.False(Space<double>.TryProjectRelativeToSingle<FloatingPointMath<double>>(
            new(1d,double.MaxValue,0d),default,out var Relative));
        Assert.Equal(default,Relative);
    }
    [Fact,Trait("Category","Unit")]public void FixedScalarsShareStandardArithmeticConstraintsWithFloatingPoint(){
        Assert.Equal(7f,Evaluate(4f,2f,1f));
        Assert.Equal(7d,Evaluate(4d,2d,1d));
        Assert.Equal(LogicalScalar.FromInt64(7),Evaluate(LogicalScalar.FromInt64(4),LogicalScalar.FromInt64(2),LogicalScalar.One));
        VerifyFixed<Q64_64>();
        VerifyFixed<Q96_96>();
        static void VerifyFixed<TFormat>()where TFormat:unmanaged,IFixedCoordinateFormat<TFormat>{
            var Four=FixedScalar<TFormat>.FromInt64(4);
            var Two=FixedScalar<TFormat>.FromInt64(2);
            Assert.Equal(FixedScalar<TFormat>.FromInt64(7),Evaluate(Four,Two,FixedScalar<TFormat>.One));
            Assert.Equal(FixedScalar<TFormat>.FromInt64(-2),FixedScalar<TFormat>.FromInt64(-4)/Two);
            Assert.Throws<DivideByZeroException>(()=>{_=Four/FixedScalar<TFormat>.Zero;});
            var Highest=WideFixedInteger.PowerOfTwo(FixedScalar<TFormat>.TotalBits-1)-WideFixedInteger.One;
            Assert.True(FixedScalar<TFormat>.TryCreateFixedInteger(Highest,out var Maximum));
            Assert.Throws<OverflowException>(()=>{_=Maximum*Two;});
        }
        static T Evaluate<T>(T A,T B,T C)where T:IAdditionOperators<T,T,T>,ISubtractionOperators<T,T,T>,
            IMultiplyOperators<T,T,T>,IDivisionOperators<T,T,T> =>(A*B+A/B)-(B+C);
    }
    [Fact,Trait("Category","Unit")]public void WideDivisionUsesNearestEvenForShortAndPowerOfTwoDivisors(){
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
    [Fact,Trait("Category","Unit")]public void Fixed192AdditionPropagatesCarryAndRejectsSignedOverflow(){
        FixedScalar<Q96_96>LeastBit=new(new(1,0,0));
        FixedScalar<Q96_96>TwoWords=new(new(ulong.MaxValue,ulong.MaxValue,0));
        Assert.True(FixedScalar<Q96_96>.TryAdd(TwoWords,LeastBit,out var Sum));
        Assert.Equal(new Q96_96(0,0,1),Sum.Raw);
        FixedScalar<Q96_96>Maximum=new(new(ulong.MaxValue,ulong.MaxValue,long.MaxValue));
        FixedScalar<Q96_96>Minimum=new(new(0,0,long.MinValue));
        FixedScalar<Q96_96>NegativeLeastBit=new(new(ulong.MaxValue,ulong.MaxValue,-1));
        Assert.False(FixedScalar<Q96_96>.TryAdd(Maximum,LeastBit,out Sum));
        Assert.Equal(default,Sum);
        Assert.False(FixedScalar<Q96_96>.TryAdd(Minimum,NegativeLeastBit,out Sum));
        Assert.Equal(default,Sum);
        Assert.True(FixedScalar<Q96_96>.TryAdd(Minimum,Maximum,out Sum));
        Assert.Equal(NegativeLeastBit,Sum);
    }
    [Fact,Trait("Category","Unit")]public void DirectionKeepsItsPrecisionAtTheSmallestRepresentableDisplacement(){
        // 各成分は最小値。物理単位に戻した長さでは単位ベクトルを復元できない。
        var Vector=new Space<float>.Vector3(float.Epsilon,-float.Epsilon,0);
        Assert.True(Space<float>.TryLengthAndDirection<FloatingPointMath<float>>(Vector,out var Length,out Vector));
        Assert.Equal(float.Epsilon,Length);
        Assert.InRange(Vector.R,.7071067f,.7071069f);
        Assert.Equal(-Vector.R,Vector.U);
        Assert.Equal(0f,Vector.F);
    }
    [Fact,Trait("Category","Unit")]public void LengthHandlesZeroAndRangeLimitsWithoutPartialOutputs(){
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
    [Fact,Trait("Category","Unit")]public void CameraRelativePositionPreservesSmallDistancesAtLargeCoordinates(){
        long 選んだ値;
        var 定数の条件1=LogicalScalar.TotalBits==64;
        if(定数の条件1){
            選んだ値=1L<<29;
        }else{
            選んだ値=1L<<56;
        }
        var Origin=LogicalScalar.FromInt64(選んだ値);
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
    [Fact,Trait("Category","Unit")]public void RelativeCoordinatesRejectAnUnrepresentableDifference(){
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
    [Fact,Trait("Category","Unit")]public void StandardFloatingPointAndFixedPointUseTheSameArithmeticContract(){
        Assert.Equal(2f,Compute<FloatingPointMath<float>,float>());
        Assert.Equal(2d,Compute<FloatingPointMath<double>,double>());
        Assert.Equal(LogicalScalar.FromInt64(2),Compute<ProfileScalarMath,LogicalScalar>());
        Assert.False(FloatingPointMath<double>.TryDivide(1,double.PositiveInfinity,out var Invalid));
        Assert.Equal(0d,Invalid);
    }
    private static T Compute<TMath,T>()where TMath:struct,IScalarMath<T>where T:unmanaged{
        Assert.True(TMath.TryAdd(TMath.One,TMath.One,out var Two));
        Assert.True(TMath.TryMultiply(Two,Two,out var Four));
        Assert.True(TMath.TrySquareRoot(Four,out var Root));
        Assert.True(TMath.TryDivide(Root,TMath.One,out var Result));
        Assert.False(TMath.TryDivide(Root,TMath.Zero,out _));
        return Result;
    }
}
