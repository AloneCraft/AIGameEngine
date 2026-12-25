using System.Collections.Immutable;
using System.Numerics;
using CSharpGameEngine.Content.Models;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Core;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Generated;
using CSharpGameEngine.Runtime.Animation;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Simulation;
using CSharpGameEngine.Runtime.Windows;
using CSharpGameEngine.World;
namespace RestoreProbe;
/// <summary>場面に名前を付け、確認で作る物の部品の組を教える。</summary>
[SystemPhase(SystemPhase.FrameInput)]
internal struct Setup:IWorldSystem {
    public void Update(SceneStreaming Streaming)=>Streaming.Register<Scenes.Room>("Room");
}
[SystemPhase(SystemPhase.FrameInput)]
internal struct Kinds:ISystem {
    public void Spawn(ref Transform Transform,ref StreamedScene Scene,ref StreamedSceneRuntime Runtime){}
    public void Spawn(ref Transform Transform,ref StreamingSource Source){}
    public void Spawn(ref Transform Transform,ref SkeletalMesh Mesh,ref SkeletalMeshRuntime Runtime,ref Ragdoll Ragdoll,ref RagdollRuntime Bones){}
    public void Spawn(ref Transform Transform,ref Collider Collider,ref RigidBody Body,ref PhysicsRotation Rotation,ref PhysicsVelocity Velocity,ref CSharpGameEngine.Runtime.Physics.Joint Joint,ref JointState Memory){}
    public void Spawn(ref Transform Transform,ref Collider Collider,ref RigidBody Body,ref PhysicsRotation Rotation,ref PhysicsVelocity Velocity){}
    public void Spawn(ref Transform Transform,ref ParticleBurst Burst,ref ParticleBurstRuntime Runtime){}
    public void Spawn(ref Transform Transform,ref ParticleEmitter Emitter,ref ParticleEmitterRuntime Runtime){}
    public void Spawn(ref GridMover Mover,ref GridMoverState Runtime){}
}
/// <summary>最後に進めたフレームの粒の数。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
internal struct ParticlesReset:IWorldSystem {
    public void Update(ref State State)=>Particles.Count=0;
}
[SystemPhase(SystemPhase.PostPhysics)]
[RunsAfter(typeof(ParticlesReset))]
internal struct Particles:ISystem {
    internal static int Count;
    public void Update(in Particle Particle,ref State State)=>Count++;
}
/// <summary>
/// エンジンが遊んでいる間に作った物（読み込んだ場面、ラグドールの骨、関節、粒）を含む世界を保存し、別に起動した世界と同じ世界へ読み直す。
/// 二重にも行方不明にもならず、元の世界と同じ動きで続くことを確かめる。
/// 引数が無ければ全部を行い、合わない数を終了コードにする。組の名前とファイルを渡すと、数だけをそのファイルに書く。
/// </summary>
internal static class Probe {
    private static readonly string EventHash=new('0',64);
    private static readonly (string Group,string Name,Action<Session> Body)[]Cases=[
        ("streamed","別の世界",StreamedFresh),
        ("streamed","片付けた後に戻す",StreamedUnloaded),
        ("streamed","読み込む前に戻す",StreamedLoaded),
        ("streamed","読み込む距離と片付ける距離の間で戻す",StreamedBetween),
        ("streamed","区画に置いた印",StreamedCell),
        ("ragdoll","別の世界",RagdollFresh),
        ("ragdoll","動いたまま戻す",RagdollSame),
        ("ragdoll","作り直した後に戻す",RagdollRebuilt),
        ("ragdoll","止めた後に戻す",RagdollStopped),
        ("ragdoll","骨を作る前に戻す",RagdollUnbuilt),
        ("ragdoll","動かす前に戻す",RagdollBefore),
        ("joint","途中まで開いた扉",Hinge),
        ("joint","壊れた関節",BrokenJoint),
        ("progress","一度だけ出る粒",Burst),
        ("progress","出し続ける粒",Emitter),
        ("progress","マス目の歩き",Walk),
        ("orbit","軌道の途中保存",Orbit),
    ];
    private static int Main(string[]Arguments){
        var Passed=0;
        var Failed=0;
        foreach(var (Group,Name,Body) in Cases){
            if(Arguments.Length>0&&Arguments[0]!=Group){ continue; }
            using var Session=new Session();
            try{
                Body(Session);
                Passed++;
                Console.WriteLine($"ok   {Group}：{Name}");
            }catch(Exception Failure){
                Failed++;
                Console.WriteLine($"FAIL {Group}：{Name}：{Failure.Message}");
            }
        }
        if(Arguments.Length<2){ return Failed; }
        File.WriteAllText(Arguments[1],"{\"measures\":{\"passed\":"+Passed+",\"failed\":"+Failed+"}}");
        return 0;
    }
    private static Transform At(LogicalScalar Right)=>new(){ Position=new(Right,0,0) };
    private static (Entity Place,Entity Source)Street(Session Session,LogicalScalar From){
        var Place=Session.World.Create(At(0),new StreamedScene { Scene="Room" },new StreamedSceneRuntime());
        var Source=Session.World.Create(At(From),new StreamingSource());
        return (Place,Source);
    }
    private static void Rooms(Session Session,int Count,string When){
        for(var Index=0;Index<4;Index++){ Session.Frame(); }
        Assert(Session.Physics.BodyCount==Count,$"{When}：部屋が {Count} 個のはずが {Session.Physics.BodyCount} 個");
    }
    /// <summary>毎フレーム読み込み直しても部屋の数は合うので、読み込んだ回数も調べる。</summary>
    private static void Loads(Session Session,Entity Place,int Count,string When)=>
        Assert(Session.World.TryGetComponent(Place,out StreamedSceneRuntime Runtime)&&Runtime.Loads==Count,$"{When}：{Count} 回のはずが {Runtime.Loads} 回読み込んだ");
    private static void StreamedFresh(Session Session){
        var (Place,Source)=Street(Session,0);
        Rooms(Session,1,"保存する前");
        Loads(Session,Place,1,"保存する前");
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        using var Other=new Session();
        Other.Restore(Saved);
        Rooms(Other,1,"読み直した後");
        Loads(Other,Place,0,"読み直した後");
        Assert(Other.World.TrySetComponent(Source,At(200)),"動かせない");
        Rooms(Other,0,"離れた後");
        Assert(Other.World.TrySetComponent(Source,At(0)),"動かせない");
        Rooms(Other,1,"また近づいた後");
        Loads(Other,Place,1,"また近づいた後");
    }
    private static void StreamedUnloaded(Session Session){
        var (_,Source)=Street(Session,0);
        Rooms(Session,1,"保存する前");
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        Assert(Session.World.TrySetComponent(Source,At(200)),"動かせない");
        Rooms(Session,0,"離れた後");
        Session.Restore(Saved);
        Rooms(Session,1,"戻した後");
        Assert(Session.World.TrySetComponent(Source,At(200)),"動かせない");
        Rooms(Session,0,"また離れた後");
    }
    private static void StreamedLoaded(Session Session){
        var (_,Source)=Street(Session,200);
        Rooms(Session,0,"保存する前");
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        Assert(Session.World.TrySetComponent(Source,At(0)),"動かせない");
        Rooms(Session,1,"近づいた後");
        Session.Restore(Saved);
        Rooms(Session,0,"戻した後");
        Assert(Session.World.TrySetComponent(Source,At(0)),"動かせない");
        Rooms(Session,1,"また近づいた後");
    }
    private static void StreamedBetween(Session Session){
        var (_,Source)=Street(Session,45);
        Rooms(Session,0,"保存する前");
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        Assert(Session.World.TrySetComponent(Source,At(0)),"動かせない");
        Rooms(Session,1,"近づいた後");
        Session.Restore(Saved);
        Rooms(Session,0,"戻した後");
        Assert(Session.World.TrySetComponent(Source,At(35)),"動かせない");
        Rooms(Session,1,"また近づいた後");
    }
    private static void StreamedCell(Session Session){
        var (Place,_)=Street(Session,0);
        Session.World.AttachToCell(Cell,Ground,Place);
        Rooms(Session,1,"保存する前");
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        using var Other=new Session();
        // 区画の場面は、読み直す前に読み込まれている。
        Other.World.AttachToCell(Cell,Ground,Street(Other,0).Place);
        Rooms(Other,1,"読み直す前");
        Other.Restore(Saved);
        Rooms(Other,1,"読み直した後");
    }
    /// <summary>2 つの世界を並べて進め、状態の要約値が一致し続けることを確かめる。</summary>
    private static void Together(Session Session,Session Other,int Frames){
        for(var Index=0;Index<Frames;Index++){
            Session.Frame();
            Other.Frame();
            Assert(StateOf(Session)==StateOf(Other),$"{Index+1} フレーム後の状態が違う");
        }
    }
    private static string StateOf(Session Session){
        Assert(EcsSnapshotArtifactCodec.TryRead(Session.World.CaptureSnapshot(1,EventHash),World.SnapshotSchemaFingerprint,out var Document,out _),"保存を読めない");
        return Document!.StateHash;
    }
    private static readonly Skeleton Bones=Skeleton.FromModel(
        new("Body",["root","spine","chest","head"],[-1,0,1,2],[Joint(0f),Joint(1f),Joint(0.4f),Joint(0.4f)],[0,0,0,0],Matrix4x4.Identity),
        new("Body",0,[0,1,2,3],[Matrix4x4.Identity,Matrix4x4.Identity,Matrix4x4.Identity,Matrix4x4.Identity],Matrix4x4.Identity));
    private static ModelLocalTransform Joint(float Up)=>new(new(0f,Up,0f),Quaternion.Identity,Vector3.One);
    /// <summary>モデルのファイルの代わりに、骨格を直接入れる。</summary>
    private static void Dress(Session Session,Entity Entity){
        var Mesh=new SkeletalMeshRuntime { Skeleton=Bones,Palette=new Matrix4x4[4],Model=new Matrix4x4[4],RestPose=[..Bones.Rest],Goals=[] };
        Mesh.Pose=Mesh.RestPose;
        Bones.ComputePalette(Mesh.Pose,Mesh.Model,Mesh.Palette);
        Assert(Session.World.TrySetComponent(Entity,Mesh),"骨格を入れられない");
    }
    private static Entity Person(Session Session,bool Active){
        var Entity=Session.World.Create(At(0),new SkeletalMesh { AssetPath="none" },new SkeletalMeshRuntime(),new Ragdoll { Active=Active },new RagdollRuntime());
        Dress(Session,Entity);
        return Entity;
    }
    private static void Bodies(Session Session,Entity Entity,bool Simulating,string When){
        for(var Index=0;Index<4;Index++){ Session.Frame(); }
        Assert(Session.World.TryGetComponent(Entity,out RagdollRuntime Runtime),"ラグドールがない");
        Assert(Runtime.Simulating==Simulating,$"{When}：動いているか {Runtime.Simulating}");
        var Expected=Simulating?Runtime.Bones!.Bodies.Length:0;
        Assert(Session.Physics.BodyCount==Expected,$"{When}：骨の剛体が {Expected} 個のはずが {Session.Physics.BodyCount} 個");
        Assert(!Simulating||Expected>1,"骨が少ない");
    }
    private static void Activate(Session Session,Entity Entity,bool Active)=>Assert(Session.World.TrySetComponent(Entity,new Ragdoll { Active=Active }),"切り替えられない");
    /// <summary>骨の置き方。番号の順に並べる。</summary>
    private static Transform[]Pose(Session Session,Entity Entity){
        Assert(Session.World.TryGetComponent(Entity,out RagdollRuntime Runtime)&&Runtime.Bones is not null,"骨がない");
        return[..Runtime.Bones!.Bodies.Select(Body=>{ Assert(Session.World.TryGetComponent(Body,out Transform Place),"骨の剛体がない");return Place; })];
    }
    private static void Near(Transform[]Actual,Transform[]Expected,string When){
        for(var Index=0;Index<Expected.Length;Index++){
            var Offset=Actual[Index].Position-Expected[Index].Position;
            var Square=Offset.R*Offset.R+Offset.U*Offset.U+Offset.F*Offset.F;
            Assert(Square<LogicalScalar.FromRatio(1,1000000),$"{When}：骨 {Index} が {Expected[Index].Position} のはずが {Actual[Index].Position}");
        }
    }
    /// <summary>横向きに押して、動きの姿勢からはっきりずらす。</summary>
    private static void Push(Session Session,Entity Entity){
        Assert(Session.World.TryGetComponent(Entity,out RagdollRuntime Runtime),"骨がない");
        Session.Impulse(Runtime.Bones!.Bodies[^1],new(60,0,0));
        for(var Index=0;Index<30;Index++){ Session.Frame(); }
    }
    private static void RagdollFresh(Session Session){
        var Entity=Person(Session,true);
        Bodies(Session,Entity,true,"保存する前");
        Push(Session,Entity);
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        using var Other=new Session();
        Other.Restore(Saved);
        // 骨格は、最初のフレームの描画の段で届く。
        Session.Frame();
        Other.Frame();
        Dress(Other,Entity);
        Together(Session,Other,60);
        Bodies(Session,Entity,true,"元の世界");
        Bodies(Other,Entity,true,"読み直した後");
        Near(Pose(Other,Entity),Pose(Session,Entity),"読み直した後");
        Activate(Other,Entity,false);
        Bodies(Other,Entity,false,"止めた後");
    }
    private static void RagdollSame(Session Session){
        var Entity=Person(Session,true);
        Bodies(Session,Entity,true,"保存する前");
        Push(Session,Entity);
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        Bodies(Session,Entity,true,"続けた後");
        var Expected=Pose(Session,Entity);
        for(var Index=0;Index<10;Index++){ Session.Frame(); }
        Session.Restore(Saved);
        Bodies(Session,Entity,true,"戻した後");
        Near(Pose(Session,Entity),Expected,"戻した後");
    }
    private static void RagdollRebuilt(Session Session){
        var Entity=Person(Session,true);
        Bodies(Session,Entity,true,"保存する前");
        Push(Session,Entity);
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        Bodies(Session,Entity,true,"続けた後");
        var Expected=Pose(Session,Entity);
        Activate(Session,Entity,false);
        Bodies(Session,Entity,false,"止めた後");
        Activate(Session,Entity,true);
        Bodies(Session,Entity,true,"また動かした後");
        Session.Restore(Saved);
        Bodies(Session,Entity,true,"戻した後");
        Near(Pose(Session,Entity),Expected,"戻した後");
    }
    private static void RagdollStopped(Session Session){
        var Entity=Person(Session,true);
        Bodies(Session,Entity,true,"保存する前");
        Push(Session,Entity);
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        Bodies(Session,Entity,true,"続けた後");
        var Expected=Pose(Session,Entity);
        Activate(Session,Entity,false);
        Bodies(Session,Entity,false,"止めた後");
        Session.Restore(Saved);
        Bodies(Session,Entity,true,"戻した後");
        Near(Pose(Session,Entity),Expected,"戻した後");
    }
    private static void RagdollUnbuilt(Session Session){
        var Entity=Person(Session,true);
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        Bodies(Session,Entity,true,"動かした後");
        Session.Restore(Saved);
        Bodies(Session,Entity,true,"戻した後");
    }
    private static Entity Door(Session Session,LogicalScalar Break,PhysicsVelocity Velocity)=>Session.World.Create(At(0),new Collider { Shape=ColliderShape.Box,HalfExtents=new(1,1,LogicalScalar.FromRatio(1,10)) },
        new RigidBody { GravityFactor=0,AllowSleep=false },new PhysicsRotation { Value=LogicalQuaternion.Identity },Velocity,
        new CSharpGameEngine.Runtime.Physics.Joint { Type=JointType.Hinge,Limited=true,MinimumAngle=-1,MaximumAngle=1,MotorForce=Break>0?0:100,MotorTurnRate=1,BreakForce=Break },new JointState());
    private static JointState Joint(Session Session,Entity Entity){ Assert(Session.World.TryGetComponent(Entity,out JointState Joint),"関節がない");return Joint; }
    private static void Hinge(Session Session){
        var Door=Probe.Door(Session,0,PhysicsVelocity.Zero);
        for(var Index=0;Index<30;Index++){ Session.Frame(); }
        var Opened=Joint(Session,Door).Position;
        Assert(Opened>LogicalScalar.FromRatio(3,10)&&Opened<LogicalScalar.FromRatio(8,10)||Opened<LogicalScalar.FromRatio(-3,10)&&Opened>LogicalScalar.FromRatio(-8,10),$"扉が開いていない {Opened}");
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        using var Other=new Session();
        Other.Restore(Saved);
        Together(Session,Other,120);
        Assert(Session.World.TryGetComponent(Door,out Transform Expected)&&Other.World.TryGetComponent(Door,out Transform Actual)&&Actual.Rotation==Expected.Rotation,"開き切った扉の向きが違う");
    }
    private static void BrokenJoint(Session Session){
        var Door=Probe.Door(Session,1,new PhysicsVelocity { Linear=new(50,0,0) });
        for(var Index=0;Index<10;Index++){ Session.Frame(); }
        Assert(Joint(Session,Door).Broken,"壊れていない");
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        using var Other=new Session();
        Other.Restore(Saved);
        Other.Frame();
        Assert(Joint(Other,Door).Broken,"壊れた関節がつながった");
    }
    private static void Burst(Session Session){
        Session.World.Create(At(0),new ParticleBurst { Count=5,Lifetime=100 },new ParticleBurstRuntime());
        for(var Index=0;Index<3;Index++){ Session.Frame(); }
        Assert(Particles.Count==5,$"粒が {Particles.Count} 個");
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        using var Other=new Session();
        Other.Restore(Saved);
        for(var Index=0;Index<3;Index++){ Other.Frame(); }
        Assert(Particles.Count==5,$"読み直した後：粒が 5 個のはずが {Particles.Count} 個");
        for(var Index=0;Index<3;Index++){ Session.Frame(); }
        Together(Session,Other,20);
    }
    private static void Emitter(Session Session){
        Session.World.Create(At(0),new ParticleEmitter { Rate=30,SpeedJitter=LogicalScalar.FromRatio(1,2),Lifetime=LogicalScalar.FromRatio(1,2) },new ParticleEmitterRuntime());
        for(var Index=0;Index<25;Index++){ Session.Frame(); }
        Assert(Particles.Count>3,"粒が出ていない");
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        using var Other=new Session();
        Other.Restore(Saved);
        Together(Session,Other,60);
    }
    private static void Walk(Session Session){
        var Walker=Session.World.Create(new GridMover { X=1 },new GridMoverState { Moving=true });
        for(var Index=0;Index<5;Index++){ Session.Frame(); }
        Assert(Session.World.TryGetComponent(Walker,out GridMoverState Moving)&&Moving.Moving&&Moving.Progress>0f,"歩いていない");
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        using var Other=new Session();
        Other.Restore(Saved);
        Together(Session,Other,60);
        Assert(Session.World.TryGetComponent(Walker,out GridMoverState Expected)&&Other.World.TryGetComponent(Walker,out GridMoverState Actual)&&Actual.Equals(Expected)&&Expected.Steps==1,"歩いたマスの数が違う");
    }
    private static readonly ReferenceFrameId OrbitFrame=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000071");
    private static readonly WorldCellId Cell=new(StableId.New());
    private static readonly PersistentEntityId Ground=new(StableId.New());
    private static Entity Ball(Session Session,LogicalScalar Right)=>Session.World.Create(At(Right),new Collider { Shape=ColliderShape.Sphere,Radius=1 },
        new RigidBody { AllowSleep=false },new PhysicsRotation { Value=LogicalQuaternion.Identity },PhysicsVelocity.Zero);
    private static void Orbit(Session Session){
        var Receiver=Session.World.AttachToCell(Cell,Ground,Ball(Session,0));
        Session.StartOrbit(Receiver);
        var Loose=Ball(Session,10);
        for(var Index=0;Index<20;Index++){ Session.Frame(); }
        var Saved=Session.CaptureOrbit();
        using var Other=new Session();
        Other.World.AttachToCell(Cell,Ground,Ball(Other,0));
        Ball(Other,50);
        Assert(Other.RestoreOrbit(Saved)==OrbitalSimulationRestoreStatus.Success,"軌道を戻せない");
        for(var Index=0;Index<20;Index++){ Session.Frame();Other.Frame(); }
        Assert(Session.World.TryGetComponent(Loose,out Transform Expected)&&Other.World.TryGetComponent(Loose,out Transform Actual)&&Actual.Position==Expected.Position&&Expected.Position.U<-1,"区画の外の物の場所が違う");
        Assert(Session.CaptureOrbit().AsSpan().SequenceEqual(Other.CaptureOrbit()),"続けた後の途中保存が違う");
    }
    private static void RagdollBefore(Session Session){
        var Entity=Person(Session,false);
        Bodies(Session,Entity,false,"保存する前");
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        Activate(Session,Entity,true);
        Bodies(Session,Entity,true,"動かした後");
        Session.Restore(Saved);
        Bodies(Session,Entity,false,"戻した後");
        Activate(Session,Entity,true);
        Bodies(Session,Entity,true,"また動かした後");
    }
    private static void Assert(bool Condition,string Message){ if(!Condition){ throw new InvalidOperationException(Message); } }
    private sealed class Session:IDisposable {
        private readonly EngineHost Host=new();
        private State State;
        private GeneratedSystemSet Systems;
        private FixedTickScheduler Ticks;
        internal Session(){
            this.State=this.Host.CreateState();
            this.Ticks=this.Host.FixedTicks;
            this.State.Enabled=true;
            this.State.ExecutionMode=EngineExecutionMode.Runtime;
        }
        internal ref World World=>ref this.Host.World;
        internal DeterministicPhysicsWorld Physics=>(DeterministicPhysicsWorld)this.Host.Physics.World(ReferenceFrameId.Root);
        internal void Restore(byte[]Saved){
            var Result=this.World.RestoreSnapshot(Saved);
            Assert(Result.Succeeded,Result.Error.ToString());
        }
        internal void Impulse(Entity Entity,Logical.Vector3 Value)=>this.Host.Physics.Commands(ReferenceFrameId.Root).Impulse(this.State.FixedTick,1,0,Entity,Value);
        internal void StartOrbit(Entity Receiver){
            this.Host.ReferenceFrames.Add(OrbitFrame,ReferenceFrameId.Root,FramePose.Identity);
            Assert(this.Host.ReferenceFrames.TryInitialize(out _,out var Error),Error.ToString());
            Assert(OrbitalTimeline.Create([new(1,1,new(100_000_000,0,0),default)],0,this.State.FixedTickRate,16,1,out var Timeline)==OrbitalStepStatus.Success,"軌道を作れない");
            this.Host.ConfigureOrbitalTimeline(Timeline!,[new(ReferenceFrameId.Root,Receiver,new(OrbitFrame,0))],ref this.State);
        }
        internal byte[]CaptureOrbit()=>this.Host.CaptureOrbitalCheckpoint(ref this.State,EventHash);
        internal OrbitalSimulationRestoreStatus RestoreOrbit(byte[]Saved)=>this.Host.RestoreOrbitalCheckpoint(Saved,ref this.State);
        /// <summary>1 ティックの長さのフレームを 1 つ進める。</summary>
        internal void Frame(){
            GeneratedGameLoop.RunFrame(ref this.State,ref this.Systems,ref this.Ticks,1000L,1000L*this.State.FixedTickRate,this.Host);
        }
        public void Dispose(){
            GeneratedGameLoop.Shutdown(ref this.State,ref this.Systems,this.Host);
            this.Host.Dispose();
        }
    }
}
