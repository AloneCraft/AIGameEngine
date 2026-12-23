using System.Globalization;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Input;
using CSharpGameEngine.Runtime.Windows;
namespace CameraProbe;
/// <summary>試すカメラの印。</summary>
public struct ProbeCamera {
    /// <summary>この回数だけ更新した後で、カメラの値を変える。</summary>
    public int ChangeAfter;
}
/// <summary>壁に付ける箱の印。</summary>
public struct ProbeContact {
    /// <summary>奥へ動かすと壁に付く長さ[m]。</summary>
    public float Forward;
}
/// <summary>画面を指す位置。</summary>
[InputActions]
public partial struct ProbeInput {
    [Pointer]
    public Pointer Cursor;
}
/// <summary>更新した回数。</summary>
public struct ProbeCameraRuntime:IRuntimeComponent<ProbeCamera> {
    public int Step;
}
/// <summary>
/// 環境変数 <c>CAMERA_PROBE</c> で投影を選ぶ。無ければ場面の設定（正投影）のまま。<c>perspective</c> は透視、<c>invalid</c> は途中で縦の長さを 0 にする。<c>contact</c> は箱を壁に付け、遮蔽を最も強くする。
/// <c>telephoto</c> は、それを狭い画角の透視で写す。
/// ポインターが指した位置を毎回書き出す。
/// </summary>
internal struct ProbeCameraSystem:ISystem {
    private static readonly string Mode=Environment.GetEnvironmentVariable("CAMERA_PROBE")??string.Empty;
    public void Update(ref Camera Camera,in ProbeCamera Probe,ref ProbeCameraRuntime Runtime,Picking Picking,in ProbeInput Input){
        if(Mode=="perspective"){ Camera.Projection=CameraProjection.Perspective; }
        if(Mode=="invalid"&&Runtime.Step==Probe.ChangeAfter){ Camera.OrthographicSize=0f; }
        Runtime.Step++;
        if(Input.Cursor.Inside&&Picking.TryPick(Input.Cursor,out var Hit)){
            Console.WriteLine($"PROBE pick {Runtime.Step} {Text(Hit.Point.R)} {Text(Hit.Point.U)} {Text(Hit.Point.F)}");
        }
    }
    private static string Text(LogicalScalar Value){
        if(!Value.TryToSingle(out var Single)){ return "NaN"; }
        return Single.ToString("F3",CultureInfo.InvariantCulture);
    }
}
/// <summary><c>contact</c> と <c>telephoto</c> のとき、最初に一度だけ箱を壁に付ける。物が触れる所の暗がりを調べるため。</summary>
internal struct ProbeContactSystem:ISystem {
    internal static readonly bool Active=Environment.GetEnvironmentVariable("CAMERA_PROBE") is "contact" or "telephoto";
    public void Update(ref Transform Transform,ref ProbeContact Contact){
        if(Contact.Forward==0f||!Active){ return; }
        if(LogicalScalar.TryFromSingle(Contact.Forward,out var Forward)){ Transform.Position+=Logical.Vector3.UnitF*Forward; }
        Contact.Forward=0f;
    }
}
/// <summary><c>contact</c> と <c>telephoto</c> のとき、暗がりの差を読み取りやすくする。</summary>
internal struct ProbeOcclusionSystem:ISystem {
    public void Update(ref PostProcessVolume Volume){
        if(ProbeContactSystem.Active){ Volume.AmbientOcclusionIntensity=1f; }
    }
}
/// <summary>
/// <c>CAMERA_PROBE=telephoto</c> のとき、壁の面で縦 11.25 m が入る狭い画角の透視にする。
/// 壁の上では正投影と同じ絵になる。正投影とは別の計算で同じ絵を作れるので、答え合わせに使う。
/// </summary>
internal struct ProbeTelephotoSystem:ISystem {
    private const float WallMeters=79.5f;
    public void Update(ref Camera Camera,in ProbeCamera Probe){
        if(Environment.GetEnvironmentVariable("CAMERA_PROBE")!="telephoto"){ return; }
        Camera.Projection=CameraProjection.Perspective;
        Camera.FovYRadians=2f*MathF.Atan(Camera.OrthographicSize*.5f/WallMeters);
    }
}
/// <summary>使えないと報告された項目名を書き出す。</summary>
internal struct ProbeReportSystem:ISystem {
    public void Update(in LevelRuntime Level){
        if(Level.InvalidCameraProperty is { }Name){ Console.WriteLine("PROBE invalid "+Name); }
    }
}
