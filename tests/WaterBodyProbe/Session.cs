using System.Security.Cryptography;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Generated;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
namespace WaterBodyProbe;
/// <summary>試験で作る部品の組み合わせを宣言する。</summary>
internal struct ProbeEntities:ISystem {
    public void Spawn(ref Transform Transform,ref WaterFlow Flow,ref WaterFlowState State){}
    public void Spawn(ref Transform Transform,ref WaterSource Source){}
    public void Spawn(ref Transform Transform,ref WaterSurface Surface,ref WaterSurfaceRuntime Runtime){}
    public void Spawn(ref Transform Transform,ref Collider Collider){}
    public void Spawn(ref Transform Transform,ref Collider Collider,ref RigidBody Body,ref PhysicsVelocity Velocity){}
}
/// <summary>1 つの世界。生成したループで 1 ティックずつ進める。</summary>
internal sealed class Session:IDisposable {
    internal readonly EngineHost Host=new();
    internal readonly List<Entity>All=[];
    private State State;
    private GeneratedSystemSet Systems;
    internal Session(){
        this.State=this.Host.CreateState();
        this.State.Enabled=true;
        this.State.ExecutionMode=EngineExecutionMode.Runtime;
    }
    internal ref World World=>ref this.Host.World;
    internal ulong Tick=>this.State.FixedTick;
    internal int Faults { get;private set; }
    private Entity Keep(Entity Entity){
        this.All.Add(Entity);
        return Entity;
    }
    internal Entity Water(Transform Place,WaterFlow Flow)=>this.Keep(this.World.Create(Place,Flow,new WaterFlowState()));
    internal Entity Source(Logical.Vector3 Place,WaterSource Source)=>this.Keep(this.World.Create(new Transform { Position=Place },Source));
    internal Entity Surface(Transform Place,WaterSurface Surface)=>this.Keep(this.World.Create(Place,Surface,new WaterSurfaceRuntime()));
    internal Entity Body(Transform Place,Collider Collider,LogicalScalar Mass)=>this.Keep(this.World.Create(Place,Collider,new RigidBody { Mass=Mass },new PhysicsVelocity()));
    /// <summary>自分では動かない板。Transform を書き換えると動く。</summary>
    internal Entity Board(Transform Place,Collider Collider)=>this.Keep(this.World.Create(Place,Collider));
    internal void Step(int Ticks,Action?Each=null){
        for(var Index=0;Index<Ticks;Index++){
            GeneratedGameLoop.RunBakeTick(ref this.State,ref this.Systems,this.Host);
            foreach(var Event in this.Host.Physics.Active.World.Events){
                if(Event.Type==PhysicsEventType.Fault){ this.Faults++; }
            }
            Each?.Invoke();
        }
    }
    /// <summary>ゲームが動かす剛体。Transform を書き換えると動く。</summary>
    internal Entity Mover(Transform Place,Collider Collider)=>this.Keep(this.World.Create(Place,Collider,new RigidBody { MotionType=PhysicsMotionType.Kinematic },new PhysicsVelocity()));
    /// <summary>どこかで水が動いているか。</summary>
    internal bool Moving(Entity Water){
        var Cells=this.Cells(Water);
        return Cells.SpeedR!.Concat(Cells.SpeedF!).Any(static Speed=>Speed.Raw.Value!=0);
    }
    internal bool TryRead(Entity Entity,out PhysicsBodyState State)=>this.Host.Physics.Active.World.TryGetBodyState(Entity,out State);
    internal PhysicsBodyState Read(Entity Entity){
        if(!this.Host.Physics.Active.World.TryGetBodyState(Entity,out var State)){ throw new InvalidOperationException("剛体がない"); }
        return State;
    }
    internal WaterFlowState Cells(Entity Entity){
        if(!this.World.TryGetComponent(Entity,out WaterFlowState State)){ throw new InvalidOperationException("水の状態がない"); }
        return State;
    }
    internal string WaterDigest(Entity Entity){
        var Saved=this.Cells(Entity);
        using var Hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach(var Series in new[]{ Saved.Depth,Saved.SpeedR,Saved.SpeedF }){
            foreach(var Value in Series??[]){ Hash.AppendData(BitConverter.GetBytes(Value.Raw.Value)); }
        }
        return Convert.ToHexString(Hash.GetHashAndReset());
    }
    /// <summary>剛体の場所、向き、速さの全部の桁。場所は <paramref name="Origin"/> から見る。</summary>
    internal string BodyText(Entity Entity,Logical.Vector3 Origin=default){
        var State=this.Read(Entity);
        var Place=State.Position-Origin;
        return $"{Place.R},{Place.U},{Place.F},{State.Rotation.R},{State.Rotation.U},{State.Rotation.F},{State.Rotation.W},{State.Velocity.Linear.R},{State.Velocity.Linear.U},{State.Velocity.Linear.F},{State.Velocity.Angular.R},{State.Velocity.Angular.U},{State.Velocity.Angular.F}";
    }
    public void Dispose(){
        GeneratedGameLoop.Shutdown(ref this.State,ref this.Systems,this.Host);
        this.Host.Dispose();
    }
    internal static float Number(LogicalScalar Value){
        Value.TryToSingle(out var Result);
        return Result;
    }
    internal static LogicalQuaternion Turn(Logical.Vector3 Axis,float Angle){
        LogicalQuaternion.TryCreateAxisAngle(Axis,LogicalScalar.FromSingle(Angle),out var Result);
        return Result;
    }
    internal static Collider Box(LogicalScalar R,LogicalScalar U,LogicalScalar F)=>new(){ Shape=ColliderShape.Box,HalfExtents=new(R,U,F) };
}
