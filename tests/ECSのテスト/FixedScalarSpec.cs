using System.Numerics;
using Fixed64=CSharpGameEngine.Numerics.FixedScalar<CSharpGameEngine.Numerics.Q32_32>;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>64 ビット（小数 32 ビット）の演算が、任意の桁の整数で計算した答えと一致するか。丸めは、いちばん近い値、同じ近さなら偶数。</summary>
public sealed class FixedScalarSpec {
    private const int Cases=200_000;
    private static readonly long[]Edges=[0,1,-1,2,-2,3,-3,1L<<31,-(1L<<31),(1L<<31)+1,(1L<<31)-1,1L<<32,-(1L<<32),(1L<<32)+1,3L<<31,1L<<62,-(1L<<62),long.MaxValue,long.MinValue,long.MaxValue-1,long.MinValue+1];
    private delegate bool Operation(Fixed64 Left,Fixed64 Right,out Fixed64 Result);
    [Fact,Trait("Category","Unit")]public void TryAdd()=>Check(Fixed64.TryAdd,static(Left,Right)=>Left+Right);
    [Fact,Trait("Category","Unit")]public void TrySubtract()=>Check(Fixed64.TrySubtract,static(Left,Right)=>Left-Right);
    [Fact,Trait("Category","Unit")]public void TryMultiply()=>Check(Fixed64.TryMultiply,static(Left,Right)=>Divide(Left*Right,BigInteger.One<<32));
    [Fact,Trait("Category","Unit")]public void TryDivide()=>Check(Fixed64.TryDivide,static(Left,Right)=>Right.IsZero?null:Divide(Left<<32,Right));
    [Fact,Trait("Category","Unit")]public void Compare(){
        foreach(var (Left,Right) in Pairs()){ Assert.Equal(Left.CompareTo(Right),Math.Sign(Fixed64.Compare(Raw(Left),Raw(Right)))); }
    }
    [Fact,Trait("Category","Unit")]public void FromInt64(){
        Assert.Equal(64,Fixed64.TotalBits);
        Assert.Equal(32,Fixed64.FractionalBits);
        Assert.Equal(Raw(-3L<<32),Fixed64.FromInt64(-3));
        Assert.Equal(Raw(long.MinValue),Fixed64.FromInt64(int.MinValue));
        Assert.Throws<OverflowException>(static()=>Fixed64.FromInt64(1L<<31));
    }
    [Fact,Trait("Category","Unit")]public void OperatorsThrowInsteadOfWrapping(){
        Assert.Throws<OverflowException>(static()=>Raw(long.MaxValue)+Raw(1));
        Assert.Throws<OverflowException>(static()=>Raw(long.MinValue)-Raw(1));
        Assert.Throws<OverflowException>(static()=>Raw(long.MaxValue)*Raw(long.MaxValue));
        Assert.Throws<OverflowException>(static()=>Raw(long.MinValue)/Raw(-(1L<<32)));
        Assert.Throws<DivideByZeroException>(static()=>Raw(1)/Raw(0));
    }
    private static Fixed64 Raw(long Value)=>new(new(Value));
    private static BigInteger Divide(BigInteger Numerator,BigInteger Denominator){
        var Quotient=BigInteger.DivRem(BigInteger.Abs(Numerator),BigInteger.Abs(Denominator),out var Remainder);
        var Twice=(Remainder*2).CompareTo(BigInteger.Abs(Denominator));
        if(Twice>0||(Twice==0&&!Quotient.IsEven)){ Quotient++; }
        return Numerator.Sign*Denominator.Sign<0?-Quotient:Quotient;
    }
    private static void Check(Operation Operation,Func<BigInteger,BigInteger,BigInteger?>Answer){
        foreach(var (Left,Right) in Pairs()){
            var Expected=Answer(Left,Right);
            var Fits=Expected>=long.MinValue&&Expected<=long.MaxValue;
            var Succeeded=Operation(Raw(Left),Raw(Right),out var Result);
            Assert.True(Fits==Succeeded,$"{Left} と {Right}: 表せるか {Fits}、実際 {Succeeded}");
            var Value=Fits?(long)Expected!.Value:0;
            Assert.True(Raw(Value)==Result,$"{Left} と {Right}: 正しい値 {Value}、実際 {Result.Raw}");
        }
    }
    /// <summary>端の値の全部の組と、桁数をばらした乱数。桁数をばらさないと、ほとんどの積があふれる。</summary>
    private static IEnumerable<(long Left,long Right)>Pairs(){
        foreach(var Left in Edges){ foreach(var Right in Edges){ yield return (Left,Right); } }
        var Random=new Random(20261224);
        long Next()=>Random.NextInt64(long.MinValue,long.MaxValue)>>Random.Next(64);
        for(var Index=0;Index<Cases;Index++){ yield return (Next(),Next()); }
        // ちょうど半分の丸めは、乱数ではほとんど出ない。
        for(var Index=0;Index<Cases/10;Index++){ yield return ((Random.NextInt64(1L<<30)*2+1)*(Random.Next(2)*2-1),1L<<31); }
        for(var Index=0;Index<Cases/10;Index++){ yield return ((Random.NextInt64(1L<<20)*2+1)*(Random.Next(2)*2-1),1L<<33); }
    }
}
