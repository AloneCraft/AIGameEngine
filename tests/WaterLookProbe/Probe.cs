using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Simulation;
using CSharpGameEngine.Runtime.Windows;
namespace WaterLookProbe;
/// <summary>5 秒後から 1 秒かけて、0.6 m 上がる門。環境変数 WATER_PROBE が closed なら、閉じたままにする。</summary>
public struct ProbeGate;
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct ProbeGateMove:ISystem {
    internal static readonly string Mode=Environment.GetEnvironmentVariable("WATER_PROBE")??"";
    public void Update(Entity Entity,in ProbeGate Tag,in Transform Transform,IPhysicsHost Host,ref State State){
        if(Mode=="closed"||State.ExecutionMode!=EngineExecutionMode.Runtime){ return; }
        var Tick=(long)Math.Min(State.FixedTick,1000UL)-300;
        if(Tick is <0 or >60){ return; }
        var Place=Transform.Position with{ U=LogicalScalar.FromRatio(21,10)+LogicalScalar.FromRatio(Tick,100) };
        Host.Physics.Active.Commands.SetKinematicTarget(State.FixedTick,1,0,Entity,Place,LogicalQuaternion.Identity);
    }
}
/// <summary>環境変数 WATER_PROBE が near か far なら、真上から計器だけを写す。far は 2 km 上から、同じ広さを写す。</summary>
[SystemPhase(SystemPhase.Presentation)]
internal struct ProbePanelView:ISystem {
    public void Update(ref Camera Camera,ref Transform Transform){
        var Height=0;
        if(ProbeGateMove.Mode=="near"){ Height=10; }
        if(ProbeGateMove.Mode=="far"){ Height=2000; }
        if(Height==0){ return; }
        Transform.Position=new(200,LogicalScalar.FromInt64(Height),0);
        Transform.Rotation=LogicalQuaternion.FromEulerRuf(new(LogicalScalar.FromSingle(MathF.PI/2f),0,0));
        Camera.FovYRadians=2f*MathF.Atan(4.5f/Height);
        Camera.FarZ=4000f;
    }
}
/// <summary>読めなかった素材を、試験の側へ知らせる。</summary>
internal struct ProbeDiagnostics:ISystem {
    private int Shown;
    public void Update(in Camera Camera,SurfaceTextures Textures){
        for(;this.Shown<Textures.Diagnostics.Count;this.Shown++){ Console.WriteLine("PROBE "+Textures.Diagnostics[this.Shown]); }
    }
}
