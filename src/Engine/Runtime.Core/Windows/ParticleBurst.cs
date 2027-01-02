using AIGameEngine.Entities;
using AIGameEngine.Numerics;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 短時間だけ存在するメッシュのバースト（ADR-0078/M0105）。一度だけ使うUnrealテンプレートのNiagaraシステム
///（例：<c>FX_Cursor_Success</c>。1回、1個、寿命0.7秒、白色）に相当する。
/// <see cref="Lifetime"/>とともにSceneのノードへ置き、<see cref="Spawner"/>でSceneを生成する。
/// 最初の固定ティックでノードのワールド位置から<see cref="Count"/>個のパーティクルを放出する。各パーティクルは独自の<see cref="Lifetime"/>を持つEntityであり、
/// 飛行し、落下し、サイズが変化して消える。レンダラーにスプライト描画パスはないため、パーティクルも他のオブジェクトと同様にメッシュで表す
///（<see cref="StaticMesh"/>アセットまたは<see cref="PrimitiveMesh"/>）。同じように照明され、不透明で描画する。
/// 乱数には<see cref="Seed"/>を使うため、同じバーストは毎回同じ見た目になる。
/// </summary>
/// <name ja="粒子のバースト" en="Particle burst" es="Ráfaga de partículas" zh="粒子爆发" ko="파티클 버스트"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,30)]
public struct ParticleBurst(){
    /// <summary><see cref="Count"/>の上限。これを超える値を指定すると、この数だけ放出する。</summary>
    public const int MaxCount=ParticleSimulation.MaxCount;
    /// <summary>1つのパーティクルのメッシュ。ゲームのAssets配下のパス（<c>.glb</c>）、または空なら<see cref="Shape"/>の<see cref="PrimitiveMesh"/>。</summary>
    /// <summary xml:lang="en">Mesh of one particle. A path under the game's Assets (<c>.glb</c>); if empty, the <see cref="PrimitiveMesh"/> of <see cref="Shape"/>.</summary>
    /// <summary xml:lang="es">Malla de una partícula. Ruta bajo Assets del juego (<c>.glb</c>); si está vacía, el <see cref="PrimitiveMesh"/> de <see cref="Shape"/>.</summary>
    /// <summary xml:lang="zh">单个粒子的网格体。游戏 Assets 下的路径（<c>.glb</c>），为空则使用 <see cref="Shape"/> 的 <see cref="PrimitiveMesh"/>。</summary>
    /// <summary xml:lang="ko">파티클 하나의 메시. 게임 Assets 아래의 경로(<c>.glb</c>), 비어 있으면 <see cref="Shape"/>의 <see cref="PrimitiveMesh"/>.</summary>
    /// <name ja="モデルのパス" en="Mesh path" es="Ruta de malla" zh="网格体路径" ko="메시 경로"/>
    public string AssetPath=string.Empty;
    /// <summary><see cref="AssetPath"/>が空の場合に使う、1つのパーティクルのプリミティブ。単位サイズの形状を<see cref="StartScale"/>と<see cref="EndScale"/>でスケーリングする。</summary>
    /// <summary xml:lang="en">Primitive of one particle, used when <see cref="AssetPath"/> is empty. A unit-size shape scaled by <see cref="StartScale"/> and <see cref="EndScale"/>.</summary>
    /// <summary xml:lang="es">Primitiva de una partícula cuando <see cref="AssetPath"/> está vacío. Forma de tamaño unitario escalada con <see cref="StartScale"/> y <see cref="EndScale"/>.</summary>
    /// <summary xml:lang="zh"><see cref="AssetPath"/> 为空时使用的单个粒子基本体。单位大小的形状按 <see cref="StartScale"/> 和 <see cref="EndScale"/> 缩放。</summary>
    /// <summary xml:lang="ko"><see cref="AssetPath"/>가 비어 있을 때 쓰는 파티클 하나의 프리미티브. 단위 크기 형태를 <see cref="StartScale"/>과 <see cref="EndScale"/>로 스케일합니다.</summary>
    /// <name ja="形" en="Shape" es="Forma" zh="形状" ko="모양"/>
    public PrimitiveType Shape=PrimitiveType.Sphere;
    /// <summary>パーティクル数。0～<see cref="MaxCount"/>。</summary>
    /// <summary xml:lang="en">Number of particles. 0 to <see cref="MaxCount"/>.</summary>
    /// <summary xml:lang="es">Número de partículas. De 0 a <see cref="MaxCount"/>.</summary>
    /// <summary xml:lang="zh">粒子数量。0～<see cref="MaxCount"/>。</summary>
    /// <summary xml:lang="ko">파티클 수. 0~<see cref="MaxCount"/>.</summary>
    /// <name ja="数" en="Count" es="Cantidad" zh="数量" ko="개수"/>
    public int Count=8;
    /// <summary>1つのパーティクルの寿命（秒）。</summary>
    /// <summary xml:lang="en">Lifetime of one particle (seconds).</summary>
    /// <summary xml:lang="es">Vida de una partícula (segundos).</summary>
    /// <summary xml:lang="zh">单个粒子的寿命（秒）。</summary>
    /// <summary xml:lang="ko">파티클 하나의 수명(초).</summary>
    /// <name ja="寿命" en="Lifetime" es="Vida útil" zh="生命周期" ko="수명"/>
    public LogicalScalar Lifetime=LogicalScalar.ParseInvariant("0.7");
    /// <summary>誕生時のパーティクルの進行方向に沿った速度（m/s）。0なら誕生位置にとどまる。</summary>
    /// <summary xml:lang="en">Speed along the particle's direction at birth (m/s). At 0 it stays where born.</summary>
    /// <summary xml:lang="es">Velocidad en la dirección de avance al nacer (m/s). Con 0 se queda donde nace.</summary>
    /// <summary xml:lang="zh">诞生时粒子沿前进方向的速度（m/s）。为 0 时停在诞生位置。</summary>
    /// <summary xml:lang="ko">생성 시 파티클 진행 방향의 속도(m/s). 0이면 생성 위치에 머뭅니다.</summary>
    /// <name ja="速さ" en="Speed" es="Velocidad" zh="速度" ko="속도"/>
    public LogicalScalar Speed=LogicalScalar.Zero;
    /// <summary><see cref="Speed"/>と比較したパーティクル速度の増減率（その速度に対する割合。0.25なら±25 %）。</summary>
    /// <summary xml:lang="en">Variation of particle speed relative to <see cref="Speed"/> (ratio of that speed; 0.25 means ±25 %).</summary>
    /// <summary xml:lang="es">Variación de la velocidad respecto a <see cref="Speed"/> (proporción de esa velocidad; 0.25 es ±25 %).</summary>
    /// <summary xml:lang="zh">相对于 <see cref="Speed"/> 的粒子速度增减率（相对该速度的比例。0.25 为 ±25 %）。</summary>
    /// <summary xml:lang="ko"><see cref="Speed"/> 대비 파티클 속도의 증감률(그 속도에 대한 비율. 0.25면 ±25 %).</summary>
    /// <name ja="速さのばらつき" en="Speed jitter" es="Variación de velocidad" zh="速度随机性" ko="속도 편차"/>
    public LogicalScalar SpeedJitter=LogicalScalar.Zero;
    /// <summary>方向が横へ傾く度合い。上方向1単位あたりの横方向距離で表し、0なら真上、1なら45°の円錐、大きな値ならほぼ水平。</summary>
    /// <summary xml:lang="en">How far the direction tilts sideways, as horizontal distance per 1 unit upward: 0 is straight up, 1 a 45° cone, large values nearly horizontal.</summary>
    /// <summary xml:lang="es">Inclinación lateral de la dirección, como distancia horizontal por unidad hacia arriba: 0 es vertical, 1 un cono de 45°, valores grandes casi horizontal.</summary>
    /// <summary xml:lang="zh">方向横向倾斜的程度。以每向上 1 单位的横向距离表示，0 为正上方，1 为 45° 圆锥，数值大则接近水平。</summary>
    /// <summary xml:lang="ko">방향이 옆으로 기우는 정도. 위로 1단위당 수평 거리로 나타내며, 0이면 곧장 위, 1이면 45° 원뿔, 큰 값이면 거의 수평.</summary>
    /// <name ja="広がり" en="Spread" es="Apertura" zh="扩散" ko="퍼짐"/>
    public LogicalScalar Spread=LogicalScalar.One;
    /// <summary>パーティクルを下へ引く加速度（m/s²）。</summary>
    /// <summary xml:lang="en">Acceleration pulling particles down (m/s²).</summary>
    /// <summary xml:lang="es">Aceleración que tira de las partículas hacia abajo (m/s²).</summary>
    /// <summary xml:lang="zh">将粒子向下拉的加速度（m/s²）。</summary>
    /// <summary xml:lang="ko">파티클을 아래로 당기는 가속도(m/s²).</summary>
    /// <name ja="重力加速度" en="Gravity" es="Gravedad" zh="重力" ko="중력"/>
    public LogicalScalar Gravity=LogicalScalar.Zero;
    /// <summary>誕生時のパーティクルのスケール。</summary>
    /// <summary xml:lang="en">Scale of the particle at birth.</summary>
    /// <summary xml:lang="es">Escala de la partícula al nacer.</summary>
    /// <summary xml:lang="zh">诞生时粒子的缩放。</summary>
    /// <summary xml:lang="ko">생성 시 파티클의 스케일.</summary>
    /// <name ja="始めの大きさ" en="Start scale" es="Escala inicial" zh="起始缩放" ko="시작 스케일"/>
    public LogicalScalar StartScale=LogicalScalar.One;
    /// <summary>寿命終了時のパーティクルのスケール。<see cref="StartScale"/>からこの値まで直線的に変化する。</summary>
    /// <summary xml:lang="en">Scale of the particle at the end of its life. Changes linearly from <see cref="StartScale"/> to this value.</summary>
    /// <summary xml:lang="es">Escala al final de la vida. Cambia linealmente desde <see cref="StartScale"/> hasta este valor.</summary>
    /// <summary xml:lang="zh">寿命结束时粒子的缩放。从 <see cref="StartScale"/> 线性变化到此值。</summary>
    /// <summary xml:lang="ko">수명이 끝날 때의 스케일. <see cref="StartScale"/>에서 이 값까지 선형으로 변합니다.</summary>
    /// <name ja="終わりの大きさ" en="End scale" es="Escala final" zh="结束缩放" ko="끝 스케일"/>
    public LogicalScalar EndScale=LogicalScalar.Zero;
    /// <summary>ランダムな方向と速度のシード。</summary>
    /// <summary xml:lang="en">Seed for random direction and speed.</summary>
    /// <summary xml:lang="es">Semilla para dirección y velocidad aleatorias.</summary>
    /// <summary xml:lang="zh">随机方向和速度的种子。</summary>
    /// <summary xml:lang="ko">무작위 방향과 속도의 시드.</summary>
    /// <name ja="乱数の種" en="Random seed" es="Semilla aleatoria" zh="随机种子" ko="랜덤 시드"/>
    public uint Seed=1u;
}
/// <summary><see cref="ParticleBurst"/>が一度発生済みかどうか。一度だけ発生する。</summary>
[EcsSnapshotOutsideCells]
public struct ParticleBurstRuntime:IRuntimeComponent<ParticleBurst>{
    public bool Emitted;
}
/// <summary><see cref="ParticleBurst"/>に属するパーティクル1つ。位置とサイズはEntityの<see cref="Transform"/>、経過時間は<see cref="Lifetime"/>で表す。</summary>
public struct Particle{
    public Logical.Vector3 Velocity;
    public LogicalScalar Gravity;
    public LogicalScalar StartScale;
    public LogicalScalar EndScale;
    /// <summary>開始時の寿命。これと<see cref="Lifetime"/>の残り時間から経過時間を求める。</summary>
    public LogicalScalar Duration;
}
/// <summary>バーストが作成する形状を登録する。メッシュアセット由来とプリミティブ由来の各パーティクル。</summary>
public struct ParticleShapes:ISystem{
    public void Spawn(ref Transform Transform,ref StaticMesh Mesh,ref Particle Particle,ref Lifetime Lifetime){}
    public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref Particle Particle,ref Lifetime Lifetime){}
}
/// <summary>ADR-0078/M0105：まだ発生していないすべての<see cref="ParticleBurst"/>を、ノードのワールド位置から発生させる。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
public struct ParticleBurstEmit:ISystem{
    public void Update(Entity Entity,ref Transform Transform,ref ParticleBurst Burst,ref ParticleBurstRuntime Runtime,ref State State){
        if(Runtime.Emitted){return;}
        // 親の姿勢をまだ解決できないノードは、次のティックでもう一度試す。
        if(RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out var World)!=FixedTransformResolveStatus.Success){return;}
        Runtime.Emitted=true;
        var Origin=new Logical.Vector3(World.M41,World.M42,World.M43);
        var Count=ParticleSimulation.ClampCount(Burst.Count);
        var Duration=ParticleSimulation.Duration(Burst.Lifetime);
        var Random=new ParticleRandom(Burst.Seed);
        for(var Index=0;Index<Count;Index++){
            var Velocity=ParticleSimulation.Launch(ref Random,Burst.Speed,Burst.SpeedJitter,Burst.Spread);
            var Placed=new Transform{
                Frame=Transform.Frame,
                Position=Origin,
                Scale=new Logical.Vector3(Burst.StartScale,Burst.StartScale,Burst.StartScale),
            };
            var Particle=new Particle{
                Velocity=Velocity,
                Gravity=Burst.Gravity,
                StartScale=Burst.StartScale,
                EndScale=Burst.EndScale,
                Duration=Duration,
            };
            var Life=new Lifetime{Seconds=Duration};
            if(string.IsNullOrEmpty(Burst.AssetPath)){
                State.World.CreateDeferred(Placed,new PrimitiveMesh{Type=Burst.Shape},Particle,Life);
            }else{
                State.World.CreateDeferred(Placed,new StaticMesh{AssetPath=Burst.AssetPath},Particle,Life);
            }
        }
    }
}
/// <summary>ADR-0078/M0105：<see cref="Lifetime"/>を減算する前に、すべての<see cref="Particle"/>を移動し、落下させ、スケールを変更する。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsBefore(typeof(LifetimeExpire))]
public struct ParticleMotion:ISystem{
    public void Update(ref Transform Transform,ref Particle Particle,in Lifetime Lifetime,in State State){
        var Step=ParticleSimulation.TickStep(State.FixedTickRate);
        ParticleSimulation.Move(ref Transform.Position,ref Particle.Velocity,Particle.Gravity,Step);
        var Scale=ParticleSimulation.Scale(Particle.StartScale,Particle.EndScale,Lifetime.Seconds,Particle.Duration);
        Transform.Scale=new Logical.Vector3(Scale,Scale,Scale);
    }
}
