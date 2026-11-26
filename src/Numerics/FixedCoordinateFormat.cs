namespace CSharpGameEngine.Numerics;

/// <summary>固定小数点の格納形式。桁は下位から並べた2の補数で受け渡す。</summary>
public interface IFixedCoordinateFormat<T> where T:unmanaged,IFixedCoordinateFormat<T> {
    static abstract int WordCount { get; }
    static abstract int FractionalBits { get; }
    static abstract T FromWords(ReadOnlySpan<ulong> Words);
    void CopyWords(Span<ulong> Words);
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
