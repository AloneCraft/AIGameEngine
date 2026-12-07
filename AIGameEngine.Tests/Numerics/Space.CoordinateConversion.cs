using AIGameEngine.Numerics;
using Xunit;
namespace AIGameEngine.Tests;
using AIGameEngine.Numerics;
public sealed partial class Space{
    [Fact,Trait("Category","Unit")]public void SinglePositionsWidenExactlyIncludingSubnormals(){
        var Source=new Space<float>.Position(1.25f,-3.5f,float.Epsilon);
        var Status=Space<float>.ConvertPosition<double,FloatingCoordinateEncoding<float>,FloatingCoordinateEncoding<double>>(Source,out var Result);
        Assert.Equal(CoordinateConversionStatus.Exact,Status);
        Assert.Equal((double)Source.R,Result.R);
        Assert.Equal((double)Source.U,Result.U);
        Assert.Equal((double)Source.F,Result.F);
    }
    [Fact,Trait("Category","Unit")]public void NarrowingUsesNearestEvenAndReportsLostPrecision(){
        var Source=new Space<double>.Vector3(16_777_217d,16_777_219d,-double.Epsilon);
        var Status=Space<double>.ConvertVector<float,FloatingCoordinateEncoding<double>,FloatingCoordinateEncoding<float>>(Source,out var Result);
        Assert.Equal(CoordinateConversionStatus.Rounded,Status);
        Assert.Equal(16_777_216f,Result.R);
        Assert.Equal(16_777_220f,Result.U);
        Assert.Equal(0f,Result.F);
    }
    [Fact,Trait("Category","Unit")]public void AFailedAxisLeavesNoPartiallyConvertedPosition(){
        var Status=Space<double>.ConvertPosition<float,FloatingCoordinateEncoding<double>,FloatingCoordinateEncoding<float>>(
            new(1,double.MaxValue,3),out var Result);
        Assert.Equal(CoordinateConversionStatus.OutOfRange,Status);
        Assert.Equal(default,Result);
        Status=Space<double>.ConvertPosition<float,FloatingCoordinateEncoding<double>,FloatingCoordinateEncoding<float>>(
            new(1,double.NaN,3),out Result);
        Assert.Equal(CoordinateConversionStatus.NonFinite,Status);
        Assert.Equal(default,Result);
    }
    [Fact,Trait("Category","Unit")]public void FixedPointConversionDistinguishesExactAndRoundedValues(){
        var Tiny=Math.ScaleB(1,-LogicalScalar.FractionalBits-1);
        var Status=Space<double>.ConvertPosition<LogicalScalar,FloatingCoordinateEncoding<double>,ProfileCoordinateEncoding>(
            new(1.25,-2.5,Tiny),out var Fixed);
        Assert.Equal(CoordinateConversionStatus.Rounded,Status);
        Assert.Equal(LogicalScalar.Zero,Fixed.F);
        Status=Space<LogicalScalar>.ConvertPosition<double,ProfileCoordinateEncoding,FloatingCoordinateEncoding<double>>(Fixed,out var Result);
        Assert.Equal(CoordinateConversionStatus.Exact,Status);
        Assert.Equal(1.25,Result.R);
        Assert.Equal(-2.5,Result.U);
    }
    [Fact,Trait("Category","Unit")]public void FixedValuesAreComparedBeforeAnyIntermediateFloatingPointRounding(){
        var Fine=LogicalScalar.FromSingle(MathF.ScaleB(1f,-LogicalScalar.FractionalBits));
        var Source=new Space<LogicalScalar>.Position(LogicalScalar.One,Fine,LogicalScalar.One+Fine);
        var Status=Space<LogicalScalar>.ConvertPosition<double,ProfileCoordinateEncoding,FloatingCoordinateEncoding<double>>(Source,out var Result);
        CoordinateConversionStatus 選んだ値;
        var 定数の条件1=LogicalScalar.FractionalBits>52;
        if(定数の条件1){
            選んだ値=CoordinateConversionStatus.Rounded;
        }else{
            選んだ値=CoordinateConversionStatus.Exact;
        }
        Assert.Equal(選んだ値,Status);
        Assert.Equal(Math.ScaleB(1,-LogicalScalar.FractionalBits),Result.U);
        Assert.Equal(1+Result.U,Result.F);
    }
    [Fact,Trait("Category","Unit")]public void TransformRoundTripPreservesAllComponentsIncludingNonUniformScale(){
        var Source=new Space<float>.Transform(new(-2.5f,0.25f,3),new(0.5f,-0.5f,0.5f,-0.5f),new(-2,4,0));
        var Status=Space<float>.ConvertTransform<LogicalScalar,FloatingCoordinateEncoding<float>,ProfileCoordinateEncoding>(Source,out var Fixed);
        Assert.Equal(CoordinateConversionStatus.Exact,Status);
        Status=Space<LogicalScalar>.ConvertTransform<float,ProfileCoordinateEncoding,FloatingCoordinateEncoding<float>>(Fixed,out var Result);
        Assert.Equal(CoordinateConversionStatus.Exact,Status);
        Assert.Equal(Source,Result);
    }
    [Fact,Trait("Category","Unit")]public void LateComponentFailureDiscardsTheEntireTransform(){
        var Source=new Space<double>.Transform(new(1,2,3),new(0,0,0,double.BitIncrement(1)),new(2,-3,4));
        var Status=Space<double>.ConvertTransform<float,FloatingCoordinateEncoding<double>,FloatingCoordinateEncoding<float>>(Source,out var Result);
        Assert.Equal(CoordinateConversionStatus.Rounded,Status);
        Assert.Equal(new Space<float>.Transform(new(1,2,3),new(0,0,0,1),new(2,-3,4)),Result);
        Source.Scale.F=double.MaxValue;
        Status=Space<double>.ConvertTransform<float,FloatingCoordinateEncoding<double>,FloatingCoordinateEncoding<float>>(Source,out Result);
        Assert.Equal(CoordinateConversionStatus.OutOfRange,Status);
        Assert.Equal(default,Result);
        Source.Position.R=double.MaxValue;
        Source.Scale.F=double.NaN;
        Status=Space<double>.ConvertTransform<float,FloatingCoordinateEncoding<double>,FloatingCoordinateEncoding<float>>(Source,out Result);
        Assert.Equal(CoordinateConversionStatus.NonFinite,Status);
        Assert.Equal(default,Result);
    }
    [Fact,Trait("Category","Unit")]public void RayAndBoundsUseTheSameRoundingContractForEachEndpoint(){
        var Ray=new Space<double>.Ray(new(2,3,-1),new(0.125,16_777_217d,0));
        var Status=Space<double>.ConvertRay<float,FloatingCoordinateEncoding<double>,FloatingCoordinateEncoding<float>>(Ray,out var ConvertedRay);
        Assert.Equal(CoordinateConversionStatus.Rounded,Status);
        Assert.Equal(new Space<float>.Ray(new(2,3,-1),new(0.125f,16_777_216f,0)),ConvertedRay);
        var Bounds=new Space<double>.Aabb(new(-3,-2,-1),new(16_777_219d,5,9));
        Status=Space<double>.ConvertAabb<float,FloatingCoordinateEncoding<double>,FloatingCoordinateEncoding<float>>(Bounds,out var ConvertedBounds);
        Assert.Equal(CoordinateConversionStatus.Rounded,Status);
        Assert.Equal(new Space<float>.Aabb(new(-3,-2,-1),new(16_777_220f,5,9)),ConvertedBounds);
    }
}
