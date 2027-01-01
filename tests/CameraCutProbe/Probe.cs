using System.Globalization;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
namespace CameraCutProbe;
/// <summary>床の上 2 m から、水平に前を見るカメラ。環境変数 <c>CUT_PROBE_TICK</c> の回の更新で、向きを変えずに 60 m 上へ飛ぶ。無ければ動かない。</summary>
public struct ProbeCamera{
    public int Ticks;
}
internal struct ProbeCameraSystem:ISystem{
    private static readonly int JumpTick=Read();
    private static int Read(){
        if(int.TryParse(Environment.GetEnvironmentVariable("CUT_PROBE_TICK"),NumberStyles.None,CultureInfo.InvariantCulture,out var Tick)){return Tick;}
        return -1;
    }
    public void Update(ref Transform Transform,ref ProbeCamera Probe){
        Probe.Ticks++;
        if(Probe.Ticks==JumpTick){Transform.Position+=Logical.Vector3.UnitU*LogicalScalar.FromInt64(60);}
    }
}
