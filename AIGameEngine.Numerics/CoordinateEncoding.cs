using System.Numerics;
using AIGameEngine.Contracts;
namespace AIGameEngine.Numerics;
/// <summary>型が異なる座標を受け渡すための、標準数値形式との変換契約。</summary>
public interface ICoordinateEncoding<T>where T:unmanaged{
    /// <summary>有限値を厳密に符号化する。非有限値なら false を返す。</summary>
    static abstract bool TryEncode(T Value,out byte[]Bytes);
    /// <summary>標準数値形式から最近接偶数丸めで変換する。範囲外なら false を返す。</summary>
    static abstract bool TryDecode(ReadOnlySpan<byte>Bytes,out T Value);
}
/// <summary>単精度と倍精度を共通数値形式へ変換する。</summary>
public readonly struct FloatingCoordinateEncoding<T>:ICoordinateEncoding<T>where T:unmanaged,IFloatingPointIeee754<T>{
    [ExternalNumericAdapter]
    public static bool TryEncode(T Value,out byte[]Bytes){
        RequireSupportedType();
        Bytes=[];
        if(!T.IsFinite(Value)){return false;}
        if(typeof(T)==typeof(float)){
            Bytes=NumericValueCodec.WriteSingle(float.CreateChecked(Value));
        }else{
            Bytes=NumericValueCodec.WriteDouble(double.CreateChecked(Value));
        }
        return true;
    }
    [ExternalNumericAdapter]
    public static bool TryDecode(ReadOnlySpan<byte>Bytes,out T Value){
        RequireSupportedType();
        Value=default;
        if(typeof(T)==typeof(float)){
            if(!NumericValueCodec.TryReadSingle(Bytes,out var Single)){return false;}
            Value=T.CreateChecked(Single);
        }else{
            if(!NumericValueCodec.TryReadDouble(Bytes,out var Double)){return false;}
            Value=T.CreateChecked(Double);
        }
        return true;
    }
    [ExternalNumericAdapter]
    private static void RequireSupportedType(){
        if(typeof(T)!=typeof(float)&&typeof(T)!=typeof(double)){
            throw new NotSupportedException("Choose a coordinate encoding for this scalar type.");
        }
    }
}
/// <summary>ゲームのビルドで選択した固定小数点プロファイルを使う。</summary>
public readonly struct ProfileCoordinateEncoding:ICoordinateEncoding<LogicalScalar>{
    public static bool TryEncode(LogicalScalar Value,out byte[]Bytes){
        if(ProfileScalarMath.IsFinite(Value)){
            Bytes=Value.ToCanonicalBytes();
        }else{
            Bytes=[];
        }
        return Bytes.Length!=0;
    }
    public static bool TryDecode(ReadOnlySpan<byte>Bytes,out LogicalScalar Value)=>LogicalScalar.TryReadCanonical(Bytes,out Value);
}
