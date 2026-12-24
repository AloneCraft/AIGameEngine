using System.Numerics;
using CSharpGameEngine.Effects;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
namespace EffectVolumeProbe;
/// <summary>煙を置く場所。</summary>
public struct ProbeOrigin { }
public struct ProbeRuntime:IRuntimeComponent<ProbeOrigin> {
    public bool Done;
}
public struct ShiftRuntime:IRuntimeComponent<Transform> {
    public bool Done;
}
/// <summary>
/// 環境変数 <c>EFFECT_VOLUME</c> の語を、すべて行う。ブラウザーと、書かなかったときは、環境どうしで比べる絵になる。
/// 置く物は <c>smoke</c>（新しい煙）、<c>old</c>（同じ設定の <c>GasVolume</c>）、<c>embers</c>（煙を残す火の粉）、<c>shelf</c>（煙の上の、当たりだけの台）、<c>wind</c>（右へ吹く風）。
/// <c>weak</c> は、火の勢いを 1 割弱める。<c>stop</c> は、決まった刻みで止め、撮る時刻をそろえる。<c>far</c> は、場面の全部を原点から遠くへ移す。
/// <c>EFFECT_VOLUME_CELLS</c> は、箱のいちばん長い辺の目の数。
/// </summary>
internal static class ProbeMode {
    private static readonly string[]Words=(Environment.GetEnvironmentVariable("EFFECT_VOLUME")??"smoke embers stop").Split(' ');
    internal static int Resolution { get; }=int.Parse(Environment.GetEnvironmentVariable("EFFECT_VOLUME_CELLS")??"48",System.Globalization.CultureInfo.InvariantCulture);
    internal static bool Has(string Word)=>Words.Contains(Word);
}
internal struct ProbeShift:ISystem {
    public void Update(ref Transform Transform,ref ShiftRuntime Runtime){
        if(Runtime.Done){ return; }
        Runtime.Done=true;
        if(!ProbeMode.Has("far")){ return; }
        var Distance=LogicalScalar.FromInt64(1_000_000_000_000L);
        Transform.Position+=new Logical.Vector3(Distance,Distance,-Distance);
    }
}
internal struct ProbeStop:ISystem {
    private const ulong Last=90ul;
    public void Update(in Transform Transform,in ProbeOrigin Origin,ref State State){
        if(ProbeMode.Has("stop")&&State.FixedTick>=Last){ State.PauseSimulation(); }
    }
}
[RunsAfter(typeof(ProbeShift))]
internal struct ProbeSetup:ISystem {
    public void Spawn(ref Transform Transform,ref Smoke Smoke){ }
    public void Spawn(ref Transform Transform,ref SmokeSource Source){ }
    public void Spawn(ref Transform Transform,ref GasVolume Gas,ref GasVolumeRuntime Runtime){ }
    public void Spawn(ref Transform Transform,ref GasEmitter Emitter){ }
    public void Spawn(ref Transform Transform,ref WindSource Wind){ }
    public void Spawn(ref Transform Transform,ref Collider Collider){ }
    public void Update(in Transform Transform,in ProbeOrigin Origin,ref ProbeRuntime Runtime,ref State State){
        if(Runtime.Done){ return; }
        Runtime.Done=true;
        static LogicalScalar Of(float Value)=>LogicalScalar.FromSingle(Value);
        static Transform At(in Transform From,float R,float U,float F){
            var Result=From;
            Result.Position+=new Logical.Vector3(Of(R),Of(U),Of(F));
            return Result;
        }
        var World=State.World;
        var Power=1f;
        if(ProbeMode.Has("weak")){ Power=0.9f; }
        var Size=new Vector3(2f,3f,2f);
        const float FireBrightness=3000f;
        var Box=At(in Transform,-0.5f,1.5f,0.5f);
        var Fire=At(in Transform,-0.5f,0.4f,0.5f);
        if(ProbeMode.Has("smoke")){
            var Smoke=new Smoke{ Size=Size,Resolution=ProbeMode.Resolution,FireBrightness=FireBrightness,Embers=0f,EmberBrightness=1000f,Seed=5u };
            if(ProbeMode.Has("embers")){ Smoke.Embers=240f; }
            World.CreateDeferred(Box,Smoke);
            World.CreateDeferred(Fire,new SmokeSource{ Smoke=4f*Power,Heat=6f*Power });
        }
        if(ProbeMode.Has("old")){
            World.CreateDeferred(Box,new GasVolume{ Size=Size,Resolution=ProbeMode.Resolution,FireBrightness=FireBrightness },new GasVolumeRuntime());
            World.CreateDeferred(Fire,new GasEmitter{ Smoke=4f*Power,Heat=6f*Power });
        }
        // 台は当たりだけを持つ。絵にも深度にも出ない。
        if(ProbeMode.Has("shelf")){ World.CreateDeferred(At(in Transform,-0.5f,1.6f,0.5f),new Collider{ HalfExtents=new(Of(0.5f),Of(0.1f),Of(0.5f)) }); }
        if(ProbeMode.Has("wind")){
            var Wind=At(in Transform,0f,1f,0f);
            Wind.Rotation=LogicalQuaternion.FromEulerRuf(new(0,Of(MathF.PI/2f),0));
            World.CreateDeferred(Wind,new WindSource{ Speed=3f,Gust=0f });
        }
    }
}
