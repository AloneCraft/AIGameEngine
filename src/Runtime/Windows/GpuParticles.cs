using System.Numerics;
using CSharpGameEngine.Authoring;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Server;
using CSharpGameEngine.Runtime.Animation;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// GPU で動かす、たくさんの粒子（最大 <see cref="StageParticleField.MaximumCapacity"/> 個）。光る粒と、光を受ける煙を出せる。
/// 粒子は +U の向きへ出て、重力・風・乱れ・渦・引き寄せる点で動き、カメラに写っている景色にぶつかる。
/// <see cref="Source"/> に別の粒子の <see cref="Name"/> を書くと、その粒子が消えた所や通った所から生まれる（花火と、その尾）。
/// 見た目だけで、ゲームの状態には影響しない。形のある粒子や、数を記録したい粒子には <see cref="ParticleEmitter"/> を使う。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,32)]
public struct GpuParticles() {
    /// <summary>ほかの粒子が <see cref="Source"/> から指す名前。空でもよい。</summary>
    public string?Name="";
    public string?Source="";
    public StageParticleHandoff Handoff=StageParticleHandoff.None;
    /// <summary>元の粒子 1 つから出る数。</summary>
    public int PerSource=24;
    public StageParticleLook Look=StageParticleLook.Glow;
    /// <summary>出しているか。false にすると、出た粒子だけが寿命まで残る。</summary>
    public bool Emitting=true;
    /// <summary>同時に生きていられる数。元のある粒子では、元の数と <see cref="PerSource"/> から決まる。</summary>
    public int Capacity=20000;
    /// <summary>1 秒に出す数。<see cref="StageParticleHandoff.Trail"/> では、元の粒子 1 つあたりの数。</summary>
    public float Rate=5000f;
    /// <summary>値が増えるたびに、<see cref="BurstCount"/> 個をまとめて出す。</summary>
    public int Bursts=0;
    public int BurstCount=0;
    public float Lifetime=2f;
    /// <summary>寿命のばらつき（割合、短くなる向き）。</summary>
    public float LifetimeJitter=0.4f;
    public float Speed=3f;
    public float SpeedJitter=0.3f;
    /// <summary>横への広がり。0 ならまっすぐ、1 なら 45 度の円すい。</summary>
    public float Spread=0.4f;
    /// <summary>四方へ散る割合。0 なら +U の向き、1 ならどの向きにも同じように出る（はじける粒）。</summary>
    public float Scatter=0f;
    /// <summary>出る範囲（この Entity から見た半分の大きさ、m）。</summary>
    public Vector3 Area=Vector3.Zero;
    /// <summary>出る範囲を、箱でなく丸くする。</summary>
    public bool RoundArea=false;
    /// <summary>元の粒子から受け継ぐ速さの割合。</summary>
    public float Inherit=0.2f;
    /// <summary>下へ引く加速度（m/s²）。負なら浮き上がる。</summary>
    public float Gravity=0f;
    /// <summary>空気の抵抗。大きいほど、風と乱れにすぐ乗る。</summary>
    public float Drag=0.5f;
    /// <summary>風の速さ（m/s、世界の向き）。</summary>
    public Vector3 Wind=Vector3.Zero;
    /// <summary>乱れの強さ（m/s）と細かさ（1/m）、変わる速さ。</summary>
    public float Turbulence=0f;
    public float TurbulenceDetail=0.7f;
    public float TurbulenceSpeed=0.3f;
    /// <summary>引き寄せる点（この Entity から見た場所）と強さ（m/s²）、まわりを回す強さ（m/s²）。</summary>
    public Vector3 Attractor=Vector3.Zero;
    public float Attraction=0f;
    public float Vortex=0f;
    /// <summary>カメラに写っている景色にぶつかるか。</summary>
    public bool Collides=false;
    /// <summary>ぶつかったときに残る速さの割合（はね返りと、面に沿った分）。</summary>
    public float Bounce=0.35f;
    public float Slide=0.8f;
    public float StartSize=0.05f;
    public float EndSize=0.02f;
    /// <summary>速さに合わせて伸ばす長さ（秒）。火花や雨に使う。</summary>
    public float Stretch=0f;
    /// <summary>薄く始まる長さ（寿命に対する割合）。</summary>
    public float FadeIn=0.05f;
    /// <summary>色。煙では反射率、光る粒では <see cref="Brightness"/> を掛けた輝度になる。</summary>
    public Vector3 StartColor=new(1f,0.6f,0.2f);
    public Vector3 EndColor=new(1f,0.15f,0.03f);
    public float StartOpacity=1f;
    public float EndOpacity=1f;
    /// <summary>光る粒の明るさ（nit）。</summary>
    public float Brightness=4000f;
    public uint Seed=1u;
}
public struct GpuParticlesRuntime:IRuntimeComponent<GpuParticles> {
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
public sealed class GpuEffectCollector {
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
        if(this.Fields.Count==0&&this.Volumes.Count==0&&!this.Submitted){ return; }
        this.Submitted=this.Fields.Count+this.Volumes.Count>0;
        this.Ordered.Clear();
        this.Placed.Clear();
        // 元の無い粒子から順に、元が並び終わった粒子を足す。元の名前が見つからない粒子と、元の指し方が輪になった粒子は出さない。
        for(var Added=true;Added;){
            Added=false;
            for(var Index=0;Index<this.Fields.Count;Index++){
                if(this.Placed.Contains(Index)){ continue; }
                var Asked=this.Fields[Index];
                var Field=Asked.Field;
                if(Field.Handoff!=StageParticleHandoff.None){
                    var From=this.FindPlaced(Asked.Source);
                    if(From is not{ }Source){ continue; }
                    var Each=Math.Clamp((int)Field.Settings.Clock.W,1,StageParticleField.MaximumCapacity/Source.Capacity);
                    Field=Field with{ Source=Source.Key,Capacity=Source.Capacity*Each,Settings=Field.Settings with{ Clock=Field.Settings.Clock with{ W=Each } },
                        FirstBorn=Field.FirstBorn%(uint)Each,BornCount=Math.Min(Field.BornCount,(uint)Each) };
                    // 元の粒子と同じ固定点から測る。
                    var Shared=Field.Settings;
                    Shared.AnchorAndCollide=new(Source.Settings.AnchorAndCollide.AsVector3(),Shared.AnchorAndCollide.W);
                    Shared.Shift=Source.Settings.Shift;
                    Field=Field with{ Settings=Shared };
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
        if(Name.Length==0){ return null; }
        foreach(var Field in this.Ordered){
            if(this.Names[Field.Key]==Name){ return Field; }
        }
        return null;
    }
    /// <summary>Entity と種類から作る、組の番号。0 にはならない。</summary>
    internal static ulong KeyOf(Entity Entity,uint Kind)=>(ulong)Entity.Generation<<33^(ulong)(uint)Entity.Index<<1^Kind^1ul<<63;
}
[SystemPhase(SystemPhase.Presentation)]
internal struct GpuEffectsBegin:IWorldSystem {
    public void Update(GpuEffectCollector Collector,ref State State)=>Collector.Clear();
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(GpuEffectsBegin))]
[RunsAfter(typeof(CameraOriginSync))]
[RunsAfter(typeof(JointAttachmentUpdate))]
internal struct GpuParticlesUpdate:ISystem {
    public void Update(Entity Entity,in GpuParticles Particles,ref GpuParticlesRuntime Runtime,GpuEffectCollector Collector,EngineHost Host,ref State State){
        if(Host.Renderer is null||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success
            ||RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var View,out _)!=FixedTransformStatus.Success){ return; }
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
            if(!(Runtime.Anchor-Place).TryToSingle(out Shift)){ Shift=Vector3.Zero; }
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
        static Vector3 Axis(float R,float U,float F){ var Value=new Vector3(R,U,F);return Value.LengthSquared()>1e-12f?Vector3.Normalize(Value):Vector3.Zero; }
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
internal struct GpuEffectsSubmit:IWorldSystem {
    public void Update(GpuEffectCollector Collector,EngineHost Host,ref State State){
        if(Host.Renderer is { } Renderer){ Collector.Submit(Renderer); }
    }
}
