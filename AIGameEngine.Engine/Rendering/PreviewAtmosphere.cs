using System.Numerics;
namespace AIGameEngine.Engine.Rendering;
/// <summary>シーン編集と軽量描画向けの、レイリー散乱による背景と環境光色の近似。</summary>
public static class PreviewAtmosphere{
    public static Vector3 SkyTint(Vector3 Rayleigh){
        Rayleigh=new(NonNegative(Rayleigh.X,float.MaxValue),NonNegative(Rayleigh.Y,float.MaxValue),NonNegative(Rayleigh.Z,float.MaxValue));
        var Peak=MathF.Max(Rayleigh.X,MathF.Max(Rayleigh.Y,Rayleigh.Z));
        if(Peak>0){
            return Vector3.Lerp(Vector3.One,Rayleigh/Peak,.7f);
        }else{
            return Vector3.One;
        }
    }
    public static Vector3 Radiance(Vector3 Rayleigh,float ScatteringScale,float ScaleHeightKm)=>
        new Vector3(MathF.Pow(NonNegative(Rayleigh.X,4),2f/3),
            MathF.Pow(NonNegative(Rayleigh.Y,4),2f/3),
            MathF.Pow(NonNegative(Rayleigh.Z,4),2f/3))*
        (NonNegative(ScatteringScale,1)*NonNegative(ScaleHeightKm,100));
    private static float NonNegative(float Value,float Maximum){
        if(float.IsFinite(Value)){
            return Math.Clamp(Value,0,Maximum);
        }else{
            return 0;
        }
    }
}
