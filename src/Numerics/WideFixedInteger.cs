using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace CSharpGameEngine.Numerics;

/// <summary>固定小数点の保存整数を展開して計算する、1024ビットの一時値。128 バイトあるので、読むだけの引数は in で受け取り、呼ぶ側に写しを作らない。</summary>
public struct WideFixedInteger:IComparable<WideFixedInteger> {
    [InlineArray(16)]
    private struct Words1024 {private ulong First;}
    private Words1024 Words;

    public static WideFixedInteger One=>PowerOfTwo(0);

    public static WideFixedInteger PowerOfTwo(int Bit){
        if((uint)Bit>=1023){throw new ArgumentOutOfRangeException(nameof(Bit));}
        WideFixedInteger Value=default;
        Value.Words[Bit/64]=1UL<<(Bit%64);
        return Value;
    }

    public static WideFixedInteger ReadLittleEndian(ReadOnlySpan<byte> Bytes){
        if(Bytes.Length is not (8 or 16 or 24)){throw new ArgumentException("A fixed storage width is required.",nameof(Bytes));}
        WideFixedInteger Value=default;
        Span<ulong> Words=Value.Words;
        Words.Fill((Bytes[^1]&128)==0?0UL:ulong.MaxValue);
        for(int Index=0;Index<Bytes.Length/8;Index++){
            Words[Index]=BinaryPrimitives.ReadUInt64LittleEndian(Bytes[(Index*8)..]);
        }
        return Value;
    }

    public readonly bool TryWriteLittleEndian(Span<byte> Bytes){
        if(Bytes.Length is not (8 or 16 or 24)){return false;}
        ReadOnlySpan<ulong> Source=this.Words;
        var Count=Bytes.Length/8;
        var Sign=unchecked((long)Source[Count-1])<0?ulong.MaxValue:0UL;
        for(int Index=Count;Index<Source.Length;Index++){
            if(Source[Index]!=Sign){return false;}
        }
        for(int Index=0;Index<Count;Index++){
            BinaryPrimitives.WriteUInt64LittleEndian(Bytes[(Index*8)..],Source[Index]);
        }
        return true;
    }

    public readonly bool IsZero {
        get {
            foreach(var Word in this.Words){if(Word!=0){return false;}}
            return true;
        }
    }

    public readonly int CompareTo(WideFixedInteger Other){
        ReadOnlySpan<ulong> Left=this.Words;
        ReadOnlySpan<ulong> Right=Other.Words;
        var High=unchecked((long)Left[^1]).CompareTo(unchecked((long)Right[^1]));
        if(High!=0){return High;}
        for(int Index=Left.Length-2;Index>=0;Index--){
            var Order=Left[Index].CompareTo(Right[Index]);
            if(Order!=0){return Order;}
        }
        return 0;
    }

    public static WideFixedInteger operator +(in WideFixedInteger Left,in WideFixedInteger Right){
        WideFixedInteger Result=default;
        return FixedArithmetic.TryAdd(Left.Words,Right.Words,Result.Words)?Result:throw new OverflowException();
    }
    public static WideFixedInteger operator -(in WideFixedInteger Left,in WideFixedInteger Right){
        WideFixedInteger Result=default;
        return FixedArithmetic.TrySubtract(Left.Words,Right.Words,Result.Words)?Result:throw new OverflowException();
    }
    public static WideFixedInteger operator *(in WideFixedInteger Left,in WideFixedInteger Right){
        WideFixedInteger Result=default;
        return FixedArithmetic.TryMultiply(Left.Words,Right.Words,0,Result.Words)?Result:throw new OverflowException();
    }
    public static WideFixedInteger operator <<(in WideFixedInteger Value,int Bits)=>Value*PowerOfTwo(Bits);

    public static WideFixedInteger Divide(in WideFixedInteger Numerator,in WideFixedInteger Denominator,int FractionBits){
        WideFixedInteger Result=default;
        return FixedArithmetic.TryDivide(Numerator.Words,Denominator.Words,FractionBits,Result.Words)?Result:throw new OverflowException();
    }

    public static WideFixedInteger SquareRoot(in WideFixedInteger Value,int FractionBits){
        WideFixedInteger Result=default;
        return FixedArithmetic.TrySquareRoot(Value.Words,FractionBits,Result.Words)?Result:throw new OverflowException();
    }
}
