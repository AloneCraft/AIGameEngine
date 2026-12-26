using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Lighting;
using CSharpGameEngine.Runtime.Windows;
namespace ToonProbe;
/// <summary>
/// 環境変数 <c>TOON_PROBE</c> で調べ方を選ぶ。無ければ場面の設定（トゥーンの影と輪郭線）のまま。
/// <c>off</c> は、どの表面もトゥーンと輪郭線を使わない。<c>far</c> は、カメラを 2 倍の距離に離す。
/// <c>dark</c> は、太陽を消す。
/// </summary>
internal static class ProbeMode {
    internal static readonly string Name=Environment.GetEnvironmentVariable("TOON_PROBE")??string.Empty;
}
public struct ProbeCamera {
    public bool Placed;
}
public struct ProbeSun {
}
internal struct ProbeSurfaceSystem:ISystem {
    public void Update(ref SurfaceMaterial Material){
        if(ProbeMode.Name=="off"){
            Material.Toon=false;
            Material.OutlineWidth=0f;
        }
    }
}
internal struct ProbeCameraSystem:ISystem {
    public void Update(ref Transform Transform,ref ProbeCamera Probe){
        if(ProbeMode.Name=="far"&&!Probe.Placed){ Transform.Position-=Logical.Vector3.UnitF*LogicalScalar.FromInt64(7); }
        Probe.Placed=true;
    }
}
internal struct ProbeSunSystem:ISystem {
    public void Update(ref DirectionalLight Light,in ProbeSun Probe){
        if(ProbeMode.Name=="dark"){ Light.Illuminance=new(0f); }
    }
}
