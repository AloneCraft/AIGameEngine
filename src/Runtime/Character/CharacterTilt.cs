using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Runtime.Character;
/// <summary>
/// ワールドの+Uをキャラクターの「上」へ移す回転。部品がまだ値を持たないとき(すべての成分がゼロ)は、まっすぐ立っているとみなす。
/// まっすぐな間は、どの変換も値を最後の桁まで変えない。
/// </summary>
internal static class CharacterTilt {
    private static readonly LogicalScalar Half=LogicalScalar.FromRatio(1,2);
    /// <summary>これより反対に近い向きへは、外積ではなく、角度の半分から回転を作る。</summary>
    private static readonly LogicalScalar NearlyOpposite=LogicalScalar.FromRatio(-9,10);
    /// <summary>外積の長さの2乗がこれより小さければ、回る軸が決まらない。</summary>
    private static readonly LogicalScalar NoAxis=LogicalScalar.FromRatio(1,1_000_000_000_000);

    internal static LogicalQuaternion Of(in LogicalQuaternion Tilt)=>Tilt==default?LogicalQuaternion.Identity:Tilt;
    internal static Logical.Vector3 ToWorld(in LogicalQuaternion Tilt,in Logical.Vector3 Local)=>Rotate(Of(Tilt),Local);
    internal static Logical.Vector3 ToLocal(in LogicalQuaternion Tilt,in Logical.Vector3 World)=>Rotate(Of(Tilt).Conjugate(),World);
    internal static LogicalQuaternion ToWorld(in LogicalQuaternion Tilt,in LogicalQuaternion Local)=>Multiply(Of(Tilt),Local);
    internal static LogicalQuaternion ToLocal(in LogicalQuaternion Tilt,in LogicalQuaternion World)=>Multiply(Of(Tilt).Conjugate(),World);

    internal static Logical.Vector3 Rotate(in LogicalQuaternion Rotation,in Logical.Vector3 Value)=>Rotation.TryRotate(Value,out var Result)?Result:throw new OverflowException();
    internal static LogicalQuaternion Multiply(in LogicalQuaternion Left,in LogicalQuaternion Right){
        // 正規化し直すと最後の桁が変わるので、回さないときは元の値を返す。
        if(Left==LogicalQuaternion.Identity){return Right;}
        return LogicalQuaternion.TryMultiply(Left,Right,out var Product)&&Product.TryNormalize(out var Result)?Result:throw new OverflowException();
    }

    /// <summary>
    /// 単位ベクトル <paramref name="From"/> を <paramref name="To"/> へ、最短の向きに <paramref name="MaximumRadians"/> まで回す回転。
    /// ちょうど反対なら、<paramref name="From"/> に直角な <paramref name="Axis"/> のまわりに、いつも同じ向きへ回す。
    /// </summary>
    internal static LogicalQuaternion Toward(in Logical.Vector3 From,in Logical.Vector3 To,in Logical.Vector3 Axis,LogicalScalar MaximumRadians,out bool Reached){
        var Cos=Clamp(Logical.Vector3.Dot(From,To));
        Reached=MaximumRadians>=LogicalMath.Pi;
        if(!Reached){
            LogicalMath.TrySinCos(MaximumRadians,out _,out var StepCos);
            Reached=Cos>=StepCos;
        }
        var Cross=new Logical.Vector3(From.U*To.F-From.F*To.U,From.F*To.R-From.R*To.F,From.R*To.U-From.U*To.R);
        if(Reached&&Cos>NearlyOpposite){return Normalize(new(Cross.R,Cross.U,Cross.F,LogicalScalar.One+Cos));}
        var Around=Axis;
        if(Cross.LengthSquared>NoAxis&&Cross.TryNormalize(out var Shortest)){Around=Shortest;}
        LogicalScalar HalfSin,HalfCos;
        if(Reached){
            LogicalScalar.TrySquareRoot((LogicalScalar.One-Cos)*Half,out HalfSin);
            LogicalScalar.TrySquareRoot((LogicalScalar.One+Cos)*Half,out HalfCos);
        }else{
            LogicalMath.TrySinCos(MaximumRadians*Half,out HalfSin,out HalfCos);
        }
        return Normalize(new(Around.R*HalfSin,Around.U*HalfSin,Around.F*HalfSin,HalfCos));
    }

    private static LogicalQuaternion Normalize(in LogicalQuaternion Value)=>Value.TryNormalize(out var Result)?Result:throw new OverflowException();
    private static LogicalScalar Clamp(LogicalScalar Value){
        if(Value>LogicalScalar.One){return LogicalScalar.One;}
        if(Value<-LogicalScalar.One){return -LogicalScalar.One;}
        return Value;
    }
}
