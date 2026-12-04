using System.Numerics;
namespace AIGameEngine.Engine.Core.Audio;
public readonly record struct AudioSpatialParameters{
    public AudioSpatialParameters(float MinimumDistance,float MaximumDistance){
        if(!float.IsFinite(MinimumDistance)||MinimumDistance<0f){
            throw new ArgumentOutOfRangeException(nameof(MinimumDistance));
        }
        if(!float.IsFinite(MaximumDistance)||MaximumDistance<=MinimumDistance){
            throw new ArgumentOutOfRangeException(nameof(MaximumDistance));
        }
        this.MinimumDistance=MinimumDistance;
        this.MaximumDistance=MaximumDistance;
    }
    public float MinimumDistance{get;}
    public float MaximumDistance{get;}
    public static AudioSpatialParameters Default=>new(1f,100f);
}
public readonly record struct AudioSpatialMix(float Attenuation,float Pan,float Distance);
/// <summary>
/// リスナー基準のローカル座標に変換済みのfloat位置を、移植可能なステレオミックスパラメーターへ変換する。
/// 惑星／フレームの合成は上流で固定小数点のまま行う。この境界では絶対座標系のfloatワールド座標を受け取らず、生成もしない。
/// </summary>
public static class AudioSpatializer{
    public static bool TryCalculate(Vector3 ListenerLocalPosition,
        in AudioSpatialParameters Parameters,out AudioSpatialMix Mix){
        if(!float.IsFinite(ListenerLocalPosition.X)||!float.IsFinite(ListenerLocalPosition.Y)
            ||!float.IsFinite(ListenerLocalPosition.Z)
            ||Parameters.MaximumDistance<=Parameters.MinimumDistance
            ||Parameters.MinimumDistance<0f
            ||!float.IsFinite(Parameters.MinimumDistance)
            ||!float.IsFinite(Parameters.MaximumDistance)){
            Mix=default;
            return false;
        }
        float DistanceSquared=Vector3.Dot(ListenerLocalPosition,ListenerLocalPosition);
        if(!float.IsFinite(DistanceSquared)){
            Mix=default;
            return false;
        }
        float Distance=MathF.Sqrt(DistanceSquared);
        float Attenuation;
        if(Distance<=Parameters.MinimumDistance){
            Attenuation=1f;
        }else if(Distance>=Parameters.MaximumDistance){
            Attenuation=0f;
        }else{
            Attenuation=1f-(Distance-Parameters.MinimumDistance)
                    /(Parameters.MaximumDistance-Parameters.MinimumDistance);
        }
        float HorizontalSquared=ListenerLocalPosition.X*ListenerLocalPosition.X
            +ListenerLocalPosition.Z*ListenerLocalPosition.Z;
        float Pan;
        if(HorizontalSquared<=1e-12f){
            Pan=0f;
        }else{
            Pan=Math.Clamp(ListenerLocalPosition.X/MathF.Sqrt(HorizontalSquared),-1f,1f);
        }
        Mix=new AudioSpatialMix(Attenuation,Pan,Distance);
        return true;
    }
}
