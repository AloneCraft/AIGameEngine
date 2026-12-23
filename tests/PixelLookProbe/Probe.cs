using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Windows;
namespace PixelLookProbe;
/// <summary>試すカメラの印。</summary>
public struct ProbeCamera {
    /// <summary><c>scroll</c> で、1 回の更新ごとに右へ動く長さ[m]。</summary>
    public float ScrollStep;
}
/// <summary>
/// 環境変数 <c>PIXEL_PROBE</c> で調べ方を選ぶ。無ければ場面の設定（320×180、4 段階、窓は 1920×1080）のまま。
/// <c>off</c> は粗い描画を使わず 320×180 の窓、<c>letterbox</c> は割り切れない 1366×768 の窓、<c>scroll</c> は 640×360 の窓でカメラをゆっくり右へ動かす。
/// </summary>
internal struct ProbeCameraSystem:ISystem {
    private static readonly string Mode=Environment.GetEnvironmentVariable("PIXEL_PROBE")??string.Empty;
    public void Update(ref Camera Camera,ref Transform Transform,in ProbeCamera Probe){
        if(Mode=="off"){
            Camera.PixelWidth=0;
            Camera.PixelHeight=0;
            Camera.PixelColorLevels=0;
        }
        if(Mode=="scroll"&&LogicalScalar.TryFromSingle(Probe.ScrollStep,out var Step)){ Transform.Position+=Logical.Vector3.UnitR*Step; }
    }
}
/// <summary>窓を作る前に、調べ方に合わせた大きさにする。</summary>
internal struct ProbeWindowSystem:ISystem {
    private static readonly string Mode=Environment.GetEnvironmentVariable("PIXEL_PROBE")??string.Empty;
    public void Update(ref AppHost App){
        if(Mode=="off"){ App.Width=320;App.Height=180; }
        if(Mode=="letterbox"){ App.Width=1366;App.Height=768; }
        if(Mode=="scroll"){ App.Width=640;App.Height=360; }
    }
}
