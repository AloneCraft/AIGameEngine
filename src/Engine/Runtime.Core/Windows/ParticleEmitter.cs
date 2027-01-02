using AIGameEngine.Entities;
using AIGameEngine.Numerics;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 粒子を出し続ける物（火の粉、煙、噴水など）。Entity の +U の向きへ出す。粒子は 1 個ずつメッシュを持つ Entity で、<see cref="ParticleBurst"/> の粒子と同じ動きをする。
/// 同じ Entity に <see cref="PrimitiveMaterial"/> を付けると、粒子の色と光り方になる（光は粒子の表面だけで、周りは照らさない）。数百個までに使う。
/// </summary>
/// <name ja="粒子の放出" en="Particle emitter" es="Emisor de partículas" zh="粒子发射器" ko="파티클 이미터"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,31)]
public struct ParticleEmitter(){
    /// <summary>1 つの放出元が同時に出しておける粒子の上限。</summary>
    public const int MaxAlive=1024;
    /// <summary>出しているか。false にすると、出た粒子だけが寿命まで残る。</summary>
    /// <summary xml:lang="en">Whether it is emitting. When false, only already emitted particles remain until their lifetime ends.</summary>
    /// <summary xml:lang="es">Indica si está emitiendo. Con false, solo quedan las partículas ya emitidas hasta el fin de su vida.</summary>
    /// <summary xml:lang="zh">是否在发射。设为 false 时，只有已发出的粒子会保留到寿命结束。</summary>
    /// <summary xml:lang="ko">방출 중인지 여부. false로 하면 이미 나온 파티클만 수명까지 남습니다.</summary>
    /// <name ja="放出する" en="Emitting" es="Emitiendo" zh="发射中" ko="방출"/>
    public bool Emitting=true;
    /// <summary>1 つの粒子のモデル。空なら <see cref="Shape"/>。</summary>
    /// <summary xml:lang="en">Model of one particle. If empty, <see cref="Shape"/>.</summary>
    /// <summary xml:lang="es">Modelo de una partícula. Si está vacío, <see cref="Shape"/>.</summary>
    /// <summary xml:lang="zh">单个粒子的模型。为空则使用 <see cref="Shape"/>。</summary>
    /// <summary xml:lang="ko">파티클 하나의 모델. 비어 있으면 <see cref="Shape"/>.</summary>
    /// <name ja="モデルのパス" en="Mesh path" es="Ruta de malla" zh="网格体路径" ko="메시 경로"/>
    public string AssetPath=string.Empty;
    /// <name ja="形" en="Shape" es="Forma" zh="形状" ko="모양"/>
    public PrimitiveType Shape=PrimitiveType.Sphere;
    /// <summary>1 秒に出す数。</summary>
    /// <summary xml:lang="en">Number emitted per second.</summary>
    /// <summary xml:lang="es">Número emitido por segundo.</summary>
    /// <summary xml:lang="zh">每秒发出的数量。</summary>
    /// <summary xml:lang="ko">1초에 내보내는 수.</summary>
    /// <name ja="毎秒の数" en="Spawn rate" es="Tasa de generación" zh="生成速率" ko="생성 속도"/>
    public LogicalScalar Rate=LogicalScalar.FromInt64(20);
    /// <summary>値が増えるたびに、<see cref="BurstCount"/> 個をまとめて出す（1 回に <see cref="MaxAlive"/> 個まで）。</summary>
    /// <summary xml:lang="en">Each time the value increases, <see cref="BurstCount"/> particles are emitted at once (up to <see cref="MaxAlive"/> per time).</summary>
    /// <summary xml:lang="es">Cada vez que el valor aumenta, se emiten <see cref="BurstCount"/> de golpe (hasta <see cref="MaxAlive"/> por vez).</summary>
    /// <summary xml:lang="zh">每当该值增加时，一次发出 <see cref="BurstCount"/> 个（每次最多 <see cref="MaxAlive"/> 个）。</summary>
    /// <summary xml:lang="ko">값이 늘어날 때마다 <see cref="BurstCount"/>개를 한꺼번에 내보냅니다(한 번에 <see cref="MaxAlive"/>개까지).</summary>
    /// <name ja="バースト回数" en="Bursts" es="Ráfagas" zh="爆发次数" ko="버스트 횟수"/>
    public int Bursts=0;
    /// <name ja="バーストの数" en="Burst count" es="Cantidad por ráfaga" zh="爆发数量" ko="버스트 개수"/>
    public int BurstCount=0;
    /// <summary>粒子の寿命（秒）。</summary>
    /// <summary xml:lang="en">Particle lifetime (seconds).</summary>
    /// <summary xml:lang="es">Vida de la partícula (segundos).</summary>
    /// <summary xml:lang="zh">粒子寿命（秒）。</summary>
    /// <summary xml:lang="ko">파티클 수명(초).</summary>
    /// <name ja="寿命" en="Lifetime" es="Vida útil" zh="生命周期" ko="수명"/>
    public LogicalScalar Lifetime=LogicalScalar.One;
    /// <summary>出る速さ（m/s）。</summary>
    /// <summary xml:lang="en">Emission speed (m/s).</summary>
    /// <summary xml:lang="es">Velocidad de salida (m/s).</summary>
    /// <summary xml:lang="zh">发出速度（m/s）。</summary>
    /// <summary xml:lang="ko">나가는 속도(m/s).</summary>
    /// <name ja="速さ" en="Speed" es="Velocidad" zh="速度" ko="속도"/>
    public LogicalScalar Speed=LogicalScalar.One;
    /// <summary>速さのばらつき（割合）。</summary>
    /// <summary xml:lang="en">Variation of speed (ratio).</summary>
    /// <summary xml:lang="es">Variación de la velocidad (proporción).</summary>
    /// <summary xml:lang="zh">速度的偏差（比例）。</summary>
    /// <summary xml:lang="ko">속도의 편차(비율).</summary>
    /// <name ja="速さのばらつき" en="Speed jitter" es="Variación de velocidad" zh="速度随机性" ko="속도 편차"/>
    public LogicalScalar SpeedJitter=LogicalScalar.Zero;
    /// <summary>横への広がり。0 ならまっすぐ、1 なら 45 度の円すい。</summary>
    /// <summary xml:lang="en">Sideways spread. 0 goes straight, 1 makes a 45-degree cone.</summary>
    /// <summary xml:lang="es">Apertura lateral. 0 va recto, 1 forma un cono de 45 grados.</summary>
    /// <summary xml:lang="zh">横向扩散。0 为笔直，1 为 45 度圆锥。</summary>
    /// <summary xml:lang="ko">옆으로 퍼지는 정도. 0이면 곧게, 1이면 45도 원뿔.</summary>
    /// <name ja="広がり" en="Spread" es="Apertura" zh="扩散" ko="퍼짐"/>
    public LogicalScalar Spread=LogicalScalar.ParseInvariant("0.3");
    /// <summary>出る場所の広さ（この Entity から見た、箱の半分の大きさ、m）。</summary>
    /// <summary xml:lang="en">Size of the emission area (half size of a box as seen from this entity, m).</summary>
    /// <summary xml:lang="es">Tamaño del área de emisión (medio tamaño de una caja vista desde esta entidad, m).</summary>
    /// <summary xml:lang="zh">发射区域大小（以此 Entity 为基准的箱体半尺寸，m）。</summary>
    /// <summary xml:lang="ko">나오는 곳의 크기(이 Entity 기준 상자의 절반 크기, m).</summary>
    /// <name ja="出る範囲" en="Spawn area" es="Área de generación" zh="生成范围" ko="생성 범위"/>
    public Logical.Vector3 Area=default;
    /// <summary>下へ引く加速度（m/s²）。負なら浮き上がる。</summary>
    /// <summary xml:lang="en">Downward acceleration (m/s²). Negative values make it float up.</summary>
    /// <summary xml:lang="es">Aceleración hacia abajo (m/s²). Si es negativa, sube.</summary>
    /// <summary xml:lang="zh">向下的加速度（m/s²）。为负时上浮。</summary>
    /// <summary xml:lang="ko">아래로 당기는 가속도(m/s²). 음수면 떠오릅니다.</summary>
    /// <name ja="重力加速度" en="Gravity" es="Gravedad" zh="重力" ko="중력"/>
    public LogicalScalar Gravity=LogicalScalar.Zero;
    /// <name ja="始めの大きさ" en="Start scale" es="Escala inicial" zh="起始缩放" ko="시작 스케일"/>
    public LogicalScalar StartScale=LogicalScalar.ParseInvariant("0.1");
    /// <name ja="終わりの大きさ" en="End scale" es="Escala final" zh="结束缩放" ko="끝 스케일"/>
    public LogicalScalar EndScale=LogicalScalar.Zero;
    /// <name ja="乱数の種" en="Random seed" es="Semilla aleatoria" zh="随机种子" ko="랜덤 시드"/>
    public uint Seed=1u;
}
/// <summary>次の粒子までの端数と、乱数の続き。</summary>
[EcsSnapshotOutsideCells]
public struct ParticleEmitterRuntime:IRuntimeComponent<ParticleEmitter>{
    public bool Started;
    public int Bursts;
    public LogicalScalar Owed;
    public ParticleRandom Random;
}
/// <summary>放出元が作る粒子の形を登録する。</summary>
public struct ParticleEmitterShapes:ISystem{
    public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref PrimitiveMaterial Material,ref MeshEmissive Emissive,ref Particle Particle,ref Lifetime Lifetime){}
}
[SystemPhase(SystemPhase.FixedSimulation)]
public struct ParticleEmitterEmit:ISystem{
    public void Update(Entity Entity,ref Transform Transform,ref ParticleEmitter Emitter,ref ParticleEmitterRuntime Runtime,ref State State){
        if(!Runtime.Started){
            Runtime.Started=true;
            Runtime.Bursts=Emitter.Bursts;
            Runtime.Random=new ParticleRandom(Emitter.Seed);
        }
        var Duration=ParticleSimulation.Duration(Emitter.Lifetime);
        var Burst=Math.Clamp((long)Math.Max(Emitter.Bursts-Runtime.Bursts,0)*Math.Max(Emitter.BurstCount,0),0,ParticleEmitter.MaxAlive);
        Runtime.Bursts=Emitter.Bursts;
        if(Duration<=LogicalScalar.Zero){return;}
        if(Emitter.Emitting&&Emitter.Rate>LogicalScalar.Zero){
            var Limit=LogicalScalar.FromInt64(ParticleEmitter.MaxAlive)/Duration;
            var Rate=Emitter.Rate;
            if(Rate>Limit){Rate=Limit;}
            Runtime.Owed+=Rate*ParticleSimulation.TickStep(State.FixedTickRate);
        }else if(Burst==0){return;}
        Runtime.Owed+=LogicalScalar.FromInt64(Burst);
        if(Runtime.Owed<LogicalScalar.One||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out var World)!=FixedTransformResolveStatus.Success){return;}
        var RAxis=new Logical.Vector3(World.M11,World.M12,World.M13);
        var UAxis=new Logical.Vector3(World.M21,World.M22,World.M23);
        var FAxis=new Logical.Vector3(World.M31,World.M32,World.M33);
        var Origin=new Logical.Vector3(World.M41,World.M42,World.M43);
        if(!RAxis.TryNormalize(out var Right)||!UAxis.TryNormalize(out var Up)||!FAxis.TryNormalize(out var Forward)){return;}
        var HasMaterial=State.World.TryGetComponent(Entity,out PrimitiveMaterial Material);
        while(Runtime.Owed>=LogicalScalar.One){
            Runtime.Owed-=LogicalScalar.One;
            var Launch=ParticleSimulation.Launch(ref Runtime.Random,Emitter.Speed,Emitter.SpeedJitter,Emitter.Spread);
            var Offset=RAxis*(Emitter.Area.R*Runtime.Random.Signed())+UAxis*(Emitter.Area.U*Runtime.Random.Signed())+FAxis*(Emitter.Area.F*Runtime.Random.Signed());
            var Placed=new Transform{Frame=Transform.Frame,Position=Origin+Offset,Scale=new(Emitter.StartScale,Emitter.StartScale,Emitter.StartScale)};
            var Particle=new Particle{
                Velocity=Right*Launch.R+Up*Launch.U+Forward*Launch.F,
                Gravity=Emitter.Gravity,StartScale=Emitter.StartScale,EndScale=Emitter.EndScale,Duration=Duration,
            };
            var Life=new Lifetime{Seconds=Duration};
            if(!string.IsNullOrEmpty(Emitter.AssetPath)){State.World.CreateDeferred(Placed,new StaticMesh{AssetPath=Emitter.AssetPath},Particle,Life);}
            else if(HasMaterial){State.World.CreateDeferred(Placed,new PrimitiveMesh{Type=Emitter.Shape},Material,new MeshEmissive(),Particle,Life);}
            else{State.World.CreateDeferred(Placed,new PrimitiveMesh{Type=Emitter.Shape},Particle,Life);}
        }
    }
}
