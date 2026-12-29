using CSharpGameEngine.Rendering.Server;
using System.Numerics;
using CSharpGameEngine.Audio;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Input;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.View;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Simulation;
using CSharpGameEngine.World;
using RenderCamera=CSharpGameEngine.Rendering.View.RenderCamera;
using EcsWorld=CSharpGameEngine.Entities.World;
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
using CSharpGameEngine.Audio.XAudio2;
using CSharpGameEngine.Graphics.D3D12;
using CSharpGameEngine.Platform.Windows;
#endif

namespace CSharpGameEngine.Runtime.Windows;

#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
/// <summary>
/// ADR-0070 B1：Scene Designerなど、別プロセスのビューのように、ホストが自身で作成せず描画するウィンドウ。
/// ホストはそのウィンドウのメッセージ処理も破棄も行わない。
/// </summary>
internal readonly record struct ExternalRenderSurface(nint Handle,int Width,int Height,GraphicsDeviceOptions DeviceOptions);
#endif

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
public sealed partial class EngineHost:IDisposable,IPhysicsHost {
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
    internal PortableScene PortableScene { get; }=new();
#if CGE_PLATFORM_ANDROID
    internal PortableInput PortableControls=>CSharpGameEngine.Runtime.Android.AndroidGameHost.Input;
#else
    internal PortableInput PortableControls { get; }=new();
#endif
    /// <summary>画面の UI を、ゲームとは別の所で描く側へ渡す物。</summary>
    internal ScreenLayerRecorder ScreenLayers { get; }=new();
    /// <summary>画面の UI の出し先。無ければ null。</summary>
    internal IScreenSurface?Screen=>this.ScreenLayers;
    /// <summary>指で操作していて、今は触れていない。</summary>
    internal bool IsFingerLifted=>this.PortableControls.IsLifted;
    /// <summary>指で押す場所の長さの下限。画面の画素の数。カーソルなら 0。</summary>
    internal float FingerReach=>this.PortableControls.FingerReach;
    /// <summary>ゲームを止める画面が開いている。</summary>
    internal bool IsHeldByScreen{ set=>this.PortableControls.IsHeldByScreen=value; }
#else
    internal IScreenSurface?Screen=>this.Renderer;
    internal bool IsFingerLifted=>false;
    internal float FingerReach=>0f;
    internal bool IsHeldByScreen{ set{} }
#endif
    private ReferenceFrameGraph FrameGraphStorage=new(ReferenceFrameId.Root);
    private readonly WorldOwner WorldStorage=new();
    private readonly List<AudioSourceSnapshot>AudioSourcesStorage=[];
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
    /// <summary>ADR-0101 段階1：Android にはまだ音の出口が無い。ミキサーはどこにもつながず、鳴らす要求は捨てる。</summary>
    private readonly AudioMixer SilentMixer=new(AudioMixFormat.Default);
#else
    private AudioDeviceServer?AudioDevice;
#endif
    private bool Disposed;
    private FixedAffineTransform AudioListenerFrameLocalPose;
    private ReferenceFrameId AudioListenerFrame;
    private Entity AudioListenerEntity;
    private bool HasAudioListener;
    private readonly Dictionary<Entity,int[]>SkinnedMeshIndices=[];
    private readonly Dictionary<Entity,List<int>>RenderObjectsBySource=[];
    private (int MaterialIndex,LogicalScalar CellMeters)[]WorldGridMaterials=[];
    /// <summary>ADR-0078/M0105：レベル読み込み後、レンダラーのオブジェクトをEntitiesに同期させる。<see cref="LevelLoad"/>がレンダラーを構築するまではnull。</summary>
    internal RenderRoster?Roster { get;set;}
    private readonly RenderCameraPreview[]RadialObserverPreviews=new RenderCameraPreview[RenderCameraPreview.MaximumCount];
    private int RadialObserverPreviewCount;
    private bool RadialObserverPreviewsSubmitted;

#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
    internal Win32Window?Window { get;private set; }
    internal ExternalRenderSurface?ExternalSurface { get;private set; }
#endif
    internal EditorCameraPose?EditorCamera { get;private set; }
    private CSharpGameEngine.Contracts.RenderPreviewEffects EditorEffects=CSharpGameEngine.Contracts.RenderPreviewEffects.All;
    private FramePixelReader?EditorFrameReader;
    internal RenderServer?Renderer { get;private set; }
    internal InputServer Input { get;private set; }=new(new InputActionMap([]));
    internal RenderCamera RenderCamera { get;set; }
    internal FixedAffineTransform CameraFrameLocalOrigin { get;private set; }
    internal ReferenceFrameId CameraFrame { get;private set; }=ReferenceFrameId.Root;
    internal ReferenceFrameId PhysicsFrame=>this.Physics.Frame;
    internal bool HasCameraPose { get;private set; }
    public ReferenceFrameGraph ReferenceFrames=>this.FrameGraphStorage;
    public ref EcsWorld World=>ref this.WorldStorage.World;
#if CGE_CONFIGURED_SIMULATION_RATE
    public FixedTickScheduler FixedTicks { get; }=new(SimulationBuildProfile.TickRate);
    private const int PhysicsSubsteps=SimulationBuildProfile.PhysicsSubsteps;
#else
    public FixedTickScheduler FixedTicks { get; }=new();
    private const int PhysicsSubsteps=1;
#endif
    public State CreateState(){
        var State=this.WorldStorage.CreateState();
        State.SetSimulationTiming(0,this.FixedTicks.TickRate,SystemPhase.FixedSimulation);
        return State;
    }

    private void RequireOwnedState(ref State State){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(!System.Runtime.CompilerServices.Unsafe.AreSame(ref State.World,ref this.World)){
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
    public WorldCellStreamingService?WorldStreaming { get;private set; }
    public ReferenceFrameSnapshot FrameSnapshot=>this.FrameGraphStorage.Current;
    public IReadOnlyList<AudioSourceSnapshot>AudioSources=>this.AudioSourcesStorage;
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
    public AudioMixer Audio=>this.SilentMixer;
#else
    public AudioMixer Audio=>this.EnsureAudioDevice().Mixer;
#endif
    private Audio?SoundStorage;
    /// <summary>ゲームコードが効果音を鳴らす入口(ADR-0077)。System の引数に <c>Audio</c> と書くと、これが渡される。</summary>
    public Audio Sound=>this.SoundStorage??=new Audio(this);
    private Localization?TextsStorage;
    /// <summary>言語ごとの文を引く入口。System の引数に <c>Localization</c> と書くと、これが渡される。</summary>
    public Localization Texts=>this.TextsStorage??=new Localization(ScreenUi.ReadBesideTheGame);
    private Hud?HudStorage;
    /// <summary>画面に出す情報の入口(ADR-0077)。System の引数に <c>Hud</c> と書くと、これが渡される。</summary>
    public Hud Hud=>this.HudStorage??=new Hud(this);
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
    internal void SetWindowTitle(string Title){}
#else
    internal void SetWindowTitle(string Title)=>this.Window?.SetTitle(Title);
#endif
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
        if(this.UiStorage is not { }Ui||this.Screen is not { }Surface){ return; }
        Ui.Surfaces=Textures;
        if(Ui.Build(Surface.SurfaceWidth,Surface.SurfaceHeight,out var Vertices,out var Batches)){
            Surface.SetScreenLayer(Vertices,Batches);
            if(this.Automation is not null){ this.ScreenLayerFingerprint=ScreenUi.Fingerprint(Vertices); }
        }
    }
    /// <summary>自動検証が読む、このフレームの画面レイヤーの頂点の指紋(UI が無いフレームは 0)。</summary>
    internal ulong ScreenLayerFingerprint { get;private set; }
    private Picking?PickingStorage;
    /// <summary>ポインターの下の物を求める入口(ADR-0077)。System の引数に <c>Picking</c> と書くと、これが渡される。</summary>
    public Picking Picking=>this.PickingStorage??=new Picking(this);
    /// <summary>
    /// このフレームのポインター。自動検証の <c>CGE_AUTOMATION_CURSOR</c> があればそれ、なければウィンドウ上の実際のカーソル。
    /// ウィンドウが無い、領域の外にある、自動検証で場所を決めていないときは <c>Inside</c> が false。
    /// </summary>
    public CSharpGameEngine.Input.Pointer Cursor{
        get{
            if(this.Automation?.ScriptedCursor is { }Scripted){ return new CSharpGameEngine.Input.Pointer(Scripted.X,Scripted.Y,true); }
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
            return this.PortableControls.Cursor;
#else
            if(this.Window is not { }Surface||Surface.ClientWidth<=0||Surface.ClientHeight<=0||!Surface.TryGetCursorClient(out var X,out var Y)){ return default; }
            var Inside=X>=0&&Y>=0&&X<Surface.ClientWidth&&Y<Surface.ClientHeight;
            return new CSharpGameEngine.Input.Pointer(X/(float)Surface.ClientWidth,Y/(float)Surface.ClientHeight,Inside);
#endif
        }
    }
    /// <summary>
    /// カメラからポインター(クライアント領域の割合)を通る光線を物理のフレームで返す。カメラが無い、カメラが物理と別の
    /// 参照フレームにある、数値が収まらないときは false。
    /// </summary>
    internal bool TryPointerRay(float X,float Y,out PhysicsRay Ray){
        Ray=default;
        if(!this.HasCameraPose||this.CameraFrame!=this.Physics.Frame){ return false; }
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
        var Aspect=this.PortableControls.AspectRatio;
        var Fov=this.PortableScene.FovYRadians;
        var OrthographicSize=this.PortableScene.OrthographicSize;
        var Pixel=this.PortableScene.PixelLook;
        if(Pixel.IsEnabled){
            // 粗く描くときは、拡大した四角の中だけが画面。
            var(SurfaceWidth,SurfaceHeight)=this.PortableControls.Surface;
            if(SurfaceWidth<=0||SurfaceHeight<=0){ return false; }
            var Layout=PixelLook.Layout(SurfaceWidth,SurfaceHeight,Pixel.Width,Pixel.Height);
            if(!PixelLook.TryToPixel(Layout,X*SurfaceWidth,Y*SurfaceHeight,out var PixelX,out var PixelY)){ return false; }
            X=PixelX/Pixel.Width;
            Y=PixelY/Pixel.Height;
            Aspect=Pixel.Width/(float)Pixel.Height;
        }
#else
        var Width=this.Window?.ClientWidth??0;
        var Height=this.Window?.ClientHeight??0;
        if(this.Window is null&&this.Renderer is { }Surface){
            Width=Surface.SurfaceWidth;
            Height=Surface.SurfaceHeight;
        }
        if(Width<=0||Height<=0){ return false; }
        var Aspect=Width/(float)Height;
        var Pixel=new PixelLookSettings(this.RenderCamera.PixelWidth,this.RenderCamera.PixelHeight,this.RenderCamera.PixelColorLevels);
        if(Pixel.IsEnabled){
            // 粗く描くときは、拡大した四角の中だけが画面。余白を指したときは、光線を作らない。
            var Layout=PixelLook.Layout(Width,Height,Pixel.Width,Pixel.Height);
            if(!PixelLook.TryToPixel(Layout,X*Width,Y*Height,out var PixelX,out var PixelY)){ return false; }
            X=PixelX/Pixel.Width;
            Y=PixelY/Pixel.Height;
            Aspect=Pixel.Width/(float)Pixel.Height;
        }
        var Fov=this.RenderCamera.FovYRadians;
        var OrthographicSize=0f;
        if(this.RenderCamera.Orthographic){ OrthographicSize=this.RenderCamera.OrthographicSize; }
#endif
        return Picking.TryCreateRay(this.CameraFrameLocalOrigin.Logical,Fov,Aspect,OrthographicSize,X,Y,out Ray);
    }
    /// <summary>M0096 G：物理とキャラクターのシステムが<see cref="IPhysicsHost"/>経由でアクセスする物理ドメイン。</summary>
    public PhysicsDomainRegistry Physics { get; }
    public IReadOnlyPhysicsWorld PhysicsWorld=>this.Physics.Active.World;
    public PhysicsCommands PhysicsCommands=>this.Physics.Active.Commands;
    public PhysicsCachePlaybackState PhysicsCacheState=>this.Physics.Active.CacheState;

    public EngineHost(){
        this.Physics=new PhysicsDomainRegistry(Frame=>this.FrameSnapshot.Contains(Frame)) {Substeps=PhysicsSubsteps,FrameSnapshots=()=>this.FrameSnapshot};
    }

    private const string SubstepCacheDomainPrefix="physics-substeps-";
    private const string FrameCacheDomainPrefix="physics-frame-";
    private string PhysicsCacheDomain{
        get {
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
    internal SimulationCacheIdentity CreatePhysicsCacheIdentity(string DependencyHash)=>new(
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
            out var Transferred,out Error)){ return false; }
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
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
#if CGE_PLATFORM_ANDROID
    private readonly global::CSharpGameEngine.Runtime.Android.AndroidGameAudio PortableAudio=new();
#else
    private readonly global::CSharpGameEngine.Runtime.Browser.BrowserGameAudio PortableAudio=new();
#endif
    internal bool PlayOneShot(PcmClip Clip,float Gain,float Pan){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        return this.PortableAudio.Play(Clip,Gain,Pan);
    }
#else
    internal AudioDeviceServer EnsureAudioDevice(){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        return this.AudioDevice??=new AudioDeviceServer(AllowSilentFallback:true);
    }
    /// <summary>効果音を1回鳴らす。音の装置はここで初めて作る。</summary>
    internal bool PlayOneShot(PcmClip Clip,float Gain,float Pan)=>this.EnsureAudioDevice().PlayOneShot(Clip,Gain,Pan);
#endif

    public void SetInput(InputServer Input){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        this.Input=Input??throw new ArgumentNullException(nameof(Input));
    }

#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
    /// <summary>
    /// ホスト自身のウィンドウではなく、<paramref name="Handle"/>へ描画する。
    /// 最初のフレームより前に呼び出すこと。以後、レベルはこのサーフェスへ読み込まれ、入力は読み取られない。
    /// </summary>
    public void UseExternalSurface(nint Handle,int Width,int Height,GraphicsDeviceOptions DeviceOptions){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        ArgumentNullException.ThrowIfNull(DeviceOptions);
        if(Handle==0){ throw new ArgumentException("The surface handle is null.",nameof(Handle)); }
        if(this.Window is not null||this.Renderer is not null){
            throw new InvalidOperationException("The external surface must be set before the level loads.");
        }
        this.ExternalSurface=new ExternalRenderSurface(Handle,Width,Height,DeviceOptions);
    }

    public void ResizeExternalSurface(int Width,int Height){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(this.ExternalSurface is not { }Surface){
            throw new InvalidOperationException("The host does not render into an external surface.");
        }
        this.ExternalSurface=Surface with { Width=Width,Height=Height };
        this.Renderer?.Resize(Width,Height);
    }
#endif

    public void SetEditorCamera(in EditorCameraPose Camera){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        this.EditorCamera=Camera;
    }

    public void ClearEditorCamera()=>this.EditorCamera=null;

    /// <summary>編集画面で見せる効果を選ぶ。シーンの Component は変えない。</summary>
    public void SetEditorEffects(CSharpGameEngine.Contracts.RenderPreviewEffects Effects){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        this.EditorEffects=Effects;
    }

    /// <summary>
    /// 毎コマの画素を、すき間のない RGBA で <paramref name="Destination"/> へ書く。入りきらない大きさのコマは例外にする。
    /// 書き込み先は、このホストを破棄するまで有効でなければならない。
    /// </summary>
    public unsafe void SetEditorImage(nint Destination,long Capacity){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        this.EditorFrameReader=(Pixels,Width,Height,RowPitch,FramesAgo)=>{
            var Row=Width*4;
            if((long)Row*Height>Capacity){ throw new InvalidOperationException("The frame does not fit in the editor image."); }
            if(Row==RowPitch){
                Pixels[..(Row*Height)].CopyTo(new Span<byte>((byte*)Destination,Row*Height));
            } else {
                for(var Y=0;Y<Height;Y++){
                    Pixels.Slice(Y*RowPitch,Row).CopyTo(new Span<byte>((byte*)Destination+(long)Y*Row,Row));
                }
            }
            this.EditorImageAge=FramesAgo;
        };
        if(this.Renderer is { }Renderer){ Renderer.FrameReader=this.EditorFrameReader; }
    }
    private int EditorImageAge=-1;
    /// <summary>前に呼んでから書いた画像が、何回前に描いたコマか。書いていなければ -1（レベルを読み込む前、最初のコマ、大きさを変えた直後）。</summary>
    public int TakeEditorImageAge(){
        var Age=this.EditorImageAge;
        this.EditorImageAge=-1;
        return Age;
    }

#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
    internal Win32Window EnsureWindow(in AppHost App){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        return this.Window??=new Win32Window(new Win32WindowOptions {
            Title=App.Title,Width=App.Width,Height=App.Height,Visible=this.Automation is null,
            // 自動実行では、スクリプトで指定されたキー（CGE_AUTOMATION_INPUT）だけで操作する。
            IgnoreDeviceInput=this.Automation is not null,
        });
    }
#endif

    /// <summary>
    /// ウィンドウのメッセージと入力を1フレーム分処理する。最初のフレームではウィンドウを作るだけにする。
    /// 外部描画先(ADR-0070 B1)では、描画先と入力はエディターが持つので何もしない。ゲームを終えるべきときは false。
    /// </summary>
    internal bool PumpPlatformEvents(in AppHost App){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
        this.Input.ProcessEvents(this.PortableControls.Drain());
        this.ScreenLayers.Resize(this.PortableControls.Surface.Width,this.PortableControls.Surface.Height);
        #if CGE_PLATFORM_BROWSER
        return true;
#else
        return !CSharpGameEngine.Runtime.Android.AndroidGameHost.CloseRequested;
#endif
#else
        if(this.ExternalSurface is not null){ return true; }
        if(this.Window is null){
            this.EnsureWindow(App);
            return true;
        }
        var Window=this.Window;
        if(App.CaptureMouse&&this.Automation is null&&!Window.IsMouseCaptured){
            Window.SetMouseCaptured(true);
        }
        Window.PumpEvents();
        this.Automation?.ApplyInput(Window);
        this.Input.ProcessEvents(Window.DrainInputEvents());
        return !Window.IsClosed;
#endif
    }

    /// <summary>レベルを描く先(ホストのウィンドウか、エディターの外部描画先)があるか。無いうちはレベルを読み込まない。</summary>
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
    internal bool HasRenderSurface=>false;
#else
    internal bool HasRenderSurface=>this.ExternalSurface is not null||this.Window is not null;
#endif

    /// <summary>
    /// 描画先(<see cref="HasRenderSurface"/>)へ描くレンダラーを作り、このホストの持ち物にする。ホストのウィンドウなら、
    /// ウィンドウの大きさが変わったときにレンダラーも合わせる。
    /// </summary>
    internal RenderServer CreateLevelRenderer(string ShaderArtifactPath,
        IReadOnlyList<StageMeshCreateInfo>Meshes,IReadOnlyList<StageMaterialCreateInfo>Materials,IReadOnlyList<StageObjectCreateInfo>Objects){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
        throw new PlatformNotSupportedException("This target presents ECS meshes through PortableScene.");
#else
        var Window=this.Window;
        var Renderer=this.ExternalSurface is { }Surface
            ?D3D12RenderServer.Create(Surface.Handle,Surface.Width,Surface.Height,Surface.DeviceOptions,
                ShaderArtifactPath,Meshes,Materials,Objects)
            :Window is not null
                ?D3D12RenderServer.Create(Window.Handle,Window.ClientWidth,Window.ClientHeight,GraphicsDeviceOptionsResolver.FromEnvironment(),
                    ShaderArtifactPath,Meshes,Materials,Objects)
                :throw new InvalidOperationException("The host has no surface to render into.");
        this.OwnRenderer(Renderer);
        if(Window is not null&&this.ExternalSurface is null){
            Window.Resized+=(Width,Height)=>Renderer.Resize(Width,Height);
        }
        return Renderer;
#endif
    }

    internal void AttachRenderer(RenderServer Renderer,in RenderCamera Camera,
        in FixedAffineTransform CameraFrameLocalOrigin,ReferenceFrameId CameraFrame){
        this.OwnRenderer(Renderer);
        if(!this.FrameSnapshot.Contains(CameraFrame)){
            throw new InvalidOperationException($"The camera reference frame is not active: {CameraFrame}.");
        }
        this.RenderCamera=Camera;
        this.SetCameraPose(CameraFrameLocalOrigin,CameraFrame);
    }

    internal void OwnRenderer(RenderServer Renderer){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        ArgumentNullException.ThrowIfNull(Renderer);
        if(this.Renderer is not null&&!ReferenceEquals(this.Renderer,Renderer)){
            Renderer.Dispose();
            throw new InvalidOperationException("EngineHost already owns a renderer.");
        }
        // ADR-0078/M0111：アダプターの既定のスケーラビリティを使う（GPUではLumen、WARPではプローブボリューム）。CGE_SCALABILITY_GI／_REFLECTIONSで個別に指定可能。
        Renderer.Scalability=RenderScalabilityResolver.FromEnvironment(Renderer.IsWarp);
        Renderer.LumenVisualization=RenderScalabilityResolver.VisualizationFromEnvironment();
        if(this.EditorFrameReader is { }Reader){ Renderer.FrameReader=Reader; }
        this.Renderer=Renderer;
    }

    /// <summary>描画に使う位置を点の幅にそろえる格子。カメラをそろえないときは null。</summary>
    internal PixelGrid?CameraPixelGrid{ get; private set; }

    internal void SetCameraPose(in FixedAffineTransform CameraFrameLocalOrigin,ReferenceFrameId CameraFrame,PixelGrid?PixelGrid=null){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(!this.FrameSnapshot.Contains(CameraFrame)){
            throw new InvalidOperationException($"The camera reference frame is not active: {CameraFrame}.");
        }
        this.CameraFrameLocalOrigin=CameraFrameLocalOrigin;
        this.CameraFrame=CameraFrame;
        this.CameraPixelGrid=PixelGrid;
        this.HasCameraPose=true;
    }

    /// <summary>
    /// ワールド空間グリッドを持つマテリアルを記録する。レンダラーがカメラ相対空間で処理する場合も、
    /// 毎フレーム、線をワールド格子に沿わせられる。
    /// </summary>
    internal void RegisterWorldGridMaterials(IReadOnlyList<StageMaterialCreateInfo>Materials){
        this.WorldGridMaterials=[];
        this.AppendWorldGridMaterials(0,Materials);
    }

    /// <summary>レベル読み込み後にレンダラーへ追加されたマテリアルについても同様に記録する（M0105）。<paramref name="FirstIndex"/>は追加された最初のマテリアルのインデックス。</summary>
    internal void AppendWorldGridMaterials(int FirstIndex,IReadOnlyList<StageMaterialCreateInfo>Materials){
        List<(int,LogicalScalar)>Grids=[.. this.WorldGridMaterials];
        for(var Index=0;Index<Materials.Count;Index++){
            if(Materials[Index].WorldGrid is{AnchorToObject:false}Grid&&LogicalScalar.TryFromSingle(Grid.GridSizeMeters,out var CellMeters)&&CellMeters>LogicalScalar.Zero){
                Grids.Add((FirstIndex+Index,CellMeters));
            }
        }
        this.WorldGridMaterials=[.. Grids];
    }

    /// <summary>
    /// 1グリッドセルに対する位置の剰余を選択した数値型で求め、[0, cell]の範囲のfloatへ投影する。
    /// 固定小数点では、世界の位置全体をfloatへ投影する前にセル内へ縮めて精度を保つ。
    /// </summary>
    internal static float ReduceToGridCell(LogicalScalar Position,LogicalScalar CellMeters){
        var Remainder=Position%CellMeters;
        if(Remainder<LogicalScalar.Zero){
            Remainder+=CellMeters;
        }
        Remainder.TryToSingle(out var Reduced);
        return Reduced;
    }

    private readonly List<RenderSceneCapture>SceneCaptures=[];
    private bool SceneCapturesSubmitted;
    /// <summary>このフレームに、別のカメラの絵を画像へ描く。</summary>
    internal void AddSceneCapture(in RenderSceneCapture Capture)=>this.SceneCaptures.Add(Capture);
    /// <summary>このフレーム用の観測者インセットをキューに入れる（M0099）。レンダラーの最大数を超えるプレビューは破棄する。</summary>
    internal void AddRadialObserverPreview(in RenderCameraPreview Preview){
        if(this.RadialObserverPreviewCount<this.RadialObserverPreviews.Length){
            this.RadialObserverPreviews[this.RadialObserverPreviewCount++]=Preview;
        }
    }

    /// <summary>アセット作成したEntityのメッシュがどのレンダラーオブジェクトになったかを記録し、エディターの選択に使う。</summary>
    internal void RegisterRenderObject(Entity Source,int ObjectIndex){
        if(!this.RenderObjectsBySource.TryGetValue(Source,out var Objects)){
            this.RenderObjectsBySource[Source]=Objects=[];
        }
        Objects.Add(ObjectIndex);
    }

    /// <summary><paramref name="Source"/>のレンダラーオブジェクト1つの描画を停止する（M0105）。Entityが破棄されたか、メッシュがなくなった場合に呼び出す。</summary>
    internal void ReleaseRenderObject(Entity Source,int ObjectIndex){
        if(this.Roster is{ }Roster){
            Roster.Release(Source,ObjectIndex,this);
        } else {
            this.Renderer?.RemoveObject(ObjectIndex);
            this.UnregisterRenderObject(Source,ObjectIndex);
        }
    }

    /// <summary><paramref name="Source"/>がどのレンダラーオブジェクトを所有していたか忘れる。オブジェクトの描画が停止された場合に使う（M0105）。</summary>
    internal void UnregisterRenderObject(Entity Source,int ObjectIndex){
        if(!this.RenderObjectsBySource.TryGetValue(Source,out var Objects)){ return; }
        Objects.Remove(ObjectIndex);
        if(Objects.Count==0){ this.RenderObjectsBySource.Remove(Source); }
    }

    /// <summary>ADR-0070 B1：Scene Designerで選択したEntityに対応するレンダラーオブジェクトをハイライトする。</summary>
    public void SetEditorSelection(IReadOnlyCollection<Entity>Selected){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        ArgumentNullException.ThrowIfNull(Selected);
        if(this.Renderer is not { }Renderer){ return; }
        foreach(var (Source,Objects) in this.RenderObjectsBySource){
            var Weight=Selected.Contains(Source)?1f:0f;
            foreach(var Object in Objects){ Renderer.SetObjectSelectionWeight(Object,Weight); }
        }
    }

    /// <summary>ADR-0070 B1：カメラ相対の描画空間でScene Designerのギズモを表す。</summary>
    public void SetEditorOverlay(ReadOnlySpan<CSharpGameEngine.Rendering.RenderOverlayVertex>Triangles,ReadOnlySpan<CSharpGameEngine.Rendering.RenderOverlayVertex>Lines){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        this.Renderer?.SetOverlay(Triangles,Lines);
    }

    /// <summary>スケルタルメッシュのEntityがスキニングするレンダラーメッシュを記録する（ADR-0066）。</summary>
    internal void RegisterSkinnedMeshes(Entity Entity,int[]MeshIndices)=>this.SkinnedMeshIndices[Entity]=MeshIndices;
    internal bool TryGetSkinnedMeshes(Entity Entity,out int[]MeshIndices)=>this.SkinnedMeshIndices.TryGetValue(Entity,out MeshIndices!);
    /// <summary>スケルタルメッシュのEntityがスキニングしていたレンダラーメッシュを忘れる（M0107）。Entityが消え、メッシュは登録一覧のプールへ戻る。</summary>
    internal void UnregisterSkinnedMeshes(Entity Entity)=>this.SkinnedMeshIndices.Remove(Entity);
    /// <summary><paramref name="Source"/>に属するレンダラーオブジェクトがまだあるかどうか。</summary>
    /// <summary><paramref name="Source"/> の描画物の番号。無ければ空。</summary>
    internal IReadOnlyList<int>RenderObjectsOf(Entity Source)=>this.RenderObjectsBySource.TryGetValue(Source,out var Objects)?Objects:[];
    internal bool HasRenderObjects(Entity Source)=>this.RenderObjectsBySource.ContainsKey(Source);

    internal bool TryGetCameraPose(out FixedAffineTransform Origin,out ReferenceFrameId Frame){
        Origin=this.CameraFrameLocalOrigin;
        Frame=this.CameraFrame;
        return this.HasCameraPose;
    }

    /// <summary>このフレームにPresentation Systemが集めた環境ライティングComponent(ADR-0069)。</summary>
    internal EnvironmentCollection Environment { get; }=new();

    /// <summary>環境変数で要求された自動検証。未設定ならnull(<see cref="RuntimeAutomation"/>)。</summary>
    public RuntimeAutomation?Automation { get; }=RuntimeAutomation.FromEnvironment();

    /// <summary>
    /// 生成されたゲームループが各フレームに渡す経過時間。自動実行では1フレームにつき固定ティックの上限分だけ進める
    ///（60 Hzで8ティック）。そのため、フレーム番号に基づく入力と観測結果はアダプターの描画速度に依存しない。
    /// WARPは十分遅いため毎フレーム上限に達するが、GPUではそうならない。それ以外では実測時間を使う。
    /// </summary>
    public (long ElapsedCounter,long CounterFrequency)FrameTime(long MeasuredElapsedCounter,long CounterFrequency){
#if CGE_PLATFORM_ANDROID
        (MeasuredElapsedCounter,CounterFrequency)=global::CSharpGameEngine.Runtime.Android.AndroidGameHost.FrameTime(MeasuredElapsedCounter,CounterFrequency);
#endif
        var Time=this.Automation is null
            ?(MeasuredElapsedCounter,CounterFrequency)
            :RuntimeAutomation.FixedFrameTime(this.FixedTicks);
        this.CloudClock.Advance(Time.Item1,Time.Item2);
        this.LastFrameSeconds=Time.Item2>0?(float)Time.Item1/Time.Item2:0f;
        return Time;
    }
    /// <summary>雲の移動に使うゲーム時間（ADR-0078/M0110）。各フレームの経過時間を使うため、自動実行時の雲はどのアダプターでも同じになる。</summary>
    private EnvironmentClock CloudClock;
    private float LastFrameSeconds;

    /// <summary>1フレームを表示する。自動検証が規定フレーム数に達したらfalseを返し、ループ終了を要求する。</summary>
    internal bool Present(){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
        if((this.ExternalSurface is not null||this.Window is { IsMinimized:false })&&this.Renderer is { } Renderer){
            var Measured=CSharpGameEngine.Execution.FrameRecorder.Enter("(描画の設定)");
            this.SubmitEnvironment(Renderer);
            CSharpGameEngine.Execution.FrameRecorder.Leave(Measured);
            Measured=CSharpGameEngine.Execution.FrameRecorder.Enter("(描画)");
            Renderer.RenderFrame(this.Automation?.CapturesNextFrame??false);
            CSharpGameEngine.Execution.FrameRecorder.Leave(Measured);
            this.Automation?.RecordPresented(Renderer,this.AutomationCameraPosition(),this,this.Sound.FlushedRequests+this.Sound.SourcesPlayed,(this.AudioDevice?.OneShotsStarted??0)+this.Sound.TracksStarted,this.ScreenLayerFingerprint,this.AutomationFocusPosition);
        }
#else
        var Frame=this.PortableScene.Submit(this.Environment,this);
        this.Environment.Reset();
#if CGE_PLATFORM_ANDROID
        this.PortableAudio.Reap();
        CSharpGameEngine.Runtime.Android.AndroidGameHost.EndFrame(Frame);
#endif
#endif
        return this.Automation is not { Completed:true };
    }

    /// <summary>
    /// アクティブカメラがぶら下がるEntity（ADR-0078/M0107。スプリングアームが追従するキャラクター）の位置を、カメラの基準座標系で表す。
    /// 親がいないカメラではnull。キャラクターより遅れて動くカメラはキャラクターの位置を表さなくなったため、自動実行レポートでは両方を記録する。
    /// </summary>
    internal Vector3? AutomationFocusPosition { get;set;}
    internal void SubmitCamera(in RenderCamera Camera){
        this.Renderer?.SetCamera(Camera);
    }

    private Vector3? AutomationCameraPosition()=>
        this.HasCameraPose&&this.CameraFrameLocalOrigin.M41.TryToSingle(out var R)&&this.CameraFrameLocalOrigin.M42.TryToSingle(out var U)&&this.CameraFrameLocalOrigin.M43.TryToSingle(out var F)
            ?new Vector3(R,U,F):null;

    private (LogicalScalar R,LogicalScalar U,LogicalScalar F)?PreviousOrigin;
    /// <summary>カメラが前のフレームから動いた量[m]。初めてのフレームと、表せないほど遠くへ移ったフレームは NaN。</summary>
    private Vector3 MeasureOriginMove(){
        var Before=this.PreviousOrigin;
        this.PreviousOrigin=null;
        if(!this.HasCameraPose){ return new(float.NaN); }
        var Origin=this.CameraFrameLocalOrigin;
        this.PreviousOrigin=(Origin.M41,Origin.M42,Origin.M43);
        if(Before is{ }Last&&(Origin.M41-Last.R).TryToSingle(out var R)&&(Origin.M42-Last.U).TryToSingle(out var U)&&(Origin.M43-Last.F).TryToSingle(out var F)){ return new(R,U,F); }
        return new(float.NaN);
    }
    private void SubmitEnvironment(RenderServer Renderer){
        var Collected=this.Environment;
        if(this.HasCameraPose&&this.CameraFrameLocalOrigin.M41.TryToSingle(out var CameraR)&&this.CameraFrameLocalOrigin.M43.TryToSingle(out var CameraF)){
            Collected.CameraHorizontalMeters=new Vector2(CameraR,CameraF);
        }
        Collected.CloudSeconds=this.CloudClock.Seconds;
        Collected.OriginMovedMeters=this.MeasureOriginMove();
        // M0110：グローバル距離場のボクセルはワールドグリッドに配置する。カメラを描画空間の原点とする。
        if(Collected.DistanceField is { }Field&&this.HasCameraPose
            &&WorldVoxelGrid.TryLocate(this.CameraFrameLocalOrigin.M41,Field.VoxelSizeMeters,out var VoxelR,out var RemainderR)
            &&WorldVoxelGrid.TryLocate(this.CameraFrameLocalOrigin.M42,Field.VoxelSizeMeters,out var VoxelU,out var RemainderU)
            &&WorldVoxelGrid.TryLocate(this.CameraFrameLocalOrigin.M43,Field.VoxelSizeMeters,out var VoxelF,out var RemainderF)){
            Collected.DistanceFieldOriginVoxel=new LongVector3(VoxelR,VoxelU,VoxelF);
            Collected.DistanceFieldOriginRemainder=new Vector3(RemainderR,RemainderU,RemainderF);
        }
        var Settings=Collected.Build();
        if(!Settings.IsValid){
            Collected.InvalidReason="EnvironmentLightingSettings";
            Settings=EnvironmentLightingSettings.Legacy;
        }
        if(this.EditorEffects!=CSharpGameEngine.Contracts.RenderPreviewEffects.All){
            Settings=EnvironmentCollection.Limit(Settings,this.EditorEffects);
            // 単純な高さの霧は環境の設定とは別に送られているので、ここで消す。
            if((this.EditorEffects&CSharpGameEngine.Contracts.RenderPreviewEffects.Fog)==0){ Renderer.SetFog(default); }
        }
        Renderer.SetEnvironmentLighting(Settings);
        Renderer.SetMaterialTime(this.CloudClock.Seconds,this.LastFrameSeconds);
        if(this.HasCameraPose&&this.CameraFrameLocalOrigin.M42.TryToSingle(out var Altitude)){
            Renderer.SetCameraAltitude(Altitude);
            // カメラは描画空間の原点なので、描画空間の高さもここから始まる。
            Renderer.SetRenderOriginAltitude(Altitude);
        }
        // M0132: 仮想シャドウの格子は 1,024 m の区画の角に固定する。カメラが描画空間の原点なので、区画の中のカメラの位置が描画の原点のずれになる。
        if(this.HasCameraPose
            &&WorldVoxelGrid.TryLocate(this.CameraFrameLocalOrigin.M41,VirtualShadowAnchor.CellSizeMeters,out var ShadowCellR,out var ShadowOffsetR)
            &&WorldVoxelGrid.TryLocate(this.CameraFrameLocalOrigin.M42,VirtualShadowAnchor.CellSizeMeters,out var ShadowCellU,out var ShadowOffsetU)
            &&WorldVoxelGrid.TryLocate(this.CameraFrameLocalOrigin.M43,VirtualShadowAnchor.CellSizeMeters,out var ShadowCellF,out var ShadowOffsetF)){
            Renderer.SetVirtualShadowAnchor(new VirtualShadowAnchor(ShadowCellR,ShadowCellU,ShadowCellF,new Vector3(ShadowOffsetR,ShadowOffsetU,ShadowOffsetF)));
        }
        if(this.HasCameraPose){
            foreach(var (MaterialIndex,CellMeters) in this.WorldGridMaterials){
                Renderer.SetWorldGridAnchor(MaterialIndex,new Vector3(
                    ReduceToGridCell(this.CameraFrameLocalOrigin.M41,CellMeters),
                    ReduceToGridCell(this.CameraFrameLocalOrigin.M42,CellMeters),
                    ReduceToGridCell(this.CameraFrameLocalOrigin.M43,CellMeters)));
            }
        }
        // M0099：このフレームにキューへ入れた観測者インセット。空リストなら前フレームの値を消去する。エディターが
        // カメラプレビューを所有するため、エディターのビューでは観測者インセットを使わない。
        if(this.EditorCamera is null&&(this.RadialObserverPreviewCount>0||this.RadialObserverPreviewsSubmitted)){
            Renderer.SetCameraPreviews(this.RadialObserverPreviews.AsSpan(0,this.RadialObserverPreviewCount));
            this.RadialObserverPreviewsSubmitted=this.RadialObserverPreviewCount>0;
        }
        this.RadialObserverPreviewCount=0;
        if(this.SceneCaptures.Count>0||this.SceneCapturesSubmitted){
            Renderer.SetSceneCaptures(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(this.SceneCaptures));
            this.SceneCapturesSubmitted=this.SceneCaptures.Count>0;
            this.SceneCaptures.Clear();
        }
        if(Settings.SkyLight is not null&&!Collected.AmbientSubmitted){
            // 平坦なアンビエント項はスカイライトの代用。撮影済みのスカイライトがあれば置き換える。
            Renderer.SetAmbientLight(Vector3.Zero);
        }
        Collected.Reset();
    }

    internal void BeginAudioFrame(){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
        this.AudioDevice?.ReapOneShots();
#endif
        this.SoundStorage?.BeginSources();
        this.AudioSourcesStorage.Clear();
        this.AudioListenerFrameLocalPose=default;
        this.AudioListenerFrame=default;
        this.AudioListenerEntity=default;
        this.HasAudioListener=false;
    }

    internal void SetAudioListener(Entity Entity,in FixedAffineTransform FrameLocalPose,ReferenceFrameId Frame){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(this.HasAudioListener&&!this.AudioListenerEntity.Equals(Entity)){
            throw new InvalidOperationException("Runtime requires exactly one active AudioListener.");
        }
        if(!this.FrameSnapshot.Contains(Frame)){
            throw new InvalidOperationException($"The audio listener reference frame is not active: {Frame}.");
        }
        this.AudioListenerEntity=Entity;
        this.AudioListenerFrameLocalPose=FrameLocalPose;
        this.AudioListenerFrame=Frame;
        this.HasAudioListener=true;
    }

    /// <summary>
    /// リスナーから見たワールド位置の距離とパン（ADR-0077）。Entityの姿勢を解決できない場合、またはこのフレームにAudioListenerが
    /// 提出されなかった場合はfalse。その場合、呼び出し側は空間化せず音を再生する。
    /// </summary>
    internal bool TrySpatialize(Entity Source,out AudioSpatialMix Mix){
        Mix=default;
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(!this.HasAudioListener){ return false; }
        if(RuntimeWorldTransform.TryResolveWorld(Source,this.World,out FixedAffineTransform Pose,out var Frame)!=FixedTransformResolveStatus.Success){ return false; }
        if(RuntimeWorldTransform.TryToCameraRelativeMatrix(Pose,Frame,this.AudioListenerFrameLocalPose,this.AudioListenerFrame,this.FrameSnapshot,out Matrix4x4 Relative)!=FixedTransformStatus.Success){ return false; }
        return AudioSpatializer.TryCalculate(Relative.Translation,AudioSpatialParameters.Default,out Mix);
    }

    /// <summary>耳の場所を、<paramref name="Place"/> から見た値で返す。耳が無ければ false。</summary>
    internal bool TryListenerFrom(in FixedAffineTransform Place,ReferenceFrameId Frame,out Vector3 Ear){
        Ear=default;
        if(!this.HasAudioListener||RuntimeWorldTransform.TryToCameraRelativeMatrix(Place,Frame,this.AudioListenerFrameLocalPose,this.AudioListenerFrame,this.FrameSnapshot,out Matrix4x4 Relative)!=FixedTransformStatus.Success
            ||!Matrix4x4.Invert(Relative,out var Inverse)){ return false; }
        Ear=Inverse.Translation;
        return true;
    }

    internal bool TrySubmitAudioSource(Entity Entity,in FixedAffineTransform FrameLocalPose,
        ReferenceFrameId Frame,float Volume,float MinimumDistance,float MaximumDistance,bool Loop,out AudioSpatialMix Mix){
        Mix=default;
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(!this.HasAudioListener||!float.IsFinite(Volume)||Volume is <0f or >4f){ return false; }
        AudioSpatialParameters SpatialParameters;
        try { SpatialParameters=new AudioSpatialParameters(MinimumDistance,MaximumDistance); }
        catch(ArgumentOutOfRangeException){ return false; }
        FixedTransformStatus Status=RuntimeWorldTransform.TryToCameraRelativeMatrix(
            FrameLocalPose,Frame,this.AudioListenerFrameLocalPose,this.AudioListenerFrame,
            this.FrameSnapshot,out Matrix4x4 Relative);
        if(Status!=FixedTransformStatus.Success){ return false; }
        if(!AudioSpatializer.TryCalculate(Relative.Translation,SpatialParameters,out Mix)){
            return false;
        }
        this.AudioSourcesStorage.Add(new AudioSourceSnapshot(
            Entity,Relative.Translation,Volume,Mix,Loop));
        return true;
    }

    /// <summary>ホストのウィンドウを閉じ、外部の描画先を忘れる。Android(ADR-0101 段階1)にはどちらも無い。</summary>
    private void DisposeWindow(){
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
        try { this.Window?.Dispose(); }
        finally {
            this.Window=null;
            this.ExternalSurface=null;
        }
#endif
    }

    public void Dispose(){
        if(this.Disposed){ return; }
        this.StopRumble();
        this.Disposed=true;
        try {
            this.WorldStreaming?.DisposeAsync().AsTask().GetAwaiter().GetResult();
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
            this.AudioDevice?.Dispose();
#elif CGE_PLATFORM_ANDROID
            this.PortableAudio.Dispose();
#endif
        } finally {
            this.WorldStreaming=null;
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
            this.AudioDevice=null;
#endif
            try {
                this.Physics.Dispose();
            }
            finally {
                try { this.Renderer?.Dispose(); }
                finally {
                    this.Renderer=null;
                    try { this.DisposeWindow(); }
                    finally {
                        this.EditorCamera=null;
                        this.HasCameraPose=false;
                        this.HasAudioListener=false;
                        this.AudioSourcesStorage.Clear();
                        this.FixedTicks.Reset();
                        this.WorldStorage.Dispose();
                    }
                }
            }
        }
    }
}
