using AIGameEngine.Entities;
using AIGameEngine.Runtime.Lighting;
using AIGameEngine.Runtime.Windows;
namespace LightingProbe;
/// <summary>
/// 環境変数 <c>LIGHTING_PROBE</c> で、置く物とカメラの場所を選ぶ。無ければ <c>room-point</c>。
/// <c>room-point</c> と <c>room-sun</c> は、色の壁の部屋。点光源で照らすか、天井を外して平行光で照らす。<c>field-sun</c>、<c>field-near</c>、<c>field-far</c> は同じ床を、平行光、1000 km の点光源、太陽の距離の点光源で照らす。
/// <c>jump-red</c> と <c>jump-blue</c> は、赤い部屋と青い部屋から同じ灰色の部屋へカメラを飛ばす。
/// <c>person-none</c>、<c>person-skin</c>、<c>person-box</c> は、人物なし、骨つきの形、同じ大きさの箱。末尾が <c>-out</c> なら、人物を画面の外に置く。
/// </summary>
internal static class ProbeMode{
    internal static readonly string Name=Environment.GetEnvironmentVariable("LIGHTING_PROBE")??"room-point";
    internal static bool Uses(string Modes)=>Modes.Split(' ').Any(static Mode=>Name.StartsWith(Mode,StringComparison.Ordinal));
}
/// <summary>一部の調べ方だけで使う物と光の印。</summary>
public struct ProbePart{
    /// <summary>使う調べ方の名前の先頭。空白で区切る。</summary>
    public string Modes;
    public bool Placed;
}
public struct ProbeCamera{
    public int Ticks;
}
/// <summary>使わない物を、照明が届かない 100 km 下へ移す。</summary>
internal struct ProbePartSystem:ISystem{
    public void Update(ref Transform Transform,ref ProbePart Part){
        if(!Part.Placed&&!ProbeMode.Uses(Part.Modes)){Transform.Position-=Logical.Vector3.UnitU*LogicalScalar.FromInt64(100_000);}
        Part.Placed=true;
    }
}
internal struct ProbeLightSystem:ISystem{
    public void Update(ref LightVisibility Visibility,in ProbePart Part)=>Visibility.Visible=ProbeMode.Uses(Part.Modes);
}
internal struct ProbeCameraSystem:ISystem{
    /// <summary>飛ぶ前に、間接光が落ち着くまで待つ更新の回数。</summary>
    private const int JumpTick=150;
    public void Update(ref Transform Transform,ref ProbeCamera Probe){
        Probe.Ticks++;
        var R=ProbeMode.Name switch{
            "jump-red"=>Probe.Ticks<JumpTick?20:40,
            "jump-blue"=>Probe.Ticks<JumpTick?60:40,
            "field-sun" or "field-near" or "field-far"=>1000,
            "person-none" or "person-skin" or "person-box"=>80,
            "person-none-out" or "person-skin-out" or "person-box-out"=>83,
            _=>0,
        };
        Transform.Position=new Logical.Vector3(LogicalScalar.FromInt64(R),Transform.Position.U,Transform.Position.F);
    }
}
/// <summary><c>LIGHTING_PROBE_SHARP</c> が <c>1</c> なら、縁ならしを切る。</summary>
internal struct ProbeEdgeSystem:ISystem{
    private static readonly bool Sharp=Environment.GetEnvironmentVariable("LIGHTING_PROBE_SHARP")=="1";
    public void Update(ref PostProcessVolume Volume){
        if(Sharp){Volume.AntiAliasing=AntiAliasingMethod.None;}
    }
}
/// <summary>窓を作る前に、<c>LIGHTING_PROBE_SIZE</c>（<c>幅x高さ</c>）の大きさにする。</summary>
internal struct ProbeWindowSystem:ISystem{
    private static readonly string[]Size=(Environment.GetEnvironmentVariable("LIGHTING_PROBE_SIZE")??string.Empty).Split('x');
    public void Update(ref AppHost App){
        if(Size is [var Width,var Height]){App.Width=int.Parse(Width);App.Height=int.Parse(Height);}
    }
}
