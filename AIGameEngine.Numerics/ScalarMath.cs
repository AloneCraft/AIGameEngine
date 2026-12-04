using System.Numerics;
namespace AIGameEngine.Numerics;
/// <summary>有限の計算結果を返す演算。結果を表現できないときは false を返す。</summary>
public interface IScalarMath<T>where T:unmanaged{
    static abstract T Zero{get;}
    static abstract T One{get;}
    static abstract bool IsFinite(T Value);
    static abstract int Compare(T Left,T Right);
    static abstract bool TryAdd(T Left,T Right,out T Result);
    static abstract bool TrySubtract(T Left,T Right,out T Result);
    static abstract bool TryMultiply(T Left,T Right,out T Result);
    static abstract bool TryDivide(T Left,T Right,out T Result);
    static abstract bool TrySquareRoot(T Value,out T Result);
    /// <summary>ラジアンの正弦と余弦。角度演算を持たない型では false を返す。</summary>
    static virtual bool TrySinCos(T Angle,out T Sin,out T Cos){Sin=default;Cos=default;return false;}
    /// <summary>描画など外部境界で、値を有限な単精度数へ変換する。</summary>
    [AIGameEngine.Contracts.ExternalNumericAdapter]
    static virtual bool TryToSingle(T Value,out float Result){Result=default;return false;}
    /// <summary>IEEE 座標の丸めの評価に使う隣接値の間隔。固定格子の演算では既定値を返す。</summary>
    static virtual T SpacingAt(T Value)=>default;
    /// <summary>有限の保存値を符号付き仮数と 2 の指数に分ける。対応型のみ true。</summary>
    static virtual bool TryReadBinaryParts(T Value,out long Significand,out int Exponent){
        Significand=default;Exponent=default;return false;
    }
    static virtual bool TryCreateFromBinaryParts(long Significand,int Exponent,out T Value){Value=default;return false;}
    /// <summary>固定小数点の保存整数を使う拡張演算に必要な小数部の幅。</summary>
    static virtual int FixedFractionBits=>-1;
    static virtual WideFixedInteger ReadFixedInteger(T Value)=>throw new NotSupportedException();
    static virtual bool TryCreateFixedInteger(WideFixedInteger Integer,out T Value){Value=default;return false;}
}
/// <summary>単精度や倍精度に標準の Generic Math を使う。</summary>
public readonly struct FloatingPointMath<T>:IScalarMath<T>where T:unmanaged,IFloatingPointIeee754<T>{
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
    public static bool TrySinCos(T Angle,out T Sin,out T Cos){
        Sin=default;Cos=default;
        if(!T.IsFinite(Angle)){return false;}
        (Sin,Cos)=T.SinCos(Angle);
        return T.IsFinite(Sin)&&T.IsFinite(Cos);
    }
    [AIGameEngine.Contracts.ExternalNumericAdapter]
    public static bool TryToSingle(T Value,out float Result){
        var Projected=float.CreateTruncating(Value);
        if(float.IsFinite(Projected)){
            Result=Projected;
        }else{
            Result=default;
        }
        return float.IsFinite(Projected);
    }
    public static T SpacingAt(T Value){
        var Magnitude=T.Abs(Value);
        var Next=T.BitIncrement(Magnitude);
        if(T.IsFinite(Next)){
            return Next-Magnitude;
        }else{
            return Magnitude-T.BitDecrement(Magnitude);
        }
    }
    public static bool TryReadBinaryParts(T Value,out long Significand,out int Exponent){
        Significand=default;Exponent=default;
        if(!SupportsBinaryParts()||!T.IsFinite(Value)){return false;}
        if(T.IsZero(Value)){return true;}
        Exponent=T.ILogB(Value)-Value.GetSignificandBitLength()+1;
        Significand=long.CreateChecked(T.ScaleB(Value,-Exponent));
        return true;
    }
    public static bool TryCreateFromBinaryParts(long Significand,int Exponent,out T Value){
        Value=default;
        return SupportsBinaryParts()&&TryFinite(T.ScaleB(T.CreateChecked(Significand),Exponent),out Value);
    }
    [AIGameEngine.Contracts.ExternalNumericAdapter]
    private static bool SupportsBinaryParts()=>typeof(T)==typeof(float)||typeof(T)==typeof(double);
    private static bool TryFinite(T Value,out T Result){
        var Finite=T.IsFinite(Value);
        if(Finite){
            Result=Value;
        }else{
            Result=default;
        }
        return Finite;
    }
}
/// <summary>既存のビルドプロファイルを、共通の演算契約で使うためのアダプター。</summary>
public readonly struct ProfileScalarMath:IScalarMath<LogicalScalar>{
    /// <summary>現在のビルドで論理座標と Q96.96 の格納ビットが一致する。</summary>
#if CGE_FIXED_192
    public static bool UsesQ96_96=>LogicalScalar.FractionalBits==96;
#else
    public static bool UsesQ96_96=>false;
#endif
    /// <summary><see cref="UsesQ96_96"/> が true のとき、格納ビットを Q96.96 型へ移す。</summary>
    public static FixedScalar<Q96_96>ToQ96_96(LogicalScalar Value){
#if CGE_FIXED_192
        if(UsesQ96_96){return new(new(Value.Raw.Low,Value.Raw.Middle,Value.Raw.High));}
#endif
        throw new InvalidOperationException("The active logical profile is not Q96.96.");
    }
    /// <summary><see cref="UsesQ96_96"/> が true のとき、格納ビットを論理座標型へ戻す。</summary>
    public static LogicalScalar FromQ96_96(FixedScalar<Q96_96>Value){
#if CGE_FIXED_192
        if(UsesQ96_96){return LogicalScalar.FromRaw(new(Value.Raw.Low,Value.Raw.Middle,Value.Raw.High));}
#endif
        throw new InvalidOperationException("The active logical profile is not Q96.96.");
    }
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
    public static bool TrySinCos(LogicalScalar Angle,out LogicalScalar Sin,out LogicalScalar Cos)=>
        LogicalMath.TrySinCos(Angle,out Sin,out Cos);
    [AIGameEngine.Contracts.ExternalNumericAdapter]
    public static bool TryToSingle(LogicalScalar Value,out float Result)=>Value.TryToSingle(out Result);
#if CGE_NUMERIC_FLOAT || CGE_NUMERIC_DOUBLE
    public static LogicalScalar SpacingAt(LogicalScalar Value)=>FloatingPointMath<LogicalScalar>.SpacingAt(Value);
    public static bool TryReadBinaryParts(LogicalScalar Value,out long Significand,out int Exponent)=>
        FloatingPointMath<LogicalScalar>.TryReadBinaryParts(Value,out Significand,out Exponent);
    public static bool TryCreateFromBinaryParts(long Significand,int Exponent,out LogicalScalar Value)=>
        FloatingPointMath<LogicalScalar>.TryCreateFromBinaryParts(Significand,Exponent,out Value);
#else
    public static int FixedFractionBits=>LogicalScalar.FractionalBits;
    public static WideFixedInteger ReadFixedInteger(LogicalScalar Value){
        Span<byte>Bytes=stackalloc byte[LogicalScalar.SerializedSize];
        Value.WriteLittleEndian(Bytes);
        return WideFixedInteger.ReadLittleEndian(Bytes);
    }
    public static bool TryCreateFixedInteger(WideFixedInteger Integer,out LogicalScalar Value){
        Value=default;
        Span<byte>Bytes=stackalloc byte[LogicalScalar.SerializedSize];
        return Integer.TryWriteLittleEndian(Bytes)&&LogicalScalar.TryReadLittleEndian(Bytes,out Value);
    }
#endif
}
