using AIGameEngine.Rendering.Server;
using System.Numerics;
using AIGameEngine.Audio;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Input;
using AIGameEngine.Numerics;
using AIGameEngine.Rendering;
using AIGameEngine.Rendering.View;
using AIGameEngine.Runtime.Physics;
using AIGameEngine.Runtime.Simulation;
using AIGameEngine.World;
using RenderCamera=AIGameEngine.Rendering.View.RenderCamera;
using EcsWorld=AIGameEngine.Entities.World;

namespace AIGameEngine.Runtime.Windows;

/// <summary>
/// ADR-0070 B1：Scene Designerなど、別プロセスのビューのように、ホストが自身で作成せず描画するウィンドウ。
/// ホストはそのウィンドウのメッセージ処理も破棄も行わない。
/// </summary>
internal readonly record struct ExternalRenderSurface(nint Handle,int Width,int Height,bool?UseWarp,object?DeviceOptions);

/// <summary>
/// ADR-0070 B1：Scene Designerのカメラ。ランタイムが適用する場所でシーンのアクティブカメラと置き換わるため、
/// ゲームのカメラと同じカメラ相対経路でビューを描画する。
/// </summary>
public readonly record struct EditorCameraPose(Transform Pose,float FovYRadians,float NearZ,float FarZ);

public readonly record struct AudioSourceSnapshot(
    Entity Entity,Vector3 ListenerRelativePosition,float Volume,
    AudioSpatialMix SpatialMix,bool Loop){
    public float EffectiveGain=>this.Volume*this.SpatialMix.Attenuation;
}

/// <summary>
/// 1つのゲームループが使う、プロセス内ランタイムリソースを所有する。ECS状態はこのコンテキストを借用する。
/// ネイティブウィンドウ、レンダラー、オーディオボイス、ホストリースはコンポーネントに保存しない。
/// </summary>
public sealed partial class EngineHost:IDisposable,IAsyncDisposable,IPhysicsHost{
    private static int DefaultTickRate;
    private static int DefaultPhysicsSubsteps=1;

    /// <summary>ゲームのビルド構成（<c>CgeSimulationTickRate</c>/<c>CgePhysicsSubsteps</c>）から既定レートを設定する。</summary>
    public static void ConfigureSimulationDefaults(int TickRate,int PhysicsSubsteps){
        if(TickRate<=0){throw new ArgumentOutOfRangeException(nameof(TickRate),"TickRate must be positive.");}
        if(PhysicsSubsteps<=0){throw new ArgumentOutOfRangeException(nameof(PhysicsSubsteps),"PhysicsSubsteps must be positive.");}
        DefaultTickRate=TickRate;
        DefaultPhysicsSubsteps=PhysicsSubsteps;
    }

    public bool IsPortable=>RuntimePlatformRegistry.Current.IsPortable;
    public PortableScene PortableScene{get;}=new();
    internal PortableInput LocalPortableControls{get;}=new();
    public PortableInput PortableControls=>RuntimePlatformRegistry.Current.GetPortableControls(this);
    /// <summary>画面の UI を、ゲームとは別の所で描く側へ渡す物。</summary>
    internal ScreenLayerRecorder ScreenLayers{get;}=new();
    /// <summary>画面の UI の出し先。無ければ null。</summary>
    internal IScreenSurface?Screen{get{if(this.IsPortable){return this.ScreenLayers;}return this.Renderer;}}
    /// <summary>指で操作していて、今は触れていない。</summary>
    internal bool IsFingerLifted=>this.IsPortable&&this.PortableControls.IsLifted;
    /// <summary>指で押す場所の長さの下限。画面の画素の数。カーソルなら 0。</summary>
    internal float FingerReach{get{if(this.IsPortable){return this.PortableControls.FingerReach;}return 0f;}}
    /// <summary>ゲームを止める画面が開いている。</summary>
    internal bool IsHeldByScreen{set=>this.PortableControls.IsHeldByScreen=value;}
    private ReferenceFrameGraph FrameGraphStorage=new(ReferenceFrameId.Root);
    private readonly EcsWorld WorldStorage=new();
    private readonly List<AudioSourceSnapshot>AudioSourcesStorage=[];
    private IAudioOutput?AudioOutputStorage;
    private bool Disposed;
    private FixedAffineTransform AudioListenerFrameLocalPose;
    private ReferenceFrameId AudioListenerFrame;
    private Entity AudioListenerEntity;
    private bool HasAudioListener;
    private readonly Dictionary<Entity,int[]>SkinnedMeshIndices=[];
    private readonly Dictionary<Entity,List<int>>RenderObjectsBySource=[];
    private (int MaterialIndex,LogicalScalar CellMeters)[]WorldGridMaterials=[];
    /// <summary>ADR-0078/M0105：レベル読み込み後、レンダラーのオブジェクトをEntitiesに同期させる。<see cref="LevelLoad"/>がレンダラーを構築するまではnull。</summary>
    internal RenderRoster?Roster{get;set;}
    private readonly RenderCameraPreview[]RadialObserverPreviews=new RenderCameraPreview[RenderCameraPreview.MaximumCount];
    private int RadialObserverPreviewCount;
    private bool RadialObserverPreviewsSubmitted;

    internal IRuntimeWindow?Window{get;private set;}
    internal ExternalRenderSurface?ExternalSurface{get;private set;}
    internal EditorCameraPose?EditorCamera{get;private set;}
    private AIGameEngine.Contracts.RenderPreviewEffects EditorEffects=AIGameEngine.Contracts.RenderPreviewEffects.All;
    private FramePixelReader?EditorFrameReader;
    private LiveSyncClient?LiveSync;
    private bool LiveSyncChecked;
    public RenderServer?Renderer{get;private set;}
    public InputServer Input{get;private set;}=new(new InputActionMap([]));
    internal RenderCamera RenderCamera{get;set;}
    internal FixedAffineTransform CameraFrameLocalOrigin{get;private set;}
    internal ReferenceFrameId CameraFrame{get;private set;}=ReferenceFrameId.Root;
    internal ReferenceFrameId PhysicsFrame=>this.Physics.Frame;
    internal bool HasCameraPose{get;private set;}
    public ReferenceFrameGraph ReferenceFrames=>this.FrameGraphStorage;
    public EcsWorld World{
        get{
            ObjectDisposedException.ThrowIf(this.Disposed,this);
            return this.WorldStorage;
        }
    }
    public FixedTickScheduler FixedTicks{get;}
    private readonly int PhysicsSubsteps;
    public State CreateState(){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        var State=new State(this.WorldStorage);
        State.SetSimulationTiming(0,this.FixedTicks.TickRate,SystemPhase.FixedSimulation);
        return State;
    }

    private void RequireOwnedState(ref State State){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(!ReferenceEquals(State.World,this.WorldStorage)){
            throw new ArgumentException("The state belongs to a different engine host.",nameof(State));
        }
    }

    /// <summary>初回の固定更新前に軌道を設定し、参照枠の次のティックから開始する。</summary>
    public void ConfigureOrbitalTimeline(OrbitalTimeline Timeline,ReadOnlySpan<OrbitalTerrainBinding> Bindings,ref State State){
        this.RequireOwnedState(ref State);
        ArgumentNullException.ThrowIfNull(Timeline);
        if(State.FixedTick!=0||State.ExecutionMode!=EngineExecutionMode.Runtime){
            throw new InvalidOperationException("Configure the orbital timeline before the first runtime tick.");
        }
        if(Timeline.LocalTicksPerSecond!=State.FixedTickRate||State.FixedTickRate!=this.FixedTicks.TickRate){
            throw new ArgumentException("The orbital timeline and the runtime must use the same fixed tick rate.",nameof(Timeline));
        }
        ulong FirstTick=checked(this.FrameSnapshot.Tick+1);
        this.Physics.ConfigureOrbitalTimeline(this.ReferenceFrames,Timeline,Bindings);
        State.SetSimulationTiming(FirstTick,this.FixedTicks.TickRate,SystemPhase.FixedSimulation);
        this.FixedTicks.Reset();
    }

    /// <summary>現在の軌道、参照枠、永続ECS状態を確定ティックで保存する。</summary>
    public byte[] CaptureOrbitalCheckpoint(ref State State,string EventHash){
        this.RequireOwnedState(ref State);
        return this.Physics.CaptureOrbitalCheckpoint(ref State,EventHash);
    }

    /// <summary>基礎セルを読み込んだ新規ホストに保存状態を適用し、次の固定ティックから再開する。</summary>
    public OrbitalSimulationRestoreStatus RestoreOrbitalCheckpoint(ReadOnlySpan<byte> Artifact,ref State State){
        this.RequireOwnedState(ref State);
        if(State.FixedTickRate!=this.FixedTicks.TickRate){return OrbitalSimulationRestoreStatus.IncompatibleTiming;}
        var Status=this.Physics.RestoreOrbitalCheckpoint(Artifact,ref State,out var Graph);
        if(Status==OrbitalSimulationRestoreStatus.Success){
            this.FrameGraphStorage=Graph!;
            this.FixedTicks.Reset();
        }
        return Status;
    }
    public WorldCellStreamingService?WorldStreaming{get;private set;}
    public ReferenceFrameSnapshot FrameSnapshot=>this.FrameGraphStorage.Current;
    public IReadOnlyList<AudioSourceSnapshot>AudioSources=>this.AudioSourcesStorage;
    public AudioMixer Audio=>this.EnsureAudioOutput().Mixer;
    private Audio?SoundStorage;
    /// <summary>ゲームコードが効果音を鳴らす入口(ADR-0077)。System の引数に <c>Audio</c> と書くと、これが渡される。</summary>
    public Audio Sound=>this.SoundStorage??=new Audio(this);
    private Localization?TextsStorage;
    /// <summary>言語ごとの文を引く入口。System の引数に <c>Localization</c> と書くと、これが渡される。</summary>
    public Localization Texts=>this.TextsStorage??=new Localization(ScreenUi.ReadBesideTheGame);
    private Hud?HudStorage;
    /// <summary>画面に出す情報の入口(ADR-0077)。System の引数に <c>Hud</c> と書くと、これが渡される。</summary>
    public Hud Hud=>this.HudStorage??=new Hud(this);
    internal void SetWindowTitle(string Title)=>this.Window?.SetTitle(Title);
    private ScreenUi?UiStorage;
    /// <summary>画面に文字と画像を出す入口(ADR-0078/M0104)。System の引数に <c>ScreenUi</c> と書くと、これが渡される。</summary>
    public ScreenUi Ui=>this.UiStorage??=new ScreenUi(this);

    private ScreenPanels?PanelsStorage;
    /// <summary>世界の中に置く画面（看板や操作盤）に、画面 UI の文字と画像を出す入口。</summary>
    public ScreenPanels Panels=>this.PanelsStorage??=new ScreenPanels(this);

    private SurfaceCanvases?CanvasesStorage;
    /// <summary>材質の計算で、画像へ絵を描く入口。水面の高さや、足跡、塗った跡のように、前の絵に描き足していく物に使う。</summary>
    public SurfaceCanvases Canvases=>this.CanvasesStorage??=new SurfaceCanvases(this);

    private ScreenMaterials?ScreenMaterialsStorage;
    /// <summary>後処理の箱に書いた、画面全体に掛ける材質。</summary>
    internal ScreenMaterials ScreenMaterials=>this.ScreenMaterialsStorage??=new ScreenMaterials();

    private GpuComputes?ComputeStorage;
    /// <summary>GPU の計算（<c>.cgecompute</c>）を動かす入口。大きな格子の計算など、見た目だけに使う重い計算に使う。</summary>
    public GpuComputes Compute=>this.ComputeStorage??=new GpuComputes(this);

    private InstancedMeshes?InstancedMeshesStorage;
    /// <summary>同じメッシュを大勢まとめて描く入口。</summary>
    public InstancedMeshes InstancedMeshes=>this.InstancedMeshesStorage??=new InstancedMeshes(this);

    private TextInput?TextInputStorage;
    /// <summary>文字の入力（日本語などの変換を含む）。</summary>
    public TextInput TextInput=>this.TextInputStorage??=new TextInput(this);
    /// <summary>このフレームに集まった画面 UI をレンダラーへ渡す。何も無ければ画面レイヤーは設定しない(そのフレームは UI を描かない)。</summary>
    internal void SubmitScreenUi(SurfaceTextures Textures){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        this.ScreenLayerFingerprint=0;
        if(this.UiStorage is not {}Ui||this.Screen is not {}Surface){return;}
        Ui.Surfaces=Textures;
        if(Ui.Build(Surface.SurfaceWidth,Surface.SurfaceHeight,out var Vertices,out var Batches)){
            Surface.SetScreenLayer(Vertices,Batches);
            if(this.Automation is not null){this.ScreenLayerFingerprint=ScreenUi.Fingerprint(Vertices);}
        }
    }
    /// <summary>自動検証が読む、このフレームの画面レイヤーの頂点の指紋(UI が無いフレームは 0)。</summary>
    internal ulong ScreenLayerFingerprint{get;private set;}
    private Picking?PickingStorage;
    /// <summary>ポインターの下の物を求める入口(ADR-0077)。System の引数に <c>Picking</c> と書くと、これが渡される。</summary>
    public Picking Picking=>this.PickingStorage??=new Picking(this);
    /// <summary>
    /// このフレームのポインター。自動検証の <c>CGE_AUTOMATION_CURSOR</c> があればそれ、なければウィンドウ上の実際のカーソル。
    /// ウィンドウが無い、領域の外にある、自動検証で場所を決めていないときは <c>Inside</c> が false。
    /// </summary>
    public AIGameEngine.Input.Pointer Cursor{
        get{
            if(this.Automation?.ScriptedCursor is {}Scripted){return new AIGameEngine.Input.Pointer(Scripted.X,Scripted.Y,true);}
            if(this.IsPortable){return this.PortableControls.Cursor;}
            if(this.Window is not {}Surface||Surface.ClientWidth<=0||Surface.ClientHeight<=0||!Surface.TryGetCursorClient(out var X,out var Y)){return default;}
            var Inside=X>=0&&Y>=0&&X<Surface.ClientWidth&&Y<Surface.ClientHeight;
            return new AIGameEngine.Input.Pointer(X/(float)Surface.ClientWidth,Y/(float)Surface.ClientHeight,Inside);
        }
    }
    /// <summary>
    /// カメラからポインター(クライアント領域の割合)を通る光線を物理のフレームで返す。カメラが無い、カメラが物理と別の
    /// 参照フレームにある、数値が収まらないときは false。
    /// </summary>
    internal bool TryPointerRay(float X,float Y,out PhysicsRay Ray){
        Ray=default;
        if(!this.HasCameraPose||this.CameraFrame!=this.Physics.Frame){return false;}
        float Aspect;
        float Fov;
        float OrthographicSize;
        if(this.IsPortable){
            Aspect=this.PortableControls.AspectRatio;
            Fov=this.PortableScene.FovYRadians;
            OrthographicSize=this.PortableScene.OrthographicSize;
            var Pixel=this.PortableScene.PixelLook;
            if(Pixel.IsEnabled){
                // 粗く描くときは、拡大した四角の中だけが画面。Web では描く大きさがそのまま渡るので、変わらない。
                var(SurfaceWidth,SurfaceHeight)=this.PortableControls.Surface;
                if(SurfaceWidth<=0||SurfaceHeight<=0){return false;}
                var Layout=PixelLook.Layout(SurfaceWidth,SurfaceHeight,Pixel.Width,Pixel.Height);
                if(!PixelLook.TryToPixel(Layout,X*SurfaceWidth,Y*SurfaceHeight,out var PixelX,out var PixelY)){return false;}
                X=PixelX/Pixel.Width;
                Y=PixelY/Pixel.Height;
                Aspect=Pixel.Width/(float)Pixel.Height;
            }
        }else{
            var Width=this.Window?.ClientWidth??0;
            var Height=this.Window?.ClientHeight??0;
            if(this.Window is null&&this.Renderer is {}Surface){
                Width=Surface.SurfaceWidth;
                Height=Surface.SurfaceHeight;
            }
            if(Width<=0||Height<=0){return false;}
            Aspect=Width/(float)Height;
            var Pixel=new PixelLookSettings(this.RenderCamera.PixelWidth,this.RenderCamera.PixelHeight,this.RenderCamera.PixelColorLevels);
            if(Pixel.IsEnabled){
                // 粗く描くときは、拡大した四角の中だけが画面。余白を指したときは、光線を作らない。
                var Layout=PixelLook.Layout(Width,Height,Pixel.Width,Pixel.Height);
                if(!PixelLook.TryToPixel(Layout,X*Width,Y*Height,out var PixelX,out var PixelY)){return false;}
                X=PixelX/Pixel.Width;
                Y=PixelY/Pixel.Height;
                Aspect=Pixel.Width/(float)Pixel.Height;
            }
            Fov=this.RenderCamera.FovYRadians;
            OrthographicSize=0f;
            if(this.RenderCamera.Orthographic){OrthographicSize=this.RenderCamera.OrthographicSize;}
        }
        return global::AIGameEngine.Runtime.Windows.Picking.TryCreateRay(this.CameraFrameLocalOrigin.Logical,Fov,Aspect,OrthographicSize,X,Y,out Ray);
    }
    /// <summary>M0096 G：物理とキャラクターのシステムが<see cref="IPhysicsHost"/>経由でアクセスする物理ドメイン。</summary>
    public PhysicsDomainRegistry Physics{get;}
    public IReadOnlyPhysicsWorld PhysicsWorld=>this.Physics.Active.World;
    public PhysicsCommands PhysicsCommands=>this.Physics.Active.Commands;
    public PhysicsCachePlaybackState PhysicsCacheState=>this.Physics.Active.CacheState;

    public EngineHost(){
        this.FixedTicks=DefaultTickRate>0?new FixedTickScheduler(DefaultTickRate):new FixedTickScheduler();
        this.PhysicsSubsteps=DefaultPhysicsSubsteps;
        this.Physics=new PhysicsDomainRegistry(Frame=>this.FrameSnapshot.Contains(Frame)){Substeps=this.PhysicsSubsteps,FrameSnapshots=()=>this.FrameSnapshot};
    }

    private const string SubstepCacheDomainPrefix="physics-substeps-";
    private const string FrameCacheDomainPrefix="physics-frame-";
    private string PhysicsCacheDomain{
        get{
            var Frame=this.Physics.Frame;
            var Substeps=this.Physics.GetSubstepRange(Frame);
            if(Substeps.IsAdaptive){
                return Frame==ReferenceFrameId.Root
                    ?FormattableString.Invariant($"{SubstepCacheDomainPrefix}adaptive-{Substeps.Minimum}-{Substeps.Maximum}")
                    :FormattableString.Invariant($"{FrameCacheDomainPrefix}{Frame}-substeps-adaptive-{Substeps.Minimum}-{Substeps.Maximum}");
            }
            if(Frame==ReferenceFrameId.Root){
                return Substeps.Minimum==1?"physics":FormattableString.Invariant($"{SubstepCacheDomainPrefix}{Substeps.Minimum}");
            }
            return FormattableString.Invariant($"{FrameCacheDomainPrefix}{Frame}-substeps-{Substeps.Minimum}");
        }
    }
    public SimulationCacheIdentity CreatePhysicsCacheIdentity(string DependencyHash)=>new(
        this.PhysicsCacheDomain,LogicalNumeric.CacheProfileId,this.FixedTicks.TickRate,DependencyHash,PhysicsCacheSerializer.SchemaVersion);

    public bool TryLoadPhysicsCache(
        Stream Input,in SimulationCacheIdentity Identity,bool AllowRealtimeHandoff,out string Error){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(!this.MatchesPhysicsCacheProfile(Identity,out Error)){return false;}
        return this.Physics.Active.TryLoadCache(Input,Identity,AllowRealtimeHandoff,out Error);
    }

    private bool MatchesPhysicsCacheProfile(in SimulationCacheIdentity Identity,out string Error){
        if(Identity.TickRate!=this.FixedTicks.TickRate){
            Error="The physics cache tick rate does not match the game simulation tick rate.";
            return false;
        }
        if((this.Physics.Frame!=ReferenceFrameId.Root||this.Physics.GetSubstepRange(this.Physics.Frame).Maximum!=1
            ||Identity.Domain?.StartsWith(SubstepCacheDomainPrefix,StringComparison.Ordinal)==true
            ||Identity.Domain?.StartsWith(FrameCacheDomainPrefix,StringComparison.Ordinal)==true)
            &&!string.Equals(Identity.Domain,this.PhysicsCacheDomain,StringComparison.Ordinal)){
            Error="The physics cache reference frame or substep count does not match the game configuration.";
            return false;
        }
        Error=string.Empty;
        return true;
    }

    public bool TryHandoffPhysicsCache(ulong NextTick){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        return this.Physics.Active.TryHandoffCache(NextTick);
    }

    /// <summary>ホスト所有のサイズ上限付き作業領域を使い、完了した固定ティックを1つストリーミングする。</summary>
    public void WritePhysicsCacheFrame(PhysicsCacheStreamWriter Writer,ulong CompletedTick){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        ArgumentNullException.ThrowIfNull(Writer);
        if(!this.MatchesPhysicsCacheProfile(Writer.Identity,out var Error)){throw new InvalidOperationException(Error);}
        this.Physics.Active.WriteCacheFrame(Writer,CompletedTick);
    }

    public void OwnWorldStreaming(WorldCellStreamingService Streaming){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        ArgumentNullException.ThrowIfNull(Streaming);
        if(this.WorldStreaming is not null&&!ReferenceEquals(this.WorldStreaming,Streaming)){
            throw new InvalidOperationException("EngineHost already owns a world streaming service.");
        }
        this.WorldStreaming=Streaming;
    }

    public void SetPhysicsFrame(ReferenceFrameId Frame){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        this.Physics.SetFrame(Frame);
    }

    public IReadOnlyPhysicsWorld GetPhysicsWorld(ReferenceFrameId Frame)=>this.Physics.World(Frame);

    /// <summary>完了したティックの剛体を、同じ時刻の固定された物理領域へ移す。</summary>
    public bool TryTransferRigidBody(Entity Entity,ReferenceFrameId Destination,out string Error){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(this.World.Commands.IsSystemExecuting){
            Error="A rigid body can be transferred only between completed ECS ticks.";
            return false;
        }
        if(!this.World.TryGetComponent(Entity,out Transform Transform)||Transform.Scale!=Logical.Vector3.One
            ||!this.World.TryGetComponent(Entity,out PhysicsRotation Rotation)
            ||!this.World.TryGetComponent(Entity,out PhysicsVelocity _)
            ||!this.World.TryGetComponent(Entity,out RigidBody _)){
            Error="The entity needs a unit-scale transform and its ECS rigid-body components.";
            return false;
        }
        if(this.World.TryGetComponent(Entity,out Parent Parent)&&this.World.IsAlive(Parent.Value)){
            Error="A parented body needs a hierarchy transfer.";
            return false;
        }
        for(int Index=0;Index<this.World.EntityArchetypeIndices.Count;Index++){
            var Child=this.World.EntityArchetypeIndices.GetRefUnchecked(Index).Entity;
            if(this.World.TryGetComponent(Child,out Parent ChildParent)&&ChildParent.Value==Entity){
                Error="A body with children needs a hierarchy transfer.";
                return false;
            }
        }
        if(!this.Physics.TryGetSimulatedDomain(Transform.Frame,out var Source)
            ||!this.Physics.TryGetSimulatedDomain(Destination,out var Target)
            ||Source.CacheState is not (PhysicsCachePlaybackState.Stopped or PhysicsCachePlaybackState.HandedOffToRealtime)
            ||Target.CacheState is not (PhysicsCachePlaybackState.Stopped or PhysicsCachePlaybackState.HandedOffToRealtime)){
            Error="Both domains must be synchronized and free of active physics cache playback.";
            return false;
        }
        var Frames=this.FrameSnapshot;
        var AuthoredRotation=Transform.Rotation;
        if(!Frames.TryTransformRigidPoint(Transform.Position,Transform.Frame,Destination,out _,out var FrameRotation)
            ||FrameRotation!=LogicalQuaternion.Identity
                &&(!LogicalQuaternion.TryMultiply(FrameRotation,AuthoredRotation,out AuthoredRotation)
                    ||!AuthoredRotation.TryNormalize(out AuthoredRotation))){
            Error="The ECS transform cannot be represented in the destination rigid reference frame.";
            return false;
        }
        if(!Source.MutableWorld.TryTransferRigidBody(Entity,Target.MutableWorld,Frames,Transform.Frame,Destination,
            out var Transferred,out Error)){return false;}
        Transform.Frame=Destination;
        Transform.Position=Transferred.Position;
        Transform.Rotation=AuthoredRotation;
        Rotation.Value=Transferred.Rotation;
        this.World.TrySetComponent(Entity,Transform);
        this.World.TrySetComponent(Entity,Rotation);
        this.World.TrySetComponent(Entity,Transferred.Velocity);
        return true;
    }

    public bool TryGetPhysicsSyncFailure(Entity Entity,out PhysicsFaultType Failure){
        if(this.Physics.TryGetGravityFailure(Entity,out Failure)){return true;}
        if(this.World.TryGetComponent(Entity,out Transform Transform)
            &&this.Physics.TryGetSimulatedDomain(Transform.Frame,out var Domain)){
            return Domain.TryGetSyncFailure(Entity,out Failure);
        }
        return this.Physics.Active.TryGetSyncFailure(Entity,out Failure);
    }
    internal PhysicsDomainRuntime ActivePhysicsDomain=>this.Physics.Active;
    internal IAudioOutput EnsureAudioOutput(){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        return this.AudioOutputStorage??=RuntimePlatformRegistry.Current.CreateAudioOutput();
    }
    internal IAudioStreamOutput?AudioStreamOutput=>this.EnsureAudioOutput().StreamOutput;
    internal int AudioOutputTracksStarted=>this.AudioOutputStorage?.TracksStarted??0;
    internal void BeginAudioTracks()=>this.AudioOutputStorage?.BeginTracks();
    internal void EndAudioTracks()=>this.AudioOutputStorage?.EndTracks();
    /// <summary>効果音を1回鳴らす。音の装置はここで初めて作る。</summary>
    internal bool PlayOneShot(PcmClip Clip,float Gain,float Pan)=>this.EnsureAudioOutput().PlayOneShot(Clip,Gain,Pan);

    public void SetInput(InputServer Input){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        this.Input=Input??throw new ArgumentNullException(nameof(Input));
    }

    /// <summary>ホストのウィンドウを閉じ、外部の描画先を忘れる。</summary>
    private void DisposeWindow(){
        try{this.Window?.Dispose();}
        finally{
            this.Window=null;
            this.ExternalSurface=null;
        }
    }

    public void Dispose(){
        if(this.Disposed){return;}
        this.StopRumble();
        this.LiveSync?.Dispose();
        this.LiveSync=null;
        this.Disposed=true;
        try{
            this.WorldStreaming?.DisposeAsync().AsTask().GetAwaiter().GetResult();
            this.AudioOutputStorage?.Dispose();
        }finally{
            this.DisposeOwnedResources();
        }
    }

    public async ValueTask DisposeAsync(){
        if(this.Disposed){return;}
        this.StopRumble();
        this.LiveSync?.Dispose();
        this.LiveSync=null;
        this.Disposed=true;
        try{
            if(this.WorldStreaming is not null){
                await this.WorldStreaming.DisposeAsync().ConfigureAwait(false);
            }
            this.AudioOutputStorage?.Dispose();
        }finally{
            this.DisposeOwnedResources();
        }
    }

    private void DisposeOwnedResources(){
        this.WorldStreaming=null;
        this.AudioOutputStorage=null;
        try{
            this.Physics.Dispose();
        }finally{
            try{this.Renderer?.Dispose();}
            finally{
                this.Renderer=null;
                try{this.DisposeWindow();}
                finally{
                    this.EditorCamera=null;
                    this.HasCameraPose=false;
                    this.HasAudioListener=false;
                    this.AudioSourcesStorage.Clear();
                    this.FixedTicks.Reset();
                }
            }
        }
    }
}
