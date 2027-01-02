using System.Globalization;
using AIGameEngine.Entities;
using AIGameEngine.Runtime.Lighting;
using AIGameEngine.Runtime.Windows;
namespace SunShadowProbe;
/// <summary>試すカメラの印。</summary>
public struct ProbeCamera{
    /// <summary><c>SUN_SHADOW_VIEW=far</c> のときの、カメラの高さ[m]。</summary>
    public float FarHeight;
    /// <summary>そのとき画面の縦に入る長さ[m]。</summary>
    public float FarSize;
}
/// <summary>影の設定を変えるまでの更新の回数。</summary>
public struct ProbeShadowRuntime:IRuntimeComponent<DirectionalShadowRendering>{
    public int Step;
}
/// <summary><c>SUN_SHADOW_VIEW=far</c> のとき、既定の影の距離より高い所から見下ろす。</summary>
internal struct ProbeCameraSystem:ISystem{
    public void Update(ref Transform Transform,ref Camera Camera,in ProbeCamera Probe){
        if(Environment.GetEnvironmentVariable("SUN_SHADOW_VIEW")!="far"||Camera.OrthographicSize==Probe.FarSize){return;}
        Camera.OrthographicSize=Probe.FarSize;
        if(LogicalScalar.TryFromSingle(Probe.FarHeight,out var Height)){Transform.Position=Logical.Vector3.UnitU*Height;}
    }
}
/// <summary>
/// 影の距離 <c>SUN_SHADOW_DISTANCE</c> と 1 段の細かさ <c>SUN_SHADOW_RESOLUTION</c>、柔らかい影 <c>SUN_SHADOW_SOFT=1</c> を、<c>SUN_SHADOW_AFTER</c> 回の更新の後で使う。無い物は場面の設定のまま。
/// </summary>
internal struct ProbeShadowSystem:ISystem{
    public void Update(ref DirectionalShadowRendering Shadow,ref ProbeShadowRuntime Runtime){
        if(Runtime.Step++<Number("SUN_SHADOW_AFTER",0)){return;}
        Shadow.CascadeDistanceMeters=Number("SUN_SHADOW_DISTANCE",Shadow.CascadeDistanceMeters);
        Shadow.CascadeResolution=(int)Number("SUN_SHADOW_RESOLUTION",Shadow.CascadeResolution);
        Shadow.SoftShadows=Number("SUN_SHADOW_SOFT",0)==1f;
        Shadow.SourceAngularDiameterDegrees=0f;
    }
    private static float Number(string Name,float Otherwise){
        if(float.TryParse(Environment.GetEnvironmentVariable(Name),CultureInfo.InvariantCulture,out var Value)){return Value;}
        return Otherwise;
    }
}
