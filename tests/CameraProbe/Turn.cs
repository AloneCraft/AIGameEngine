using CSharpGameEngine.Entities;
namespace CameraProbe;
/// <summary>
/// 環境変数 <c>CAMERA_TURN</c> でカメラを回す。無ければ何もしない。
/// <c>away</c> は 30 度右を向いたままにする。<c>back</c> は途中で回転を 0 に戻す。<c>slight</c> は 0.18 度だけ右を向く。
/// </summary>
internal struct ProbeTurnSystem:ISystem {
    /// <summary>この回数だけ更新した後で、回転を 0 に戻す。</summary>
    private const int BackAfter=10;
    private static readonly string Mode=Environment.GetEnvironmentVariable("CAMERA_TURN")??string.Empty;
    public void Update(ref Transform Transform,in ProbeCamera Probe,in ProbeCameraRuntime Runtime){
        if(Mode==string.Empty){ return; }
        LogicalScalar Turns=default;
        if(Mode=="away"||Mode=="back"&&Runtime.Step<BackAfter){ Turns=LogicalScalar.One/12; }
        if(Mode=="slight"){ Turns=LogicalScalar.One/2000; }
        Transform.Rotation=LogicalQuaternion.FromEulerRuf(Logical.Vector3.UnitU*Turns);
    }
}
