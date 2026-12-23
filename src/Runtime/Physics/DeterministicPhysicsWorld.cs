using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.World;
using SimulationCommand=CSharpGameEngine.Runtime.Simulation.SimulationCommand<CSharpGameEngine.Runtime.Physics.PhysicsCommand>;

namespace CSharpGameEngine.Runtime.Physics;

internal readonly record struct TerrainReactionImpulse(Logical.Vector3 Linear,Logical.Vector3 Angular){
    internal TerrainReactionImpulse Add(in TerrainReactionImpulse Other)=>new(this.Linear+Other.Linear,this.Angular+Other.Angular);
    internal TerrainReactionImpulse AddAt(Logical.Vector3 Lever,Logical.Vector3 Impulse)=>
        this.Add(new(Impulse,Logical.Vector3.Cross(Lever,Impulse)));
}

internal readonly record struct PhysicsBodyContinuation(TerrainReactionImpulse Impulse,ushort SleepTicks,bool IsSleeping,bool WakeRequested);
internal readonly record struct CompletedPhysicsStep(ulong Tick,int TickRate,int Substeps,LogicalScalar SubstepSeconds,LogicalScalar LastSubstepSeconds);

/// <summary>ローカルのメートル座標領域に対する決定論的な剛体ワールド。外部からの操作とステップは単一の所有者が行う。</summary>
public sealed partial class DeterministicPhysicsWorld:IReadOnlyPhysicsWorld {
    private sealed class Body(in PhysicsBodyDescription Description,PhysicsShapeAsset? Asset) {
        internal readonly Entity Entity=Description.Entity;
        internal readonly ulong StableId=Description.StableId;
        internal Collider Collider=Description.Collider;
        internal PhysicsShapeAsset? Asset=Asset;
        internal RigidBody? RigidBody=Description.RigidBody;
        internal Logical.Vector3 Position=Description.Position;
        internal LogicalQuaternion Rotation=Description.Rotation;
        internal PhysicsVelocity Velocity=Description.Velocity;
        internal Logical.Vector3 DeferredLinearImpulse;
        internal Logical.Vector3 DeferredAngularImpulse;
        internal Logical.Vector3 InitialPosition=Description.Position;
        internal LogicalQuaternion InitialRotation=Description.Rotation;
        internal PhysicsVelocity InitialVelocity=Description.Velocity;
        internal uint SnapshotRevision;
        internal bool IsSleeping;
        internal ushort SleepTicks;
        internal bool Faulted;
        internal Body? TerrainOwner;
        internal HashSet<Body>? AttachedTerrain;
        internal FramePose TerrainOffset;
        internal bool IsSynchronizedTerrain;
        internal PrescribedTerrainMotion? PrescribedTerrain;
        internal Logical.Vector3? TerrainReactionOrigin;
        internal TerrainReactionImpulse TerrainReaction;
        /// <summary>ADR-0078/M0113：接触していたボディが削除または変更されたため、スリープ中のボディを次のステップ開始時に起こす（支持を失った可能性がある）。</summary>
        internal bool WakeRequested;
    }

    internal struct CachedPoint {
        /// <summary>接触パッチの法線（M0124：1つの接触は面の向きごとに1つのパッチを保持する）。第1ボディから第2ボディへ向かう。</summary>
        internal Logical.Vector3 Normal;
        internal Logical.Vector3 Position;
        internal LogicalScalar Penetration;
        internal LogicalScalar NormalImpulse;
        internal LogicalScalar TangentImpulse;
        internal Logical.Vector3 Tangent;
        /// <summary>解決前の接近速度を基にした、この点が面から離れる速度（反復処理の各回で同じ値を目標にする）。</summary>
        internal LogicalScalar Bounce;
        /// <summary>このステップ中に面へ到達する予測接触点（貫入量は負）。接触中の点と同じように拘束する。</summary>
        internal bool Reaching;
        /// <summary>直前のステップでの接近速度が跳ね返りしきい値を超える衝撃だったため、その力積を支持力として次のステップに引き継がない。</summary>
        internal bool Impacted;
    }

    internal readonly record struct CheckpointPatch(uint Feature,Logical.Vector3 Normal,CachedPoint[] Points);
    internal readonly record struct CheckpointContact(ulong First,ulong Second,bool IsTrigger,CheckpointPatch[] Patches);

    internal void CollectCheckpointContacts(List<CheckpointContact> Results,Func<Entity,bool> CanSave){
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

    internal bool CanRestoreCheckpointContact(in CheckpointContact Saved)=>
        this.Bodies.TryGetValue(Saved.First,out var First)&&this.Bodies.TryGetValue(Saved.Second,out var Second)
        &&!First.Faulted&&!Second.Faulted&&CanCollide(First,Second)
        &&Saved.IsTrigger==(First.Collider.IsTrigger||Second.Collider.IsTrigger)
        &&!this.ContactCache.ContainsKey((Saved.First,Saved.Second));

    internal void RestoreCheckpointContact(in CheckpointContact Saved){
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

    private sealed class CachedContact(Body First,Body Second) {
        internal readonly Body First=First;
        internal readonly Body Second=Second;
        internal Body FirstResponse=>this.First.TerrainOwner??this.First;
        internal Body SecondResponse=>this.Second.TerrainOwner??this.Second;
        /// <summary>パッチの順に格納したすべてのパッチの接触点（パッチ k の範囲は <see cref="PatchStart"/>[k] ～ PatchStart[k] + <see cref="PatchCount"/>[k]）。</summary>
        internal readonly CachedPoint[] Points=new CachedPoint[PhysicsNarrowPhase.MaximumContactPoints];
        /// <summary>新しいパッチがウォームスタート済みの力積を引き継ぐ間、直前のティックの接触点を保持する。</summary>
        internal readonly CachedPoint[] Previous=new CachedPoint[PhysicsNarrowPhase.MaximumContactPoints];
        internal int PointCount;
        internal int Patches;
        internal readonly int[] PatchStart=new int[PhysicsNarrowPhase.MaximumContactPatches];
        internal readonly int[] PatchCount=new int[PhysicsNarrowPhase.MaximumContactPatches];
        internal readonly uint[] PatchFeature=new uint[PhysicsNarrowPhase.MaximumContactPatches];
        internal readonly Logical.Vector3[] PatchNormal=new Logical.Vector3[PhysicsNarrowPhase.MaximumContactPatches];
        internal bool Active;
        internal bool WasActive;
        internal bool IsTrigger;
        internal bool SolvedAtImpact;
        internal bool KeepLinearRemainder;
        internal SphereContactArithmetic? SphereArithmetic;
        internal LogicalScalar ImpactImpulse;
        internal TerrainReactionImpulse FirstReaction;
        internal TerrainReactionImpulse SecondReaction;
        internal LogicalScalar MaximumPenetration {
            get {
                LogicalScalar Result=LogicalScalar.Zero;
                for(int Index=0;Index<this.PointCount;Index++){
                    if(this.Points[Index].Penetration>Result){ Result=this.Points[Index].Penetration; }
                }
                return Result;
            }
        }
        internal LogicalScalar TotalNormalImpulse {
            get {
                LogicalScalar Result=this.ImpactImpulse;
                for(int Index=0;Index<this.PointCount;Index++){ Result+=this.Points[Index].NormalImpulse; }
                return Result;
            }
        }
    }

    private sealed class ContactIsland {
        internal readonly List<CachedContact> Contacts=[];
        internal ExceptionDispatchInfo? Failure;
    }

    private sealed class PairKeyComparer:IComparer<(ulong First,ulong Second)> {
        internal static readonly PairKeyComparer Instance=new();
        public int Compare((ulong First,ulong Second) Left,(ulong First,ulong Second) Right){
            int Result=Left.First.CompareTo(Right.First);
            return Result!=0?Result:Left.Second.CompareTo(Right.Second);
        }
    }

    private readonly record struct CcdContact(ulong First,ulong Second,PhysicsContactCandidate Contact,ulong StaticSweepMover=0,
        LogicalScalar? AppliedImpulse=null);

    private readonly record struct SphereMotion(Body Body,Logical.Vector3 Start,Logical.Vector3 Center,
        Logical.Vector3 Displacement,LogicalScalar StartTime,LogicalScalar Stop,PhysicsAabb Bounds,bool CanSweep) {
        internal Logical.Vector3 OffsetAt(LogicalScalar Time)=>this.Displacement*(Clamp(Time,this.StartTime,this.Stop)-this.StartTime);
        internal Logical.Vector3 CenterAt(LogicalScalar Time)=>this.Center+this.OffsetAt(Time);
    }

    private readonly record struct TerrainMotion(Body Cell,Logical.Vector3 Start,LogicalQuaternion Rotation,
        Logical.Vector3 Delta,LogicalScalar Stop,Logical.Vector3 Spin,LogicalScalar Turn,PhysicsAabb Bounds,FramePose Offset,
        PhysicsVelocity? PrescribedVelocity){
        internal Logical.Vector3 PositionAt(LogicalScalar Time)=>this.Start+this.Delta*Min(Time,this.Stop);
        internal LogicalQuaternion RotationAt(LogicalScalar Time,LogicalScalar DeltaSeconds)=>IntegrateRotation(this.Rotation,this.Spin,Time*DeltaSeconds);
    }

    private readonly record struct PrescribedTerrainMotion(FramePose Frame,FramePose Offset,PhysicsVelocity Velocity);

    private const int DefaultTickRate=60;
    // 既存の60 Hzキャッシュと軌跡の演算値を維持する。
    private static readonly LogicalScalar DefaultDeltaSeconds=LogicalScalar.FromSingle(1f/DefaultTickRate);
    private static readonly Logical.Vector3 Gravity=new(0,LogicalScalar.FromSingle(-9.80665f),0);
    private static readonly LogicalScalar SleepLinearSquared=LogicalScalar.FromSingle(0.0001f);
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

    private sealed class MeshContactCacheEntry {
        internal MeshContactKey Key;
        internal readonly List<PhysicsContactCandidate> Contacts=[];
    }
    private readonly List<PhysicsContactCandidate> PatchScratch=[];
    private readonly SortedList<(ulong First,ulong Second),CachedContact> ContactCache=new(PairKeyComparer.Instance);
    private readonly List<ulong> QueryCandidates=[];
    private readonly List<SimulationCommand> CommittedCommands=[];
    private readonly List<PhysicsRayHit> SweepRayHits=[];
    private readonly List<PhysicsEvent> MutableEvents=[];
    private readonly List<(ulong First,ulong Second)> ContactRemovalScratch=[];
    private readonly List<CcdContact> CcdContacts=[];
    private readonly List<SphereMotion> SphereMotions=[];
    private readonly List<TerrainMotion> TerrainMotions=[];
    private readonly List<(int First,int Second)> SpherePairs=[];
    private readonly HashSet<(ulong First,ulong Second)> SolvedSpherePairs=[];
    private readonly HashSet<ulong> CacheValidationIds=[];
    private readonly int MaximumContactWorkers;
    private readonly List<CachedContact> SolvingContacts=[];
    private readonly Dictionary<Body,Body> ContactParents=[];
    private readonly Dictionary<Body,ContactIsland> ContactIslandByRoot=[];
    private readonly List<ContactIsland> ContactIslands=[];
    private readonly SortedDictionary<ulong,Body> BoundTerrain=[];
    private int TerrainReactionCaptureCount;
    private FrameDynamics? ActiveFrameDynamics;
    internal FrameDynamics? ConfiguredFrameDynamics=>this.ActiveFrameDynamics;

    private readonly List<PhysicsBondBreak> MutableBondBreaks=[];
    private readonly List<PhysicsBondStrain> MutableBondStrains=[];

    public DeterministicPhysicsWorld():this(CSharpGameEngine.Execution.WorkerThreads.Count){}

    internal DeterministicPhysicsWorld(int MaximumContactWorkers){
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
        if(RootStableId==0||Bond<0||Strain<=LogicalScalar.Zero){ throw new ArgumentOutOfRangeException(nameof(Bond),"An internal strain names a destructible's stable ID, a bond and a strain above zero."); }
        this.MutableBondStrains.Add(new PhysicsBondStrain(RootStableId,Bond,Strain));
    }

    /// <summary>
    /// <paramref name="Tick"/> に破壊可能オブジェクトのボンドが切れたことを記録する（ADR-0078/M0113）。<see cref="BondBreaks"/>（キャッシュが保持
    /// する）と <see cref="Events"/> に追加し、<see cref="PhysicsEventType.BondBroken"/> イベントを発生させる。その
    /// <see cref="PhysicsEvent.First"/> は破壊可能オブジェクト、力積はボンドを切ったひずみ、ペア ID はそのボンド固有の値とする。
    /// </summary>
    public void ReportBondBreak(ulong Tick,Entity Destructible,ulong RootStableId,int Bond,LogicalScalar Strain){
        if(RootStableId==0||Bond<0||Strain<LogicalScalar.Zero){ throw new ArgumentOutOfRangeException(nameof(Bond),"A bond break names a destructible's stable ID, a bond and a strain of zero or more."); }
        this.MutableBondBreaks.Add(new PhysicsBondBreak(RootStableId,Bond,Strain));
        // Step がイベントを並べる順（ティック、ペア ID、種類）を保ち、読み取り側に一貫した順序で渡す。
        var Event=new PhysicsEvent(Tick,BondPairId(RootStableId,Bond),PhysicsEventType.BondBroken,Destructible,default,Strain,default);
        var Index=this.MutableEvents.Count;
        while(Index>0&&CompareEvents(this.MutableEvents[Index-1],Event)>0){ Index--; }
        this.MutableEvents.Insert(Index,Event);
    }

    private static int CompareEvents(in PhysicsEvent Left,in PhysicsEvent Right){
        int Result=Left.Tick.CompareTo(Right.Tick);
        if(Result!=0){ return Result; }
        Result=Left.PairId.CompareTo(Right.PairId);
        return Result!=0?Result:Left.Type.CompareTo(Right.Type);
    }

    /// <summary><see cref="PhysicsEventType.BondBroken"/> イベントのペア ID。破壊可能オブジェクトの安定 ID とボンドから計算する FNV-1a ハッシュで、各ボンドのイベントを個別に順序付ける。</summary>
    public static ulong BondPairId(ulong RootStableId,int Bond){
        ulong Hash=14695981039346656037UL;
        Hash=(Hash^RootStableId)*1099511628211UL;
        Hash=(Hash^0xb0dUL)*1099511628211UL;
        return (Hash^(ulong)(uint)Bond)*1099511628211UL;
    }
    public PhysicsCommands Commands { get; }=new();
    public PhysicsShapeCatalog Shapes { get; }=new();
    public Logical.Vector3 DomainOrigin { get;set; }=Logical.Vector3.Zero;

    /// <summary>次のステップで使う局所参照系の運動。null は慣性系として扱う従来の設定。</summary>
    public void ConfigureFrameDynamics(FrameDynamics? Dynamics){
        if(this.ActiveFrameDynamics==Dynamics){return;}
        this.ActiveFrameDynamics=Dynamics;
        foreach(var Body in this.Bodies.Values){
            if(IsDynamic(Body)&&Body.IsSleeping){Body.WakeRequested=true;}
        }
    }

    internal bool CanRebaseLinearVelocity(Logical.Vector3 FrameJump){
        foreach(var Body in this.Bodies.Values){
            if(!IsDynamic(Body)){continue;}
            var Velocity=Body.Velocity.Linear;
            if(!LogicalScalar.TrySubtract(Velocity.R,FrameJump.R,out _)
                ||!LogicalScalar.TrySubtract(Velocity.U,FrameJump.U,out _)
                ||!LogicalScalar.TrySubtract(Velocity.F,FrameJump.F,out _)){return false;}
        }
        return true;
    }

    internal void RebaseLinearVelocity(ulong Tick,Logical.Vector3 FrameJump){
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
        if(Status!=PhysicsUpdateStatus.Success){ return Status; }
        if(this.StableIdByEntity.TryGetValue(Description.Entity,out ulong OldStableId)&&OldStableId!=Description.StableId){
            this.Remove(Description.Entity);
        }
        if(this.Bodies.TryGetValue(Description.StableId,out Body? Body)){
            if(Body.Entity!=Description.Entity){ return PhysicsUpdateStatus.InvalidInput; }
            this.DetachTerrainCell(Body);
            if(Description.RigidBody is not {MotionType:PhysicsMotionType.Dynamic}||!CanAccumulateAngularImpulse(Description.Collider.Shape)){
                this.DetachOwnedTerrain(Body);
            }else if(Body.AttachedTerrain is { } Cells){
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
        else {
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
        if(ReactionBody is { } Receiver&&(Receiver==Terrain.Entity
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
    internal bool HasStaticMesh(Entity Entity,ulong StableId,string ShapeId,PhysicsLayer Layer,in PhysicsMaterial Material){
        if(!this.Bodies.TryGetValue(StableId,out var Body)||Body.Entity!=Entity){ return false; }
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

    internal PhysicsUpdateStatus Synchronize(in PhysicsBodyDescription Description,uint SnapshotRevision=0)=>
        this.Synchronize(Description,UpdateKinematicPose:false,SnapshotRevision:SnapshotRevision);

    private PhysicsUpdateStatus Synchronize(in PhysicsBodyDescription Description,bool UpdateKinematicPose,uint SnapshotRevision=0){
        PhysicsUpdateStatus Status=this.ValidateAndCalculateBounds(Description,out PhysicsAabb Bounds,out PhysicsShapeAsset? Asset);
        if(Status!=PhysicsUpdateStatus.Success){ return Status; }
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
        }else if(Body.AttachedTerrain is { } Cells&&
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
        if(ShapeChanged||Restored){ this.RemoveContactsFor(Description.StableId); }
        this.StableIdByEntity[Description.Entity]=Description.StableId;
        this.Broadphase.Upsert(Description.StableId,Bounds);
        return PhysicsUpdateStatus.Success;
    }

    internal bool TryTransferRigidBody(Entity Entity,DeterministicPhysicsWorld Target,
        ReferenceFrameSnapshot Frames,ReferenceFrameId SourceFrame,ReferenceFrameId TargetFrame,
        out PhysicsBodyState State,out string Error){
        State=default;
        if(ReferenceEquals(this,Target)||!this.StableIdByEntity.TryGetValue(Entity,out ulong Id)
            ||!this.Bodies.TryGetValue(Id,out var Body)||Body.Faulted
            ||Body.RigidBody is not { MotionType:PhysicsMotionType.Dynamic or PhysicsMotionType.Kinematic } RigidBody){
            Error="A live dynamic or kinematic body is required in the source domain.";
            return false;
        }
        if(Target.StableIdByEntity.ContainsKey(Entity)||Target.Bodies.ContainsKey(Id)){
            Error="The destination already owns the entity or its stable physics ID.";
            return false;
        }
        if(Body.TerrainOwner!=null||Body.AttachedTerrain!=null
            ||this.Commands.Pending.Any(Command=>Command.Payload.Entity==Entity)
            ||Target.Commands.Pending.Any(Command=>Command.Payload.Entity==Entity)
            ||this.ContactCache.Values.Any(Contact=>Contact.Active&&(Contact.First==Body||Contact.Second==Body))){
            Error="A terrain binding, pending coordinate-dependent command or active contact still owns this body.";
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
        if(RigidBody.MotionType==PhysicsMotionType.Dynamic&&!RigidBody.GravityFactor.IsZero
            &&(!FrameRotation.R.IsZero||!FrameRotation.F.IsZero)){
            Error="A body affected by gravity requires matching up axes in both physics domains.";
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
        Target.Bodies.Add(Id,new Body(Description,Asset) {
            InitialPosition=Initial.Position,InitialRotation=Initial.Rotation,InitialVelocity=Initial.Velocity,
            DeferredLinearImpulse=Converted.DeferredLinearImpulse,DeferredAngularImpulse=Converted.DeferredAngularImpulse,
            IsSleeping=Converted.IsSleeping,SleepTicks=Converted.SleepTicks,WakeRequested=Body.WakeRequested,
            SnapshotRevision=Body.SnapshotRevision
        });
        Target.StableIdByEntity.Add(Entity,Id);
        Target.Broadphase.Upsert(Id,Bounds);
        this.Remove(Entity);
        State=Converted;
        Error=string.Empty;
        return true;
    }

    public bool Remove(Entity Entity){
        if(!this.StableIdByEntity.Remove(Entity,out ulong StableId)){ return false; }
        var Body=this.Bodies[StableId];
        if(Body.TerrainReactionOrigin.HasValue){this.TerrainReactionCaptureCount--;}
        this.DetachTerrainCell(Body);
        this.DetachOwnedTerrain(Body);
        this.Broadphase.Remove(StableId);
        this.Bodies.Remove(StableId);
        this.RemoveContactsFor(StableId);
        return true;
    }

    private void DetachTerrainCell(Body Cell){
        if(Cell.TerrainOwner is not { } Owner){return;}
        Cell.TerrainOwner=null;
        this.BoundTerrain.Remove(Cell.StableId);
        var Cells=Owner.AttachedTerrain!;
        Cells.Remove(Cell);
        if(Cells.Count==0){Owner.AttachedTerrain=null;}
        this.RemoveContactsFor(Cell.StableId);
    }

    private void DetachOwnedTerrain(Body Owner){
        if(Owner.AttachedTerrain is not { } Cells){return;}
        Owner.AttachedTerrain=null;
        foreach(var Cell in Cells){
            Cell.TerrainOwner=null;
            this.BoundTerrain.Remove(Cell.StableId);
            this.RemoveContactsFor(Cell.StableId);
        }
    }

    public void Clear(){
        this.Bodies.Clear();
        this.TerrainReactionCaptureCount=0;
        this.BoundTerrain.Clear();
        this.MeshContactCache=null;
        this.NarrowPhase.ClearQueryCaches();
        this.Search?.ClearQueryCaches();
        this.StableIdByEntity.Clear();
        this.Broadphase.Clear();
        this.ContactCache.Clear();
        this.CcdContacts.Clear();
        this.MutableEvents.Clear();
        this.MutableBondBreaks.Clear();
        this.MutableBondStrains.Clear();
        this.LastCompletedStep=null;
    }

    internal void Reset(ulong Tick){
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

    internal CompletedPhysicsStep? LastCompletedStep { get;private set; }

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
        foreach(var Pending in this.Commands.Pending){
            var Command=Pending.Payload;
            if(Command.TargetTick==Tick&&Command.Type!=PhysicsCommandType.Sleep
                &&this.StableIdByEntity.TryGetValue(Command.Entity,out var Id)
                &&this.Bodies[Id].RigidBody!=null){return Maximum;}
        }
        var Size=LogicalScalar.MaxValue;
        LogicalScalar Largest=default,SecondLargest=default;
        try{
            foreach(var Body in this.Bodies.Values){
                if(Body.Faulted){continue;}
                var Shape=Body.Collider;
                Logical.Vector3 HalfExtent=Shape.Shape switch {
                    ColliderShape.Box=>Shape.HalfExtents,
                    ColliderShape.Sphere=>new(Shape.Radius,Shape.Radius,Shape.Radius),
                    ColliderShape.Capsule=>new(Shape.Radius,Shape.HalfHeight+Shape.Radius,Shape.Radius),
                    _=>Body.Asset is { Kind:not PhysicsShapeAssetKind.StaticTriangleMesh } Asset
                        ?(Asset.Bounds.Max-Asset.Bounds.Min)/2:default,
                };
                var BodySize=Min(HalfExtent.R,Min(HalfExtent.U,HalfExtent.F));
                if(BodySize>LogicalScalar.Zero){Size=Min(Size,BodySize);}
                if(Body.PrescribedTerrain.HasValue){return Maximum;}
                if(Body.RigidBody is not { } RigidBody){continue;}
                // A queued wake is consumed before the first integration, so predict that motion now.
                if(Body.IsSleeping&&(!Body.WakeRequested||RigidBody.MotionType!=PhysicsMotionType.Dynamic)){continue;}
                if(this.ActiveFrameDynamics is { } Frame&&Frame!=default){return Maximum;}
                var Travel=Length(Body.Velocity.Linear*Duration);
                if(RigidBody.MotionType==PhysicsMotionType.Dynamic){
                    Travel+=Length((Gravity*RigidBody.GravityFactor)*Duration)*Duration;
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
        try {
            for(int Index=0;Index<Substeps;Index++){
                bool Last=Index==Substeps-1;
                this.AdvanceSubstep(Tick,Last?LastSubstepSeconds:SubstepSeconds,First:Index==0,Last:Last);
            }
        } finally { this.CommittedCommands.Clear(); }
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

    internal static void ValidateSubsteps(int Substeps){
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
        var HasSphereCcd=false;
        for(int BodyIndex=0;BodyIndex<this.Bodies.Count;BodyIndex++){
            Body Body=this.Bodies.Values[BodyIndex];
            HasSphereCcd|=!Body.Faulted&&Body.Collider.Shape==ColliderShape.Sphere
                &&Body.RigidBody is { MotionType:PhysicsMotionType.Dynamic,Ccd:PhysicsCcdMode.ContinuousDynamic };
            if(!Body.WakeRequested){ continue; }
            Body.WakeRequested=false;
            if(IsDynamic(Body)&&Body.IsSleeping){ Wake(Body,Tick,this.MutableEvents); }
        }
        this.SphereMotions.Clear();
        this.TerrainMotions.Clear();
        for(int BodyIndex=0;BodyIndex<this.Bodies.Count;BodyIndex++){
            Body Body=this.Bodies.Values[BodyIndex];
            if(!Body.Faulted&&Body.PrescribedTerrain is { } Motion){
                this.AdvancePrescribedTerrain(Body,Motion,Tick,DeltaSeconds,HasSphereCcd,Last);
            }else if(HasSphereCcd&&!Body.Faulted&&Body.IsSynchronizedTerrain&&Body.TerrainOwner==null){
                try{
                    this.RecordTerrainMotion(Body,Body.Position,Body.Rotation,default,LogicalScalar.One,
                        default,default,FramePose.Identity,Body.Velocity);
                }catch(OverflowException){this.FaultBody(Body,Tick,PhysicsFaultType.NumericOverflow);}
            }
            if(Body.Faulted||Body.RigidBody is not { MotionType:PhysicsMotionType.Dynamic } RigidBody){ continue; }
            bool TrackSphere=HasSphereCcd&&Body.Collider.Shape==ColliderShape.Sphere&&!Body.Collider.IsTrigger;
            if(Body.IsSleeping){
                if(TrackSphere){this.RecordSphereMotion(Body,Body.Position,Body.Rotation,Logical.Vector3.Zero,LogicalScalar.One);}
                if(HasSphereCcd&&Body.AttachedTerrain is { } SleepingCells){
                    try{this.RecordTerrainMotions(Body,SleepingCells,Body.Position,Body.Rotation,default,LogicalScalar.One,DeltaSeconds);}
                    catch(OverflowException){this.FaultBody(Body,Tick,PhysicsFaultType.NumericOverflow);}
                }
                continue;
            }
            Logical.Vector3 PreviousPosition=Body.Position;
            LogicalQuaternion PreviousRotation=Body.Rotation;
            PhysicsVelocity PreviousVelocity=Body.Velocity;
            try {
                Logical.Vector3 Acceleration=Gravity*RigidBody.GravityFactor;
                if(this.ActiveFrameDynamics is { } Frame){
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
                var Displacement=Body.Velocity.Linear*DeltaSeconds;
                Body.Position=this.IntegratePositionWithCcd(Body,PreviousPosition,Body.Position+Displacement,out var Stop);
                Body.Rotation=IntegrateRotation(Body.Rotation,Body.Velocity.Angular,DeltaSeconds);
                this.Broadphase.Upsert(Body.StableId,this.CalculateBounds(Body));
                if(TrackSphere){this.RecordSphereMotion(Body,PreviousPosition,PreviousRotation,Displacement,Stop);}
                if(HasSphereCcd&&Body.AttachedTerrain is { } Cells){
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
        if(HasSphereCcd){this.ResolveSphereSweeps(Tick,DeltaSeconds);}
        this.UpdateBoundTerrainPoses(Tick);
        var Measured=CSharpGameEngine.Execution.FrameRecorder.Enter("(接触を探す)");
        this.BuildContacts();
        CSharpGameEngine.Execution.FrameRecorder.Leave(Measured);
        Measured=CSharpGameEngine.Execution.FrameRecorder.Enter("(接触を解く)");
        this.SolveContacts(Tick,DeltaSeconds);
        CSharpGameEngine.Execution.FrameRecorder.Leave(Measured);
        if(CaptureReactions){
            foreach(var Contact in this.ContactCache.Values){AccumulateTerrainReactions(Contact);}
        }
        this.UpdateBoundTerrainPoses(Tick);
        this.PublishContactEvents(Tick);
        for(int BodyIndex=0;BodyIndex<this.Bodies.Count;BodyIndex++){
            Body Body=this.Bodies.Values[BodyIndex];
            if(Last&&!Body.Faulted&&Body.RigidBody is { MotionType:PhysicsMotionType.Dynamic }){ this.UpdateSleep(Body,Tick); }
            if(Body.TerrainOwner==null){this.Broadphase.Upsert(Body.StableId,this.CalculateBounds(Body));}
        }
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
            Cell.PrescribedTerrain=Last?null:Motion with {Frame=Frame};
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
        if(Cell.Faulted||Cell.Collider.IsTrigger||this.CreateShape(Cell).Asset is not { Kind:PhysicsShapeAssetKind.StaticTriangleMesh } Asset){return;}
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

    public PhysicsQueryResult Raycast(in PhysicsRay Ray,PhysicsLayerMask Layers,List<PhysicsRayHit> Results){
        ArgumentNullException.ThrowIfNull(Results);
        if(Ray.MaxDistance<LogicalScalar.Zero||Ray.Direction.LengthSquared.IsZero){
            return new PhysicsQueryResult(PhysicsQueryStatus.InvalidInput,0);
        }
        int Start=Results.Count;
        try {
            Logical.Vector3 End=Ray.Origin+Ray.Direction*Ray.MaxDistance;
            PhysicsAabb RayBounds=new(
                new Logical.Vector3(Min(Ray.Origin.R,End.R),Min(Ray.Origin.U,End.U),Min(Ray.Origin.F,End.F)),
                new Logical.Vector3(Max(Ray.Origin.R,End.R),Max(Ray.Origin.U,End.U),Max(Ray.Origin.F,End.F)));
            this.QueryCandidates.Clear();
            this.Broadphase.Query(RayBounds,this.QueryCandidates);
            foreach(ulong StableId in this.QueryCandidates){
                Body Body=this.Bodies[StableId];
                if(!Layers.Contains(Body.Collider.Layer)){ continue; }
                if(Body.Collider.Shape==ColliderShape.StaticTriangleMesh){
                    // 三角形メッシュは外接ボックスではなく、三角形そのものに当てる(坂や穴のある形でも正確)。
                    if(!Body.Faulted&&this.NarrowPhase.TryRaycastMesh(Ray,this.CreateShape(Body),out LogicalScalar MeshDistance,out Logical.Vector3 MeshNormal)){
                        Results.Add(new PhysicsRayHit(Body.Entity,StableId,MeshDistance,Ray.Origin+Ray.Direction*MeshDistance,MeshNormal));
                    }
                    continue;
                }
                if(TryRayAabb(Ray,CalculateBounds(Body),out LogicalScalar Distance,out Logical.Vector3 Normal)){
                    Results.Add(new PhysicsRayHit(Body.Entity,StableId,Distance,Ray.Origin+Ray.Direction*Distance,Normal));
                }
            }
            Results.Sort(Start,Results.Count-Start,PhysicsRayHitComparer.Instance);
            return new PhysicsQueryResult(PhysicsQueryStatus.Success,Results.Count-Start);
        }
        catch(OverflowException){
            Results.RemoveRange(Start,Results.Count-Start);
            return new PhysicsQueryResult(PhysicsQueryStatus.NumericOverflow,0);
        }
    }

    public PhysicsQueryResult Sweep(in Collider Shape,in Logical.Vector3 Origin,in Logical.Vector3 Direction,LogicalScalar Distance,PhysicsLayerMask Layers,List<PhysicsSweepHit> Results){
        ArgumentNullException.ThrowIfNull(Results);
        if(Distance<LogicalScalar.Zero||Direction.LengthSquared.IsZero||Shape.Shape==ColliderShape.StaticTriangleMesh){
            return new PhysicsQueryResult(PhysicsQueryStatus.InvalidInput,0);
        }
        int Start=Results.Count;
        Logical.Vector3 HalfExtents=ShapeHalfExtents(Shape);
        PhysicsRay Ray=new(Origin,Direction,Distance);
        this.SweepRayHits.Clear();
        PhysicsQueryResult RayResult=this.Raycast(Ray,Layers,this.SweepRayHits);
        if(RayResult.Status!=PhysicsQueryStatus.Success){ return new PhysicsQueryResult(RayResult.Status,0); }
        foreach(PhysicsRayHit Hit in this.SweepRayHits){
            LogicalScalar ExpandedDistance=Max(LogicalScalar.Zero,Hit.Distance-Max(HalfExtents.R,Max(HalfExtents.U,HalfExtents.F)));
            Results.Add(new PhysicsSweepHit(Hit.Entity,Hit.StableId,ExpandedDistance,Ray.Origin+Ray.Direction*ExpandedDistance,Hit.Normal));
        }
        return new PhysicsQueryResult(PhysicsQueryStatus.Success,Results.Count-Start);
    }

    /// <summary>
    /// <paramref name="Position"/> に配置した球またはカプセルが貫入している箇所をすべて返す。静的三角形メッシュでは、貫入した三角形ごとに1つ、他のボディではボディごとに1つの
    /// 接触点を返す。安定 ID、続いて形状要素で順序付ける。法線は問い合わせ形状からボディへ向ける。トリガーは対象外。
    /// </summary>
    public PhysicsQueryResult CollectContacts(in Collider Shape,in Logical.Vector3 Position,in LogicalQuaternion Rotation,PhysicsLayerMask Layers,List<PhysicsShapeContact> Results)=>
        this.CollectContacts(Shape,Position,Rotation,Layers,Results,null);

    internal PhysicsQueryResult CollectContacts(in Collider Shape,in Logical.Vector3 Position,in LogicalQuaternion Rotation,PhysicsLayerMask Layers,
        List<PhysicsShapeContact> Results,LogicalScalar? WalkableCos){
        ArgumentNullException.ThrowIfNull(Results);
        if(Shape.Shape is not (ColliderShape.Sphere or ColliderShape.Capsule)||Shape.Radius<=LogicalScalar.Zero||Shape.HalfHeight<LogicalScalar.Zero){
            return new PhysicsQueryResult(PhysicsQueryStatus.InvalidInput,0);
        }
        int Start=Results.Count;
        try {
            PhysicsCollisionShape Query=new(Shape,Position,Rotation,null);
            PhysicsAabb Bounds=this.NarrowPhase.CalculateBounds(Query);
            this.QueryCandidates.Clear();
            this.Broadphase.Query(Bounds,this.QueryCandidates);
            this.QueryCandidates.Sort();
            foreach(ulong StableId in this.QueryCandidates){
                Body Body=this.Bodies[StableId];
                if(Body.Faulted||!Layers.Contains(Body.Collider.Layer)||Body.Collider.IsTrigger){ continue; }
                PhysicsCollisionShape Target=this.CreateShape(Body);
                if(Body.Collider.Shape==ColliderShape.StaticTriangleMesh){
                    foreach(PhysicsContactCandidate Contact in this.GetMeshQueryContacts(Query,Target,WalkableCos)){
                        Results.Add(new PhysicsShapeContact(Body.Entity,StableId,Contact.Position,Contact.Normal,Contact.Penetration,
                            Contact.SurfaceNormal.LengthSquared.IsZero?-Contact.Normal:Contact.SurfaceNormal));
                    }
                }
                else if(this.NarrowPhase.TryCreateContact(Query,Target,out PhysicsContactCandidate Contact)){
                    Results.Add(new PhysicsShapeContact(Body.Entity,StableId,Contact.Position,Contact.Normal,Contact.Penetration,-Contact.Normal));
                }
            }
            return new PhysicsQueryResult(PhysicsQueryStatus.Success,Results.Count-Start);
        }
        catch(OverflowException){
            Results.RemoveRange(Start,Results.Count-Start);
            return new PhysicsQueryResult(PhysicsQueryStatus.NumericOverflow,0);
        }
    }

    private List<PhysicsContactCandidate> GetMeshQueryContacts(in PhysicsCollisionShape Query,in PhysicsCollisionShape Mesh,LogicalScalar? WalkableCos){
        this.ContactScratch.Clear();
        if(Mesh.Asset is not { Kind:PhysicsShapeAssetKind.StaticTriangleMesh } Asset){ return this.ContactScratch; }

        var Collider=Query.Collider;
        var Key=new MeshContactKey(Query.Position,Query.Rotation,Collider.Shape,Collider.Center,Collider.Radius,Collider.HalfHeight,
            WalkableCos,Asset,Mesh.Position,Mesh.Rotation);
        // 再利用は不変の三角形と完全一致する入力に限定する。候補ボディとそのフィルターは毎回ワールドから選ぶ。
        var Index=HashCode.Combine(Query.Position,Asset,Mesh.Position,WalkableCos)&(MeshContactCacheSlots-1);
        var Cache=this.MeshContactCache??=new MeshContactCacheEntry?[MeshContactCacheSlots];
        var Entry=Cache[Index];
        if(Entry is not null&&Entry.Key==Key){ return Entry.Contacts; }

        this.NarrowPhase.CollectMeshContacts(Query,Mesh,this.ContactScratch,true,WalkableCos);
        if(this.ContactScratch.Count>MaximumCachedMeshContacts){ return this.ContactScratch; }
        Entry??=Cache[Index]=new MeshContactCacheEntry();
        Entry.Contacts.Clear();
        Entry.Contacts.AddRange(this.ContactScratch);
        Entry.Key=Key;
        return Entry.Contacts;
    }

    internal bool HasOnlyHorizontalFloor(in Collider Capsule,in Logical.Vector3 Position,LogicalScalar Free,LogicalScalar Touching,
        LogicalScalar HighestPlane,LogicalScalar WalkableCos,PhysicsLayerMask Layers){
        try {
            var High=this.NarrowPhase.CalculateBounds(new(Capsule,Position with { U=Free },LogicalQuaternion.Identity,null));
            var Low=this.NarrowPhase.CalculateBounds(new(Capsule,Position with { U=Touching },LogicalQuaternion.Identity,null));
            var Swept=new PhysicsAabb(Low.Min,High.Max);
            this.QueryCandidates.Clear();
            this.Broadphase.Query(Swept,this.QueryCandidates);
            bool Found=false;
            foreach(var StableId in this.QueryCandidates){
                var Body=this.Bodies[StableId];
                if(Body.Faulted||Body.Collider.IsTrigger||!Layers.Contains(Body.Collider.Layer)){ continue; }
                if(!this.NarrowPhase.HasOnlyHorizontalSupport(this.CreateShape(Body),Swept,HighestPlane,WalkableCos)){ return false; }
                Found=true;
            }
            return Found;
        }
        catch(OverflowException){ return false; }
    }

    public PhysicsQueryResult Overlap(in PhysicsAabb Bounds,PhysicsLayerMask Layers,List<PhysicsOverlapHit> Results){
        ArgumentNullException.ThrowIfNull(Results);
        int Start=Results.Count;
        this.QueryCandidates.Clear();
        this.Broadphase.Query(Bounds,this.QueryCandidates);
        foreach(ulong StableId in this.QueryCandidates){
            Body Body=this.Bodies[StableId];
            if(Layers.Contains(Body.Collider.Layer)&&CalculateBounds(Body).Intersects(Bounds)){
                Results.Add(new PhysicsOverlapHit(Body.Entity,StableId));
            }
        }
        return new PhysicsQueryResult(PhysicsQueryStatus.Success,Results.Count-Start);
    }

    public bool TryGetBodyState(Entity Entity,out PhysicsBodyState State){
        if(!this.StableIdByEntity.TryGetValue(Entity,out ulong StableId)||!this.Bodies.TryGetValue(StableId,out Body? Body)){
            State=default;
            return false;
        }
        State=CaptureBodyState(Body);
        return true;
    }

    internal bool TryGetReactionReceiver(Entity Entity,out PhysicsBodyState State){
        State=default;
        if(!this.StableIdByEntity.TryGetValue(Entity,out ulong Id)||!this.Bodies.TryGetValue(Id,out var Body)
            ||Body.Faulted||!IsDynamic(Body)||!CanAccumulateAngularImpulse(Body.Collider.Shape)){return false;}
        State=CaptureBodyState(Body);
        return true;
    }

    internal bool TryCaptureTerrainReaction(Entity Entity,Logical.Vector3 Origin){
        if(!this.StableIdByEntity.TryGetValue(Entity,out ulong Id)||!this.Bodies.TryGetValue(Id,out var Cell)
            ||Cell.Faulted||Cell.TerrainOwner!=null||Cell.Collider.Shape!=ColliderShape.StaticTriangleMesh
            ||Cell.RigidBody is not {MotionType:PhysicsMotionType.Kinematic}){return false;}
        if(!Cell.TerrainReactionOrigin.HasValue){this.TerrainReactionCaptureCount++;}
        Cell.TerrainReactionOrigin=Origin;
        Cell.TerrainReaction=default;
        return true;
    }

    internal TerrainReactionImpulse EndTerrainReactionCapture(Entity Entity){
        if(!this.StableIdByEntity.TryGetValue(Entity,out ulong Id)||!this.Bodies.TryGetValue(Id,out var Cell)){return default;}
        if(!Cell.TerrainReactionOrigin.HasValue){return default;}
        this.TerrainReactionCaptureCount--;
        var Result=Cell.TerrainReaction;
        Cell.TerrainReactionOrigin=null;
        Cell.TerrainReaction=default;
        return Result;
    }

    internal LogicalScalar ApplyTerrainReaction(Entity Entity,ulong Tick,in TerrainReactionImpulse Reaction){
        var Body=this.Bodies[this.StableIdByEntity[Entity]];
        var Mass=Body.RigidBody!.Value.Mass;
        if(Reaction==default){return Mass;}
        var Linear=Body.DeferredLinearImpulse;
        var Angular=Body.DeferredAngularImpulse;
        var Velocity=Body.Velocity;
        Velocity.Linear+=ResolveLinearImpulseKeepingRemainder(Reaction.Linear,Mass,ref Linear);
        Velocity.Angular+=ResolveAngularImpulse(Body,Reaction.Angular,ApplyInverseInertia(Body,Reaction.Angular),ref Angular);
        Body.Velocity=Velocity;
        Body.DeferredLinearImpulse=Linear;
        Body.DeferredAngularImpulse=Angular;
        if(Body.IsSleeping){Wake(Body,Tick,this.MutableEvents);this.MutableEvents.Sort(static(Left,Right)=>PhysicsEvent.Compare(Left,Right));}
        return Mass;
    }

    /// <summary>ボディの表面材質（ADR-0078/M0109）。車両のタイヤは、レイが当たった面の摩擦を読み取る。UE ではヒットした面の物理マテリアルを読む。</summary>
    public bool TryGetMaterial(Entity Entity,out PhysicsMaterial Material){
        if(!this.StableIdByEntity.TryGetValue(Entity,out ulong StableId)||!this.Bodies.TryGetValue(StableId,out Body? Body)){
            Material=default;
            return false;
        }
        Material=Body.Collider.Material;
        return true;
    }

    public int CollectDebugBodies(List<PhysicsDebugBody> Results,int MaximumCount=8192){
        ArgumentNullException.ThrowIfNull(Results);
        if(MaximumCount<0){ throw new ArgumentOutOfRangeException(nameof(MaximumCount)); }
        int Start=Results.Count;
        foreach(KeyValuePair<ulong,Body> Pair in this.Bodies){
            if(Results.Count-Start>=MaximumCount){ break; }
            Body Body=Pair.Value;
            Results.Add(new PhysicsDebugBody(Body.Entity.Id,Body.StableId,CalculateBounds(Body),Body.Position,Body.Velocity.Linear,Body.IsSleeping,Body.RigidBody?.MotionType));
        }
        return Results.Count-Start;
    }

    public int CollectContactManifolds(List<PhysicsContactManifold> Results,int MaximumCount=int.MaxValue){
        ArgumentNullException.ThrowIfNull(Results);
        if(MaximumCount<0){ throw new ArgumentOutOfRangeException(nameof(MaximumCount)); }
        int Start=Results.Count;
        foreach(KeyValuePair<(ulong First,ulong Second),CachedContact> Pair in this.ContactCache){
            if(Results.Count-Start>=MaximumCount){ break; }
            CachedContact Contact=Pair.Value;
            if(!Contact.Active||Contact.IsTrigger){ continue; }
            List<PhysicsContactPoint> Points=new(Contact.PointCount);
            for(int Index=0;Index<Contact.PointCount;Index++){
                CachedPoint Point=Contact.Points[Index];
                Points.Add(new PhysicsContactPoint(Point.Position,Point.Normal,Point.Penetration,Point.NormalImpulse));
            }
            Results.Add(new PhysicsContactManifold(
                BuildPairId(Pair.Key.First,Pair.Key.Second),Contact.First.Entity,Contact.Second.Entity,Points){
                    SphereArithmetic=Contact.SphereArithmetic,
                });
        }
        return Results.Count-Start;
    }

    internal int CollectBroadphaseDebugNodes(List<PhysicsDebugTreeNode>Results,int MaximumCount)=>
        this.Broadphase.CollectDebugNodes(Results,MaximumCount);

    internal int CollectBodyStates(List<PhysicsBodyState> Results){
        int Start=Results.Count;
        foreach(KeyValuePair<ulong,Body> Pair in this.Bodies){
            Body Body=Pair.Value;
            Results.Add(CaptureBodyState(Body));
        }
        return Results.Count-Start;
    }

    private static PhysicsBodyState CaptureBodyState(Body Body)=>new(
        Body.Entity,Body.StableId,Body.RigidBody?.MotionType,Body.Position,Body.Rotation,Body.Velocity,Body.IsSleeping,Body.SleepTicks) {
        DeferredLinearImpulse=Body.DeferredLinearImpulse,
        DeferredAngularImpulse=Body.DeferredAngularImpulse,
    };

    internal void CollectBodyContinuations(List<(Entity Entity,PhysicsBodyContinuation State)> Results){
        foreach(var Body in this.Bodies.Values){
            if(!IsDynamic(Body)){continue;}
            var State=new PhysicsBodyContinuation(new(Body.DeferredLinearImpulse,Body.DeferredAngularImpulse),
                Body.SleepTicks,Body.IsSleeping,Body.WakeRequested);
            if(State!=default){Results.Add((Body.Entity,State));}
        }
    }

    internal bool CanRestoreBodyContinuation(Entity Entity,in PhysicsBodyContinuation State)=>
        this.StableIdByEntity.TryGetValue(Entity,out var Id)&&this.Bodies.TryGetValue(Id,out var Body)&&IsDynamic(Body)
        &&(State.Impulse.Angular==default||CanAccumulateAngularImpulse(Body.Collider.Shape));

    internal void RestoreBodyContinuation(Entity Entity,in PhysicsBodyContinuation State){
        var Body=this.Bodies[this.StableIdByEntity[Entity]];
        Body.DeferredLinearImpulse=State.Impulse.Linear;
        Body.DeferredAngularImpulse=State.Impulse.Angular;
        Body.SleepTicks=State.SleepTicks;
        Body.IsSleeping=State.IsSleeping;
        Body.WakeRequested=State.WakeRequested;
    }

    internal bool TryApplyCacheFrame(in PhysicsCacheFrame Frame,out string Error){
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
            try { _=this.NarrowPhase.CalculateBounds(this.CreateShape(Body,State.Position,State.Rotation)); }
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

    public ulong ComputeStateHash(){
        const ulong Offset=14695981039346656037UL;
        const ulong Prime=1099511628211UL;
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
            if(Body.TerrainOwner is { } Owner){
                Hash=((Hash^0x7eUL)*Prime^Owner.StableId)*Prime;
            }
            Hash=(Hash^(Body.IsSleeping?1UL:0UL))*Prime;
        }
        return Hash;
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

    private void ApplyCommands(ulong Tick,LogicalScalar DeltaSeconds,bool First){
        foreach(SimulationCommand Envelope in this.CommittedCommands){
            PhysicsCommand Command=Envelope.Payload;
            if(!First&&Command.Type is not (PhysicsCommandType.Force or PhysicsCommandType.ForceAtPoint or PhysicsCommandType.Torque)){ continue; }
            if(!this.StableIdByEntity.TryGetValue(Command.Entity,out ulong StableId)||!this.Bodies.TryGetValue(StableId,out Body? Body)){ continue; }
            if(!First&&Body.Faulted){ continue; }
            Logical.Vector3 PreviousPosition=Body.Position;
            LogicalQuaternion PreviousRotation=Body.Rotation;
            PhysicsVelocity PreviousVelocity=Body.Velocity;
            try {
                switch(Command.Type){
                    case PhysicsCommandType.Force when Body.RigidBody is { MotionType:PhysicsMotionType.Dynamic } RigidBody:
                        Body.Velocity.Linear+=Command.Vector/RigidBody.Mass*DeltaSeconds;
                        Wake(Body,Tick,this.MutableEvents);
                        break;
                    case PhysicsCommandType.Impulse when Body.RigidBody is { MotionType:PhysicsMotionType.Dynamic } RigidBody:
                        var Deferred=Body.DeferredLinearImpulse;
                        Body.Velocity.Linear+=ResolveLinearImpulse(Command.Vector,Command.Vector/RigidBody.Mass,RigidBody.Mass,ref Deferred);
                        Body.DeferredLinearImpulse=Deferred;
                        Wake(Body,Tick,this.MutableEvents);
                        break;
                    case PhysicsCommandType.ForceAtPoint when Body.RigidBody is { MotionType:PhysicsMotionType.Dynamic } RigidBody:
                        // ADR-0078/M0109：この力は Force と同様に重心を移動させ、重心まわりのモーメントでボディを回転させる。
                        Body.Velocity.Linear+=Command.Vector/RigidBody.Mass*DeltaSeconds;
                        ApplyTorque(Body,Logical.Vector3.Cross(Command.Point-Body.Position,Command.Vector),DeltaSeconds);
                        Wake(Body,Tick,this.MutableEvents);
                        break;
                    case PhysicsCommandType.Torque when Body.RigidBody is { MotionType:PhysicsMotionType.Dynamic }:
                        ApplyTorque(Body,Command.Vector,DeltaSeconds);
                        Wake(Body,Tick,this.MutableEvents);
                        break;
                    case PhysicsCommandType.SetVelocity when Body.RigidBody is { MotionType:PhysicsMotionType.Dynamic }:
                        Body.Velocity=new PhysicsVelocity { Linear=Command.Vector,Angular=Command.Point };
                        Body.DeferredLinearImpulse=default;
                        Body.DeferredAngularImpulse=default;
                        Wake(Body,Tick,this.MutableEvents);
                        break;
                    case PhysicsCommandType.Sleep when Body.RigidBody is { MotionType:PhysicsMotionType.Dynamic }:
                        if(!Body.IsSleeping){
                            // このティックのスリープ更新では直前のティックも数え、自然に静止したボディと同様に Sleep イベントを報告する。
                            Body.IsSleeping=true;
                            Body.SleepTicks=59;
                            Body.Velocity=PhysicsVelocity.Zero;
                            Body.DeferredLinearImpulse=default;
                            Body.DeferredAngularImpulse=default;
                        }
                        break;
                    case PhysicsCommandType.Teleport when Body.RigidBody is { MotionType:PhysicsMotionType.Dynamic }:
                    case PhysicsCommandType.KinematicTarget when Body.TerrainOwner==null&&
                        Body.RigidBody is { MotionType:PhysicsMotionType.Kinematic }:
                        if(Command.Rotation.TryNormalize(out LogicalQuaternion Rotation)){
                            Body.PrescribedTerrain=null;
                            Body.Position=Command.Vector;
                            Body.Rotation=Rotation;
                            Wake(Body,Tick,this.MutableEvents);
                            this.Broadphase.Upsert(Body.StableId,this.CalculateBounds(Body));
                        }
                        else {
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

    private Logical.Vector3 IntegratePositionWithCcd(Body Body,Logical.Vector3 Previous,Logical.Vector3 Predicted,out LogicalScalar Stop,
        bool ContinueSphereSweep=false){
        Stop=LogicalScalar.One;
        if(Predicted==Previous||!ContinueSphereSweep&&Body.RigidBody is not { Ccd:PhysicsCcdMode.ContinuousStatic or PhysicsCcdMode.ContinuousDynamic }){return Predicted;}
        Logical.Vector3 Displacement=Predicted-Previous;
        if(!Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(
            new(Displacement.R,Displacement.U,Displacement.F),out var Distance,out var Unit)){throw new OverflowException();}
        if(Distance.IsZero){return Predicted;}
        Logical.Vector3 Direction=new(Unit.R,Unit.U,Unit.F);
        PhysicsAabb StartBounds=this.CalculateBounds(Body,Previous);
        PhysicsAabb EndBounds=this.CalculateBounds(Body,Predicted);
        PhysicsAabb Swept=Combine(StartBounds,EndBounds);
        var IsSphere=Body.Collider.Shape==ColliderShape.Sphere;
        if(IsSphere){Swept=Swept.ExpandClamped(PhysicsNarrowPhase.TriangleHalfThickness);}
        Logical.Vector3 StartCenter=IsSphere
            &&PhysicsNarrowPhase.TryColliderCenter(this.CreateShape(Body,Previous),out var SphereCenter)
                ?SphereCenter:StartBounds.Min+(StartBounds.Max-StartBounds.Min)/2;
        Logical.Vector3 HalfExtents=(StartBounds.Max-StartBounds.Min)/LogicalScalar.FromInt64(2);
        PhysicsRay Ray=new(StartCenter,Direction,Distance);
        this.QueryCandidates.Clear();
        this.Broadphase.Query(Swept,this.QueryCandidates);
        bool Found=false;
        LogicalScalar Earliest=Distance;
        Logical.Vector3 HitNormal=default;
        Body? HitBody=null;
        bool HitSpherePair=false;
        Logical.Vector3? HitSurfacePoint=null;
        foreach(ulong StableId in this.QueryCandidates){
            if(StableId==Body.StableId){ continue; }
            Body Other=this.Bodies[StableId];
            if(Other.RigidBody is not null||Other.Faulted||!CanCollide(Body,Other)){ continue; }
            var SpherePair=IsSphere&&Other.Collider.Shape==ColliderShape.Sphere;
            LogicalScalar HitDistance;
            Logical.Vector3 RayNormal;
            Logical.Vector3? SurfacePoint=null;
            if(SpherePair){
                if(!PhysicsNarrowPhase.TrySweepSphere(Ray,Displacement,Body.Collider.Radius,this.CreateShape(Other),out HitDistance,out RayNormal,out var Tangent)
                    ||Tangent){continue;}
            }else if(IsSphere&&Other.Collider.Shape==ColliderShape.StaticTriangleMesh){
                var Inverse=Other.Rotation.Conjugate();
                if(Other.Asset is not { } Mesh
                    ||!LogicalScalar.TryAdd(Body.Collider.Radius,PhysicsNarrowPhase.TriangleHalfThickness,out var Radius)
                    ||!Inverse.TryRotate(StartCenter-Other.Position,out var Local)
                    ||!Inverse.TryRotate(Displacement,out var LocalSweep)
                    ||!this.NarrowPhase.TrySweepLinearTerrain(Mesh,Local,LocalSweep,Radius,out var Fraction,out var LocalPoint,out var LocalNormal)
                    ||!Other.Rotation.TryRotate(LocalPoint,out var PointOnMesh)
                    ||!Other.Rotation.TryRotate(LocalNormal,out RayNormal)){continue;}
                HitDistance=Distance*Fraction;
                SurfacePoint=Other.Position+PointOnMesh;
            }else{
                PhysicsAabb Bounds=this.CalculateBounds(Other);
                PhysicsAabb Expanded=new(Bounds.Min-HalfExtents,Bounds.Max+HalfExtents);
                if(!TryRayAabb(Ray,Expanded,out HitDistance,out RayNormal)){continue;}
            }
            if(!Found||HitDistance<Earliest||HitDistance==Earliest&&StableId<HitBody!.StableId){
                Found=true;
                Earliest=HitDistance;
                HitNormal=RayNormal;
                HitBody=Other;
                HitSpherePair=SpherePair;
                HitSurfacePoint=SurfacePoint;
            }
        }
        if(!Found||HitBody is null){ return Predicted; }
        var Skin=HitSpherePair?Min(ContactSlop,Min(Body.Collider.Radius,HitBody.Collider.Radius)/16):ContactSlop;
        LogicalScalar Travel=Max(LogicalScalar.Zero,Earliest-Skin);
        Stop=Travel/Distance;
        Logical.Vector3 Result=Previous+Direction*Travel;
        Body First=Body.StableId<HitBody.StableId?Body:HitBody;
        Body Second=ReferenceEquals(First,Body)?HitBody:Body;
        Logical.Vector3 Normal=ReferenceEquals(First,Body)?-HitNormal:HitNormal;
        var Point=HitSurfacePoint??(StartCenter+Direction*Earliest);
        if(HitSpherePair){Point-=HitNormal*Body.Collider.Radius;}
        PhysicsContactCandidate Contact=new(Point,Normal,Skin,uint.MaxValue);
        this.CcdContacts.Add(new CcdContact(First.StableId,Second.StableId,Contact,Body.StableId));
        return Result;
    }

    private void RecordSphereMotion(Body Body,Logical.Vector3 Start,LogicalQuaternion Rotation,
        Logical.Vector3 Displacement,LogicalScalar Stop){
        if(!PhysicsNarrowPhase.TryColliderCenter(this.CreateShape(Body,Start,Rotation),out var Center)){return;}
        this.SphereMotions.Add(CreateSphereMotion(Body,Start,Center,Displacement,LogicalScalar.Zero,Stop,
            Body.RigidBody?.Ccd==PhysicsCcdMode.ContinuousDynamic));
    }

    private static SphereMotion CreateSphereMotion(Body Body,Logical.Vector3 Start,Logical.Vector3 Center,
        Logical.Vector3 Displacement,LogicalScalar StartTime,LogicalScalar Stop,bool CanSweep){
        var Radius=Body.Collider.Radius;
        var Extents=new Logical.Vector3(Radius,Radius,Radius);
        var End=Center+Displacement*(Stop-StartTime);
        var Swept=Combine(PhysicsAabb.FromCenterHalfExtents(Center,Extents),PhysicsAabb.FromCenterHalfExtents(End,Extents));
        return new(Body,Start,Center,Displacement,StartTime,Stop,Swept,CanSweep);
    }

    private void FindSpherePairs(){
        this.SpherePairs.Clear();
        this.SphereMotions.Sort(static(Left,Right)=>{
            int Order=Left.Bounds.Min.R.CompareTo(Right.Bounds.Min.R);
            return Order!=0?Order:Left.Body.StableId.CompareTo(Right.Body.StableId);
        });
        for(int I=0;I<this.SphereMotions.Count;I++){
            var Left=this.SphereMotions[I];
            for(int J=I+1;J<this.SphereMotions.Count;J++){
                var Right=this.SphereMotions[J];
                if(Right.Bounds.Min.R>Left.Bounds.Max.R){break;}
                if(!Left.CanSweep&&!Right.CanSweep||!Left.Bounds.Intersects(Right.Bounds)||!CanCollide(Left.Body,Right.Body)){continue;}
                var LeftId=Left.Body.StableId;
                var RightId=Right.Body.StableId;
                var Key=(Math.Min(LeftId,RightId),Math.Max(LeftId,RightId));
                if(this.SolvedSpherePairs.Contains(Key)){continue;}
                this.SpherePairs.Add(LeftId<RightId?(I,J):(J,I));
            }
        }

    }

    private void ResolveSphereSweeps(ulong Tick,LogicalScalar DeltaSeconds){
        this.SolvedSpherePairs.Clear();
        this.FindSpherePairs();
        var CurrentTime=LogicalScalar.Zero;
        while(this.SpherePairs.Count>0||this.TerrainMotions.Count>0){
            int Selected=-1;
            var Earliest=LogicalScalar.One;
            var Normal=Logical.Vector3.Zero;
            var BestKey=(ulong.MaxValue,ulong.MaxValue);
            for(int Index=0;Index<this.SpherePairs.Count;Index++){
                var (FirstIndex,SecondIndex)=this.SpherePairs[Index];
                var First=this.SphereMotions[FirstIndex];
                var Second=this.SphereMotions[SecondIndex];
                if(!TrySweepSphereMotions(First,Second,CurrentTime,out var Time,out var HitNormal)){continue;}
                var Key=(First.Body.StableId,Second.Body.StableId);
                if(Time>Earliest||Time==Earliest&&PairKeyComparer.Instance.Compare(Key,BestKey)>=0){continue;}
                Selected=Index;
                Earliest=Time;
                Normal=HitNormal;
                BestKey=Key;
            }

            int TerrainSphere=-1;
            TerrainMotion HitTerrain=default;
            Logical.Vector3 TerrainPoint=default;
            for(int Index=0;Index<this.SphereMotions.Count;Index++){
                var Sphere=this.SphereMotions[Index];
                if(!Sphere.CanSweep||Sphere.Body.Faulted){continue;}
                foreach(var Terrain in this.TerrainMotions){
                    var Cell=Terrain.Cell;
                    if(Cell.Faulted||Cell.TerrainOwner?.Faulted==true||!CanCollide(Sphere.Body,Cell)||!Sphere.Bounds.Intersects(Terrain.Bounds)){continue;}
                    var Key=(Math.Min(Sphere.Body.StableId,Cell.StableId),Math.Max(Sphere.Body.StableId,Cell.StableId));
                    if(this.SolvedSpherePairs.Contains(Key)
                        ||!this.TrySweepTerrain(Sphere,Terrain,CurrentTime,DeltaSeconds,out var Time,out var HitPoint,out var Outward)
                        ||Time>Earliest||Time==Earliest&&PairKeyComparer.Instance.Compare(Key,BestKey)>=0){continue;}
                    TerrainSphere=Index;
                    HitTerrain=Terrain;
                    TerrainPoint=HitPoint;
                    Earliest=Time;
                    Normal=Key.Item1==Cell.StableId?Outward:-Outward;
                    BestKey=Key;
                }
            }
            if(TerrainSphere>=0){
                this.ResolveTerrainImpact(TerrainSphere,HitTerrain,BestKey,TerrainPoint,Normal,Earliest,Tick,DeltaSeconds);
                this.FindSpherePairs();
                CurrentTime=Earliest;
                continue;
            }
            if(Selected<0){break;}

            var (HitFirst,HitSecond)=this.SpherePairs[Selected];
            var A=this.SphereMotions[HitFirst];
            var B=this.SphereMotions[HitSecond];
            var Point=A.CenterAt(Earliest)+Normal*A.Body.Collider.Radius;
            this.ClipSphereMotion(HitFirst,Earliest);
            this.ClipSphereMotion(HitSecond,Earliest);
            this.SolvedSpherePairs.Add(BestKey);
            var Candidate=new PhysicsContactCandidate(Point,Normal,ContactSlop,uint.MaxValue);
            // 先行する静的接触の力積はティック末尾に処理する。その軌道を先に反発させない。
            if((A.Stop==LogicalScalar.One||Earliest<A.Stop)&&(B.Stop==LogicalScalar.One||Earliest<B.Stop)){
                var Applied=SolveCcdImpact(A.Body,B.Body,Point,Normal,Tick,this.MutableEvents,DeltaSeconds);
                this.CcdContacts.Add(new(A.Body.StableId,B.Body.StableId,Candidate,AppliedImpulse:Applied));
                this.ContinueSphereMotion(HitFirst,Earliest,DeltaSeconds);
                this.ContinueSphereMotion(HitSecond,Earliest,DeltaSeconds);
                // 反発後に初期の掃引範囲から外れた軌道も、新しい候補を作る。
                this.FindSpherePairs();
            }else{
                this.CcdContacts.Add(new(A.Body.StableId,B.Body.StableId,Candidate));
                this.SpherePairs.RemoveAt(Selected);
            }
            CurrentTime=Earliest;
        }
        this.SpherePairs.Clear();
        this.SphereMotions.Clear();
        this.TerrainMotions.Clear();
    }

    private bool TrySweepTerrain(in SphereMotion Sphere,in TerrainMotion Terrain,LogicalScalar Start,LogicalScalar DeltaSeconds,
        out LogicalScalar Time,out Logical.Vector3 Point,out Logical.Vector3 Outward){
        Time=default;
        Point=Outward=default;
        var Mesh=this.CreateShape(Terrain.Cell).Asset!;
        var Radius=Sphere.Body.Collider.Radius+PhysicsNarrowPhase.TriangleHalfThickness;
        while(Start<LogicalScalar.One){
            var End=LogicalScalar.One;
            if(Sphere.Stop>Start){End=Min(End,Sphere.Stop);}
            if(Terrain.Stop>Start){End=Min(End,Terrain.Stop);}
            var Interval=End-Start;
            var Relative=Sphere.OffsetAt(End)-Sphere.OffsetAt(Start)-(Terrain.PositionAt(End)-Terrain.PositionAt(Start));
            if(Terrain.Spin==Logical.Vector3.Zero){
                var FramePosition=Terrain.PositionAt(Start);
                if(TryTerrainPose(Terrain.Rotation,Terrain.Offset,out var Origin,out var Rotation)
                    &&Rotation.Conjugate().TryRotate(Sphere.CenterAt(Start)-FramePosition-Origin,out var Local)
                    &&Rotation.Conjugate().TryRotate(Relative,out var Sweep)
                    &&this.NarrowPhase.TrySweepLinearTerrain(Mesh,Local,Sweep,Radius,out var Fraction,out var LocalPoint,out var LocalNormal)
                    &&Rotation.TryRotate(LocalPoint,out var Surface)&&Rotation.TryRotate(LocalNormal,out var WorldNormal)){
                    Time=Start+Interval*Fraction;
                    Point=Terrain.PositionAt(Time)+Origin+Surface;
                    Outward=WorldNormal;
                    return true;
                }
                Start=End;
                continue;
            }
            var Travel=Length(Relative)+Terrain.Turn*Interval;
            if(Travel.IsZero){Start=End;continue;}
            var At=Start;
            List<int>? Triangles=null;
            // 相対移動距離と、回転で頂点が動ける最大距離から安全な前進幅を求める。
            for(int Iteration=0;Iteration<128;Iteration++){
                var OwnerRotation=Terrain.RotationAt(At,DeltaSeconds);
                if(!TryTerrainPose(OwnerRotation,Terrain.Offset,out var Origin,out var Rotation)
                    ||!Rotation.Conjugate().TryRotate(Sphere.CenterAt(At)-Terrain.PositionAt(At)-Origin,out var Local)){break;}
                Triangles??=this.NarrowPhase.FindTerrainSweepTriangles(Mesh,Local,Travel+Radius+ContactSlop);
                if(!PhysicsNarrowPhase.TryTerrainDistance(Mesh,Triangles,Local,out var Distance,out var Nearest,out var Normal)){break;}
                var Gap=Distance-Radius;
                if(Gap<=ContactSlop){
                    if(!Rotation.TryRotate(Normal,out var WorldNormal)||!Rotation.TryRotate(Nearest,out var WorldNearest)){break;}
                    var OwnerPosition=Terrain.PositionAt(At);
                    var Lever=Origin+WorldNearest;
                    // すでに支持されている球や離れる球は通常の接触処理に任せる。
                    var Approach=Relative-Logical.Vector3.Cross(Terrain.Spin*(DeltaSeconds*Interval),Lever);
                    if(At==Start&&Logical.Vector3.Dot(Approach,WorldNormal)>=LogicalScalar.Zero){break;}
                    Time=At;
                    Outward=WorldNormal;
                    Point=OwnerPosition+Lever;
                    return true;
                }
                if(At==End||Gap-ContactSlop>Travel){break;}
                // 半分の幅を使い、固定小数点の丸めで衝突の手前を飛び越えないようにする。
                var Step=(Min(Gap,Travel)/Travel)*Interval/2;
                if(Step.IsZero){break;}
                At+=Min(Step,End-At);
            }
            Start=End;
        }
        return false;
    }

    private void ResolveTerrainImpact(int Index,in TerrainMotion Terrain,(ulong,ulong) Key,
        Logical.Vector3 Point,Logical.Vector3 Normal,LogicalScalar Time,ulong Tick,LogicalScalar DeltaSeconds){
        this.ClipSphereMotion(Index,Time);
        var Owner=Terrain.Cell.TerrainOwner??Terrain.Cell;
        var EndPosition=Owner.Position;
        var EndRotation=Owner.Rotation;
        var EndVelocity=Owner.Velocity;
        Owner.Position=Terrain.PositionAt(Time);
        Owner.Rotation=Terrain.RotationAt(Time,DeltaSeconds);
        if(Terrain.PrescribedVelocity is { } Velocity){Owner.Velocity=Velocity;}
        LogicalScalar Applied;
        try{
            Applied=SolveCcdImpact(this.Bodies[Key.Item1],this.Bodies[Key.Item2],Point,Normal,Tick,this.MutableEvents,DeltaSeconds);
        }finally{
            Owner.Position=EndPosition;
            Owner.Rotation=EndRotation;
            if(Terrain.PrescribedVelocity.HasValue){Owner.Velocity=EndVelocity;}
        }
        this.SolvedSpherePairs.Add(Key);
        this.CcdContacts.Add(new(Key.Item1,Key.Item2,new(Point,Normal,ContactSlop,uint.MaxValue),AppliedImpulse:Applied));
        this.ContinueSphereMotion(Index,Time,DeltaSeconds);
    }

    private static bool TrySweepSphereMotions(in SphereMotion First,in SphereMotion Second,LogicalScalar Start,
        out LogicalScalar Time,out Logical.Vector3 Normal){
        // 静的接触などで一方が先に止まると、そこから先は相対速度が変わる。
        while(Start<LogicalScalar.One){
            var End=LogicalScalar.One;
            if(First.Stop>Start){End=Min(End,First.Stop);}
            if(Second.Stop>Start){End=Min(End,Second.Stop);}
            var FirstCenter=First.CenterAt(Start);
            var SecondCenter=Second.CenterAt(Start);
            var FirstDelta=First.OffsetAt(End)-First.OffsetAt(Start);
            var SecondDelta=Second.OffsetAt(End)-Second.OffsetAt(Start);
            var Relative=FirstDelta-SecondDelta;
            if(Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(new(Relative.R,Relative.U,Relative.F),out var Length,out var Direction)
                &&!Length.IsZero&&PhysicsNarrowPhase.TrySweepSphere(new(FirstCenter,new(Direction.R,Direction.U,Direction.F),Length),
                    Relative,First.Body.Collider.Radius,SecondCenter,Second.Body.Collider.Radius,out var Entry,out var Outward,out var Tangent)
                &&!Tangent){
                Time=Start+(End-Start)*(Entry/Length);
                Normal=-Outward;
                return true;
            }
            Start=End;
        }
        Time=default;
        Normal=default;
        return false;
    }

    private void ClipSphereMotion(int Index,LogicalScalar Time){
        var Motion=this.SphereMotions[Index];
        if(Time>=Motion.Stop){return;}
        Motion.Body.Position=Motion.Start+Motion.OffsetAt(Time);
        this.Broadphase.Upsert(Motion.Body.StableId,this.CalculateBounds(Motion.Body));
        this.SphereMotions[Index]=Motion with {Stop=Time};
        this.CcdContacts.RemoveAll(Contact=>Contact.StaticSweepMover==Motion.Body.StableId);
    }

    private static LogicalScalar SolveCcdImpact(Body First,Body Second,Logical.Vector3 Point,Logical.Vector3 Normal,
        ulong Tick,List<PhysicsEvent> Events,LogicalScalar DeltaSeconds){
        var Contact=new CachedContact(First,Second) {
            PointCount=1,KeepLinearRemainder=First.Collider.Shape==ColliderShape.Sphere&&Second.Collider.Shape==ColliderShape.Sphere,
        };
        if(Contact.FirstResponse.IsSleeping){Wake(Contact.FirstResponse,Tick,Events);}
        if(Contact.SecondResponse.IsSleeping){Wake(Contact.SecondResponse,Tick,Events);}
        Contact.Points[0]=new CachedPoint {Position=Point,Normal=Normal,Penetration=ContactSlop};
        PrepareBounce(Contact,0,DeltaSeconds);
        for(int Iteration=0;Iteration<8;Iteration++){SolveVelocity(Contact,0,DeltaSeconds);}
        AccumulateTerrainReactions(Contact);
        return Contact.Points[0].NormalImpulse;
    }

    private static void AccumulateTerrainReactions(CachedContact Contact){
        if(Contact.FirstReaction!=default){Contact.First.TerrainReaction=Contact.First.TerrainReaction.Add(Contact.FirstReaction);}
        if(Contact.SecondReaction!=default){Contact.Second.TerrainReaction=Contact.Second.TerrainReaction.Add(Contact.SecondReaction);}
    }

    private void ContinueSphereMotion(int Index,LogicalScalar Time,LogicalScalar DeltaSeconds){
        var Motion=this.SphereMotions[Index];
        var Body=Motion.Body;
        var Start=Body.Position;
        var Center=Motion.CenterAt(Time);
        var Remaining=LogicalScalar.One-Time;
        var Delta=Body.Velocity.Linear*DeltaSeconds;
        Body.Position=this.IntegratePositionWithCcd(Body,Start,Start+Delta*Remaining,out var Limit,ContinueSphereSweep:true);
        this.Broadphase.Upsert(Body.StableId,this.CalculateBounds(Body));
        this.SphereMotions[Index]=CreateSphereMotion(Body,Start,Center,Delta,Time,Time+Remaining*Limit,CanSweep:true);
    }

    /// <summary>
    /// このティックのボディ対の接触パッチを保存する（M0124：面の向きごとに1つ、最も深いものが先）。形状要素と法線（約18度以内）が前ティックのパッチと一致するパッチは、そのパッチのウォームスタート済み
    /// 力積を要素ごとに引き継ぐ。一致しない場合はゼロから始める。同じボディ対に同一ティック中2つ目の接触（CCD の接触に続いて狭域判定の接触が発生する場合など）があるときは、より深い場合に限って先の接触を
    /// 置き換える。
    /// </summary>
    private void AddContact(Body First,Body Second,List<PhysicsContactCandidate>Candidates){
        this.TryGetContact((First.StableId,Second.StableId),out CachedContact? Known);
        this.AddContact(First,Second,Known,CollectionsMarshal.AsSpan(Candidates));
    }

    /// <param name="Known">この組の、前からある接触。なければ null。</param>
    private void AddContact(Body First,Body Second,CachedContact? Known,ReadOnlySpan<PhysicsContactCandidate>Candidates){
        var Contact=Known;
        if(Contact is null){
            Contact=new CachedContact(First,Second);
            this.ContactCache.Add((First.StableId,Second.StableId),Contact);
        }
        var Deepest=LogicalScalar.Zero;
        foreach(var Candidate in Candidates){ if(Candidate.Penetration>Deepest){ Deepest=Candidate.Penetration; } }
        if(Contact.Active&&Contact.MaximumPenetration>=Deepest){ return; }
        Array.Copy(Contact.Points,Contact.Previous,Contact.Points.Length);
        var PreviousPatches=Contact.Patches;
        Span<bool>Taken=stackalloc bool[PhysicsNarrowPhase.MaximumContactPatches];
        Span<int>PreviousStart=stackalloc int[PhysicsNarrowPhase.MaximumContactPatches];
        Span<int>PreviousCount=stackalloc int[PhysicsNarrowPhase.MaximumContactPatches];
        Span<uint>PreviousFeature=stackalloc uint[PhysicsNarrowPhase.MaximumContactPatches];
        Span<Logical.Vector3>PreviousNormal=stackalloc Logical.Vector3[PhysicsNarrowPhase.MaximumContactPatches];
        for(var Patch=0;Patch<PreviousPatches;Patch++){
            PreviousStart[Patch]=Contact.PatchStart[Patch];
            PreviousCount[Patch]=Contact.PatchCount[Patch];
            PreviousFeature[Patch]=Contact.PatchFeature[Patch];
            PreviousNormal[Patch]=Contact.PatchNormal[Patch];
        }
        Array.Clear(Contact.Points);
        var Count=0;
        var Patches=0;
        foreach(var Candidate in Candidates){
            if(Patches==PhysicsNarrowPhase.MaximumContactPatches||Count+Candidate.Count>Contact.Points.Length){ break; }
            Logical.Vector3 Normal=Candidate.Normal.TryNormalize(out Logical.Vector3 Unit)?Unit:Logical.Vector3.UnitU;
            var Match=-1;
            for(var Patch=0;Patch<PreviousPatches&&Match<0;Patch++){
                if(!Taken[Patch]&&PreviousFeature[Patch]==Candidate.FeatureId&&Logical.Vector3.Dot(PreviousNormal[Patch],Normal)>=LogicalScalar.FromSingle(0.95f)){ Match=Patch; }
            }
            if(Match>=0){ Taken[Match]=true; }
            Contact.PatchStart[Patches]=Count;
            Contact.PatchCount[Patches]=Candidate.Count;
            Contact.PatchFeature[Patches]=Candidate.FeatureId;
            Contact.PatchNormal[Patches]=Normal;
            for(int Index=0;Index<Candidate.Count;Index++){
                ref CachedPoint Point=ref Contact.Points[Count+Index];
                if(Match>=0&&Index<PreviousCount[Match]){ Point=Contact.Previous[PreviousStart[Match]+Index]; }
                Point.Normal=Normal;
                Point.Position=Candidate.GetPosition(Index);
                Point.Penetration=Candidate.GetPenetration(Index);
            }
            Count+=Candidate.Count;
            Patches++;
        }
        Contact.PointCount=Count;
        Contact.Patches=Patches;
        Contact.SphereArithmetic=Patches==1?Candidates[0].SphereArithmetic:null;
        Contact.IsTrigger=First.Collider.IsTrigger||Second.Collider.IsTrigger;
        Contact.Active=true;
        Contact.SolvedAtImpact=false;
    }

    /// <summary>
    /// ADR-0078/M0113：起きている動的ボディに触れたスリープ中のボディは起きる（押されているため）。起きている動的ボディが関与しない接触は解決しないので、静止中のボディは姿勢とスリープ状態を維持
    /// する。接触順に処理するため、同じ接触からは常に同じボディが起きる。
    /// </summary>
    private void SolveContacts(ulong Tick,LogicalScalar DeltaSeconds){
        this.SolvingContacts.Clear();
        for(int ContactIndex=0;ContactIndex<this.ContactCache.Count;ContactIndex++){
            CachedContact Contact=this.ContactCache.Values[ContactIndex];
            if(!Contact.Active||Contact.IsTrigger||Contact.SolvedAtImpact){ continue; }
            var First=Contact.FirstResponse;
            var Second=Contact.SecondResponse;
            var FirstAwake=IsAwakeDynamic(First);
            var SecondAwake=IsAwakeDynamic(Second);
            if(FirstAwake&&Second.IsSleeping&&IsDynamic(Second)){ Wake(Second,Tick,this.MutableEvents);SecondAwake=true; }
            if(SecondAwake&&First.IsSleeping&&IsDynamic(First)){ Wake(First,Tick,this.MutableEvents);FirstAwake=true; }
            if(FirstAwake||SecondAwake){ this.SolvingContacts.Add(Contact); }
        }
        try {
            if(this.MaximumContactWorkers==1||this.SolvingContacts.Count<32){
                CSharpGameEngine.Execution.FrameRecorder.Active?.AddRows(this.SolvingContacts.Count);
                SolveContactIsland(this.SolvingContacts,DeltaSeconds);
                return;
            }
            this.SolveIndependentContacts(DeltaSeconds);
        } finally {
            this.SolvingContacts.Clear();
        }
    }

    private Body FindContactRoot(Body Body){
        Body Parent=this.ContactParents[Body];
        while(!ReferenceEquals(Body,Parent)){
            Body Grandparent=this.ContactParents[Parent];
            this.ContactParents[Body]=Grandparent;
            Body=Parent;
            Parent=Grandparent;
        }
        return Body;
    }

    private void SolveIndependentContacts(LogicalScalar DeltaSeconds){
        int IslandCount=0;
        try {
            // 静的・キネマティックボディは読取り専用。反作用を受ける動的ボディだけを結合する。
            foreach(var Contact in this.SolvingContacts){
                Body First=Contact.FirstResponse,Second=Contact.SecondResponse;
                bool FirstDynamic=IsDynamic(First),SecondDynamic=IsDynamic(Second);
                if(FirstDynamic){ this.ContactParents.TryAdd(First,First); }
                if(SecondDynamic){ this.ContactParents.TryAdd(Second,Second); }
                if(!FirstDynamic||!SecondDynamic){ continue; }
                Body Left=this.FindContactRoot(First),Right=this.FindContactRoot(Second);
                if(Left.StableId<Right.StableId){ this.ContactParents[Right]=Left; }
                else if(Right.StableId<Left.StableId){ this.ContactParents[Left]=Right; }
            }
            // 接触キャッシュの安定 ID 順を各 Island の中でも維持する。
            foreach(var Contact in this.SolvingContacts){
                Body Root=this.FindContactRoot(IsDynamic(Contact.FirstResponse)?Contact.FirstResponse:Contact.SecondResponse);
                if(!this.ContactIslandByRoot.TryGetValue(Root,out var Island)){
                    if(IslandCount==this.ContactIslands.Count){ this.ContactIslands.Add(new ContactIsland()); }
                    Island=this.ContactIslands[IslandCount++];
                    this.ContactIslandByRoot.Add(Root,Island);
                }
                Island.Contacts.Add(Contact);
            }
            var Recorder=CSharpGameEngine.Execution.FrameRecorder.Active;
            if(IslandCount==1){
                Recorder?.AddRows(this.SolvingContacts.Count);
                SolveContactIsland(this.ContactIslands[0].Contacts,DeltaSeconds);
                return;
            }
            var (Started,Frame,Section)=Recorder is null?default:(System.Diagnostics.Stopwatch.GetTimestamp(),Recorder.CurrentFrame,Recorder.CurrentSection);
            Parallel.For(0,IslandCount,new ParallelOptions {
                MaxDegreeOfParallelism=this.MaximumContactWorkers,TaskScheduler=TaskScheduler.Default,
            },Index=>{
                ContactIsland Island=this.ContactIslands[Index];
                var IslandStarted=Recorder is null?0:System.Diagnostics.Stopwatch.GetTimestamp();
                try { SolveContactIsland(Island.Contacts,DeltaSeconds); }
                catch(Exception Error){ Island.Failure=ExceptionDispatchInfo.Capture(Error); }
                Recorder?.AddWork(Frame,Section,IslandStarted,1);
            });
            Recorder?.AddSplit(Started,this.SolvingContacts.Count,this.MaximumContactWorkers,IslandCount);
            for(int Index=0;Index<IslandCount;Index++){ this.ContactIslands[Index].Failure?.Throw(); }
        } finally {
            this.ContactParents.Clear();
            this.ContactIslandByRoot.Clear();
            for(int Index=0;Index<IslandCount;Index++){
                this.ContactIslands[Index].Contacts.Clear();
                this.ContactIslands[Index].Failure=null;
            }
        }
    }

    private static void SolveContactIsland(List<CachedContact> Contacts,LogicalScalar DeltaSeconds){
        foreach(var Contact in Contacts){
            for(int PointIndex=0;PointIndex<Contact.PointCount;PointIndex++){ PrepareBounce(Contact,PointIndex,DeltaSeconds); }
        }
        foreach(var Contact in Contacts){
            for(int PointIndex=0;PointIndex<Contact.PointCount;PointIndex++){
                CachedPoint Point=Contact.Points[PointIndex];
                Logical.Vector3 WarmImpulse=Point.Normal*Point.NormalImpulse+Point.Tangent*Point.TangentImpulse;
                ApplyImpulse(Contact,Point,WarmImpulse);
            }
        }
        for(int Iteration=0;Iteration<8;Iteration++){
            foreach(var Contact in Contacts){
                for(int PointIndex=0;PointIndex<Contact.PointCount;PointIndex++){
                    SolveVelocity(Contact,PointIndex,DeltaSeconds);
                }
            }
        }
        for(int Iteration=0;Iteration<3;Iteration++){
            foreach(var Contact in Contacts){
                for(int PointIndex=0;PointIndex<Contact.PointCount;PointIndex++){ SolvePosition(Contact,PointIndex); }
            }
        }
    }

    /// <summary>
    /// このステップで力積を適用する前の接近速度を使って、接触点の跳ね返りを求める。すべての反復処理で同じ値を目標にすることで、面に正面から当たったときの各接触点の値が揃う。反復処理で速度が変わるたびに跳ね返
    /// りを計算すると、接触点ごとに値が異なり、ボディが回転してしまう。予測接触点（貫入量が負で、面よりわずかに上にある角。ADR-0078/M0109）は、このティック中に面へ到達した場合だけ跳ね返る。
    /// </summary>
    private static void PrepareBounce(CachedContact Contact,int PointIndex,LogicalScalar DeltaSeconds){
        ref CachedPoint Point=ref Contact.Points[PointIndex];
        Logical.Vector3 Relative=PointVelocity(Contact.SecondResponse,Point.Position)-PointVelocity(Contact.FirstResponse,Point.Position);
        LogicalScalar NormalVelocity=Logical.Vector3.Dot(Relative,Point.Normal);
        LogicalScalar Restitution=Min(Contact.First.Collider.Material.Restitution,Contact.Second.Collider.Material.Restitution);
        LogicalScalar Gap=Point.Penetration<LogicalScalar.Zero?-Point.Penetration:LogicalScalar.Zero;
        // 衝撃を止めた力積は、その後ボディを支える力ではない。ウォームスタートすると衝撃時の速度で面から跳ね返り、また、
        // 反復処理で力積を再び取り除くと、各接触点に残った力積が回転力になる（速度30 m/sで壁に衝突する車など）。
        if(Point.Impacted){
            Point.NormalImpulse=LogicalScalar.Zero;
            Point.TangentImpulse=LogicalScalar.Zero;
        }
        Point.Impacted=NormalVelocity<-RestitutionVelocityThreshold;
        Point.Reaching=Gap.IsZero||-NormalVelocity*DeltaSeconds>Gap;
        Point.Bounce=Point.Reaching&&NormalVelocity<-RestitutionVelocityThreshold?-NormalVelocity*Restitution:LogicalScalar.Zero;
    }

    private static void SolveVelocity(CachedContact Contact,int PointIndex,LogicalScalar DeltaSeconds){
        ref CachedPoint Point=ref Contact.Points[PointIndex];
        Logical.Vector3 Relative=PointVelocity(Contact.SecondResponse,Point.Position)-PointVelocity(Contact.FirstResponse,Point.Position);
        LogicalScalar NormalVelocity=Logical.Vector3.Dot(Relative,Point.Normal);
        // このステップで面に届かない予測接触点は拘束しない。届く点は接触中の点と同じように拘束する（壁から数ミリ離れた角が、なお接近していたときに、
        // ボディを回転させてしまうため）。
        LogicalScalar Target=Point.Reaching?Point.Bounce:Point.Penetration/DeltaSeconds;
        LogicalScalar Effective=EffectiveMass(Contact,Point,Point.Normal);
        if(Effective<=LogicalScalar.Zero){ return; }
        LogicalScalar Delta=(Target-NormalVelocity)/Effective;
        LogicalScalar Previous=Point.NormalImpulse;
        Point.NormalImpulse=Max(LogicalScalar.Zero,Previous+Delta);
        ApplyImpulse(Contact,Point,Point.Normal*(Point.NormalImpulse-Previous));

        Relative=PointVelocity(Contact.SecondResponse,Point.Position)-PointVelocity(Contact.FirstResponse,Point.Position);
        Logical.Vector3 TangentVelocity=Relative-Point.Normal*Logical.Vector3.Dot(Relative,Point.Normal);
        if(!TangentVelocity.TryNormalize(out Logical.Vector3 Tangent)){ return; }
        if(Point.Tangent.LengthSquared.IsZero||Logical.Vector3.Dot(Point.Tangent,Tangent)<LogicalScalar.Zero){
            Point.Tangent=Tangent;
            Point.TangentImpulse=LogicalScalar.Zero;
        }
        LogicalScalar TangentEffective=EffectiveMass(Contact,Point,Point.Tangent);
        if(TangentEffective<=LogicalScalar.Zero){ return; }
        LogicalScalar Friction=Min(Contact.First.Collider.Material.Friction,Contact.Second.Collider.Material.Friction);
        LogicalScalar Maximum=Friction*Point.NormalImpulse;
        LogicalScalar TangentDelta=-Logical.Vector3.Dot(Relative,Point.Tangent)/TangentEffective;
        LogicalScalar OldTangent=Point.TangentImpulse;
        Point.TangentImpulse=Clamp(OldTangent+TangentDelta,-Maximum,Maximum);
        ApplyImpulse(Contact,Point,Point.Tangent*(Point.TangentImpulse-OldTangent));
    }

    private static void SolvePosition(CachedContact Contact,int PointIndex){
        ref CachedPoint Point=ref Contact.Points[PointIndex];
        LogicalScalar Penetration=Max(LogicalScalar.Zero,Point.Penetration-ContactSlop);
        if(Penetration.IsZero){ return; }
        var First=Contact.FirstResponse;
        var Second=Contact.SecondResponse;
        LogicalScalar FirstInverse=InverseMass(First);
        LogicalScalar SecondInverse=InverseMass(Second);
        LogicalScalar Total=FirstInverse+SecondInverse;
        if(Total.IsZero){ return; }
        LogicalScalar Correction=Penetration*PositionCorrection
            /LogicalScalar.FromInt64(checked(3*Contact.PointCount));
        Logical.Vector3 Offset=Point.Normal*(Correction/Total);
        // ADR-0078/M0113：補正によってボディは動くが、この動きはスリープ解除の判定には使わない。静止中のボディは毎ティック支持面から押し出される。
        // （重力で g·Δt² だけ沈み、その分を押し戻す）。これを動きとして数えると、静止中のボディがいつまでもスリープに入らない。
        if(!FirstInverse.IsZero){ First.Position-=Offset*FirstInverse; }
        if(!SecondInverse.IsZero){ Second.Position+=Offset*SecondInverse; }
        Point.Penetration=Max(ContactSlop,Point.Penetration-Correction);
    }

    private void PublishContactEvents(ulong Tick){
        this.ContactRemovalScratch.Clear();
        for(int ContactIndex=0;ContactIndex<this.ContactCache.Count;ContactIndex++){
            CachedContact Contact=this.ContactCache.Values[ContactIndex];
            (ulong First,ulong Second) Key=this.ContactCache.Keys[ContactIndex];
            ulong PairId=BuildPairId(Key.First,Key.Second);
            if(Contact.Active){
                if(Contact.IsTrigger){
                    if(!Contact.WasActive){ this.MutableEvents.Add(new PhysicsEvent(Tick,PairId,PhysicsEventType.TriggerBegin,Contact.First.Entity,Contact.Second.Entity,default,default)); }
                }
                else {
                    PhysicsEventType Type=Contact.WasActive?PhysicsEventType.ContactPersist:PhysicsEventType.ContactBegin;
                    this.MutableEvents.Add(new PhysicsEvent(Tick,PairId,Type,Contact.First.Entity,Contact.Second.Entity,Contact.TotalNormalImpulse,default));
                }
            }
            else {
                if(Contact.WasActive){
                    PhysicsEventType Type=Contact.IsTrigger?PhysicsEventType.TriggerEnd:PhysicsEventType.ContactEnd;
                    this.MutableEvents.Add(new PhysicsEvent(Tick,PairId,Type,Contact.First.Entity,Contact.Second.Entity,default,default));
                }
                this.ContactRemovalScratch.Add(Key);
            }
        }
        foreach((ulong First,ulong Second) Key in this.ContactRemovalScratch){ this.ContactCache.Remove(Key); }
    }

    private static void ApplyImpulse(CachedContact Contact,in CachedPoint Point,Logical.Vector3 Impulse){
        if(Impulse==Logical.Vector3.Zero){return;}
        var First=Contact.FirstResponse;
        var Second=Contact.SecondResponse;
        LogicalScalar FirstInverse=InverseMass(First);
        var FirstVelocity=First.Velocity;
        var FirstDeferred=First.DeferredLinearImpulse;
        var FirstAngularDeferred=First.DeferredAngularImpulse;
        bool FirstDynamic=First.RigidBody is {MotionType:PhysicsMotionType.Dynamic};
        if(First.RigidBody is {MotionType:PhysicsMotionType.Dynamic,Mass:var FirstMass}){
            FirstVelocity.Linear+=Contact.KeepLinearRemainder?ResolveLinearImpulseKeepingRemainder(-Impulse,FirstMass,ref FirstDeferred)
                :ResolveLinearImpulse(-Impulse,-(Impulse*FirstInverse),FirstMass,ref FirstDeferred);
            if(CanResolveContactRotation(First,FirstInverse)){
                var Angular=Logical.Vector3.Cross(Point.Position-First.Position,Impulse);
                FirstVelocity.Angular+=ResolveAngularImpulse(First,-Angular,-ApplyInverseInertia(First,Angular),ref FirstAngularDeferred);
            }
        }
        LogicalScalar SecondInverse=InverseMass(Second);
        var SecondVelocity=Second.Velocity;
        var SecondDeferred=Second.DeferredLinearImpulse;
        var SecondAngularDeferred=Second.DeferredAngularImpulse;
        bool SecondDynamic=Second.RigidBody is {MotionType:PhysicsMotionType.Dynamic};
        if(Second.RigidBody is {MotionType:PhysicsMotionType.Dynamic,Mass:var SecondMass}){
            SecondVelocity.Linear+=Contact.KeepLinearRemainder?ResolveLinearImpulseKeepingRemainder(Impulse,SecondMass,ref SecondDeferred)
                :ResolveLinearImpulse(Impulse,Impulse*SecondInverse,SecondMass,ref SecondDeferred);
            if(CanResolveContactRotation(Second,SecondInverse)){
                var Angular=Logical.Vector3.Cross(Point.Position-Second.Position,Impulse);
                SecondVelocity.Angular+=ResolveAngularImpulse(Second,Angular,ApplyInverseInertia(Second,Angular),ref SecondAngularDeferred);
            }
        }
        // 接触ごとに保持し、Island の並列処理ではキネマティックセルに書き込まない。
        if(Contact.First.TerrainReactionOrigin is { } FirstOrigin){
            Contact.FirstReaction=Contact.FirstReaction.AddAt(Point.Position-FirstOrigin,-Impulse);
        }
        if(Contact.Second.TerrainReactionOrigin is { } SecondOrigin){
            Contact.SecondReaction=Contact.SecondReaction.AddAt(Point.Position-SecondOrigin,Impulse);
        }
        if(FirstDynamic){
            First.Velocity=FirstVelocity;
            First.DeferredLinearImpulse=FirstDeferred;
            First.DeferredAngularImpulse=FirstAngularDeferred;
        }
        if(SecondDynamic){
            Second.Velocity=SecondVelocity;
            Second.DeferredLinearImpulse=SecondDeferred;
            Second.DeferredAngularImpulse=SecondAngularDeferred;
        }
    }

    private static void ApplyTorque(Body Body,Logical.Vector3 Torque,LogicalScalar DeltaSeconds){
        var Deferred=Body.DeferredAngularImpulse;
        var Projected=ApplyInverseInertia(Body,Torque)*DeltaSeconds;
        Body.Velocity.Angular+=CanAccumulateAngularImpulse(Body.Collider.Shape)
            ?ResolveAngularImpulse(Body,Torque*DeltaSeconds,Projected,ref Deferred)
            :Projected;
        Body.DeferredAngularImpulse=Deferred;
    }

    private static Logical.Vector3 ResolveAngularImpulse(Body Body,Logical.Vector3 Impulse,Logical.Vector3 Projected,
        ref Logical.Vector3 Deferred){
        if(!CanAccumulateAngularImpulse(Body.Collider.Shape)||Impulse==Logical.Vector3.Zero){
            return Projected;
        }
        if(Body.Collider.Shape!=ColliderShape.Sphere){
            return ResolvePrincipalAxisAngularImpulse(Body,Impulse,Projected,ref Deferred);
        }
        if(CanReturnProjection(Impulse,Projected,Deferred)){return Projected;}
        var Radius=Body.Collider.Radius;
        var ScaledMass=LogicalScalar.FromSingle(.4f)*Body.RigidBody!.Value.Mass;
        var One=LogicalScalar.One;
        var Factors=new Logical.Vector3(Radius,Radius,ScaledMass);
        if(LogicalScalar.TryMultiply(ScaledMass,Radius,out var Partial)){
            Factors=new(Radius,Partial,One);
            if(LogicalScalar.TryMultiply(Partial,Radius,out var Moment)){
                if(Moment.IsZero){return Projected;}
                Factors=new(Moment,One,One);
            }
        }
        var R=ResolveAngularAxis(Impulse.R,Projected.R,Deferred.R,Factors,out var NextR);
        var U=ResolveAngularAxis(Impulse.U,Projected.U,Deferred.U,Factors,out var NextU);
        var F=ResolveAngularAxis(Impulse.F,Projected.F,Deferred.F,Factors,out var NextF);
        Deferred=new(NextR,NextU,NextF);
        return new(R,U,F);
    }

    private static bool CanAccumulateAngularImpulse(ColliderShape Shape)=>
        Shape is ColliderShape.Sphere or ColliderShape.Box or ColliderShape.Capsule;

    private static Logical.Vector3 ResolvePrincipalAxisAngularImpulse(Body Body,Logical.Vector3 Impulse,Logical.Vector3 Projected,
        ref Logical.Vector3 Deferred){
        if(Deferred==Logical.Vector3.Zero){
            Deferred=UnprojectedAngularImpulse(Body.Rotation,Impulse,Projected);
            return Projected;
        }

        // 未反映の運動量はワールド軸で保存し、今回の姿勢で主慣性軸へ変換する。
        var Rotation=Body.Rotation;
        var Inverse=Rotation.Conjugate();
        var Sum=Deferred+Impulse;
        var Inertia=CalculateInertia(Body,Body.RigidBody!.Value.Mass);
        if(!Inverse.TryRotate(Sum,out var Local)){throw new OverflowException();}
        var LocalChange=new Logical.Vector3(
            Inertia.R.IsZero?LogicalScalar.Zero:Local.R/Inertia.R,
            Inertia.U.IsZero?LogicalScalar.Zero:Local.U/Inertia.U,
            Inertia.F.IsZero?LogicalScalar.Zero:Local.F/Inertia.F);
        if(!Rotation.TryRotate(LocalChange,out var Change)){throw new OverflowException();}
        if(Change==Logical.Vector3.Zero){
            Deferred=Sum;
            return Change;
        }
        if(!Inverse.TryRotate(Change,out var ActualLocalChange)
            ||!Rotation.TryRotate(new(ActualLocalChange.R*Inertia.R,ActualLocalChange.U*Inertia.U,ActualLocalChange.F*Inertia.F),out var Applied)){
            throw new OverflowException();
        }
        Deferred=Sum-Applied;
        return Change;
    }

    private static Logical.Vector3 UnprojectedAngularImpulse(LogicalQuaternion Rotation,Logical.Vector3 Impulse,
        Logical.Vector3 Projected){
        if(Projected==Logical.Vector3.Zero){return Impulse;}
        var Inverse=Rotation.Conjugate();
        if(!Inverse.TryRotate(Impulse,out var LocalImpulse)||!Inverse.TryRotate(Projected,out var LocalChange)){
            throw new OverflowException();
        }
        // 変換済みの軸は既存の角速度に反映し、丸めでゼロになった軸だけをワールド軸で持ち越す。
        var Zero=LogicalScalar.Zero;
        var Unprojected=new Logical.Vector3(
            LocalChange.R.IsZero?LocalImpulse.R:Zero,
            LocalChange.U.IsZero?LocalImpulse.U:Zero,
            LocalChange.F.IsZero?LocalImpulse.F:Zero);
        if(Unprojected==Logical.Vector3.Zero){return Unprojected;}
        return Rotation.TryRotate(Unprojected,out var World)?World:throw new OverflowException();
    }

    private static LogicalScalar ResolveAngularAxis(LogicalScalar Impulse,LogicalScalar Projected,LogicalScalar Deferred,
        Logical.Vector3 Factors,out LogicalScalar NextDeferred){
        NextDeferred=Deferred;
        if(Impulse.IsZero){return LogicalScalar.Zero;}
        if(Deferred.IsZero){
            if(Projected.IsZero){NextDeferred=Impulse;}
            return Projected;
        }
        var Sum=Deferred+Impulse;
        var Change=Sum/Factors.R/Factors.U/Factors.F;
        // 除算と逆順に掛けて、表現できない慣性の積を作らずに反映分を求める。
        NextDeferred=Change.IsZero?Sum:Sum-Change*Factors.F*Factors.U*Factors.R;
        return Change;
    }

    private static bool CanReturnProjection(Logical.Vector3 Impulse,Logical.Vector3 Projected,Logical.Vector3 Deferred)=>
        Deferred==Logical.Vector3.Zero&&(Impulse.R.IsZero||!Projected.R.IsZero)
        &&(Impulse.U.IsZero||!Projected.U.IsZero)&&(Impulse.F.IsZero||!Projected.F.IsZero);

    private static Logical.Vector3 ResolveLinearImpulse(Logical.Vector3 Impulse,Logical.Vector3 Projected,
        LogicalScalar Mass,ref Logical.Vector3 Deferred){
        if(CanReturnProjection(Impulse,Projected,Deferred)){
            return Projected;
        }
        var R=ResolveImpulseAxis(Impulse.R,Projected.R,Mass,Deferred.R,out var NextR);
        var U=ResolveImpulseAxis(Impulse.U,Projected.U,Mass,Deferred.U,out var NextU);
        var F=ResolveImpulseAxis(Impulse.F,Projected.F,Mass,Deferred.F,out var NextF);
        Deferred=new(NextR,NextU,NextF);
        return new(R,U,F);
    }

    private static Logical.Vector3 ResolveLinearImpulseKeepingRemainder(Logical.Vector3 Impulse,LogicalScalar Mass,
        ref Logical.Vector3 Deferred){
        var Total=Deferred+Impulse;
        var Change=Total/Mass;
        Deferred=Total-Change*Mass;
        return Change;
    }

    private static LogicalScalar ResolveImpulseAxis(LogicalScalar Impulse,LogicalScalar Projected,
        LogicalScalar Mass,LogicalScalar Deferred,out LogicalScalar NextDeferred){
        NextDeferred=Deferred;
        if(Impulse.IsZero){return LogicalScalar.Zero;}
        if(Deferred.IsZero){
            if(Projected.IsZero){NextDeferred=Impulse;}
            return Projected;
        }
        var Sum=Deferred+Impulse;
        var Change=Sum/Mass;
        NextDeferred=Change.IsZero?Sum:Sum-Change*Mass;
        return Change;
    }

    private static LogicalScalar EffectiveMass(CachedContact Contact,in CachedPoint Point,Logical.Vector3 Direction){
        var First=Contact.FirstResponse;
        var Second=Contact.SecondResponse;
        LogicalScalar FirstInverse=InverseMass(First);
        LogicalScalar SecondInverse=InverseMass(Second);
        LogicalScalar Result=FirstInverse+SecondInverse;
        Logical.Vector3 FirstArm=Point.Position-First.Position;
        Logical.Vector3 SecondArm=Point.Position-Second.Position;
        if(CanResolveContactRotation(First,FirstInverse)){
            Logical.Vector3 Angular=ApplyInverseInertia(First,Logical.Vector3.Cross(FirstArm,Direction));
            Result+=Logical.Vector3.Dot(Logical.Vector3.Cross(Angular,FirstArm),Direction);
        }
        if(CanResolveContactRotation(Second,SecondInverse)){
            Logical.Vector3 Angular=ApplyInverseInertia(Second,Logical.Vector3.Cross(SecondArm,Direction));
            Result+=Logical.Vector3.Dot(Logical.Vector3.Cross(Angular,SecondArm),Direction);
        }
        return Result;
    }

    // 球の慣性は因子ごとに扱えるため、逆質量が丸めでゼロでも角力積を反映または保持できる。
    private static bool CanResolveContactRotation(Body Body,LogicalScalar InverseMass)=>
        !InverseMass.IsZero||Body.Collider.Shape==ColliderShape.Sphere&&IsDynamic(Body);

    private static Logical.Vector3 ApplyInverseInertia(Body Body,Logical.Vector3 WorldTorque){
        if(WorldTorque==Logical.Vector3.Zero
            ||Body.RigidBody is not { MotionType:PhysicsMotionType.Dynamic,Mass:var Mass }){ return Logical.Vector3.Zero; }
        Logical.Vector3 Inertia;
        if(Body.Collider.Shape==ColliderShape.Sphere){
            var Radius=Body.Collider.Radius;
            var ScaledMass=LogicalScalar.FromSingle(0.4f)*Mass;
            // 球は全方向で慣性が等しい。表現できる因子はまとめ、段階的な除算の丸めを減らす。
            if(!LogicalScalar.TryMultiply(ScaledMass,Radius,out var Partial)){
                return WorldTorque/Radius/Radius/ScaledMass;
            }
            if(!LogicalScalar.TryMultiply(Partial,Radius,out var Moment)){
                return WorldTorque/Radius/Partial;
            }
            Inertia=new Logical.Vector3(Moment,Moment,Moment);
        }else{
            Inertia=CalculateInertia(Body,Mass);
        }
        LogicalQuaternion InverseRotation=Body.Rotation.Conjugate();
        if(!InverseRotation.TryRotate(WorldTorque,out Logical.Vector3 Local)){ throw new OverflowException(); }
        Local=new Logical.Vector3(
            Inertia.R.IsZero?LogicalScalar.Zero:Local.R/Inertia.R,
            Inertia.U.IsZero?LogicalScalar.Zero:Local.U/Inertia.U,
            Inertia.F.IsZero?LogicalScalar.Zero:Local.F/Inertia.F);
        return Body.Rotation.TryRotate(Local,out Logical.Vector3 World)?World:throw new OverflowException();
    }

    private static Logical.Vector3 CalculateInertia(Body Body,LogicalScalar Mass){
        if(Body.Collider.Shape==ColliderShape.Capsule){
            LogicalScalar Radius=Body.Collider.Radius;
            LogicalScalar HalfHeight=Body.Collider.HalfHeight;
            LogicalScalar CylinderWeight=LogicalScalar.FromInt64(2)*Radius*Radius*HalfHeight;
            LogicalScalar SphereWeight=LogicalScalar.FromSingle(4f/3f)*Radius*Radius*Radius;
            LogicalScalar TotalWeight=CylinderWeight+SphereWeight;
            LogicalScalar CylinderMass=TotalWeight.IsZero?LogicalScalar.Zero:Mass*CylinderWeight/TotalWeight;
            LogicalScalar SphereMass=Mass-CylinderMass;
            LogicalScalar RadiusSquared=Radius*Radius;
            LogicalScalar Height=LogicalScalar.FromInt64(2)*HalfHeight;
            LogicalScalar Axis=LogicalScalar.FromSingle(0.5f)*CylinderMass*RadiusSquared
                +LogicalScalar.FromSingle(0.4f)*SphereMass*RadiusSquared;
            LogicalScalar Transverse=CylinderMass*(LogicalScalar.FromInt64(3)*RadiusSquared+Height*Height)
                /LogicalScalar.FromInt64(12)
                +LogicalScalar.FromSingle(0.4f)*SphereMass*RadiusSquared+SphereMass*HalfHeight*HalfHeight;
            return new Logical.Vector3(Transverse,Axis,Transverse);
        }
        Logical.Vector3 Half=Body.Asset is null
            ?Body.Collider.HalfExtents
            :(Body.Asset.Bounds.Max-Body.Asset.Bounds.Min)/LogicalScalar.FromInt64(2);
        LogicalScalar Third=LogicalScalar.One/LogicalScalar.FromInt64(3);
        return new Logical.Vector3(
            Mass*Third*(Half.U*Half.U+Half.F*Half.F),
            Mass*Third*(Half.R*Half.R+Half.F*Half.F),
            Mass*Third*(Half.R*Half.R+Half.U*Half.U));
    }

    private static LogicalScalar DampingFactor(LogicalScalar Damping,LogicalScalar DeltaSeconds)=>Max(LogicalScalar.Zero,LogicalScalar.One-Damping*DeltaSeconds);

    private static Logical.Vector3 PointVelocity(Body Body,Logical.Vector3 Point)=>
        Body.Velocity.Linear+Logical.Vector3.Cross(Body.Velocity.Angular,Point-Body.Position);

    private static LogicalScalar InverseMass(Body Body)=>
        Body.RigidBody is { MotionType:PhysicsMotionType.Dynamic,Mass:var Mass }?LogicalScalar.One/Mass:LogicalScalar.Zero;

    private static LogicalQuaternion IntegrateRotation(LogicalQuaternion Rotation,Logical.Vector3 AngularVelocity,LogicalScalar DeltaSeconds){
        if(AngularVelocity.LengthSquared.IsZero){ return Rotation; }
        if(!LogicalScalar.TrySquareRoot(AngularVelocity.LengthSquared,out LogicalScalar Speed)
            ||!AngularVelocity.TryNormalize(out Logical.Vector3 Axis)
            ||!LogicalQuaternion.TryCreateAxisAngle(Axis,Speed*DeltaSeconds,out LogicalQuaternion Delta)
            ||!LogicalQuaternion.TryMultiply(Delta,Rotation,out LogicalQuaternion Candidate)
            ||!Candidate.TryNormalize(out LogicalQuaternion Result)){ throw new OverflowException(); }
        return Result;
    }

    private void UpdateSleep(Body Body,ulong Tick){
        if(Body.RigidBody is not { AllowSleep:true }){ Body.SleepTicks=0; return; }
        if(Body.Velocity.Linear.LengthSquared<=SleepLinearSquared&&Body.Velocity.Angular.LengthSquared<=SleepLinearSquared){
            if(Body.SleepTicks>=60){ return; }
            if(++Body.SleepTicks==60){
                Body.IsSleeping=true;
                Body.Velocity=PhysicsVelocity.Zero;
                this.MutableEvents.Add(new PhysicsEvent(Tick,BuildPairId(Body.StableId,Body.StableId),PhysicsEventType.Sleep,Body.Entity,default,default,default));
            }
        }
        else {
            Body.SleepTicks=0;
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
        if(!Body.IsSleeping){ Body.SleepTicks=0; return; }
        Body.IsSleeping=false;
        Body.SleepTicks=0;
        Events.Add(new PhysicsEvent(Tick,BuildPairId(Body.StableId,Body.StableId),PhysicsEventType.Wake,Body.Entity,default,default,default));
    }

    private static bool IsDynamic(Body Body)=>Body.RigidBody is { MotionType:PhysicsMotionType.Dynamic }&&!Body.Faulted;
    /// <summary>接触した物体を動かすボディ。起きている動的ボディ、または目標値で駆動されるキネマティックボディ。</summary>
    private static bool IsAwakeDynamic(Body Body)=>IsDynamic(Body)&&!Body.IsSleeping||Body.RigidBody is { MotionType:PhysicsMotionType.Kinematic }&&!Body.Faulted;
    private PhysicsUpdateStatus ValidateAndCalculateBounds(
        in PhysicsBodyDescription Description,out PhysicsAabb Bounds,out PhysicsShapeAsset? Asset){
        Bounds=default;
        Asset=null;
        if(Description.StableId==0||Description.Collider.Layer.Value>=64){ return PhysicsUpdateStatus.InvalidInput; }
        if(!Description.Rotation.TryNormalize(out _)){ return PhysicsUpdateStatus.InvalidInput; }
        if(Description.Collider.Shape==ColliderShape.StaticTriangleMesh
            &&Description.RigidBody is not (null or {MotionType:PhysicsMotionType.Kinematic})){ return PhysicsUpdateStatus.InvalidShape; }
        if(Description.RigidBody is { Mass:var Mass }
            &&(Mass<=LogicalScalar.Zero||!LogicalScalar.TryDivide(LogicalScalar.One,Mass,out _))){
            return PhysicsUpdateStatus.InvalidMass;
        }
        if(!this.TryResolveAsset(Description.Collider,out Asset)){ return PhysicsUpdateStatus.InvalidShape; }
        if(Description.Collider.Shape==ColliderShape.Box
            &&(Description.Collider.HalfExtents.R<=LogicalScalar.Zero
                ||Description.Collider.HalfExtents.U<=LogicalScalar.Zero
                ||Description.Collider.HalfExtents.F<=LogicalScalar.Zero)
            ||Description.Collider.Shape==ColliderShape.Sphere&&Description.Collider.Radius<=LogicalScalar.Zero
            ||Description.Collider.Shape==ColliderShape.Capsule
                &&(Description.Collider.Radius<=LogicalScalar.Zero||Description.Collider.HalfHeight<LogicalScalar.Zero)){
            return PhysicsUpdateStatus.InvalidShape;
        }
        try {
            Bounds=this.NarrowPhase.CalculateBounds(new PhysicsCollisionShape(
                Description.Collider,Description.Position,Description.Rotation,Asset));
            return PhysicsUpdateStatus.Success;
        }
        catch(OverflowException){ return PhysicsUpdateStatus.NumericOverflow; }
    }

    private bool TryResolveAsset(in Collider Collider,out PhysicsShapeAsset? Asset){
        Asset=null;
        if(Collider.Shape is not (ColliderShape.ConvexAsset or ColliderShape.StaticTriangleMesh or ColliderShape.Compound)){ return true; }
        if(string.IsNullOrWhiteSpace(Collider.Asset)||!this.Shapes.TryGet(Collider.Asset,out PhysicsShapeAsset Resolved)){ return false; }
        if(Collider.Shape==ColliderShape.ConvexAsset&&Resolved.Kind!=PhysicsShapeAssetKind.Convex
            ||Collider.Shape==ColliderShape.StaticTriangleMesh&&Resolved.Kind!=PhysicsShapeAssetKind.StaticTriangleMesh
            ||Collider.Shape==ColliderShape.Compound&&Resolved.Kind!=PhysicsShapeAssetKind.Compound){ return false; }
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

    private static Logical.Vector3 ShapeHalfExtents(in Collider Collider)=>Collider.Shape switch {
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
            if(Pair.Key.First!=StableId&&Pair.Key.Second!=StableId){ continue; }
            this.ContactRemovalScratch.Add(Pair.Key);
            Body Other=Pair.Key.First==StableId?Pair.Value.Second:Pair.Value.First;
            if(Other.StableId!=StableId&&Other.IsSleeping){ Other.WakeRequested=true; }
        }
        foreach((ulong First,ulong Second) Key in this.ContactRemovalScratch){ this.ContactCache.Remove(Key); }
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
            if(Result==0){ Result=Candidate.Second.CompareTo(Key.Second); }
            if(Result==0){
                Contact=this.ContactCache.Values[Index];
                return true;
            }
            if(Result<0){ Minimum=Index+1; }
            else { Maximum=Index-1; }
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
        if(Direction.IsZero){ return Origin>=Minimum&&Origin<=Maximum; }
        LogicalScalar First=(Minimum-Origin)/Direction;
        LogicalScalar Second=(Maximum-Origin)/Direction;
        Logical.Vector3 CandidateNormal=Direction>LogicalScalar.Zero?-Axis:Axis;
        if(First>Second){ (First,Second)=(Second,First); }
        if(First>Near){ Near=First; Normal=CandidateNormal; }
        if(Second<Far){ Far=Second; }
        return Near<=Far&&Far>=LogicalScalar.Zero;
    }

    private static ulong BuildPairId(ulong First,ulong Second){
        if(First>Second){ (First,Second)=(Second,First); }
        ulong Hash=14695981039346656037UL;
        Hash=(Hash^First)*1099511628211UL;
        return (Hash^Second)*1099511628211UL;
    }
    private static LogicalScalar Min(LogicalScalar Left,LogicalScalar Right)=>Left<Right?Left:Right;
    private static LogicalScalar Abs(LogicalScalar Value)=>Value<0?-Value:Value;
    private static LogicalScalar Max(LogicalScalar Left,LogicalScalar Right)=>Left>Right?Left:Right;
    private static LogicalScalar Clamp(LogicalScalar Value,LogicalScalar Minimum,LogicalScalar Maximum)=>
        Value<Minimum?Minimum:Value>Maximum?Maximum:Value;

    private sealed class PhysicsRayHitComparer:IComparer<PhysicsRayHit> {
        internal static readonly PhysicsRayHitComparer Instance=new();
        public int Compare(PhysicsRayHit Left,PhysicsRayHit Right){
            int Result=Left.Distance.CompareTo(Right.Distance);
            return Result!=0?Result:Left.StableId.CompareTo(Right.StableId);
        }
    }
}
