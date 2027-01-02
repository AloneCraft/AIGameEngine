using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.World;
using SimulationCommand=AIGameEngine.Runtime.Simulation.SimulationCommand<AIGameEngine.Runtime.Physics.PhysicsCommand>;

namespace AIGameEngine.Runtime.Physics;

public readonly record struct TerrainReactionImpulse(Logical.Vector3 Linear,Logical.Vector3 Angular){
    public TerrainReactionImpulse Add(in TerrainReactionImpulse Other)=>new(this.Linear+Other.Linear,this.Angular+Other.Angular);
    public TerrainReactionImpulse AddAt(Logical.Vector3 Lever,Logical.Vector3 Impulse)=>
        this.Add(new(Impulse,Logical.Vector3.Cross(Lever,Impulse)));
}

/// <param name="RestingGravity">眠ったときに受けていた重力。どこでも同じ重力だったなら null。</param>
public readonly record struct PhysicsBodyContinuation(TerrainReactionImpulse Impulse,ushort SleepTicks,bool IsSleeping,bool WakeRequested,Logical.Vector3? RestingGravity=null);
public readonly record struct CompletedPhysicsStep(ulong Tick,int TickRate,int Substeps,LogicalScalar SubstepSeconds,LogicalScalar LastSubstepSeconds);

/// <summary>ローカルのメートル座標領域に対する決定論的な剛体ワールド。外部からの操作とステップは単一の所有者が行う。</summary>
public sealed partial class DeterministicPhysicsWorld:IReadOnlyPhysicsWorld{
    private sealed class Body(in PhysicsBodyDescription Description,PhysicsShapeAsset? Asset){
        public readonly Entity Entity=Description.Entity;
        public readonly ulong StableId=Description.StableId;
        public Collider Collider=Description.Collider;
        public PhysicsShapeAsset? Asset=Asset;
        public RigidBody? RigidBody=Description.RigidBody;
        public Logical.Vector3 Position=Description.Position;
        public LogicalQuaternion Rotation=Description.Rotation;
        public PhysicsVelocity Velocity=Description.Velocity;
        public Logical.Vector3 DeferredLinearImpulse;
        public Logical.Vector3 DeferredAngularImpulse;
        public Logical.Vector3 InitialPosition=Description.Position;
        public LogicalQuaternion InitialRotation=Description.Rotation;
        public PhysicsVelocity InitialVelocity=Description.Velocity;
        public uint SnapshotRevision;
        public bool IsSleeping;
        public ushort SleepTicks;
        public bool Faulted;
        public Body? TerrainOwner;
        public HashSet<Body>? AttachedTerrain;
        public FramePose TerrainOffset;
        public bool IsSynchronizedTerrain;
        public PrescribedTerrainMotion? PrescribedTerrain;
        public Logical.Vector3? TerrainReactionOrigin;
        public TerrainReactionImpulse TerrainReaction;
        /// <summary>ADR-0078/M0113：接触していたボディが削除または変更されたため、スリープ中のボディを次のステップ開始時に起こす（支持を失った可能性がある）。</summary>
        public bool WakeRequested;
        /// <summary>眠ったときに受けていた重力。今の答えと違えば起こす。眠っている間だけ意味を持つ。</summary>
        public Logical.Vector3 RestingGravity=GravityQuery.Everywhere;
        /// <summary>接触を解く間だけ使う、Island の中での番号。動的ボディは 1 つの Island にだけ属する。</summary>
        public int SolverSlot;
        /// <summary>眠る組を決める間だけ使う印。</summary>
        public bool CanSleep;
        /// <summary>このティックに水から力を受けた印。</summary>
        public bool InWater;
    }

    public struct CachedPoint{
        /// <summary>接触パッチの法線（M0124：1つの接触は面の向きごとに1つのパッチを保持する）。第1ボディから第2ボディへ向かう。</summary>
        public Logical.Vector3 Normal;
        public Logical.Vector3 Position;
        public LogicalScalar Penetration;
        public LogicalScalar NormalImpulse;
        public LogicalScalar TangentImpulse;
        public Logical.Vector3 Tangent;
        /// <summary>解決前の接近速度を基にした、この点が面から離れる速度（反復処理の各回で同じ値を目標にする）。</summary>
        public LogicalScalar Bounce;
        /// <summary>このステップ中に面へ到達する予測接触点（貫入量は負）。接触中の点と同じように拘束する。</summary>
        public bool Reaching;
        /// <summary>直前のステップでの接近速度が跳ね返りしきい値を超える衝撃だったため、その力積を支持力として次のステップに引き継がない。</summary>
        public bool Impacted;
    }

    public readonly record struct CheckpointPatch(uint Feature,Logical.Vector3 Normal,CachedPoint[] Points);
    public readonly record struct CheckpointContact(ulong First,ulong Second,bool IsTrigger,CheckpointPatch[] Patches);

    public void CollectCheckpointContacts(List<CheckpointContact> Results,Func<Entity,bool> CanSave){
        foreach(var Contact in this.ContactCache.Values){
            if(!Contact.Active||!CanSave(Contact.First.Entity)||!CanSave(Contact.Second.Entity)){continue;}
            var Patches=new CheckpointPatch[Contact.Patches];
            for(int Index=0;Index<Patches.Length;Index++){
                Patches[Index]=new(Contact.PatchFeature[Index],Contact.PatchNormal[Index],
                    Contact.Points.AsSpan(Contact.PatchStart[Index],Contact.PatchCount[Index]).ToArray());
            }
            Results.Add(new(Contact.First.StableId,Contact.Second.StableId,Contact.IsTrigger,Patches));
        }
    }

    public bool CanRestoreCheckpointContact(in CheckpointContact Saved)=>
        this.Bodies.TryGetValue(Saved.First,out var First)&&this.Bodies.TryGetValue(Saved.Second,out var Second)
        &&!First.Faulted&&!Second.Faulted&&CanCollide(First,Second)
        &&Saved.IsTrigger==(First.Collider.IsTrigger||Second.Collider.IsTrigger)
        &&!this.ContactCache.ContainsKey((Saved.First,Saved.Second));

    public void RestoreCheckpointContact(in CheckpointContact Saved){
        var Contact=new CachedContact(this.Bodies[Saved.First],this.Bodies[Saved.Second]){
            Active=true,IsTrigger=Saved.IsTrigger,Patches=Saved.Patches.Length,
        };
        for(int Index=0;Index<Saved.Patches.Length;Index++){
            var Patch=Saved.Patches[Index];
            Contact.PatchStart[Index]=Contact.PointCount;
            Contact.PatchCount[Index]=Patch.Points.Length;
            Contact.PatchFeature[Index]=Patch.Feature;
            Contact.PatchNormal[Index]=Patch.Normal;
            Patch.Points.CopyTo(Contact.Points,Contact.PointCount);
            Contact.PointCount+=Patch.Points.Length;
        }
        this.ContactCache.Add((Saved.First,Saved.Second),Contact);
    }

    private sealed class CachedContact(Body First,Body Second){
        public readonly Body First=First;
        public readonly Body Second=Second;
        public Body FirstResponse=>this.First.TerrainOwner??this.First;
        public Body SecondResponse=>this.Second.TerrainOwner??this.Second;
        /// <summary>パッチの順に格納したすべてのパッチの接触点（パッチ k の範囲は <see cref="PatchStart"/>[k] ～ PatchStart[k] + <see cref="PatchCount"/>[k]）。</summary>
        public readonly CachedPoint[] Points=new CachedPoint[PhysicsNarrowPhase.MaximumContactPoints];
        /// <summary>新しいパッチがウォームスタート済みの力積を引き継ぐ間、直前のティックの接触点を保持する。</summary>
        public readonly CachedPoint[] Previous=new CachedPoint[PhysicsNarrowPhase.MaximumContactPoints];
        public int PointCount;
        public int Patches;
        public readonly int[] PatchStart=new int[PhysicsNarrowPhase.MaximumContactPatches];
        public readonly int[] PatchCount=new int[PhysicsNarrowPhase.MaximumContactPatches];
        public readonly uint[] PatchFeature=new uint[PhysicsNarrowPhase.MaximumContactPatches];
        public readonly Logical.Vector3[] PatchNormal=new Logical.Vector3[PhysicsNarrowPhase.MaximumContactPatches];
        public bool Active;
        public bool WasActive;
        public bool IsTrigger;
        public bool SolvedAtImpact;
        public bool KeepLinearRemainder;
        public SphereContactArithmetic? SphereArithmetic;
        public LogicalScalar ImpactImpulse;
        public TerrainReactionImpulse FirstReaction;
        public TerrainReactionImpulse SecondReaction;
        public LogicalScalar MaximumPenetration{
            get{
                LogicalScalar Result=LogicalScalar.Zero;
                for(int Index=0;Index<this.PointCount;Index++){
                    if(this.Points[Index].Penetration>Result){Result=this.Points[Index].Penetration;}
                }
                return Result;
            }
        }
        public LogicalScalar TotalNormalImpulse{
            get{
                LogicalScalar Result=this.ImpactImpulse;
                for(int Index=0;Index<this.PointCount;Index++){Result+=this.Points[Index].NormalImpulse;}
                return Result;
            }
        }
    }

    private sealed class ContactIsland{
        public readonly List<CachedContact> Contacts=[];
        public readonly List<JointConstraint> Joints=[];
        public ExceptionDispatchInfo? Failure;
        public readonly ContactRowSolver Rows=new();
    }

    private sealed class PairKeyComparer:IComparer<(ulong First,ulong Second)>{
        public static readonly PairKeyComparer Instance=new();
        public int Compare((ulong First,ulong Second) Left,(ulong First,ulong Second) Right){
            int Result=Left.First.CompareTo(Right.First);
            return Result!=0?Result:Left.Second.CompareTo(Right.Second);
        }
    }

    private readonly record struct CcdContact(ulong First,ulong Second,PhysicsContactCandidate Contact,ulong StaticSweepMover=0,
        LogicalScalar? AppliedImpulse=null);

    private readonly record struct SweptMotion(Body Body,Logical.Vector3 Start,Logical.Vector3 Center,LogicalQuaternion Rotation,
        Logical.Vector3 Displacement,LogicalScalar StartTime,LogicalScalar Stop,PhysicsAabb Bounds,bool CanSweep){
        public Logical.Vector3 OffsetAt(LogicalScalar Time)=>this.Displacement*(Clamp(Time,this.StartTime,this.Stop)-this.StartTime);
        public Logical.Vector3 CenterAt(LogicalScalar Time)=>this.Center+this.OffsetAt(Time);
        public Logical.Vector3 PositionAt(LogicalScalar Time)=>this.Start+this.OffsetAt(Time);
        public bool IsSphere=>this.Body.Collider.Shape==ColliderShape.Sphere;
    }

    private readonly record struct TerrainMotion(Body Cell,Logical.Vector3 Start,LogicalQuaternion Rotation,
        Logical.Vector3 Delta,LogicalScalar Stop,Logical.Vector3 Spin,LogicalScalar Turn,PhysicsAabb Bounds,FramePose Offset,
        PhysicsVelocity? PrescribedVelocity){
        public Logical.Vector3 PositionAt(LogicalScalar Time)=>this.Start+this.Delta*Min(Time,this.Stop);
        public LogicalQuaternion RotationAt(LogicalScalar Time,LogicalScalar DeltaSeconds)=>IntegrateRotation(this.Rotation,this.Spin,Time*DeltaSeconds);
    }

    private readonly record struct PrescribedTerrainMotion(FramePose Frame,FramePose Offset,PhysicsVelocity Velocity);

    private const int DefaultTickRate=60;
    // 既存の60 Hzキャッシュと軌跡の演算値を維持する。
    private static readonly LogicalScalar DefaultDeltaSeconds=LogicalScalar.FromSingle(1f/DefaultTickRate);
    private static readonly LogicalScalar SleepLinearSquared=LogicalScalar.FromSingle(0.0001f);
    /// <summary>眠りに入る角速度の 2 乗。UE の既定値（毎秒 0.05 ラジアン）と同じ。</summary>
    private static readonly LogicalScalar SleepAngularSquared=LogicalScalar.FromSingle(0.0025f);
    /// <summary>
    /// 水に触れている物が眠りに入る速さの 2 乗。浮いた物は、ゆっくり上下しながら釣り合う深さへ近づくので、ふつうの 10 分の 1 の速さになるまで待つ。
    /// </summary>
    private static readonly LogicalScalar FloatingLinearSquared=SleepLinearSquared/LogicalScalar.FromInt64(100);
    private static readonly LogicalScalar FloatingAngularSquared=SleepAngularSquared/LogicalScalar.FromInt64(100);
    private static readonly LogicalScalar RestitutionVelocityThreshold=LogicalScalar.FromSingle(0.5f);
    private static readonly LogicalScalar PositionCorrection=LogicalScalar.FromSingle(0.8f);
    private static readonly LogicalScalar ContactSlop=LogicalScalar.FromSingle(0.0001f);
    private readonly SortedList<ulong,Body> Bodies=[];
    private readonly Dictionary<Entity,ulong> StableIdByEntity=[];
    private readonly DeterministicAabbTree Broadphase=new();
    private readonly PhysicsNarrowPhase NarrowPhase=new();
    private readonly List<PhysicsContactCandidate> ContactScratch=[];
    private const int MeshContactCacheSlots=64;
    private const int MaximumCachedMeshContacts=48;
    private MeshContactCacheEntry?[]? MeshContactCache;

    private readonly record struct MeshContactKey(
        Logical.Vector3 QueryPosition,LogicalQuaternion QueryRotation,ColliderShape Shape,
        Logical.Vector3 Center,LogicalScalar Radius,LogicalScalar HalfHeight,LogicalScalar? WalkableCos,
        PhysicsShapeAsset Asset,Logical.Vector3 MeshPosition,LogicalQuaternion MeshRotation);

    private sealed class MeshContactCacheEntry{
        public MeshContactKey Key;
        public readonly List<PhysicsContactCandidate> Contacts=[];
    }
    private readonly List<PhysicsContactCandidate> PatchScratch=[];
    private readonly SortedList<(ulong First,ulong Second),CachedContact> ContactCache=new(PairKeyComparer.Instance);
    private readonly List<ulong> QueryCandidates=[];
    private readonly List<SimulationCommand> CommittedCommands=[];
    private readonly List<int> CastTriangles=[];
    private readonly List<PhysicsEvent> MutableEvents=[];
    private readonly List<(ulong First,ulong Second)> ContactRemovalScratch=[];
    private readonly List<CcdContact> CcdContacts=[];
    private readonly List<SweptMotion> SweptMotions=[];
    private readonly List<TerrainMotion> TerrainMotions=[];
    private readonly List<(int First,int Second)> SweptPairs=[];
    private readonly HashSet<(ulong First,ulong Second)> SolvedSweptPairs=[];
    private readonly HashSet<ulong> CacheValidationIds=[];
    private readonly int MaximumContactWorkers;
    private readonly List<CachedContact> SolvingContacts=[];
    private readonly Dictionary<Body,Body> ContactParents=[];
    private readonly Dictionary<Body,ContactIsland> ContactIslandByRoot=[];
    private readonly List<ContactIsland> ContactIslands=[];
    private readonly SortedDictionary<ulong,Body> BoundTerrain=[];
    private int TerrainReactionCaptureCount;
    private FrameDynamics? ActiveFrameDynamics;
    /// <summary>この座標枠の重力。ティックの始めに作り直し、進めている間は変えない。</summary>
    public GravityField Gravity{get;}=new();
    public FrameDynamics? ConfiguredFrameDynamics=>this.ActiveFrameDynamics;

    private readonly List<PhysicsBondBreak> MutableBondBreaks=[];
    private readonly List<PhysicsBondStrain> MutableBondStrains=[];

    public DeterministicPhysicsWorld():this(AIGameEngine.Execution.WorkerThreads.Count){}

    public DeterministicPhysicsWorld(int MaximumContactWorkers){
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaximumContactWorkers);
        this.MaximumContactWorkers=OperatingSystem.IsBrowser()?1:MaximumContactWorkers;
    }

    public int BodyCount=>this.Bodies.Count;
    public IReadOnlyList<PhysicsEvent> Events=>this.MutableEvents;
    /// <summary>直前のティックに切れた破壊可能オブジェクトのボンド（ADR-0078/M0113）。<see cref="Step"/> 後に破壊ソルバーが報告するか、再生したキャッシュフレームから復元する。次のティック開始時にクリアする。</summary>
    public IReadOnlyList<PhysicsBondBreak> BondBreaks=>this.MutableBondBreaks;
    /// <summary>
    /// 直前のティックに衝撃で内部ひずみが増加した破壊可能オブジェクトのボンドと、それぞれが保持する内部ひずみ（M0124）。<see cref="Step"/> 後に破壊ソルバーが報告するか、再生した
    /// キャッシュフレームから復元する。次のティック開始時にクリアする。
    /// </summary>
    public IReadOnlyList<PhysicsBondStrain> BondStrains=>this.MutableBondStrains;
    /// <summary>このティックに衝撃が破壊可能オブジェクトのボンドの内部ひずみを増加させたことを記録する（M0124）。キャッシュに保持する。イベントは発生させない。</summary>
    public void ReportBondStrain(ulong RootStableId,int Bond,LogicalScalar Strain){
        if(RootStableId==0||Bond<0||Strain<=LogicalScalar.Zero){throw new ArgumentOutOfRangeException(nameof(Bond),"An internal strain names a destructible's stable ID, a bond and a strain above zero.");}
        this.MutableBondStrains.Add(new PhysicsBondStrain(RootStableId,Bond,Strain));
    }

    /// <summary>
    /// <paramref name="Tick"/> に破壊可能オブジェクトのボンドが切れたことを記録する（ADR-0078/M0113）。<see cref="BondBreaks"/>（キャッシュが保持
    /// する）と <see cref="Events"/> に追加し、<see cref="PhysicsEventType.BondBroken"/> イベントを発生させる。その
    /// <see cref="PhysicsEvent.First"/> は破壊可能オブジェクト、力積はボンドを切ったひずみ、ペア ID はそのボンド固有の値とする。
    /// </summary>
    public void ReportBondBreak(ulong Tick,Entity Destructible,ulong RootStableId,int Bond,LogicalScalar Strain){
        if(RootStableId==0||Bond<0||Strain<LogicalScalar.Zero){throw new ArgumentOutOfRangeException(nameof(Bond),"A bond break names a destructible's stable ID, a bond and a strain of zero or more.");}
        this.MutableBondBreaks.Add(new PhysicsBondBreak(RootStableId,Bond,Strain));
        // Step がイベントを並べる順（ティック、ペア ID、種類）を保ち、読み取り側に一貫した順序で渡す。
        var Event=new PhysicsEvent(Tick,BondPairId(RootStableId,Bond),PhysicsEventType.BondBroken,Destructible,default,Strain,default);
        var Index=this.MutableEvents.Count;
        while(Index>0&&CompareEvents(this.MutableEvents[Index-1],Event)>0){Index--;}
        this.MutableEvents.Insert(Index,Event);
    }

    private static int CompareEvents(in PhysicsEvent Left,in PhysicsEvent Right){
        int Result=Left.Tick.CompareTo(Right.Tick);
        if(Result!=0){return Result;}
        Result=Left.PairId.CompareTo(Right.PairId);
        return Result!=0?Result:Left.Type.CompareTo(Right.Type);
    }

    /// <summary><see cref="PhysicsEventType.BondBroken"/> イベントのペア ID。破壊可能オブジェクトの安定 ID とボンドから計算する FNV-1a ハッシュで、各ボンドのイベントを個別に順序付ける。</summary>
    public static ulong BondPairId(ulong RootStableId,int Bond){
        ulong Hash=global::AIGameEngine.Contracts.Fnv1aHash64.OffsetBasis;
        Hash=(Hash^RootStableId)*global::AIGameEngine.Contracts.Fnv1aHash64.Prime;
        Hash=(Hash^0xb0dUL)*global::AIGameEngine.Contracts.Fnv1aHash64.Prime;
        return (Hash^(ulong)(uint)Bond)*global::AIGameEngine.Contracts.Fnv1aHash64.Prime;
    }
    public PhysicsCommands Commands{get;}=new();
    public PhysicsShapeCatalog Shapes{get;}=new();
    public Logical.Vector3 DomainOrigin{get;set;}=Logical.Vector3.Zero;

    /// <summary>次のステップで使う局所参照系の運動。null は慣性系として扱う従来の設定。</summary>
    public void ConfigureFrameDynamics(FrameDynamics? Dynamics){
        if(this.ActiveFrameDynamics==Dynamics){return;}
        this.ActiveFrameDynamics=Dynamics;
        foreach(var Body in this.Bodies.Values){
            if(IsDynamic(Body)&&Body.IsSleeping){Body.WakeRequested=true;}
        }
    }

    public bool CanRebaseLinearVelocity(Logical.Vector3 FrameJump){
        foreach(var Body in this.Bodies.Values){
            if(!IsDynamic(Body)){continue;}
            var Velocity=Body.Velocity.Linear;
            if(!LogicalScalar.TrySubtract(Velocity.R,FrameJump.R,out _)
                ||!LogicalScalar.TrySubtract(Velocity.U,FrameJump.U,out _)
                ||!LogicalScalar.TrySubtract(Velocity.F,FrameJump.F,out _)){return false;}
        }
        return true;
    }

    public void RebaseLinearVelocity(ulong Tick,Logical.Vector3 FrameJump){
        bool Woke=false;
        foreach(var Body in this.Bodies.Values){
            if(!IsDynamic(Body)){continue;}
            Body.Velocity.Linear-=FrameJump;
            if(Body.IsSleeping){
                Wake(Body,Tick,this.MutableEvents);
                Woke=true;
            }
        }
        if(Woke){this.MutableEvents.Sort(static (Left,Right)=>PhysicsEvent.Compare(Left,Right));}
    }

    public PhysicsUpdateStatus Upsert(in PhysicsBodyDescription Description){
        PhysicsUpdateStatus Status=this.ValidateAndCalculateBounds(Description,out PhysicsAabb Bounds,out PhysicsShapeAsset? Asset);
        if(Status!=PhysicsUpdateStatus.Success){return Status;}
        if(this.StableIdByEntity.TryGetValue(Description.Entity,out ulong OldStableId)&&OldStableId!=Description.StableId){
            this.Remove(Description.Entity);
        }
        if(this.Bodies.TryGetValue(Description.StableId,out Body? Body)){
            if(Body.Entity!=Description.Entity){return PhysicsUpdateStatus.InvalidInput;}
            this.DetachTerrainCell(Body);
            if(Description.RigidBody is not {MotionType:PhysicsMotionType.Dynamic}||!CanAccumulateAngularImpulse(Description.Collider.Shape)){
                this.DetachOwnedTerrain(Body);
            }else if(Body.AttachedTerrain is {} Cells){
                foreach(var Cell in Cells){this.RemoveContactsFor(Cell.StableId);}
            }
            Body.Collider=Description.Collider;
            Body.Asset=Asset;
            Body.RigidBody=Description.RigidBody;
            Body.Position=Description.Position;
            Body.Rotation=Description.Rotation;
            Body.Velocity=Description.Velocity;
            Body.IsSynchronizedTerrain=false;
            Body.PrescribedTerrain=null;
            Body.DeferredLinearImpulse=default;
            Body.DeferredAngularImpulse=default;
            Body.InitialPosition=Description.Position;
            Body.InitialRotation=Description.Rotation;
            Body.InitialVelocity=Description.Velocity;
            Body.Faulted=false;
        }
        else{
            Body=new Body(Description,Asset);
            this.Bodies.Add(Description.StableId,Body);
        }
        this.StableIdByEntity[Description.Entity]=Description.StableId;
        this.RemoveContactsFor(Description.StableId);
        this.Broadphase.Upsert(Description.StableId,Bounds);
        return PhysicsUpdateStatus.Success;
    }

    /// <summary>地形セルの固定形状を、指定時刻の剛体参照系で動く無限質量の支持面として同期する。</summary>
    public PhysicsUpdateStatus SynchronizeTerrainCell(in PhysicsBodyDescription Terrain,ReferenceFrameSnapshot Frames,
        ReferenceFrameId TerrainFrame,ReferenceFrameId DomainFrame)=>
        this.SynchronizeTerrainCell(Terrain,Frames,TerrainFrame,DomainFrame,null);

    /// <summary>セルの接触を、同じ物理ワールドにある動的剛体の中心と慣性に結び付ける。</summary>
    public PhysicsUpdateStatus SynchronizeTerrainCell(in PhysicsBodyDescription Terrain,ReferenceFrameSnapshot Frames,
        ReferenceFrameId TerrainFrame,ReferenceFrameId DomainFrame,Entity ReactionBody)=>
        this.SynchronizeTerrainCell(Terrain,Frames,TerrainFrame,DomainFrame,(Entity?)ReactionBody);

    /// <summary>フレーム原点の速度と角速度を次の固定ティック中だけ積分し、地形の移動を掃引する。</summary>
    public PhysicsUpdateStatus SynchronizeMovingTerrainCell(in PhysicsBodyDescription Terrain,ReferenceFrameSnapshot Frames,
        ReferenceFrameId TerrainFrame,ReferenceFrameId DomainFrame){
        if(!Frames.TryTransformRigidMotion(default,default,TerrainFrame,DomainFrame,out var Origin,out var Rotation,out var Motion)){
            return PhysicsUpdateStatus.InvalidInput;
        }
        var Status=this.SynchronizeTerrainCell(Terrain,Frames,TerrainFrame,DomainFrame);
        if(Status==PhysicsUpdateStatus.Success){
            this.Bodies[Terrain.StableId].PrescribedTerrain=new(new(Origin,Rotation,Logical.Vector3.One),
                new(Terrain.Position,Terrain.Rotation,Logical.Vector3.One),new(){Linear=Motion.Linear,Angular=Motion.Angular});
        }
        return Status;
    }

    private PhysicsUpdateStatus SynchronizeTerrainCell(in PhysicsBodyDescription Terrain,ReferenceFrameSnapshot Frames,
        ReferenceFrameId TerrainFrame,ReferenceFrameId DomainFrame,Entity? ReactionBody){
        if(Terrain.Collider.Shape!=ColliderShape.StaticTriangleMesh||Terrain.RigidBody!=null){
            return PhysicsUpdateStatus.InvalidInput;
        }
        Body? Owner=null;
        if(ReactionBody is {} Receiver&&(Receiver==Terrain.Entity
            ||!this.StableIdByEntity.TryGetValue(Receiver,out var OwnerId)||!this.Bodies.TryGetValue(OwnerId,out Owner)
            ||!IsDynamic(Owner)||!CanAccumulateAngularImpulse(Owner.Collider.Shape))){
            return PhysicsUpdateStatus.InvalidInput;
        }
        if(!Frames.TryTransformRigidMotion(Terrain.Position,default,TerrainFrame,DomainFrame,out var Position,
            out var FrameRotation,out var Motion)
            ||!LogicalQuaternion.TryMultiply(FrameRotation,Terrain.Rotation,out var Rotation)
            ||!Rotation.TryNormalize(out Rotation)){
            return PhysicsUpdateStatus.InvalidInput;
        }
        FramePose Offset=default;
        if(Owner!=null){
            var OwnerPose=new FramePose(Owner.Position,Owner.Rotation,Logical.Vector3.One);
            if(!OwnerPose.TryInverseTransformPoint(Position,out var LocalPosition)
                ||!LogicalQuaternion.TryMultiply(Owner.Rotation.Conjugate(),Rotation,out var LocalRotation)
                ||!LocalRotation.TryNormalize(out LocalRotation)){return PhysicsUpdateStatus.NumericOverflow;}
            Offset=new(LocalPosition,LocalRotation,Logical.Vector3.One);
        }
        var Status=this.Synchronize(Terrain with{
            Position=Position,Rotation=Rotation,
            RigidBody=new RigidBody{MotionType=PhysicsMotionType.Kinematic,GravityFactor=0,AllowSleep=false},
            Velocity=new PhysicsVelocity{Linear=Motion.Linear,Angular=Motion.Angular}
        },UpdateKinematicPose:true);
        if(Status!=PhysicsUpdateStatus.Success){return Status;}
        var Cell=this.Bodies[Terrain.StableId];
        Cell.IsSynchronizedTerrain=true;
        var OffsetChanged=Cell.TerrainOffset!=Offset;
        Cell.TerrainOffset=Offset;
        if(Cell.TerrainOwner==Owner){
            if(Owner!=null&&OffsetChanged){this.RemoveContactsFor(Cell.StableId);}
            return Status;
        }
        this.DetachTerrainCell(Cell);
        Cell.TerrainOwner=Owner;
        if(Owner!=null){
            (Owner.AttachedTerrain??=[]).Add(Cell);
            this.BoundTerrain.Add(Cell.StableId,Cell);
        }
        this.RemoveContactsFor(Cell.StableId);
        return Status;
    }

    private static readonly Collider DefaultCollider=new();

    /// <summary>
    /// 原点に置いた動かない三角形メッシュが、同じ形、層、素材のままあるか。true なら、同じ記述で <see cref="Synchronize(in PhysicsBodyDescription,uint)"/> を
    /// 呼んでも何も変わらない。物理側の復元などで値がずれたボディは false になり、登録し直しで元へ戻る。
    /// </summary>
    public bool HasStaticMesh(Entity Entity,ulong StableId,string ShapeId,PhysicsLayer Layer,in PhysicsMaterial Material){
        if(!this.Bodies.TryGetValue(StableId,out var Body)||Body.Entity!=Entity){return false;}
        ref readonly var Collider=ref Body.Collider;
        return Body.RigidBody is null&&!Body.Faulted&&!Body.IsSleeping&&Body.SleepTicks==0
            &&!Body.IsSynchronizedTerrain&&Body.TerrainOwner is null&&Body.AttachedTerrain is null&&Body.PrescribedTerrain is null
            &&Collider.Shape==ColliderShape.StaticTriangleMesh&&Collider.Asset==ShapeId&&Collider.Layer==Layer
            &&Collider.Material.Friction==Material.Friction&&Collider.Material.Restitution==Material.Restitution
            &&Collider.Center==DefaultCollider.Center&&Collider.HalfExtents==DefaultCollider.HalfExtents
            &&Collider.Radius==DefaultCollider.Radius&&Collider.HalfHeight==DefaultCollider.HalfHeight
            &&Collider.CollidesWith==DefaultCollider.CollidesWith&&!Collider.IsTrigger
            &&Body.Position==Logical.Vector3.Zero&&Body.Rotation==LogicalQuaternion.Identity
            &&Body.Velocity.Linear==Logical.Vector3.Zero&&Body.Velocity.Angular==Logical.Vector3.Zero
            &&Body.DeferredLinearImpulse==Logical.Vector3.Zero&&Body.DeferredAngularImpulse==Logical.Vector3.Zero
            &&this.Shapes.TryGet(ShapeId,out var Asset)&&ReferenceEquals(Asset,Body.Asset);
    }

    public PhysicsUpdateStatus Synchronize(in PhysicsBodyDescription Description,uint SnapshotRevision=0)=>
        this.Synchronize(Description,UpdateKinematicPose:false,SnapshotRevision:SnapshotRevision);

    private PhysicsUpdateStatus Synchronize(in PhysicsBodyDescription Description,bool UpdateKinematicPose,uint SnapshotRevision=0){
        PhysicsUpdateStatus Status=this.ValidateAndCalculateBounds(Description,out PhysicsAabb Bounds,out PhysicsShapeAsset? Asset);
        if(Status!=PhysicsUpdateStatus.Success){return Status;}
        if(this.Bodies.TryGetValue(Description.StableId,out var Body)&&Body.Entity!=Description.Entity){
            // ECS は同じスロットを次の世代に再割り当てする。旧ボディは同期末尾を待たずに破棄する。
            if(Body.IsSynchronizedTerrain||Body.Entity.Index!=Description.Entity.Index
                ||Body.Entity.Generation>=Description.Entity.Generation){return PhysicsUpdateStatus.InvalidInput;}
            this.Remove(Body.Entity);
            Body=null;
        }
        if(this.StableIdByEntity.TryGetValue(Description.Entity,out ulong OldStableId)&&OldStableId!=Description.StableId){
            this.Remove(Description.Entity);
        }
        if(Body is null){
            var Created=this.Upsert(Description);
            if(Created==PhysicsUpdateStatus.Success){this.Bodies[Description.StableId].SnapshotRevision=SnapshotRevision;}
            return Created;
        }
        bool Restored=SnapshotRevision!=0&&SnapshotRevision!=Body.SnapshotRevision;
        PhysicsMotionType? PreviousMotionType=Body.RigidBody?.MotionType;
        PhysicsMotionType? CurrentMotionType=Description.RigidBody?.MotionType;
        if(CurrentMotionType!=PhysicsMotionType.Dynamic||!CanAccumulateAngularImpulse(Description.Collider.Shape)){
            this.DetachOwnedTerrain(Body);
        }else if(Body.AttachedTerrain is {} Cells&&
            (Restored||!EqualityComparer<RigidBody?>.Default.Equals(Body.RigidBody,Description.RigidBody)
                ||!EqualityComparer<Collider>.Default.Equals(Body.Collider,Description.Collider))){
            foreach(var Cell in Cells){this.RemoveContactsFor(Cell.StableId);}
        }
        if(CurrentMotionType!=PhysicsMotionType.Kinematic||Description.Collider.Shape!=ColliderShape.StaticTriangleMesh){
            Body.IsSynchronizedTerrain=false;
            this.DetachTerrainCell(Body);
        }
        bool ShapeChanged=!EqualityComparer<Collider>.Default.Equals(Body.Collider,Description.Collider)
            ||!ReferenceEquals(Body.Asset,Asset);
        if(ShapeChanged||UpdateKinematicPose||Restored){Body.PrescribedTerrain=null;}
        Body.Collider=Description.Collider;
        Body.Asset=Asset;
        Body.RigidBody=Description.RigidBody;
        if(!CanAccumulateAngularImpulse(Body.Collider.Shape)){Body.DeferredAngularImpulse=default;}
        if(Restored||UpdateKinematicPose||CurrentMotionType is null||CurrentMotionType!=PreviousMotionType){
            Body.Position=Description.Position;
            Body.Rotation=Description.Rotation;
            Body.Velocity=Description.Velocity;
            Body.DeferredLinearImpulse=default;
            Body.DeferredAngularImpulse=default;
            Body.IsSleeping=false;
            Body.SleepTicks=0;
        }
        if(Restored){
            Body.SnapshotRevision=SnapshotRevision;
            Body.InitialPosition=Description.Position;
            Body.InitialRotation=Description.Rotation;
            Body.InitialVelocity=Description.Velocity;
            Body.WakeRequested=false;
        }
        Body.Faulted=false;
        if(ShapeChanged||Restored){this.RemoveContactsFor(Description.StableId);}
        this.StableIdByEntity[Description.Entity]=Description.StableId;
        this.Broadphase.Upsert(Description.StableId,Bounds);
        return PhysicsUpdateStatus.Success;
    }

    public bool TryTransferRigidBody(Entity Entity,DeterministicPhysicsWorld Target,
        ReferenceFrameSnapshot Frames,ReferenceFrameId SourceFrame,ReferenceFrameId TargetFrame,
        out PhysicsBodyState State,out string Error){
        State=default;
        if(ReferenceEquals(this,Target)||!this.StableIdByEntity.TryGetValue(Entity,out ulong Id)
            ||!this.Bodies.TryGetValue(Id,out var Body)||Body.Faulted
            ||Body.RigidBody is not {MotionType:PhysicsMotionType.Dynamic or PhysicsMotionType.Kinematic} RigidBody){
            Error="A live dynamic or kinematic body is required in the source domain.";
            return false;
        }
        if(Target.StableIdByEntity.ContainsKey(Entity)||Target.Bodies.ContainsKey(Id)){
            Error="The destination already owns the entity or its stable physics ID.";
            return false;
        }
        if(Body.TerrainOwner!=null||Body.AttachedTerrain!=null
            ||this.IsJoined(Body)||this.Commands.Pending.Any(Command=>Command.Payload.Entity==Entity)
            ||Target.Commands.Pending.Any(Command=>Command.Payload.Entity==Entity)
            ||this.ContactCache.Values.Any(Contact=>Contact.Active&&(Contact.First==Body||Contact.Second==Body))){
            Error="A terrain binding, joint, pending coordinate-dependent command or active contact still owns this body.";
            return false;
        }
        var Current=CaptureBodyState(Body);
        var Start=Current with{Position=Body.InitialPosition,Rotation=Body.InitialRotation,Velocity=Body.InitialVelocity,
            DeferredLinearImpulse=default,DeferredAngularImpulse=default};
        bool Moving=this.ActiveFrameDynamics.HasValue||Target.ActiveFrameDynamics.HasValue;
        bool Convert(in PhysicsBodyState Sample,out PhysicsBodyState Result)=>Moving
            ?Sample.TryExpressInMovingFrame(Frames,SourceFrame,TargetFrame,out Result)
            :Sample.TryExpressInFrame(Frames,SourceFrame,TargetFrame,out Result);
        if(!Frames.TryTransformRigidPoint(Body.Position,SourceFrame,TargetFrame,out _,out var FrameRotation)
            ||!Convert(Current,out var Converted)||!Convert(Start,out var Initial)){
            Error="The pose or motion cannot be represented in the destination rigid reference frame.";
            return false;
        }
        if(Moving&&Converted.IsSleeping&&
            (Converted.Velocity.Linear!=Logical.Vector3.Zero||Converted.Velocity.Angular!=Logical.Vector3.Zero)){
            Converted=Converted with{IsSleeping=false,SleepTicks=0};
        }
        // どちらかの領域で「どこでも同じ重力」を受ける物は、移すと重力の向きが変わってしまう。源だけに引かれる物は、源も一緒に向きが直る。
        if(RigidBody.MotionType==PhysicsMotionType.Dynamic&&!RigidBody.GravityFactor.IsZero&&!GravityQuery.KeepsDirection(FrameRotation)
            &&(this.UsesEverywhereGravity(Body.Position,RigidBody)||Target.UsesEverywhereGravity(Converted.Position,RigidBody))){
            Error="A body affected by uniform gravity requires matching up axes in both physics domains.";
            return false;
        }
        PhysicsBodyDescription Description=new(Entity,Id,Body.Collider,RigidBody,
            Converted.Position,Converted.Rotation,Converted.Velocity);
        var Status=this.ValidateAndCalculateBounds(Description,out var Bounds,out var Asset);
        if(Status!=PhysicsUpdateStatus.Success){
            Error=$"The destination body is invalid: {Status}.";
            return false;
        }
        if(Asset is not null&&Target.Shapes.TryGet(Asset.Id,out var Existing)&&Existing.Fingerprint!=Asset.Fingerprint){
            Error="The destination already has different cooked content for this collision shape.";
            return false;
        }
        if(Asset is not null){
            Target.Shapes.Add(Asset);
            Target.Shapes.TryGet(Asset.Id,out Asset);
        }
        var Moved=new Body(Description,Asset){
            InitialPosition=Initial.Position,InitialRotation=Initial.Rotation,InitialVelocity=Initial.Velocity,
            DeferredLinearImpulse=Converted.DeferredLinearImpulse,DeferredAngularImpulse=Converted.DeferredAngularImpulse,
            IsSleeping=Converted.IsSleeping,SleepTicks=Converted.SleepTicks,WakeRequested=Body.WakeRequested,
            SnapshotRevision=Body.SnapshotRevision
        };
        Target.RecordRestingGravity(Moved);
        Target.Bodies.Add(Id,Moved);
        Target.StableIdByEntity.Add(Entity,Id);
        Target.Broadphase.Upsert(Id,Bounds);
        this.Remove(Entity);
        State=Converted;
        Error=string.Empty;
        return true;
    }

    public bool Remove(Entity Entity){
        if(!this.StableIdByEntity.Remove(Entity,out ulong StableId)){return false;}
        var Body=this.Bodies[StableId];
        if(Body.TerrainReactionOrigin.HasValue){this.TerrainReactionCaptureCount--;}
        this.DetachTerrainCell(Body);
        this.DetachOwnedTerrain(Body);
        this.RemoveJointsOf(Body);
        this.Broadphase.Remove(StableId);
        this.Bodies.Remove(StableId);
        this.RemoveContactsFor(StableId);
        return true;
    }

    private void DetachTerrainCell(Body Cell){
        if(Cell.TerrainOwner is not {} Owner){return;}
        Cell.TerrainOwner=null;
        this.BoundTerrain.Remove(Cell.StableId);
        var Cells=Owner.AttachedTerrain!;
        Cells.Remove(Cell);
        if(Cells.Count==0){Owner.AttachedTerrain=null;}
        this.RemoveContactsFor(Cell.StableId);
    }

    private void DetachOwnedTerrain(Body Owner){
        if(Owner.AttachedTerrain is not {} Cells){return;}
        Owner.AttachedTerrain=null;
        foreach(var Cell in Cells){
            Cell.TerrainOwner=null;
            this.BoundTerrain.Remove(Cell.StableId);
            this.RemoveContactsFor(Cell.StableId);
        }
    }

    public void Clear(){
        this.Bodies.Clear();
        this.Joints.Clear();
        this.JointIdByEntity.Clear();
        this.JoinedPairs.Clear();
        this.TerrainReactionCaptureCount=0;
        this.BoundTerrain.Clear();
        this.MeshContactCache=null;
        this.NarrowPhase.ClearQueryCaches();
        this.Search?.ClearQueryCaches();
        this.Motion?.ClearQueryCaches();
        this.StableIdByEntity.Clear();
        this.Broadphase.Clear();
        this.ContactCache.Clear();
        this.CcdContacts.Clear();
        this.MutableEvents.Clear();
        this.MutableBondBreaks.Clear();
        this.MutableBondStrains.Clear();
        this.LastCompletedStep=null;
    }

    public void Reset(ulong Tick){
        foreach(var Joint in this.Joints.Values){
            Joint.PointImpulse=Joint.TurnImpulse=default;
            Joint.Broken=false;
        }
        this.RefreshJoinedPairs();
        this.MutableEvents.Clear();
        this.MutableBondBreaks.Clear();
        this.MutableBondStrains.Clear();
        foreach(KeyValuePair<ulong,Body> Pair in this.Bodies){
            Body Body=Pair.Value;
            Body.Position=Body.InitialPosition;
            Body.Rotation=Body.InitialRotation;
            Body.Velocity=Body.InitialVelocity;
            Body.PrescribedTerrain=null;
            Body.DeferredLinearImpulse=default;
            Body.DeferredAngularImpulse=default;
            Body.IsSleeping=false;
            Body.SleepTicks=0;
            Body.Faulted=false;
            Body.WakeRequested=false;
            this.Broadphase.Upsert(Body.StableId,this.CalculateBounds(Body));
        }
        this.UpdateBoundTerrainPoses(Tick);
        this.ContactCache.Clear();
        this.CcdContacts.Clear();
        this.LastCompletedStep=null;
    }
    public void Step(ulong Tick)=>this.Step(Tick,DefaultTickRate);

    public CompletedPhysicsStep? LastCompletedStep{get;private set;}

    /// <summary>指定した毎秒ティック数で、1ティック分の剛体シミュレーションを進める。</summary>
    public void Step(ulong Tick,int TickRate)=>this.Step(Tick,TickRate,1);

    /// <summary>形状の大きさと予測移動量に応じてサブステップ数を選び、固定ティックを進める。</summary>
    /// <returns>このティックで実際に実行したサブステップ数。</returns>
    public int StepAdaptive(ulong Tick,int TickRate,int MinimumSubsteps,int MaximumSubsteps){
        ValidateSubsteps(MinimumSubsteps);
        ValidateSubsteps(MaximumSubsteps);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaximumSubsteps,MinimumSubsteps);
        var Duration=StepDuration(TickRate);
        var Count=MinimumSubsteps==MaximumSubsteps
            ?MinimumSubsteps:this.SelectAdaptiveSubsteps(Tick,Duration,MinimumSubsteps,MaximumSubsteps);
        while(Count>MinimumSubsteps&&!TrySubstepDurations(Duration,Count,out _,out _)){Count/=2;}
        this.Step(Tick,TickRate,Count);
        return Count;
    }

    private int SelectAdaptiveSubsteps(ulong Tick,LogicalScalar Duration,int Minimum,int Maximum){
        this.WakeWhereGravityChanged();
        foreach(var Pending in this.Commands.Pending){
            var Command=Pending.Payload;
            if(Command.TargetTick==Tick&&Command.Type is not (PhysicsCommandType.Sleep or PhysicsCommandType.Water)
                &&this.StableIdByEntity.TryGetValue(Command.Entity,out var Id)
                &&this.Bodies[Id].RigidBody!=null){return Maximum;}
        }
        var Size=LogicalScalar.MaxValue;
        LogicalScalar Largest=default,SecondLargest=default;
        try{
            foreach(var Body in this.Bodies.Values){
                if(Body.Faulted){continue;}
                var Shape=Body.Collider;
                Logical.Vector3 HalfExtent=Shape.Shape switch{
                    ColliderShape.Box=>Shape.HalfExtents,
                    ColliderShape.Sphere=>new(Shape.Radius,Shape.Radius,Shape.Radius),
                    ColliderShape.Capsule=>new(Shape.Radius,Shape.HalfHeight+Shape.Radius,Shape.Radius),
                    _=>Body.Asset is {Kind:not PhysicsShapeAssetKind.StaticTriangleMesh} Asset
                        ?(Asset.Bounds.Max-Asset.Bounds.Min)/2:default,
                };
                var BodySize=Min(HalfExtent.R,Min(HalfExtent.U,HalfExtent.F));
                if(BodySize>LogicalScalar.Zero){Size=Min(Size,BodySize);}
                if(Body.PrescribedTerrain.HasValue){return Maximum;}
                if(Body.RigidBody is not {} RigidBody){continue;}
                // A queued wake is consumed before the first integration, so predict that motion now.
                if(Body.IsSleeping&&(!Body.WakeRequested||RigidBody.MotionType!=PhysicsMotionType.Dynamic)){continue;}
                if(this.ActiveFrameDynamics is {} Frame&&Frame!=default){return Maximum;}
                var Travel=Length(Body.Velocity.Linear*Duration);
                if(RigidBody.MotionType==PhysicsMotionType.Dynamic){
                    Travel+=Length(this.GravityOn(Body.Position,RigidBody)*Duration)*Duration;
                }
                if(Body.Velocity.Angular!=default){
                    // A centered sphere has no angular sweep; its offset can still move the surface.
                    var Arm=Length(Shape.Center);
                    if(Shape.Shape!=ColliderShape.Sphere){Arm+=Length(HalfExtent);}
                    Travel+=Length(Body.Velocity.Angular*Duration)*Arm;
                }
                if(Travel>=Largest){SecondLargest=Largest;Largest=Travel;}
                else if(Travel>SecondLargest){SecondLargest=Travel;}
            }
            if(Largest.IsZero){return Minimum;}
            if(Size==LogicalScalar.MaxValue){return Maximum;}
            // Bound relative motion by the two largest travels and compare with half the smallest extent.
            var RelativeTravel=Largest+SecondLargest;
            var Limit=Size/2;
            var Count=Minimum;
            while(Count<Maximum&&RelativeTravel/Count>Limit){Count*=2;}
            return Count;
        }catch(OverflowException){
            return Maximum;
        }
    }

    /// <summary>固定ティックを2の累乗個（1～64）のサブステップに分けて進める。</summary>
    public void Step(ulong Tick,int TickRate,int Substeps){
        var DeltaSeconds=StepDuration(TickRate);
        ValidateSubsteps(Substeps);
        if(!TrySubstepDurations(DeltaSeconds,Substeps,out var SubstepSeconds,out var LastSubstepSeconds)){
            throw new ArgumentOutOfRangeException(nameof(Substeps),"The substep duration rounds to zero at the current logical precision.");
        }
        this.MutableEvents.Clear();
        this.MutableBondBreaks.Clear();
        this.MutableBondStrains.Clear();
        this.CommittedCommands.Clear();
        this.Commands.Commit(Tick,this.CommittedCommands);
        this.WakeWhereGravityChanged();
        try{
            for(int Index=0;Index<Substeps;Index++){
                bool Last=Index==Substeps-1;
                this.AdvanceSubstep(Tick,Last?LastSubstepSeconds:SubstepSeconds,First:Index==0,Last:Last);
            }
        }finally{this.CommittedCommands.Clear();}
        if(this.MutableEvents.Count>1){
            this.MutableEvents.Sort(static(Left,Right)=>PhysicsEvent.Compare(Left,Right));
        }
        this.LastCompletedStep=new(Tick,TickRate,Substeps,SubstepSeconds,LastSubstepSeconds);
    }

    private static LogicalScalar StepDuration(int TickRate){
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(TickRate);
        var Duration=TickRate==DefaultTickRate?DefaultDeltaSeconds:LogicalScalar.FromRatio(1,TickRate);
        if(Duration.IsZero){throw new ArgumentOutOfRangeException(nameof(TickRate),"The step duration rounds to zero at the current logical precision.");}
        return Duration;
    }

    private static bool TrySubstepDurations(LogicalScalar Duration,int Count,out LogicalScalar Step,out LogicalScalar Last){
        Step=Count==1?Duration:Duration*LogicalScalar.FromRatio(1,Count);
        Last=Duration;
        for(int Index=1;Index<Count;Index++){Last-=Step;}
        return Step>LogicalScalar.Zero&&Last>LogicalScalar.Zero;
    }

    public static void ValidateSubsteps(int Substeps){
        if(Substeps>64||!System.Numerics.BitOperations.IsPow2(Substeps)){
            throw new ArgumentOutOfRangeException(nameof(Substeps),"Substeps must be a power of two from 1 to 64.");
        }
    }

    private void AdvanceSubstep(ulong Tick,LogicalScalar DeltaSeconds,bool First,bool Last){
        this.CcdContacts.Clear();
        bool CaptureReactions=this.TerrainReactionCaptureCount>0;
        for(int ContactIndex=0;ContactIndex<this.ContactCache.Count;ContactIndex++){
            CachedContact Contact=this.ContactCache.Values[ContactIndex];
            Contact.WasActive=Contact.Active;
            Contact.Active=false;
            Contact.SolvedAtImpact=false;
            Contact.ImpactImpulse=LogicalScalar.Zero;
            if(CaptureReactions){Contact.FirstReaction=Contact.SecondReaction=default;}
        }
        this.ApplyCommands(Tick,DeltaSeconds,First);
        var HasCcd=false;
        for(int BodyIndex=0;BodyIndex<this.Bodies.Count;BodyIndex++){
            Body Body=this.Bodies.Values[BodyIndex];
            HasCcd|=!Body.Faulted&&Body.Collider.Shape!=ColliderShape.StaticTriangleMesh
                &&Body.RigidBody is {MotionType:PhysicsMotionType.Dynamic,Ccd:PhysicsCcdMode.ContinuousDynamic};
            if(!Body.WakeRequested){continue;}
            Body.WakeRequested=false;
            if(IsDynamic(Body)&&Body.IsSleeping){Wake(Body,Tick,this.MutableEvents);}
        }
        this.SweptMotions.Clear();
        this.TerrainMotions.Clear();
        // 連続衝突判定の掃引がないティックでは、ほかの剛体に左右されない剛体の移動を先に分けて済ませる。木の入れ直しと出来事は、下で剛体の順に行う。
        if(!HasCcd){this.MoveBodies(DeltaSeconds);}
        for(int BodyIndex=0;BodyIndex<this.Bodies.Count;BodyIndex++){
            Body Body=this.Bodies.Values[BodyIndex];
            if(!HasCcd&&this.TryFinishMove(BodyIndex,Body,Tick)){continue;}
            if(!Body.Faulted&&Body.PrescribedTerrain is {} Motion){
                this.AdvancePrescribedTerrain(Body,Motion,Tick,DeltaSeconds,HasCcd,Last);
            }else if(HasCcd&&!Body.Faulted&&Body.IsSynchronizedTerrain&&Body.TerrainOwner==null){
                try{
                    this.RecordTerrainMotion(Body,Body.Position,Body.Rotation,default,LogicalScalar.One,
                        default,default,FramePose.Identity,Body.Velocity);
                }catch(OverflowException){this.FaultBody(Body,Tick,PhysicsFaultType.NumericOverflow);}
            }
            if(Body.Faulted||Body.RigidBody is not {MotionType:PhysicsMotionType.Dynamic} RigidBody){continue;}
            bool TrackSweep=HasCcd&&Body.Collider.Shape!=ColliderShape.StaticTriangleMesh&&!Body.Collider.IsTrigger;
            if(Body.IsSleeping){
                if(TrackSweep){this.RecordMotion(Body,Body.Position,Body.Rotation,Logical.Vector3.Zero,LogicalScalar.One);}
                if(HasCcd&&Body.AttachedTerrain is {} SleepingCells){
                    try{this.RecordTerrainMotions(Body,SleepingCells,Body.Position,Body.Rotation,default,LogicalScalar.One,DeltaSeconds);}
                    catch(OverflowException){this.FaultBody(Body,Tick,PhysicsFaultType.NumericOverflow);}
                }
                continue;
            }
            Logical.Vector3 PreviousPosition=Body.Position;
            LogicalQuaternion PreviousRotation=Body.Rotation;
            PhysicsVelocity PreviousVelocity=Body.Velocity;
            try{
                this.IntegrateVelocity(Body,RigidBody,DeltaSeconds);
                var Displacement=Body.Velocity.Linear*DeltaSeconds;
                Body.Position=this.IntegratePositionWithCcd(Body,PreviousPosition,Body.Position+Displacement,out var Stop);
                Body.Rotation=IntegrateRotation(Body.Rotation,Body.Velocity.Angular,DeltaSeconds);
                this.Broadphase.Upsert(Body.StableId,this.CalculateBounds(Body));
                if(TrackSweep){this.RecordMotion(Body,PreviousPosition,PreviousRotation,Displacement,Stop);}
                if(HasCcd&&Body.AttachedTerrain is {} Cells){
                    this.RecordTerrainMotions(Body,Cells,PreviousPosition,PreviousRotation,Displacement,Stop,DeltaSeconds);
                }
            }
            catch(OverflowException){
                Body.Position=PreviousPosition;
                Body.Rotation=PreviousRotation;
                Body.Velocity=PreviousVelocity;
                this.FaultBody(Body,Tick,PhysicsFaultType.NumericOverflow);
            }
        }
        if(HasCcd){this.ResolveSweeps(Tick,DeltaSeconds);}
        this.UpdateBoundTerrainPoses(Tick);
        var Measured=AIGameEngine.Execution.FrameRecorder.Enter("(接触を探す)");
        this.BuildContacts();
        AIGameEngine.Execution.FrameRecorder.Leave(Measured);
        Measured=AIGameEngine.Execution.FrameRecorder.Enter("(接触を解く)");
        this.SolveContacts(Tick,DeltaSeconds);
        AIGameEngine.Execution.FrameRecorder.Leave(Measured);
        if(CaptureReactions){
            foreach(var Contact in this.ContactCache.Values){AccumulateTerrainReactions(Contact);}
        }
        this.UpdateBoundTerrainPoses(Tick);
        this.PublishContactEvents(Tick);
        this.SettleBodies(Last);
        if(Last){this.SleepRestedGroups(Tick);}
    }

    private void UpdateBoundTerrainPoses(ulong Tick){
        foreach(var Cell in this.BoundTerrain.Values){
            var Owner=Cell.TerrainOwner!;
            if(Owner.Faulted||Cell.Faulted){continue;}
            var OwnerPose=new FramePose(Owner.Position,Owner.Rotation,Logical.Vector3.One);
            if(!OwnerPose.TryTransformPoint(Cell.TerrainOffset.Position,out var Position)
                ||!LogicalQuaternion.TryMultiply(Owner.Rotation,Cell.TerrainOffset.Rotation,out var Rotation)
                ||!Rotation.TryNormalize(out Rotation)){
                this.FaultBody(Cell,Tick,PhysicsFaultType.NumericOverflow);
                continue;
            }
            if(Position==Cell.Position&&Rotation==Cell.Rotation){continue;}
            try{
                var Bounds=this.CalculateBounds(Cell,Position,Rotation);
                this.Broadphase.Upsert(Cell.StableId,Bounds);
                Cell.Position=Position;
                Cell.Rotation=Rotation;
            }catch(OverflowException){
                this.FaultBody(Cell,Tick,PhysicsFaultType.NumericOverflow);
            }
        }
    }

    private static LogicalScalar Length(Logical.Vector3 Value){
        if(!Space<LogicalScalar>.TryLength<ProfileScalarMath>(new(Value.R,Value.U,Value.F),out var Result)){
            throw new OverflowException();
        }
        return Result;
    }

    private void AdvancePrescribedTerrain(Body Cell,in PrescribedTerrainMotion Motion,ulong Tick,LogicalScalar Seconds,
        bool Sweep,bool Last){
        try{
            var Delta=Motion.Velocity.Linear*Seconds;
            var Spin=Motion.Velocity.Angular;
            var Frame=new FramePose(Motion.Frame.Position+Delta,IntegrateRotation(Motion.Frame.Rotation,Spin,Seconds),Logical.Vector3.One);
            if(!TryTerrainPose(Frame.Rotation,Motion.Offset,out var Lever,out var Rotation)){throw new OverflowException();}
            var Position=Frame.Position+Lever;
            var Velocity=new PhysicsVelocity{Linear=Motion.Velocity.Linear+Logical.Vector3.Cross(Spin,Lever),Angular=Spin};
            var Bounds=this.CalculateBounds(Cell,Position,Rotation);
            if(Sweep){
                this.RecordTerrainMotion(Cell,Motion.Frame.Position,Motion.Frame.Rotation,Delta,LogicalScalar.One,
                    Spin,Length(Spin)*Seconds,Motion.Offset,Motion.Velocity);
            }
            this.Broadphase.Upsert(Cell.StableId,Bounds);
            Cell.Position=Position;
            Cell.Rotation=Rotation;
            Cell.Velocity=Velocity;
            Cell.PrescribedTerrain=Last?null:Motion with{Frame=Frame};
        }catch(OverflowException){
            Cell.PrescribedTerrain=null;
            this.FaultBody(Cell,Tick,PhysicsFaultType.NumericOverflow);
        }
    }

    private static bool TryTerrainPose(LogicalQuaternion FrameRotation,in FramePose Offset,out Logical.Vector3 Lever,
        out LogicalQuaternion Rotation){
        Rotation=default;
        return FrameRotation.TryRotate(Offset.Position,out Lever)
            &&LogicalQuaternion.TryMultiply(FrameRotation,Offset.Rotation,out Rotation)&&Rotation.TryNormalize(out Rotation);
    }

    private void RecordTerrainMotions(Body Owner,HashSet<Body> Cells,Logical.Vector3 Start,LogicalQuaternion Rotation,
        Logical.Vector3 Delta,LogicalScalar Stop,LogicalScalar DeltaSeconds){
        var Spin=Owner.Velocity.Angular;
        var Angle=Length(Spin)*DeltaSeconds;
        foreach(var Cell in Cells){
            this.RecordTerrainMotion(Cell,Start,Rotation,Delta,Stop,Spin,Angle,Cell.TerrainOffset,null);
        }
    }

    private void RecordTerrainMotion(Body Cell,Logical.Vector3 Start,LogicalQuaternion Rotation,Logical.Vector3 Delta,
        LogicalScalar Stop,Logical.Vector3 Spin,LogicalScalar Angle,in FramePose Offset,PhysicsVelocity? PrescribedVelocity){
        if(Cell.Faulted||Cell.Collider.IsTrigger||this.CreateShape(Cell).Asset is not {Kind:PhysicsShapeAssetKind.StaticTriangleMesh} Asset){return;}
        var Extents=new Logical.Vector3(Max(Abs(Asset.Bounds.Min.R),Abs(Asset.Bounds.Max.R)),
            Max(Abs(Asset.Bounds.Min.U),Abs(Asset.Bounds.Max.U)),Max(Abs(Asset.Bounds.Min.F),Abs(Asset.Bounds.Max.F)));
        var Turn=Angle.IsZero?LogicalScalar.Zero:Angle*(Length(Offset.Position)+Length(Extents));
        var Margin=Turn+PhysicsNarrowPhase.TriangleHalfThickness+ContactSlop;
        var Padding=new Logical.Vector3(Margin,Margin,Margin);
        var AtStart=this.CalculateBounds(Cell);
        var Translation=Delta*Stop;
        var Swept=Combine(AtStart,new(AtStart.Min+Translation,AtStart.Max+Translation));
        this.TerrainMotions.Add(new(Cell,Start,Rotation,Delta,Stop,Spin,Turn,new(Swept.Min-Padding,Swept.Max+Padding),Offset,PrescribedVelocity));
    }

    public bool TryApplyCacheFrame(in PhysicsCacheFrame Frame,out string Error){
        Error=string.Empty;
        if(Frame.Bodies.Count!=this.Bodies.Count){
            Error="Physics cache body set does not match the active world.";
            return false;
        }
        this.CacheValidationIds.Clear();
        foreach(PhysicsBodyState State in Frame.Bodies){
            if(!this.CacheValidationIds.Add(State.StableId)||!this.Bodies.TryGetValue(State.StableId,out Body? Body)
                ||Body.Entity!=State.Entity||Body.RigidBody?.MotionType!=State.MotionType
                ||(State.MotionType!=PhysicsMotionType.Dynamic&&State.DeferredLinearImpulse!=Logical.Vector3.Zero)
                ||((State.MotionType!=PhysicsMotionType.Dynamic||!CanAccumulateAngularImpulse(Body.Collider.Shape))
                    &&State.DeferredAngularImpulse!=Logical.Vector3.Zero)
                ||!State.Rotation.TryNormalize(out _)){
                Error="Physics cache body identity or shape does not match the active world.";
                return false;
            }
            try{_=this.NarrowPhase.CalculateBounds(this.CreateShape(Body,State.Position,State.Rotation));}
            catch(OverflowException){
                Error="Physics cache body pose exceeds the logical domain.";
                return false;
            }
        }
        foreach(PhysicsEvent Event in Frame.Events){
            if(Event.Tick!=Frame.Tick){
                Error="Physics cache event tick does not match its frame.";
                return false;
            }
        }
        foreach(var Break in Frame.Breaks){
            if(!PhysicsCacheSerializer.IsCanonicalBreak(Break)){
                Error="Physics cache bond break is not valid.";
                return false;
            }
        }
        foreach(var Strain in Frame.Strains){
            if(!PhysicsCacheSerializer.IsCanonicalStrain(Strain)){
                Error="Physics cache internal strain is not valid.";
                return false;
            }
        }
        foreach(PhysicsBodyState State in Frame.Bodies){
            Body Body=this.Bodies[State.StableId];
            Body.Position=State.Position;
            Body.Rotation=State.Rotation;
            Body.Velocity=State.Velocity;
            Body.PrescribedTerrain=null;
            Body.DeferredLinearImpulse=State.DeferredLinearImpulse;
            Body.DeferredAngularImpulse=State.DeferredAngularImpulse;
            Body.IsSleeping=State.IsSleeping;
            Body.SleepTicks=State.SleepTicks;
            Body.Faulted=false;
            Body.WakeRequested=false;
            this.RecordRestingGravity(Body);
            this.Broadphase.Upsert(Body.StableId,this.CalculateBounds(Body));
        }
        this.ContactCache.Clear();
        this.CcdContacts.Clear();
        this.MutableEvents.Clear();
        this.MutableEvents.AddRange(Frame.Events);
        this.MutableBondBreaks.Clear();
        this.MutableBondStrains.Clear();
        this.MutableBondBreaks.AddRange(Frame.Breaks);
        this.MutableBondStrains.AddRange(Frame.Strains);
        this.LastCompletedStep=null;
        return true;
    }

    /// <summary>
    /// 物理の状態の要約値。位置、向き、速度、角速度、ためている力、眠り、継ぎ目、重力が入る。2 つの世界が同じ計算をしているかを比べるために使う。
    /// 形、質量、レイヤーなどの設定は入らない。
    /// </summary>
    public ulong ComputeStateHash(){
        const ulong Offset=global::AIGameEngine.Contracts.Fnv1aHash64.OffsetBasis;
        const ulong Prime=global::AIGameEngine.Contracts.Fnv1aHash64.Prime;
        ulong Hash=Offset;
        foreach(KeyValuePair<ulong,Body> Pair in this.Bodies){
            Body Body=Pair.Value;
            Hash=(Hash^Pair.Key)*Prime;
            Hash=HashScalar(Hash,Body.Position.R,Prime);
            Hash=HashScalar(Hash,Body.Position.U,Prime);
            Hash=HashScalar(Hash,Body.Position.F,Prime);
            Hash=HashScalar(Hash,Body.Velocity.Linear.R,Prime);
            Hash=HashScalar(Hash,Body.Velocity.Linear.U,Prime);
            Hash=HashScalar(Hash,Body.Velocity.Linear.F,Prime);
            Hash=HashScalar(Hash,Body.Rotation.R,Prime);
            Hash=HashScalar(Hash,Body.Rotation.U,Prime);
            Hash=HashScalar(Hash,Body.Rotation.F,Prime);
            Hash=HashScalar(Hash,Body.Rotation.W,Prime);
            Hash=HashScalar(Hash,Body.Velocity.Angular.R,Prime);
            Hash=HashScalar(Hash,Body.Velocity.Angular.U,Prime);
            Hash=HashScalar(Hash,Body.Velocity.Angular.F,Prime);
            if(Body.DeferredLinearImpulse!=Logical.Vector3.Zero){
                Hash=HashScalar(Hash,Body.DeferredLinearImpulse.R,Prime);
                Hash=HashScalar(Hash,Body.DeferredLinearImpulse.U,Prime);
                Hash=HashScalar(Hash,Body.DeferredLinearImpulse.F,Prime);
            }
            if(Body.DeferredAngularImpulse!=Logical.Vector3.Zero){
                Hash=(Hash^0xa6UL)*Prime;
                Hash=HashScalar(Hash,Body.DeferredAngularImpulse.R,Prime);
                Hash=HashScalar(Hash,Body.DeferredAngularImpulse.U,Prime);
                Hash=HashScalar(Hash,Body.DeferredAngularImpulse.F,Prime);
            }
            if(Body.TerrainOwner is {} Owner){
                Hash=((Hash^0x7eUL)*Prime^Owner.StableId)*Prime;
            }
            Hash=(Hash^(Body.IsSleeping?1UL:0UL))*Prime;
            if(Body.RigidBody is {GravityResponse:not GravityResponse.Local} RigidBody){Hash=((Hash^0x6aUL)*Prime^(ulong)RigidBody.GravityResponse)*Prime;}
            if(ChangedRestingGravity(Body) is {} Resting){
                Hash=(Hash^0x6bUL)*Prime;
                Hash=HashScalar(HashScalar(HashScalar(Hash,Resting.R,Prime),Resting.U,Prime),Resting.F,Prime);
            }
        }
        Hash=this.Gravity.AddTo(Hash,static(Value,Item)=>HashScalar(Value,Item,Prime));
        return this.HashJoints(Hash,Prime);
    }

    private static ulong HashScalar(ulong Hash,LogicalScalar Value,ulong Prime){
        Span<byte>Bytes=stackalloc byte[LogicalScalar.SerializedSize];
        (Value==LogicalScalar.Zero?LogicalScalar.Zero:Value).WriteLittleEndian(Bytes);
        for(var Offset=0;Offset<Bytes.Length;Offset+=8){
            var Bits=Bytes.Length-Offset>=8?System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(Bytes[Offset..]):System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(Bytes[Offset..]);
            Hash=(Hash^Bits)*Prime;
        }
        return Hash;
    }

    /// <summary>この場所で剛体が受ける、重力の加速度。重力を受けない物では、場所を調べない。</summary>
    private Logical.Vector3 GravityOn(in Logical.Vector3 Position,in RigidBody RigidBody)=>RigidBody.GravityFactor.IsZero
        ?Logical.Vector3.Zero:GravityQuery.At(this.Gravity,Position,RigidBody.GravityResponse)*RigidBody.GravityFactor;

    private bool UsesEverywhereGravity(in Logical.Vector3 Position,in RigidBody RigidBody){
        try{return GravityQuery.UsesEverywhere(this.Gravity,Position,RigidBody.GravityResponse);}
        catch(OverflowException){return true;}
    }

    /// <summary>この剛体の場所の、重力の強さ（m/s²）。剛体が無ければ、どこでも同じ重力の強さ。</summary>
    public LogicalScalar GravityStrength(Entity Entity){
        if(!this.StableIdByEntity.TryGetValue(Entity,out var Id)||this.Bodies[Id] is not {RigidBody:{} RigidBody} Body){return GravityQuery.RestingStrength;}
        return GravityField.StrengthOf(GravityQuery.At(this.Gravity,Body.Position,RigidBody.GravityResponse));
    }

    /// <summary>眠っている物のうち、受ける重力が眠ったときと違う物を起こす。</summary>
    private void WakeWhereGravityChanged(){
        foreach(var Body in this.Bodies.Values){
            if(!Body.IsSleeping||Body.WakeRequested||!IsDynamic(Body)||Body.RigidBody is not {GravityFactor.IsZero:false} RigidBody){continue;}
            try{Body.WakeRequested=GravityQuery.At(this.Gravity,Body.Position,RigidBody.GravityResponse)!=Body.RestingGravity;}
            catch(OverflowException){Body.WakeRequested=true;}
        }
    }

    private void RecordRestingGravity(Body Body){
        if(!Body.IsSleeping||Body.RigidBody is not {} RigidBody){return;}
        try{Body.RestingGravity=GravityQuery.At(this.Gravity,Body.Position,RigidBody.GravityResponse);}
        catch(OverflowException){Body.WakeRequested=true;}
    }

    /// <summary>眠ったときの重力。眠っていないか、どこでも同じ重力だったなら null。</summary>
    private static Logical.Vector3? ChangedRestingGravity(Body Body)=>
        IsDynamic(Body)&&Body.IsSleeping&&Body.RestingGravity!=GravityQuery.Everywhere?Body.RestingGravity:null;

    /// <summary>重力、座標系の見かけの力、減衰で、剛体 1 つの速度を進める。書き換えるのはこの剛体だけ。</summary>
    private void IntegrateVelocity(Body Body,in RigidBody RigidBody,LogicalScalar DeltaSeconds){
        Logical.Vector3 Acceleration=this.GravityOn(Body.Position,RigidBody);
        if(this.ActiveFrameDynamics is {} Frame){
            var Spin=Frame.AngularVelocity;
            Acceleration-=Frame.Acceleration.Linear
                +Logical.Vector3.Cross(Frame.Acceleration.Angular,Body.Position)
                +Logical.Vector3.Cross(Spin,Logical.Vector3.Cross(Spin,Body.Position))
                +Logical.Vector3.Cross(Spin,Body.Velocity.Linear)*2;
            Body.Velocity.Angular-=(Frame.Acceleration.Angular+Logical.Vector3.Cross(Spin,Body.Velocity.Angular))*DeltaSeconds;
            if(Spin!=Logical.Vector3.Zero&&(Body.DeferredLinearImpulse!=Logical.Vector3.Zero
                ||Body.DeferredAngularImpulse!=Logical.Vector3.Zero)){
                // 残差は同じ慣性ベクトルを表し続けるよう、新しい局所軸へ回す。
                var ToNewAxes=IntegrateRotation(LogicalQuaternion.Identity,Spin,DeltaSeconds).Conjugate();
                if(!ToNewAxes.TryRotate(Body.DeferredLinearImpulse,out var Linear)
                    ||!ToNewAxes.TryRotate(Body.DeferredAngularImpulse,out var Angular)){throw new OverflowException();}
                Body.DeferredLinearImpulse=Linear;
                Body.DeferredAngularImpulse=Angular;
            }
        }
        Body.Velocity.Linear+=Acceleration*DeltaSeconds;
        // ADR-0078/M0109：UE（Chaos）の線形・角減衰。v × max(0, 1 - damping × Δt)。減衰が0なら速度は変化しない。
        if(!RigidBody.LinearDamping.IsZero){
            var Factor=DampingFactor(RigidBody.LinearDamping,DeltaSeconds);
            Body.Velocity.Linear*=Factor;
            Body.DeferredLinearImpulse*=Factor;
        }
        if(!RigidBody.AngularDamping.IsZero){
            var Factor=DampingFactor(RigidBody.AngularDamping,DeltaSeconds);
            Body.Velocity.Angular*=Factor;
            Body.DeferredAngularImpulse*=Factor;
        }
    }

    private void ApplyCommands(ulong Tick,LogicalScalar DeltaSeconds,bool First){
        foreach(SimulationCommand Envelope in this.CommittedCommands){
            PhysicsCommand Command=Envelope.Payload;
            if(!First&&Command.Type is not (PhysicsCommandType.Force or PhysicsCommandType.ForceAtPoint or PhysicsCommandType.Torque or PhysicsCommandType.Water)){continue;}
            if(!this.StableIdByEntity.TryGetValue(Command.Entity,out ulong StableId)||!this.Bodies.TryGetValue(StableId,out Body? Body)){continue;}
            if(!First&&Body.Faulted){continue;}
            Logical.Vector3 PreviousPosition=Body.Position;
            LogicalQuaternion PreviousRotation=Body.Rotation;
            PhysicsVelocity PreviousVelocity=Body.Velocity;
            try{
                switch(Command.Type){
                    case PhysicsCommandType.Force when Body.RigidBody is {MotionType:PhysicsMotionType.Dynamic} RigidBody:
                        Body.Velocity.Linear+=Command.Vector/RigidBody.Mass*DeltaSeconds;
                        Wake(Body,Tick,this.MutableEvents);
                        break;
                    case PhysicsCommandType.Impulse when Body.RigidBody is {MotionType:PhysicsMotionType.Dynamic} RigidBody:
                        var Deferred=Body.DeferredLinearImpulse;
                        Body.Velocity.Linear+=ResolveLinearImpulse(Command.Vector,Command.Vector/RigidBody.Mass,RigidBody.Mass,ref Deferred);
                        Body.DeferredLinearImpulse=Deferred;
                        Wake(Body,Tick,this.MutableEvents);
                        break;
                    case PhysicsCommandType.ForceAtPoint when Body.RigidBody is {MotionType:PhysicsMotionType.Dynamic} RigidBody:
                        // ADR-0078/M0109：この力は Force と同様に重心を移動させ、重心まわりのモーメントでボディを回転させる。
                        Body.Velocity.Linear+=Command.Vector/RigidBody.Mass*DeltaSeconds;
                        ApplyTorque(Body,Logical.Vector3.Cross(Command.Point-Body.Position,Command.Vector),DeltaSeconds);
                        Wake(Body,Tick,this.MutableEvents);
                        break;
                    case PhysicsCommandType.Torque when Body.RigidBody is {MotionType:PhysicsMotionType.Dynamic}:
                        ApplyTorque(Body,Command.Vector,DeltaSeconds);
                        Wake(Body,Tick,this.MutableEvents);
                        break;
                    case PhysicsCommandType.Water when Body is {IsSleeping:false,RigidBody:{MotionType:PhysicsMotionType.Dynamic} RigidBody}:
                        Body.InWater=true;
                        Body.Velocity.Linear+=Command.Vector/RigidBody.Mass*DeltaSeconds;
                        ApplyTorque(Body,Command.Point,DeltaSeconds);
                        break;
                    case PhysicsCommandType.SetVelocity when Body.RigidBody is {MotionType:PhysicsMotionType.Dynamic}:
                        Body.Velocity=new PhysicsVelocity{Linear=Command.Vector,Angular=Command.Point};
                        Body.DeferredLinearImpulse=default;
                        Body.DeferredAngularImpulse=default;
                        Wake(Body,Tick,this.MutableEvents);
                        break;
                    case PhysicsCommandType.Sleep when Body.RigidBody is {MotionType:PhysicsMotionType.Dynamic}:
                        if(!Body.IsSleeping){
                            // このティックのスリープ更新では直前のティックも数え、自然に静止したボディと同様に Sleep イベントを報告する。
                            Body.IsSleeping=true;
                            Body.SleepTicks=59;
                            Body.Velocity=PhysicsVelocity.Zero;
                            Body.DeferredLinearImpulse=default;
                            Body.DeferredAngularImpulse=default;
                            this.RecordRestingGravity(Body);
                        }
                        break;
                    case PhysicsCommandType.Teleport when Body.RigidBody is {MotionType:PhysicsMotionType.Dynamic}:
                    case PhysicsCommandType.KinematicTarget when Body.TerrainOwner==null&&
                        Body.RigidBody is {MotionType:PhysicsMotionType.Kinematic}:
                        if(Command.Rotation.TryNormalize(out LogicalQuaternion Rotation)){
                            Body.PrescribedTerrain=null;
                            Body.Position=Command.Vector;
                            Body.Rotation=Rotation;
                            Wake(Body,Tick,this.MutableEvents);
                            this.Broadphase.Upsert(Body.StableId,this.CalculateBounds(Body));
                        }
                        else{
                            this.FaultBody(Body,Tick,PhysicsFaultType.InvalidQuaternion);
                        }
                        break;
                }
            }
            catch(OverflowException){
                Body.Position=PreviousPosition;
                Body.Rotation=PreviousRotation;
                Body.Velocity=PreviousVelocity;
                this.FaultBody(Body,Tick,PhysicsFaultType.NumericOverflow);
            }
        }
    }

    private void FaultBody(Body Body,ulong Tick,PhysicsFaultType Fault){
        Body.Faulted=true;
        Body.IsSleeping=true;
        Body.Velocity=PhysicsVelocity.Zero;
        Body.DeferredLinearImpulse=default;
        Body.DeferredAngularImpulse=default;
        this.MutableEvents.Add(new PhysicsEvent(Tick,BuildPairId(Body.StableId,Body.StableId),PhysicsEventType.Fault,Body.Entity,default,default,Fault));
    }

    private static void Wake(Body Body,ulong Tick,List<PhysicsEvent> Events){
        if(!Body.IsSleeping){Body.SleepTicks=0;return;}
        Body.IsSleeping=false;
        Body.SleepTicks=0;
        Events.Add(new PhysicsEvent(Tick,BuildPairId(Body.StableId,Body.StableId),PhysicsEventType.Wake,Body.Entity,default,default,default));
    }

    private static bool IsDynamic(Body Body)=>Body.RigidBody is {MotionType:PhysicsMotionType.Dynamic}&&!Body.Faulted;
    /// <summary>接触した物体を動かすボディ。起きている動的ボディ、または目標値で駆動されるキネマティックボディ。</summary>
    private static bool IsAwakeDynamic(Body Body)=>IsDynamic(Body)&&!Body.IsSleeping||Body.RigidBody is {MotionType:PhysicsMotionType.Kinematic}&&!Body.Faulted;
    private PhysicsUpdateStatus ValidateAndCalculateBounds(
        in PhysicsBodyDescription Description,out PhysicsAabb Bounds,out PhysicsShapeAsset? Asset){
        Bounds=default;
        Asset=null;
        if(Description.StableId==0||Description.Collider.Layer.Value>=64){return PhysicsUpdateStatus.InvalidInput;}
        if(!Description.Rotation.TryNormalize(out _)){return PhysicsUpdateStatus.InvalidInput;}
        if(Description.Collider.Shape==ColliderShape.StaticTriangleMesh
            &&Description.RigidBody is not (null or {MotionType:PhysicsMotionType.Kinematic})){return PhysicsUpdateStatus.InvalidShape;}
        if(Description.RigidBody is {Mass:var Mass}
            &&(Mass<=LogicalScalar.Zero||!LogicalScalar.TryDivide(LogicalScalar.One,Mass,out _))){
            return PhysicsUpdateStatus.InvalidMass;
        }
        if(!this.TryResolveAsset(Description.Collider,out Asset)){return PhysicsUpdateStatus.InvalidShape;}
        if(Description.Collider.Shape==ColliderShape.Box
            &&(Description.Collider.HalfExtents.R<=LogicalScalar.Zero
                ||Description.Collider.HalfExtents.U<=LogicalScalar.Zero
                ||Description.Collider.HalfExtents.F<=LogicalScalar.Zero)
            ||Description.Collider.Shape==ColliderShape.Sphere&&Description.Collider.Radius<=LogicalScalar.Zero
            ||Description.Collider.Shape==ColliderShape.Capsule
                &&(Description.Collider.Radius<=LogicalScalar.Zero||Description.Collider.HalfHeight<LogicalScalar.Zero)){
            return PhysicsUpdateStatus.InvalidShape;
        }
        try{
            Bounds=this.NarrowPhase.CalculateBounds(new PhysicsCollisionShape(
                Description.Collider,Description.Position,Description.Rotation,Asset));
            return PhysicsUpdateStatus.Success;
        }
        catch(OverflowException){return PhysicsUpdateStatus.NumericOverflow;}
    }

    private bool TryResolveAsset(in Collider Collider,out PhysicsShapeAsset? Asset){
        Asset=null;
        if(Collider.Shape is not (ColliderShape.ConvexAsset or ColliderShape.StaticTriangleMesh or ColliderShape.Compound)){return true;}
        if(string.IsNullOrWhiteSpace(Collider.Asset)||!this.Shapes.TryGet(Collider.Asset,out PhysicsShapeAsset Resolved)){return false;}
        if(Collider.Shape==ColliderShape.ConvexAsset&&Resolved.Kind!=PhysicsShapeAssetKind.Convex
            ||Collider.Shape==ColliderShape.StaticTriangleMesh&&Resolved.Kind!=PhysicsShapeAssetKind.StaticTriangleMesh
            ||Collider.Shape==ColliderShape.Compound&&Resolved.Kind!=PhysicsShapeAssetKind.Compound){return false;}
        Asset=Resolved;
        return true;
    }

    private PhysicsCollisionShape CreateShape(Body Body)=>this.CreateShape(Body,Body.Position);

    private PhysicsCollisionShape CreateShape(Body Body,Logical.Vector3 Position)=>this.CreateShape(Body,Position,Body.Rotation);

    private PhysicsCollisionShape CreateShape(Body Body,Logical.Vector3 Position,LogicalQuaternion Rotation)=>
        new(Body.Collider,Position,Rotation,Body.Asset);

    private PhysicsAabb CalculateBounds(Body Body)=>this.NarrowPhase.CalculateBounds(this.CreateShape(Body));
    private PhysicsAabb CalculateBounds(Body Body,Logical.Vector3 Position)=>this.NarrowPhase.CalculateBounds(this.CreateShape(Body,Position));
    private PhysicsAabb CalculateBounds(Body Body,Logical.Vector3 Position,LogicalQuaternion Rotation)=>
        this.NarrowPhase.CalculateBounds(this.CreateShape(Body,Position,Rotation));

    private static Logical.Vector3 ShapeHalfExtents(in Collider Collider)=>Collider.Shape switch{
        ColliderShape.Sphere=>new Logical.Vector3(Collider.Radius,Collider.Radius,Collider.Radius),
        ColliderShape.Capsule=>new Logical.Vector3(Collider.Radius,Collider.Radius+Collider.HalfHeight,Collider.Radius),
        _=>Collider.HalfExtents,
    };

    /// <summary>
    /// 削除または変更されたボディの接触を破棄する。ADR-0078/M0113：スリープ中のボディは積分処理されないため、破棄した接触の相手側に次のステップで起きるよう通知する。これをしないと、寿命が尽きた
    /// 破片や崩壊した破壊可能オブジェクトに寄りかかっていた破片が空中に浮いたままになる。
    /// </summary>
    private void RemoveContactsFor(ulong StableId){
        this.ContactRemovalScratch.Clear();
        foreach(KeyValuePair<(ulong First,ulong Second),CachedContact> Pair in this.ContactCache){
            if(Pair.Key.First!=StableId&&Pair.Key.Second!=StableId){continue;}
            this.ContactRemovalScratch.Add(Pair.Key);
            Body Other=Pair.Key.First==StableId?Pair.Value.Second:Pair.Value.First;
            if(Other.StableId!=StableId&&Other.IsSleeping){Other.WakeRequested=true;}
        }
        foreach((ulong First,ulong Second) Key in this.ContactRemovalScratch){this.ContactCache.Remove(Key);}
        this.ContactRemovalScratch.Clear();
    }

    private static bool CanCollide(Body First,Body Second)=>
        First.Collider.CollidesWith.Contains(Second.Collider.Layer)
        &&Second.Collider.CollidesWith.Contains(First.Collider.Layer)
        &&First.TerrainOwner?.Faulted!=true&&Second.TerrainOwner?.Faulted!=true
        &&!ReferenceEquals(First.TerrainOwner??First,Second.TerrainOwner??Second);

    private bool TryGetContact((ulong First,ulong Second) Key,[System.Diagnostics.CodeAnalysis.NotNullWhen(true)]out CachedContact? Contact){
        int Minimum=0;
        int Maximum=this.ContactCache.Count-1;
        while(Minimum<=Maximum){
            int Index=Minimum+(Maximum-Minimum)/2;
            (ulong First,ulong Second) Candidate=this.ContactCache.Keys[Index];
            int Result=Candidate.First.CompareTo(Key.First);
            if(Result==0){Result=Candidate.Second.CompareTo(Key.Second);}
            if(Result==0){
                Contact=this.ContactCache.Values[Index];
                return true;
            }
            if(Result<0){Minimum=Index+1;}
            else{Maximum=Index-1;}
        }
        Contact=null;
        return false;
    }

    private static PhysicsAabb Combine(in PhysicsAabb Left,in PhysicsAabb Right)=>new(
        new Logical.Vector3(Min(Left.Min.R,Right.Min.R),Min(Left.Min.U,Right.Min.U),Min(Left.Min.F,Right.Min.F)),
        new Logical.Vector3(Max(Left.Max.R,Right.Max.R),Max(Left.Max.U,Right.Max.U),Max(Left.Max.F,Right.Max.F)));

    private static bool TryRayAabb(in PhysicsRay Ray,in PhysicsAabb Bounds,out LogicalScalar Distance,out Logical.Vector3 Normal){
        LogicalScalar Near=LogicalScalar.Zero;
        LogicalScalar Far=Ray.MaxDistance;
        Normal=default;
        if(!ClipAxis(Ray.Origin.R,Ray.Direction.R,Bounds.Min.R,Bounds.Max.R,Logical.Vector3.UnitR,ref Near,ref Far,ref Normal)
            ||!ClipAxis(Ray.Origin.U,Ray.Direction.U,Bounds.Min.U,Bounds.Max.U,Logical.Vector3.UnitU,ref Near,ref Far,ref Normal)
            ||!ClipAxis(Ray.Origin.F,Ray.Direction.F,Bounds.Min.F,Bounds.Max.F,Logical.Vector3.UnitF,ref Near,ref Far,ref Normal)){
            Distance=default;
            return false;
        }
        Distance=Near;
        return true;
    }

    private static bool ClipAxis(LogicalScalar Origin,LogicalScalar Direction,LogicalScalar Minimum,LogicalScalar Maximum,Logical.Vector3 Axis,ref LogicalScalar Near,ref LogicalScalar Far,ref Logical.Vector3 Normal){
        if(Direction.IsZero){return Origin>=Minimum&&Origin<=Maximum;}
        LogicalScalar First=(Minimum-Origin)/Direction;
        LogicalScalar Second=(Maximum-Origin)/Direction;
        Logical.Vector3 CandidateNormal=Direction>LogicalScalar.Zero?-Axis:Axis;
        if(First>Second){(First,Second)=(Second,First);}
        if(First>Near){Near=First;Normal=CandidateNormal;}
        if(Second<Far){Far=Second;}
        return Near<=Far&&Far>=LogicalScalar.Zero;
    }

    private static ulong BuildPairId(ulong First,ulong Second){
        if(First>Second){(First,Second)=(Second,First);}
        ulong Hash=global::AIGameEngine.Contracts.Fnv1aHash64.OffsetBasis;
        Hash=(Hash^First)*global::AIGameEngine.Contracts.Fnv1aHash64.Prime;
        return (Hash^Second)*global::AIGameEngine.Contracts.Fnv1aHash64.Prime;
    }
    private static LogicalScalar Min(LogicalScalar Left,LogicalScalar Right)=>Left<Right?Left:Right;
    private static LogicalScalar Abs(LogicalScalar Value)=>Value<0?-Value:Value;
    private static LogicalScalar Max(LogicalScalar Left,LogicalScalar Right)=>Left>Right?Left:Right;
    private static LogicalScalar Clamp(LogicalScalar Value,LogicalScalar Minimum,LogicalScalar Maximum)=>
        Value<Minimum?Minimum:Value>Maximum?Maximum:Value;

    private sealed class PhysicsSweepHitComparer:IComparer<PhysicsSweepHit>{
        public static readonly PhysicsSweepHitComparer Instance=new();
        public int Compare(PhysicsSweepHit Left,PhysicsSweepHit Right){
            int Result=Left.Distance.CompareTo(Right.Distance);
            return Result!=0?Result:Left.StableId.CompareTo(Right.StableId);
        }
    }

    private sealed class PhysicsRayHitComparer:IComparer<PhysicsRayHit>{
        public static readonly PhysicsRayHitComparer Instance=new();
        public int Compare(PhysicsRayHit Left,PhysicsRayHit Right){
            int Result=Left.Distance.CompareTo(Right.Distance);
            return Result!=0?Result:Left.StableId.CompareTo(Right.StableId);
        }
    }
}
