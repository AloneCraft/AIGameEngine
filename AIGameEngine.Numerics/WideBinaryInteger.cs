using System.Numerics;
using System.Runtime.CompilerServices;
namespace AIGameEngine.Numerics;
/// <summary>binary32・binary64 の幾何判定を広い整数格子で行うための一時値。</summary>
public struct WideBinaryInteger{
    // binary64 の両端を最小の指数にそろえ、二乗と平方根のガード桁を収める。
    internal const int WordCount=72;
    [InlineArray(WordCount)]
    private struct WordBuffer{private ulong First;}
    private WordBuffer Words;
    public static WideBinaryInteger Zero=>default;
    public static WideBinaryInteger One=>FromInt64(1);
    public readonly int Sign{
        get{
            if(unchecked((long)this.Words[WordCount-1])<0){
                return-1;
            }else if(this.IsZero){
                return 0;
            }else{
                return 1;
            }
        }
    }
    public readonly bool IsZero=>((ReadOnlySpan<ulong>)this.Words).IndexOfAnyExcept(0UL)<0;
    public static WideBinaryInteger FromInt64(long Value){
        WideBinaryInteger Result=default;
        Span<ulong>Words=Result.Words;
        ulong 選んだ値;
        if(Value<0){
            選んだ値=ulong.MaxValue;
        }else{
            選んだ値=0;
        }
        Words.Fill(選んだ値);
        Words[0]=unchecked((ulong)Value);
        return Result;
    }
    public readonly long ToInt64(){
        var Value=unchecked((long)this.Words[0]);
        ReadOnlySpan<ulong>Words=this.Words;
        ulong 選んだ値;
        if(Value<0){
            選んだ値=ulong.MaxValue;
        }else{
            選んだ値=0;
        }
        if(Words[1..].ContainsAnyExcept(選んだ値)){throw new OverflowException();}
        return Value;
    }
    public readonly int GetBitLength(){
        WideBinaryInteger Magnitude;
        if(this.Sign<0){
            Magnitude=Zero-this;
        }else{
            Magnitude=this;
        }
        for(var Index=WordCount-1;Index>=0;Index--){
            var Word=Magnitude.Words[Index];
            if(Word!=0){return Index*64+BitOperations.Log2(Word)+1;}
        }
        return 0;
    }
    public static WideBinaryInteger operator+(WideBinaryInteger Left,WideBinaryInteger Right){
        WideBinaryInteger Result=default;
        if(FixedArithmetic.TryAdd(Left.Words,Right.Words,Result.Words)){
            return Result;
        }else{
            throw new OverflowException();
        }
    }
    public static WideBinaryInteger operator-(WideBinaryInteger Left,WideBinaryInteger Right){
        WideBinaryInteger Result=default;
        if(FixedArithmetic.TrySubtract(Left.Words,Right.Words,Result.Words)){
            return Result;
        }else{
            throw new OverflowException();
        }
    }
    public static WideBinaryInteger operator*(WideBinaryInteger Left,WideBinaryInteger Right){
        WideBinaryInteger Result=default;
        if(FixedArithmetic.TryMultiply(Left.Words,Right.Words,0,Result.Words)){
            return Result;
        }else{
            throw new OverflowException();
        }
    }
    public static WideBinaryInteger operator<<(WideBinaryInteger Value,int Shift){
        if((uint)Shift>=WordCount*64-1){throw new ArgumentOutOfRangeException(nameof(Shift));}
        WideBinaryInteger Multiplier=default;
        Multiplier.Words[Shift/64]=1UL<<(Shift%64);
        return Value*Multiplier;
    }
    public static WideBinaryInteger Divide(WideBinaryInteger Numerator,WideBinaryInteger Denominator,int FractionalBits){
        WideBinaryInteger Result=default;
        if(FixedArithmetic.TryDivide(Numerator.Words,Denominator.Words,FractionalBits,Result.Words)){
            return Result;
        }else{
            throw new OverflowException();
        }
    }
    public static WideBinaryInteger SquareRoot(WideBinaryInteger Squared,int FractionalBits){
        WideBinaryInteger Result=default;
        if(FixedArithmetic.TrySquareRoot(Squared.Words,FractionalBits,Result.Words)){
            return Result;
        }else{
            throw new OverflowException();
        }
    }
}
