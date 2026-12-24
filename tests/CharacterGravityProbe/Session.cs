using CSharpGameEngine.Contracts;
using CSharpGameEngine.Core;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Generated;
using CSharpGameEngine.Runtime.Character;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
namespace CharacterGravityProbe;
/// <summary>試験で作る部品の組み合わせを宣言する。</summary>
internal struct ProbeEntities:ISystem {
    public void Spawn(ref Transform Transform){}
    public void Spawn(ref Transform Transform,ref Collider Collider){}
    public void Spawn(ref Transform Transform,ref Collider Collider,ref RigidBody Body,ref PhysicsRotation Rotation,ref PhysicsVelocity Velocity){}
    public void Spawn(ref Transform Transform,ref CharacterMotion Motion,ref CharacterMotionState State,ref MoveIntent Intent,ref ViewAngles View){}
    public void Spawn(ref Transform Transform,ref GravitySource Source){}
    public void Spawn(ref Transform Transform,ref GravitySettings Settings){}
    public void Spawn(ref Transform Transform,ref OrbitCamera Arm,ref OrbitCameraRuntime Memory,ref Parent Parent){}
}
/// <summary>起きた出来事を数える。</summary>
internal static class Heard {
    internal static int Jumps;
    internal static int Lands;
    internal static int Steps;
    internal static float Impact;
}
[SystemPhase(SystemPhase.PostPhysics)]
internal struct Listen:ISystem {
    public void Update(in Jumped Event)=>Heard.Jumps++;
    public void Update(in Landed Event){
        Heard.Lands++;
        Heard.Impact=Event.Impact;
    }
    public void Update(in Footstep Event)=>Heard.Steps++;
}
/// <summary>窓を作らずに、生成したシステムを 1 ティックずつ動かす。</summary>
internal sealed class Session:IDisposable {
    internal readonly EngineHost Host=new();
    private State State;
    private GeneratedSystemSet Systems;
    internal Session(){
        this.State=this.Host.CreateState();
        this.State.Enabled=true;
        this.State.ExecutionMode=EngineExecutionMode.Runtime;
        Heard.Jumps=0;
        Heard.Lands=0;
        Heard.Steps=0;
        Heard.Impact=0;
    }
    internal ref World World=>ref this.Host.World;
    internal DeterministicPhysicsWorld Physics=>this.Host.Physics.Active.MutableWorld;
    /// <summary>1 ティック進めてから、カメラを置く。</summary>
    internal void Step(){
        GeneratedGameLoop.RunBakeTick(ref this.State,ref this.Systems,this.Host);
        GeneratedGameLoop.RunPresentationFrame(ref this.State,ref this.Systems,this.Host);
    }
    internal Entity Solid(Logical.Vector3 Position,LogicalQuaternion Rotation,Collider Shape)=>
        this.World.Create(new Transform{Position=Position,Rotation=Rotation,Scale=Logical.Vector3.One},Shape);
    internal Entity Hero(Logical.Vector3 Position,LogicalQuaternion Rotation,CharacterMotion Motion,ViewAngles View)=>
        this.World.Create(new Transform{Position=Position,Rotation=Rotation,Scale=Logical.Vector3.One},Motion,new CharacterMotionState(),new MoveIntent(),View);
    internal Entity Camera(Entity Hero,OrbitCamera Arm)=>
        this.World.Create(new Transform{Rotation=LogicalQuaternion.Identity,Scale=Logical.Vector3.One},Arm,new OrbitCameraRuntime(),new Parent{Value=Hero});
    internal Transform Place(Entity Entity)=>this.World.TryGetComponent(Entity,out Transform Value)?Value:throw new InvalidOperationException("位置がない");
    /// <summary>位置と向きを、最後の桁まで比べられる文字にする。</summary>
    internal string Written(Entity Entity)=>this.Place(Entity).Position+"|"+this.Place(Entity).Rotation;
    internal CharacterMotionState Moving(Entity Entity)=>this.World.TryGetComponent(Entity,out CharacterMotionState Value)?Value:throw new InvalidOperationException("移動の状態がない");
    internal CharacterMotion Settings(Entity Entity)=>this.World.TryGetComponent(Entity,out CharacterMotion Value)?Value:throw new InvalidOperationException("移動の設定がない");
    internal MoveIntent Intent(Entity Entity)=>this.World.TryGetComponent(Entity,out MoveIntent Value)?Value:throw new InvalidOperationException("移動の入力がない");
    internal ViewAngles View(Entity Entity)=>this.World.TryGetComponent(Entity,out ViewAngles Value)?Value:throw new InvalidOperationException("視点がない");
    internal void Set(Entity Entity,Transform Value)=>Require(this.World.TrySetComponent(Entity,Value));
    internal void Set(Entity Entity,GravitySource Value)=>Require(this.World.TrySetComponent(Entity,Value));
    internal void Set(Entity Entity,CharacterMotion Value)=>Require(this.World.TrySetComponent(Entity,Value));
    internal void Set(Entity Entity,CharacterMotionState Value)=>Require(this.World.TrySetComponent(Entity,Value));
    internal void Set(Entity Entity,MoveIntent Value)=>Require(this.World.TrySetComponent(Entity,Value));
    internal void Set(Entity Entity,ViewAngles Value)=>Require(this.World.TrySetComponent(Entity,Value));
    /// <summary>親の姿勢を掛けた、カメラの世界での姿勢。</summary>
    internal (Logical.Vector3 Position,LogicalQuaternion Rotation) Eye(Entity Hero,Entity Camera){
        var Body=this.Place(Hero);
        var Local=this.Place(Camera);
        Require(Body.Rotation.TryRotate(Local.Position,out var Offset));
        Require(LogicalQuaternion.TryMultiply(Body.Rotation,Local.Rotation,out var Rotation));
        return (Body.Position+Offset,Rotation);
    }
    internal static void Require(bool Condition){
        if(!Condition){throw new InvalidOperationException("部品を読み書きできないか、計算を表せない");}
    }
    public void Dispose(){
        GeneratedGameLoop.Shutdown(ref this.State,ref this.Systems,this.Host);
        this.Host.Dispose();
    }
}
