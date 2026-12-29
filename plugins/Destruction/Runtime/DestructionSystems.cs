using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Character;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
namespace CSharpGameEngine.Destruction;
/// <summary>実行時に破壊プラグインが作成する Entity（描画用破片、分離破片のボディ、固定破片のボディ）を登録する（ADR-0078/M0113）。アーキタイプは固定集合なので、ここで宣言する。</summary>
public struct DestructionShapes:ISystem {
    public void Spawn(ref Transform Transform,ref FragmentMesh Mesh,ref DestructibleFragment Fragment){}
    public void Spawn(ref Transform Transform,ref Collider Collider,ref RigidBody Body,ref PhysicsRotation Rotation,ref PhysicsVelocity Velocity,ref PhysicsStableId StableId,ref DestructiblePiece Piece){}
    public void Spawn(ref Transform Transform,ref Collider Collider,ref PhysicsRotation Rotation,ref PhysicsStableId StableId,ref DestructiblePiece Piece){}
    public void Spawn(ref DestructibleFracture Fracture){}
    public void Spawn(ref DestructionTouch Touch){}
    public void Spawn(ref ForceFieldPush Push){}
}
/// <summary>固定ティックの始めに、<see cref="Destruction"/> の控えを ECS の記録に合わせる。ふだんは記録と触れた相手を集めるだけで、保存から読み直した後だけ控えを作り直す。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
public struct DestructionBegin:IWorldSystem {
    public void Update(Destruction Destruction)=>Destruction.Begin();
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(DestructionBegin))]
public struct DestructionCollect:ISystem {
    public void Update(Entity Entity,in DestructibleFracture Fracture,Destruction Destruction,in State State)=>Destruction.Hold(Entity,Fracture.Root,in State);
    public void Update(Entity Entity,in DestructionTouch Touch,Destruction Destruction)=>Destruction.Hold(Entity,in Touch);
    public void Update(in ForceFieldPush Push,Destruction Destruction)=>Destruction.Hold(in Push);
}
/// <summary>読み直した記録の、破片の Entity を集める。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(DestructionCollect))]
public struct DestructionGather:ISystem {
    public void Update(Entity Entity,in DestructiblePiece Piece,Destruction Destruction)=>Destruction.Gather(Entity,in Piece);
    public void Update(Entity Entity,in DestructibleFragment Fragment,Destruction Destruction)=>Destruction.Gather(Entity,in Fragment);
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(DestructionGather))]
public struct DestructionAdopt:IWorldSystem {
    public void Update(Destruction Destruction,IPhysicsHost Host,ref State State)=>Destruction.Adopt(Host,ref State);
}
/// <summary>各 <see cref="Destructible"/> を、存在して最初の固定ティックに読み込む（一度だけ。問題は一度だけ出力し、<see cref="DestructibleState.Problem"/> に保持する）。読み込む前の保存へ戻った物は、もう一度読み込む。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(DestructionAdopt))]
public struct DestructibleLoad:ISystem {
    public void Update(Entity Entity,ref Transform Transform,ref Destructible Destructible,ref DestructibleState Runtime,Destruction Destruction,ref State State){
        if(Runtime.Attempted&&(Runtime.Problem is not null||Destruction.Knows(Entity))){ return; }
        Destruction.Load(Entity,in Transform,in Destructible,ref Runtime,ref State);
    }
}
/// <summary>
/// <see cref="DestructionImpact"/> を持つキャラクターが、今ティックに破壊可能オブジェクト（またはその破片）へ衝突しようとしている場合、衝突させる。接触点にはキャラクターの
/// 質量と接近速度の積に相当するひずみを加え、分離中の破片は、キャラクターと破片の換算質量と接近速度の積の力積で押す（破片は接近速度より速くならない）。物理ステップ後、キャラクターの移動前に実行するため、接近速度には到達時の値を使う。M0124：ひずみが衝撃（内部ひずみに加算）
/// になるのは、そのボディへの接触を始めたティックだけ。
/// </summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(PhysicsTransformWriteback))]
[RunsBefore(typeof(CharacterMotionUpdate))]
public struct DestructionImpacts:ISystem {
    public void Update(Entity Entity,ref Transform Transform,ref CharacterMotion Motion,ref CharacterMotionState Moving,ref DestructionImpact Impact,Destruction Destruction,IPhysicsHost Host,ref State State){
        if(!Host.Physics.TryGetSimulatedDomain(Transform.Frame,out var Domain)||State.FixedTickRate<=0||Destruction.Count==0){ return; }
        var Velocity=Moving.Velocity;
        if(Velocity.LengthSquared<=Impact.MinimumSpeed*Impact.MinimumSpeed){ return; }
        var Step=LogicalScalar.One/LogicalScalar.FromInt64(State.FixedTickRate);
        var Radius=Motion.CapsuleRadius;
        var SegmentHalf=Motion.CapsuleHalfHeight-Radius;
        LogicalScalar HalfHeight;
        if(SegmentHalf<LogicalScalar.Zero){ HalfHeight=LogicalScalar.Zero; } else { HalfHeight=SegmentHalf; }
        var Capsule=new Collider { Shape=ColliderShape.Capsule,Radius=Radius,HalfHeight=HalfHeight };
        List<PhysicsShapeContact>Contacts=[];
        Domain.MutableWorld.CollectContacts(Capsule,Transform.Position+Velocity*Step,CharacterTilt.Of(Moving.Tilt),Motion.CollidesWith,Contacts);
        var Sequence=0u;
        foreach(var Contact in Contacts){
            if(!Destruction.Owns(Contact.Entity)){ continue; }
            var Approach=Logical.Vector3.Dot(Velocity,Contact.Normal);
            if(Approach<Impact.MinimumSpeed){ continue; }
            var Impulse=Impact.Mass*Approach;
            Destruction.ApplyCharacterImpulse(Entity,Contact.Entity,Contact.Point,Impulse,ref State);
            if(Domain.World.TryGetBodyState(Contact.Entity,out var Body)&&Body.MotionType==PhysicsMotionType.Dynamic
                &&State.World.TryGetComponent(Contact.Entity,out RigidBody Rigid)&&Rigid.Mass>LogicalScalar.Zero){
                // 動く破片は、キャラクターと破片の換算質量 M·m/(M+m) で押す（くっつく衝突）。破片の速さは接近速度を超えない。
                // キャラクターの質量だけで押すと、軽い破片が接近速度の何倍もの速さで飛び、上から踏むと床を抜けた。
                var Push=Impact.Mass*Rigid.Mass/(Impact.Mass+Rigid.Mass)*Approach;
                Domain.Commands.Impulse(State.FixedTick+1,(1UL<<61)|(ulong)(uint)Entity.Index,Sequence++,Contact.Entity,Contact.Normal*Push);
            }
        }
    }
}
/// <summary>各 <see cref="StrainField"/> を、このティックの<see cref="Destruction"/>処理（最初のティック、または繰り返し設定時は毎ティック）へ渡す。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(PhysicsStep))]
[RunsBefore(typeof(DestructionStep))]
public struct StrainFieldApply:ISystem {
    public void Update(Entity Entity,ref Transform Transform,ref StrainField Field,ref StrainFieldState Runtime,Destruction Destruction,ref State State){
        if(Runtime.Fired&&!Field.Repeat){ return; }
        if(RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out var World)!=FixedTransformResolveStatus.Success){ return; }
        Runtime.Fired=true;
        Destruction.ApplyStrain(new Logical.Vector3(World.M41,World.M42,World.M43),Field.Radius,Field.Strain);
    }
}
/// <summary>ティックの破壊処理（<see cref="Destruction"/>）。物理ステップと衝撃処理の後、ボディの状態を書き戻す前に実行する。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(PhysicsStep))]
[RunsAfter(typeof(DestructionImpacts))]
public struct DestructionStep:IWorldSystem {
    public void Update(Destruction Destruction,IPhysicsHost Host,ref State State){
        if(State.ExecutionMode!=EngineExecutionMode.Runtime||Destruction.Count==0){ return; }
        Destruction.Step(Host,ref State);
    }
}
/// <summary>すべての <see cref="ForceField"/> の周囲にある移動中のボディを押す（フィールドの有効期間中、各ボディにつき一度）。力は次のティックに適用する。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(DestructionStep))]
public struct ForceFieldApply:ISystem {
    public void Update(Entity Entity,ref Transform Transform,ref ForceField Field,ref ForceFieldState Runtime,Destruction Destruction,IPhysicsHost Host,ref State State){
        if(State.ExecutionMode!=EngineExecutionMode.Runtime||!Host.Physics.TryGetSimulatedDomain(Transform.Frame,out _)){ return; }
        if(RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out var World)!=FixedTransformResolveStatus.Success){ return; }
        Destruction.Push(Entity,new Logical.Vector3(World.M41,World.M42,World.M43),in Field,ref Runtime,Host,ref State);
    }
}
/// <summary>
/// 描画用の各破片をボディの位置に配置する。ボディの位置に、その回転（<c>PhysicsRotation</c> がある場合はその回転）で回転させた破片のオフセットを加える。物理処理によるボディ状態の書
/// き戻し後に実行し、このティックの姿勢で破片を描画する。
/// </summary>
[SystemPhase(SystemPhase.PostPhysics)]
public struct DestructionFollow:ISystem {
    public void Update(ref Transform Transform,in DestructibleFragment Fragment,in State State){
        if(!Destruction.TryPlace(Fragment.Body,State.World,out var Body)){ return; }
        var Rotation=Body.Rotation;
        if(!Rotation.TryRotate(Fragment.Offset,out var Offset)){ return; }
        Transform.Position=Body.Position+Offset;
        Transform.Rotation=Rotation;
    }
}
/// <summary>破片の姿勢の記録。1 コマは 1 ティックで、いちばん古いコマから順に並ぶ。</summary>
internal sealed class DestructionRecording(int Fragments) {
    internal readonly record struct Pose(bool Alive,Logical.Vector3 Position,LogicalQuaternion Rotation);
    internal readonly int Fragments=Fragments;
    private readonly List<Pose[]>Frames=[];
    private int First;
    internal int Count=>this.Frames.Count;
    internal void Clear(){
        this.Frames.Clear();
        this.First=0;
    }
    /// <summary>次のコマの書き込み先。<paramref name="Limit"/> コマを超えたら、いちばん古いコマを使い回す。</summary>
    internal Pose[]Next(int Limit){
        if(this.Frames.Count<Limit){
            var Frame=new Pose[this.Fragments];
            // 一周した後で上限が増えたときも、古い順を保つ。
            int InsertAt;
            if(this.First==0){ InsertAt=this.Frames.Count; } else { InsertAt=this.First; }
            this.Frames.Insert(InsertAt,Frame);
            if(this.First!=0){ this.First++; }
            return Frame;
        }
        var Oldest=this.Frames[this.First];
        this.First=(this.First+1)%this.Frames.Count;
        return Oldest;
    }
    internal Pose[]At(int Frame)=>this.Frames[(this.First+Frame)%this.Frames.Count];
}
/// <summary>破片の動きを記録し、再生中は破片の見た目を記録の姿勢に置く。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
[RunsAfter(typeof(DestructionFollow))]
public struct DestructionReplayUpdate:ISystem {
    public void Update(Entity Entity,in DestructionReplay Replay,ref DestructionReplayState Runtime,Destruction Destruction,ref State State){
        var Visuals=Destruction.VisualsOf(Entity);
        if(Visuals.Length==0||State.FixedTickRate<=0){ return; }
        if(Runtime.Recording is null||Runtime.Recording.Fragments!=Visuals.Length){ Runtime.Recording=new(Visuals.Length); }
        var Recording=Runtime.Recording;
        var Entered=Runtime.Previous!=Replay.Mode;
        Runtime.Previous=Replay.Mode;
        if(Replay.Mode==DestructionReplayMode.Record){
            if(Entered){ Recording.Clear(); }
            var Frame=Recording.Next(Math.Clamp((int)(Replay.Seconds*State.FixedTickRate),2,36000));
            for(var Index=0;Index<Visuals.Length;Index++){
                if(State.World.TryGetComponent(Visuals[Index],out Transform Place)){
                    Frame[Index]=new(true,Place.Position,Place.Rotation);
                }else{
                    Frame[Index]=default;
                }
            }
            Runtime.Length=(Recording.Count-1)/(float)State.FixedTickRate;
            Runtime.Time=Runtime.Length;
            return;
        }
        if(Replay.Mode!=DestructionReplayMode.Play||Recording.Count<2){ return; }
        if(Entered){
            if(Replay.Speed<0f){ Runtime.Time=Runtime.Length; } else { Runtime.Time=0f; }
        }else{
            Runtime.Time=Math.Clamp(Runtime.Time+Replay.Speed/State.FixedTickRate,0f,Runtime.Length);
        }
        var At=Runtime.Time*State.FixedTickRate;
        var Before=Math.Clamp((int)At,0,Recording.Count-2);
        var Rest=LogicalScalar.FromSingle(Math.Clamp(At-Before,0f,1f));
        var (From,To)=(Recording.At(Before),Recording.At(Before+1));
        for(var Index=0;Index<Visuals.Length;Index++){
            if(!From[Index].Alive||!To[Index].Alive||!State.World.TryGetComponent(Visuals[Index],out Transform Place)){ continue; }
            Place.Position=From[Index].Position+(To[Index].Position-From[Index].Position)*Rest;
            Place.Rotation=Blend(From[Index].Rotation,To[Index].Rotation,Rest);
            State.World.TrySetComponent(Visuals[Index],in Place);
        }
    }
    private static LogicalQuaternion Blend(LogicalQuaternion From,LogicalQuaternion To,LogicalScalar Rest){
        var Keep=LogicalScalar.One-Rest;
        // 同じ向きを表す 2 つの値のうち、近い方へ混ぜる。
        if(From.R*To.R+From.U*To.U+From.F*To.F+From.W*To.W<LogicalScalar.Zero){ Rest=-Rest; }
        LogicalQuaternion Mixed=new(From.R*Keep+To.R*Rest,From.U*Keep+To.U*Rest,From.F*Keep+To.F*Rest,From.W*Keep+To.W*Rest);
        if(Mixed.TryNormalize(out var Unit)){ return Unit; }
        return From;
    }
}
/// <summary>Entity が消えた（シーンのアンロードまたは破棄）破壊可能オブジェクトのボディと描画用破片と記録を、次のティックに削除する。破壊可能オブジェクトが消えたティック内に作成されたボディは、そのティック中には破棄できないため。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
public struct DestructionOrphans:ISystem {
    public void Update(Entity Entity,ref DestructiblePiece Piece,ref State State){
        if(!State.World.IsAlive(Piece.Root)){ State.World.DestroyDeferred(Entity); }
    }
    public void Update(Entity Entity,ref DestructibleFragment Fragment,ref State State){
        if(!State.World.IsAlive(Fragment.Root)){ State.World.DestroyDeferred(Entity); }
    }
    public void Update(Entity Entity,in DestructibleFracture Fracture,ref State State){
        if(!State.World.IsAlive(Fracture.Root)){ State.World.DestroyDeferred(Entity); }
    }
    public void Update(Entity Entity,in DestructionTouch Touch,ref State State){
        if(!State.World.IsAlive(Touch.Character)||!State.World.IsAlive(Touch.Body)){ State.World.DestroyDeferred(Entity); }
    }
    public void Update(Entity Entity,in ForceFieldPush Push,ref State State){
        if(!State.World.IsAlive(Push.Field)||!State.World.IsAlive(Push.Body)){ State.World.DestroyDeferred(Entity); }
    }
}
