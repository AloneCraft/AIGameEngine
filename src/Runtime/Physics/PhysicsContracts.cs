using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.World;
using CSharpGameEngine.World.Terrain;

namespace CSharpGameEngine.Runtime.Physics;

public readonly record struct PhysicsRay(Logical.Vector3 Origin,Logical.Vector3 Direction,LogicalScalar MaxDistance) {
    public PhysicsRay(Logical.Vector3 Origin,Logical.Vector3 Direction,int MaxDistance):this(Origin,Direction,LogicalScalar.FromInt64(MaxDistance)){}
}

public readonly record struct PhysicsRayHit(Entity Entity,ulong StableId,LogicalScalar Distance,Logical.Vector3 Point,Logical.Vector3 Normal);
public readonly record struct PhysicsOverlapHit(Entity Entity,ulong StableId);
/// <summary>
/// 問い合わせ形状がボディに貫入している箇所。<see cref="Normal"/> は問い合わせ形状からボディへ向く。<see cref="SurfaceNormal"/> は接触面自体の外向き法線（
/// 問い合わせ形状側を向く三角形の面法線で、辺や角では接触法線と異なる）。
/// </summary>
public readonly record struct PhysicsShapeContact(Entity Entity,ulong StableId,Logical.Vector3 Point,Logical.Vector3 Normal,LogicalScalar Penetration,Logical.Vector3 SurfaceNormal);
public readonly record struct PhysicsSweepHit(Entity Entity,ulong StableId,LogicalScalar Distance,Logical.Vector3 Point,Logical.Vector3 Normal);
public readonly record struct PhysicsContactPoint(
    Logical.Vector3 Position,Logical.Vector3 Normal,LogicalScalar Penetration,
    LogicalScalar AccumulatedNormalImpulse);
public readonly record struct PhysicsContactManifold(
    ulong PairId,Entity First,Entity Second,IReadOnlyList<PhysicsContactPoint> Points) {
    /// <summary>直接の球同士の狭域判定で確定した演算経路。出所が記録されていない接触は null。</summary>
    public SphereContactArithmetic? SphereArithmetic { get;init; }
}

public enum PhysicsQueryStatus:byte {
    Success,
    InvalidInput,
    NumericOverflow,
}

public readonly record struct PhysicsQueryResult(PhysicsQueryStatus Status,int AddedCount);

public enum PhysicsUpdateStatus:byte {
    Success,
    InvalidInput,
    InvalidMass,
    InvalidShape,
    NumericOverflow,
}

public enum PhysicsFaultType:ushort {
    NumericOverflow,
    InvalidMass,
    InvalidQuaternion,
    InvalidHierarchy,
    InvalidScale,
    ReferenceFrameMismatch,
    CacheMismatch,
    InvalidShape,
}

public enum PhysicsEventType:ushort {
    ContactBegin,
    ContactPersist,
    ContactEnd,
    TriggerBegin,
    TriggerEnd,
    Sleep,
    Wake,
    BondBroken,
    Fault,
    /// <summary>関節が、支えきれない力で外れた。</summary>
    JointBroken,
}

public readonly record struct PhysicsEvent(ulong Tick,ulong PairId,PhysicsEventType Type,Entity First,Entity Second,LogicalScalar Impulse,PhysicsFaultType Fault) {
    internal static int Compare(in PhysicsEvent Left,in PhysicsEvent Right){
        var Result=Left.Tick.CompareTo(Right.Tick);
        if(Result!=0){return Result;}
        Result=Left.PairId.CompareTo(Right.PairId);
        if(Result!=0){return Result;}
        Result=Left.Type.CompareTo(Right.Type);
        if(Result!=0){return Result;}
        Result=CompareEntity(Left.First,Right.First);
        if(Result!=0){return Result;}
        Result=CompareEntity(Left.Second,Right.Second);
        if(Result!=0){return Result;}
        Result=Left.Fault.CompareTo(Right.Fault);
        return Result!=0?Result:Left.Impulse.CompareTo(Right.Impulse);
    }

    private static int CompareEntity(Entity Left,Entity Right){
        var Result=Left.Id.CompareTo(Right.Id);
        return Result!=0?Result:Left.Generation.CompareTo(Right.Generation);
    }
}

public readonly record struct PhysicsBodyState(
    Entity Entity,ulong StableId,PhysicsMotionType? MotionType,
    Logical.Vector3 Position,LogicalQuaternion Rotation,PhysicsVelocity Velocity,
    bool IsSleeping,ushort SleepTicks) {
    /// <summary>速度の刻みにまだ変換できていない直線インパルス（N·s）。</summary>
    public Logical.Vector3 DeferredLinearImpulse { get; init; }
    /// <summary>角速度にまだ変換できていないワールド軸の角インパルス（N·m·s）。</summary>
    public Logical.Vector3 DeferredAngularImpulse { get; init; }

    /// <summary>固定された剛体座標枠に対して、同じ時刻の剛体状態を表し直す。</summary>
    public bool TryExpressInFrame(ReferenceFrameSnapshot Frames,ReferenceFrameId Source,ReferenceFrameId Target,out PhysicsBodyState Result){
        if(!Frames.TryTransformRigidPoint(this.Position,Source,Target,out var Position,out var FrameRotation)){
            Result=default;
            return false;
        }
        return this.TryExpressInFrame(Position,FrameRotation,out Result);
    }

    /// <summary>移動・回転する参照系の間で、同じ時刻の姿勢と相対速度を表し直す。</summary>
    public bool TryExpressInMovingFrame(ReferenceFrameSnapshot Frames,ReferenceFrameId Source,ReferenceFrameId Target,out PhysicsBodyState Result){
        Result=default;
        if(!Frames.TryTransformRigidMotion(this.Position,new(this.Velocity.Linear,this.Velocity.Angular),Source,Target,
            out var Position,out var Rotation,out var Motion)
            ||!(this with{Velocity=default}).TryExpressInFrame(Position,Rotation,out var Pose)){return false;}
        Result=Pose with{Velocity=new PhysicsVelocity{Linear=Motion.Linear,Angular=Motion.Angular}};
        return true;
    }

    internal bool TryExpressInFrame(Logical.Vector3 Position,LogicalQuaternion FrameRotation,out PhysicsBodyState Result){
        if(FrameRotation==LogicalQuaternion.Identity){
            Result=this with { Position=Position };
            return true;
        }
        if(!LogicalQuaternion.TryMultiply(FrameRotation,this.Rotation,out var Rotation)
            ||!Rotation.TryNormalize(out Rotation)
            ||!FrameRotation.TryRotate(this.Velocity.Linear,out var Linear)
            ||!FrameRotation.TryRotate(this.Velocity.Angular,out var Angular)
            ||!FrameRotation.TryRotate(this.DeferredLinearImpulse,out var LinearImpulse)
            ||!FrameRotation.TryRotate(this.DeferredAngularImpulse,out var AngularImpulse)){
            Result=default;
            return false;
        }
        Result=this with {
            Position=Position,Rotation=Rotation,Velocity=new PhysicsVelocity { Linear=Linear,Angular=Angular },
            DeferredLinearImpulse=LinearImpulse,DeferredAngularImpulse=AngularImpulse
        };
        return true;
    }
}

public readonly record struct PhysicsBodyDescription(
    Entity Entity,ulong StableId,Collider Collider,RigidBody? RigidBody,
    Logical.Vector3 Position,LogicalQuaternion Rotation,PhysicsVelocity Velocity){
    public static PhysicsBodyDescription CreateStaticBox(Entity Entity,Logical.Vector3 Position,Logical.Vector3 HalfExtents)=>new(
        Entity,checked((ulong)Entity.Id),new Collider { Shape=ColliderShape.Box,HalfExtents=HalfExtents },null,
        Position,LogicalQuaternion.Identity,PhysicsVelocity.Zero);
    /// <summary>物理用に選んだ地形セルの論理頂点を登録し、その基準点に置く静的ボディの記述を返す。
    /// 親座標枠が動く場合は <see cref="DeterministicPhysicsWorld.SynchronizeTerrainCell"/> で現在の参照系に同期する。
    /// 同じ地形は同じアセットを使い、高さや解像度を変更した場合は新しいアセット ID を使う。</summary>
    public static PhysicsBodyDescription CreateStaticTerrainCell(Entity Entity,string AssetId,TerrainCellMesh Cell,PhysicsShapeCatalog Shapes){
        ArgumentNullException.ThrowIfNull(Cell);
        ArgumentNullException.ThrowIfNull(Shapes);
        var StableId=checked((ulong)Entity.Id);
        var Vertices=Array.ConvertAll(Cell.WorldPositions,Point=>Point-Cell.Anchor);
        var Indices=Array.ConvertAll(Cell.Indices,Index=>checked((int)Index));
        Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh(AssetId,Vertices,Indices));
        return new(Entity,StableId,new Collider { Shape=ColliderShape.StaticTriangleMesh,Asset=AssetId },null,
            Cell.Anchor,LogicalQuaternion.Identity,PhysicsVelocity.Zero);
    }
    public static PhysicsBodyDescription CreateDynamicBox(Entity Entity,Logical.Vector3 Position,Logical.Vector3 HalfExtents,LogicalScalar Mass)=>new(
        Entity,checked((ulong)Entity.Id),new Collider { Shape=ColliderShape.Box,HalfExtents=HalfExtents },
        new RigidBody { MotionType=PhysicsMotionType.Dynamic,Mass=Mass },Position,LogicalQuaternion.Identity,PhysicsVelocity.Zero);
}

public interface IReadOnlyPhysicsWorld {
    int BodyCount { get; }
    IReadOnlyList<PhysicsEvent> Events { get; }
    PhysicsQueryResult Raycast(in PhysicsRay Ray,PhysicsLayerMask Layers,List<PhysicsRayHit> Results);
    PhysicsQueryResult Sweep(in Collider Shape,in Logical.Vector3 Origin,in Logical.Vector3 Direction,LogicalScalar Distance,PhysicsLayerMask Layers,List<PhysicsSweepHit> Results);
    PhysicsQueryResult Overlap(in PhysicsAabb Bounds,PhysicsLayerMask Layers,List<PhysicsOverlapHit> Results);
    bool TryGetBodyState(Entity Entity,out PhysicsBodyState State);
}

public enum PhysicsCommandType:byte {
    Force,
    Impulse,
    Teleport,
    KinematicTarget,
    /// <summary>ワールド座標上の点に加える力（ADR-0078/M0109）。<see cref="Force"/> と同様に線速度を変化させ、重心まわりのトルクによって角速度も変化させる。</summary>
    ForceAtPoint,
    /// <summary>1ティック分のワールド座標系トルク（ADR-0078/M0109）。</summary>
    Torque,
    /// <summary>線速度と角速度を設定する（UE の SetPhysicsLinearVelocity / SetPhysicsAngularVelocity、ADR-0078/M0109）。</summary>
    SetVelocity,
    /// <summary>動的ボディをただちにスリープさせて停止する（車両に対する UE の SetSleeping(true)、ADR-0078/M0109）。以後のコマンドで起きる。</summary>
    Sleep,
    /// <summary>
    /// 1 ティック分の、水が押す力。<see cref="PhysicsCommand.Vector"/> が力（N）、<see cref="PhysicsCommand.Point"/> が重心のまわりに回す力（N·m）。
    /// 毎ティック掛かり続ける力なので、眠りに入るまでの数えを止めず、眠った物は起こさない。
    /// </summary>
    Water,
}

/// <summary>
/// 1ティック分のコマンド。<see cref="PhysicsCommandType.ForceAtPoint"/> の場合、<see cref="Point"/> はワールド座標上の力点を表す。
/// <see cref="PhysicsCommandType.SetVelocity"/> の場合は角速度を表し、線速度は <see cref="Vector"/> に格納する。他のコマンドではゼロのま
/// まにする。
/// </summary>
public readonly record struct PhysicsCommand(
    ulong TargetTick,ulong SourceStableId,uint Sequence,PhysicsCommandType Type,
    Entity Entity,Logical.Vector3 Vector,LogicalQuaternion Rotation,Logical.Vector3 Point=default);

public sealed class PhysicsCommands {
    private readonly CSharpGameEngine.Runtime.Simulation.SimulationCommandBuffer<PhysicsCommand> Buffer=new();
    public IReadOnlyList<CSharpGameEngine.Runtime.Simulation.SimulationCommand<PhysicsCommand>> Pending=>this.Buffer.Pending;
    public void Force(ulong Tick,ulong SourceStableId,uint Sequence,Entity Entity,Logical.Vector3 Force)=>this.Enqueue(Tick,SourceStableId,Sequence,PhysicsCommandType.Force,Entity,Force,LogicalQuaternion.Identity);
    public void Impulse(ulong Tick,ulong SourceStableId,uint Sequence,Entity Entity,Logical.Vector3 Impulse)=>this.Enqueue(Tick,SourceStableId,Sequence,PhysicsCommandType.Impulse,Entity,Impulse,LogicalQuaternion.Identity);
    public void Teleport(ulong Tick,ulong SourceStableId,uint Sequence,Entity Entity,Logical.Vector3 Position,LogicalQuaternion Rotation)=>this.Enqueue(Tick,SourceStableId,Sequence,PhysicsCommandType.Teleport,Entity,Position,Rotation);
    public void SetKinematicTarget(ulong Tick,ulong SourceStableId,uint Sequence,Entity Entity,Logical.Vector3 Position,LogicalQuaternion Rotation)=>this.Enqueue(Tick,SourceStableId,Sequence,PhysicsCommandType.KinematicTarget,Entity,Position,Rotation);
    /// <summary>動的ボディのワールド座標上の <paramref name="Point"/> に、1ティック分の <paramref name="Force"/>（N）を加える（ADR-0078/M0109）。</summary>
    public void ForceAtPoint(ulong Tick,ulong SourceStableId,uint Sequence,Entity Entity,Logical.Vector3 Force,Logical.Vector3 Point)=>this.Enqueue(Tick,SourceStableId,Sequence,PhysicsCommandType.ForceAtPoint,Entity,Force,LogicalQuaternion.Identity,Point);
    /// <summary>動的ボディにワールド座標系の <paramref name="Torque"/>（N·m）を1ティック分加える（ADR-0078/M0109）。</summary>
    public void Torque(ulong Tick,ulong SourceStableId,uint Sequence,Entity Entity,Logical.Vector3 Torque)=>this.Enqueue(Tick,SourceStableId,Sequence,PhysicsCommandType.Torque,Entity,Torque,LogicalQuaternion.Identity);
    /// <summary>動的ボディの線速度（m/s）と角速度（rad/s、ワールド軸）を設定し、スリープを解除する（ADR-0078/M0109）。</summary>
    public void SetVelocity(ulong Tick,ulong SourceStableId,uint Sequence,Entity Entity,Logical.Vector3 Linear,Logical.Vector3 Angular)=>this.Enqueue(Tick,SourceStableId,Sequence,PhysicsCommandType.SetVelocity,Entity,Linear,LogicalQuaternion.Identity,Angular);
    /// <summary>動的ボディを速度ゼロでスリープさせる（ADR-0078/M0109）。その後、力、力積、テレポート、速度設定のいずれかで起きる。</summary>
    public void Sleep(ulong Tick,ulong SourceStableId,uint Sequence,Entity Entity)=>this.Enqueue(Tick,SourceStableId,Sequence,PhysicsCommandType.Sleep,Entity,Logical.Vector3.Zero,LogicalQuaternion.Identity);
    internal void Water(ulong Tick,ulong SourceStableId,uint Sequence,Entity Entity,Logical.Vector3 Force,Logical.Vector3 Torque)=>this.Enqueue(Tick,SourceStableId,Sequence,PhysicsCommandType.Water,Entity,Force,LogicalQuaternion.Identity,Torque);
    internal int Commit(ulong Tick,List<CSharpGameEngine.Runtime.Simulation.SimulationCommand<PhysicsCommand>> Results)=>this.Buffer.Commit(Tick,Results);
    private void Enqueue(ulong Tick,ulong SourceStableId,uint Sequence,PhysicsCommandType Type,Entity Entity,Logical.Vector3 Vector,LogicalQuaternion Rotation,Logical.Vector3 Point=default)=>
        this.Enqueue(new PhysicsCommand(Tick,SourceStableId,Sequence,Type,Entity,Vector,Rotation,Point));
    internal void Enqueue(in PhysicsCommand Command)=>
        this.Buffer.Enqueue(new CSharpGameEngine.Runtime.Simulation.SimulationCommand<PhysicsCommand>(
            Command.TargetTick,Command.SourceStableId,Command.Sequence,Command));
}
/// <summary>当たりを、<see cref="Transform"/> の拡大と親の置き方に合わせる計算。</summary>
internal static class ColliderPlacement {
    /// <summary>当たりの寸法に拡大を掛ける。その形で表せない拡大（球の縦横の違う拡大など）と、大きさが 0 になる拡大では false。</summary>
    internal static bool TryScale(ref Collider Collider,in Logical.Vector3 Scale){
        if(Scale==Logical.Vector3.One){ return true; }
        if(Scale.R.IsZero||Scale.U.IsZero||Scale.F.IsZero){ return false; }
        var R=Magnitude(Scale.R);
        var U=Magnitude(Scale.U);
        var F=Magnitude(Scale.F);
        var Result=Collider;
        if(!TryMultiply(Collider.Center,Scale,out Result.Center)){ return false; }
        switch(Collider.Shape){
            case ColliderShape.Box:
                if(!TryMultiply(Collider.HalfExtents,new(R,U,F),out Result.HalfExtents)){ return false; }
                break;
            case ColliderShape.Sphere:
                if(R!=U||R!=F||!LogicalScalar.TryMultiply(Collider.Radius,R,out Result.Radius)){ return false; }
                break;
            case ColliderShape.Capsule:
                if(R!=F||!LogicalScalar.TryMultiply(Collider.Radius,R,out Result.Radius)
                    ||!LogicalScalar.TryMultiply(Collider.HalfHeight+Collider.Radius,U,out var Extent)){ return false; }
                Result.HalfHeight=Extent-Result.Radius;
                if(Result.HalfHeight<LogicalScalar.Zero){ Result.HalfHeight=LogicalScalar.Zero; }
                break;
            default:
                return false;
        }
        Collider=Result;
        return true;
    }
    /// <summary>親の中での置き方を、親の外での置き方にする。斜めにゆがむ組み合わせ（縦横の違う拡大の中で回っている）と、数の範囲を超えるときは false。</summary>
    internal static bool TryNest(ref Transform Inner,in Transform Outer){
        var Uniform=Outer.Scale.R==Outer.Scale.U&&Outer.Scale.R==Outer.Scale.F;
        if(!Uniform&&Inner.Rotation!=LogicalQuaternion.Identity){ return false; }
        if(!TryMultiply(Inner.Position,Outer.Scale,out var Offset)||!TryMultiply(Inner.Scale,Outer.Scale,out var Scale)){ return false; }
        var Rotation=Inner.Rotation;
        if(Outer.Rotation!=LogicalQuaternion.Identity){
            if(!Outer.Rotation.TryRotate(Offset,out Offset)
                ||!LogicalQuaternion.TryMultiply(Outer.Rotation,Inner.Rotation,out var Product)||!Product.TryNormalize(out Rotation)){ return false; }
        }
        if(!LogicalScalar.TryAdd(Offset.R,Outer.Position.R,out var PositionR)||!LogicalScalar.TryAdd(Offset.U,Outer.Position.U,out var PositionU)
            ||!LogicalScalar.TryAdd(Offset.F,Outer.Position.F,out var PositionF)){ return false; }
        Inner.Position=new(PositionR,PositionU,PositionF);
        Inner.Rotation=Rotation;
        Inner.Scale=Scale;
        return true;
    }
    /// <summary>世界での位置と向きを、親から見た値にする。親の大きさが 0 の向きがあるときと、数の範囲を超えるときは false。</summary>
    internal static bool TryLocalize(Logical.Vector3 WorldPosition,LogicalQuaternion WorldRotation,in Transform Outer,out Logical.Vector3 Position,out LogicalQuaternion Rotation){
        Position=default;
        Rotation=WorldRotation;
        if(!LogicalScalar.TrySubtract(WorldPosition.R,Outer.Position.R,out var R)||!LogicalScalar.TrySubtract(WorldPosition.U,Outer.Position.U,out var U)
            ||!LogicalScalar.TrySubtract(WorldPosition.F,Outer.Position.F,out var F)){ return false; }
        Position=new(R,U,F);
        if(Outer.Rotation!=LogicalQuaternion.Identity){
            var Inverse=Outer.Rotation.Conjugate();
            if(!Inverse.TryRotate(Position,out Position)||!LogicalQuaternion.TryMultiply(Inverse,WorldRotation,out var Product)||!Product.TryNormalize(out Rotation)){ return false; }
        }
        if(Outer.Scale==Logical.Vector3.One){ return true; }
        if(!LogicalScalar.TryDivide(Position.R,Outer.Scale.R,out R)||!LogicalScalar.TryDivide(Position.U,Outer.Scale.U,out U)||!LogicalScalar.TryDivide(Position.F,Outer.Scale.F,out F)){ return false; }
        Position=new(R,U,F);
        return true;
    }
    private static LogicalScalar Magnitude(LogicalScalar Value){
        if(Value<LogicalScalar.Zero){ return -Value; }
        return Value;
    }
    private static bool TryMultiply(in Logical.Vector3 Left,in Logical.Vector3 Right,out Logical.Vector3 Result){
        Result=default;
        if(!LogicalScalar.TryMultiply(Left.R,Right.R,out var R)||!LogicalScalar.TryMultiply(Left.U,Right.U,out var U)||!LogicalScalar.TryMultiply(Left.F,Right.F,out var F)){ return false; }
        Result=new(R,U,F);
        return true;
    }
}
