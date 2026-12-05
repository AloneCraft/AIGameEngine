using System.Buffers.Binary;
using System.Runtime.CompilerServices;
namespace AIGameEngine.Numerics;
/// <summary>固定小数点の保存整数を展開して計算する、1024ビットの一時値。</summary>
public struct WideFixedInteger:IComparable<WideFixedInteger>{
    [InlineArray(16)]
    private struct Words1024{private ulong First;}
    private Words1024 Words;
    public static WideFixedInteger One=>PowerOfTwo(0);
    public static WideFixedInteger PowerOfTwo(int Bit){
        if((uint)Bit>=1023){throw new ArgumentOutOfRangeException(nameof(Bit));}
        WideFixedInteger Value=default;
        Value.Words[Bit/64]=1UL<<(Bit%64);
        return Value;
    }
    public static WideFixedInteger ReadLittleEndian(ReadOnlySpan<byte>Bytes){
        if(Bytes.Length is not(8 or 16 or 24)){throw new ArgumentException("A fixed storage width is required.",nameof(Bytes));}
        WideFixedInteger Value=default;
        Span<ulong>Words=Value.Words;
        ulong 選んだ値;
        if((Bytes[^1]&128)==0){
            選んだ値=0UL;
        }else{
            選んだ値=ulong.MaxValue;
        }
        Words.Fill(選んだ値);
        for(int Index=0;Index<Bytes.Length/8;Index++){
            Words[Index]=BinaryPrimitives.ReadUInt64LittleEndian(Bytes[(Index*8)..]);
        }
        return Value;
    }
    public readonly bool TryWriteLittleEndian(Span<byte>Bytes){
        if(Bytes.Length is not(8 or 16 or 24)){return false;}
        ReadOnlySpan<ulong>Source=this.Words;
        var Count=Bytes.Length/8;
        ulong Sign;
        if(unchecked((long)Source[Count-1])<0){
            Sign=ulong.MaxValue;
        }else{
            Sign=0UL;
        }
        for(int Index=Count;Index<Source.Length;Index++){
            if(Source[Index]!=Sign){return false;}
        }
        for(int Index=0;Index<Count;Index++){
            BinaryPrimitives.WriteUInt64LittleEndian(Bytes[(Index*8)..],Source[Index]);
        }
        return true;
    }
    public readonly bool IsZero{
        get{
            foreach(var Word in this.Words){if(Word!=0){return false;}}
            return true;
        }
    }
    // 64/128/192 ビットの保存座標の差なら、符号付き 4 ワードに収まる。
    [AIGameEngine.Contracts.ExternalNumericAdapter]
    internal readonly bool TryToSingle(int FractionBits,out float Result){
        ReadOnlySpan<ulong>Source=this.Words;
        ulong Sign;
        if(unchecked((long)Source[3])<0){
            Sign=ulong.MaxValue;
        }else{
            Sign=0UL;
        }
        if(Source[4..].ContainsAnyExcept(Sign)){Result=default;return false;}
        return FixedArithmetic.TryToSingle(Source[..4],FractionBits,out Result);
    }
    public readonly int CompareTo(WideFixedInteger Other){
        ReadOnlySpan<ulong>Left=this.Words;
        ReadOnlySpan<ulong>Right=Other.Words;
        var High=unchecked((long)Left[^1]).CompareTo(unchecked((long)Right[^1]));
        if(High!=0){return High;}
        for(int Index=Left.Length-2;Index>=0;Index--){
            var Order=Left[Index].CompareTo(Right[Index]);
            if(Order!=0){return Order;}
        }
        return 0;
    }
    public static WideFixedInteger operator+(WideFixedInteger Left,WideFixedInteger Right){
        WideFixedInteger Result=default;
        if(FixedArithmetic.TryAdd(Left.Words,Right.Words,Result.Words)){
            return Result;
        }else{
            throw new OverflowException();
        }
    }
    public static WideFixedInteger operator-(WideFixedInteger Left,WideFixedInteger Right){
        WideFixedInteger Result=default;
        if(FixedArithmetic.TrySubtract(Left.Words,Right.Words,Result.Words)){
            return Result;
        }else{
            throw new OverflowException();
        }
    }
    public static WideFixedInteger operator*(WideFixedInteger Left,WideFixedInteger Right){
        return MultiplyScaled(Left,Right,0);
    }
    internal static WideFixedInteger MultiplyScaled(WideFixedInteger Left,WideFixedInteger Right,int FractionBits){
        WideFixedInteger Result=default;
        if(FixedArithmetic.TryMultiply(Left.Words,Right.Words,FractionBits,Result.Words)){
            return Result;
        }else{
            throw new OverflowException();
        }
    }
    public static WideFixedInteger operator<<(WideFixedInteger Value,int Bits)=>Value*PowerOfTwo(Bits);
    public static WideFixedInteger Divide(WideFixedInteger Numerator,WideFixedInteger Denominator,int FractionBits){
        WideFixedInteger Result=default;
        if(FixedArithmetic.TryDivide(Numerator.Words,Denominator.Words,FractionBits,Result.Words)){
            return Result;
        }else{
            throw new OverflowException();
        }
    }
    public static WideFixedInteger SquareRoot(WideFixedInteger Value,int FractionBits){
        WideFixedInteger Result=default;
        if(FixedArithmetic.TrySquareRoot(Value.Words,FractionBits,Result.Words)){
            return Result;
        }else{
            throw new OverflowException();
        }
    }
}
