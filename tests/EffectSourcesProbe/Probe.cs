using CSharpGameEngine.Effects;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
namespace EffectSourcesProbe;
/// <summary>効果を置く場所。</summary>
public struct ProbeOrigin { }
public struct ProbeRuntime:IRuntimeComponent<ProbeOrigin> {
    public bool Done;
}
public struct TurnRuntime:IRuntimeComponent<Camera> {
    public bool IsSet;
    public bool Away;
}
public struct ShiftRuntime:IRuntimeComponent<Transform> {
    public bool Done;
}
/// <summary>
/// 環境変数 <c>EFFECT_SOURCES</c> の語を、すべて行う。ブラウザーと、書かなかったときは、環境どうしで比べる絵になる。
/// 置く物は <c>chips</c>（破片）、<c>shelf</c>（破片の下の、当たりだけの台）、<c>rail</c>（帯）、<c>block</c>（粒の立方体）、<c>box</c>（同じ場所の普通の立方体）、
/// <c>pollen</c>（球から出る光）、<c>wind</c>（右へ吹く風）、<c>spray</c>（しぶき）、<c>stream</c>（段のある流れ）。
/// <c>aside</c> は、カメラを少し右へ向ける。<c>away</c> は、終わりの少し前まで後ろへ向ける。回転なしへ戻したカメラは前の向きのまま描かれるので、<c>aside</c> と一緒に使う。
/// <c>far</c> は、場面の全部を原点から遠くへ移す。
/// </summary>
internal static class ProbeMode {
    private static readonly string[]Words=(Environment.GetEnvironmentVariable("EFFECT_SOURCES")??"chips shelf rail block").Split(' ');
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
internal struct LookAway:ISystem {
    /// <summary>カメラを前へ戻すティック。破片は、もう止まっている。</summary>
    private const ulong Back=200ul;
    private const float Aside=0.05f;
    public void Update(ref Transform Transform,in Camera Camera,ref TurnRuntime Runtime,in State State){
        var Away=ProbeMode.Has("away")&&State.FixedTick<Back;
        if(Runtime.IsSet&&Away==Runtime.Away){ return; }
        (Runtime.IsSet,Runtime.Away)=(true,Away);
        var Turn=0f;
        if(ProbeMode.Has("aside")){ Turn=Aside; }
        if(Away){ Turn=MathF.PI; }
        Transform.Rotation=LogicalQuaternion.FromEulerRuf(new(0,LogicalScalar.FromSingle(Turn),0));
    }
}
/// <summary>段のある流れ。原点の 2 m 左から右へ流れ、1 m 左の所で 2 m 落ちる。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
[RunsAfter(typeof(EffectSceneBegin))]
[RunsBefore(typeof(EffectSceneReady))]
internal struct Stream:ISystem {
    private const int Side=17;
    private const float Cell=0.125f;
    public void Update(in Transform Transform,in ProbeOrigin Origin,EffectServer Effects){
        if(!ProbeMode.Has("stream")){ return; }
        var (Surface,Depth,SpeedR,Still)=(new float[Side*Side],new float[Side*Side],new float[Side*Side],new float[Side*Side]);
        for(var Index=0;Index<Side*Side;Index++){
            (Surface[Index],Depth[Index],SpeedR[Index])=(0f,0.2f,0.5f);
            if(Index%Side<=Side/2){ (Surface[Index],SpeedR[Index])=(2f,2f); }
        }
        Effects.Scene.Add(new EffectWater(Transform.Position+new Logical.Vector3(-2,LogicalScalar.FromSingle(0.2f),-1),Cell,Side,Side,Surface,Depth,SpeedR,Still));
    }
}
[RunsAfter(typeof(ProbeShift))]
internal struct ProbeSetup:ISystem {
    public void Spawn(ref Transform Transform,ref Chips Chips){ }
    public void Spawn(ref Transform Transform,ref Rail Rail){ }
    public void Spawn(ref Transform Transform,ref Block Block){ }
    public void Spawn(ref Transform Transform,ref Spray Spray){ }
    public void Spawn(ref Transform Transform,ref WindSource Wind){ }
    public void Spawn(ref Transform Transform,ref Collider Collider){ }
    public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref PrimitiveMaterial Material){ }
    public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref PrimitiveMaterial Material,ref Pollen Pollen){ }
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
        if(ProbeMode.Has("chips")){ World.CreateDeferred(At(in Transform,-1.6f,1.2f,0f),new Chips()); }
        // 台は当たりだけを持つ。絵にも深度にも出ない。
        if(ProbeMode.Has("shelf")){ World.CreateDeferred(At(in Transform,-1.6f,1.1f,0f),new Collider{ HalfExtents=new(Of(1.5f),Of(0.1f),Of(1.5f)) }); }
        if(ProbeMode.Has("rail")){ World.CreateDeferred(At(in Transform,0f,2.6f,0f),new Rail()); }
        var Cube=At(in Transform,0.9f,0.5f,0f);
        if(ProbeMode.Has("block")){ World.CreateDeferred(Cube,new Block()); }
        if(ProbeMode.Has("box")){
            Cube.Scale=new(Of(0.8f),Of(0.8f),Of(0.8f));
            World.CreateDeferred(Cube,new PrimitiveMesh{ Type=PrimitiveType.Box },new PrimitiveMaterial{ ColorR=0.1f,ColorG=0.3f,ColorB=0.9f,Roughness=0.6f });
        }
        if(ProbeMode.Has("pollen")){ World.CreateDeferred(At(in Transform,-1.5f,1.5f,0f),new PrimitiveMesh{ Type=PrimitiveType.Sphere },new PrimitiveMaterial(),new Pollen()); }
        if(ProbeMode.Has("wind")){
            var Wind=At(in Transform,0f,1f,0f);
            Wind.Rotation=LogicalQuaternion.FromEulerRuf(new(0,Of(MathF.PI/2f),0));
            World.CreateDeferred(Wind,new WindSource{ Speed=4f });
        }
        if(ProbeMode.Has("spray")){ World.CreateDeferred(Transform,new Spray()); }
    }
}
