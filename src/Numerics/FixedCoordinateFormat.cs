using System.Runtime.CompilerServices;

namespace CSharpGameEngine.Numerics;

/// <summary>固定小数点の格納形式。桁は下位から並べた2の補数で受け渡す。</summary>
public interface IFixedCoordinateFormat<T> where T:unmanaged,IFixedCoordinateFormat<T> {
    static abstract int WordCount { get; }
    static abstract int FractionalBits { get; }
    static abstract T FromWords(ReadOnlySpan<ulong> Words);
    void CopyWords(Span<ulong> Words);
}

/// <summary>小数部32ビットを持つ64ビットの符号付き固定小数点形式。小さな範囲の中の値を、精度の設定によらず速く計算するために使う。</summary>
public readonly record struct Q32_32(long Value):IFixedCoordinateFormat<Q32_32> {
    public long Value { get; }=Value;
    public static int WordCount=>1;
    public static int FractionalBits=>32;
    public static Q32_32 FromWords(ReadOnlySpan<ulong> Words)=>new(unchecked((long)Words[0]));
    public void CopyWords(Span<ulong> Words)=>Words[0]=unchecked((ulong)this.Value);

    // 丸めは FixedArithmetic と同じく、いちばん近い値、同じ近さなら偶数。
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryAdd(long Left,long Right,out long Result){
        Result=unchecked(Left+Right);
        if(((Left^Result)&(Right^Result))>=0){return true;}
        Result=0;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TrySubtract(long Left,long Right,out long Result){
        Result=unchecked(Left-Right);
        if(((Left^Right)&(Left^Result))>=0){return true;}
        Result=0;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryMultiply(long Left,long Right,out long Result){
        var High=Math.BigMul(Left,Right,out long Product);
        var Low=unchecked((ulong)Product);
        // 切り捨てた商が奇数の時だけ 1 多く足すと、ちょうど半分が偶数へ丸まる。
        var Rounded=unchecked(Low+0x7FFFFFFFUL+((Low>>32)&1));
        if(Rounded<Low){High++;}
        if(High==(int)High){
            Result=unchecked((High<<32)|(long)(Rounded>>32));
            return true;
        }
        Result=0;
        return false;
    }

    internal static bool TryDivide(long Left,long Right,out long Result){
        Result=0;
        if(Right==0){return false;}
        var Dividend=Magnitude(Left);
        var Divisor=Magnitude(Right);
        ulong Quotient;
        ulong Remainder;
        if(Dividend<=uint.MaxValue){
            (Quotient,Remainder)=Math.DivRem(Dividend<<32,Divisor);
        }else{
            var (Wide,WideRemainder)=UInt128.DivRem((UInt128)Dividend<<32,Divisor);
            if(Wide>1UL<<63){return false;}
            Quotient=(ulong)Wide;
            Remainder=(ulong)WideRemainder;
        }
        var Rest=Divisor-Remainder;
        if(Remainder>Rest||(Remainder==Rest&&(Quotient&1)!=0)){Quotient++;}
        if((Left^Right)<0){
            if(Quotient>1UL<<63){return false;}
            Result=unchecked(-(long)Quotient);
            return true;
        }
        if(Quotient>long.MaxValue){return false;}
        Result=(long)Quotient;
        return true;
    }

    private static ulong Magnitude(long Value){
        if(Value<0){return unchecked((ulong)-Value);}
        return (ulong)Value;
    }
}

/// <summary>小数部64ビットを持つ128ビットの符号付き固定小数点形式。</summary>
public readonly record struct Q64_64(ulong Low,long High):IFixedCoordinateFormat<Q64_64> {
    public ulong Low { get; }=Low;
    public long High { get; }=High;
    public static int WordCount=>2;
    public static int FractionalBits=>64;
    public static Q64_64 FromWords(ReadOnlySpan<ulong> Words)=>new(Words[0],unchecked((long)Words[1]));
    public void CopyWords(Span<ulong> Words){
        Words[0]=this.Low;
        Words[1]=unchecked((ulong)this.High);
    }
}

/// <summary>小数部96ビットを持つ192ビットの符号付き固定小数点形式。</summary>
public readonly record struct Q96_96(ulong Low,ulong Middle,long High):IFixedCoordinateFormat<Q96_96> {
    public ulong Low { get; }=Low;
    public ulong Middle { get; }=Middle;
    public long High { get; }=High;
    public static int WordCount=>3;
    public static int FractionalBits=>96;
    public static Q96_96 FromWords(ReadOnlySpan<ulong> Words)=>new(Words[0],Words[1],unchecked((long)Words[2]));
    public void CopyWords(Span<ulong> Words){
        Words[0]=this.Low;
        Words[1]=this.Middle;
        Words[2]=unchecked((ulong)this.High);
    }
}
