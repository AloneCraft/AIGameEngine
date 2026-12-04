using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Numerics.World;
using AIGameEngine.Numerics.World.Terrain;
namespace AIGameEngine.Runtime.Physics;
public readonly record struct PhysicsRay(Logical.Vector3 Origin,Logical.Vector3 Direction,LogicalScalar MaxDistance){
    public PhysicsRay(Logical.Vector3 Origin,Logical.Vector3 Direction,int MaxDistance):this(Origin,Direction,LogicalScalar.FromInt64(MaxDistance)){}
    internal bool TryExpressInFrame(ReferenceFrameSnapshot Frames,ReferenceFrameId Source,ReferenceFrameId Target,
        out PhysicsRay Ray,out LogicalQuaternion Rotation){
        Ray=default;
        Rotation=default;
        if(!Frames.TryTransformRigidPoint(this.Origin,Source,Target,out var LocalOrigin,out var LocalRotation)
            ||!LocalRotation.TryRotate(this.Direction,out var LocalDirection)){return false;}
        Ray=new(LocalOrigin,LocalDirection,this.MaxDistance);
        Rotation=LocalRotation;
        return true;
    }
    internal PhysicsQueryResult RaycastInFrame(ReferenceFrameSnapshot Frames,ReferenceFrameId RayFrame,ReferenceFrameId TargetFrame,
        IReadOnlyPhysicsWorld?TargetWorld,PhysicsLayerMask Layers,List<PhysicsRayHit>Results){
        if(!Frames.Contains(RayFrame)||!Frames.Contains(TargetFrame)||this.MaxDistance<LogicalScalar.Zero){
            return new(PhysicsQueryStatus.InvalidInput,0);
        }
        var Start=Results.Count;
        try{
            if(this.Direction.LengthSquared.IsZero){return new(PhysicsQueryStatus.InvalidInput,0);}
            if(RayFrame==TargetFrame){
                return TargetWorld?.Raycast(this,Layers,Results)??new(PhysicsQueryStatus.Success,0);
            }
            if(!this.TryExpressInFrame(Frames,RayFrame,TargetFrame,out var Query,out var Rotation)){
                return new(PhysicsQueryStatus.ReferenceFrameTransformFailed,0);
            }
            if(TargetWorld is null){return new(PhysicsQueryStatus.Success,0);}
            var Result=TargetWorld.Raycast(Query,Layers,Results);
            if(Result.Status!=PhysicsQueryStatus.Success){return Result;}
            var ToRayFrame=Rotation.Conjugate();
            for(var Index=Start;Index<Results.Count;Index++){
                var Hit=Results[Index];
                // 剛体変換ではレイの距離パラメーターが共通なので、元の式から位置を復元する。
                if(!ToRayFrame.TryRotate(Hit.Normal,out var Normal)){throw new OverflowException();}
                Results[Index]=Hit with{Point=this.Origin+this.Direction*Hit.Distance,Normal=Normal};
            }
            return Result;
        }catch(OverflowException){
            Results.RemoveRange(Start,Results.Count-Start);
            return new(PhysicsQueryStatus.NumericOverflow,0);
        }
    }
}
public readonly record struct PhysicsRayHit(Entity Entity,ulong StableId,LogicalScalar Distance,Logical.Vector3 Point,Logical.Vector3 Normal);
/// <summary>ヒットしたコライダーの所属枠と、レイの枠で表されたヒット。</summary>
public readonly record struct FramedPhysicsRayHit(ReferenceFrameId ColliderFrame,PhysicsRayHit Hit);
public readonly record struct PhysicsOverlapHit(Entity Entity,ulong StableId);
/// <summary>指定された二つの物理領域における広域判定の候補。ID はそれぞれの領域内で一意。</summary>
public readonly record struct PhysicsContactCandidatePair(PhysicsOverlapHit First,PhysicsOverlapHit Second);
/// <summary>二領域の接触点。オフセットと法線は第一領域の軸で表し、法線は第一ボディから第二ボディを向く。</summary>
public readonly record struct PhysicsCrossFrameContact(
    PhysicsContactCandidatePair Pair,Logical.Vector3 FirstBodyOrigin,Logical.Vector3 Offset,Logical.Vector3 Normal,
    LogicalScalar Penetration,uint FeatureId,bool IsTrigger);
/// <summary>球同士の接触時刻。時刻は移動区間内の比率、法線は第一領域の軸で第一球から第二球を向く。</summary>
public readonly record struct PhysicsCrossFrameSphereImpact(LogicalScalar Fraction,Logical.Vector3 Normal);
internal readonly record struct CrossFrameSphereImpactSample(ulong Tick,LogicalScalar Seconds,ReferenceFrameId FirstFrame,
    ReferenceFrameId SecondFrame,PhysicsCrossFrameContact Contact,LogicalScalar?Penetration,LogicalScalar NormalImpulse);
/// <summary>
/// 問い合わせ形状がボディに貫入している箇所。<see cref="Normal"/> は問い合わせ形状からボディへ向く。<see cref="SurfaceNormal"/> は接触面自体の外向き法線（
/// 問い合わせ形状側を向く三角形の面法線で、辺や角では接触法線と異なる）。
/// </summary>
public readonly record struct PhysicsShapeContact(Entity Entity,ulong StableId,Logical.Vector3 Point,Logical.Vector3 Normal,LogicalScalar Penetration,Logical.Vector3 SurfaceNormal)
#if CGE_BROWSER_ECS_PROFILING
{
    internal string? SourceCollider { get; init; }
    internal uint? SourceTriangle { get; init; }
}
#else
;
#endif
public readonly record struct PhysicsSweepHit(Entity Entity,ulong StableId,LogicalScalar Distance,Logical.Vector3 Point,Logical.Vector3 Normal);
public readonly record struct PhysicsContactPoint(
    Logical.Vector3 Position,Logical.Vector3 Normal,LogicalScalar Penetration,
    LogicalScalar AccumulatedNormalImpulse);
public readonly record struct PhysicsContactManifold(
    ulong PairId,Entity First,Entity Second,IReadOnlyList<PhysicsContactPoint>Points){
    /// <summary>直接の球同士の狭域判定で確定した演算経路。出所が記録されていない接触は null。</summary>
    public SphereContactArithmetic?SphereArithmetic{get;init;}
    /// <summary>球同士の狭域判定で演算精度を選んだ理由。選択を記録していない接触は null。</summary>
    public SphereContactPrecisionReason?SpherePrecisionReason{get;init;}
    internal ulong?ConstraintIslandId{get;init;}
}
public enum PhysicsQueryStatus:byte{
    Success,
    InvalidInput,
    NumericOverflow,
    ReferenceFrameTransformFailed,
}
public readonly record struct PhysicsQueryResult(PhysicsQueryStatus Status,int AddedCount);
public enum PhysicsUpdateStatus:byte{
    Success,
    InvalidInput,
    InvalidMass,
    InvalidShape,
    NumericOverflow,
    CapacityExceeded,
}
public enum PhysicsFaultType:ushort{
    NumericOverflow,
    InvalidMass,
    InvalidQuaternion,
    InvalidHierarchy,
    InvalidScale,
    ReferenceFrameMismatch,
    CacheMismatch,
    InvalidShape,
}
public enum PhysicsEventType:ushort{
    ContactBegin,
    ContactPersist,
    ContactEnd,
    TriggerBegin,
    TriggerEnd,
    Sleep,
    Wake,
    BondBroken,
    Fault,
}
public readonly record struct PhysicsEvent(ulong Tick,ulong PairId,PhysicsEventType Type,Entity First,Entity Second,LogicalScalar Impulse,PhysicsFaultType Fault){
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
        if(Result!=0){
            return Result;
        }else{
            return Left.Impulse.CompareTo(Right.Impulse);
        }
    }
    private static int CompareEntity(Entity Left,Entity Right){
        var Result=Left.Id.CompareTo(Right.Id);
        if(Result!=0){
            return Result;
        }else{
            return Left.Generation.CompareTo(Right.Generation);
        }
    }
}
public readonly record struct PhysicsBodyState(
    Entity Entity,ulong StableId,PhysicsMotionType?MotionType,
    Logical.Vector3 Position,LogicalQuaternion Rotation,PhysicsVelocity Velocity,
    bool IsSleeping,ushort SleepTicks){
    /// <summary>速度の刻みにまだ変換できていない直線インパルス（N·s）。</summary>
    public Logical.Vector3 DeferredLinearImpulse{get;init;}
    /// <summary>角速度にまだ変換できていないワールド軸の角インパルス（N·m·s）。</summary>
    public Logical.Vector3 DeferredAngularImpulse{get;init;}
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
            Result=this with{Position=Position};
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
        Result=this with{
            Position=Position,Rotation=Rotation,Velocity=new PhysicsVelocity{Linear=Linear,Angular=Angular},
            DeferredLinearImpulse=LinearImpulse,DeferredAngularImpulse=AngularImpulse
        };
        return true;
    }
}
public readonly record struct PhysicsBodyDescription(
    Entity Entity,ulong StableId,Collider Collider,RigidBody?RigidBody,
    Logical.Vector3 Position,LogicalQuaternion Rotation,PhysicsVelocity Velocity){
    public static PhysicsBodyDescription CreateStaticBox(Entity Entity,Logical.Vector3 Position,Logical.Vector3 HalfExtents)=>new(
        Entity,checked((ulong)Entity.Id),new Collider{Shape=ColliderShape.Box,HalfExtents=HalfExtents},null,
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
        return new(Entity,StableId,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=AssetId},null,
            Cell.Anchor,LogicalQuaternion.Identity,PhysicsVelocity.Zero);
    }
    public static PhysicsBodyDescription CreateDynamicBox(Entity Entity,Logical.Vector3 Position,Logical.Vector3 HalfExtents,LogicalScalar Mass)=>new(
        Entity,checked((ulong)Entity.Id),new Collider{Shape=ColliderShape.Box,HalfExtents=HalfExtents},
        new RigidBody{MotionType=PhysicsMotionType.Dynamic,Mass=Mass},Position,LogicalQuaternion.Identity,PhysicsVelocity.Zero);
}
public interface IReadOnlyPhysicsWorld{
    int BodyCount{get;}
    IReadOnlyList<PhysicsEvent>Events{get;}
    PhysicsQueryResult Raycast(in PhysicsRay Ray,PhysicsLayerMask Layers,List<PhysicsRayHit>Results);
    PhysicsQueryResult Sweep(in Collider Shape,in Logical.Vector3 Origin,in Logical.Vector3 Direction,LogicalScalar Distance,PhysicsLayerMask Layers,List<PhysicsSweepHit>Results);
    PhysicsQueryResult Overlap(in PhysicsAabb Bounds,PhysicsLayerMask Layers,List<PhysicsOverlapHit>Results);
    bool TryGetBodyState(Entity Entity,out PhysicsBodyState State);
}
public enum PhysicsCommandType:byte{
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
}
/// <summary>
/// 1ティック分のコマンド。<see cref="PhysicsCommandType.ForceAtPoint"/> の場合、<see cref="Point"/> はワールド座標上の力点を表す。
/// <see cref="PhysicsCommandType.SetVelocity"/> の場合は角速度を表し、線速度は <see cref="Vector"/> に格納する。他のコマンドではゼロのま
/// まにする。
/// </summary>
public readonly record struct PhysicsCommand(
    ulong TargetTick,ulong SourceStableId,uint Sequence,PhysicsCommandType Type,
    Entity Entity,Logical.Vector3 Vector,LogicalQuaternion Rotation,Logical.Vector3 Point=default);
public sealed class PhysicsCommands{
    private readonly AIGameEngine.Runtime.Simulation.SimulationCommandBuffer<PhysicsCommand>Buffer=new();
    public IReadOnlyList<AIGameEngine.Runtime.Simulation.SimulationCommand<PhysicsCommand>>Pending=>this.Buffer.Pending;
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
    internal int Commit(ulong Tick,List<AIGameEngine.Runtime.Simulation.SimulationCommand<PhysicsCommand>>Results)=>this.Buffer.Commit(Tick,Results);
    private void Enqueue(ulong Tick,ulong SourceStableId,uint Sequence,PhysicsCommandType Type,Entity Entity,Logical.Vector3 Vector,LogicalQuaternion Rotation,Logical.Vector3 Point=default)=>
        this.Enqueue(new PhysicsCommand(Tick,SourceStableId,Sequence,Type,Entity,Vector,Rotation,Point));
    internal void Enqueue(in PhysicsCommand Command)=>
        this.Buffer.Enqueue(new AIGameEngine.Runtime.Simulation.SimulationCommand<PhysicsCommand>(
            Command.TargetTick,Command.SourceStableId,Command.Sequence,Command));
}
