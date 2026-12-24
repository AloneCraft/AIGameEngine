using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// 粒子を出し続ける物（火の粉、煙、噴水など）。Entity の +U の向きへ出す。粒子は 1 個ずつメッシュを持つ Entity で、<see cref="ParticleBurst"/> の粒子と同じ動きをする。
/// 同じ Entity に <see cref="PrimitiveMaterial"/> を付けると、粒子の色と光り方になる（光は粒子の表面だけで、周りは照らさない）。数百個までに使う。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,31)]
public struct ParticleEmitter() {
    /// <summary>1 つの放出元が同時に出しておける粒子の上限。</summary>
    public const int MaxAlive=1024;
    /// <summary>出しているか。false にすると、出た粒子だけが寿命まで残る。</summary>
    public bool Emitting=true;
    /// <summary>1 つの粒子のモデル。空なら <see cref="Shape"/>。</summary>
    public string AssetPath=string.Empty;
    public PrimitiveType Shape=PrimitiveType.Sphere;
    /// <summary>1 秒に出す数。</summary>
    public LogicalScalar Rate=LogicalScalar.FromInt64(20);
    /// <summary>値が増えるたびに、<see cref="BurstCount"/> 個をまとめて出す（1 回に <see cref="MaxAlive"/> 個まで）。</summary>
    public int Bursts=0;
    public int BurstCount=0;
    /// <summary>粒子の寿命（秒）。</summary>
    public LogicalScalar Lifetime=LogicalScalar.One;
    /// <summary>出る速さ（m/s）。</summary>
    public LogicalScalar Speed=LogicalScalar.One;
    /// <summary>速さのばらつき（割合）。</summary>
    public LogicalScalar SpeedJitter=LogicalScalar.Zero;
    /// <summary>横への広がり。0 ならまっすぐ、1 なら 45 度の円すい。</summary>
    public LogicalScalar Spread=LogicalScalar.ParseInvariant("0.3");
    /// <summary>出る場所の広さ（この Entity から見た、箱の半分の大きさ、m）。</summary>
    public Logical.Vector3 Area=default;
    /// <summary>下へ引く加速度（m/s²）。負なら浮き上がる。</summary>
    public LogicalScalar Gravity=LogicalScalar.Zero;
    public LogicalScalar StartScale=LogicalScalar.ParseInvariant("0.1");
    public LogicalScalar EndScale=LogicalScalar.Zero;
    public uint Seed=1u;
}
/// <summary>次の粒子までの端数と、乱数の続き。</summary>
[EcsSnapshotOutsideCells]
public struct ParticleEmitterRuntime:IRuntimeComponent<ParticleEmitter> {
    public bool Started;
    public int Bursts;
    public LogicalScalar Owed;
    public ParticleRandom Random;
}
/// <summary>放出元が作る粒子の形を登録する。</summary>
internal struct ParticleEmitterShapes:ISystem {
    public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref PrimitiveMaterial Material,ref MeshEmissive Emissive,ref Particle Particle,ref Lifetime Lifetime){}
}
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct ParticleEmitterEmit:ISystem {
    public void Update(Entity Entity,ref Transform Transform,ref ParticleEmitter Emitter,ref ParticleEmitterRuntime Runtime,ref State State){
        if(!Runtime.Started){
            Runtime.Started=true;
            Runtime.Bursts=Emitter.Bursts;
            Runtime.Random=new ParticleRandom(Emitter.Seed);
        }
        var Duration=ParticleSimulation.Duration(Emitter.Lifetime);
        var Burst=Math.Clamp((long)Math.Max(Emitter.Bursts-Runtime.Bursts,0)*Math.Max(Emitter.BurstCount,0),0,ParticleEmitter.MaxAlive);
        Runtime.Bursts=Emitter.Bursts;
        if(Duration<=LogicalScalar.Zero){ return; }
        if(Emitter.Emitting&&Emitter.Rate>LogicalScalar.Zero){
            var Limit=LogicalScalar.FromInt64(ParticleEmitter.MaxAlive)/Duration;
            var Rate=Emitter.Rate;
            if(Rate>Limit){ Rate=Limit; }
            Runtime.Owed+=Rate*ParticleSimulation.TickStep(State.FixedTickRate);
        } else if(Burst==0){ return; }
        Runtime.Owed+=LogicalScalar.FromInt64(Burst);
        if(Runtime.Owed<LogicalScalar.One||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out var World)!=FixedTransformResolveStatus.Success){ return; }
        var RAxis=new Logical.Vector3(World.M11,World.M12,World.M13);
        var UAxis=new Logical.Vector3(World.M21,World.M22,World.M23);
        var FAxis=new Logical.Vector3(World.M31,World.M32,World.M33);
        var Origin=new Logical.Vector3(World.M41,World.M42,World.M43);
        if(!RAxis.TryNormalize(out var Right)||!UAxis.TryNormalize(out var Up)||!FAxis.TryNormalize(out var Forward)){ return; }
        var HasMaterial=State.World.TryGetComponent(Entity,out PrimitiveMaterial Material);
        while(Runtime.Owed>=LogicalScalar.One){
            Runtime.Owed-=LogicalScalar.One;
            var Launch=ParticleSimulation.Launch(ref Runtime.Random,Emitter.Speed,Emitter.SpeedJitter,Emitter.Spread);
            var Offset=RAxis*(Emitter.Area.R*Runtime.Random.Signed())+UAxis*(Emitter.Area.U*Runtime.Random.Signed())+FAxis*(Emitter.Area.F*Runtime.Random.Signed());
            var Placed=new Transform { Frame=Transform.Frame,Position=Origin+Offset,Scale=new(Emitter.StartScale,Emitter.StartScale,Emitter.StartScale) };
            var Particle=new Particle {
                Velocity=Right*Launch.R+Up*Launch.U+Forward*Launch.F,
                Gravity=Emitter.Gravity,StartScale=Emitter.StartScale,EndScale=Emitter.EndScale,Duration=Duration,
            };
            var Life=new Lifetime { Seconds=Duration };
            if(!string.IsNullOrEmpty(Emitter.AssetPath)){ State.World.CreateDeferred(Placed,new StaticMesh { AssetPath=Emitter.AssetPath },Particle,Life); }
            else if(HasMaterial){ State.World.CreateDeferred(Placed,new PrimitiveMesh { Type=Emitter.Shape },Material,new MeshEmissive(),Particle,Life); }
            else{ State.World.CreateDeferred(Placed,new PrimitiveMesh { Type=Emitter.Shape },Particle,Life); }
        }
    }
}
