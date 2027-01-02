using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Rendering;
using AIGameEngine.Rendering.Server;
using AIGameEngine.Runtime.Animation;
using AIGameEngine.Runtime.Physics;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// GPU で動かす、たくさんの粒子（最大 <see cref="StageParticleField.MaximumCapacity"/> 個）。光る粒と、光を受ける煙を出せる。
/// 粒子は +U の向きへ出て、重力・風・乱れ・渦・引き寄せる点で動き、カメラに写っている景色にぶつかる。
/// <see cref="Source"/> に別の粒子の <see cref="Name"/> を書くと、その粒子が消えた所や通った所から生まれる（花火と、その尾）。
/// 見た目だけで、ゲームの状態には影響しない。形のある粒子や、数を記録したい粒子には <see cref="ParticleEmitter"/> を使う。
/// </summary>
/// <name ja="GPU 粒子" en="GPU particles" es="Partículas GPU" zh="GPU 粒子" ko="GPU 파티클"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,32)]
public struct GpuParticles(){
    /// <summary>ほかの粒子が <see cref="Source"/> から指す名前。空でもよい。</summary>
    /// <summary xml:lang="en">Name that other particles refer to from <see cref="Source"/>. May be empty.</summary>
    /// <summary xml:lang="es">Nombre al que otras partículas apuntan desde <see cref="Source"/>. Puede estar vacío.</summary>
    /// <summary xml:lang="zh">其他粒子通过 <see cref="Source"/> 引用的名称。可以为空。</summary>
    /// <summary xml:lang="ko">다른 파티클이 <see cref="Source"/>에서 가리키는 이름. 비워도 됩니다.</summary>
    /// <name ja="名前" en="Name" es="Nombre" zh="名称" ko="이름"/>
    public string?Name="";
    /// <name ja="元の粒子" en="Source" es="Origen" zh="来源粒子" ko="원본 파티클"/>
    public string?Source="";
    /// <name ja="引き継ぎ方" en="Handoff" es="Transferencia" zh="传递方式" ko="전달 방식"/>
    public StageParticleHandoff Handoff=StageParticleHandoff.None;
    /// <summary>元の粒子 1 つから出る数。</summary>
    /// <summary xml:lang="en">Number emitted from one source particle.</summary>
    /// <summary xml:lang="es">Número emitido por cada partícula de origen.</summary>
    /// <summary xml:lang="zh">每个来源粒子发出的数量。</summary>
    /// <summary xml:lang="ko">원본 파티클 1개에서 나오는 수.</summary>
    /// <name ja="元 1 つの数" en="Per source" es="Por origen" zh="每个来源数量" ko="원본당 개수"/>
    public int PerSource=24;
    /// <name ja="見た目" en="Look" es="Apariencia" zh="外观" ko="모양새"/>
    public StageParticleLook Look=StageParticleLook.Glow;
    /// <summary>出しているか。false にすると、出た粒子だけが寿命まで残る。</summary>
    /// <summary xml:lang="en">Whether it is emitting. When false, only already emitted particles remain until their lifetime ends.</summary>
    /// <summary xml:lang="es">Indica si está emitiendo. Con false, solo quedan las partículas ya emitidas hasta el fin de su vida.</summary>
    /// <summary xml:lang="zh">是否在发射。设为 false 时，只有已发出的粒子会保留到寿命结束。</summary>
    /// <summary xml:lang="ko">방출 중인지 여부. false로 하면 이미 나온 파티클만 수명까지 남습니다.</summary>
    /// <name ja="放出する" en="Emitting" es="Emitiendo" zh="发射中" ko="방출"/>
    public bool Emitting=true;
    /// <summary>同時に生きていられる数。元のある粒子では、元の数と <see cref="PerSource"/> から決まる。</summary>
    /// <summary xml:lang="en">Number that can be alive at once. For particles with a source, it is determined by the source count and <see cref="PerSource"/>.</summary>
    /// <summary xml:lang="es">Número que puede estar vivo a la vez. Si hay origen, lo determinan la cantidad de origen y <see cref="PerSource"/>.</summary>
    /// <summary xml:lang="zh">可同时存活的数量。有来源的粒子由来源数量和 <see cref="PerSource"/> 决定。</summary>
    /// <summary xml:lang="ko">동시에 살아 있을 수 있는 수. 원본이 있는 파티클은 원본 수와 <see cref="PerSource"/>로 정해집니다.</summary>
    /// <name ja="最大数" en="Capacity" es="Capacidad" zh="最大数量" ko="최대 개수"/>
    public int Capacity=20000;
    /// <summary>1 秒に出す数。<see cref="StageParticleHandoff.Trail"/> では、元の粒子 1 つあたりの数。</summary>
    /// <summary xml:lang="en">Number emitted per second. With <see cref="StageParticleHandoff.Trail"/>, the number per source particle.</summary>
    /// <summary xml:lang="es">Número emitido por segundo. Con <see cref="StageParticleHandoff.Trail"/>, el número por partícula de origen.</summary>
    /// <summary xml:lang="zh">每秒发出的数量。<see cref="StageParticleHandoff.Trail"/> 时为每个来源粒子的数量。</summary>
    /// <summary xml:lang="ko">1초에 내보내는 수. <see cref="StageParticleHandoff.Trail"/>에서는 원본 파티클 1개당 수.</summary>
    /// <name ja="毎秒の数" en="Spawn rate" es="Tasa de generación" zh="生成速率" ko="생성 속도"/>
    public float Rate=5000f;
    /// <summary>値が増えるたびに、<see cref="BurstCount"/> 個をまとめて出す。</summary>
    /// <summary xml:lang="en">Each time the value increases, <see cref="BurstCount"/> particles are emitted at once.</summary>
    /// <summary xml:lang="es">Cada vez que el valor aumenta, se emiten <see cref="BurstCount"/> de golpe.</summary>
    /// <summary xml:lang="zh">每当该值增加时，一次发出 <see cref="BurstCount"/> 个。</summary>
    /// <summary xml:lang="ko">값이 늘어날 때마다 <see cref="BurstCount"/>개를 한꺼번에 내보냅니다.</summary>
    /// <name ja="バースト回数" en="Bursts" es="Ráfagas" zh="爆发次数" ko="버스트 횟수"/>
    public int Bursts=0;
    /// <name ja="バーストの数" en="Burst count" es="Cantidad por ráfaga" zh="爆发数量" ko="버스트 개수"/>
    public int BurstCount=0;
    /// <name ja="寿命" en="Lifetime" es="Vida útil" zh="生命周期" ko="수명"/>
    public float Lifetime=2f;
    /// <summary>寿命のばらつき（割合、短くなる向き）。</summary>
    /// <summary xml:lang="en">Variation of the lifetime (ratio, toward shorter).</summary>
    /// <summary xml:lang="es">Variación de la vida (proporción, hacia más corta).</summary>
    /// <summary xml:lang="zh">寿命的偏差（比例，向缩短方向）。</summary>
    /// <summary xml:lang="ko">수명의 편차(비율, 짧아지는 방향).</summary>
    /// <name ja="寿命のばらつき" en="Lifetime jitter" es="Variación de vida" zh="寿命随机性" ko="수명 편차"/>
    public float LifetimeJitter=0.4f;
    /// <name ja="速さ" en="Speed" es="Velocidad" zh="速度" ko="속도"/>
    public float Speed=3f;
    /// <name ja="速さのばらつき" en="Speed jitter" es="Variación de velocidad" zh="速度随机性" ko="속도 편차"/>
    public float SpeedJitter=0.3f;
    /// <summary>横への広がり。0 ならまっすぐ、1 なら 45 度の円すい。</summary>
    /// <summary xml:lang="en">Sideways spread. 0 goes straight, 1 makes a 45-degree cone.</summary>
    /// <summary xml:lang="es">Apertura lateral. 0 va recto, 1 forma un cono de 45 grados.</summary>
    /// <summary xml:lang="zh">横向扩散。0 为笔直，1 为 45 度圆锥。</summary>
    /// <summary xml:lang="ko">옆으로 퍼지는 정도. 0이면 곧게, 1이면 45도 원뿔.</summary>
    /// <name ja="広がり" en="Spread" es="Apertura" zh="扩散" ko="퍼짐"/>
    public float Spread=0.4f;
    /// <summary>四方へ散る割合。0 なら +U の向き、1 ならどの向きにも同じように出る（はじける粒）。</summary>
    /// <summary xml:lang="en">Ratio scattering in all directions. 0 goes toward +U, 1 emits equally in every direction (bursting particles).</summary>
    /// <summary xml:lang="es">Proporción que se dispersa en todas direcciones. 0 va hacia +U, 1 sale por igual en cualquier dirección (partículas que estallan).</summary>
    /// <summary xml:lang="zh">向四周散开的比例。0 为 +U 方向，1 为向任意方向均匀发出（迸裂的粒子）。</summary>
    /// <summary xml:lang="ko">사방으로 흩어지는 비율. 0이면 +U 방향, 1이면 모든 방향으로 똑같이 나옵니다(터지는 알갱이).</summary>
    /// <name ja="四散の割合" en="Scatter" es="Dispersión" zh="散射比例" ko="흩어짐"/>
    public float Scatter=0f;
    /// <summary>出る範囲（この Entity から見た半分の大きさ、m）。</summary>
    /// <summary xml:lang="en">Emission area (half size as seen from this entity, m).</summary>
    /// <summary xml:lang="es">Área de emisión (medio tamaño visto desde esta entidad, m).</summary>
    /// <summary xml:lang="zh">发射范围（以此 Entity 为基准的半尺寸，m）。</summary>
    /// <summary xml:lang="ko">나오는 범위(이 Entity 기준 절반 크기, m).</summary>
    /// <name ja="出る範囲" en="Spawn area" es="Área de generación" zh="生成范围" ko="생성 범위"/>
    public Vector3 Area=Vector3.Zero;
    /// <summary>出る範囲を、箱でなく丸くする。</summary>
    /// <summary xml:lang="en">Makes the emission area round instead of a box.</summary>
    /// <summary xml:lang="es">Hace que el área de emisión sea redonda en vez de una caja.</summary>
    /// <summary xml:lang="zh">使发射范围为球形而非箱形。</summary>
    /// <summary xml:lang="ko">나오는 범위를 상자가 아니라 둥글게 합니다.</summary>
    /// <name ja="丸い範囲" en="Round area" es="Área redonda" zh="圆形范围" ko="둥근 범위"/>
    public bool RoundArea=false;
    /// <summary>元の粒子から受け継ぐ速さの割合。</summary>
    /// <summary xml:lang="en">Ratio of velocity inherited from the source particle.</summary>
    /// <summary xml:lang="es">Proporción de velocidad heredada de la partícula de origen.</summary>
    /// <summary xml:lang="zh">从来源粒子继承的速度比例。</summary>
    /// <summary xml:lang="ko">원본 파티클에서 물려받는 속도의 비율.</summary>
    /// <name ja="速さの継承" en="Inherit velocity" es="Heredar velocidad" zh="继承速度" ko="속도 상속"/>
    public float Inherit=0.2f;
    /// <summary>下へ引く加速度（m/s²）。負なら浮き上がる。</summary>
    /// <summary xml:lang="en">Downward acceleration (m/s²). Negative values make it float up.</summary>
    /// <summary xml:lang="es">Aceleración hacia abajo (m/s²). Si es negativa, sube.</summary>
    /// <summary xml:lang="zh">向下的加速度（m/s²）。为负时上浮。</summary>
    /// <summary xml:lang="ko">아래로 당기는 가속도(m/s²). 음수면 떠오릅니다.</summary>
    /// <name ja="重力加速度" en="Gravity" es="Gravedad" zh="重力" ko="중력"/>
    public float Gravity=0f;
    /// <summary>空気の抵抗。大きいほど、風と乱れにすぐ乗る。</summary>
    /// <summary xml:lang="en">Air resistance. The larger it is, the sooner particles follow wind and turbulence.</summary>
    /// <summary xml:lang="es">Resistencia del aire. Cuanto mayor, antes siguen el viento y la turbulencia.</summary>
    /// <summary xml:lang="zh">空气阻力。越大，越快随风和湍流运动。</summary>
    /// <summary xml:lang="ko">공기 저항. 클수록 바람과 난류를 빨리 탑니다.</summary>
    /// <name ja="空気抵抗" en="Drag" es="Resistencia del aire" zh="空气阻力" ko="공기 저항"/>
    public float Drag=0.5f;
    /// <summary>風の速さ（m/s、世界の向き）。</summary>
    /// <summary xml:lang="en">Wind speed (m/s, world direction).</summary>
    /// <summary xml:lang="es">Velocidad del viento (m/s, dirección en el mundo).</summary>
    /// <summary xml:lang="zh">风速（m/s，世界方向）。</summary>
    /// <summary xml:lang="ko">바람의 속도(m/s, 월드 방향).</summary>
    /// <name ja="風の速さ" en="Wind velocity" es="Velocidad del viento" zh="风速" ko="바람 속도"/>
    public Vector3 Wind=Vector3.Zero;
    /// <summary>乱れの強さ（m/s）と細かさ（1/m）、変わる速さ。</summary>
    /// <summary xml:lang="en">Strength (m/s) and fineness (1/m) of turbulence, and how fast it changes.</summary>
    /// <summary xml:lang="es">Fuerza (m/s) y finura (1/m) de la turbulencia, y velocidad de cambio.</summary>
    /// <summary xml:lang="zh">湍流的强度（m/s）、细密度（1/m）和变化速度。</summary>
    /// <summary xml:lang="ko">난류의 강도(m/s)와 세밀함(1/m), 변하는 속도.</summary>
    /// <name ja="乱れの強さ" en="Turbulence" es="Turbulencia" zh="湍流强度" ko="난류 강도"/>
    public float Turbulence=0f;
    /// <name ja="乱れの細かさ" en="Turbulence detail" es="Detalle de turbulencia" zh="湍流细节" ko="난류 세밀도"/>
    public float TurbulenceDetail=0.7f;
    /// <name ja="乱れが変わる速さ" en="Turbulence speed" es="Velocidad de turbulencia" zh="湍流变化速度" ko="난류 변화 속도"/>
    public float TurbulenceSpeed=0.3f;
    /// <summary>引き寄せる点（この Entity から見た場所）と強さ（m/s²）、まわりを回す強さ（m/s²）。</summary>
    /// <summary xml:lang="en">Attraction point (position seen from this entity) and its strength (m/s²), and strength of swirling around it (m/s²).</summary>
    /// <summary xml:lang="es">Punto de atracción (posición vista desde esta entidad), su fuerza (m/s²) y fuerza de giro alrededor (m/s²).</summary>
    /// <summary xml:lang="zh">吸引点（以此 Entity 为基准的位置）和强度（m/s²），以及环绕旋转的强度（m/s²）。</summary>
    /// <summary xml:lang="ko">끌어당기는 지점(이 Entity 기준 위치)과 강도(m/s²), 주위를 돌리는 강도(m/s²).</summary>
    /// <name ja="引き寄せる点" en="Attractor" es="Atractor" zh="吸引点" ko="끌어당김 지점"/>
    public Vector3 Attractor=Vector3.Zero;
    /// <name ja="引き寄せる強さ" en="Attraction" es="Atracción" zh="吸引强度" ko="끌어당김 강도"/>
    public float Attraction=0f;
    /// <name ja="回す強さ" en="Vortex" es="Vórtice" zh="涡流强度" ko="회전 강도"/>
    public float Vortex=0f;
    /// <summary>カメラに写っている景色にぶつかるか。</summary>
    /// <summary xml:lang="en">Whether they collide with the scenery visible to the camera.</summary>
    /// <summary xml:lang="es">Indica si chocan con el paisaje visible por la cámara.</summary>
    /// <summary xml:lang="zh">是否与相机拍到的景物碰撞。</summary>
    /// <summary xml:lang="ko">카메라에 비친 풍경에 부딪히는지 여부.</summary>
    /// <name ja="衝突する" en="Collides" es="Colisiona" zh="碰撞" ko="충돌"/>
    public bool Collides=false;
    /// <summary>ぶつかったときに残る速さの割合（はね返りと、面に沿った分）。</summary>
    /// <summary xml:lang="en">Ratio of velocity kept on collision (bounce, and the part along the surface).</summary>
    /// <summary xml:lang="es">Proporción de velocidad conservada al chocar (rebote y componente a lo largo de la superficie).</summary>
    /// <summary xml:lang="zh">碰撞时保留的速度比例（反弹和沿表面的分量）。</summary>
    /// <summary xml:lang="ko">부딪혔을 때 남는 속도의 비율(튕김과 면을 따르는 성분).</summary>
    /// <name ja="はね返り" en="Bounce" es="Rebote" zh="弹跳" ko="반발"/>
    public float Bounce=0.35f;
    /// <name ja="すべり" en="Slide" es="Deslizamiento" zh="滑动" ko="미끄러짐"/>
    public float Slide=0.8f;
    /// <name ja="始めの大きさ" en="Start size" es="Tamaño inicial" zh="起始大小" ko="시작 크기"/>
    public float StartSize=0.05f;
    /// <name ja="終わりの大きさ" en="End size" es="Tamaño final" zh="结束大小" ko="끝 크기"/>
    public float EndSize=0.02f;
    /// <summary>速さに合わせて伸ばす長さ（秒）。火花や雨に使う。</summary>
    /// <summary xml:lang="en">Length stretched according to speed (seconds). Used for sparks and rain.</summary>
    /// <summary xml:lang="es">Longitud estirada según la velocidad (segundos). Para chispas y lluvia.</summary>
    /// <summary xml:lang="zh">按速度拉伸的长度（秒）。用于火花和雨。</summary>
    /// <summary xml:lang="ko">속도에 맞춰 늘이는 길이(초). 불꽃이나 비에 씁니다.</summary>
    /// <name ja="伸び" en="Stretch" es="Estiramiento" zh="拉伸" ko="늘이기"/>
    public float Stretch=0f;
    /// <summary>薄く始まる長さ（寿命に対する割合）。</summary>
    /// <summary xml:lang="en">Length of the faint start (ratio of lifetime).</summary>
    /// <summary xml:lang="es">Duración del inicio tenue (proporción de la vida).</summary>
    /// <summary xml:lang="zh">淡入开始的长度（占寿命的比例）。</summary>
    /// <summary xml:lang="ko">옅게 시작하는 길이(수명에 대한 비율).</summary>
    /// <name ja="フェードイン" en="Fade in" es="Aparición gradual" zh="淡入" ko="페이드 인"/>
    public float FadeIn=0.05f;
    /// <summary>色。煙では反射率、光る粒では <see cref="Brightness"/> を掛けた輝度になる。</summary>
    /// <summary xml:lang="en">Color. Reflectance for smoke; for glowing particles, luminance after multiplying by <see cref="Brightness"/>.</summary>
    /// <summary xml:lang="es">Color. En humo es la reflectancia; en partículas luminosas, la luminancia tras multiplicar por <see cref="Brightness"/>.</summary>
    /// <summary xml:lang="zh">颜色。烟为反射率，发光粒子则乘以 <see cref="Brightness"/> 后成为亮度。</summary>
    /// <summary xml:lang="ko">색. 연기는 반사율, 빛나는 알갱이는 <see cref="Brightness"/>를 곱한 휘도가 됩니다.</summary>
    /// <name ja="始めの色" en="Start color" es="Color inicial" zh="起始颜色" ko="시작 색"/>
    public Vector3 StartColor=new(1f,0.6f,0.2f);
    /// <name ja="終わりの色" en="End color" es="Color final" zh="结束颜色" ko="끝 색"/>
    public Vector3 EndColor=new(1f,0.15f,0.03f);
    /// <name ja="始めの不透明度" en="Start opacity" es="Opacidad inicial" zh="起始不透明度" ko="시작 불투명도"/>
    public float StartOpacity=1f;
    /// <name ja="終わりの不透明度" en="End opacity" es="Opacidad final" zh="结束不透明度" ko="끝 불투명도"/>
    public float EndOpacity=1f;
    /// <summary>光る粒の明るさ（nit）。</summary>
    /// <summary xml:lang="en">Brightness of glowing particles (nit).</summary>
    /// <summary xml:lang="es">Brillo de las partículas luminosas (nit).</summary>
    /// <summary xml:lang="zh">发光粒子的亮度（nit）。</summary>
    /// <summary xml:lang="ko">빛나는 알갱이의 밝기(nit).</summary>
    /// <name ja="明るさ" en="Brightness" es="Brillo" zh="亮度" ko="밝기"/>
    public float Brightness=4000f;
    /// <name ja="乱数の種" en="Random seed" es="Semilla aleatoria" zh="随机种子" ko="랜덤 시드"/>
    public uint Seed=1u;
}
public struct GpuParticlesRuntime:IRuntimeComponent<GpuParticles>{
    internal bool Started;
    internal Logical.Vector3 Anchor;
    internal float Clock;
    internal float Owed;
    internal uint Next;
    internal int Bursts;
    internal ulong Serial;
}
/// <summary>このフレームの粒子と煙の箱を集め、元になる粒子が先に来る順で描画器へ渡す。</summary>
[EngineService]
public sealed class GpuEffectCollector{
    private readonly record struct Asked(string Name,string Source,StageParticleField Field);
    private readonly List<Asked>Fields=[];
    private readonly List<StageGasVolume>Volumes=[];
    private readonly List<StageParticleField>Ordered=[];
    private readonly HashSet<int>Placed=[];
    private bool Submitted;
    internal readonly List<(Matrix4x4 View,GasEmitter Emitter,Vector3 Velocity)>GasEmitters=[];
    internal void Clear(){
        this.Fields.Clear();
        this.Volumes.Clear();
        this.GasEmitters.Clear();
    }
    internal void Add(string?Name,string?Source,in StageParticleField Field)=>this.Fields.Add(new(Name??string.Empty,Source??string.Empty,Field));
    internal void Add(in StageGasVolume Volume)=>this.Volumes.Add(Volume);
    internal void Submit(RenderServer Renderer){
        if(this.Fields.Count==0&&this.Volumes.Count==0&&!this.Submitted){return;}
        this.Submitted=this.Fields.Count+this.Volumes.Count>0;
        this.Ordered.Clear();
        this.Placed.Clear();
        // 元の無い粒子から順に、元が並び終わった粒子を足す。元の名前が見つからない粒子と、元の指し方が輪になった粒子は出さない。
        for(var Added=true;Added;){
            Added=false;
            for(var Index=0;Index<this.Fields.Count;Index++){
                if(this.Placed.Contains(Index)){continue;}
                var Asked=this.Fields[Index];
                var Field=Asked.Field;
                if(Field.Handoff!=StageParticleHandoff.None){
                    var From=this.FindPlaced(Asked.Source);
                    if(From is not{}Source){continue;}
                    var Each=Math.Clamp((int)Field.Settings.Clock.W,1,StageParticleField.MaximumCapacity/Source.Capacity);
                    Field=Field with{Source=Source.Key,Capacity=Source.Capacity*Each,Settings=Field.Settings with{Clock=Field.Settings.Clock with{W=Each}},
                        FirstBorn=Field.FirstBorn%(uint)Each,BornCount=Math.Min(Field.BornCount,(uint)Each)};
                    // 元の粒子と同じ固定点から測る。
                    var Shared=Field.Settings;
                    Shared.AnchorAndCollide=new(Source.Settings.AnchorAndCollide.AsVector3(),Shared.AnchorAndCollide.W);
                    Shared.Shift=Source.Settings.Shift;
                    Field=Field with{Settings=Shared};
                }
                this.Placed.Add(Index);
                this.Ordered.Add(Field);
                this.Names[Field.Key]=Asked.Name;
                Added=true;
            }
        }
        this.Names.Clear();
        Renderer.SetGpuEffects(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(this.Ordered),System.Runtime.InteropServices.CollectionsMarshal.AsSpan(this.Volumes));
    }
    private readonly Dictionary<ulong,string>Names=[];
    private StageParticleField?FindPlaced(string Name){
        if(Name.Length==0){return null;}
        foreach(var Field in this.Ordered){
            if(this.Names[Field.Key]==Name){return Field;}
        }
        return null;
    }
    /// <summary>Entity と種類から作る、組の番号。0 にはならない。</summary>
    internal static ulong KeyOf(Entity Entity,uint Kind)=>(ulong)Entity.Generation<<33^(ulong)(uint)Entity.Index<<1^Kind^1ul<<63;
}
[SystemPhase(SystemPhase.Presentation)]
public struct GpuEffectsBegin:IWorldSystem{
    public void Update(GpuEffectCollector Collector,ref State State)=>Collector.Clear();
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(GpuEffectsBegin))]
[RunsAfter(typeof(CameraOriginSync))]
[RunsAfter(typeof(JointAttachmentUpdate))]
public struct GpuParticlesUpdate:ISystem{
    public void Update(Entity Entity,in GpuParticles Particles,ref GpuParticlesRuntime Runtime,GpuEffectCollector Collector,EngineHost Host,ref State State){
        if(Host.Renderer is null||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success
            ||RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var View,out _)!=FixedTransformStatus.Success){return;}
        Emit(GpuEffectCollector.KeyOf(Entity,0u),in Particles,ref Runtime,new(World.M41,World.M42,World.M43),View.Translation,in View,Collector,State.FrameDeltaSeconds);
    }
    /// <summary>1 組の粒子を 1 フレーム進める。</summary>
    /// <param name="Place">粒子の固定点を決める、世界の場所。</param>
    /// <param name="Seen">描画の座標での <paramref name="Place"/>。</param>
    /// <param name="View">粒子が出る所の、描画の座標への行列。</param>
    internal static void Emit(ulong Key,in GpuParticles Particles,ref GpuParticlesRuntime Runtime,Logical.Vector3 Place,Vector3 Seen,in Matrix4x4 View,GpuEffectCollector Collector,float FrameSeconds){
        var Shift=Vector3.Zero;
        if(!Runtime.Started){
            Runtime.Started=true;
            Runtime.Anchor=Place;
            Runtime.Bursts=Particles.Bursts;
        }
        // 放出元が固定点から遠くへ動いたら、固定点を移す。離れすぎると小数の刻みが粗くなる。
        if(!(Place-Runtime.Anchor).TryToSingle(out var Origin)||Origin.LengthSquared()>1e6f){
            if(!(Runtime.Anchor-Place).TryToSingle(out Shift)){Shift=Vector3.Zero;}
            Runtime.Anchor=Place;
            Origin=Vector3.Zero;
        }
        var Step=Math.Clamp(FrameSeconds,0f,0.1f);
        var Capacity=Math.Clamp(Particles.Capacity,1,StageParticleField.MaximumCapacity);
        Runtime.Clock+=Step;
        Runtime.Serial++;
        var Burst=Math.Max(Particles.Bursts-Runtime.Bursts,0)*Math.Max(Particles.BurstCount,0);
        Runtime.Bursts=Particles.Bursts;
        Runtime.Owed=Particles.Emitting?Runtime.Owed+MathF.Max(Particles.Rate,0f)*Step:0f;
        var Born=(uint)Math.Min(Runtime.Owed,Capacity);
        Runtime.Owed-=Born;
        Born=(uint)Math.Min(Born+(long)Burst,Capacity);
        var First=Runtime.Next;
        // 元のある粒子では、元の 1 つの中での番号として使う。
        Runtime.Next=Particles.Handoff==StageParticleHandoff.None?(uint)(((ulong)First+Born)%(ulong)Capacity):unchecked(First+Born);
        static Vector4 With(Vector3 Value,float W)=>new(Value,W);
        static Vector3 Axis(float R,float U,float F){var Value=new Vector3(R,U,F);return Value.LengthSquared()>1e-12f?Vector3.Normalize(Value):Vector3.Zero;}
        var Light=Particles.Look==StageParticleLook.Glow?MathF.Max(Particles.Brightness,0f):1f;
        var AnchorPlace=Seen-Origin;
        StageParticleSettings Settings=new(){
            Clock=new(Step,Runtime.Clock,0f,Math.Max(Particles.PerSource,1)),
            RightAndShape=With(Axis(View.M11,View.M12,View.M13),Particles.RoundArea?1f:0f),
            UpAndSpeed=With(Axis(View.M21,View.M22,View.M23),Particles.Speed),
            ForwardAndSpeedJitter=With(Axis(View.M31,View.M32,View.M33),Particles.SpeedJitter),
            OriginAndSpread=With(Origin+(View.Translation-Seen),Particles.Spread),
            AreaAndLifetime=With(Particles.Area,MathF.Max(Particles.Lifetime,1e-3f)),
            LifeJitterGravityDragInherit=new(Math.Clamp(Particles.LifetimeJitter,0f,0.99f),-GravityQuery.VisualToward(Particles.Gravity).Y,MathF.Max(Particles.Drag,0f),Particles.Inherit),
            WindAndTurbulence=With(Particles.Wind,Particles.Turbulence),
            TurbulenceVortexAttract=new(Particles.TurbulenceDetail,Particles.TurbulenceSpeed,Particles.Vortex,Particles.Attraction),
            AttractAndSlide=With(Vector3.Transform(Particles.Attractor,View)-AnchorPlace,Math.Clamp(Particles.Slide,0f,1f)),
            AnchorAndCollide=With(AnchorPlace,Particles.Collides?Math.Clamp(Particles.Bounce,0f,1f):-1f),
            SizesStretchFade=new(MathF.Max(Particles.StartSize,0f),MathF.Max(Particles.EndSize,0f),MathF.Max(Particles.Stretch,0f),Math.Clamp(Particles.FadeIn,0f,1f)),
            StartColor=With(Particles.StartColor*Light,Math.Clamp(Particles.StartOpacity,0f,1f)),
            EndColor=With(Particles.EndColor*Light,Math.Clamp(Particles.EndOpacity,0f,1f)),
            Shift=With(Shift,Math.Clamp(Particles.Scatter,0f,1f)),
        };
        Collector.Add(Particles.Name,Particles.Source,new StageParticleField(Key,Capacity,Particles.Look,Particles.Handoff,0ul,Runtime.Serial,First,Born,Particles.Seed,Settings));
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(GpuParticlesUpdate))]
[RunsAfter(typeof(GasVolumeUpdate))]
public struct GpuEffectsSubmit:IWorldSystem{
    public void Update(GpuEffectCollector Collector,EngineHost Host,ref State State){
        if(Host.Renderer is {} Renderer){Collector.Submit(Renderer);}
    }
}
