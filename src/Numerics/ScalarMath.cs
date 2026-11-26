using System.Numerics;

namespace CSharpGameEngine.Numerics;

/// <summary>有限の計算結果を返す演算。結果を表現できないときは false を返す。</summary>
public interface IScalarMath<T> where T:unmanaged {
    static abstract T Zero { get; }
    static abstract T One { get; }
    static abstract bool IsFinite(T Value);
    static abstract int Compare(T Left,T Right);
    static abstract bool TryAdd(T Left,T Right,out T Result);
    static abstract bool TrySubtract(T Left,T Right,out T Result);
    static abstract bool TryMultiply(T Left,T Right,out T Result);
    static abstract bool TryDivide(T Left,T Right,out T Result);
    static abstract bool TrySquareRoot(T Value,out T Result);
    /// <summary>IEEE 座標の丸めの評価に使う隣接値の間隔。固定格子の演算では既定値を返す。</summary>
    static virtual T SpacingAt(T Value)=>default;
    /// <summary>固定小数点の保存整数を使う拡張演算に必要な小数部の幅。</summary>
    static virtual int FixedFractionBits=>-1;
    static virtual WideFixedInteger ReadFixedInteger(T Value)=>throw new NotSupportedException();
    static virtual bool TryCreateFixedInteger(WideFixedInteger Integer,out T Value){Value=default;return false;}
}

/// <summary>単精度や倍精度に標準の Generic Math を使う。</summary>
public readonly struct FloatingPointMath<T>:IScalarMath<T> where T:unmanaged,IFloatingPointIeee754<T> {
    public static T Zero=>T.Zero;
    public static T One=>T.One;
    public static bool IsFinite(T Value)=>T.IsFinite(Value);
    public static int Compare(T Left,T Right)=>Left.CompareTo(Right);
    public static bool TryAdd(T Left,T Right,out T Result)=>TryFinite(Left+Right,out Result);
    public static bool TrySubtract(T Left,T Right,out T Result)=>TryFinite(Left-Right,out Result);
    public static bool TryMultiply(T Left,T Right,out T Result)=>TryFinite(Left*Right,out Result);
    public static bool TryDivide(T Left,T Right,out T Result){
        if(!T.IsFinite(Right)){
            Result=default;
            return false;
        }
        return TryFinite(Left/Right,out Result);
    }

    public static bool TrySquareRoot(T Value,out T Result)=>TryFinite(T.Sqrt(Value),out Result);

    public static T SpacingAt(T Value){
        var Magnitude=T.Abs(Value);
        var Next=T.BitIncrement(Magnitude);
        return T.IsFinite(Next)?Next-Magnitude:Magnitude-T.BitDecrement(Magnitude);
    }

    private static bool TryFinite(T Value,out T Result){
        var Finite=T.IsFinite(Value);
        Result=Finite?Value:default;
        return Finite;
    }
}

/// <summary>既存のビルドプロファイルを、共通の演算契約で使うためのアダプター。</summary>
public readonly struct ProfileScalarMath:IScalarMath<LogicalScalar> {
    public static LogicalScalar Zero=>LogicalScalar.Zero;
    public static LogicalScalar One=>LogicalScalar.One;
    public static bool IsFinite(LogicalScalar Value){
#if CGE_NUMERIC_FLOAT || CGE_NUMERIC_DOUBLE
        return LogicalScalar.IsFinite(Value);
#else
        return true;
#endif
    }
    public static int Compare(LogicalScalar Left,LogicalScalar Right)=>Left.CompareTo(Right);
    public static bool TryAdd(LogicalScalar Left,LogicalScalar Right,out LogicalScalar Result)=>LogicalScalar.TryAdd(Left,Right,out Result);
    public static bool TrySubtract(LogicalScalar Left,LogicalScalar Right,out LogicalScalar Result)=>LogicalScalar.TrySubtract(Left,Right,out Result);
    public static bool TryMultiply(LogicalScalar Left,LogicalScalar Right,out LogicalScalar Result)=>LogicalScalar.TryMultiply(Left,Right,out Result);
    public static bool TryDivide(LogicalScalar Left,LogicalScalar Right,out LogicalScalar Result)=>LogicalScalar.TryDivide(Left,Right,out Result);
    public static bool TrySquareRoot(LogicalScalar Value,out LogicalScalar Result)=>LogicalScalar.TrySquareRoot(Value,out Result);
#if CGE_NUMERIC_FLOAT || CGE_NUMERIC_DOUBLE
    public static LogicalScalar SpacingAt(LogicalScalar Value)=>FloatingPointMath<LogicalScalar>.SpacingAt(Value);
#else
    public static int FixedFractionBits=>LogicalScalar.FractionalBits;
    public static WideFixedInteger ReadFixedInteger(LogicalScalar Value){
        Span<byte> Bytes=stackalloc byte[LogicalScalar.SerializedSize];
        Value.WriteLittleEndian(Bytes);
        return WideFixedInteger.ReadLittleEndian(Bytes);
    }
    public static bool TryCreateFixedInteger(WideFixedInteger Integer,out LogicalScalar Value){
        Value=default;
        Span<byte> Bytes=stackalloc byte[LogicalScalar.SerializedSize];
        return Integer.TryWriteLittleEndian(Bytes)&&LogicalScalar.TryReadLittleEndian(Bytes,out Value);
    }
#endif
}
