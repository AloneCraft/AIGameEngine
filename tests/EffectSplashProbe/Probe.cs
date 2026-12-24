using System.Numerics;
using CSharpGameEngine.Effects;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
namespace EffectSplashProbe;
/// <summary>水を置く場所。</summary>
public struct ProbeOrigin { }
public struct ProbeRuntime:IRuntimeComponent<ProbeOrigin> {
    public bool Done;
}
public struct ShiftRuntime:IRuntimeComponent<Transform> {
    public bool Done;
}
/// <summary>
/// 環境変数 <c>EFFECT_SPLASH</c> の語を、すべて行う。ブラウザーと、書かなかったときは、環境どうしで比べる絵になる。
/// 置く物は <c>pool</c>（器に入れた水）と <c>pour</c>（器へ注ぐ水）。器は当たりだけを持ち、絵にも深度にも出ない。
/// <c>stop</c> は、決まった刻みで止め、撮る時刻をそろえる。<c>far</c> は、場面の全部を原点から遠くへ移す。
/// </summary>
internal static class ProbeMode {
    private static readonly string[]Words=(Environment.GetEnvironmentVariable("EFFECT_SPLASH")??"pool pour stop").Split(' ');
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
    private const ulong Last=60ul;
    public void Update(in Transform Transform,in ProbeOrigin Origin,ref State State){
        if(ProbeMode.Has("stop")&&State.FixedTick>=Last){ State.PauseSimulation(); }
    }
}
[RunsAfter(typeof(ProbeShift))]
internal struct ProbeSetup:ISystem {
    public void Spawn(ref Transform Transform,ref Liquid Liquid){ }
    public void Spawn(ref Transform Transform,ref LiquidSource Source){ }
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
        var (HasPool,HasPour)=(ProbeMode.Has("pool"),ProbeMode.Has("pour"));
        if(!HasPool&&!HasPour){ return; }
        // 内側が 1.2 m × 0.8 m の器に、深さ 0.3 m の水を入れる。
        var Liquid=new Liquid{ Size=new(1.6f,1.2f,1.2f),Resolution=32,DropSize=0.025f,Pouring=0f,Color=new(0.02f,0.15f,0.6f),Murk=6f,Seed=9u };
        if(HasPool){
            Liquid.Filling=18_432;
            Liquid.FillAt=new(0f,-0.5f,0f);
            Liquid.FillSize=new(1.2f,0.8f);
        }
        if(HasPour){
            Liquid.Pouring=3000f;
            World.CreateDeferred(At(in Transform,-0.2f,1.05f,0f),new LiquidSource());
        }
        World.CreateDeferred(At(in Transform,0f,0.6f,0f),Liquid);
        const float Half=0.1f;
        void Wall(in Transform From,float R,float F,float HalfR,float HalfF)=>World.CreateDeferred(At(in From,R,0.5f,F),new Collider{ HalfExtents=new(Of(HalfR),Of(0.5f),Of(HalfF)) });
        Wall(in Transform,0.6f+Half,0f,Half,0.6f);
        Wall(in Transform,-0.6f-Half,0f,Half,0.6f);
        Wall(in Transform,0f,0.4f+Half,0.8f,Half);
        Wall(in Transform,0f,-0.4f-Half,0.8f,Half);
        World.CreateDeferred(At(in Transform,0f,0.05f,0f),new Collider{ HalfExtents=new(Of(0.8f),Of(0.05f),Of(0.6f)) });
    }
}
