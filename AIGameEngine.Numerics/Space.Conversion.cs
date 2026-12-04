namespace AIGameEngine.Numerics;
public enum CoordinateConversionStatus{
    Exact,
    Rounded,
    OutOfRange,
    NonFinite,
}
public static partial class Space<T>where T:unmanaged{
    /// <summary>長さや半径など、単一の数値を共通形式で変換し、丸めや失敗を報告する。</summary>
    public static CoordinateConversionStatus ConvertScalar<TDestination,TSourceEncoding,TDestinationEncoding>(
        T Source,out TDestination Result)
        where TDestination:unmanaged
        where TSourceEncoding:struct,ICoordinateEncoding<T>
        where TDestinationEncoding:struct,ICoordinateEncoding<TDestination>{
        var Converter=new Conversion<TDestination,TSourceEncoding,TDestinationEncoding>();
        var Converted=Converter.Scalar(Source);
        return Converter.Complete(Converted,out Result);
    }
    /// <summary>論理位置の成分を変換し、丸めや失敗を報告する。失敗時の結果は default。</summary>
    public static CoordinateConversionStatus ConvertPosition<TDestination,TSourceEncoding,TDestinationEncoding>(
        Position Source,out Space<TDestination>.Position Result)
        where TDestination:unmanaged
        where TSourceEncoding:struct,ICoordinateEncoding<T>
        where TDestinationEncoding:struct,ICoordinateEncoding<TDestination>{
        var Converter=new Conversion<TDestination,TSourceEncoding,TDestinationEncoding>();
        var Converted=Converter.Convert(Source);
        return Converter.Complete(Converted,out Result);
    }
    /// <summary>論理ベクトルの成分を変換する。失敗時の結果は default。</summary>
    public static CoordinateConversionStatus ConvertVector<TDestination,TSourceEncoding,TDestinationEncoding>(
        Vector3 Source,out Space<TDestination>.Vector3 Result)
        where TDestination:unmanaged
        where TSourceEncoding:struct,ICoordinateEncoding<T>
        where TDestinationEncoding:struct,ICoordinateEncoding<TDestination>{
        var Converter=new Conversion<TDestination,TSourceEncoding,TDestinationEncoding>();
        var Converted=Converter.Convert(Source);
        return Converter.Complete(Converted,out Result);
    }
    /// <summary>四元数の各成分を変換する。長さと符号は各成分の丸めに従う。</summary>
    public static CoordinateConversionStatus ConvertRotation<TDestination,TSourceEncoding,TDestinationEncoding>(
        Rotation Source,out Space<TDestination>.Rotation Result)
        where TDestination:unmanaged
        where TSourceEncoding:struct,ICoordinateEncoding<T>
        where TDestinationEncoding:struct,ICoordinateEncoding<TDestination>{
        var Converter=new Conversion<TDestination,TSourceEncoding,TDestinationEncoding>();
        var Converted=Converter.Convert(Source);
        return Converter.Complete(Converted,out Result);
    }
    /// <summary>各軸の符号付きスケールを変換する。</summary>
    public static CoordinateConversionStatus ConvertScale<TDestination,TSourceEncoding,TDestinationEncoding>(
        Scale Source,out Space<TDestination>.Scale Result)
        where TDestination:unmanaged
        where TSourceEncoding:struct,ICoordinateEncoding<T>
        where TDestinationEncoding:struct,ICoordinateEncoding<TDestination>{
        var Converter=new Conversion<TDestination,TSourceEncoding,TDestinationEncoding>();
        var Converted=Converter.Convert(Source);
        return Converter.Complete(Converted,out Result);
    }
    /// <summary>位置・回転・スケールをまとめて変換する。いずれかの成分が範囲外または非有限なら結果は default。</summary>
    public static CoordinateConversionStatus ConvertTransform<TDestination,TSourceEncoding,TDestinationEncoding>(
        Transform Source,out Space<TDestination>.Transform Result)
        where TDestination:unmanaged
        where TSourceEncoding:struct,ICoordinateEncoding<T>
        where TDestinationEncoding:struct,ICoordinateEncoding<TDestination>{
        var Converter=new Conversion<TDestination,TSourceEncoding,TDestinationEncoding>();
        var Converted=Converter.Convert(Source);
        return Converter.Complete(Converted,out Result);
    }
    /// <summary>原点と方向の成分を変換する。方向ベクトルの長さは各成分の丸めに従う。</summary>
    public static CoordinateConversionStatus ConvertRay<TDestination,TSourceEncoding,TDestinationEncoding>(
        Ray Source,out Space<TDestination>.Ray Result)
        where TDestination:unmanaged
        where TSourceEncoding:struct,ICoordinateEncoding<T>
        where TDestinationEncoding:struct,ICoordinateEncoding<TDestination>{
        var Converter=new Conversion<TDestination,TSourceEncoding,TDestinationEncoding>();
        var Converted=Converter.Convert(Source);
        return Converter.Complete(Converted,out Result);
    }
    /// <summary>最小点と最大点をそれぞれ最近接偶数丸めで変換する。外側への拡張は行わない。</summary>
    public static CoordinateConversionStatus ConvertAabb<TDestination,TSourceEncoding,TDestinationEncoding>(
        Aabb Source,out Space<TDestination>.Aabb Result)
        where TDestination:unmanaged
        where TSourceEncoding:struct,ICoordinateEncoding<T>
        where TDestinationEncoding:struct,ICoordinateEncoding<TDestination>{
        var Converter=new Conversion<TDestination,TSourceEncoding,TDestinationEncoding>();
        var Converted=Converter.Convert(Source);
        return Converter.Complete(Converted,out Result);
    }
    // 同じ座標規約内の数値表現だけを変換する。回転や Ray の方向の正規化は行わない。
    private struct Conversion<TDestination,TSourceEncoding,TDestinationEncoding>
        where TDestination:unmanaged
        where TSourceEncoding:struct,ICoordinateEncoding<T>
        where TDestinationEncoding:struct,ICoordinateEncoding<TDestination>{
        private CoordinateConversionStatus Status;
        internal Space<TDestination>.Position Convert(Position Value)=>new(Scalar(Value.R),Scalar(Value.U),Scalar(Value.F));
        internal Space<TDestination>.Vector3 Convert(Vector3 Value)=>new(Scalar(Value.R),Scalar(Value.U),Scalar(Value.F));
        internal Space<TDestination>.Rotation Convert(Rotation Value)=>new(Scalar(Value.R),Scalar(Value.U),Scalar(Value.F),Scalar(Value.W));
        internal Space<TDestination>.Scale Convert(Scale Value)=>new(Scalar(Value.R),Scalar(Value.U),Scalar(Value.F));
        internal Space<TDestination>.Transform Convert(Transform Value)=>new(Convert(Value.Position),Convert(Value.Rotation),Convert(Value.Scale));
        internal Space<TDestination>.Ray Convert(Ray Value)=>new(Convert(Value.Origin),Convert(Value.Direction));
        internal Space<TDestination>.Aabb Convert(Aabb Value)=>new(Convert(Value.Min),Convert(Value.Max));
        internal readonly CoordinateConversionStatus Complete<TShape>(TShape Converted,out TShape Result)where TShape:unmanaged{
            if(Status is CoordinateConversionStatus.Exact or CoordinateConversionStatus.Rounded){
                Result=Converted;
            }else{
                Result=default;
            }
            return Status;
        }
        internal TDestination Scalar(T Value){
            if(Status==CoordinateConversionStatus.NonFinite){return default;}
            // 元の値に非有限成分があれば、他の成分の範囲超過より優先して報告する。
            if(!TSourceEncoding.TryEncode(Value,out var Bytes)){
                Status=CoordinateConversionStatus.NonFinite;
                return default;
            }
            if(Status==CoordinateConversionStatus.OutOfRange){return default;}
            if(!TDestinationEncoding.TryDecode(Bytes,out var Converted)){
                Status=CoordinateConversionStatus.OutOfRange;
                return default;
            }
            if(Status==CoordinateConversionStatus.Exact
                &&(!TDestinationEncoding.TryEncode(Converted,out var DestinationBytes)||!Bytes.AsSpan().SequenceEqual(DestinationBytes))){
                Status=CoordinateConversionStatus.Rounded;
            }
            return Converted;
        }
    }
}
