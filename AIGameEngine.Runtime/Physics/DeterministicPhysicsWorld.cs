using System.Runtime.ExceptionServices;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Numerics.World;
using PhysicsComponents=AIGameEngine.Runtime.Components.Physics;
using SimulationCommand=AIGameEngine.Runtime.Simulation.SimulationCommand<AIGameEngine.Runtime.Physics.PhysicsCommand>;
namespace AIGameEngine.Runtime.Physics;
internal readonly record struct TerrainReactionImpulse(Logical.Vector3 Linear,Logical.Vector3 Angular){
    internal TerrainReactionImpulse Add(in TerrainReactionImpulse Other)=>new(this.Linear+Other.Linear,this.Angular+Other.Angular);
    internal TerrainReactionImpulse AddAt(Logical.Vector3 Lever,Logical.Vector3 Impulse){
        if(!PhysicsComponents.Physics<LogicalScalar>.TryGetAngularImpulse<ProfileScalarMath>(
            new(Lever.R,Lever.U,Lever.F),new(Impulse.R,Impulse.U,Impulse.F),out var Angular)){
            throw new OverflowException();
        }
        return this.Add(new(Impulse,new(Angular.R,Angular.U,Angular.F)));
    }
}
internal readonly record struct PhysicsBodyContinuation(TerrainReactionImpulse Impulse,ushort SleepTicks,bool IsSleeping,bool WakeRequested);
internal readonly record struct CompletedPhysicsStep(ulong Tick,int TickRate,int Substeps,LogicalScalar SubstepSeconds,LogicalScalar LastSubstepSeconds);
internal readonly record struct ContactSolveExecution(int ConstraintCount,int?IslandCount,int WorkerLimit){
    internal bool UsedParallelDispatch=>this.IslandCount>1&&this.WorkerLimit>1;
}
/// <summary>ローカルのメートル座標領域に対する決定論的な剛体ワールド。外部からの操作とステップは単一の所有者が行う。</summary>
public sealed partial class DeterministicPhysicsWorld:IReadOnlyPhysicsWorld{
    private sealed class Body(in PhysicsBodyDescription Description,PhysicsShapeAsset?Asset){
        internal readonly Entity Entity=Description.Entity;
        internal readonly ulong StableId=Description.StableId;
        internal Collider Collider=Description.Collider;
        internal PhysicsShapeAsset?Asset=Asset;
        internal RigidBody?RigidBody=Description.RigidBody;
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
        internal Body?TerrainOwner;
        internal HashSet<Body>?AttachedTerrain;
        internal FramePose TerrainOffset;
        internal bool IsSynchronizedTerrain;
        internal PrescribedTerrainMotion?PrescribedTerrain;
        internal Logical.Vector3?TerrainReactionOrigin;
        internal(ReferenceFrameId Frame,Logical.Vector3 Position)?TerrainReactionReceiver;
        internal TerrainReactionImpulse TerrainReaction;
        internal TerrainReactionImpulse TerrainReactionInReceiver;
        /// <summary>ADR-0078/M0113：接触していたボディが削除または変更されたため、スリープ中のボディを次のステップ開始時に起こす（支持を失った可能性がある）。</summary>
        internal bool WakeRequested;
    }
    internal struct CachedPoint{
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
    internal readonly record struct CheckpointPatch(uint Feature,Logical.Vector3 Normal,CachedPoint[]Points);
    internal readonly record struct CheckpointContact(ulong First,ulong Second,bool IsTrigger,CheckpointPatch[]Patches,
        bool RetainHighSpherePrecision=false);
    internal void CollectCheckpointContacts(List<CheckpointContact>Results,Func<Entity,bool>CanSave){
        foreach(var Contact in this.ContactCache.Values){
            if(!Contact.Active||!CanSave(Contact.First.Entity)||!CanSave(Contact.Second.Entity)){continue;}
            var Patches=new CheckpointPatch[Contact.Patches];
            for(int Index=0;Index<Patches.Length;Index++){
                Patches[Index]=new(Contact.PatchFeature[Index],Contact.PatchNormal[Index],
                    Contact.Points.AsSpan(Contact.PatchStart[Index],Contact.PatchCount[Index]).ToArray());
            }
            Results.Add(new(Contact.First.StableId,Contact.Second.StableId,Contact.IsTrigger,Patches,Contact.RetainHighSpherePrecision));
        }
    }
    internal bool CanRestoreCheckpointContact(in CheckpointContact Saved)=>
        this.Bodies.TryGetValue(Saved.First,out var First)&&this.Bodies.TryGetValue(Saved.Second,out var Second)
        &&!First.Faulted&&!Second.Faulted&&CanCollide(First,Second)
        &&Saved.IsTrigger==(First.Collider.IsTrigger||Second.Collider.IsTrigger)
        &&(!Saved.RetainHighSpherePrecision||ProfileScalarMath.UsesQ96_96
            &&First.Collider.Shape==ColliderShape.Sphere&&Second.Collider.Shape==ColliderShape.Sphere)
        &&!this.ContactCache.ContainsKey((Saved.First,Saved.Second));
    internal void RestoreCheckpointContact(in CheckpointContact Saved){
        var Contact=new CachedContact(this.Bodies[Saved.First],this.Bodies[Saved.Second]){
            Active=true,IsTrigger=Saved.IsTrigger,Patches=Saved.Patches.Length,RetainHighSpherePrecision=Saved.RetainHighSpherePrecision,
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
        internal readonly Body First=First;
        internal readonly Body Second=Second;
        internal Body FirstResponse=>this.First.TerrainOwner??this.First;
        internal Body SecondResponse=>this.Second.TerrainOwner??this.Second;
        /// <summary>パッチの順に格納したすべてのパッチの接触点（パッチ k の範囲は <see cref="PatchStart"/>[k] ～ PatchStart[k] + <see cref="PatchCount"/>[k]）。</summary>
        internal readonly CachedPoint[]Points=new CachedPoint[PhysicsNarrowPhase.MaximumContactPoints];
        /// <summary>新しいパッチがウォームスタート済みの力積を引き継ぐ間、直前のティックの接触点を保持する。</summary>
        internal readonly CachedPoint[]Previous=new CachedPoint[PhysicsNarrowPhase.MaximumContactPoints];
        internal int PointCount;
        internal int Patches;
        internal readonly int[]PatchStart=new int[PhysicsNarrowPhase.MaximumContactPatches];
        internal readonly int[]PatchCount=new int[PhysicsNarrowPhase.MaximumContactPatches];
        internal readonly uint[]PatchFeature=new uint[PhysicsNarrowPhase.MaximumContactPatches];
        internal readonly Logical.Vector3[]PatchNormal=new Logical.Vector3[PhysicsNarrowPhase.MaximumContactPatches];
        internal bool Active;
        internal bool WasActive;
        internal bool IsTrigger;
        internal bool SolvedAtImpact;
        internal bool PreparedForVelocity;
        internal bool CapturedTerrainReaction;
        internal SphereContactArithmetic?SphereArithmetic;
        internal SphereContactPrecisionReason?SpherePrecisionReason;
        internal bool RetainHighSpherePrecision;
        internal LogicalScalar ImpactImpulse;
        internal TerrainReactionImpulse FirstReaction;
        internal TerrainReactionImpulse SecondReaction;
        internal LogicalScalar MaximumPenetration{
            get{
                LogicalScalar Result=LogicalScalar.Zero;
                for(int Index=0;Index<this.PointCount;Index++){
                    if(this.Points[Index].Penetration>Result){Result=this.Points[Index].Penetration;}
                }
                return Result;
            }
        }
        internal LogicalScalar TotalNormalImpulse{
            get{
                LogicalScalar Result=this.ImpactImpulse;
                for(int Index=0;Index<this.PointCount;Index++){Result+=this.Points[Index].NormalImpulse;}
                return Result;
            }
        }
    }
    private sealed class ContactIsland{
        internal readonly List<CachedContact>Contacts=[];
        internal ExceptionDispatchInfo?Failure;
    }
    private sealed class PairKeyComparer:IComparer<(ulong First,ulong Second)>{
        internal static readonly PairKeyComparer Instance=new();
        public int Compare((ulong First,ulong Second)Left,(ulong First,ulong Second)Right){
            int Result=Left.First.CompareTo(Right.First);
            if(Result!=0){
                return Result;
            }else{
                return Left.Second.CompareTo(Right.Second);
            }
        }
    }
    private readonly record struct CcdContact(ulong First,ulong Second,PhysicsContactCandidate Contact,ulong StaticSweepMover=0,
        LogicalScalar?AppliedImpulse=null,LogicalQuaternion?ImpactRotation=null);
    private readonly record struct SphereMotion(Body Body,Logical.Vector3 Start,Logical.Vector3 Center,
        Logical.Vector3 Displacement,LogicalScalar StartTime,LogicalScalar Stop,PhysicsAabb Bounds,bool CanSweep,
        CcdContact?StaticContact,SphereArc?Arc){
        internal LogicalScalar TimeFromStart(LogicalScalar Time)=>Clamp(Time,this.StartTime,this.Stop)-this.StartTime;
        internal Logical.Vector3 OffsetAt(LogicalScalar Time)=>this.Displacement*this.TimeFromStart(Time);
        internal Logical.Vector3 CenterAt(LogicalScalar Time)=>this.Center+this.OffsetAt(Time);
        internal Logical.Vector3 ArmAt(LogicalScalar Time)=>this.Arc?.ArmAt(this.TimeFromStart(Time))??(this.Center-this.Start);
        internal Logical.Vector3 LocalCenterAt(LogicalScalar Time){
            if(this.Arc is{}Curve){
                return this.Start+this.OffsetAt(Time)+Curve.ArmAt(this.TimeFromStart(Time));
            }else{
                return this.CenterAt(Time);
            }
        }
        internal Logical.Vector3 LocalCenterVelocityAt(LogicalScalar Time,Logical.Vector3 PivotVelocity){
            if(this.Arc is{}Curve){
                return PivotVelocity+Logical.Vector3.Cross(Curve.Spin,this.ArmAt(Time));
            }else{
                return PivotVelocity;
            }
        }
        internal LogicalScalar MaxCenterRadius(LogicalScalar Start,LogicalScalar End){
            if(this.Arc is{}Curve){
                return Max(Length(this.Start+this.OffsetAt(Start)),Length(this.Start+this.OffsetAt(End)))+Length(Curve.LocalCenter);
            }else{
                return Max(Length(this.CenterAt(Start)),Length(this.CenterAt(End)));
            }
        }
        internal LogicalScalar ArcTravelOver(LogicalScalar Duration){
            if(this.Arc is{}Curve){
                return Length(Curve.Spin*Duration)*Length(Curve.LocalCenter);
            }else{
                return LogicalScalar.Zero;
            }
        }
    }
    private readonly record struct SphereArc(LogicalQuaternion Rotation,Logical.Vector3 Spin,LogicalScalar Seconds,
        Logical.Vector3 LocalCenter){
        internal Logical.Vector3 AngularTravel=>this.Spin*this.Seconds;
        internal LogicalQuaternion RotationAt(LogicalScalar Fraction){
            if(Fraction.IsZero){
                return this.Rotation;
            }else{
                return IntegrateRotation(this.Rotation,this.Spin,this.Seconds*Fraction);
            }
        }
        internal Logical.Vector3 ArmAt(LogicalScalar Fraction){
            if(this.RotationAt(Fraction).TryRotate(this.LocalCenter,out var Arm)){
                return Arm;
            }else{
                throw new OverflowException("The rotating collider center cannot be represented.");
            }
        }
    }
    private readonly record struct TerrainMotion(Body Cell,Logical.Vector3 Start,LogicalQuaternion Rotation,
        Logical.Vector3 Delta,LogicalScalar Stop,Logical.Vector3 Spin,LogicalScalar Turn,PhysicsAabb Bounds,FramePose Offset,
        PhysicsVelocity?PrescribedVelocity,bool IncludeCrossFrame){
        internal Logical.Vector3 PositionAt(LogicalScalar Time)=>this.Start+this.Delta*Min(Time,this.Stop);
        internal LogicalQuaternion RotationAt(LogicalScalar Time,LogicalScalar DeltaSeconds)=>IntegrateRotation(this.Rotation,this.Spin,Time*DeltaSeconds);
    }
    private readonly record struct PrescribedTerrainMotion(FramePose Frame,FramePose Offset,PhysicsVelocity Velocity);
    private readonly record struct KinematicTargetMotion(Logical.Vector3 Start,LogicalQuaternion StartRotation,
        Logical.Vector3 Target,LogicalQuaternion TargetRotation,Logical.Vector3 Spin);
    private const int DefaultTickRate=60;
    // 既存の60 Hzキャッシュと軌跡の演算値を維持する。
    private static readonly LogicalScalar DefaultDeltaSeconds=LogicalScalar.FromSingle(1f/DefaultTickRate);
    private static readonly Logical.Vector3 Gravity=new(0,LogicalScalar.FromSingle(-9.80665f),0);
    private static readonly LogicalScalar SleepLinearSquared=LogicalScalar.FromSingle(0.0001f);
    private static readonly LogicalScalar RestitutionVelocityThreshold=LogicalScalar.FromSingle(0.5f);
    private static readonly LogicalScalar PositionCorrection=LogicalScalar.FromSingle(0.8f);
    private static readonly LogicalScalar ContactSlop=LogicalScalar.FromSingle(0.0001f);
    private readonly SortedList<ulong,Body>Bodies=[];
    private readonly Dictionary<Entity,ulong>StableIdByEntity=[];
    private readonly Dictionary<ulong,(LogicalScalar ForceTravel,LogicalScalar TorqueMagnitude)>AdaptiveLoads=[];
    private readonly DeterministicAabbTree Broadphase=new();
    private readonly PhysicsNarrowPhase NarrowPhase=new();
    private readonly List<PhysicsContactCandidate>ContactScratch=[];
    private const int MeshContactCacheSlots=64;
    private const int MaximumCachedMeshContacts=48;
    private MeshContactCacheEntry?[]?MeshContactCache;
    private readonly record struct MeshContactKey(
        Logical.Vector3 QueryPosition,LogicalQuaternion QueryRotation,ColliderShape Shape,
        Logical.Vector3 Center,LogicalScalar Radius,LogicalScalar HalfHeight,LogicalScalar?WalkableCos,
        PhysicsShapeAsset Asset,Logical.Vector3 MeshPosition,LogicalQuaternion MeshRotation);
    private sealed class MeshContactCacheEntry{
        internal MeshContactKey Key;
        internal readonly List<PhysicsContactCandidate>Contacts=[];
    }
    private readonly List<PhysicsContactCandidate>PatchScratch=[];
    private const int SphereContactBatchCapacity=128;
    private readonly record struct SphereContactWork(Body First,Body Second,FixedSphereContact.Pair Geometry);
    private readonly List<(SphereContactWork Work,FixedSphereContact.LocalPair Geometry)>LocalSphereContactBatch=[];
    private readonly List<(SphereContactWork Work,SphereContactPrecisionReason Reason)>WideSphereContactBatch=[];
    private const int MaximumSpherePrecisionTransitions=16;
    private Queue<SphereContactPrecisionTransition>?SpherePrecisionTransitions;
    private ulong ContactBuildTick;
    internal IReadOnlyCollection<SphereContactPrecisionTransition>?RecordedSpherePrecisionTransitions=>this.SpherePrecisionTransitions;
    internal bool SpherePrecisionTransitionsTruncated{get;private set;}
    internal void EnableSpherePrecisionCapture()=>this.SpherePrecisionTransitions??=new(MaximumSpherePrecisionTransitions);
    private void ClearSpherePrecisionCapture(){
        this.SpherePrecisionTransitions?.Clear();
        this.SpherePrecisionTransitionsTruncated=false;
    }
    private readonly SortedList<(ulong First,ulong Second),CachedContact>ContactCache=new(PairKeyComparer.Instance);
    private readonly List<ulong>QueryCandidates=[];
    private readonly List<int>RotationalTerrainCandidates=[];
    private readonly List<SimulationCommand>CommittedCommands=[];
    private readonly List<PhysicsRayHit>SweepRayHits=[];
    private readonly List<PhysicsEvent>MutableEvents=[];
    private readonly List<(ulong First,ulong Second)>ContactRemovalScratch=[];
    private readonly List<CcdContact>CcdContacts=[];
    private readonly List<SphereMotion>SphereMotions=[];
    private readonly List<TerrainMotion>TerrainMotions=[];
    private readonly Dictionary<ulong,KinematicTargetMotion>KinematicTargets=[];
    private LogicalScalar KinematicTickDuration;
    private LogicalScalar KinematicElapsed;
    private readonly List<(int First,int Second)>SpherePairs=[];
    private readonly Dictionary<(ulong First,ulong Second),LogicalScalar>SolvedSpherePairs=[];
    private readonly HashSet<ulong>CacheValidationIds=[];
    internal int ContactWorkerLimit{get;private set;}
    internal ContactSolveExecution?LastContactSolve{get;private set;}
    private readonly List<CachedContact>SolvingContacts=[];
    private readonly Dictionary<Body,Body>ContactParents=[];
    private readonly Dictionary<Body,ContactIsland>ContactIslandByRoot=[];
    private readonly List<ContactIsland>ContactIslands=[];
    private readonly SortedDictionary<ulong,Body>BoundTerrain=[];
    private int TerrainReactionCaptureCount;
    private FrameDynamics?ActiveFrameDynamics;
    internal FrameDynamics?ConfiguredFrameDynamics=>this.ActiveFrameDynamics;
    private readonly List<PhysicsBondBreak>MutableBondBreaks=[];
    private readonly List<PhysicsBondStrain>MutableBondStrains=[];
    public DeterministicPhysicsWorld():this(Environment.ProcessorCount){}
    internal DeterministicPhysicsWorld(int MaximumContactWorkers)=>this.ConfigureContactWorkers(MaximumContactWorkers);
    internal void ConfigureContactWorkers(int MaximumContactWorkers){
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaximumContactWorkers);
        if(OperatingSystem.IsBrowser()){
            this.ContactWorkerLimit=1;
        }else{
            this.ContactWorkerLimit=MaximumContactWorkers;
        }
    }
    public int BodyCount=>this.Bodies.Count;
    public IReadOnlyList<PhysicsEvent>Events=>this.MutableEvents;
    /// <summary>直前のティックに切れた破壊可能オブジェクトのボンド（ADR-0078/M0113）。<see cref="Step"/> 後に破壊ソルバーが報告するか、再生したキャッシュフレームから復元する。次のティック開始時にクリアする。</summary>
    public IReadOnlyList<PhysicsBondBreak>BondBreaks=>this.MutableBondBreaks;
    /// <summary>
    /// 直前のティックに衝撃で内部ひずみが増加した破壊可能オブジェクトのボンドと、それぞれが保持する内部ひずみ（M0124）。<see cref="Step"/> 後に破壊ソルバーが報告するか、再生した
    /// キャッシュフレームから復元する。次のティック開始時にクリアする。
    /// </summary>
    public IReadOnlyList<PhysicsBondStrain>BondStrains=>this.MutableBondStrains;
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
        if(Result!=0){
            return Result;
        }else{
            return Left.Type.CompareTo(Right.Type);
        }
    }
    /// <summary><see cref="PhysicsEventType.BondBroken"/> イベントのペア ID。破壊可能オブジェクトの安定 ID とボンドから計算する FNV-1a ハッシュで、各ボンドのイベントを個別に順序付ける。</summary>
    public static ulong BondPairId(ulong RootStableId,int Bond){
        ulong Hash=14695981039346656037UL;
        Hash=(Hash^RootStableId)*1099511628211UL;
        Hash=(Hash^0xb0dUL)*1099511628211UL;
        return(Hash^(ulong)(uint)Bond)*1099511628211UL;
    }
    public PhysicsCommands Commands{get;}=new();
    public PhysicsShapeCatalog Shapes{get;}=new();
    public Logical.Vector3 DomainOrigin{get;set;}=Logical.Vector3.Zero;
    /// <summary>次のステップで使う局所参照系の運動。null は慣性系として扱う従来の設定。</summary>
    public void ConfigureFrameDynamics(FrameDynamics?Dynamics){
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
        if(Woke){this.MutableEvents.Sort(static(Left,Right)=>PhysicsEvent.Compare(Left,Right));}
    }
    public PhysicsUpdateStatus Upsert(in PhysicsBodyDescription Description){
        PhysicsUpdateStatus Status=this.ValidateAndCalculateBounds(Description,out PhysicsAabb Bounds,out PhysicsShapeAsset?Asset);
        if(Status!=PhysicsUpdateStatus.Success){return Status;}
        if(this.StableIdByEntity.TryGetValue(Description.Entity,out ulong OldStableId)&&OldStableId!=Description.StableId){
            this.Remove(Description.Entity);
        }
        if(this.Bodies.TryGetValue(Description.StableId,out Body?Body)){
            if(Body.Entity!=Description.Entity){return PhysicsUpdateStatus.InvalidInput;}
            this.DetachTerrainCell(Body);
            if(Description.RigidBody is not{MotionType:PhysicsMotionType.Dynamic}||!CanAccumulateAngularImpulse(Description.Collider.Shape)){
                this.DetachOwnedTerrain(Body);
            }else if(Body.AttachedTerrain is{}Cells){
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
        }else{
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
        ReferenceFrameId TerrainFrame,ReferenceFrameId DomainFrame,Entity?ReactionBody){
        if(Terrain.Collider.Shape!=ColliderShape.StaticTriangleMesh||Terrain.RigidBody!=null){
            return PhysicsUpdateStatus.InvalidInput;
        }
        Body?Owner=null;
        if(ReactionBody is{}Receiver&&(Receiver==Terrain.Entity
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
    internal PhysicsUpdateStatus Synchronize(in PhysicsBodyDescription Description,uint SnapshotRevision=0)=>
        this.Synchronize(Description,UpdateKinematicPose:false,SnapshotRevision:SnapshotRevision);
    private PhysicsUpdateStatus Synchronize(in PhysicsBodyDescription Description,bool UpdateKinematicPose,uint SnapshotRevision=0){
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        if(!UpdateKinematicPose&&SnapshotRevision==0&&this.IsUnchangedPlacedStaticMesh(Description)){
            return PhysicsUpdateStatus.Success;
        }
#endif
        PhysicsUpdateStatus Status=this.ValidateAndCalculateBounds(Description,out PhysicsAabb Bounds,out PhysicsShapeAsset?Asset);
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
        PhysicsMotionType?PreviousMotionType=Body.RigidBody?.MotionType;
        PhysicsMotionType?CurrentMotionType=Description.RigidBody?.MotionType;
        if(CurrentMotionType!=PhysicsMotionType.Dynamic||!CanAccumulateAngularImpulse(Description.Collider.Shape)){
            this.DetachOwnedTerrain(Body);
        }else if(Body.AttachedTerrain is{}Cells&&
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
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
    private bool IsUnchangedPlacedStaticMesh(in PhysicsBodyDescription Description){
        var Incoming=Description.Collider;
        if(Incoming.Shape!=ColliderShape.StaticTriangleMesh||Description.RigidBody.HasValue
            ||Description.Position!=default||Description.Rotation!=LogicalQuaternion.Identity
            ||!this.Bodies.TryGetValue(Description.StableId,out var Body)||Body.Entity!=Description.Entity
            ||Body.RigidBody.HasValue||Body.Faulted||Body.IsSleeping||Body.SleepTicks!=0
            ||Body.IsSynchronizedTerrain||Body.TerrainOwner is not null||Body.AttachedTerrain is not null
            ||Body.Position!=default||Body.Rotation!=LogicalQuaternion.Identity
            ||Body.DeferredLinearImpulse!=default||Body.DeferredAngularImpulse!=default){
            return false;
        }
        // 既に検証済みの同一ボディ。カタログから除去・交換された形状は通常の同期へ戻す。
        ref readonly var Registered=ref Body.Collider;
        return Incoming.Shape==Registered.Shape&&Incoming.Asset==Registered.Asset
            &&Incoming.Center==Registered.Center&&Incoming.HalfExtents==Registered.HalfExtents
            &&Incoming.Radius==Registered.Radius&&Incoming.HalfHeight==Registered.HalfHeight
            &&Incoming.Material.Friction==Registered.Material.Friction&&Incoming.Material.Restitution==Registered.Material.Restitution
            &&Incoming.Layer==Registered.Layer&&Incoming.CollidesWith==Registered.CollidesWith&&Incoming.IsTrigger==Registered.IsTrigger
            &&Description.Velocity.Linear==Body.Velocity.Linear&&Description.Velocity.Angular==Body.Velocity.Angular
            &&Incoming.Asset is{}Id&&this.Shapes.TryGet(Id,out var Asset)&&ReferenceEquals(Asset,Body.Asset);
    }
#endif
    internal bool TryTransferRigidBody(Entity Entity,DeterministicPhysicsWorld Target,
        ReferenceFrameSnapshot Frames,ReferenceFrameId SourceFrame,ReferenceFrameId TargetFrame,
        out PhysicsBodyState State,out string Error){
        State=default;
        if(ReferenceEquals(this,Target)||!this.StableIdByEntity.TryGetValue(Entity,out ulong Id)
            ||!this.Bodies.TryGetValue(Id,out var Body)||Body.Faulted
            ||Body.RigidBody is not{MotionType:PhysicsMotionType.Dynamic or PhysicsMotionType.Kinematic}RigidBody){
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
        bool Convert(in PhysicsBodyState Sample,out PhysicsBodyState Result){
            if(Moving){
                return Sample.TryExpressInMovingFrame(Frames,SourceFrame,TargetFrame,out Result);
            }else{
                return Sample.TryExpressInFrame(Frames,SourceFrame,TargetFrame,out Result);
            }
        }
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
        Target.Bodies.Add(Id,new Body(Description,Asset){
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
        if(!this.StableIdByEntity.Remove(Entity,out ulong StableId)){return false;}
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
        if(Cell.TerrainOwner is not{}Owner){return;}
        Cell.TerrainOwner=null;
        this.BoundTerrain.Remove(Cell.StableId);
        var Cells=Owner.AttachedTerrain!;
        Cells.Remove(Cell);
        if(Cells.Count==0){Owner.AttachedTerrain=null;}
        this.RemoveContactsFor(Cell.StableId);
    }
    private void DetachOwnedTerrain(Body Owner){
        if(Owner.AttachedTerrain is not{}Cells){return;}
        Owner.AttachedTerrain=null;
        foreach(var Cell in Cells){
            Cell.TerrainOwner=null;
            this.BoundTerrain.Remove(Cell.StableId);
            this.RemoveContactsFor(Cell.StableId);
        }
    }
    public void Clear(){
        this.ConfigureDistanceJoints([]);
        this.ClearSpherePrecisionCapture();
        this.Bodies.Clear();
        this.TerrainReactionCaptureCount=0;
        this.BoundTerrain.Clear();
        this.MeshContactCache=null;
        this.NarrowPhase.ClearQueryCaches();
        this.StableIdByEntity.Clear();
        this.Broadphase.Clear();
        this.ContactCache.Clear();
        this.CcdContacts.Clear();
        this.MutableEvents.Clear();
        this.MutableBondBreaks.Clear();
        this.MutableBondStrains.Clear();
        this.LastCompletedStep=null;
        this.LastContactSolve=null;
    }
    internal void Reset(ulong Tick){
        this.ClearSpherePrecisionCapture();
        this.MutableEvents.Clear();
        this.MutableBondBreaks.Clear();
        this.MutableBondStrains.Clear();
        foreach(KeyValuePair<ulong,Body>Pair in this.Bodies){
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
        this.LastContactSolve=null;
    }
    public void Step(ulong Tick)=>this.Step(Tick,DefaultTickRate);
    internal CompletedPhysicsStep?LastCompletedStep{get;private set;}
    private ulong?PendingContactEventTick;
    /// <summary>指定した毎秒ティック数で、1ティック分の剛体シミュレーションを進める。</summary>
    public void Step(ulong Tick,int TickRate)=>this.Step(Tick,TickRate,1);
    /// <summary>形状の大きさと予測移動量に応じてサブステップ数を選び、固定ティックを進める。</summary>
    /// <returns>このティックで実際に実行したサブステップ数。</returns>
    public int StepAdaptive(ulong Tick,int TickRate,int MinimumSubsteps,int MaximumSubsteps)=>
        this.StepAdaptive(Tick,TickRate,MinimumSubsteps,MaximumSubsteps,false);
    internal int StepAdaptive(ulong Tick,int TickRate,int MinimumSubsteps,int MaximumSubsteps,bool DeferFinalContactEvents){
        var Count=this.GetStepSubstepCount(Tick,TickRate,MinimumSubsteps,MaximumSubsteps);
        this.Step(Tick,TickRate,Count,DeferFinalContactEvents);
        return Count;
    }
    internal int GetStepSubstepCount(ulong Tick,int TickRate,int MinimumSubsteps,int MaximumSubsteps){
        ValidateSubsteps(MinimumSubsteps);
        ValidateSubsteps(MaximumSubsteps);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaximumSubsteps,MinimumSubsteps);
        var Duration=StepDuration(TickRate);
        int Count;
        if(MinimumSubsteps==MaximumSubsteps){
            Count=MinimumSubsteps;
        }else{
            Count=this.SelectAdaptiveSubsteps(Tick,Duration,MinimumSubsteps,MaximumSubsteps);
        }
        while(Count>MinimumSubsteps&&!TrySubstepDurations(Duration,Count,out _,out _)){Count/=2;}
        return Count;
    }
    private int SelectAdaptiveSubsteps(ulong Tick,LogicalScalar Duration,int Minimum,int Maximum){
        var Size=LogicalScalar.MaxValue;
        LogicalScalar Largest=default,SecondLargest=default;
        try{
            foreach(var Pending in this.Commands.Pending){
                var Command=Pending.Payload;
                if(Command.TargetTick!=Tick||Command.Type==PhysicsCommandType.Sleep
                    ||!this.StableIdByEntity.TryGetValue(Command.Entity,out var Id)
                    ||this.Bodies[Id].RigidBody is not{}RigidBody){continue;}
                if(Command.Type is not(PhysicsCommandType.Force or PhysicsCommandType.Torque)){return Maximum;}
                if(RigidBody.MotionType!=PhysicsMotionType.Dynamic){continue;}
                this.AdaptiveLoads.TryGetValue(Id,out var Load);
                if(Command.Type==PhysicsCommandType.Force){
                    // 全ティック分の速度変化をティックの先頭で適用するものとして上から見積もる。
                    Load.ForceTravel+=Length((Command.Vector/RigidBody.Mass)*Duration)*Duration;
                }else{
                    Load.TorqueMagnitude+=Length(Command.Vector);
                }
                this.AdaptiveLoads[Id]=Load;
            }
            foreach(var Body in this.Bodies.Values){
                if(Body.Faulted){continue;}
                var Shape=Body.Collider;
                PhysicsAabb?AssetBounds;
                if(Body.Asset is{Kind:not PhysicsShapeAssetKind.StaticTriangleMesh}Asset){
                    AssetBounds=Asset.Bounds;
                }else{
                    AssetBounds=null;
                }
                Logical.Vector3 HalfExtent;
                switch(Shape.Shape){
                    case ColliderShape.Box:
                        HalfExtent=Shape.HalfExtents;
                        break;
                    case ColliderShape.Sphere:
                        HalfExtent=new(Shape.Radius,Shape.Radius,Shape.Radius);
                        break;
                    case ColliderShape.Capsule:
                        HalfExtent=new(Shape.Radius,Shape.HalfHeight+Shape.Radius,Shape.Radius);
                        break;
                    default:{
                        HalfExtent=default;
                        if(AssetBounds is{}Bounds){
                            HalfExtent=(Bounds.Max-Bounds.Min)/2;
                        }
                        break;
                    }
                }
                var BodySize=Min(HalfExtent.R,Min(HalfExtent.U,HalfExtent.F));
                if(BodySize>LogicalScalar.Zero){Size=Min(Size,BodySize);}
                if(Body.PrescribedTerrain.HasValue){return Maximum;}
                if(Body.RigidBody is not{}RigidBody){continue;}
                var WillApplyLoad=this.AdaptiveLoads.TryGetValue(Body.StableId,out var Load);
                // A queued wake is consumed before the first integration, so predict that motion now.
                if(Body.IsSleeping&&!(RigidBody.MotionType==PhysicsMotionType.Dynamic&&(Body.WakeRequested||WillApplyLoad))){continue;}
                if(this.ActiveFrameDynamics is{}Frame&&Frame!=default){return Maximum;}
                var Travel=Length(Body.Velocity.Linear*Duration)+Load.ForceTravel;
                if(RigidBody.MotionType==PhysicsMotionType.Dynamic){
                    Travel+=Length((Gravity*RigidBody.GravityFactor)*Duration)*Duration;
                }
                if(Body.Velocity.Angular!=default||!Load.TorqueMagnitude.IsZero){
                    // Asset bounds are relative to the collider origin, which can differ from the rotation pivot.
                    LogicalScalar Arm;
                    if(AssetBounds is{}LocalBounds){
                        Arm=BoundsRadius(new(LocalBounds.Min+Shape.Center,LocalBounds.Max+Shape.Center));
                    }else{
                        Arm=Length(Shape.Center);
                    }
                    // A centered sphere has no angular sweep; its offset can still move the surface.
                    if(AssetBounds is null&&Shape.Shape!=ColliderShape.Sphere){Arm+=Length(HalfExtent);}
                    var AngularTravel=Length(Body.Velocity.Angular*Duration);
                    if(!Load.TorqueMagnitude.IsZero){
                        if(Body.DeferredAngularImpulse!=default){return Maximum;}
                        var MinimumInertia=MinimumAdaptiveInertia(Body,RigidBody.Mass);
                        if(MinimumInertia<=LogicalScalar.Zero){return Maximum;}
                        // 最小の主慣性で割れば姿勢によらない角加速度の上限になる。
                        AngularTravel+=Load.TorqueMagnitude/MinimumInertia*Duration*Duration;
                        if(Shape.Shape==ColliderShape.Sphere){Arm+=Shape.Radius;}
                    }
                    Travel+=AngularTravel*Arm;
                }
                if(Travel>=Largest){SecondLargest=Largest;Largest=Travel;}else if(Travel>SecondLargest){SecondLargest=Travel;}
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
        }finally{
            this.AdaptiveLoads.Clear();
        }
    }
    private static LogicalScalar MinimumAdaptiveInertia(Body Body,LogicalScalar Mass){
        if(Body.Collider.Shape==ColliderShape.Sphere){
            if(TryGetSphereInertiaFactors(Body,out var Factors)&&Factors.U==LogicalScalar.One&&Factors.F==LogicalScalar.One){
                return Factors.R;
            }else{
                return LogicalScalar.Zero;
            }
        }
        var Inertia=CalculateInertia(Body,Mass);
        return Min(Inertia.R,Min(Inertia.U,Inertia.F));
    }
    /// <summary>固定ティックを2の累乗個（1～64）のサブステップに分けて進める。</summary>
    public void Step(ulong Tick,int TickRate,int Substeps)=>this.Step(Tick,TickRate,Substeps,false);
    internal void Step(ulong Tick,int TickRate,int Substeps,bool DeferFinalContactEvents){
        var Step=this.BeginStep(Tick,TickRate,Substeps);
        try{
            for(int Index=0;Index<Substeps;Index++){
                bool Last=Index==Substeps-1;
                LogicalScalar Seconds;
                if(Last){
                    Seconds=Step.LastSubstepSeconds;
                }else{
                    Seconds=Step.SubstepSeconds;
                }
                if(this.AdvanceSubstepMotion(Tick,Seconds,First:Index==0,Last:Last,TrackCrossFrameSpheres:false)){
                    this.ResolveSphereSweeps(Tick,Seconds);
                }
                this.FinishSubstep(Tick,Seconds,Last,DeferContactEvents:Last&&DeferFinalContactEvents);
            }
        }finally{this.EndStepCommands();}
        this.CompleteStep(Step,DeferFinalContactEvents);
    }
    internal CompletedPhysicsStep BeginStep(ulong Tick,int TickRate,int Substeps){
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
        this.LastContactSolve=null;
        this.KinematicTickDuration=DeltaSeconds;
        this.KinematicElapsed=LogicalScalar.Zero;
        return new(Tick,TickRate,Substeps,SubstepSeconds,LastSubstepSeconds);
    }
    internal void EndStepCommands(){
        this.CommittedCommands.Clear();
        this.KinematicTargets.Clear();
    }
    internal void CompleteStep(CompletedPhysicsStep Step,bool DeferFinalContactEvents){
        if(DeferFinalContactEvents){this.PendingContactEventTick=Step.Tick;}else if(this.MutableEvents.Count>1){
            this.MutableEvents.Sort(static(Left,Right)=>PhysicsEvent.Compare(Left,Right));
        }
        this.LastCompletedStep=Step;
    }
    internal void FinishCoupledContactEvents(){
        if(this.PendingContactEventTick is not{}Tick){return;}
        this.PendingContactEventTick=null;
        this.PublishContactEvents(Tick);
        this.MutableEvents.Sort(static(Left,Right)=>PhysicsEvent.Compare(Left,Right));
    }
    internal static LogicalScalar StepDuration(int TickRate){
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(TickRate);
        LogicalScalar Duration;
        if(TickRate==DefaultTickRate){
            Duration=DefaultDeltaSeconds;
        }else{
            Duration=LogicalScalar.FromRatio(1,TickRate);
        }
        if(Duration.IsZero){throw new ArgumentOutOfRangeException(nameof(TickRate),"The step duration rounds to zero at the current logical precision.");}
        return Duration;
    }
    private static bool TrySubstepDurations(LogicalScalar Duration,int Count,out LogicalScalar Step,out LogicalScalar Last){
        if(Count==1){
            Step=Duration;
        }else{
            Step=Duration*LogicalScalar.FromRatio(1,Count);
        }
        Last=Duration;
        for(int Index=1;Index<Count;Index++){Last-=Step;}
        return Step>LogicalScalar.Zero&&Last>LogicalScalar.Zero;
    }
    private const int MaximumSubsteps=64;
    internal static void ValidateSubsteps(int Substeps){
        if(Substeps>MaximumSubsteps||!System.Numerics.BitOperations.IsPow2(Substeps)){
            throw new ArgumentOutOfRangeException(nameof(Substeps),"Substeps must be a power of two from 1 to 64.");
        }
    }
    internal bool HasCrossFrameSphereCcd{
        get{
            foreach(var Body in this.Bodies.Values){
                if(!Body.Faulted&&Body.Collider.Shape==ColliderShape.Sphere&&!Body.Collider.IsTrigger
                    &&Body.RigidBody is{MotionType:PhysicsMotionType.Dynamic,Ccd:PhysicsCcdMode.ContinuousStatic or PhysicsCcdMode.ContinuousDynamic}){return true;}
            }
            return false;
        }
    }
    internal bool AdvanceSubstepMotion(ulong Tick,LogicalScalar DeltaSeconds,bool First,bool Last,bool TrackCrossFrameSpheres){
        this.CcdContacts.Clear();
        bool CaptureReactions=this.TerrainReactionCaptureCount>0;
        for(int ContactIndex=0;ContactIndex<this.ContactCache.Count;ContactIndex++){
            CachedContact Contact=this.ContactCache.Values[ContactIndex];
            Contact.WasActive=Contact.Active;
            Contact.Active=false;
            Contact.SolvedAtImpact=false;
            Contact.PreparedForVelocity=false;
            Contact.CapturedTerrainReaction=false;
            Contact.ImpactImpulse=LogicalScalar.Zero;
            if(CaptureReactions){Contact.FirstReaction=Contact.SecondReaction=default;}
        }
        this.ApplyCommands(Tick,DeltaSeconds,First);
        this.KinematicElapsed+=DeltaSeconds;
        var HasSphereCcd=false;
        for(int BodyIndex=0;BodyIndex<this.Bodies.Count;BodyIndex++){
            Body Body=this.Bodies.Values[BodyIndex];
            HasSphereCcd|=!Body.Faulted&&Body.Collider.Shape==ColliderShape.Sphere
                &&Body.RigidBody is{MotionType:PhysicsMotionType.Dynamic}Moving
                &&(Moving.Ccd==PhysicsCcdMode.ContinuousDynamic||Moving.Ccd==PhysicsCcdMode.ContinuousStatic
                    &&(Body.Collider.Center!=default||this.KinematicTargets.Count>0));
            if(!Body.WakeRequested){continue;}
            Body.WakeRequested=false;
            if(IsDynamic(Body)&&Body.IsSleeping){Wake(Body,Tick,this.MutableEvents);}
        }
        this.SphereMotions.Clear();
        this.TerrainMotions.Clear();
        for(int BodyIndex=0;BodyIndex<this.Bodies.Count;BodyIndex++){
            Body Body=this.Bodies.Values[BodyIndex];
            var StationaryRoute=TrackCrossFrameSpheres&&IsRoutedTerrain(Body)
                &&Body.Velocity.Linear==default&&Body.Velocity.Angular==default;
            if(!Body.Faulted&&this.KinematicTargets.Count>0&&this.KinematicTargets.TryGetValue(Body.StableId,out var Target)){
                this.AdvanceKinematicTarget(Body,Target,Tick,DeltaSeconds,Last,HasSphereCcd||TrackCrossFrameSpheres);
            }else if(!Body.Faulted&&Body.PrescribedTerrain is{}Motion){
                this.AdvancePrescribedTerrain(Body,Motion,Tick,DeltaSeconds,
                    HasSphereCcd||TrackCrossFrameSpheres&&IsRoutedTerrain(Body),Last);
            }else if((HasSphereCcd||StationaryRoute)&&!Body.Faulted&&Body.IsSynchronizedTerrain&&Body.TerrainOwner==null){
                try{
                    this.RecordTerrainMotion(Body,Body.Position,Body.Rotation,default,LogicalScalar.One,
                        default,default,FramePose.Identity,Body.Velocity,StationaryRoute);
                }catch(OverflowException){this.FaultBody(Body,Tick,PhysicsFaultType.NumericOverflow);}
            }
            if(Body.Faulted||Body.RigidBody is not{MotionType:PhysicsMotionType.Dynamic}RigidBody){continue;}
            bool TrackSphere=(HasSphereCcd||TrackCrossFrameSpheres)&&Body.Collider.Shape==ColliderShape.Sphere&&!Body.Collider.IsTrigger;
            if(Body.IsSleeping){
                if(TrackSphere){this.RecordSphereMotion(Body,Body.Position,Body.Rotation,Logical.Vector3.Zero,LogicalScalar.One);}
                if(HasSphereCcd&&Body.AttachedTerrain is{}SleepingCells){
                    try{this.RecordTerrainMotions(Body,SleepingCells,Body.Position,Body.Rotation,default,LogicalScalar.One,DeltaSeconds);}catch(OverflowException){this.FaultBody(Body,Tick,PhysicsFaultType.NumericOverflow);}
                }
                continue;
            }
            Logical.Vector3 PreviousPosition=Body.Position;
            LogicalQuaternion PreviousRotation=Body.Rotation;
            PhysicsVelocity PreviousVelocity=Body.Velocity;
            try{
                Logical.Vector3 Acceleration=Gravity*RigidBody.GravityFactor;
                if(this.ActiveFrameDynamics is{}Frame){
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
                Body.Velocity.Linear=AdvanceLinearVelocity(Body.Velocity.Linear,Acceleration,DeltaSeconds);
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
                Body.Position=this.IntegratePositionWithCcd(Body,PreviousPosition,Body.Position+Displacement,DeltaSeconds,out var Stop,out var StaticContact);
                Body.Rotation=IntegrateRotation(Body.Rotation,Body.Velocity.Angular,DeltaSeconds);
                this.Broadphase.Upsert(Body.StableId,this.CalculateBounds(Body));
                if(TrackSphere){this.RecordSphereMotion(Body,PreviousPosition,PreviousRotation,Displacement,Stop,StaticContact,DeltaSeconds);}
                if(HasSphereCcd&&Body.AttachedTerrain is{}Cells){
                    this.RecordTerrainMotions(Body,Cells,PreviousPosition,PreviousRotation,Displacement,Stop,DeltaSeconds);
                }
            }catch(OverflowException){
                Body.Position=PreviousPosition;
                Body.Rotation=PreviousRotation;
                Body.Velocity=PreviousVelocity;
                this.FaultBody(Body,Tick,PhysicsFaultType.NumericOverflow);
            }
        }
        return HasSphereCcd;
    }
    internal void FinishSubstep(ulong Tick,LogicalScalar DeltaSeconds,bool Last,bool DeferContactEvents){
        this.SolveDistanceJoints(Tick,DeltaSeconds);
        this.UpdateBoundTerrainPoses(Tick);
        this.ContactBuildTick=Tick;
        this.BuildContacts(TrySphereDemotion:Last);
        this.SolveContacts(Tick,DeltaSeconds);
        if(this.TerrainReactionCaptureCount>0){
            foreach(var Contact in this.ContactCache.Values){
                Contact.CapturedTerrainReaction=Contact.First.TerrainReactionOrigin.HasValue||Contact.Second.TerrainReactionOrigin.HasValue;
                AccumulateTerrainReactions(Contact);
            }
        }
        this.UpdateBoundTerrainPoses(Tick);
        if(!DeferContactEvents){this.PublishContactEvents(Tick);}
        for(int BodyIndex=0;BodyIndex<this.Bodies.Count;BodyIndex++){
            Body Body=this.Bodies.Values[BodyIndex];
            if(Last&&!Body.Faulted&&Body.RigidBody is{MotionType:PhysicsMotionType.Dynamic}){this.UpdateSleep(Body,Tick);}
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
                    Spin,Length(Spin)*Seconds,Motion.Offset,Motion.Velocity,IsRoutedTerrain(Cell));
            }
            this.Broadphase.Upsert(Cell.StableId,Bounds);
            Cell.Position=Position;
            Cell.Rotation=Rotation;
            Cell.Velocity=Velocity;
            if(Last){
                Cell.PrescribedTerrain=null;
            }else{
                Cell.PrescribedTerrain=Motion with{Frame=Frame};
            }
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
    private void AdvanceKinematicTarget(Body Body,in KinematicTargetMotion Target,ulong Tick,LogicalScalar Seconds,bool Last,bool Sweep){
        try{
            var Fraction=this.KinematicElapsed/this.KinematicTickDuration;
            Logical.Vector3 Position;
            if(Last){
                Position=Target.Target;
            }else{
                Position=Target.Start+(Target.Target-Target.Start)*Fraction;
            }
            var Spin=Target.Spin;
            LogicalQuaternion Rotation;
            if(Last){
                Rotation=Target.TargetRotation;
            }else{
                Rotation=IntegrateRotation(Target.StartRotation,Spin,this.KinematicElapsed);
            }
            var Bounds=this.CalculateBounds(Body,Position,Rotation);
            if(Sweep){
                var Delta=Position-Body.Position;
                var Velocity=new PhysicsVelocity{Linear=Delta/Seconds,Angular=Spin};
                this.RecordTerrainMotion(Body,Body.Position,Body.Rotation,Delta,LogicalScalar.One,
                    Spin,Length(Spin)*Seconds,FramePose.Identity,Velocity,IncludeCrossFrame:true);
            }
            this.Broadphase.Upsert(Body.StableId,Bounds);
            Body.Position=Position;
            Body.Rotation=Rotation;
        }catch(OverflowException){this.FaultBody(Body,Tick,PhysicsFaultType.NumericOverflow);}
    }
    private void RecordTerrainMotions(Body Owner,HashSet<Body>Cells,Logical.Vector3 Start,LogicalQuaternion Rotation,
        Logical.Vector3 Delta,LogicalScalar Stop,LogicalScalar DeltaSeconds){
        var Spin=Owner.Velocity.Angular;
        var Angle=Length(Spin)*DeltaSeconds;
        foreach(var Cell in Cells){
            this.RecordTerrainMotion(Cell,Start,Rotation,Delta,Stop,Spin,Angle,Cell.TerrainOffset,null);
        }
    }
    private void RecordTerrainMotion(Body Cell,Logical.Vector3 Start,LogicalQuaternion Rotation,Logical.Vector3 Delta,
        LogicalScalar Stop,Logical.Vector3 Spin,LogicalScalar Angle,in FramePose Offset,PhysicsVelocity?PrescribedVelocity,
        bool IncludeCrossFrame=false){
        if(Cell.Faulted||Cell.Collider.IsTrigger){return;}
        var Turn=LogicalScalar.Zero;
        if(!Angle.IsZero){
            var Reach=Cell.Collider.Shape switch{
                ColliderShape.Sphere=>Length(Cell.Collider.Center)+Cell.Collider.Radius,
                ColliderShape.Box=>Length(Cell.Collider.Center)+Length(Cell.Collider.HalfExtents),
                _=>BoundsRadius(Cell.Asset!.Bounds)
            };
            Turn=Angle*(Length(Offset.Position)+Reach);
        }
        var Margin=Turn+PhysicsNarrowPhase.TriangleHalfThickness+ContactSlop;
        var Padding=new Logical.Vector3(Margin,Margin,Margin);
        var AtStart=this.CalculateBounds(Cell);
        var Translation=Delta*Stop;
        var Swept=Combine(AtStart,new(AtStart.Min+Translation,AtStart.Max+Translation));
        this.TerrainMotions.Add(new(Cell,Start,Rotation,Delta,Stop,Spin,Turn,new(Swept.Min-Padding,Swept.Max+Padding),Offset,PrescribedVelocity,IncludeCrossFrame));
    }
    public PhysicsQueryResult Raycast(in PhysicsRay Ray,PhysicsLayerMask Layers,List<PhysicsRayHit>Results){
        ArgumentNullException.ThrowIfNull(Results);
        if(Ray.MaxDistance<LogicalScalar.Zero||Ray.Direction.LengthSquared.IsZero){
            return new PhysicsQueryResult(PhysicsQueryStatus.InvalidInput,0);
        }
        int Start=Results.Count;
        try{
            Logical.Vector3 End=Ray.Origin+Ray.Direction*Ray.MaxDistance;
            PhysicsAabb RayBounds=new(
                new Logical.Vector3(Min(Ray.Origin.R,End.R),Min(Ray.Origin.U,End.U),Min(Ray.Origin.F,End.F)),
                new Logical.Vector3(Max(Ray.Origin.R,End.R),Max(Ray.Origin.U,End.U),Max(Ray.Origin.F,End.F)));
            this.QueryCandidates.Clear();
#if CGE_BROWSER_ECS_PROFILING
            var BroadphaseStarted=Browser.BrowserFrameProfile.StartPhysicsDetail();
#endif
            this.Broadphase.Query(RayBounds,this.QueryCandidates);
#if CGE_BROWSER_ECS_PROFILING
            Browser.BrowserFrameProfile.RecordPhysicsDetail("Raycast.BodyBvh",BroadphaseStarted);
            Browser.BrowserFrameProfile.RecordPhysicsEvent("Raycast.BodyCandidates",this.QueryCandidates.Count);
#endif
            PhysicsShapeAsset.MeshRayFilter.DirectionCache DirectionCache=default;
            foreach(ulong StableId in this.QueryCandidates){
                Body Body=this.Bodies[StableId];
                if(!Layers.Contains(Body.Collider.Layer)){continue;}
                if(Body.Collider.Shape==ColliderShape.StaticTriangleMesh){
                    // 三角形メッシュは外接ボックスではなく、三角形そのものに当てる(坂や穴のある形でも正確)。
                    if(!Body.Faulted&&this.NarrowPhase.TryRaycastMesh(Ray,this.CreateShape(Body),ref DirectionCache,
                        out LogicalScalar MeshDistance,out Logical.Vector3 MeshNormal)){
                        Results.Add(new PhysicsRayHit(Body.Entity,StableId,MeshDistance,Ray.Origin+Ray.Direction*MeshDistance,MeshNormal));
                    }
                    continue;
                }
                if(TryRayAabb(Ray,CalculateBounds(Body),out LogicalScalar Distance,out Logical.Vector3 Normal)){
                    Results.Add(new PhysicsRayHit(Body.Entity,StableId,Distance,Ray.Origin+Ray.Direction*Distance,Normal));
                }
            }
#if CGE_BROWSER_ECS_PROFILING
            if(DirectionCache.Reused>0){Browser.BrowserFrameProfile.RecordPhysicsEvent("Raycast.MeshDirectionReuse",DirectionCache.Reused);}
#endif
            Results.Sort(Start,Results.Count-Start,PhysicsRayHitComparer.Instance);
            return new PhysicsQueryResult(PhysicsQueryStatus.Success,Results.Count-Start);
        }catch(OverflowException){
            Results.RemoveRange(Start,Results.Count-Start);
            return new PhysicsQueryResult(PhysicsQueryStatus.NumericOverflow,0);
        }
    }
    public PhysicsQueryResult Sweep(in Collider Shape,in Logical.Vector3 Origin,in Logical.Vector3 Direction,LogicalScalar Distance,PhysicsLayerMask Layers,List<PhysicsSweepHit>Results){
        ArgumentNullException.ThrowIfNull(Results);
        if(Distance<LogicalScalar.Zero||Direction.LengthSquared.IsZero||Shape.Shape==ColliderShape.StaticTriangleMesh){
            return new PhysicsQueryResult(PhysicsQueryStatus.InvalidInput,0);
        }
        int Start=Results.Count;
        Logical.Vector3 HalfExtents=ShapeHalfExtents(Shape);
        PhysicsRay Ray=new(Origin,Direction,Distance);
        this.SweepRayHits.Clear();
        PhysicsQueryResult RayResult=this.Raycast(Ray,Layers,this.SweepRayHits);
        if(RayResult.Status!=PhysicsQueryStatus.Success){return new PhysicsQueryResult(RayResult.Status,0);}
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
    public PhysicsQueryResult CollectContacts(in Collider Shape,in Logical.Vector3 Position,in LogicalQuaternion Rotation,PhysicsLayerMask Layers,List<PhysicsShapeContact>Results)=>
        this.CollectContacts(Shape,Position,Rotation,Layers,Results,null);
    internal PhysicsQueryResult CollectContacts(in Collider Shape,in Logical.Vector3 Position,in LogicalQuaternion Rotation,PhysicsLayerMask Layers,
        List<PhysicsShapeContact>Results,LogicalScalar?WalkableCos){
        ArgumentNullException.ThrowIfNull(Results);
        if(Shape.Shape is not(ColliderShape.Sphere or ColliderShape.Capsule)||Shape.Radius<=LogicalScalar.Zero||Shape.HalfHeight<LogicalScalar.Zero){
            return new PhysicsQueryResult(PhysicsQueryStatus.InvalidInput,0);
        }
        int Start=Results.Count;
        try{
            PhysicsCollisionShape Query=new(Shape,Position,Rotation,null);
            PhysicsAabb Bounds=this.NarrowPhase.CalculateBounds(Query);
            this.QueryCandidates.Clear();
            this.Broadphase.Query(Bounds,this.QueryCandidates);
            this.QueryCandidates.Sort();
            foreach(ulong StableId in this.QueryCandidates){
                Body Body=this.Bodies[StableId];
                if(Body.Faulted||!Layers.Contains(Body.Collider.Layer)||Body.Collider.IsTrigger){continue;}
                PhysicsCollisionShape Target=this.CreateShape(Body);
                if(Body.Collider.Shape==ColliderShape.StaticTriangleMesh){
                    foreach(PhysicsContactCandidate Contact in this.GetMeshQueryContacts(Query,Bounds,Target,WalkableCos)){
                        var 面の法線=Contact.SurfaceNormal;
                        if(面の法線.LengthSquared.IsZero){
                            面の法線=-Contact.Normal;
                        }
                        Results.Add(new PhysicsShapeContact(Body.Entity,StableId,Contact.Position,Contact.Normal,Contact.Penetration,
                            面の法線)
#if CGE_BROWSER_ECS_PROFILING
                            { SourceCollider=Body.Collider.Asset,SourceTriangle=Contact.FeatureId }
#endif
                            );
                    }
                }else if(this.NarrowPhase.TryCreateContact(Query,Target,out PhysicsContactCandidate Contact)){
                    Results.Add(new PhysicsShapeContact(Body.Entity,StableId,Contact.Position,Contact.Normal,Contact.Penetration,-Contact.Normal)
#if CGE_BROWSER_ECS_PROFILING
                        { SourceCollider=Body.Collider.Shape.ToString() }
#endif
                        );
                }
            }
            return new PhysicsQueryResult(PhysicsQueryStatus.Success,Results.Count-Start);
        }catch(OverflowException){
            Results.RemoveRange(Start,Results.Count-Start);
            return new PhysicsQueryResult(PhysicsQueryStatus.NumericOverflow,0);
        }
    }
    private List<PhysicsContactCandidate>GetMeshQueryContacts(in PhysicsCollisionShape Query,in PhysicsAabb Bounds,
        in PhysicsCollisionShape Mesh,LogicalScalar?WalkableCos){
        this.ContactScratch.Clear();
        if(Mesh.Asset is not{Kind:PhysicsShapeAssetKind.StaticTriangleMesh}Asset){return this.ContactScratch;}
        var Collider=Query.Collider;
        var Key=new MeshContactKey(Query.Position,Query.Rotation,Collider.Shape,Collider.Center,Collider.Radius,Collider.HalfHeight,
            WalkableCos,Asset,Mesh.Position,Mesh.Rotation);
        // 再利用は不変の三角形と完全一致する入力に限定する。候補ボディとそのフィルターは毎回ワールドから選ぶ。
        var Index=HashCode.Combine(Query.Position,Asset,Mesh.Position,WalkableCos)&(MeshContactCacheSlots-1);
        var Cache=this.MeshContactCache??=new MeshContactCacheEntry?[MeshContactCacheSlots];
        var Entry=Cache[Index];
        if(Entry is not null&&Entry.Key==Key){return Entry.Contacts;}
        this.NarrowPhase.CollectMeshContacts(Query,Bounds,Mesh,this.ContactScratch,true,WalkableCos);
        if(this.ContactScratch.Count>MaximumCachedMeshContacts){return this.ContactScratch;}
        Entry??=Cache[Index]=new MeshContactCacheEntry();
        Entry.Contacts.Clear();
        Entry.Contacts.AddRange(this.ContactScratch);
        Entry.Key=Key;
        return Entry.Contacts;
    }
    internal bool HasOnlyHorizontalFloor(in Collider Capsule,in Logical.Vector3 Position,LogicalScalar Free,LogicalScalar Touching,
        LogicalScalar HighestPlane,LogicalScalar WalkableCos,PhysicsLayerMask Layers){
        try{
            var High=this.NarrowPhase.CalculateBounds(new(Capsule,Position with{U=Free},LogicalQuaternion.Identity,null));
            var Low=this.NarrowPhase.CalculateBounds(new(Capsule,Position with{U=Touching},LogicalQuaternion.Identity,null));
            var Swept=new PhysicsAabb(Low.Min,High.Max);
            this.QueryCandidates.Clear();
            this.Broadphase.Query(Swept,this.QueryCandidates);
            bool Found=false;
            foreach(var StableId in this.QueryCandidates){
                var Body=this.Bodies[StableId];
                if(Body.Faulted||Body.Collider.IsTrigger||!Layers.Contains(Body.Collider.Layer)){continue;}
                if(!this.NarrowPhase.HasOnlyHorizontalSupport(this.CreateShape(Body),Swept,HighestPlane,WalkableCos)){return false;}
                Found=true;
            }
            return Found;
        }catch(OverflowException){return false;}
    }
    internal void CollectContactCandidates(DeterministicPhysicsWorld Other,Func<PhysicsAabb,PhysicsAabb>Project,
        List<PhysicsContactCandidatePair>Results){
        this.Broadphase.VisitPairs(Other.Broadphase,Project,(FirstId,SecondId)=>{
            var First=this.Bodies[FirstId];
            var Second=Other.Bodies[SecondId];
            if(!First.Faulted&&!Second.Faulted&&(IsDynamic(First)||IsDynamic(Second))&&CanCollide(First,Second)){
                Results.Add(new(new(First.Entity,FirstId),new(Second.Entity,SecondId)));
            }
        });
    }
    internal PhysicsQueryStatus CollectContactsInFirstFrame(DeterministicPhysicsWorld Other,ReferenceFrameSnapshot Frames,
        ReferenceFrameId FirstFrame,ReferenceFrameId SecondFrame,PhysicsContactCandidatePair Pair,List<PhysicsCrossFrameContact>Results,
        bool RequireSolverPair){
        var FirstBody=this.Bodies[Pair.First.StableId];
        var SecondBody=Other.Bodies[Pair.Second.StableId];
        bool IsTrigger=FirstBody.Collider.IsTrigger||SecondBody.Collider.IsTrigger;
        if(RequireSolverPair&&!CanSolveDiscretePair(FirstBody,SecondBody)){return PhysicsQueryStatus.Success;}
        var First=this.CreateShape(FirstBody);
        var Second=Other.CreateShape(SecondBody);
        if(!Frames.TryTransformRigidPointRelativeTo(Second.Position,SecondFrame,FirstFrame,First.Position,out var Offset,out var Rotation)
            ||!LogicalQuaternion.TryMultiply(Rotation,Second.Rotation,out var Orientation)||!Orientation.TryNormalize(out Orientation)){
            return PhysicsQueryStatus.ReferenceFrameTransformFailed;
        }
        this.PatchScratch.Clear();
        try{
            if(this.NarrowPhase.TryCreateContacts(First with{Position=default},Second with{Position=Offset,Rotation=Orientation},this.PatchScratch)){
                foreach(var Patch in this.PatchScratch){
                    for(var Index=0;Index<Patch.Count;Index++){
                        Results.Add(new(Pair,First.Position,Patch.GetPosition(Index),Patch.Normal,Patch.GetPenetration(Index),Patch.FeatureId,IsTrigger));
                    }
                }
            }
            return PhysicsQueryStatus.Success;
        }catch(OverflowException){return PhysicsQueryStatus.NumericOverflow;}finally{this.PatchScratch.Clear();}
    }
    internal bool CanSolveDiscretePair(DeterministicPhysicsWorld Other,PhysicsContactCandidatePair Pair)=>
        CanSolveDiscretePair(this.Bodies[Pair.First.StableId],Other.Bodies[Pair.Second.StableId]);
    private static bool CanSolveDiscretePair(Body First,Body Second)=>
        !First.Collider.IsTrigger&&!Second.Collider.IsTrigger&&IsDynamic(First)
        &&(IsDynamic(Second)||IsCrossFrameStaticShape(Second)||IsIndependentKinematicCollider(Second)
            ||IsRoutedTerrain(Second)&&Second.TerrainReactionReceiver.HasValue);
    internal PhysicsQueryResult SweepSpherePairInFirstFrame(DeterministicPhysicsWorld Other,ReferenceFrameSnapshot Frames,
        ReferenceFrameId FirstFrame,Entity First,Logical.Vector3 FirstDisplacement,
        ReferenceFrameId SecondFrame,Entity Second,Logical.Vector3 SecondDisplacement,out PhysicsCrossFrameSphereImpact Impact){
        Impact=default;
        if(!this.StableIdByEntity.TryGetValue(First,out var FirstId)||!Other.StableIdByEntity.TryGetValue(Second,out var SecondId)){
            return new(PhysicsQueryStatus.InvalidInput,0);
        }
        var FirstBody=this.Bodies[FirstId];
        var SecondBody=Other.Bodies[SecondId];
        if(FirstBody.Collider.Shape!=ColliderShape.Sphere||SecondBody.Collider.Shape!=ColliderShape.Sphere){
            return new(PhysicsQueryStatus.InvalidInput,0);
        }
        if(FirstBody.Collider.IsTrigger||SecondBody.Collider.IsTrigger||!CanCollide(FirstBody,SecondBody)){
            return new(PhysicsQueryStatus.Success,0);
        }
        if(!PhysicsNarrowPhase.TryColliderCenter(this.CreateShape(FirstBody),out var FirstCenter)
            ||!PhysicsNarrowPhase.TryColliderCenter(Other.CreateShape(SecondBody),out var SecondCenter)){
            return new(PhysicsQueryStatus.NumericOverflow,0);
        }
        if(!Frames.TryTransformRigidPointRelativeTo(SecondCenter,SecondFrame,FirstFrame,FirstCenter,out var Offset,out var Rotation)
            ||!Rotation.TryRotate(SecondDisplacement,out var SecondInFirst)){
            return new(PhysicsQueryStatus.ReferenceFrameTransformFailed,0);
        }
        try{
            var Status=SweepSphereInterval(default,Offset,FirstDisplacement-SecondInFirst,
                FirstBody.Collider.Radius,SecondBody.Collider.Radius,out Impact,out var Hit);
            int 選んだ値;
            if(Hit){
                選んだ値=1;
            }else{
                選んだ値=0;
            }
            return new(Status,選んだ値);
        }catch(OverflowException){return new(PhysicsQueryStatus.NumericOverflow,0);}
    }
    public PhysicsQueryResult Overlap(in PhysicsAabb Bounds,PhysicsLayerMask Layers,List<PhysicsOverlapHit>Results){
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
    internal PhysicsUpdateStatus PredictTerrainSweep(Entity Entity,LogicalScalar Duration,LogicalScalar Padding,out PhysicsAabb Sweep,
        FrameDynamics?SnapshotDynamics=null,IEnumerable<PhysicsCommand>?ScheduledMotion=null){
        Sweep=default;
        if(Duration<=LogicalScalar.Zero||Padding<LogicalScalar.Zero
            ||!this.StableIdByEntity.TryGetValue(Entity,out var StableId)||!this.Bodies.TryGetValue(StableId,out var Body)
            ||Body.Faulted||Body.Collider.IsTrigger||Body.RigidBody is not{MotionType:PhysicsMotionType.Dynamic}RigidBody){
            return PhysicsUpdateStatus.InvalidInput;
        }
        try{
            if(!TryGetTerrainSweepStart(Body,ScheduledMotion,out var Position,out var Rotation)){
                return PhysicsUpdateStatus.InvalidInput;
            }
            var Bounds=this.CalculateBounds(Body,Position,Rotation);
            if(Body.Collider.Shape!=ColliderShape.Sphere||Body.Collider.Center!=default){
                // 次の姿勢にかかわらず、重心まわりの形状全体を包む。
                var FromMin=Position-Bounds.Min;
                var ToMax=Bounds.Max-Position;
                var Reach=Length(new(Max(FromMin.R,ToMax.R),Max(FromMin.U,ToMax.U),Max(FromMin.F,ToMax.F)));
                Bounds=Combine(Bounds,new PhysicsAabb(Position,Position).ExpandClamped(Reach));
            }
            var(MinTravel,MaxTravel)=TerrainTravel(Body,RigidBody.Mass,Duration,ScheduledMotion);
            var GravityMargin=Length(Gravity*RigidBody.GravityFactor*Duration*Duration);
            var(Linear,Spin,Turn)=FrameTravel(SnapshotDynamics,Duration);
            if(this.ActiveFrameDynamics!=SnapshotDynamics){
                var(CurrentLinear,CurrentSpin,CurrentTurn)=FrameTravel(this.ActiveFrameDynamics,Duration);
                Linear=Max(Linear,CurrentLinear);
                Spin=Max(Spin,CurrentSpin);
                Turn=Max(Turn,CurrentTurn);
            }
            var Margin=GravityMargin+Linear;
            if(!Spin.IsZero||!Turn.IsZero){
                LogicalScalar 選んだ値2;
                if(Spin.IsZero){
                    選んだ値2=LogicalScalar.Zero;
                }else{
                    選んだ値2=Spin*Spin+LogicalNumeric.PrecisionStep;
                }
                var PositionGain=Turn+選んだ値2;
                var VelocityGain=2*Spin;
                // M を加速度による最大移動量とすると、位置の変化と速さ×dt は |v|dt+M 以下。
                // この二つを非慣性力へ戻して M の上限を解く。
                var Available=LogicalScalar.One-PositionGain-VelocityGain;
                if(Available<=LogicalScalar.Zero){
                    var Min=LogicalScalar.MinValue;var MaxValue=LogicalScalar.MaxValue;
                    Sweep=new(new(Min,Min,Min),new(MaxValue,MaxValue,MaxValue));
                    return PhysicsUpdateStatus.Success;
                }
                var Distance=Length(ComponentMax(-MinTravel,MaxTravel));
                var Reach=Length(Position)+Distance;
                // 小さな回転でも原点から遠いと影響が出るため、位置を掛けてから二度目の角速度を掛ける。
                var PositionContribution=Turn*Reach+Spin*(Spin*Reach);
                Margin=(Margin+PositionContribution+VelocityGain*Distance)/Available;
            }
            Sweep=Bounds.IncludeTranslationClamped(MinTravel).IncludeTranslationClamped(MaxTravel).ExpandClamped(Margin)
                .ExpandClamped(PhysicsNarrowPhase.TriangleHalfThickness).ExpandClamped(Padding);
            return PhysicsUpdateStatus.Success;
        }catch(OverflowException){
            return PhysicsUpdateStatus.NumericOverflow;
        }
        static(LogicalScalar Linear,LogicalScalar Spin,LogicalScalar Turn)FrameTravel(FrameDynamics?Dynamics,LogicalScalar Dt){
            if(Dynamics is not{}Frame){return default;}
            var Guard=4*LogicalNumeric.PrecisionStep;
            LogicalScalar Spin;
            if(Frame.AngularVelocity==default){
                Spin=LogicalScalar.Zero;
            }else{
                Spin=Length(Frame.AngularVelocity*Dt)+Guard;
            }
            LogicalScalar Turn;
            if(Frame.Acceleration.Angular==default){
                Turn=LogicalScalar.Zero;
            }else{
                Turn=Length(Frame.Acceleration.Angular*Dt*Dt)+Guard;
            }
            return(Length(Frame.Acceleration.Linear*Dt*Dt),Spin,Turn);
        }
    }
    private static bool TryGetTerrainSweepStart(Body Body,IEnumerable<PhysicsCommand>?ScheduledMotion,
        out Logical.Vector3 Position,out LogicalQuaternion Rotation){
        Position=Body.Position;
        Rotation=Body.Rotation;
        if(ScheduledMotion is null){return true;}
        (ulong Source,uint Sequence)?LastOrder=null;
        var ConflictingPose=false;
        foreach(var Command in ScheduledMotion){
            if(Command.Type!=PhysicsCommandType.Teleport){continue;}
            if(!Command.Rotation.TryNormalize(out var TargetRotation)){return false;}
            // ApplyCommands は同じティックのコマンドを発行元と通番の順に適用してから積分する。
            var Order=(Command.SourceStableId,Command.Sequence);
            int Comparison;
            if(LastOrder is{}Previous){
                Comparison=Order.CompareTo(Previous);
            }else{
                Comparison=1;
            }
            if(Comparison>0){
                LastOrder=Order;
                Position=Command.Vector;
                Rotation=TargetRotation;
                ConflictingPose=false;
            }else if(Comparison==0&&(Position!=Command.Vector||Rotation!=TargetRotation)){
                ConflictingPose=true;
            }
        }
        return!ConflictingPose;
    }
    private static(Logical.Vector3 Min,Logical.Vector3 Max)TerrainTravel(
        Body Body,LogicalScalar Mass,LogicalScalar Duration,IEnumerable<PhysicsCommand>?ScheduledMotion){
        var MinVelocity=ComponentMin(default,Body.Velocity.Linear);
        var MaxVelocity=ComponentMax(default,Body.Velocity.Linear);
        if(ScheduledMotion is null){return(MinVelocity*Duration,MaxVelocity*Duration);}
        Logical.Vector3 NegativeForce=default,PositiveForce=default,NegativeImpulse=default,PositiveImpulse=default;
        var ForceCount=0;
        var ImpulseCount=0;
        foreach(var Command in ScheduledMotion){
            switch(Command.Type){
                case PhysicsCommandType.SetVelocity:
                    MinVelocity=ComponentMin(MinVelocity,Command.Vector);
                    MaxVelocity=ComponentMax(MaxVelocity,Command.Vector);
                    break;
                case PhysicsCommandType.Force:
                case PhysicsCommandType.ForceAtPoint:
                    var Acceleration=Command.Vector/Mass;
                    NegativeForce+=ComponentMin(default,Acceleration);
                    PositiveForce+=ComponentMax(default,Acceleration);
                    ForceCount++;
                    break;
                case PhysicsCommandType.Impulse:
                    NegativeImpulse+=ComponentMin(default,Command.Vector);
                    PositiveImpulse+=ComponentMax(default,Command.Vector);
                    ImpulseCount++;
                    break;
            }
        }
        // 上書きやスリープで寄与が消えても範囲内に収まるよう、符号ごとに加算する。
        var Guard=LogicalNumeric.PrecisionStep;
        var NegativeDelta=NegativeForce*Duration;
        var PositiveDelta=PositiveForce*Duration;
        var ForceGuard=Guard*((long)MaximumSubsteps*ForceCount);
        var ImpulseGuard=Guard*(2L*ImpulseCount);
        if(ImpulseCount!=0){
            NegativeImpulse+=ComponentMin(default,Body.DeferredLinearImpulse);
            PositiveImpulse+=ComponentMax(default,Body.DeferredLinearImpulse);
        }
        MinVelocity+=NegativeDelta+NegativeImpulse/Mass-GuardAxes(NegativeForce,ForceGuard)-GuardAxes(NegativeImpulse,ImpulseGuard);
        MaxVelocity+=PositiveDelta+PositiveImpulse/Mass+GuardAxes(PositiveForce,ForceGuard)+GuardAxes(PositiveImpulse,ImpulseGuard);
        return(MinVelocity*Duration,MaxVelocity*Duration);
        static Logical.Vector3 GuardAxes(Logical.Vector3 Value,LogicalScalar Guard){
            LogicalScalar 軸の値(LogicalScalar 成分){
                if(成分.IsZero){
                    return default;
                }
                return Guard;
            }
            return new(軸の値(Value.R),軸の値(Value.U),軸の値(Value.F));
        }
    }
    private static Logical.Vector3 ComponentMin(Logical.Vector3 A,Logical.Vector3 B)=>new(Min(A.R,B.R),Min(A.U,B.U),Min(A.F,B.F));
    private static Logical.Vector3 ComponentMax(Logical.Vector3 A,Logical.Vector3 B)=>new(Max(A.R,B.R),Max(A.U,B.U),Max(A.F,B.F));
    public bool TryGetBodyState(Entity Entity,out PhysicsBodyState State){
        if(!this.StableIdByEntity.TryGetValue(Entity,out ulong StableId)||!this.Bodies.TryGetValue(StableId,out Body?Body)){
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
    internal void ReleaseUnusedTerrainShapes(HashSet<string>AssetIds){
        if(AssetIds.Count==0){return;}
        foreach(var Body in this.Bodies.Values){
            if(Body.Asset is{}Asset){AssetIds.Remove(Asset.Id);}
            if(AssetIds.Count==0){return;}
        }
        foreach(var Id in AssetIds){this.Shapes.Remove(Id);}
    }
    internal bool TryCaptureTerrainReaction(Entity Entity,Logical.Vector3 Origin,
        (ReferenceFrameId Frame,Logical.Vector3 Position)?Receiver=null){
        if(!this.StableIdByEntity.TryGetValue(Entity,out ulong Id)||!this.Bodies.TryGetValue(Id,out var Cell)
            ||Cell.Faulted||Cell.TerrainOwner!=null||Cell.Collider.Shape!=ColliderShape.StaticTriangleMesh
            ||Cell.RigidBody is not{MotionType:PhysicsMotionType.Kinematic}){return false;}
        if(!Cell.TerrainReactionOrigin.HasValue){this.TerrainReactionCaptureCount++;}
        Cell.TerrainReactionOrigin=Origin;
        Cell.TerrainReactionReceiver=Receiver;
        Cell.TerrainReaction=default;
        Cell.TerrainReactionInReceiver=default;
        return true;
    }
    internal TerrainReactionImpulse EndTerrainReactionCapture(Entity Entity)=>this.EndTerrainReactionCapture(Entity,out _);
    internal TerrainReactionImpulse EndTerrainReactionCapture(Entity Entity,out TerrainReactionImpulse InReceiver){
        InReceiver=default;
        if(!this.StableIdByEntity.TryGetValue(Entity,out ulong Id)||!this.Bodies.TryGetValue(Id,out var Cell)){return default;}
        if(!Cell.TerrainReactionOrigin.HasValue){return default;}
        this.TerrainReactionCaptureCount--;
        var Result=Cell.TerrainReaction;
        InReceiver=Cell.TerrainReactionInReceiver;
        Cell.TerrainReactionOrigin=null;
        Cell.TerrainReactionReceiver=null;
        Cell.TerrainReaction=default;
        Cell.TerrainReactionInReceiver=default;
        return Result;
    }
    internal LogicalScalar ApplyTerrainReaction(Entity Entity,ulong Tick,in TerrainReactionImpulse Reaction){
        var Body=this.Bodies[this.StableIdByEntity[Entity]];
        var Mass=Body.RigidBody!.Value.Mass;
        if(Reaction==default){return Mass;}
        var Change=CalculateReaction(Body,Mass,Reaction);
        this.CommitReaction(Body,Tick,Change);
        return Mass;
    }
    private readonly record struct ContactReaction(PhysicsVelocity Velocity,Logical.Vector3 LinearRemainder,Logical.Vector3 AngularRemainder);
    private static ContactReaction CalculateReaction(Body Body,LogicalScalar Mass,in TerrainReactionImpulse Reaction){
        var Linear=Body.DeferredLinearImpulse;
        var Angular=Body.DeferredAngularImpulse;
        var Velocity=Body.Velocity;
        ApplyLinearImpulseKeepingRemainder(Reaction.Linear,Mass,ref Velocity.Linear,ref Linear);
        Velocity.Angular=AngularVelocityAfterImpulse(Body,Reaction.Angular,ApplyInverseInertia(Body,Reaction.Angular),ref Angular);
        return new(Velocity,Linear,Angular);
    }
    private void CommitReaction(Body Body,ulong Tick,in ContactReaction Change){
        StoreReaction(Body,Change);
        this.WakeAfterReaction(Body,Tick);
    }
    private static void StoreReaction(Body Body,in ContactReaction Change){
        Body.Velocity=Change.Velocity;
        Body.DeferredLinearImpulse=Change.LinearRemainder;
        Body.DeferredAngularImpulse=Change.AngularRemainder;
    }
    private void WakeAfterReaction(Body Body,ulong Tick){
        if(Body.IsSleeping){Wake(Body,Tick,this.MutableEvents);this.MutableEvents.Sort(static(Left,Right)=>PhysicsEvent.Compare(Left,Right));}
    }
    internal readonly record struct LocalFrameContact(int Index,ulong FirstDynamic,ulong SecondDynamic,LogicalScalar StepSeconds);
    internal bool TryGetLocalFrameContact(int Index,LogicalScalar StepSeconds,out LocalFrameContact Result){
        Result=default;
        var Contact=this.ContactCache.Values[Index];
        var First=Contact.FirstResponse;
        var Second=Contact.SecondResponse;
        // 領域外へ集約する地形の反作用は局所サブステップで確定済み。
        if(!IsPersistentConstraint(Contact)||Contact.CapturedTerrainReaction||First.Faulted||Second.Faulted){return false;}
        ulong FirstId;
        if(IsDynamic(First)){
            FirstId=First.StableId;
        }else{
            FirstId=0;
        }
        ulong SecondId;
        if(IsDynamic(Second)){
            SecondId=Second.StableId;
        }else{
            SecondId=0;
        }
        if(FirstId==0&&SecondId==0){return false;}
        Result=new(Index,FirstId,SecondId,StepSeconds);
        return true;
    }
    internal int LocalFrameContactCount=>this.ContactCache.Count;
    internal bool SolveLocalFrameContact(in LocalFrameContact Work){
        var Contact=this.ContactCache.Values[Work.Index];
        bool Changed=false;
        for(var Index=0;Index<Contact.PointCount;Index++){
            ref var Point=ref Contact.Points[Index];
            if(!Contact.PreparedForVelocity){
                // スリープで局所解法を省略した点には、今回適用済みの力積がない。
                Point.NormalImpulse=Point.TangentImpulse=Point.Bounce=LogicalScalar.Zero;
                Point.Reaching=Point.Penetration>=LogicalScalar.Zero;
                Point.Impacted=false;
            }
            var Normal=Point.NormalImpulse;
            var Tangent=Point.TangentImpulse;
            var Direction=Point.Tangent;
            SolveVelocity(Contact,Index,Work.StepSeconds);
            Changed|=Normal!=Point.NormalImpulse||Tangent!=Point.TangentImpulse||!Tangent.IsZero&&Direction!=Point.Tangent;
        }
        Contact.PreparedForVelocity=true;
        return Changed;
    }
    internal void PublishLocalFrameWakeEvents(ulong Tick,in LocalFrameContact Work){
        if(Work.FirstDynamic!=0){this.WakeAfterReaction(this.Bodies[Work.FirstDynamic],Tick);}
        if(Work.SecondDynamic!=0){this.WakeAfterReaction(this.Bodies[Work.SecondDynamic],Tick);}
    }
    internal struct CrossFrameConstraint{
        internal PhysicsCrossFrameContact Contact;
        internal Logical.Vector3 SecondArm;
        internal LogicalQuaternion SecondToFirst;
        internal Logical.Vector3 InitialSecondPointSpeed;
        internal PhysicsVelocity InitialSecondVelocity;
        internal LogicalScalar NormalInverseMass;
        internal LogicalScalar BounceSpeed;
        internal LogicalScalar Friction;
        internal LogicalScalar NormalImpulse;
        internal Logical.Vector3 TangentImpulse;
        internal bool AppliedImpulse;
        internal bool SecondIsDynamic;
    }
    internal bool TryPrepareCrossFrameConstraint(DeterministicPhysicsWorld Other,ReferenceFrameSnapshot Frames,
        ReferenceFrameId FirstFrame,ReferenceFrameId SecondFrame,in PhysicsCrossFrameContact Contact,out CrossFrameConstraint Constraint,
        Logical.Vector3 FrameOffsetAtContact=default,Logical.Vector3?SecondPointVelocity=null,Logical.Vector3 FrameVelocityAdjustment=default,
        Logical.Vector3?SecondMotionPoint=null,Logical.Vector3?SecondSphereCenterOffset=null){
        Constraint=default;
        if(Contact.IsTrigger||Contact.Penetration<LogicalScalar.Zero){return false;}
        var First=this.Bodies[Contact.Pair.First.StableId];
        var Second=Other.Bodies[Contact.Pair.Second.StableId];
        if(!IsDynamic(First)||!(IsDynamic(Second)||IsCrossFrameStaticShape(Second)||IsIndependentKinematicCollider(Second)
            ||IsRoutedTerrain(Second))){return false;}
        PhysicsVelocity SecondVelocity;
        if(Second.RigidBody==null){
            SecondVelocity=default;
        }else{
            SecondVelocity=Second.Velocity;
        }
        FrameMotion InputMotion;
        if(SecondPointVelocity is{}PointSpeed){
            InputMotion=new FrameMotion(PointSpeed,default);
        }else{
            InputMotion=new FrameMotion(SecondVelocity.Linear,SecondVelocity.Angular);
        }
        if(!Frames.TryTransformRigidMotionRelativeTo(SecondMotionPoint??Second.Position,InputMotion,
            SecondFrame,FirstFrame,First.Position,out var Center,out var SecondToFirst,out var Motion)){
            throw new OverflowException("Cross-frame contact motion cannot be represented in the receiving frame.");
        }
        var FirstToSecond=SecondToFirst.Conjugate();
        if(!FirstToSecond.TryRotate(Contact.Normal,out var SecondNormal)){
            throw new OverflowException("Cross-frame contact normal cannot be represented.");
        }
        Logical.Vector3 SecondArm,SecondArmInFirst;
        if(SecondSphereCenterOffset is{}SphereCenter){
            // 大きな球面座標と相手中心を引いて小球の腕を求めると、法線の丸め誤差が大きい半径で拡大する。
            SecondArm=SphereCenter-SecondNormal*Second.Collider.Radius;
            if(!SecondToFirst.TryRotate(SecondArm,out SecondArmInFirst)){
                throw new OverflowException("Cross-frame contact lever arm cannot be represented.");
            }
        }else{
            SecondArmInFirst=Contact.Offset-(Center+FrameOffsetAtContact);
            if(!FirstToSecond.TryRotate(SecondArmInFirst,out SecondArm)){
                throw new OverflowException("Cross-frame contact lever arm cannot be represented.");
            }
        }
        var Effective=ContactInverseMass(First,Contact.Offset,Contact.Normal)+ContactInverseMass(Second,SecondArm,SecondNormal);
        if(Effective<=LogicalScalar.Zero){return false;}
        var SecondSpeed=Motion.Linear+FrameVelocityAdjustment;
        if(!SecondMotionPoint.HasValue){SecondSpeed+=Logical.Vector3.Cross(Motion.Angular,SecondArmInFirst);}
        var Approach=-Logical.Vector3.Dot(SecondSpeed-PointVelocity(First.Velocity,Contact.Offset),Contact.Normal);
        var Restitution=Min(First.Collider.Material.Restitution,Second.Collider.Material.Restitution);
        var 跳ね返りの速さ=LogicalScalar.Zero;
        if(Approach>RestitutionVelocityThreshold){
            跳ね返りの速さ=Approach*Restitution;
        }
        Constraint=new(){
            Contact=Contact,SecondArm=SecondArm,SecondToFirst=SecondToFirst,
            SecondIsDynamic=IsDynamic(Second),
            InitialSecondPointSpeed=SecondSpeed,InitialSecondVelocity=Second.Velocity,NormalInverseMass=Effective,
            BounceSpeed=跳ね返りの速さ,
            Friction=Min(First.Collider.Material.Friction,Second.Collider.Material.Friction)
        };
        return true;
    }
    internal void SolveCrossFrameContact(DeterministicPhysicsWorld Other,ref CrossFrameConstraint Constraint){
        var Contact=Constraint.Contact;
        var First=this.Bodies[Contact.Pair.First.StableId];
        var Second=Other.Bodies[Contact.Pair.Second.StableId];
        var FirstArm=Contact.Offset;
        var SecondArm=Constraint.SecondArm;
        var Normal=Contact.Normal;
        var FirstToSecond=Constraint.SecondToFirst.Conjugate();
        var Relative=CrossFramePointVelocity(Constraint,Second.Velocity)-PointVelocity(First.Velocity,FirstArm);
        var NormalSpeed=Logical.Vector3.Dot(Relative,Normal);
        var NextNormal=Max(LogicalScalar.Zero,Constraint.NormalImpulse+(Constraint.BounceSpeed-NormalSpeed)/Constraint.NormalInverseMass);
        var Impulse=Normal*(NextNormal-Constraint.NormalImpulse);
        var NextTangent=Constraint.TangentImpulse;
        if(Constraint.Friction>LogicalScalar.Zero){
            var(FirstProbe,SecondProbe)=ResolvePair(Impulse);
            Relative=CrossFramePointVelocity(Constraint,SecondProbe.Velocity)-PointVelocity(FirstProbe.Velocity,FirstArm);
            var Slip=Relative-Normal*Logical.Vector3.Dot(Relative,Normal);
            if(Slip.TryNormalize(out var Tangent)){
                if(!FirstToSecond.TryRotate(Tangent,out var SecondTangent)){throw new OverflowException("Cross-frame contact tangent cannot be represented.");}
                var Effective=ContactInverseMass(First,FirstArm,Tangent)+ContactInverseMass(Second,SecondArm,SecondTangent);
                if(Effective>LogicalScalar.Zero){NextTangent-=Tangent*(Logical.Vector3.Dot(Slip,Tangent)/Effective);}
            }
            var Limit=Constraint.Friction*NextNormal;
            if(Limit.IsZero){NextTangent=default;}else if(NextTangent!=default){
                var Magnitude=Length(NextTangent);
                if(Magnitude>Limit){NextTangent*=Limit/Magnitude;}
            }
            Impulse+=NextTangent-Constraint.TangentImpulse;
        }
        if(Impulse!=default){
            var(FirstChange,SecondChange)=ResolvePair(Impulse);
            StoreReaction(First,FirstChange);
            if(IsDynamic(Second)){StoreReaction(Second,SecondChange);}
            Constraint.AppliedImpulse=true;
        }
        Constraint.NormalImpulse=NextNormal;
        Constraint.TangentImpulse=NextTangent;
        (ContactReaction First,ContactReaction Second)ResolvePair(Logical.Vector3 Value){
            if(Value==default){
                return(new(First.Velocity,First.DeferredLinearImpulse,First.DeferredAngularImpulse),
                    new(Second.Velocity,Second.DeferredLinearImpulse,Second.DeferredAngularImpulse));
            }
            if(!FirstToSecond.TryRotate(Value,out var OtherImpulse)){throw new OverflowException("Cross-frame contact impulse cannot be represented.");}
            var FirstImpulse=-Value;
            var 一つ目の反動=CalculateReaction(First,First.RigidBody!.Value.Mass,new(FirstImpulse,Logical.Vector3.Cross(FirstArm,FirstImpulse)));
            if(Second.RigidBody is{MotionType:PhysicsMotionType.Dynamic,Mass:var SecondMass}){
                return(一つ目の反動,CalculateReaction(Second,SecondMass,new(OtherImpulse,Logical.Vector3.Cross(SecondArm,OtherImpulse))));
            }else{
                return(一つ目の反動,new(Second.Velocity,Second.DeferredLinearImpulse,Second.DeferredAngularImpulse));
            }
        }
    }
    internal void PublishCrossFrameWakeEvents(DeterministicPhysicsWorld Other,ulong Tick,in CrossFrameConstraint Constraint){
        if(!Constraint.AppliedImpulse){return;}
        this.WakeAfterReaction(this.Bodies[Constraint.Contact.Pair.First.StableId],Tick);
        Other.WakeAfterReaction(Other.Bodies[Constraint.Contact.Pair.Second.StableId],Tick);
    }
    internal void CaptureDiscreteTerrainReaction(ReferenceFrameSnapshot Frames,ReferenceFrameId ContactFrame,
        in CrossFrameConstraint Constraint){
        if(!Constraint.AppliedImpulse){return;}
        var Contact=Constraint.Contact;
        var Cell=this.Bodies[Contact.Pair.Second.StableId];
        if(Cell.TerrainReactionReceiver is not{}Receiver){return;}
        var Impulse=Contact.Normal*Constraint.NormalImpulse+Constraint.TangentImpulse;
        if(Impulse==default){return;}
        if(!Frames.TryTransformRigidPointRelativeTo(Contact.FirstBodyOrigin,ContactFrame,Receiver.Frame,Receiver.Position,
            out var Center,out var ToReceiver)||!ToReceiver.TryRotate(Contact.Offset,out var ContactOffset)
            ||!ToReceiver.TryRotate(Impulse,out var InReceiver)){
            throw new OverflowException("Discrete terrain reaction cannot be represented in the receiving frame.");
        }
        // 速度反復をすべて終えた後、接触順に最終力積を一度だけ集約する。
        Cell.TerrainReactionInReceiver=Cell.TerrainReactionInReceiver.AddAt(Center+ContactOffset,InReceiver);
    }
    private static Logical.Vector3 CrossFramePointVelocity(in CrossFrameConstraint Constraint,in PhysicsVelocity Velocity){
        var Initial=Constraint.InitialSecondVelocity;
        var Delta=Velocity.Linear-Initial.Linear+Logical.Vector3.Cross(Velocity.Angular-Initial.Angular,Constraint.SecondArm);
        if(!Constraint.SecondToFirst.TryRotate(Delta,out var SpeedChange)){
            throw new OverflowException("Cross-frame contact speed change cannot be represented.");
        }
        return Constraint.InitialSecondPointSpeed+SpeedChange;
    }
    internal PhysicsQueryStatus CorrectCrossFramePosition(DeterministicPhysicsWorld Other,ReferenceFrameSnapshot Frames,
        ReferenceFrameId FirstFrame,ReferenceFrameId SecondFrame,ulong Tick,PhysicsContactCandidatePair Pair,
        List<PhysicsCrossFrameContact>Scratch){
        Scratch.Clear();
        var Status=this.CollectContactsInFirstFrame(Other,Frames,FirstFrame,SecondFrame,Pair,Scratch,true);
        if(Status!=PhysicsQueryStatus.Success||Scratch.Count==0){return Status;}
        var Deepest=Scratch[0];
        for(var Index=1;Index<Scratch.Count;Index++){
            if(Scratch[Index].Penetration>Deepest.Penetration){Deepest=Scratch[Index];}
        }
        if(Deepest.Penetration<=ContactSlop){return PhysicsQueryStatus.Success;}
        var First=this.Bodies[Pair.First.StableId];
        var Second=Other.Bodies[Pair.Second.StableId];
        var Distance=(Deepest.Penetration-ContactSlop)*PositionCorrection;
        var FirstDistance=Distance;
        Logical.Vector3 SecondOffset=default;
        if(IsDynamic(Second)){
            if(!Frames.TryTransformRigidPointRelativeTo(Second.Position,SecondFrame,FirstFrame,First.Position,out _,out var SecondToFirst)){
                return PhysicsQueryStatus.ReferenceFrameTransformFailed;
            }
            var FirstMass=First.RigidBody!.Value.Mass;
            var SecondMass=Second.RigidBody!.Value.Mass;
            // Divide by the larger mass first so that neither an inverse mass nor a sum of masses has to fit.
            var FirstIsLighter=FirstMass<=SecondMass;
            LogicalScalar Ratio;
            if(FirstIsLighter){
                Ratio=FirstMass/SecondMass;
            }else{
                Ratio=SecondMass/FirstMass;
            }
            var Smaller=Distance*Ratio/(LogicalScalar.One+Ratio);
            if(FirstIsLighter){
                FirstDistance=Distance-Smaller;
            }else{
                FirstDistance=Smaller;
            }
            if(!SecondToFirst.Conjugate().TryRotate(Deepest.Normal*(Distance-FirstDistance),out SecondOffset)){
                return PhysicsQueryStatus.NumericOverflow;
            }
        }
        Logical.Vector3 FirstPosition,SecondPosition;
        PhysicsAabb FirstBounds,SecondBounds=default;
        try{
            FirstPosition=First.Position-Deepest.Normal*FirstDistance;
            SecondPosition=Second.Position+SecondOffset;
            FirstBounds=this.CalculateBounds(First,FirstPosition);
            if(SecondOffset!=default){SecondBounds=Other.CalculateBounds(Second,SecondPosition);}
        }catch(OverflowException){
            // Both stored bounds must be valid before changing either body.
            return PhysicsQueryStatus.Success;
        }
        this.CommitPositionCorrection(First,FirstPosition,FirstBounds,Tick);
        if(SecondOffset!=default){Other.CommitPositionCorrection(Second,SecondPosition,SecondBounds,Tick);}
        return PhysicsQueryStatus.Success;
    }
    private void CommitPositionCorrection(Body Body,Logical.Vector3 Position,in PhysicsAabb Bounds,ulong Tick){
        if(Body.Position==Position){return;}
        this.Broadphase.Upsert(Body.StableId,Bounds);
        Body.Position=Position;
        if(Body.AttachedTerrain is{Count:>0}){this.UpdateBoundTerrainPoses(Tick);}
    }
    /// <summary>ボディの表面材質（ADR-0078/M0109）。車両のタイヤは、レイが当たった面の摩擦を読み取る。UE ではヒットした面の物理マテリアルを読む。</summary>
    public bool TryGetMaterial(Entity Entity,out PhysicsMaterial Material){
        if(!this.StableIdByEntity.TryGetValue(Entity,out ulong StableId)||!this.Bodies.TryGetValue(StableId,out Body?Body)){
            Material=default;
            return false;
        }
        Material=Body.Collider.Material;
        return true;
    }
    public int CollectDebugBodies(List<PhysicsDebugBody>Results,int MaximumCount=8192){
        ArgumentNullException.ThrowIfNull(Results);
        if(MaximumCount<0){throw new ArgumentOutOfRangeException(nameof(MaximumCount));}
        int Start=Results.Count;
        foreach(KeyValuePair<ulong,Body>Pair in this.Bodies){
            if(Results.Count-Start>=MaximumCount){break;}
            Body Body=Pair.Value;
            Results.Add(new PhysicsDebugBody(Body.Entity.Id,Body.StableId,CalculateBounds(Body),Body.Position,Body.Velocity.Linear,Body.IsSleeping,Body.RigidBody?.MotionType));
        }
        return Results.Count-Start;
    }
    public int CollectContactManifolds(List<PhysicsContactManifold>Results,int MaximumCount=int.MaxValue)=>
        this.CollectContactManifolds(Results,MaximumCount,ConstraintParents:null);
    internal int CollectDiagnosticContactManifolds(List<PhysicsContactManifold>Results,int MaximumCount){
        var Parents=new Dictionary<Body,Body>();
        foreach(var Contact in this.ContactCache.Values){
            if(IsPersistentConstraint(Contact)){JoinContactBodies(Parents,Contact);}
        }
        return this.CollectContactManifolds(Results,MaximumCount,Parents);
    }
    private static bool IsPersistentConstraint(CachedContact Contact)=>Contact.Active&&!Contact.IsTrigger&&!Contact.SolvedAtImpact;
    private int CollectContactManifolds(List<PhysicsContactManifold>Results,int MaximumCount,Dictionary<Body,Body>?ConstraintParents){
        ArgumentNullException.ThrowIfNull(Results);
        if(MaximumCount<0){throw new ArgumentOutOfRangeException(nameof(MaximumCount));}
        int Start=Results.Count;
        foreach(KeyValuePair<(ulong First,ulong Second),CachedContact>Pair in this.ContactCache){
            if(Results.Count-Start>=MaximumCount){break;}
            CachedContact Contact=Pair.Value;
            if(!Contact.Active||Contact.IsTrigger){continue;}
            List<PhysicsContactPoint>Points=new(Contact.PointCount);
            for(int Index=0;Index<Contact.PointCount;Index++){
                CachedPoint Point=Contact.Points[Index];
                Points.Add(new PhysicsContactPoint(Point.Position,Point.Normal,Point.Penetration,Point.NormalImpulse));
            }
            ulong?IslandId=null;
            if(ConstraintParents!=null&&IsPersistentConstraint(Contact)){
                Body Body;
                if(IsDynamic(Contact.FirstResponse)){
                    Body=Contact.FirstResponse;
                }else{
                    Body=Contact.SecondResponse;
                }
                if(ConstraintParents.ContainsKey(Body)){
                    IslandId=FindContactRoot(ConstraintParents,Body).StableId;
                }
            }
            Results.Add(new PhysicsContactManifold(
                BuildPairId(Pair.Key.First,Pair.Key.Second),Contact.First.Entity,Contact.Second.Entity,Points){
                    SphereArithmetic=Contact.SphereArithmetic,
                    SpherePrecisionReason=Contact.SpherePrecisionReason,
                    ConstraintIslandId=IslandId,
                });
        }
        return Results.Count-Start;
    }
    internal int CollectBroadphaseDebugNodes(List<PhysicsDebugTreeNode>Results,int MaximumCount)=>
        this.Broadphase.CollectDebugNodes(Results,MaximumCount);
    internal int CollectBodyStates(List<PhysicsBodyState>Results){
        int Start=Results.Count;
        foreach(KeyValuePair<ulong,Body>Pair in this.Bodies){
            Body Body=Pair.Value;
            Results.Add(CaptureBodyState(Body));
        }
        return Results.Count-Start;
    }
    private static PhysicsBodyState CaptureBodyState(Body Body)=>new(
        Body.Entity,Body.StableId,Body.RigidBody?.MotionType,Body.Position,Body.Rotation,Body.Velocity,Body.IsSleeping,Body.SleepTicks){
        DeferredLinearImpulse=Body.DeferredLinearImpulse,
        DeferredAngularImpulse=Body.DeferredAngularImpulse,
    };
    internal void CollectBodyContinuations(List<(Entity Entity,PhysicsBodyContinuation State)>Results){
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
            if(!this.CacheValidationIds.Add(State.StableId)||!this.Bodies.TryGetValue(State.StableId,out Body?Body)
                ||Body.Entity!=State.Entity||Body.RigidBody?.MotionType!=State.MotionType
                ||(State.MotionType!=PhysicsMotionType.Dynamic&&State.DeferredLinearImpulse!=Logical.Vector3.Zero)
                ||((State.MotionType!=PhysicsMotionType.Dynamic||!CanAccumulateAngularImpulse(Body.Collider.Shape))
                    &&State.DeferredAngularImpulse!=Logical.Vector3.Zero)
                ||!State.Rotation.TryNormalize(out _)){
                Error="Physics cache body identity or shape does not match the active world.";
                return false;
            }
            try{_=this.NarrowPhase.CalculateBounds(this.CreateShape(Body,State.Position,State.Rotation));}catch(OverflowException){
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
        this.ClearSpherePrecisionCapture();
        this.CcdContacts.Clear();
        this.MutableEvents.Clear();
        this.MutableEvents.AddRange(Frame.Events);
        this.MutableBondBreaks.Clear();
        this.MutableBondStrains.Clear();
        this.MutableBondBreaks.AddRange(Frame.Breaks);
        this.MutableBondStrains.AddRange(Frame.Strains);
        this.LastCompletedStep=null;
        this.LastContactSolve=null;
        return true;
    }
    public ulong ComputeStateHash(){
        const ulong Offset=14695981039346656037UL;
        const ulong Prime=1099511628211UL;
        ulong Hash=Offset;
        foreach(KeyValuePair<ulong,Body>Pair in this.Bodies){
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
            if(Body.TerrainOwner is{}Owner){
                Hash=((Hash^0x7eUL)*Prime^Owner.StableId)*Prime;
            }
            ulong 選んだ値4;
            if(Body.IsSleeping){
                選んだ値4=1UL;
            }else{
                選んだ値4=0UL;
            }
            Hash=(Hash^選んだ値4)*Prime;
        }
        return Hash;
    }
    private static ulong HashScalar(ulong Hash,LogicalScalar Value,ulong Prime){
        Span<byte>Bytes=stackalloc byte[LogicalScalar.SerializedSize];
        LogicalScalar 選んだ値5;
        if(Value==LogicalScalar.Zero){
            選んだ値5=LogicalScalar.Zero;
        }else{
            選んだ値5=Value;
        }
        選んだ値5.WriteLittleEndian(Bytes);
        for(var Offset=0;Offset<Bytes.Length;Offset+=8){
            ulong Bits;
            if(Bytes.Length-Offset>=8){
                Bits=System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(Bytes[Offset..]);
            }else{
                Bits=System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(Bytes[Offset..]);
            }
            Hash=(Hash^Bits)*Prime;
        }
        return Hash;
    }
    private static Logical.Vector3 AdvanceLinearVelocity(Logical.Vector3 Velocity,Logical.Vector3 Acceleration,LogicalScalar Seconds){
        if(!PhysicsComponents.Physics<LogicalScalar>.TryAddScaled<ProfileScalarMath>(Velocity.R,Acceleration.R,Seconds,out var R)
            ||!PhysicsComponents.Physics<LogicalScalar>.TryAddScaled<ProfileScalarMath>(Velocity.U,Acceleration.U,Seconds,out var U)
            ||!PhysicsComponents.Physics<LogicalScalar>.TryAddScaled<ProfileScalarMath>(Velocity.F,Acceleration.F,Seconds,out var F)){
            throw new OverflowException();
        }
        return new(R,U,F);
    }
    private void ApplyCommands(ulong Tick,LogicalScalar DeltaSeconds,bool First){
        foreach(SimulationCommand Envelope in this.CommittedCommands){
            PhysicsCommand Command=Envelope.Payload;
            if(!First&&Command.Type is not(PhysicsCommandType.Force or PhysicsCommandType.ForceAtPoint or PhysicsCommandType.Torque)){continue;}
            if(!this.StableIdByEntity.TryGetValue(Command.Entity,out ulong StableId)||!this.Bodies.TryGetValue(StableId,out Body?Body)){continue;}
            if(!First&&Body.Faulted){continue;}
            Logical.Vector3 PreviousPosition=Body.Position;
            LogicalQuaternion PreviousRotation=Body.Rotation;
            PhysicsVelocity PreviousVelocity=Body.Velocity;
            try{
                switch(Command.Type){
                    case PhysicsCommandType.Force when Body.RigidBody is{MotionType:PhysicsMotionType.Dynamic}RigidBody:
                        Body.Velocity.Linear=AdvanceLinearVelocity(Body.Velocity.Linear,Command.Vector/RigidBody.Mass,DeltaSeconds);
                        Wake(Body,Tick,this.MutableEvents);
                        break;
                    case PhysicsCommandType.Impulse when Body.RigidBody is{MotionType:PhysicsMotionType.Dynamic}RigidBody:
                        var Deferred=Body.DeferredLinearImpulse;
                        ApplyLinearImpulseKeepingRemainder(Command.Vector,RigidBody.Mass,ref Body.Velocity.Linear,ref Deferred);
                        Body.DeferredLinearImpulse=Deferred;
                        Wake(Body,Tick,this.MutableEvents);
                        break;
                    case PhysicsCommandType.ForceAtPoint when Body.RigidBody is{MotionType:PhysicsMotionType.Dynamic}RigidBody:
                        // ADR-0078/M0109：この力は Force と同様に重心を移動させ、重心まわりのモーメントでボディを回転させる。
                        Body.Velocity.Linear=AdvanceLinearVelocity(Body.Velocity.Linear,Command.Vector/RigidBody.Mass,DeltaSeconds);
                        ApplyTorque(Body,Logical.Vector3.Cross(Command.Point-Body.Position,Command.Vector),DeltaSeconds);
                        Wake(Body,Tick,this.MutableEvents);
                        break;
                    case PhysicsCommandType.Torque when Body.RigidBody is{MotionType:PhysicsMotionType.Dynamic}:
                        ApplyTorque(Body,Command.Vector,DeltaSeconds);
                        Wake(Body,Tick,this.MutableEvents);
                        break;
                    case PhysicsCommandType.SetVelocity when Body.RigidBody is{MotionType:PhysicsMotionType.Dynamic}:
                        Body.Velocity=new PhysicsVelocity{Linear=Command.Vector,Angular=Command.Point};
                        Body.DeferredLinearImpulse=default;
                        Body.DeferredAngularImpulse=default;
                        Wake(Body,Tick,this.MutableEvents);
                        break;
                    case PhysicsCommandType.Sleep when Body.RigidBody is{MotionType:PhysicsMotionType.Dynamic}:
                        if(!Body.IsSleeping){
                            // このティックのスリープ更新では直前のティックも数え、自然に静止したボディと同様に Sleep イベントを報告する。
                            Body.IsSleeping=true;
                            Body.SleepTicks=59;
                            Body.Velocity=PhysicsVelocity.Zero;
                            Body.DeferredLinearImpulse=default;
                            Body.DeferredAngularImpulse=default;
                        }
                        break;
                    case PhysicsCommandType.Teleport when Body.RigidBody is{MotionType:PhysicsMotionType.Dynamic}:
                    case PhysicsCommandType.KinematicTarget when Body.TerrainOwner==null&&
                        Body.RigidBody is{MotionType:PhysicsMotionType.Kinematic}:
                        if(Command.Rotation.TryNormalize(out LogicalQuaternion Rotation)){
                            Body.PrescribedTerrain=null;
                            if(Command.Type==PhysicsCommandType.KinematicTarget&&IsFixedCrossFrameSweepSurface(Body)){
                                var Spin=KinematicAngularVelocity(Body.Rotation,Rotation,this.KinematicTickDuration);
                                this.KinematicTargets[Body.StableId]=new(Body.Position,Body.Rotation,Command.Vector,Rotation,Spin);
                            }else{
                                Body.Position=Command.Vector;
                                Body.Rotation=Rotation;
                                this.Broadphase.Upsert(Body.StableId,this.CalculateBounds(Body));
                            }
                            Wake(Body,Tick,this.MutableEvents);
                        }else{
                            this.FaultBody(Body,Tick,PhysicsFaultType.InvalidQuaternion);
                        }
                        break;
                }
            }catch(OverflowException){
                Body.Position=PreviousPosition;
                Body.Rotation=PreviousRotation;
                Body.Velocity=PreviousVelocity;
                this.FaultBody(Body,Tick,PhysicsFaultType.NumericOverflow);
            }
        }
    }
    private static Logical.Vector3 KinematicAngularVelocity(LogicalQuaternion From,LogicalQuaternion To,LogicalScalar Seconds){
        if(From==To){return default;}
        if(!LogicalQuaternion.TryMultiply(To,From.Conjugate(),out var Delta)){throw new OverflowException();}
        var Axis=new Logical.Vector3(Delta.R,Delta.U,Delta.F);
        if(Axis==default){return default;}
        int Sign;
        if(Delta.W<LogicalScalar.Zero){
            Sign=-1;
        }else{
            Sign=1;
        }
        if(!Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(new(Axis.R,Axis.U,Axis.F),out var Magnitude,out var Unit)
            ||!AIGameEngine.Numerics.LogicalMath.TryAtan2(Magnitude,Abs(Delta.W),out var HalfAngle)){throw new OverflowException();}
        return new Logical.Vector3(Unit.R,Unit.U,Unit.F)*(HalfAngle*(2*Sign)/Seconds);
    }
    private Logical.Vector3 IntegratePositionWithCcd(Body Body,Logical.Vector3 Previous,Logical.Vector3 Predicted,LogicalScalar Seconds,out LogicalScalar Stop,
        out CcdContact?StaticContact,bool ContinueSphereSweep=false,bool SweepRotation=true){
        Stop=LogicalScalar.One;
        StaticContact=null;
        if(!ContinueSphereSweep&&Body.RigidBody is not{Ccd:PhysicsCcdMode.ContinuousStatic or PhysicsCcdMode.ContinuousDynamic}){return Predicted;}
        Logical.Vector3 Displacement=Predicted-Previous;
        var IsSphere=Body.Collider.Shape==ColliderShape.Sphere;
        var RotatingSphere=SweepRotation&&IsSphere&&!Body.Collider.IsTrigger&&Body.Collider.Center!=default&&Body.Velocity.Angular!=default;
        var Distance=LogicalScalar.Zero;
        Logical.Vector3 Direction=default;
        if(Displacement!=default){
            if(!Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(
                new(Displacement.R,Displacement.U,Displacement.F),out Distance,out var Unit)){throw new OverflowException();}
            Direction=new(Unit.R,Unit.U,Unit.F);
        }
        if(Distance.IsZero&&!RotatingSphere){return Predicted;}
        LogicalScalar DistanceScale;
        if(Distance.IsZero){
            DistanceScale=LogicalScalar.One;
        }else{
            DistanceScale=Distance;
        }
        PhysicsAabb StartBounds=this.CalculateBounds(Body,Previous);
        PhysicsAabb EndBounds=this.CalculateBounds(Body,Predicted);
        PhysicsAabb Swept=Combine(StartBounds,EndBounds);
        if(RotatingSphere){
            var Reach=Length(Body.Collider.Center)+Body.Collider.Radius;
            Swept=Combine(Swept,Combine(new(Previous,Previous),new(Predicted,Predicted)).ExpandClamped(Reach));
        }
        if(IsSphere){Swept=Swept.ExpandClamped(PhysicsNarrowPhase.TriangleHalfThickness);}
        Logical.Vector3 StartCenter;
        if(IsSphere
            &&PhysicsNarrowPhase.TryColliderCenter(this.CreateShape(Body,Previous),out var SphereCenter)){
            StartCenter=SphereCenter;
        }else{
            StartCenter=StartBounds.Min+(StartBounds.Max-StartBounds.Min)/2;
        }
        Logical.Vector3 HalfExtents=(StartBounds.Max-StartBounds.Min)/LogicalScalar.FromInt64(2);
        PhysicsRay Ray=new(StartCenter,Direction,Distance);
        this.QueryCandidates.Clear();
        this.Broadphase.Query(Swept,this.QueryCandidates);
        bool Found=false;
        LogicalScalar Earliest=DistanceScale;
        Logical.Vector3 HitNormal=default;
        Body?HitBody=null;
        bool HitSpherePair=false;
        LogicalScalar?ArcHit=null;
        LogicalQuaternion?HitRotation=null;
        Logical.Vector3?HitSurfacePoint=null;
        foreach(ulong StableId in this.QueryCandidates){
            if(StableId==Body.StableId){continue;}
            Body Other=this.Bodies[StableId];
            if(Other.RigidBody is not null||Other.Faulted||!CanCollide(Body,Other)){continue;}
            var SpherePair=IsSphere&&Other.Collider.Shape==ColliderShape.Sphere;
            LogicalScalar HitDistance;
            Logical.Vector3 RayNormal;
            Logical.Vector3?SurfacePoint=null;
            LogicalScalar?ArcTime=null;
            LogicalQuaternion?ArcRotation=null;
            var SphereBox=IsSphere&&Other.Collider.Shape==ColliderShape.Box;
            var SphereTerrain=IsSphere&&Other.Collider.Shape==ColliderShape.StaticTriangleMesh;
            if(RotatingSphere&&(SpherePair||SphereBox||SphereTerrain)){
                if(Other.Collider.IsTrigger){continue;}
                if(!TrySweepRotatingSphereAgainstStatic(Body,Other,Previous,Displacement,Seconds,out var Fraction,
                    out var PointOnTarget,out RayNormal,out var Rotation)){continue;}
                ArcTime=Fraction;
                ArcRotation=Rotation;
                HitDistance=DistanceScale*Fraction;
                SurfacePoint=PointOnTarget;
            }else if(Distance.IsZero){continue;}else if(SpherePair){
                if(!PhysicsNarrowPhase.TrySweepSphere(Ray,Displacement,Body.Collider.Radius,this.CreateShape(Other),out HitDistance,out RayNormal,out var Tangent)
                    ||Tangent){continue;}
            }else if(SphereBox){
                if(!PhysicsNarrowPhase.TrySweepSphereBox(StartCenter,Displacement,Body.Collider.Radius,this.CreateShape(Other),
                    out var Fraction,out var PointOnBox,out RayNormal)){continue;}
                HitDistance=Distance*Fraction;
                SurfacePoint=PointOnBox;
            }else if(SphereTerrain){
                var Inverse=Other.Rotation.Conjugate();
                if(Other.Asset is not{}Mesh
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
                ArcHit=ArcTime;
                HitRotation=ArcRotation;
            }
        }
        if(!Found||HitBody is null){return Predicted;}
        LogicalScalar Skin;
        if(HitSpherePair){
            Skin=Min(ContactSlop,Min(Body.Collider.Radius,HitBody.Collider.Radius)/16);
        }else{
            Skin=ContactSlop;
        }
        var OrderedImpact=ArcHit.HasValue||IsSphere&&!Body.Collider.IsTrigger&&Body.RigidBody?.Ccd==PhysicsCcdMode.ContinuousDynamic
            &&HitBody.Collider.Shape is ColliderShape.Sphere or ColliderShape.Box or ColliderShape.StaticTriangleMesh;
        LogicalScalar Travel;
        if(OrderedImpact){
            Travel=Earliest;
        }else{
            Travel=Max(LogicalScalar.Zero,Earliest-Skin);
        }
        Stop=ArcHit??Travel/DistanceScale;
        Logical.Vector3 選んだ値6;
        if(ArcHit.HasValue){
            選んだ値6=Displacement*Stop;
        }else{
            選んだ値6=Direction*Travel;
        }
        Logical.Vector3 Result=Previous+選んだ値6;
        Body First;
        if(Body.StableId<HitBody.StableId){
            First=Body;
        }else{
            First=HitBody;
        }
        Body Second;
        if(ReferenceEquals(First,Body)){
            Second=HitBody;
        }else{
            Second=Body;
        }
        Logical.Vector3 Normal;
        if(ReferenceEquals(First,Body)){
            Normal=-HitNormal;
        }else{
            Normal=HitNormal;
        }
        var Point=HitSurfacePoint??(StartCenter+Direction*Earliest);
        if(HitSpherePair&&!ArcHit.HasValue){Point-=HitNormal*Body.Collider.Radius;}
        LogicalScalar 選んだ値7;
        if(ArcHit.HasValue){
            選んだ値7=LogicalScalar.Zero;
        }else{
            選んだ値7=Skin;
        }
        PhysicsContactCandidate Contact=new(Point,Normal,選んだ値7,uint.MaxValue);
        if(OrderedImpact){StaticContact=new(First.StableId,Second.StableId,Contact,ImpactRotation:HitRotation);}else{this.CcdContacts.Add(new(First.StableId,Second.StableId,Contact,Body.StableId));}
        return Result;
    }
    private bool TrySweepRotatingSphereAgainstStatic(Body Moving,Body Target,Logical.Vector3 Pivot,
        Logical.Vector3 Displacement,LogicalScalar Seconds,out LogicalScalar Fraction,out Logical.Vector3 Point,
        out Logical.Vector3 Outward,out LogicalQuaternion ImpactRotation){
        Fraction=default;
        Point=Outward=default;
        ImpactRotation=default;
        var Curve=new SphereArc(Moving.Rotation,Moving.Velocity.Angular,Seconds,Moving.Collider.Center);
        if(Target.Collider.Shape==ColliderShape.StaticTriangleMesh){
            if(!this.TrySweepRotatingSphereAgainstTerrain(Target,Curve,Pivot,Displacement,Moving.Collider.Radius,
                out Fraction,out Point,out Outward)){return false;}
            ImpactRotation=Curve.RotationAt(Fraction);
            return true;
        }
        if(!Target.Rotation.TryRotate(Target.Collider.Center,out var TargetOffset)){return false;}
        var TargetCenter=Target.Position+TargetOffset;
        var PivotRelative=Pivot-TargetCenter;
        var AngularTravel=Curve.AngularTravel;
        var Turn=Length(AngularTravel);
        var AngularTravelBound=Turn*Length(Moving.Collider.Center);
        var TravelBound=Length(Displacement)+AngularTravelBound;
        var AccelerationBound=Turn*AngularTravelBound;
        if(Target.Collider.Shape==ColliderShape.Box){
            var Inverse=Target.Rotation.Conjugate();
            var PointOnBox=default(Logical.Vector3);
            if(!TrySweepCurvedContact(LogicalScalar.Zero,LogicalScalar.One,Moving.Collider.Radius/1_048_576,
                TravelBound,AccelerationBound,SampleBox,out Fraction,out Outward)){return false;}
            if(!Target.Rotation.TryRotate(PointOnBox,out var SurfaceOffset)){return false;}
            Point=TargetCenter+SurfaceOffset;
            (LogicalScalar Gap,Logical.Vector3 Normal,Logical.Vector3 Velocity)SampleBox(LogicalScalar Time){
                var(Separation,Velocity)=Sample(Time);
                if(!Inverse.TryRotate(Separation,out var LocalCenter)
                    ||!PhysicsNarrowPhase.TryBoxDistance(LocalCenter,Target.Collider.HalfExtents,out var Distance,
                        out PointOnBox,out var LocalNormal)
                    ||!Target.Rotation.TryRotate(LocalNormal,out var Normal)){throw new OverflowException();}
                return(Distance-Moving.Collider.Radius,Normal,Velocity);
            }
        }else{
            if(!TrySweepSphereCurve(LogicalScalar.Zero,LogicalScalar.One,Moving.Collider.Radius,Target.Collider.Radius,
                TravelBound,AccelerationBound,Sample,out Fraction,out Outward)){return false;}
            Point=TargetCenter+Outward*Target.Collider.Radius;
        }
        ImpactRotation=Curve.RotationAt(Fraction);
        return true;
        (Logical.Vector3 Separation,Logical.Vector3 Velocity)Sample(LogicalScalar Time){
            var Arm=Curve.ArmAt(Time);
            return(PivotRelative+Displacement*Time+Arm,Displacement+Logical.Vector3.Cross(AngularTravel,Arm));
        }
    }
    private bool TrySweepRotatingSphereAgainstTerrain(Body Target,SphereArc Curve,Logical.Vector3 Pivot,
        Logical.Vector3 Displacement,LogicalScalar Radius,out LogicalScalar Time,out Logical.Vector3 Point,out Logical.Vector3 Outward){
        Time=LogicalScalar.One;
        Point=Outward=default;
        var Inverse=Target.Rotation.Conjugate();
        if(Target.Asset is not{}Mesh
            ||!Inverse.TryRotate(Pivot-Target.Position,out var LocalPivot)
            ||!Inverse.TryRotate(Displacement,out var LocalDisplacement)
            ||!Inverse.TryRotate(Curve.AngularTravel,out var LocalTurn)){return false;}
        var EffectiveRadius=Radius+PhysicsNarrowPhase.TriangleHalfThickness;
        var ArmLength=Length(Curve.LocalCenter);
        var Turn=Length(LocalTurn);
        var AngularTravelBound=Turn*ArmLength;
        var TravelBound=Length(LocalDisplacement)+AngularTravelBound;
        var AccelerationBound=Turn*AngularTravelBound;
        var End=LocalPivot+LocalDisplacement;
        var Bounds=Combine(new(LocalPivot,LocalPivot),new(End,End)).ExpandClamped(ArmLength+EffectiveRadius);
        var Triangles=this.RotationalTerrainCandidates;
        Triangles.Clear();
        Mesh.QueryTriangles(Bounds,Triangles);
        var BestFeature=int.MaxValue;
        Logical.Vector3 BestPoint=default,BestNormal=default;
        foreach(var Triangle in Triangles){
            Mesh.GetTriangle(Triangle,out var A,out var B,out var C);
            if(!PhysicsNarrowPhase.TriangleTouches(Bounds,A,B,C)){continue;}
            Logical.Vector3 SamplePoint=default;
            if(!TrySweepCurvedContact(LogicalScalar.Zero,Time,Radius/1_048_576,TravelBound,AccelerationBound,
                SampleTriangle,out var At,out var Normal)||At==Time&&Triangle>=BestFeature){continue;}
            Time=At;
            BestFeature=Triangle;
            BestPoint=SamplePoint;
            BestNormal=Normal;
            (LogicalScalar Gap,Logical.Vector3 Normal,Logical.Vector3 Velocity)SampleTriangle(LogicalScalar Fraction){
                if(!Inverse.TryRotate(Curve.ArmAt(Fraction),out var Arm)
                    ||!PhysicsNarrowPhase.TryTriangleDistance(LocalPivot+LocalDisplacement*Fraction+Arm,A,B,C,
                        out var Distance,out SamplePoint,out var Unit)){throw new OverflowException();}
                return(Distance-EffectiveRadius,Unit,LocalDisplacement+Logical.Vector3.Cross(LocalTurn,Arm));
            }
        }
        if(BestFeature==int.MaxValue||!Target.Rotation.TryRotate(BestPoint,out var Surface)
            ||!Target.Rotation.TryRotate(BestNormal,out Outward)){return false;}
        Point=Target.Position+Surface;
        return true;
    }
    private static bool TrySweepSphereCurve(LogicalScalar Start,LogicalScalar End,LogicalScalar FirstRadius,LogicalScalar SecondRadius,
        LogicalScalar TravelBound,LogicalScalar AccelerationBound,Func<LogicalScalar,(Logical.Vector3 Separation,Logical.Vector3 Velocity)>Sample,
        out LogicalScalar Time,out Logical.Vector3 Normal){
        var Radius=FirstRadius+SecondRadius;
        var Tolerance=Min(FirstRadius,SecondRadius)/1_048_576;
        return TrySweepCurvedContact(Start,End,Tolerance,TravelBound,AccelerationBound,SampleContact,out Time,out Normal);
        (LogicalScalar Gap,Logical.Vector3 Normal,Logical.Vector3 Velocity)SampleContact(LogicalScalar At){
            var(Relative,Velocity)=Sample(At);
            if(!Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(new(Relative.R,Relative.U,Relative.F),
                out var LengthToCenter,out var Unit)){throw new OverflowException();}
            return(LengthToCenter-Radius,new(Unit.R,Unit.U,Unit.F),Velocity);
        }
    }
    private static bool TrySweepCurvedContact(LogicalScalar Start,LogicalScalar End,LogicalScalar Tolerance,
        LogicalScalar TravelBound,LogicalScalar AccelerationBound,
        Func<LogicalScalar,(LogicalScalar Gap,Logical.Vector3 Normal,Logical.Vector3 Velocity)>Sample,
        out LogicalScalar Time,out Logical.Vector3 Normal){
        Time=Start;
        Normal=default;
        if(TravelBound.IsZero){return false;}
        for(var Iteration=0;Iteration<128;Iteration++){
            var(Gap,Outward,Velocity)=Sample(Time);
            var Remaining=End-Time;
            LogicalScalar Step;
            if(Gap<=Tolerance){
                Normal=Outward;
                var RadialSpeed=Logical.Vector3.Dot(Velocity,Normal);
                if(RadialSpeed<LogicalScalar.Zero){return true;}
                // 凸形状までの距離は直進では凸。軌道の加速度の上限から、離反が続く区間を飛ばせる。
                if(RadialSpeed.IsZero||AccelerationBound.IsZero){break;}
                Step=Min(Remaining,(RadialSpeed/AccelerationBound)/2);
            }else{
                if(Remaining.IsZero||Gap-Tolerance>TravelBound*Remaining){break;}
                Step=Min(Remaining,(Gap/TravelBound)/2);
            }
            if(Step.IsZero){break;}
            Time+=Step;
        }
        return false;
    }
    private void RecordSphereMotion(Body Body,Logical.Vector3 Start,LogicalQuaternion Rotation,
        Logical.Vector3 Displacement,LogicalScalar Stop,CcdContact?StaticContact=null,LogicalScalar Seconds=default){
        if(!PhysicsNarrowPhase.TryColliderCenter(this.CreateShape(Body,Start,Rotation),out var Center)){return;}
        this.SphereMotions.Add(CreateSphereMotion(Body,Start,Center,Displacement,LogicalScalar.Zero,Stop,
            Body.RigidBody?.Ccd==PhysicsCcdMode.ContinuousDynamic,StaticContact,Rotation,Seconds));
    }
    private static SphereMotion CreateSphereMotion(Body Body,Logical.Vector3 Start,Logical.Vector3 Center,
        Logical.Vector3 Displacement,LogicalScalar StartTime,LogicalScalar Stop,bool CanSweep,CcdContact?StaticContact,
        LogicalQuaternion Rotation,LogicalScalar Seconds){
        var Radius=Body.Collider.Radius;
        var Extents=new Logical.Vector3(Radius,Radius,Radius);
        var Travel=Displacement*(Stop-StartTime);
        var Swept=Combine(PhysicsAabb.FromCenterHalfExtents(Center,Extents),PhysicsAabb.FromCenterHalfExtents(Center+Travel,Extents));
        SphereArc?Arc=null;
        if(!Seconds.IsZero&&Body.Collider.Center!=default&&Body.Velocity.Angular!=default){
            Arc=new(Rotation,Body.Velocity.Angular,Seconds,Body.Collider.Center);
            var End=Start+Travel;
            Swept=Combine(new(Start,Start),new(End,End)).ExpandClamped(Length(Body.Collider.Center)+Radius);
        }
        return new(Body,Start,Center,Displacement,StartTime,Stop,Swept,CanSweep,StaticContact,Arc);
    }
    internal void FindSpherePairs(){
        this.SpherePairs.Clear();
        this.SphereMotions.Sort(static(Left,Right)=>{
            int Order=Left.Bounds.Min.R.CompareTo(Right.Bounds.Min.R);
            if(Order!=0){
                return Order;
            }else{
                return Left.Body.StableId.CompareTo(Right.Body.StableId);
            }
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
                if(this.SolvedSpherePairs.ContainsKey(Key)){continue;}
                (int,int)選んだ値8;
                if(LeftId<RightId){
                    選んだ値8=(I,J);
                }else{
                    選んだ値8=(J,I);
                }
                this.SpherePairs.Add(選んだ値8);
            }
        }
    }
    internal void BeginSphereSweeps(){
        this.SolvedSpherePairs.Clear();
        this.FindSpherePairs();
    }
    private void ResolveSphereSweeps(ulong Tick,LogicalScalar DeltaSeconds){
        this.BeginSphereSweeps();
        var CurrentTime=LogicalScalar.Zero;
        while(this.TryFindSphereImpact(CurrentTime,DeltaSeconds,out var Impact)){
            this.ApplySphereImpact(Impact,Tick,DeltaSeconds);
            CurrentTime=Impact.Time;
        }
        this.EndSphereSweeps();
    }
    internal readonly record struct SphereImpact(LogicalScalar Time,Logical.Vector3 Normal,(ulong First,ulong Second)Key,
        int SpherePair,int TerrainSphere,int TerrainIndex,Logical.Vector3 TerrainPoint,int StaticSphere);
    internal bool TryFindSphereImpact(LogicalScalar CurrentTime,LogicalScalar DeltaSeconds,out SphereImpact Impact){
        if(this.SphereMotions.Count==0){
            Impact=default;
            return false;
        }
        int Selected=-1;
        var Earliest=LogicalScalar.One;
        var Normal=Logical.Vector3.Zero;
        var BestKey=(ulong.MaxValue,ulong.MaxValue);
        for(int Index=0;Index<this.SpherePairs.Count;Index++){
            var(FirstIndex,SecondIndex)=this.SpherePairs[Index];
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
        int HitTerrain=-1;
        Logical.Vector3 TerrainPoint=default;
        for(int Index=0;Index<this.SphereMotions.Count;Index++){
            var Sphere=this.SphereMotions[Index];
            if(Sphere.Body.Faulted){continue;}
            for(int TerrainIndex=0;TerrainIndex<this.TerrainMotions.Count;TerrainIndex++){
                var Terrain=this.TerrainMotions[TerrainIndex];
                var Cell=Terrain.Cell;
                if(!Sphere.CanSweep&&(Sphere.Body.RigidBody?.Ccd!=PhysicsCcdMode.ContinuousStatic
                    ||!this.KinematicTargets.ContainsKey(Cell.StableId))){continue;}
                if(Cell.Faulted||Cell.TerrainOwner?.Faulted==true||!CanCollide(Sphere.Body,Cell)||!Sphere.Bounds.Intersects(Terrain.Bounds)){continue;}
                var Key=(Math.Min(Sphere.Body.StableId,Cell.StableId),Math.Max(Sphere.Body.StableId,Cell.StableId));
                if(this.SolvedSpherePairs.ContainsKey(Key)
                    ||!this.TrySweepTerrain(Sphere,Terrain,CurrentTime,DeltaSeconds,out var Time,out var HitPoint,out var Outward)
                    ||Time>Earliest||Time==Earliest&&PairKeyComparer.Instance.Compare(Key,BestKey)>=0){continue;}
                TerrainSphere=Index;
                HitTerrain=TerrainIndex;
                TerrainPoint=HitPoint;
                Earliest=Time;
                if(Key.Item1==Cell.StableId){
                    Normal=Outward;
                }else{
                    Normal=-Outward;
                }
                BestKey=Key;
            }
        }
        var StaticSphere=-1;
        for(var Index=0;Index<this.SphereMotions.Count;Index++){
            var Sphere=this.SphereMotions[Index];
            if(Sphere.StaticContact is not{}Contact||Sphere.Stop<CurrentTime||Sphere.Stop>Earliest){continue;}
            var Key=(Contact.First,Contact.Second);
            if(this.SolvedSpherePairs.ContainsKey(Key)||Sphere.Stop==Earliest&&PairKeyComparer.Instance.Compare(Key,BestKey)>=0){continue;}
            StaticSphere=Index;
            Earliest=Sphere.Stop;
            Normal=Contact.Contact.Normal;
            BestKey=Key;
        }
        Impact=new(Earliest,Normal,BestKey,Selected,TerrainSphere,HitTerrain,TerrainPoint,StaticSphere);
        return StaticSphere>=0||TerrainSphere>=0||Selected>=0;
    }
    internal void ApplySphereImpact(in SphereImpact Impact,ulong Tick,LogicalScalar DeltaSeconds){
        var(Earliest,Normal,BestKey,Selected,TerrainSphere,HitTerrain,TerrainPoint,StaticSphere)=Impact;
        if(StaticSphere>=0){
            var Motion=this.SphereMotions[StaticSphere];
            var Proposal=Motion.StaticContact!.Value;
            if(Proposal.ImpactRotation is{}Rotation){Motion.Body.Rotation=Rotation;}
            var Applied=SolveCcdImpact(this.Bodies[BestKey.First],this.Bodies[BestKey.Second],Proposal.Contact.Position,Normal,
                Tick,this.MutableEvents,DeltaSeconds);
            this.SolvedSpherePairs.Add(BestKey,Earliest);
            this.CcdContacts.Add(Proposal with{AppliedImpulse=Applied});
            this.ContinueSphereMotion(StaticSphere,Earliest,DeltaSeconds,Proposal.ImpactRotation.HasValue);
            this.FindSpherePairs();
            return;
        }
        if(TerrainSphere>=0){
            this.ResolveTerrainImpact(TerrainSphere,this.TerrainMotions[HitTerrain],BestKey,TerrainPoint,Normal,Earliest,Tick,DeltaSeconds);
            this.FindSpherePairs();
            return;
        }
        var(HitFirst,HitSecond)=this.SpherePairs[Selected];
        var A=this.SphereMotions[HitFirst];
        var B=this.SphereMotions[HitSecond];
        var FirstCenter=A.LocalCenterAt(Earliest);
        var SecondCenter=B.LocalCenterAt(Earliest);
        var FirstRadius=A.Body.Collider.Radius;
        var Point=FirstCenter+Normal*FirstRadius;
        // CCD の接触記録にはソルバーの許容幅でなく、衝突時の球体の貫入量を入れる。
        var Penetration=MeasureSpherePenetration(FirstCenter,FirstRadius,SecondCenter,B.Body.Collider.Radius)??LogicalScalar.Zero;
        this.ClipSphereMotion(HitFirst,Earliest,ApplyArc:true);
        this.ClipSphereMotion(HitSecond,Earliest,ApplyArc:true);
        this.SolvedSpherePairs.Add(BestKey,Earliest);
        var Candidate=new PhysicsContactCandidate(Point,Normal,Penetration,uint.MaxValue);
        // 先行する静的接触の力積はティック末尾に処理する。その軌道を先に反発させない。
        if((A.Stop==LogicalScalar.One||Earliest<A.Stop)&&(B.Stop==LogicalScalar.One||Earliest<B.Stop)){
            var Applied=SolveCcdImpact(A.Body,B.Body,Point,Normal,Tick,this.MutableEvents,DeltaSeconds);
            this.CcdContacts.Add(new(A.Body.StableId,B.Body.StableId,Candidate,AppliedImpulse:Applied));
            this.ContinueSphereMotion(HitFirst,Earliest,DeltaSeconds,A.Body.Collider.Center!=default);
            this.ContinueSphereMotion(HitSecond,Earliest,DeltaSeconds,B.Body.Collider.Center!=default);
            // 反発後に初期の掃引範囲から外れた軌道も、新しい候補を作る。
            this.FindSpherePairs();
        }else{
            this.CcdContacts.Add(new(A.Body.StableId,B.Body.StableId,Candidate));
            this.SpherePairs.RemoveAt(Selected);
        }
    }
    internal void EndSphereSweeps(){
        this.SpherePairs.Clear();
        this.SphereMotions.Clear();
        this.TerrainMotions.Clear();
        this.CrossFrameSweepTree?.Clear();
        this.CrossFrameRoutedTerrainTree?.Clear();
    }
    private DeterministicAabbTree?CrossFrameSweepTree;
    private DeterministicAabbTree?CrossFrameRoutedTerrainTree;
    internal void IndexCrossFrameSweeps(){
        var Tree=this.CrossFrameSweepTree??=new();
        Tree.Clear();
        for(var Index=0;Index<this.SphereMotions.Count;Index++){
            var Motion=this.SphereMotions[Index];
            if(!Motion.Body.Faulted){Tree.Upsert((ulong)Index+1,Motion.Bounds);}
        }
        this.CrossFrameRoutedTerrainTree?.Clear();
        for(var Index=0;Index<this.TerrainMotions.Count;Index++){
            var Motion=this.TerrainMotions[Index];
            if(Motion.IncludeCrossFrame&&!Motion.Cell.Faulted){
                (this.CrossFrameRoutedTerrainTree??=new()).Upsert((ulong)Index+1,Motion.Bounds);
            }
        }
    }
    internal readonly record struct SphereSweepWindow(LogicalScalar Start,LogicalScalar Seconds){
        internal LogicalScalar End=>this.Start+this.Seconds;
        internal LogicalScalar TimeAt(LogicalScalar Fraction)=>this.Start+this.Seconds*Fraction;
        internal LogicalScalar FractionAt(LogicalScalar Time)=>
            Clamp((Time-this.Start)/this.Seconds,LogicalScalar.Zero,LogicalScalar.One);
    }
    internal readonly record struct CrossFrameSphereHit(LogicalScalar Time,Logical.Vector3 Normal,int First,int Second,
        (ulong First,ulong Second)Key,Logical.Vector3 FrameOffsetAtContact,CrossFrameTerrainContact?TerrainContact=null,
        Logical.Vector3 FrameVelocityAdjustment=default,RotatingSphereFrames?RotatingFrames=null,bool UseBodyRotation=false);
    internal readonly record struct CrossFrameMotionNode(ReferenceFrameId Frame,ReferenceFrameId Parent,FramePose EndPose,
        FrameMotion Motion,FrameAcceleration Acceleration,AngularTrajectory?Trajectory=null){
        internal CrossFrameLinearMotion Translation=>new(this.Motion.Linear,this.Acceleration.Linear);
        internal Logical.Vector3 AngularBefore(LogicalScalar Seconds)=>this.Motion.Angular-this.Acceleration.Angular*Seconds;
        internal LogicalQuaternion RotationBefore(LogicalScalar Seconds){
            if(this.Trajectory is{}Path){return Path.RotationBefore(Seconds);}
            if(this.Acceleration.Angular==default){return IntegrateRotation(this.EndPose.Rotation,this.Motion.Angular,-Seconds);}
            // 軸が一定なら各時刻の回転が可換なので、角速度を積分して末尾の姿勢から戻せる。
            var Sweep=-(this.Motion.Angular*Seconds)+(this.Acceleration.Angular*Seconds)*Seconds/2;
            return RotateBySweep(this.EndPose.Rotation,Sweep);
        }
    }
    internal sealed class AngularTrajectory{
        private readonly LogicalScalar Duration;
        private readonly Logical.Vector3 Spin;
        private readonly Logical.Vector3 Acceleration;
        private readonly LogicalQuaternion[]Poses;
        internal AngularTrajectory(LogicalQuaternion EndPose,Logical.Vector3 Spin,Logical.Vector3 Acceleration,LogicalScalar Duration){
            this.Duration=Duration;
            this.Spin=Spin;
            this.Acceleration=Acceleration;
            var Span=Max(Length(Spin),Length(Spin-Acceleration*Duration))*Duration;
            var Count=1;
            var MaximumTurn=LogicalScalar.FromRatio(1,32);
            while(Span>MaximumTurn){
                if(Count==8192){throw new OverflowException("Changing-axis rotation exceeds the supported sweep per tick.");}
                Span/=2;
                Count*=2;
            }
            this.Poses=new LogicalQuaternion[Count+1];
            this.Poses[0]=EndPose;
            for(var Index=1;Index<this.Poses.Length;Index++){
                this.Poses[Index]=this.Advance(this.Poses[Index-1],this.TimeAt(Index-1),this.TimeAt(Index));
            }
        }
        private LogicalScalar TimeAt(int Index)=>this.Duration*LogicalScalar.FromRatio(Index,this.Poses.Length-1);
        internal LogicalQuaternion RotationBefore(LogicalScalar Seconds){
            var Low=0;
            var High=this.Poses.Length-1;
            while(High-Low>1){
                var Mid=(Low+High)/2;
                if(this.TimeAt(Mid)<=Seconds){Low=Mid;}else{High=Mid;}
            }
            if(Seconds==this.Duration){return this.Poses[^1];}
            return this.Advance(this.Poses[Low],this.TimeAt(Low),Seconds);
        }
        private LogicalQuaternion Advance(LogicalQuaternion Pose,LogicalScalar From,LogicalScalar To){
            var Step=To-From;
            var StartSweep=(this.Acceleration*From-this.Spin)*Step;
            var EndSweep=(this.Acceleration*To-this.Spin)*Step;
            // 一次の角速度に対する4次の Magnus 展開。交換子で回転順序の効果を反映する。
            var Sweep=(StartSweep+EndSweep)/2-Logical.Vector3.Cross(StartSweep,EndSweep)/12;
            return RotateBySweep(Pose,Sweep);
        }
    }
    private static LogicalQuaternion RotateBySweep(LogicalQuaternion Rotation,Logical.Vector3 Sweep){
        if(Sweep==default){return Rotation;}
        if(!Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(new(Sweep.R,Sweep.U,Sweep.F),out var Angle,out var Direction)
            ||!LogicalQuaternion.TryCreateAxisAngle(new(Direction.R,Direction.U,Direction.F),Angle,out var Delta)
            ||!LogicalQuaternion.TryMultiply(Delta,Rotation,out var Pose)||!Pose.TryNormalize(out var Result)){
            throw new OverflowException("Cross-frame orientation cannot be represented.");
        }
        return Result;
    }
    internal sealed class CrossFrameRootMotion(ReferenceFrameId Frame,CrossFrameMotionNode[]Nodes){
        internal ReferenceFrameId FrameId=>Frame;
        internal CrossFrameMotionNode[]Path=>Nodes;
        internal bool HasRotation{get;}=Nodes.Any(Node=>Node.Motion.Angular!=default||Node.Acceleration.Angular!=default);
        internal static bool HasFixedAxes(ReferenceFrameSnapshot Frames,ReferenceFrameId Frame){
            for(var Current=Frame;Current!=Frames.Root;){
                if(!Frames.TryGetParent(Current,out var Parent)||!Frames.TryGetLocalKinematics(Current,out var Motion,out var Acceleration)
                    ||Motion.Angular!=default||Acceleration.Angular!=default){return false;}
                Current=Parent;
            }
            return true;
        }
        internal static bool TryCreate(ReferenceFrameSnapshot Frames,ReferenceFrameId Frame,LogicalScalar TickSeconds,out CrossFrameRootMotion Result){
            Result=null!;
            List<CrossFrameMotionNode>Path=[];
            for(var Current=Frame;Current!=Frames.Root;){
                if(!Frames.TryGetParent(Current,out var Parent)
                    ||!Frames.TryGetLocalKinematics(Current,out var Motion,out var Acceleration)){return false;}
                var Pose=Frames.GetPose(Current);
                if(Pose.Scale!=Logical.Vector3.One){return false;}
                AngularTrajectory?Trajectory;
                if(HasFixedRotationAxis(Motion.Angular,Acceleration.Angular)){
                    Trajectory=null;
                }else{
                    Trajectory=new AngularTrajectory(Pose.Rotation,Motion.Angular,Acceleration.Angular,TickSeconds);
                }
                Path.Add(new(Current,Parent,Pose,Motion,Acceleration,Trajectory));
                Current=Parent;
            }
            Result=new(Frame,Path.ToArray());
            return true;
        }
        private static bool HasFixedRotationAxis(Logical.Vector3 Spin,Logical.Vector3 Acceleration){
            if(Spin==default||Acceleration==default){return true;}
#if CGE_NUMERIC_FLOAT || CGE_NUMERIC_DOUBLE
            return Logical.Vector3.Cross(Spin,Acceleration)==default;
#else
            var R=ProfileScalarMath.ReadFixedInteger(Spin.R);
            var U=ProfileScalarMath.ReadFixedInteger(Spin.U);
            var F=ProfileScalarMath.ReadFixedInteger(Spin.F);
            var AR=ProfileScalarMath.ReadFixedInteger(Acceleration.R);
            var AU=ProfileScalarMath.ReadFixedInteger(Acceleration.U);
            var AF=ProfileScalarMath.ReadFixedInteger(Acceleration.F);
            return(R*AU-U*AR).IsZero&&(R*AF-F*AR).IsZero&&(U*AF-F*AU).IsZero;
#endif
        }
        internal LogicalScalar TravelBelowTop(int Depth,LogicalScalar Radius,LogicalScalar BeforeStart,LogicalScalar BeforeEnd){
            var Duration=BeforeStart-BeforeEnd;
            var Travel=LogicalScalar.Zero;
            for(var Index=0;Index<Depth;Index++){
                var Node=Nodes[Index];
                var AngularBound=Max(Length(Node.AngularBefore(BeforeStart)),Length(Node.AngularBefore(BeforeEnd)));
                Travel+=(AngularBound*Duration)*Radius;
                if(Index==Depth-1){break;}
                var LinearBound=Max(Length(Node.Translation.VelocityBefore(BeforeStart)),Length(Node.Translation.VelocityBefore(BeforeEnd)))*Duration;
                Travel+=LinearBound;
                Radius+=Length(Node.EndPose.Position+Node.Translation.OffsetBefore(BeforeStart))+LinearBound;
            }
            return Travel;
        }
        internal(Logical.Vector3 Center,Logical.Vector3 Velocity,LogicalQuaternion Rotation)SampleBelowTop(int Depth,
            LogicalScalar BeforeEnd,Logical.Vector3 Center,Logical.Vector3 Velocity){
            var Rotation=LogicalQuaternion.Identity;
            for(var Index=0;Index<Depth;Index++){
                var Node=Nodes[Index];
                var LocalRotation=Node.RotationBefore(BeforeEnd);
                if(!LocalRotation.TryRotate(Center,out Center)||!LocalRotation.TryRotate(Velocity,out Velocity)
                    ||!LogicalQuaternion.TryMultiply(LocalRotation,Rotation,out Rotation)){
                    throw new OverflowException("Cross-frame rotating sphere hierarchy cannot be represented.");
                }
                Velocity+=Logical.Vector3.Cross(Node.AngularBefore(BeforeEnd),Center);
                if(Index==Depth-1){break;}
                Center+=Node.EndPose.Position+Node.Translation.OffsetBefore(BeforeEnd);
                Velocity+=Node.Translation.VelocityBefore(BeforeEnd);
            }
            return(Center,Velocity,Rotation);
        }
        internal LogicalQuaternion OrientationBefore(LogicalScalar Seconds){
            var Rotation=LogicalQuaternion.Identity;
            foreach(var Node in Nodes){
                if(!LogicalQuaternion.TryMultiply(Node.RotationBefore(Seconds),Rotation,out Rotation)){
                    throw new OverflowException("Terrain reaction orientation cannot be represented.");
                }
            }
            if(!Rotation.TryNormalize(out var Result)){throw new OverflowException("Terrain reaction orientation cannot be normalized.");}
            return Result;
        }
        internal PhysicsAabb ProjectSweep(PhysicsAabb Projected,PhysicsAabb Local,LogicalScalar Seconds){
            if(Nodes.Length==0){return Projected;}
            try{
                var Radius=BoundsRadius(Local);
                return Nodes[^1].Translation.IncludeSweep(Projected,Seconds)
                    .ExpandClamped(this.TravelBelowTop(Nodes.Length,Radius,Seconds,default));
            }catch(OverflowException){
                return new(new(LogicalScalar.MinValue,LogicalScalar.MinValue,LogicalScalar.MinValue),
                    new(LogicalScalar.MaxValue,LogicalScalar.MaxValue,LogicalScalar.MaxValue));
            }
        }
    }
    internal readonly record struct RotatingSphereFrames(CrossFrameRootMotion First,CrossFrameRootMotion Second){
        internal(int First,int Second)RelativeDepths(){
            var A=this.First.Path.Length;
            var B=this.Second.Path.Length;
            while(A>0&&B>0&&this.First.Path[A-1].Frame==this.Second.Path[B-1].Frame){A--;B--;}
            return(A,B);
        }
        internal ReferenceFrameSnapshot AtImpact(ReferenceFrameId Root,LogicalScalar BeforeEnd,CrossFrameRootMotion?Receiver=null){
            var Graph=new ReferenceFrameGraph(Root);
            HashSet<ReferenceFrameId>Added=[];
            Add(this.First);
            Add(this.Second);
            if(Receiver!=null){Add(Receiver);}
            if(!Graph.TryCommit(1,out var Result,out var Error)){throw new InvalidOperationException(Error.Message);}
            return Result;
            void Add(CrossFrameRootMotion Sample){
                for(var Index=Sample.Path.Length-1;Index>=0;Index--){
                    var Node=Sample.Path[Index];
                    if(!Added.Add(Node.Frame)){continue;}
                    var Pose=Node.EndPose with{
                        Position=Node.EndPose.Position+Node.Translation.OffsetBefore(BeforeEnd),
                        Rotation=Node.RotationBefore(BeforeEnd)
                    };
                    Graph.Add(Node.Frame,Node.Parent,Pose);
                    Graph.SetPose(Node.Frame,Pose,new(Node.Translation.VelocityBefore(BeforeEnd),Node.AngularBefore(BeforeEnd)),Node.Acceleration);
                }
            }
        }
    }
    internal readonly record struct CrossFrameTerrainContact(Logical.Vector3 ArmInSphere,Logical.Vector3 PointInTerrain,
        Logical.Vector3?VelocityAtPoint=null,CrossFrameRootMotion?ReactionFrame=null);
    internal readonly record struct CrossFrameLinearMotion(Logical.Vector3 EndVelocity,Logical.Vector3 Acceleration){
        internal Logical.Vector3 OffsetBefore(LogicalScalar Seconds)=>
            -(this.EndVelocity*Seconds)+(this.Acceleration*Seconds)*Seconds/2;
        internal Logical.Vector3 VelocityBefore(LogicalScalar Seconds)=>this.EndVelocity-this.Acceleration*Seconds;
        internal PhysicsAabb IncludeSweep(PhysicsAabb Bounds,LogicalScalar Seconds)=>
            Bounds.IncludeTranslationClamped(-(this.EndVelocity*Seconds))
                .IncludeTranslationClamped((this.Acceleration*Seconds)*Seconds/2);
        internal static bool TryBetween(ReferenceFrameSnapshot Frames,ReferenceFrameId Source,ReferenceFrameId Target,
            out CrossFrameLinearMotion Result,out LogicalQuaternion Rotation){
            Result=default;
            Rotation=default;
            if(!CrossFrameRootMotion.HasFixedAxes(Frames,Source)||!CrossFrameRootMotion.HasFixedAxes(Frames,Target)
                ||!Frames.TryTransformRigidMotion(default,default,Source,Target,out _,out Rotation,out var Motion)
                ||!Frames.TryGetRelativeFixedAxisAcceleration(Source,Target,out var Acceleration)){return false;}
            Result=new(Motion.Linear,Acceleration);
            return true;
        }
    }
    internal readonly record struct CrossFrameSweepInterval(SphereSweepWindow FirstWindow,SphereSweepWindow SecondWindow,
        LogicalScalar TickEnd,LogicalScalar Start,LogicalScalar End,CrossFrameLinearMotion SecondInFirst,CrossFrameLinearMotion FirstInSecond){
        internal Logical.Vector3 SecondOffsetAt(LogicalScalar Time)=>this.SecondInFirst.OffsetBefore(this.TickEnd-Time);
        internal Logical.Vector3 FirstVelocityInSecond=>this.FirstInSecond.EndVelocity;
    }
    internal bool TryFindCrossFrameSphereImpact(DeterministicPhysicsWorld Other,ReferenceFrameSnapshot Frames,
        ReferenceFrameId FirstFrame,ReferenceFrameId SecondFrame,Func<PhysicsAabb,PhysicsAabb>Project,
        CrossFrameSweepInterval Interval,
        Dictionary<(ReferenceFrameId First,ReferenceFrameId Second,ulong FirstId,ulong SecondId),LogicalScalar>Solved,
        out CrossFrameSphereHit Impact){
        CrossFrameSphereHit?Best=null;
        var Start=Interval.Start;
        var SecondOffset=Interval.SecondOffsetAt(Start);
        var FirstStart=Interval.FirstWindow.FractionAt(Start);
        var SecondStart=Interval.SecondWindow.FractionAt(Start);
        this.CrossFrameSweepTree!.VisitPairs(Other.CrossFrameSweepTree!,
            Bounds=>Interval.FirstInSecond.IncludeSweep(Project(Bounds),Interval.TickEnd-Start),(FirstIndex,SecondIndex)=>{
            var A=this.SphereMotions[(int)FirstIndex-1];
            var B=Other.SphereMotions[(int)SecondIndex-1];
            var Key=(A.Body.StableId,B.Body.StableId);
            if(!A.CanSweep&&!B.CanSweep||!CanCollide(A.Body,B.Body)
                ||Solved.ContainsKey((FirstFrame,SecondFrame,Key.Item1,Key.Item2))){return;}
            var FirstStop=Interval.FirstWindow.TimeAt(A.Stop);
            var SecondStop=Interval.SecondWindow.TimeAt(B.Stop);
            var End=Min(Interval.End,Min(FirstStop,SecondStop));
            if(Start>=End){return;}
            var FirstEnd=Interval.FirstWindow.FractionAt(End);
            var SecondEnd=Interval.SecondWindow.FractionAt(End);
            if(!Frames.TryTransformRigidPointRelativeTo(B.CenterAt(SecondStart),SecondFrame,FirstFrame,A.CenterAt(FirstStart),
                out var Offset,out var Orientation)
                ||!Orientation.TryRotate(B.OffsetAt(SecondEnd)-B.OffsetAt(SecondStart),out var SecondDelta)){
                throw new OverflowException("Cross-frame sphere sweep cannot transform the relative motion.");
            }
            var span=End-Start;
            var FrameMotion=Interval.SecondInFirst;
            var Relative=A.OffsetAt(FirstEnd)-A.OffsetAt(FirstStart)-SecondDelta
                -FrameMotion.VelocityBefore(Interval.TickEnd-Start)*span;
            PhysicsCrossFrameSphereImpact Hit;
            var UseBodyRotation=A.Arc.HasValue||B.Arc.HasValue;
            if(UseBodyRotation){
                if(!TrySweepCrossFrameBodyArcs(A,B,Orientation,FirstStart,FirstEnd,SecondStart,SecondEnd,Offset+SecondOffset,
                    -Relative,(FrameMotion.Acceleration*span)*span,out Hit)){return;}
            }else if(FrameMotion.Acceleration==default){
                var Status=SweepSphereInterval(default,Offset+SecondOffset,Relative,
                    A.Body.Collider.Radius,B.Body.Collider.Radius,out Hit,out var HasHit);
                if(Status!=PhysicsQueryStatus.Success){throw new OverflowException("Cross-frame sphere sweep exceeds the logical range.");}
                if(!HasHit){return;}
            }else if(!TrySweepAcceleratingSpheres(Offset+SecondOffset,-Relative,(FrameMotion.Acceleration*span)*span,
                A.Body.Collider.Radius,B.Body.Collider.Radius,out Hit)){return;}
            var Time=Start+span*Hit.Fraction;
            if(A.Stop<LogicalScalar.One&&Time>=FirstStop||B.Stop<LogicalScalar.One&&Time>=SecondStop){return;}
            if(Best is{}Previous&&(Time>Previous.Time||Time==Previous.Time&&PairKeyComparer.Instance.Compare(Key,Previous.Key)>=0)){return;}
            Best=new(Time,Hit.Normal,(int)FirstIndex-1,(int)SecondIndex-1,Key,Interval.SecondOffsetAt(Time),
                FrameVelocityAdjustment:-(FrameMotion.Acceleration*(Interval.TickEnd-Time)),UseBodyRotation:UseBodyRotation);
        });
        Impact=Best.GetValueOrDefault();
        return Best.HasValue;
    }
    private static bool TrySweepCrossFrameBodyArcs(SphereMotion First,SphereMotion Second,LogicalQuaternion SecondToFirst,
        LogicalScalar FirstStart,LogicalScalar FirstEnd,LogicalScalar SecondStart,LogicalScalar SecondEnd,
        Logical.Vector3 Separation,Logical.Vector3 Velocity,Logical.Vector3 Acceleration,out PhysicsCrossFrameSphereImpact Impact){
        Impact=default;
        var FirstSpan=FirstEnd-FirstStart;
        var SecondSpan=SecondEnd-SecondStart;
        var FirstSpin=(First.Arc?.AngularTravel??default)*FirstSpan;
        var SecondSpin=(Second.Arc?.AngularTravel??default)*SecondSpan;
        var FirstTurn=Length(FirstSpin);
        var SecondTurn=Length(SecondSpin);
        var FirstBound=FirstTurn*Length(First.Body.Collider.Center);
        var SecondBound=SecondTurn*Length(Second.Body.Collider.Center);
        var Travel=Max(Length(Velocity),Length(Velocity+Acceleration))+FirstBound+SecondBound;
        var AccelerationBound=Length(Acceleration)+FirstTurn*FirstBound+SecondTurn*SecondBound;
        if(!TrySweepSphereCurve(LogicalScalar.Zero,LogicalScalar.One,First.Body.Collider.Radius,Second.Body.Collider.Radius,
            Travel,AccelerationBound,Sample,out var At,out var Normal)){return false;}
        Impact=new(At,Normal);
        return true;
        (Logical.Vector3 Separation,Logical.Vector3 Velocity)Sample(LogicalScalar Time){
            var FirstArm=First.ArmAt(FirstStart+FirstSpan*Time);
            var SecondArm=Second.ArmAt(SecondStart+SecondSpan*Time);
            if(!SecondToFirst.TryRotate(SecondArm-(Second.Center-Second.Start),out var SecondOffset)
                ||!SecondToFirst.TryRotate(Logical.Vector3.Cross(SecondSpin,SecondArm),out var SecondSpeed)){
                throw new OverflowException("Cross-frame collider rotation cannot be represented.");
            }
            return(Separation+(Velocity+Acceleration*Time/2)*Time+SecondOffset-(FirstArm-(First.Center-First.Start)),
                Velocity+Acceleration*Time+SecondSpeed-Logical.Vector3.Cross(FirstSpin,FirstArm));
        }
    }
    private static bool TrySweepAcceleratingSpheres(Logical.Vector3 Start,Logical.Vector3 Velocity,
        Logical.Vector3 Acceleration,LogicalScalar FirstRadius,LogicalScalar SecondRadius,out PhysicsCrossFrameSphereImpact Impact){
        Impact=default;
        var Travel=Max(Length(Velocity),Length(Velocity+Acceleration));
        if(Travel.IsZero){return false;}
        var Radius=FirstRadius+SecondRadius;
        var Tolerance=Min(FirstRadius,SecondRadius)/1_048_576;
        var At=LogicalScalar.Zero;
        for(var Iteration=0;Iteration<128;Iteration++){
            var Center=Start+(Velocity+Acceleration*At/2)*At;
            if(!Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(new(Center.R,Center.U,Center.F),out var Distance,out var Direction)){
                throw new OverflowException("Accelerated sphere separation exceeds the logical range.");
            }
            var Normal=new Logical.Vector3(Direction.R,Direction.U,Direction.F);
            var Gap=Distance-Radius;
            var Remaining=LogicalScalar.One-At;
            LogicalScalar Advance;
            if(Gap<=Tolerance){
                var Speed=Logical.Vector3.Dot(Velocity+Acceleration*At,Normal);
                if(Speed<0){
                    Impact=new(At,Normal);
                    return true;
                }
                // 離反中は接平面への射影が最大になる点まで安全に進める。
                var NormalAcceleration=Logical.Vector3.Dot(Acceleration,Normal);
                if(NormalAcceleration>=0||Remaining.IsZero){return false;}
                if(Speed>-NormalAcceleration*Remaining){
                    Advance=Remaining;
                }else{
                    Advance=Speed/-NormalAcceleration;
                }
                if(Advance.IsZero&&Gap>0){Advance=Gap/Travel/2;}
            }else{
                if(Remaining.IsZero||Gap>Travel*Remaining){return false;}
                // 速度のノルムは区間の端点の最大以下なので、この前進量で表面を越えない。
                Advance=Gap/Travel/2;
            }
            if(Advance.IsZero){return false;}
            At+=Min(Advance,Remaining);
        }
        return false;
    }
    internal bool TryFindRotatingCrossFrameSphereImpact(DeterministicPhysicsWorld Other,RotatingSphereFrames Frames,
        Func<PhysicsAabb,PhysicsAabb>ProjectFirst,Func<PhysicsAabb,PhysicsAabb>ProjectSecond,
        CrossFrameSweepInterval Interval,
        Dictionary<(ReferenceFrameId First,ReferenceFrameId Second,ulong FirstId,ulong SecondId),LogicalScalar>Solved,out CrossFrameSphereHit Impact){
        CrossFrameSphereHit?Best=null;
        var Start=Interval.Start;
        var BeforeStart=Interval.TickEnd-Start;
        var FirstFrame=Frames.First;
        var SecondFrame=Frames.Second;
        // 共通祖先の並進・回転は相対距離を変えない。狭域判定は共通祖先の軸で行う。
        var(FirstDepth,SecondDepth)=Frames.RelativeDepths();
        CrossFrameMotionNode FirstTop;
        if(FirstDepth==0){
            FirstTop=default;
        }else{
            FirstTop=FirstFrame.Path[FirstDepth-1];
        }
        CrossFrameMotionNode SecondTop;
        if(SecondDepth==0){
            SecondTop=default;
        }else{
            SecondTop=SecondFrame.Path[SecondDepth-1];
        }
        var EndOffset=SecondTop.EndPose.Position-FirstTop.EndPose.Position;
        var Translation=new CrossFrameLinearMotion(SecondTop.Motion.Linear-FirstTop.Motion.Linear,
            SecondTop.Acceleration.Linear-FirstTop.Acceleration.Linear);
        this.CrossFrameSweepTree!.VisitPairs(Other.CrossFrameSweepTree!,
            Bounds=>FirstFrame.ProjectSweep(ProjectFirst(Bounds),Bounds,BeforeStart),
            Bounds=>SecondFrame.ProjectSweep(ProjectSecond(Bounds),Bounds,BeforeStart),(FirstIndex,SecondIndex)=>{
            var A=this.SphereMotions[(int)FirstIndex-1];
            var B=Other.SphereMotions[(int)SecondIndex-1];
            var Key=(A.Body.StableId,B.Body.StableId);
            if(!A.CanSweep&&!B.CanSweep||!CanCollide(A.Body,B.Body)
                ||Solved.ContainsKey((FirstFrame.FrameId,SecondFrame.FrameId,Key.Item1,Key.Item2))){return;}
            var FirstStop=Interval.FirstWindow.TimeAt(A.Stop);
            var SecondStop=Interval.SecondWindow.TimeAt(B.Stop);
            var End=Min(Interval.End,Min(FirstStop,SecondStop));
            if(Start>=End){return;}
            var Duration=End-Start;
            var FirstVelocity=A.Displacement/Interval.FirstWindow.Seconds;
            var SecondVelocity=B.Displacement/Interval.SecondWindow.Seconds;
            var FirstRadius=A.MaxCenterRadius(Interval.FirstWindow.FractionAt(Start),Interval.FirstWindow.FractionAt(End));
            var SecondRadius=B.MaxCenterRadius(Interval.SecondWindow.FractionAt(Start),Interval.SecondWindow.FractionAt(End));
            var BeforeEnd=Interval.TickEnd-End;
            var Travel=Max(Length(Translation.VelocityBefore(BeforeStart)),Length(Translation.VelocityBefore(BeforeEnd)))*Duration
                +Length(FirstVelocity*Duration)+Length(SecondVelocity*Duration)
                +A.ArcTravelOver(Duration)+B.ArcTravelOver(Duration)
                +FirstFrame.TravelBelowTop(FirstDepth,FirstRadius,BeforeStart,BeforeEnd)
                +SecondFrame.TravelBelowTop(SecondDepth,SecondRadius,BeforeStart,BeforeEnd);
            if(Travel.IsZero){return;}
            var Radius=A.Body.Collider.Radius+B.Body.Collider.Radius;
            var Tolerance=Min(A.Body.Collider.Radius,B.Body.Collider.Radius)/1_048_576;
            var Fraction=LogicalScalar.Zero;
            for(var Iteration=0;Iteration<128;Iteration++){
                var Time=Start+Duration*Fraction;
                var Before=Interval.TickEnd-Time;
                var FirstAt=Interval.FirstWindow.FractionAt(Time);
                var SecondAt=Interval.SecondWindow.FractionAt(Time);
                var FirstSample=FirstFrame.SampleBelowTop(FirstDepth,Before,A.LocalCenterAt(FirstAt),A.LocalCenterVelocityAt(FirstAt,FirstVelocity));
                var SecondSample=SecondFrame.SampleBelowTop(SecondDepth,Before,B.LocalCenterAt(SecondAt),B.LocalCenterVelocityAt(SecondAt,SecondVelocity));
                var Center=EndOffset+Translation.OffsetBefore(Before)+SecondSample.Center-FirstSample.Center;
                if(!Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(new(Center.R,Center.U,Center.F),out var Distance,out var Direction)){
                    throw new OverflowException("Cross-frame rotating sphere separation cannot be represented.");
                }
                var Gap=Distance-Radius;
                var Normal=new Logical.Vector3(Direction.R,Direction.U,Direction.F);
                if(Gap<=Tolerance){
                    if(!FirstSample.Rotation.TryNormalize(out var FirstRotation)||!FirstRotation.Conjugate().TryRotate(Normal,out var LocalNormal)){
                        throw new OverflowException("Cross-frame rotating sphere normal cannot be represented.");
                    }
                    var Velocity=Translation.VelocityBefore(Before)+SecondSample.Velocity-FirstSample.Velocity;
                    if(Logical.Vector3.Dot(Velocity,Normal)<0){
                        if(A.Stop<LogicalScalar.One&&Time>=FirstStop||B.Stop<LogicalScalar.One&&Time>=SecondStop){return;}
                        if(Best is{}Previous&&(Time>Previous.Time||Time==Previous.Time&&PairKeyComparer.Instance.Compare(Key,Previous.Key)>=0)){return;}
                        Best=new(Time,LocalNormal,(int)FirstIndex-1,(int)SecondIndex-1,Key,default,RotatingFrames:Frames,
                            UseBodyRotation:A.Arc.HasValue||B.Arc.HasValue);
                        return;
                    }
                }
                var Remaining=LogicalScalar.One-Fraction;
                if(Remaining.IsZero||Gap-Tolerance>Travel*Remaining){return;}
                var Advance=Max(Gap,Tolerance)/Travel/2;
                if(Advance.IsZero){return;}
                Fraction+=Min(Advance,Remaining);
            }
        });
        Impact=Best.GetValueOrDefault();
        return Best.HasValue;
    }
    private static bool IsCrossFrameStaticShape(Body Cell)=>Cell.RigidBody==null&&IsCrossFrameSweepShape(Cell);
    private static bool IsCrossFrameSweepShape(Body Cell)=>!Cell.Faulted&&!Cell.Collider.IsTrigger
        &&Cell.TerrainOwner==null&&(Cell.Collider.Shape is ColliderShape.Box or ColliderShape.Sphere
            ||Cell.Collider.Shape==ColliderShape.StaticTriangleMesh&&Cell.Asset!=null);
    private static bool IsIndependentKinematicCollider(Body Body)=>!Body.Faulted&&Body.TerrainOwner==null
        &&!Body.IsSynchronizedTerrain&&!Body.TerrainReactionOrigin.HasValue
        &&Body.RigidBody is{MotionType:PhysicsMotionType.Kinematic};
    private static bool IsRoutedTerrain(Body Cell)=>!Cell.Faulted&&Cell.TerrainReactionOrigin.HasValue;
    private static bool IsFixedCrossFrameSweepSurface(Body Cell)=>
        IsCrossFrameSweepShape(Cell)&&(Cell.RigidBody==null||IsIndependentKinematicCollider(Cell));
    internal bool HasCrossFrameTerrain=>this.Bodies.Values.Any(Cell=>IsFixedCrossFrameSweepSurface(Cell)||IsRoutedTerrain(Cell));
    private static LogicalScalar CrossFrameSurfaceSweepRadius(Body Cell,LogicalScalar Radius){
        if(Cell.Collider.Shape==ColliderShape.StaticTriangleMesh){
            return Radius+PhysicsNarrowPhase.TriangleHalfThickness;
        }else{
            return Radius;
        }
    }
    private bool TrySweepLinearSurface(Body Cell,Logical.Vector3 Center,Logical.Vector3 Delta,LogicalScalar Radius,
        out LogicalScalar Time,out Logical.Vector3 Point,out Logical.Vector3 Outward){
        if(Cell.Collider.Shape==ColliderShape.StaticTriangleMesh){
            return this.NarrowPhase.TrySweepLinearTerrain(Cell.Asset!,Center,Delta,Radius,out Time,out Point,out Outward);
        }
        if(Cell.Collider.Shape==ColliderShape.Sphere){
            Time=default;
            Point=Outward=default;
            var Distance=Length(Delta);
            if(Distance.IsZero||!PhysicsNarrowPhase.TrySweepSphere(new(Center,Delta/Distance,Distance),Delta,Radius,
                Cell.Collider.Center,Cell.Collider.Radius,out var Travel,out Outward,out var Tangent)||Tangent){return false;}
            Time=Travel/Distance;
            Point=Center+Delta*Time-Outward*Radius;
            return true;
        }
        if(!PhysicsNarrowPhase.TrySweepSphereLocalBox(Center-Cell.Collider.Center,Delta,Radius,Cell.Collider.HalfExtents,
            out Time,out Point,out Outward)){return false;}
        Point+=Cell.Collider.Center;
        return true;
    }
    private bool TryCcdSurfaceDistance(Body Cell,Logical.Vector3 Center,LogicalScalar SearchRadius,ref List<int>?Triangles,
        out LogicalScalar Distance,out Logical.Vector3 Point,out Logical.Vector3 Outward){
        if(Cell.Collider.Shape==ColliderShape.StaticTriangleMesh){
            var Mesh=Cell.Asset!;
            Triangles??=this.NarrowPhase.FindTerrainSweepTriangles(Mesh,Center,SearchRadius);
            return PhysicsNarrowPhase.TryTerrainDistance(Mesh,Triangles,Center,out Distance,out Point,out Outward);
        }
        if(Cell.Collider.Shape==ColliderShape.Sphere){
            Point=Outward=default;
            Distance=default;
            var Radial=Center-Cell.Collider.Center;
            if(!Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(new(Radial.R,Radial.U,Radial.F),out var Length,out var Unit)
                ||Length.IsZero){return false;}
            Outward=new(Unit.R,Unit.U,Unit.F);
            var Height=Length-Cell.Collider.Radius;
            Distance=Max(LogicalScalar.Zero,Height);
            // 球面の大きな半径を単位ベクトルに掛け直さず、小球中心からの差分で表面位置を求める。
            Point=Center-Outward*Height;
            return true;
        }
        if(!PhysicsNarrowPhase.TryBoxDistance(Center-Cell.Collider.Center,Cell.Collider.HalfExtents,
            out Distance,out Point,out Outward)){return false;}
        Point+=Cell.Collider.Center;
        return true;
    }
    private static LogicalScalar BoundsRadius(PhysicsAabb Bounds)=>Length(new(
        Max(Abs(Bounds.Min.R),Abs(Bounds.Max.R)),Max(Abs(Bounds.Min.U),Abs(Bounds.Max.U)),Max(Abs(Bounds.Min.F),Abs(Bounds.Max.F))));
    private void VisitCrossFrameTerrainCandidates(DeterministicPhysicsWorld Other,Func<PhysicsAabb,PhysicsAabb>ProjectSphere,
        Func<PhysicsAabb,PhysicsAabb>ProjectTerrain,Action<int,Body,TerrainMotion?>Consider){
        this.CrossFrameSweepTree!.VisitPairs(Other.Broadphase,ProjectSphere,ProjectTerrain,(Index,TerrainId)=>{
            var Cell=Other.Bodies[TerrainId];
            if(IsFixedCrossFrameSweepSurface(Cell)&&!Other.KinematicTargets.ContainsKey(TerrainId)){Consider((int)Index-1,Cell,null);}
        });
        if(Other.CrossFrameRoutedTerrainTree is{}TerrainTree){
            this.CrossFrameSweepTree.VisitPairs(TerrainTree,ProjectSphere,ProjectTerrain,(Index,TerrainIndex)=>{
                var Motion=Other.TerrainMotions[(int)TerrainIndex-1];
                Consider((int)Index-1,Motion.Cell,Motion);
            });
        }
    }
    internal bool TryFindRotatingCrossFrameTerrainImpact(DeterministicPhysicsWorld Other,Func<ReferenceFrameId,CrossFrameRootMotion?>GetMotion,
        RotatingSphereFrames Frames,Func<PhysicsAabb,PhysicsAabb>ProjectFirst,Func<PhysicsAabb,PhysicsAabb>ProjectSecond,
        CrossFrameSweepInterval Interval,
        Dictionary<(ReferenceFrameId First,ReferenceFrameId Second,ulong FirstId,ulong SecondId),LogicalScalar>Solved,out CrossFrameSphereHit Impact){
        CrossFrameSphereHit?Best=null;
        var Start=Interval.Start;
        var BeforeStart=Interval.TickEnd-Start;
        var FirstFrame=Frames.First;
        var SecondFrame=Frames.Second;
        var(FirstDepth,SecondDepth)=Frames.RelativeDepths();
        CrossFrameMotionNode FirstTop;
        if(FirstDepth==0){
            FirstTop=default;
        }else{
            FirstTop=FirstFrame.Path[FirstDepth-1];
        }
        CrossFrameMotionNode SecondTop;
        if(SecondDepth==0){
            SecondTop=default;
        }else{
            SecondTop=SecondFrame.Path[SecondDepth-1];
        }
        var EndOffset=FirstTop.EndPose.Position-SecondTop.EndPose.Position;
        var Translation=new CrossFrameLinearMotion(FirstTop.Motion.Linear-SecondTop.Motion.Linear,
            FirstTop.Acceleration.Linear-SecondTop.Acceleration.Linear);
        this.VisitCrossFrameTerrainCandidates(Other,
            Bounds=>FirstFrame.ProjectSweep(ProjectFirst(Bounds),Bounds,BeforeStart).ExpandClamped(PhysicsNarrowPhase.TriangleHalfThickness),
            Bounds=>SecondFrame.ProjectSweep(ProjectSecond(Bounds),Bounds,BeforeStart),Consider);
        Impact=Best.GetValueOrDefault();
        return Best.HasValue;
        void Consider(int Index,Body Cell,TerrainMotion?Moving){
            var Sphere=this.SphereMotions[Index];
            var Key=(Sphere.Body.StableId,Cell.StableId);
            if(Sphere.Body.RigidBody is not{Ccd:PhysicsCcdMode.ContinuousStatic or PhysicsCcdMode.ContinuousDynamic}
                ||!CanCollide(Sphere.Body,Cell)||Solved.ContainsKey((FirstFrame.FrameId,SecondFrame.FrameId,Key.Item1,Key.Item2))){return;}
            CrossFrameRootMotion?ReactionFrame=null;
            if(Cell.TerrainReactionReceiver is{}Receiver){
                ReactionFrame=GetMotion(Receiver.Frame);
                if(ReactionFrame==null){return;}
            }
            var Stop=Interval.FirstWindow.TimeAt(Sphere.Stop);
            var End=Min(Interval.End,Stop);
            if(Start>=End){return;}
            var Duration=End-Start;
            var BeforeEnd=Interval.TickEnd-End;
            var BallVelocity=Sphere.Displacement/Interval.FirstWindow.Seconds;
            var BallRadius=Sphere.MaxCenterRadius(Interval.FirstWindow.FractionAt(Start),Interval.FirstWindow.FractionAt(End));
            LogicalScalar TerrainRadius;
            if(Moving is{}Track){
                TerrainRadius=BoundsRadius(Track.Bounds);
            }else{
                TerrainRadius=Cell.Collider.Shape switch{
                ColliderShape.Sphere=>Length(Cell.Position)+Length(Cell.Collider.Center)+Cell.Collider.Radius,
                ColliderShape.Box=>BoundsRadius(Other.CalculateBounds(Cell)),
                _=>Length(Cell.Position)+BoundsRadius(Cell.Asset!.Bounds)
            };
            }
            var Travel=Max(Length(Translation.VelocityBefore(BeforeStart)),Length(Translation.VelocityBefore(BeforeEnd)))*Duration
                +Length(BallVelocity*Duration)+Sphere.ArcTravelOver(Duration)
                +FirstFrame.TravelBelowTop(FirstDepth,BallRadius,BeforeStart,BeforeEnd)
                +SecondFrame.TravelBelowTop(SecondDepth,TerrainRadius,BeforeStart,BeforeEnd);
            if(Moving is{}Path){
                var TerrainSpan=Interval.SecondWindow.FractionAt(End)-Interval.SecondWindow.FractionAt(Start);
                Travel+=(Length(Path.Delta)+Path.Turn)*TerrainSpan;
            }
            if(Travel.IsZero){return;}
            var Radius=CrossFrameSurfaceSweepRadius(Cell,Sphere.Body.Collider.Radius);
            var Slop=Min(ContactSlop,Sphere.Body.Collider.Radius/1_048_576);
            List<int>?Triangles=null;
            var Fraction=LogicalScalar.Zero;
            for(var Iteration=0;Iteration<128;Iteration++){
                var Time=Start+Duration*Fraction;
                var Before=Interval.TickEnd-Time;
                var TerrainPosition=Cell.Position;
                var TerrainRotation=Cell.Rotation;
                PhysicsVelocity SurfaceMotion;
                if(Cell.RigidBody==null){
                    SurfaceMotion=default;
                }else{
                    SurfaceMotion=Cell.Velocity;
                }
                var TerrainVelocity=SurfaceMotion.Linear;
                var TerrainSpin=SurfaceMotion.Angular;
                if(Moving is{}Sample){
                    var At=Interval.SecondWindow.FractionAt(Time);
                    if(!TryTerrainPose(Sample.RotationAt(At,Interval.SecondWindow.Seconds),Sample.Offset,out var Offset,out TerrainRotation)){
                        throw new OverflowException("Rotating terrain pose cannot be represented.");
                    }
                    TerrainPosition=Sample.PositionAt(At)+Offset;
                    TerrainSpin=Sample.Spin;
                    TerrainVelocity=(Sample.PrescribedVelocity?.Linear??Sample.Delta/Interval.SecondWindow.Seconds)
                        +Logical.Vector3.Cross(TerrainSpin,Offset);
                }
                var BallTime=Interval.FirstWindow.FractionAt(Time);
                var Ball=FirstFrame.SampleBelowTop(FirstDepth,Before,Sphere.LocalCenterAt(BallTime),
                    Sphere.LocalCenterVelocityAt(BallTime,BallVelocity));
                var Ground=SecondFrame.SampleBelowTop(SecondDepth,Before,TerrainPosition,TerrainVelocity);
                var Center=EndOffset+Translation.OffsetBefore(Before)+Ball.Center-Ground.Center;
                if(!LogicalQuaternion.TryMultiply(Ground.Rotation,TerrainRotation,out var Orientation)||!Orientation.TryNormalize(out var MeshToCommon)
                    ||!MeshToCommon.Conjugate().TryRotate(Center,out var LocalCenter)){
                    throw new OverflowException("Rotating-frame terrain separation cannot be represented.");
                }
                if(!Other.TryCcdSurfaceDistance(Cell,LocalCenter,Travel+Radius+Slop,ref Triangles,
                    out var Distance,out var Point,out var Outward)){return;}
                var Gap=Distance-Radius;
                if(Gap<=Slop){
                    if(!TerrainRotation.TryRotate(Point,out var PointOffset)||!MeshToCommon.TryRotate(Outward,out var Normal)
                        ||!MeshToCommon.TryRotate(Point,out var CommonPointOffset)){
                        throw new OverflowException("Rotating-frame terrain contact cannot be represented.");
                    }
                    var SurfacePosition=TerrainPosition+PointOffset;
                    var SurfaceVelocity=TerrainVelocity+Logical.Vector3.Cross(TerrainSpin,PointOffset);
                    var Surface=SecondFrame.SampleBelowTop(SecondDepth,Before,SurfacePosition,SurfaceVelocity);
                    if(Logical.Vector3.Dot(Translation.VelocityBefore(Before)+Ball.Velocity-Surface.Velocity,Normal)<0){
                        if(Sphere.Stop<LogicalScalar.One&&Time>=Stop
                            ||Best is{}Previous&&(Time>Previous.Time||Time==Previous.Time&&PairKeyComparer.Instance.Compare(Key,Previous.Key)>=0)){return;}
                        if(!Ball.Rotation.TryNormalize(out var BallRotation)
                            ||!BallRotation.Conjugate().TryRotate(-Normal,out var NormalInBall)
                            ||!BallRotation.Conjugate().TryRotate(CommonPointOffset-Center,out var ArmFromCenter)){
                            throw new OverflowException("Rotating-frame terrain contact cannot be transformed to the sphere.");
                        }
                        Best=new(Time,NormalInBall,Index,-1,Key,default,
                            new(Sphere.ArmAt(BallTime)+ArmFromCenter,SurfacePosition,SurfaceVelocity,ReactionFrame),
                            RotatingFrames:Frames,UseBodyRotation:Sphere.Arc.HasValue);
                        return;
                    }
                }
                var Remaining=LogicalScalar.One-Fraction;
                if(Remaining.IsZero||Gap-Slop>Travel*Remaining){return;}
                var Advance=Max(Gap,Slop)/Travel/2;
                if(Advance.IsZero){return;}
                Fraction+=Min(Advance,Remaining);
            }
        }
    }
    internal bool TryFindCrossFrameTerrainImpact(DeterministicPhysicsWorld Other,ReferenceFrameSnapshot Frames,
        ReferenceFrameId FirstFrame,ReferenceFrameId SecondFrame,Func<PhysicsAabb,PhysicsAabb>Project,
        CrossFrameSweepInterval Interval,Dictionary<(ReferenceFrameId First,ReferenceFrameId Second,ulong FirstId,ulong SecondId),LogicalScalar>Solved,
        out CrossFrameSphereHit Impact){
        CrossFrameSphereHit?Best=null;
        var Start=Interval.Start;
        var FirstStart=Interval.FirstWindow.FractionAt(Start);
        var FrameMotion=Interval.FirstInSecond;
        var SecondsBeforeEnd=Interval.TickEnd-Start;
        var FrameOffsetInTerrain=FrameMotion.OffsetBefore(SecondsBeforeEnd);
        this.VisitCrossFrameTerrainCandidates(Other,ProjectSphere,static Bounds=>Bounds,Consider);
        Impact=Best.GetValueOrDefault();
        return Best.HasValue;
        PhysicsAabb ProjectSphere(PhysicsAabb Bounds)=>FrameMotion.IncludeSweep(Project(Bounds),SecondsBeforeEnd)
            .ExpandClamped(PhysicsNarrowPhase.TriangleHalfThickness);
        void Consider(int Index,Body Cell,TerrainMotion?Moving){
            var Sphere=this.SphereMotions[Index];
            var TerrainId=Cell.StableId;
            if(Sphere.Body.RigidBody is not{Ccd:PhysicsCcdMode.ContinuousStatic or PhysicsCcdMode.ContinuousDynamic}
                ||!CanCollide(Sphere.Body,Cell)
                ||Solved.ContainsKey((FirstFrame,SecondFrame,Sphere.Body.StableId,TerrainId))){return;}
            var Stop=Interval.FirstWindow.TimeAt(Sphere.Stop);
            var End=Min(Interval.End,Stop);
            if(Start>=End){return;}
            var FirstEnd=Interval.FirstWindow.FractionAt(End);
            if(Sphere.Arc.HasValue||FrameMotion.Acceleration!=default||Moving is{}MotionWithSpin&&MotionWithSpin.Spin!=default){
                var Curved=Moving??new TerrainMotion(Cell,Cell.Position,Cell.Rotation,default,LogicalScalar.One,
                    default,default,default,FramePose.Identity,null,false);
                var SecondStart=Interval.SecondWindow.FractionAt(Start);
                var SecondEnd=Interval.SecondWindow.FractionAt(End);
                var OwnerStart=Curved.PositionAt(SecondStart);
                if(!Frames.TryTransformRigidPointRelativeTo(Sphere.LocalCenterAt(FirstStart),FirstFrame,SecondFrame,OwnerStart,
                    out var CenterAtStart,out var ToTerrain)
                    ||!ToTerrain.TryRotate(Sphere.OffsetAt(FirstEnd)-Sphere.OffsetAt(FirstStart),out var Sweep)){
                    throw new OverflowException("Cross-frame curved terrain cannot transform the sphere sweep.");
                }
                var RelativeStart=CenterAtStart+FrameOffsetInTerrain;
                var Duration=End-Start;
                var RelativeLinear=Sweep+FrameMotion.VelocityBefore(SecondsBeforeEnd)*Duration
                    -(Curved.PositionAt(SecondEnd)-OwnerStart);
                var RelativeAcceleration=(FrameMotion.Acceleration*Duration)*Duration;
                var Travel=Max(Length(RelativeLinear),Length(RelativeLinear+RelativeAcceleration))+Sphere.ArcTravelOver(Duration);
                Logical.Vector3 InitialArm;
                if(Sphere.Arc.HasValue){
                    InitialArm=Sphere.ArmAt(FirstStart);
                }else{
                    InitialArm=default;
                }
                var CurveRadius=CrossFrameSurfaceSweepRadius(Cell,Sphere.Body.Collider.Radius);
                LogicalScalar Slop;
                if(FrameMotion.Acceleration==default&&!Sphere.Arc.HasValue){
                    Slop=ContactSlop;
                }else{
                    Slop=Min(ContactSlop,Sphere.Body.Collider.Radius/1_048_576);
                }
                var TerrainSeconds=Interval.SecondWindow.Seconds;
                var Span=SecondEnd-SecondStart;
                if(Span.IsZero){
                    return;
                }
                Func<LogicalScalar,Logical.Vector3>?弧の変位の速さ=null;
                if(Sphere.Arc.HasValue){
                    弧の変位の速さ=ArcDisplacementVelocity;
                }
                if(!Other.TrySweepCurvedTerrainInterval(Curved,CurveRadius,Slop,SecondStart,SecondEnd,
                    TerrainSeconds,RelativeLinear,RelativeAcceleration,Travel,RelativeCenterAt,
                    out var TerrainTime,out var ContactFromOwner,out var TerrainNormal,弧の変位の速さ)){return;}
                var TimeAtHit=Clamp(Interval.SecondWindow.TimeAt(TerrainTime),Start,End);
                if(!CanSelect(TimeAtHit)){return;}
                var OwnerPosition=Curved.PositionAt(TerrainTime);
                if(!TryTerrainPose(Curved.RotationAt(TerrainTime,TerrainSeconds),Curved.Offset,out var CellFromOwner,out _)
                    ||!ToTerrain.Conjugate().TryRotate(OwnerPosition+CellFromOwner-Cell.Position,out var CellOffset)
                    ||!ToTerrain.Conjugate().TryRotate(-TerrainNormal,out var NormalInSphere)
                    ||!ToTerrain.Conjugate().TryRotate(ContactFromOwner-RelativeCenterAt(TerrainTime),out var FromSphereCenter)){
                    throw new OverflowException("Cross-frame curved terrain cannot transform the impact point and normal.");
                }
                Logical.Vector3 Velocity;
                if(Moving.HasValue){
                    Velocity=(Curved.PrescribedVelocity?.Linear??Curved.Delta/TerrainSeconds)+Logical.Vector3.Cross(Curved.Spin,ContactFromOwner);
                }else{
                    PhysicsVelocity 選んだ値;
                    if(Cell.RigidBody==null){
                        選んだ値=default;
                    }else{
                        選んだ値=Cell.Velocity;
                    }
                    Velocity=PointVelocity(選んだ値,ContactFromOwner);
                }
                var ArmInSphere=Sphere.ArmAt(Interval.FirstWindow.FractionAt(TimeAtHit))+FromSphereCenter;
                Best=new(TimeAtHit,NormalInSphere,Index,-1,(Sphere.Body.StableId,TerrainId),Interval.SecondOffsetAt(TimeAtHit)+CellOffset,
                    new(ArmInSphere,OwnerPosition+ContactFromOwner,Velocity),
                    -(Interval.SecondInFirst.Acceleration*(Interval.TickEnd-TimeAtHit)),UseBodyRotation:Sphere.Arc.HasValue);
                return;
                Logical.Vector3 RelativeCenterAt(LogicalScalar Time){
                    var Fraction=(Time-SecondStart)/Span;
                    var Center=RelativeStart+(RelativeLinear+RelativeAcceleration*Fraction/2)*Fraction;
                    if(!Sphere.Arc.HasValue){return Center;}
                    var At=FirstStart+(FirstEnd-FirstStart)*Fraction;
                    if(!ToTerrain.TryRotate(Sphere.ArmAt(At)-InitialArm,out var ArcOffset)){
                        throw new OverflowException("Cross-frame terrain cannot transform the sphere rotation.");
                    }
                    return Center+ArcOffset;
                }
                Logical.Vector3 ArcDisplacementVelocity(LogicalScalar Time){
                    var At=FirstStart+(FirstEnd-FirstStart)*((Time-SecondStart)/Span);
                    if(!ToTerrain.TryRotate(Sphere.LocalCenterVelocityAt(At,default)*Duration,out var Velocity)){
                        throw new OverflowException("Cross-frame terrain cannot transform the sphere tangential velocity.");
                    }
                    return Velocity;
                }
            }
            var TerrainStart=Cell.Position;
            var TerrainRotation=Cell.Rotation;
            Logical.Vector3 TerrainDelta=default;
            if(Moving is{}Motion){
                if(!TryTerrainPose(Motion.Rotation,Motion.Offset,out var Lever,out TerrainRotation)){
                    throw new OverflowException("Cross-frame terrain sweep cannot transform the cell pose.");
                }
                var SecondStart=Interval.SecondWindow.FractionAt(Start);
                TerrainStart=Motion.PositionAt(SecondStart)+Lever;
                TerrainDelta=Motion.PositionAt(Interval.SecondWindow.FractionAt(End))-Motion.PositionAt(SecondStart);
            }
            if(!Frames.TryTransformRigidPointRelativeTo(Sphere.CenterAt(FirstStart),FirstFrame,SecondFrame,TerrainStart,
                out var Center,out var FirstToSecond)||!FirstToSecond.TryRotate(Sphere.OffsetAt(FirstEnd)-Sphere.OffsetAt(FirstStart),out var Delta)
                ||!TerrainRotation.Conjugate().TryRotate(Center+FrameOffsetInTerrain,out var LocalCenter)
                ||!TerrainRotation.Conjugate().TryRotate(Delta+Interval.FirstVelocityInSecond*(End-Start)-TerrainDelta,out var LocalDelta)){
                throw new OverflowException("Cross-frame terrain sweep cannot transform the relative motion.");
            }
            var Radius=CrossFrameSurfaceSweepRadius(Cell,Sphere.Body.Collider.Radius);
            if(!Other.TrySweepLinearSurface(Cell,LocalCenter,LocalDelta,Radius,
                out var Fraction,out var Point,out var Outward)){return;}
            var Time=Start+(End-Start)*Fraction;
            var Key=(Sphere.Body.StableId,TerrainId);
            if(!CanSelect(Time)){return;}
            var TerrainPosition=TerrainStart+TerrainDelta*Fraction;
            if(!LogicalQuaternion.TryMultiply(FirstToSecond.Conjugate(),TerrainRotation,out var ToFirst)
                ||!ToFirst.TryRotate(-Outward,out var Normal)
                ||!ToFirst.TryRotate(Point-(LocalCenter+LocalDelta*Fraction),out var FromCenter)
                ||!TerrainRotation.TryRotate(Point,out var TerrainPoint)
                ||!FirstToSecond.Conjugate().TryRotate(TerrainPosition-Cell.Position,out var OffsetFromEndPose)){
                throw new OverflowException("Cross-frame terrain contact cannot transform the point and normal.");
            }
            var Arm=Sphere.Center-Sphere.Start+FromCenter;
            Best=new(Time,Normal,Index,-1,Key,Interval.SecondOffsetAt(Time)+OffsetFromEndPose,
                new(Arm,TerrainPosition+TerrainPoint,Moving?.PrescribedVelocity?.Linear));
            bool CanSelect(LogicalScalar At)=>!(Sphere.Stop<LogicalScalar.One&&At>=Stop)
                &&(Best is not{}Previous||At<Previous.Time
                    ||At==Previous.Time&&PairKeyComparer.Instance.Compare((Sphere.Body.StableId,TerrainId),Previous.Key)<0);
        }
    }
    internal void ApplyCrossFrameSphereImpact(DeterministicPhysicsWorld Other,ReferenceFrameSnapshot Frames,
        ReferenceFrameId FirstFrame,ReferenceFrameId SecondFrame,in CrossFrameSphereHit Hit,ulong Tick,LogicalScalar TickEnd,
        in SphereSweepWindow FirstWindow,in SphereSweepWindow SecondWindow,List<CrossFrameSphereImpactSample>?Samples){
        var A=this.SphereMotions[Hit.First];
        var FirstTime=FirstWindow.FractionAt(Hit.Time);
        var SecondTime=SecondWindow.FractionAt(Hit.Time);
        var Position=A.Start+A.OffsetAt(FirstTime);
        Logical.Vector3 FirstCenterOffset;
        if(Hit.UseBodyRotation){
            FirstCenterOffset=A.ArmAt(FirstTime);
        }else{
            FirstCenterOffset=A.Center-A.Start;
        }
        var Arm=Hit.TerrainContact?.ArmInSphere??(FirstCenterOffset+Hit.Normal*A.Body.Collider.Radius);
        this.ClipSphereMotion(Hit.First,FirstTime,ApplyArc:Hit.UseBodyRotation);
        if(Hit.Second>=0){Other.ClipSphereMotion(Hit.Second,SecondTime,ApplyArc:Hit.UseBodyRotation);}
        var B=Other.Bodies[Hit.Key.Second];
        var Pair=new PhysicsContactCandidatePair(new(A.Body.Entity,A.Body.StableId),new(B.Entity,B.StableId));
        var Contact=new PhysicsCrossFrameContact(Pair,Position,Arm,Hit.Normal,default,uint.MaxValue,false);
        var AtImpact=Hit.RotatingFrames?.AtImpact(Frames.Root,TickEnd-Hit.Time,Hit.TerrainContact?.ReactionFrame)??Frames;
        Logical.Vector3?OtherSphereCenter=null;
        if(Hit.Second>=0){
            var OtherMotion=Other.SphereMotions[Hit.Second];
            if(Hit.UseBodyRotation){
                OtherSphereCenter=OtherMotion.ArmAt(SecondTime);
            }else{
                OtherSphereCenter=OtherMotion.Center-OtherMotion.Start;
            }
        }
        Logical.Vector3?前の値=Hit.TerrainContact?.VelocityAtPoint;
        Logical.Vector3?選んだ値2;
        if(Hit.RotatingFrames.HasValue){
            選んだ値2=Hit.TerrainContact?.PointInTerrain;
        }else{
            選んだ値2=null;
        }
        if(this.TryPrepareCrossFrameConstraint(Other,AtImpact,FirstFrame,SecondFrame,Contact,out var Constraint,
            Hit.FrameOffsetAtContact,前の値,Hit.FrameVelocityAdjustment,
            選んだ値2,OtherSphereCenter)){
            this.SolveCrossFrameContact(Other,ref Constraint);
            if(Samples!=null&&Hit.Second>=0){
                var Depth=GetImpactPenetration(Other.SphereMotions[Hit.Second],SecondTime,A,FirstTime,AtImpact,
                    SecondFrame,FirstFrame,Hit.FrameOffsetAtContact,Hit.UseBodyRotation);
                Samples.Add(new(Tick,Hit.Time,FirstFrame,SecondFrame,Contact,Depth,Constraint.NormalImpulse));
            }
            if(Constraint.AppliedImpulse&&Hit.TerrainContact is{}Terrain&&B.TerrainReactionOrigin is{}Origin){
                var Impulse=Hit.Normal*Constraint.NormalImpulse+Constraint.TangentImpulse;
                if(Hit.RotatingFrames.HasValue&&B.TerrainReactionReceiver is{}RotatingReceiver){
                    if(!AtImpact.TryTransformRigidPointRelativeTo(Position,FirstFrame,RotatingReceiver.Frame,RotatingReceiver.Position,
                        out var Center,out var ToReceiver)||!ToReceiver.TryRotate(Arm,out var ArmInReceiver)
                        ||!ToReceiver.TryRotate(Impulse,out var InReceiver)){
                        throw new OverflowException("Rotating terrain reaction cannot be represented in the receiving frame.");
                    }
                    var Lever=Center+ArmInReceiver;
                    if(Terrain.ReactionFrame is{HasRotation:true}ReceiverMotion){
                        var EndRotation=ReceiverMotion.OrientationBefore(default);
                        var HitRotation=ReceiverMotion.OrientationBefore(TickEnd-Hit.Time);
                        if(!LogicalQuaternion.TryMultiply(EndRotation.Conjugate(),HitRotation,out var ToEnd)||!ToEnd.TryNormalize(out ToEnd)
                            ||!ToEnd.TryRotate(Lever,out Lever)||!ToEnd.TryRotate(InReceiver,out InReceiver)){
                            throw new OverflowException("Rotating terrain reaction cannot be expressed at tick end.");
                        }
                    }
                    B.TerrainReactionInReceiver=B.TerrainReactionInReceiver.AddAt(Lever,InReceiver);
                }else if(!Constraint.SecondToFirst.Conjugate().TryRotate(Impulse,out var InTerrain)){
                    throw new OverflowException("Cross-frame terrain reaction impulse cannot be represented.");
                }else{
                    Logical.Vector3 Lever;
                    if(B.TerrainReactionReceiver is{}Receiver
                        &&CrossFrameLinearMotion.TryBetween(Frames,Receiver.Frame,FirstFrame,out var Motion,out _)){
                        // 球へ力積を加えた点を共用し、二つの座標変換の丸めで角力積をずらさない。
                        if(!Frames.TryTransformRigidPointRelativeTo(Receiver.Position,Receiver.Frame,FirstFrame,
                            Position,out var EndOffset,out _)
                            ||!Constraint.SecondToFirst.Conjugate().TryRotate(Arm-EndOffset-Motion.OffsetBefore(TickEnd-Hit.Time),out Lever)){
                            throw new OverflowException("Cross-frame terrain reaction cannot transform the receiver center.");
                        }
                    }else{Lever=Terrain.PointInTerrain-Origin;}
                    B.TerrainReaction=B.TerrainReaction.AddAt(Lever,InTerrain);
                }
            }
            this.PublishCrossFrameWakeEvents(Other,Tick,Constraint);
        }
        this.ContinueSphereMotion(Hit.First,FirstTime,FirstWindow.Seconds,ResumeRotation:Hit.UseBodyRotation&&A.Arc.HasValue);
        if(Hit.Second>=0){
            var Resume=Hit.UseBodyRotation&&Other.SphereMotions[Hit.Second].Arc.HasValue;
            Other.ContinueSphereMotion(Hit.Second,SecondTime,SecondWindow.Seconds,ResumeRotation:Resume);
        }
    }
    private static LogicalScalar?GetImpactPenetration(in SphereMotion Second,LogicalScalar SecondTime,
        in SphereMotion First,LogicalScalar FirstTime,ReferenceFrameSnapshot Frames,ReferenceFrameId SecondFrame,
        ReferenceFrameId FirstFrame,Logical.Vector3 FrameOffset,bool UseBodyRotation){
        try{
            Logical.Vector3 FirstCenter;
            if(UseBodyRotation){
                FirstCenter=First.LocalCenterAt(FirstTime);
            }else{
                FirstCenter=First.CenterAt(FirstTime);
            }
            Logical.Vector3 SecondCenter;
            if(UseBodyRotation){
                SecondCenter=Second.LocalCenterAt(SecondTime);
            }else{
                SecondCenter=Second.CenterAt(SecondTime);
            }
            if(!Frames.TryTransformRigidPointRelativeTo(SecondCenter,SecondFrame,FirstFrame,FirstCenter,
                out var Center,out _)){return null;}
            return MeasureSpherePenetration(default,First.Body.Collider.Radius,Center+FrameOffset,Second.Body.Collider.Radius);
        }catch(OverflowException){return null;}
    }
    private static LogicalScalar?MeasureSpherePenetration(Logical.Vector3 First,LogicalScalar FirstRadius,
        Logical.Vector3 Second,LogicalScalar SecondRadius){
        var Status=Physics<LogicalScalar>.EvaluateSpheres<ProfileScalarMath>(new(First.R,First.U,First.F),new(FirstRadius),
            new(Second.R,Second.U,Second.F),new(SecondRadius),out var Contact);
        return Status switch{
            SphereContactStatus.Overlapping=>Contact.Penetration,
            SphereContactStatus.Touching or SphereContactStatus.Separated=>LogicalScalar.Zero,
            _=>null,
        };
    }
    private bool TrySweepTerrain(in SphereMotion Sphere,in TerrainMotion Terrain,LogicalScalar Start,LogicalScalar DeltaSeconds,
        out LogicalScalar Time,out Logical.Vector3 Point,out Logical.Vector3 Outward){
        Time=default;
        Point=Outward=default;
        var Radius=CrossFrameSurfaceSweepRadius(Terrain.Cell,Sphere.Body.Collider.Radius);
        while(Start<LogicalScalar.One){
            var End=LogicalScalar.One;
            if(Sphere.Stop>Start){End=Min(End,Sphere.Stop);}
            if(Terrain.Stop>Start){End=Min(End,Terrain.Stop);}
            var Interval=End-Start;
            var Relative=Sphere.OffsetAt(End)-Sphere.OffsetAt(Start)-(Terrain.PositionAt(End)-Terrain.PositionAt(Start));
            var UseArc=Sphere.Arc.HasValue&&Start<Sphere.Stop;
            if(Terrain.Spin==Logical.Vector3.Zero&&!UseArc){
                var FramePosition=Terrain.PositionAt(Start);
                if(TryTerrainPose(Terrain.Rotation,Terrain.Offset,out var Origin,out var Rotation)
                    &&Rotation.Conjugate().TryRotate(Sphere.LocalCenterAt(Start)-FramePosition-Origin,out var Local)
                    &&Rotation.Conjugate().TryRotate(Relative,out var Sweep)
                    &&this.TrySweepLinearSurface(Terrain.Cell,Local,Sweep,Radius,out var Fraction,out var LocalPoint,out var LocalNormal)
                    &&Rotation.TryRotate(LocalPoint,out var Surface)&&Rotation.TryRotate(LocalNormal,out var WorldNormal)){
                    Time=Start+Interval*Fraction;
                    Point=Terrain.PositionAt(Time)+Origin+Surface;
                    Outward=WorldNormal;
                    return true;
                }
                Start=End;
                continue;
            }
            var Ball=Sphere;
            var Ground=Terrain;
            var Duration=DeltaSeconds*Interval;
            LogicalScalar 前の値2=Length(Relative);
            LogicalScalar 選んだ値3;
            if(UseArc){
                選んだ値3=Ball.ArcTravelOver(Duration);
            }else{
                選んだ値3=LogicalScalar.Zero;
            }
            var Travel=前の値2+選んだ値3;
            Func<LogicalScalar,Logical.Vector3>?弧の速さ=null;
            if(UseArc){
                弧の速さ=At=>Ball.LocalCenterVelocityAt(At,default)*Duration;
            }
            if(this.TrySweepCurvedTerrainInterval(Terrain,Radius,ContactSlop,Start,End,DeltaSeconds,Relative,default,Travel,
                At=>Ball.LocalCenterAt(At)-Ground.PositionAt(At),out var AtHit,out var FromOwner,out var HitNormal,
                弧の速さ)){
                Time=AtHit;
                Outward=HitNormal;
                Point=Terrain.PositionAt(Time)+FromOwner;
                return true;
            }
            Start=End;
        }
        return false;
    }
    private bool TrySweepCurvedTerrainInterval(in TerrainMotion Terrain,LogicalScalar Radius,LogicalScalar Slop,
        LogicalScalar Start,LogicalScalar End,LogicalScalar Seconds,Logical.Vector3 StartingDisplacement,
        Logical.Vector3 RelativeAcceleration,LogicalScalar TranslationBound,
        Func<LogicalScalar,Logical.Vector3>CenterFromTerrainAt,out LogicalScalar Time,out Logical.Vector3 Point,out Logical.Vector3 Outward,
        Func<LogicalScalar,Logical.Vector3>?ArcDisplacementVelocity=null){
        Time=default;
        Point=Outward=default;
        var Interval=End-Start;
        var Travel=TranslationBound+Terrain.Turn*Interval;
        if(Travel.IsZero){return false;}
        var At=Start;
        List<int>?Triangles=null;
        // 相対並進と回転する頂点の最大移動量で前進幅を制限する。
        for(var Iteration=0;Iteration<128;Iteration++){
            var OwnerRotation=Terrain.RotationAt(At,Seconds);
            if(!TryTerrainPose(OwnerRotation,Terrain.Offset,out var Origin,out var Rotation)
                ||!Rotation.Conjugate().TryRotate(CenterFromTerrainAt(At)-Origin,out var Local)){break;}
            if(!this.TryCcdSurfaceDistance(Terrain.Cell,Local,Travel+Radius+Slop,ref Triangles,
                out var Distance,out var Nearest,out var Normal)){break;}
            var Gap=Distance-Radius;
            if(Gap<=Slop){
                if(!Rotation.TryRotate(Normal,out var WorldNormal)||!Rotation.TryRotate(Nearest,out var WorldNearest)){break;}
                var Lever=Origin+WorldNearest;
                var Approach=StartingDisplacement+RelativeAcceleration*((At-Start)/Interval)
                    +(ArcDisplacementVelocity?.Invoke(At)??default)
                    -Logical.Vector3.Cross(Terrain.Spin*(Seconds*Interval),Lever);
                var Curved=RelativeAcceleration!=default||ArcDisplacementVelocity!=null;
                if((At==Start||Curved)&&Logical.Vector3.Dot(Approach,WorldNormal)>=LogicalScalar.Zero){
                    if(!Curved||At==End){break;}
                    // 離反から再接近へ変わる軌道を追う。接触付近では許容幅内の距離だけ先へ進む。
                    var SeparationStep=(Max(Gap,Slop)/Travel)*Interval/2;
                    if(SeparationStep.IsZero){break;}
                    At+=Min(SeparationStep,End-At);
                    continue;
                }
                Time=At;
                Outward=WorldNormal;
                Point=Lever;
                return true;
            }
            if(At==End||Gap-Slop>Travel){break;}
            var Step=(Min(Gap,Travel)/Travel)*Interval/2;
            if(Step.IsZero){break;}
            At+=Min(Step,End-At);
        }
        return false;
    }
    private void ResolveTerrainImpact(int Index,in TerrainMotion Terrain,(ulong,ulong)Key,
        Logical.Vector3 Point,Logical.Vector3 Normal,LogicalScalar Time,ulong Tick,LogicalScalar DeltaSeconds){
        var UseArc=this.SphereMotions[Index].Arc.HasValue;
        this.ClipSphereMotion(Index,Time,ApplyArc:UseArc);
        var Owner=Terrain.Cell.TerrainOwner??Terrain.Cell;
        var EndPosition=Owner.Position;
        var EndRotation=Owner.Rotation;
        var EndVelocity=Owner.Velocity;
        Owner.Position=Terrain.PositionAt(Time);
        Owner.Rotation=Terrain.RotationAt(Time,DeltaSeconds);
        if(Terrain.PrescribedVelocity is{}Velocity){Owner.Velocity=Velocity;}
        LogicalScalar Applied;
        try{
            Applied=SolveCcdImpact(this.Bodies[Key.Item1],this.Bodies[Key.Item2],Point,Normal,Tick,this.MutableEvents,DeltaSeconds);
        }finally{
            Owner.Position=EndPosition;
            Owner.Rotation=EndRotation;
            if(Terrain.PrescribedVelocity.HasValue){Owner.Velocity=EndVelocity;}
        }
        this.SolvedSpherePairs.Add(Key,Time);
        this.CcdContacts.Add(new(Key.Item1,Key.Item2,new(Point,Normal,ContactSlop,uint.MaxValue),AppliedImpulse:Applied));
        this.ContinueSphereMotion(Index,Time,DeltaSeconds,ResumeRotation:UseArc);
    }
    private static bool TrySweepSphereMotions(in SphereMotion First,in SphereMotion Second,LogicalScalar Start,
        out LogicalScalar Time,out Logical.Vector3 Normal){
        // 静的接触などで一方が先に止まると、そこから先は相対速度が変わる。
        while(Start<LogicalScalar.One){
            var End=LogicalScalar.One;
            if(First.Stop>Start){End=Min(End,First.Stop);}
            if(Second.Stop>Start){End=Min(End,Second.Stop);}
            if(First.Arc.HasValue||Second.Arc.HasValue){
                if(TrySweepSphereArcs(First,Second,Start,End,out Time,out Normal)){return true;}
                Start=End;
                continue;
            }
            var FirstCenter=First.CenterAt(Start);
            var SecondCenter=Second.CenterAt(Start);
            var FirstDelta=First.OffsetAt(End)-First.OffsetAt(Start);
            var SecondDelta=Second.OffsetAt(End)-Second.OffsetAt(Start);
            SweepSphereInterval(FirstCenter,SecondCenter,FirstDelta-SecondDelta,
                First.Body.Collider.Radius,Second.Body.Collider.Radius,out var Impact,out var Hit);
            if(Hit){
                Time=Start+(End-Start)*Impact.Fraction;
                Normal=Impact.Normal;
                return true;
            }
            Start=End;
        }
        Time=default;
        Normal=default;
        return false;
    }
    private static bool TrySweepSphereArcs(SphereMotion First,SphereMotion Second,LogicalScalar Start,LogicalScalar End,
        out LogicalScalar Time,out Logical.Vector3 Normal){
        var FirstMoves=Start<First.Stop;
        var SecondMoves=Start<Second.Stop;
        Logical.Vector3 選んだ値9;
        if(SecondMoves){
            選んだ値9=Second.Displacement;
        }else{
            選んだ値9=default;
        }
        Logical.Vector3 選んだ値4;
        if(FirstMoves){
            選んだ値4=First.Displacement;
        }else{
            選んだ値4=default;
        }
        var PivotDelta=選んだ値9-選んだ値4;
        Logical.Vector3 FirstSpin;
        if(FirstMoves){
            FirstSpin=First.Arc?.AngularTravel??default;
        }else{
            FirstSpin=default;
        }
        Logical.Vector3 SecondSpin;
        if(SecondMoves){
            SecondSpin=Second.Arc?.AngularTravel??default;
        }else{
            SecondSpin=default;
        }
        var FirstTurn=Length(FirstSpin);
        var SecondTurn=Length(SecondSpin);
        var FirstBound=FirstTurn*Length(First.Body.Collider.Center);
        var SecondBound=SecondTurn*Length(Second.Body.Collider.Center);
        var PivotOffset=Second.Start-First.Start;
        return TrySweepSphereCurve(Start,End,First.Body.Collider.Radius,Second.Body.Collider.Radius,
            Length(PivotDelta)+FirstBound+SecondBound,FirstTurn*FirstBound+SecondTurn*SecondBound,Sample,out Time,out Normal);
        (Logical.Vector3 Separation,Logical.Vector3 Velocity)Sample(LogicalScalar At){
            var FirstArm=First.Arc?.ArmAt(First.TimeFromStart(At))??(First.Center-First.Start);
            var SecondArm=Second.Arc?.ArmAt(Second.TimeFromStart(At))??(Second.Center-Second.Start);
            var Relative=PivotOffset+(Second.OffsetAt(At)-First.OffsetAt(At))+(SecondArm-FirstArm);
            return(Relative,PivotDelta+Logical.Vector3.Cross(SecondSpin,SecondArm)-Logical.Vector3.Cross(FirstSpin,FirstArm));
        }
    }
    private static PhysicsQueryStatus SweepSphereInterval(Logical.Vector3 FirstCenter,Logical.Vector3 SecondCenter,Logical.Vector3 Relative,
        LogicalScalar FirstRadius,LogicalScalar SecondRadius,out PhysicsCrossFrameSphereImpact Impact,out bool Hit){
        Impact=default;
        Hit=false;
        if(Relative==Logical.Vector3.Zero){return PhysicsQueryStatus.Success;}
        if(!Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(new(Relative.R,Relative.U,Relative.F),out var Length,out var Direction)
            ||Length.IsZero){return PhysicsQueryStatus.NumericOverflow;}
        Hit=PhysicsNarrowPhase.TrySweepSphere(new(FirstCenter,new(Direction.R,Direction.U,Direction.F),Length),
            Relative,FirstRadius,SecondCenter,SecondRadius,out var Entry,out var Outward,out var Tangent)&&!Tangent;
        if(Hit){Impact=new(Entry/Length,-Outward);}
        return PhysicsQueryStatus.Success;
    }
    private void ClipSphereMotion(int Index,LogicalScalar Time,bool ApplyArc=false){
        var Motion=this.SphereMotions[Index];
        if(Time>=Motion.Stop){return;}
        Motion.Body.Position=Motion.Start+Motion.OffsetAt(Time);
        if(ApplyArc&&Motion.Arc is{}Curve){Motion.Body.Rotation=Curve.RotationAt(Motion.TimeFromStart(Time));}
        this.Broadphase.Upsert(Motion.Body.StableId,this.CalculateBounds(Motion.Body));
        this.SphereMotions[Index]=Motion with{Stop=Time,StaticContact=null};
        this.CcdContacts.RemoveAll(Contact=>Contact.StaticSweepMover==Motion.Body.StableId);
    }
    private static LogicalScalar SolveCcdImpact(Body First,Body Second,Logical.Vector3 Point,Logical.Vector3 Normal,
        ulong Tick,List<PhysicsEvent>Events,LogicalScalar DeltaSeconds){
        var Contact=new CachedContact(First,Second){
            PointCount=1,
        };
        if(Contact.FirstResponse.IsSleeping){Wake(Contact.FirstResponse,Tick,Events);}
        if(Contact.SecondResponse.IsSleeping){Wake(Contact.SecondResponse,Tick,Events);}
        Contact.Points[0]=new CachedPoint{Position=Point,Normal=Normal,Penetration=ContactSlop};
        PrepareBounce(Contact,0,DeltaSeconds);
        for(int Iteration=0;Iteration<8;Iteration++){SolveVelocity(Contact,0,DeltaSeconds);}
        AccumulateTerrainReactions(Contact);
        return Contact.Points[0].NormalImpulse;
    }
    private static void AccumulateTerrainReactions(CachedContact Contact){
        if(Contact.FirstReaction!=default){Contact.First.TerrainReaction=Contact.First.TerrainReaction.Add(Contact.FirstReaction);}
        if(Contact.SecondReaction!=default){Contact.Second.TerrainReaction=Contact.Second.TerrainReaction.Add(Contact.SecondReaction);}
    }
    private void ContinueSphereMotion(int Index,LogicalScalar Time,LogicalScalar DeltaSeconds,bool ResumeRotation=false){
        var Motion=this.SphereMotions[Index];
        var Body=Motion.Body;
        var Start=Body.Position;
        var Rotation=Body.Rotation;
        var Center=Motion.CenterAt(Time);
        if(ResumeRotation&&!PhysicsNarrowPhase.TryColliderCenter(this.CreateShape(Body,Start,Body.Rotation),out Center)){
            throw new OverflowException("The rotating collider center cannot be represented after impact.");
        }
        var Remaining=LogicalScalar.One-Time;
        var Delta=Body.Velocity.Linear*DeltaSeconds;
        var Duration=DeltaSeconds*Remaining;
        Body.Position=this.IntegratePositionWithCcd(Body,Start,Start+Delta*Remaining,Duration,out var Limit,out var StaticContact,
            ContinueSphereSweep:true,SweepRotation:ResumeRotation);
        if(ResumeRotation){
            Body.Rotation=IntegrateRotation(Body.Rotation,Body.Velocity.Angular,Duration);
        }
        this.Broadphase.Upsert(Body.StableId,this.CalculateBounds(Body));
        LogicalScalar 前の値=Time+Remaining*Limit;
        LogicalScalar 選んだ値;
        if(ResumeRotation){
            選んだ値=DeltaSeconds;
        }else{
            選んだ値=LogicalScalar.Zero;
        }
        this.SphereMotions[Index]=CreateSphereMotion(Body,Start,Center,Delta,Time,前の値,CanSweep:true,StaticContact,
            Rotation,選んだ値);
        // 更新した球が以前に衝突したペアを再探索する。同時刻のペアは解決済みのままにする。
        foreach(var(Pair,SolvedAt)in this.SolvedSpherePairs){
            if(SolvedAt<Time&&(Pair.First==Body.StableId||Pair.Second==Body.StableId)){
                this.SolvedSpherePairs.Remove(Pair);
            }
        }
    }
    private void BuildContacts(bool TrySphereDemotion){
        foreach(CcdContact Contact in this.CcdContacts){
            if(this.Bodies.TryGetValue(Contact.First,out Body?First)&&this.Bodies.TryGetValue(Contact.Second,out Body?Second)){
                this.PatchScratch.Clear();
                this.PatchScratch.Add(Contact.Contact);
                this.AddContact(First,Second,this.PatchScratch);
                if(Contact.AppliedImpulse is{}Applied&&this.TryGetContact((Contact.First,Contact.Second),out var Hit)){
                    Hit.SolvedAtImpact=true;
                    Hit.ImpactImpulse+=Applied;
                    Hit.Points[0].Impacted=true;
                    Hit.Points[0].NormalImpulse=LogicalScalar.Zero;
                    Hit.Points[0].TangentImpulse=LogicalScalar.Zero;
                }
            }
        }
        try{
            this.BuildDiscreteContacts(TrySphereDemotion);
            this.FlushSphereContactBatch(TrySphereDemotion);
        }finally{
            this.LocalSphereContactBatch.Clear();
            this.WideSphereContactBatch.Clear();
        }
    }
    private void BuildDiscreteContacts(bool TrySphereDemotion){
        for(int BodyIndex=0;BodyIndex<this.Bodies.Count;BodyIndex++){
            Body Dynamic=this.Bodies.Values[BodyIndex];
            if(Dynamic.RigidBody is not{MotionType:PhysicsMotionType.Dynamic}||Dynamic.Faulted){continue;}
            PhysicsAabb DynamicBounds=this.CalculateBounds(Dynamic);
            this.QueryCandidates.Clear();
            this.Broadphase.Query(DynamicBounds,this.QueryCandidates);
            foreach(ulong OtherId in this.QueryCandidates){
                if(OtherId==Dynamic.StableId){continue;}
                Body Other=this.Bodies[OtherId];
                if(Other.Faulted||Other.RigidBody is{MotionType:PhysicsMotionType.Dynamic}&&Other.StableId<Dynamic.StableId
                    ||!CanCollide(Dynamic,Other)){continue;}
                Body First;
                if(Dynamic.StableId<Other.StableId){
                    First=Dynamic;
                }else{
                    First=Other;
                }
                Body Second;
                if(ReferenceEquals(First,Dynamic)){
                    Second=Other;
                }else{
                    Second=Dynamic;
                }
                // ADR-0078/M0113：静的またはスリープ中のボディに接しているスリープ中のボディは、スリープに入ってから動いていないため、接触状態をそのまま保持する。
                // （狭域判定は行わず、ソルバーも処理しない）。静止した破片の山には、ティックごとの処理コストがかからない。
                if(Dynamic.IsSleeping&&(Other.RigidBody is null||Other.RigidBody is{MotionType:PhysicsMotionType.Dynamic}&&Other.IsSleeping)){
                    if(this.TryGetContact((First.StableId,Second.StableId),out CachedContact Held)){Held.Active=true;}
                    continue;
                }
                if(ProfileScalarMath.UsesQ96_96&&First.Collider.Shape==ColliderShape.Sphere&&Second.Collider.Shape==ColliderShape.Sphere){
                    this.QueueFixedSphereContact(First,Second,TrySphereDemotion);
                    continue;
                }
                this.PatchScratch.Clear();
                if(this.NarrowPhase.TryCreateContacts(this.CreateShape(First),this.CreateShape(Second),this.PatchScratch)){
                    this.AddContact(First,Second,this.PatchScratch);
                }
            }
        }
    }
    private void QueueFixedSphereContact(Body First,Body Second,bool TrySphereDemotion){
        if(!PhysicsNarrowPhase.TryColliderCenter(this.CreateShape(First),out var FirstCenter)
            ||!PhysicsNarrowPhase.TryColliderCenter(this.CreateShape(Second),out var SecondCenter)){return;}
        var Pair=new SphereContactWork(First,Second,PhysicsNarrowPhase.CreateFixedSpherePair(
            FirstCenter,First.Collider.Radius,SecondCenter,Second.Collider.Radius));
        bool RetainHighPrecision=this.TryGetContact((First.StableId,Second.StableId),out var Prior)&&Prior.RetainHighSpherePrecision;
        if(!RetainHighPrecision&&FixedSphereContact.TryPrepareLocal(Pair.Geometry,out var Local)){
            this.LocalSphereContactBatch.Add((Pair,Local));
        }else{
            SphereContactPrecisionReason Reason;
            if(RetainHighPrecision){
                Reason=SphereContactPrecisionReason.RetainedHighPrecision;
            }else{
                Reason=SphereContactPrecisionReason.LocalGeometryNotExact;
            }
            this.WideSphereContactBatch.Add((Pair,Reason));
        }
        if(this.LocalSphereContactBatch.Count+this.WideSphereContactBatch.Count==SphereContactBatchCapacity){
            this.FlushSphereContactBatch(TrySphereDemotion);
        }
    }
    private void FlushSphereContactBatch(bool TrySphereDemotion){
        foreach(var(Work,Local)in this.LocalSphereContactBatch){
            if(FixedSphereContact.TryEvaluateLocal(Work.Geometry.Origin,Local,out var Result,out var Status)){
                this.StoreFixedSphereContact(Work,Status,Result,FixedSphereContactPrecision.Q64_64,SphereContactArithmetic.Storage,
                    SphereContactPrecisionReason.ExactLocalGeometry);
            }else{
                this.WideSphereContactBatch.Add((Work,SphereContactPrecisionReason.LocalResultUncertain));
            }
        }
        foreach(var(Work,Reason)in this.WideSphereContactBatch){
            var Status=FixedSphereContact.EvaluateWide(Work.Geometry,out var Result,out var Arithmetic);
            if(TrySphereDemotion&&Reason==SphereContactPrecisionReason.RetainedHighPrecision
                &&Status==SphereContactStatus.Overlapping
                &&this.ContactBuildTick%16==SphereDemotionPhase(Work.First.StableId,Work.Second.StableId)
                &&FixedSphereContact.TryPrepareLocal(Work.Geometry,out var Local)
                &&FixedSphereContact.TryEvaluateLocal(Work.Geometry.Origin,Local,out var LocalResult,out var LocalStatus)
                &&LocalStatus==Status&&LocalResult==Result){
                // 接触を維持したまま、ソルバーへの入力が変わらない場合にだけ降格する。
                this.StoreFixedSphereContact(Work,Status,LocalResult,FixedSphereContactPrecision.Q64_64,SphereContactArithmetic.Storage,
                    SphereContactPrecisionReason.ReturnedToLocalPrecision);
                continue;
            }
            this.StoreFixedSphereContact(Work,Status,Result,FixedSphereContactPrecision.Q96_96,Arithmetic,Reason);
        }
        this.LocalSphereContactBatch.Clear();
        this.WideSphereContactBatch.Clear();
    }
    private void StoreFixedSphereContact(in SphereContactWork Work,SphereContactStatus Status,
        in Physics<FixedScalar<Q96_96>>.Contact Result,FixedSphereContactPrecision Precision,SphereContactArithmetic Arithmetic,
        SphereContactPrecisionReason Reason){
        if(!PhysicsNarrowPhase.TryGetFixedSphereCandidate(Status,Result,Precision,Arithmetic,Reason,out var Candidate)){return;}
        this.PatchScratch.Clear();
        this.PatchScratch.Add(Candidate);
        // 接触の解決と通知は StableId 順のキャッシュを読んで行う。
        this.AddContact(Work.First,Work.Second,this.PatchScratch);
    }
    /// <summary>
    /// このティックのボディ対の接触パッチを保存する（M0124：面の向きごとに1つ、最も深いものが先）。形状要素と法線（約18度以内）が前ティックのパッチと一致するパッチは、そのパッチのウォームスタート済み
    /// 力積を要素ごとに引き継ぐ。一致しない場合はゼロから始める。同じボディ対に同一ティック中2つ目の接触（CCD の接触に続いて狭域判定の接触が発生する場合など）があるときは、より深い場合に限って先の接触を
    /// 置き換える。
    /// </summary>
    private void AddContact(Body First,Body Second,List<PhysicsContactCandidate>Candidates){
        (ulong First,ulong Second)Key=(First.StableId,Second.StableId);
        if(!this.TryGetContact(Key,out CachedContact Contact)){
            Contact=new CachedContact(First,Second);
            this.ContactCache.Add(Key,Contact);
        }
        var Deepest=LogicalScalar.Zero;
        foreach(var Candidate in Candidates){if(Candidate.Penetration>Deepest){Deepest=Candidate.Penetration;}}
        if(Contact.Active&&Contact.MaximumPenetration>=Deepest){return;}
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
            if(Patches==PhysicsNarrowPhase.MaximumContactPatches||Count+Candidate.Count>Contact.Points.Length){break;}
            Logical.Vector3 Normal;
            if(Candidate.Normal.TryNormalize(out Logical.Vector3 Unit)){
                Normal=Unit;
            }else{
                Normal=Logical.Vector3.UnitU;
            }
            var Match=-1;
            for(var Patch=0;Patch<PreviousPatches&&Match<0;Patch++){
                if(!Taken[Patch]&&PreviousFeature[Patch]==Candidate.FeatureId&&Logical.Vector3.Dot(PreviousNormal[Patch],Normal)>=LogicalScalar.FromSingle(0.95f)){Match=Patch;}
            }
            if(Match>=0){Taken[Match]=true;}
            Contact.PatchStart[Patches]=Count;
            Contact.PatchCount[Patches]=Candidate.Count;
            Contact.PatchFeature[Patches]=Candidate.FeatureId;
            Contact.PatchNormal[Patches]=Normal;
            for(int Index=0;Index<Candidate.Count;Index++){
                ref CachedPoint Point=ref Contact.Points[Count+Index];
                if(Match>=0&&Index<PreviousCount[Match]){Point=Contact.Previous[PreviousStart[Match]+Index];}
                Point.Normal=Normal;
                Point.Position=Candidate.GetPosition(Index);
                Point.Penetration=Candidate.GetPenetration(Index);
            }
            Count+=Candidate.Count;
            Patches++;
        }
        Contact.PointCount=Count;
        Contact.Patches=Patches;
        if(Patches==1){
            Contact.SphereArithmetic=Candidates[0].SphereArithmetic;
        }else{
            Contact.SphereArithmetic=null;
        }
        if(Patches==1){
            Contact.SpherePrecisionReason=Candidates[0].SpherePrecisionReason;
        }else{
            Contact.SpherePrecisionReason=null;
        }
        if(Patches==1&&First.Collider.Shape==ColliderShape.Sphere&&Second.Collider.Shape==ColliderShape.Sphere){
            bool Retained=Contact.RetainHighSpherePrecision;
            Contact.RetainHighSpherePrecision=Candidates[0].RetainHighSpherePrecision||
                Retained&&Candidates[0].SpherePrecisionReason!=SphereContactPrecisionReason.ReturnedToLocalPrecision;
            if(this.SpherePrecisionTransitions is{}History&&Retained!=Contact.RetainHighSpherePrecision
                &&Candidates[0].SpherePrecisionReason is{}Reason){
                if(History.Count==MaximumSpherePrecisionTransitions){
                    History.Dequeue();
                    this.SpherePrecisionTransitionsTruncated=true;
                }
                FixedSphereContactPrecision From;
                if(Retained){
                    From=FixedSphereContactPrecision.Q96_96;
                }else{
                    From=FixedSphereContactPrecision.Q64_64;
                }
                FixedSphereContactPrecision To;
                if(Retained){
                    To=FixedSphereContactPrecision.Q64_64;
                }else{
                    To=FixedSphereContactPrecision.Q96_96;
                }
                History.Enqueue(new(this.ContactBuildTick,BuildPairId(Key.First,Key.Second),From,To,Reason));
            }
        }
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
            if(!IsPersistentConstraint(Contact)){continue;}
            var First=Contact.FirstResponse;
            var Second=Contact.SecondResponse;
            var FirstAwake=IsAwakeDynamic(First);
            var SecondAwake=IsAwakeDynamic(Second);
            if(FirstAwake&&Second.IsSleeping&&IsDynamic(Second)){Wake(Second,Tick,this.MutableEvents);SecondAwake=true;}
            if(SecondAwake&&First.IsSleeping&&IsDynamic(First)){Wake(First,Tick,this.MutableEvents);FirstAwake=true;}
            if(FirstAwake||SecondAwake){this.SolvingContacts.Add(Contact);}
        }
        try{
            int?IslandCount=null;
            if(this.ContactWorkerLimit==1||this.SolvingContacts.Count<32){
                SolveContactIsland(this.SolvingContacts,DeltaSeconds);
            }else{
                IslandCount=this.SolveIndependentContacts(DeltaSeconds);
            }
            this.LastContactSolve=new(this.SolvingContacts.Count,IslandCount,this.ContactWorkerLimit);
        }finally{
            this.SolvingContacts.Clear();
        }
    }
    private static Body FindContactRoot(Dictionary<Body,Body>Parents,Body Body){
        Body Parent=Parents[Body];
        while(!ReferenceEquals(Body,Parent)){
            Body Grandparent=Parents[Parent];
            Parents[Body]=Grandparent;
            Body=Parent;
            Parent=Grandparent;
        }
        return Body;
    }
    // 静的・キネマティックボディは読取り専用。反作用を受ける動的ボディだけを結合する。
    private static void JoinContactBodies(Dictionary<Body,Body>Parents,CachedContact Contact){
        Body First=Contact.FirstResponse,Second=Contact.SecondResponse;
        bool FirstDynamic=IsDynamic(First),SecondDynamic=IsDynamic(Second);
        if(FirstDynamic){Parents.TryAdd(First,First);}
        if(SecondDynamic){Parents.TryAdd(Second,Second);}
        if(!FirstDynamic||!SecondDynamic){return;}
        Body Left=FindContactRoot(Parents,First),Right=FindContactRoot(Parents,Second);
        if(Left.StableId<Right.StableId){Parents[Right]=Left;}else if(Right.StableId<Left.StableId){Parents[Left]=Right;}
    }
    private int SolveIndependentContacts(LogicalScalar DeltaSeconds){
        int IslandCount=0;
        try{
            foreach(var Contact in this.SolvingContacts){
                JoinContactBodies(this.ContactParents,Contact);
            }
            // 接触キャッシュの安定 ID 順を各 Island の中でも維持する。
            foreach(var Contact in this.SolvingContacts){
                Body 選んだ値10;
                if(IsDynamic(Contact.FirstResponse)){
                    選んだ値10=Contact.FirstResponse;
                }else{
                    選んだ値10=Contact.SecondResponse;
                }
                Body Root=FindContactRoot(this.ContactParents,選んだ値10);
                if(!this.ContactIslandByRoot.TryGetValue(Root,out var Island)){
                    if(IslandCount==this.ContactIslands.Count){this.ContactIslands.Add(new ContactIsland());}
                    Island=this.ContactIslands[IslandCount++];
                    this.ContactIslandByRoot.Add(Root,Island);
                }
                Island.Contacts.Add(Contact);
            }
            if(IslandCount==1){
                SolveContactIsland(this.ContactIslands[0].Contacts,DeltaSeconds);
                return IslandCount;
            }
            Parallel.For(0,IslandCount,new ParallelOptions{
                MaxDegreeOfParallelism=this.ContactWorkerLimit,TaskScheduler=TaskScheduler.Default,
            },Index=>{
                ContactIsland Island=this.ContactIslands[Index];
                try{SolveContactIsland(Island.Contacts,DeltaSeconds);}catch(Exception Error){Island.Failure=ExceptionDispatchInfo.Capture(Error);}
            });
            for(int Index=0;Index<IslandCount;Index++){this.ContactIslands[Index].Failure?.Throw();}
            return IslandCount;
        }finally{
            this.ContactParents.Clear();
            this.ContactIslandByRoot.Clear();
            for(int Index=0;Index<IslandCount;Index++){
                this.ContactIslands[Index].Contacts.Clear();
                this.ContactIslands[Index].Failure=null;
            }
        }
    }
    private static void SolveContactIsland(List<CachedContact>Contacts,LogicalScalar DeltaSeconds){
        foreach(var Contact in Contacts){
            for(int PointIndex=0;PointIndex<Contact.PointCount;PointIndex++){PrepareBounce(Contact,PointIndex,DeltaSeconds);}
            Contact.PreparedForVelocity=true;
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
                for(int PointIndex=0;PointIndex<Contact.PointCount;PointIndex++){SolvePosition(Contact,PointIndex);}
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
        LogicalScalar Gap;
        if(Point.Penetration<LogicalScalar.Zero){
            Gap=-Point.Penetration;
        }else{
            Gap=LogicalScalar.Zero;
        }
        // 衝撃を止めた力積は、その後ボディを支える力ではない。ウォームスタートすると衝撃時の速度で面から跳ね返り、また、
        // 反復処理で力積を再び取り除くと、各接触点に残った力積が回転力になる（速度30 m/sで壁に衝突する車など）。
        if(Point.Impacted){
            Point.NormalImpulse=LogicalScalar.Zero;
            Point.TangentImpulse=LogicalScalar.Zero;
        }
        Point.Impacted=NormalVelocity<-RestitutionVelocityThreshold;
        Point.Reaching=Gap.IsZero||-NormalVelocity*DeltaSeconds>Gap;
        if(Point.Reaching&&NormalVelocity<-RestitutionVelocityThreshold){
            Point.Bounce=-NormalVelocity*Restitution;
        }else{
            Point.Bounce=LogicalScalar.Zero;
        }
    }
    private static void SolveVelocity(CachedContact Contact,int PointIndex,LogicalScalar DeltaSeconds){
        ref CachedPoint Point=ref Contact.Points[PointIndex];
        Logical.Vector3 Relative=PointVelocity(Contact.SecondResponse,Point.Position)-PointVelocity(Contact.FirstResponse,Point.Position);
        LogicalScalar NormalVelocity=Logical.Vector3.Dot(Relative,Point.Normal);
        // このステップで面に届かない予測接触点は拘束しない。届く点は接触中の点と同じように拘束する（壁から数ミリ離れた角が、なお接近していたときに、
        // ボディを回転させてしまうため）。
        LogicalScalar Target;
        if(Point.Reaching){
            Target=Point.Bounce;
        }else{
            Target=Point.Penetration/DeltaSeconds;
        }
        LogicalScalar Effective=EffectiveMass(Contact,Point,Point.Normal);
        if(Effective<=LogicalScalar.Zero){return;}
        LogicalScalar Delta=(Target-NormalVelocity)/Effective;
        LogicalScalar Previous=Point.NormalImpulse;
        Point.NormalImpulse=Max(LogicalScalar.Zero,Previous+Delta);
        ApplyImpulse(Contact,Point,Point.Normal*(Point.NormalImpulse-Previous));
        Relative=PointVelocity(Contact.SecondResponse,Point.Position)-PointVelocity(Contact.FirstResponse,Point.Position);
        Logical.Vector3 TangentVelocity=Relative-Point.Normal*Logical.Vector3.Dot(Relative,Point.Normal);
        if(!TangentVelocity.TryNormalize(out Logical.Vector3 Tangent)){return;}
        if(Point.Tangent.LengthSquared.IsZero||Logical.Vector3.Dot(Point.Tangent,Tangent)<LogicalScalar.Zero){
            Point.Tangent=Tangent;
            Point.TangentImpulse=LogicalScalar.Zero;
        }
        LogicalScalar TangentEffective=EffectiveMass(Contact,Point,Point.Tangent);
        if(TangentEffective<=LogicalScalar.Zero){return;}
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
        if(Penetration.IsZero){return;}
        var First=Contact.FirstResponse;
        var Second=Contact.SecondResponse;
        LogicalScalar FirstInverse=InverseMass(First);
        LogicalScalar SecondInverse=InverseMass(Second);
        LogicalScalar Total=FirstInverse+SecondInverse;
        if(Total.IsZero){return;}
        LogicalScalar Correction=Penetration*PositionCorrection
            /LogicalScalar.FromInt64(checked(3*Contact.PointCount));
        Logical.Vector3 Offset=Point.Normal*(Correction/Total);
        // ADR-0078/M0113：補正によってボディは動くが、この動きはスリープ解除の判定には使わない。静止中のボディは毎ティック支持面から押し出される。
        // （重力で g·Δt² だけ沈み、その分を押し戻す）。これを動きとして数えると、静止中のボディがいつまでもスリープに入らない。
        if(!FirstInverse.IsZero){First.Position-=Offset*FirstInverse;}
        if(!SecondInverse.IsZero){Second.Position+=Offset*SecondInverse;}
        Point.Penetration=Max(ContactSlop,Point.Penetration-Correction);
    }
    private void PublishContactEvents(ulong Tick){
        this.ContactRemovalScratch.Clear();
        for(int ContactIndex=0;ContactIndex<this.ContactCache.Count;ContactIndex++){
            CachedContact Contact=this.ContactCache.Values[ContactIndex];
            (ulong First,ulong Second)Key=this.ContactCache.Keys[ContactIndex];
            ulong PairId=BuildPairId(Key.First,Key.Second);
            if(Contact.Active){
                if(Contact.IsTrigger){
                    if(!Contact.WasActive){this.MutableEvents.Add(new PhysicsEvent(Tick,PairId,PhysicsEventType.TriggerBegin,Contact.First.Entity,Contact.Second.Entity,default,default));}
                }else{
                    PhysicsEventType Type;
                    if(Contact.WasActive){
                        Type=PhysicsEventType.ContactPersist;
                    }else{
                        Type=PhysicsEventType.ContactBegin;
                    }
                    this.MutableEvents.Add(new PhysicsEvent(Tick,PairId,Type,Contact.First.Entity,Contact.Second.Entity,Contact.TotalNormalImpulse,default));
                }
            }else{
                if(Contact.WasActive){
                    PhysicsEventType Type;
                    if(Contact.IsTrigger){
                        Type=PhysicsEventType.TriggerEnd;
                    }else{
                        Type=PhysicsEventType.ContactEnd;
                    }
                    this.MutableEvents.Add(new PhysicsEvent(Tick,PairId,Type,Contact.First.Entity,Contact.Second.Entity,default,default));
                }
                this.ContactRemovalScratch.Add(Key);
            }
        }
        foreach((ulong First,ulong Second)Key in this.ContactRemovalScratch){this.ContactCache.Remove(Key);}
    }
    private static void ApplyImpulse(CachedContact Contact,in CachedPoint Point,Logical.Vector3 Impulse){
        if(Impulse==Logical.Vector3.Zero){return;}
        var First=Contact.FirstResponse;
        var Second=Contact.SecondResponse;
        LogicalScalar FirstInverse=InverseMass(First);
        var FirstVelocity=First.Velocity;
        var FirstDeferred=First.DeferredLinearImpulse;
        var FirstAngularDeferred=First.DeferredAngularImpulse;
        bool FirstDynamic=First.RigidBody is{MotionType:PhysicsMotionType.Dynamic};
        if(First.RigidBody is{MotionType:PhysicsMotionType.Dynamic,Mass:var FirstMass}){
            ApplyLinearImpulseKeepingRemainder(-Impulse,FirstMass,ref FirstVelocity.Linear,ref FirstDeferred);
            if(CanResolveContactRotation(First,FirstInverse)){
                var Angular=Logical.Vector3.Cross(Point.Position-First.Position,Impulse);
                FirstVelocity.Angular=AngularVelocityAfterImpulse(First,-Angular,-ApplyInverseInertia(First,Angular),ref FirstAngularDeferred);
            }
        }
        LogicalScalar SecondInverse=InverseMass(Second);
        var SecondVelocity=Second.Velocity;
        var SecondDeferred=Second.DeferredLinearImpulse;
        var SecondAngularDeferred=Second.DeferredAngularImpulse;
        bool SecondDynamic=Second.RigidBody is{MotionType:PhysicsMotionType.Dynamic};
        if(Second.RigidBody is{MotionType:PhysicsMotionType.Dynamic,Mass:var SecondMass}){
            ApplyLinearImpulseKeepingRemainder(Impulse,SecondMass,ref SecondVelocity.Linear,ref SecondDeferred);
            if(CanResolveContactRotation(Second,SecondInverse)){
                var Angular=Logical.Vector3.Cross(Point.Position-Second.Position,Impulse);
                SecondVelocity.Angular=AngularVelocityAfterImpulse(Second,Angular,ApplyInverseInertia(Second,Angular),ref SecondAngularDeferred);
            }
        }
        // 接触ごとに保持し、Island の並列処理ではキネマティックセルに書き込まない。
        if(Contact.First.TerrainReactionOrigin is{}FirstOrigin){
            Contact.FirstReaction=Contact.FirstReaction.AddAt(Point.Position-FirstOrigin,-Impulse);
        }
        if(Contact.Second.TerrainReactionOrigin is{}SecondOrigin){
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
        if(Body.Collider.Shape==ColliderShape.Sphere&&!TryGetSphereInertiaFactors(Body,out _)){
            Body.Velocity.Angular+=ResolveWideSphereAngularImpulse(Body,IntegrateTorque(Torque,DeltaSeconds),ref Deferred);
            Body.DeferredAngularImpulse=Deferred;
            return;
        }
        var Projected=ApplyInverseInertia(Body,Torque)*DeltaSeconds;
        if(CanAccumulateAngularImpulse(Body.Collider.Shape)){
            Body.Velocity.Angular=AngularVelocityAfterImpulse(Body,IntegrateTorque(Torque,DeltaSeconds),Projected,ref Deferred);
        }else{
            Body.Velocity.Angular=Body.Velocity.Angular+Projected;
        }
        Body.DeferredAngularImpulse=Deferred;
    }
    private static Logical.Vector3 IntegrateTorque(Logical.Vector3 Torque,LogicalScalar Seconds){
        if(!PhysicsComponents.Physics<LogicalScalar>.TryIntegrateTorque<ProfileScalarMath>(
            new(Torque.R,Torque.U,Torque.F),Seconds,out var Impulse)){throw new OverflowException();}
        return new(Impulse.R,Impulse.U,Impulse.F);
    }
    private static Logical.Vector3 AngularVelocityAfterImpulse(Body Body,Logical.Vector3 Impulse,Logical.Vector3 Projected,
        ref Logical.Vector3 Deferred){
        var Initial=Body.Velocity.Angular;
        if(!CanAccumulateAngularImpulse(Body.Collider.Shape)||Impulse==Logical.Vector3.Zero){
            return Initial+Projected;
        }
        if(Body.Collider.Shape!=ColliderShape.Sphere){
            return PrincipalAngularVelocityAfterImpulse(Body,Impulse,ref Deferred);
        }
        if(!TryGetSphereInertiaFactors(Body,out var Factors)){
            return Initial+ResolveWideSphereAngularImpulse(Body,Impulse,ref Deferred);
        }
        var R=ResolveAngularAxis(Impulse.R,Projected.R,Deferred.R,Factors,out var NextR);
        var U=ResolveAngularAxis(Impulse.U,Projected.U,Deferred.U,Factors,out var NextU);
        var F=ResolveAngularAxis(Impulse.F,Projected.F,Deferred.F,Factors,out var NextF);
        Deferred=new(NextR,NextU,NextF);
        return Initial+new Logical.Vector3(R,U,F);
    }
    private static bool TryGetSphereInertiaFactors(Body Body,out Logical.Vector3 Factors){
        var Radius=Body.Collider.Radius;
        var ScaledMass=LogicalScalar.FromSingle(0.4f)*Body.RigidBody!.Value.Mass;
        var One=LogicalScalar.One;
        if(!LogicalScalar.TryMultiply(ScaledMass,Radius,out var Partial)){
            Factors=new(Radius,Radius,ScaledMass);
            return true;
        }
        if(!LogicalScalar.TryMultiply(Partial,Radius,out var Moment)){
            Factors=new(Radius,Partial,One);
            return true;
        }
        Factors=new(Moment,One,One);
        return!Moment.IsZero;
    }
    private static Logical.Vector3 ResolveWideSphereAngularImpulse(Body Body,Logical.Vector3 Impulse,ref Logical.Vector3 Deferred){
#if CGE_NUMERIC_FLOAT || CGE_NUMERIC_DOUBLE
        return default;
#else
        if(Impulse==default){return default;}
        var Moment=GetWideSphereInertiaNumerator(Body);
        var FractionBits=4*ProfileScalarMath.FixedFractionBits;
        var Scale=WideFixedInteger.PowerOfTwo(FractionBits);
        var R=Change(Impulse.R,Deferred.R,out var NextR);
        var U=Change(Impulse.U,Deferred.U,out var NextU);
        var F=Change(Impulse.F,Deferred.F,out var NextF);
        Deferred=new(NextR,NextU,NextF);
        return new(R,U,F);
        LogicalScalar Change(LogicalScalar Value,LogicalScalar Remainder,out LogicalScalar Next){
            Next=Remainder;
            if(Value.IsZero){return default;}
            var Sum=ProfileScalarMath.ReadFixedInteger(Value)+ProfileScalarMath.ReadFixedInteger(Remainder);
            var Spin=WideFixedInteger.Divide(Sum,Moment,FractionBits);
            var Applied=WideFixedInteger.Divide(Spin*Moment,Scale,0);
            if(!ProfileScalarMath.TryCreateFixedInteger(Spin,out var Result)
                ||!ProfileScalarMath.TryCreateFixedInteger(Sum-Applied,out Next)){
                throw new OverflowException("Sphere angular impulse cannot be represented.");
            }
            return Result;
        }
#endif
    }
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
    private static WideFixedInteger GetWideSphereInertiaNumerator(Body Body){
        var Radius=ProfileScalarMath.ReadFixedInteger(Body.Collider.Radius);
        var Mass=ProfileScalarMath.ReadFixedInteger(Body.RigidBody!.Value.Mass);
        var Factor=ProfileScalarMath.ReadFixedInteger(LogicalScalar.FromSingle(0.4f));
        // 係数、質量、半径二つを掛けた値は、保存型の小数ビット数の4倍で保持する。
        return Factor*Mass*Radius*Radius;
    }
#endif
    private static bool CanAccumulateAngularImpulse(ColliderShape Shape)=>
        Shape is ColliderShape.Sphere or ColliderShape.Box or ColliderShape.Capsule;
    private static Logical.Vector3 PrincipalAngularVelocityAfterImpulse(Body Body,Logical.Vector3 Impulse,ref Logical.Vector3 Deferred){
        var Initial=Body.Velocity.Angular;
        // 未反映の運動量はワールド軸で保存し、今回の姿勢で主慣性軸へ変換する。
        var Rotation=Body.Rotation;
        var Inertia=CalculateInertia(Body,Body.RigidBody!.Value.Mass);
        if(!Inertia.R.IsZero&&!Inertia.U.IsZero&&!Inertia.F.IsZero){
            var Spin=new PhysicsComponents.Physics<LogicalScalar>.AngularVelocity(Initial.R,Initial.U,Initial.F);
            var Remainder=new PhysicsComponents.Physics<LogicalScalar>.AngularImpulseRemainder(Deferred.R,Deferred.U,Deferred.F);
            if(!PhysicsComponents.Physics<LogicalScalar>.TryApplyAngularImpulse<ProfileScalarMath>(ref Spin,ref Remainder,
                new(Inertia.R,Inertia.U,Inertia.F),new(Rotation.R,Rotation.U,Rotation.F,Rotation.W),new(Impulse.R,Impulse.U,Impulse.F))){
                throw new OverflowException();
            }
            Deferred=new(Remainder.R,Remainder.U,Remainder.F);
            return new(Spin.R,Spin.U,Spin.F);
        }
        // 現在の格子で慣性がゼロに丸まった軸は、既存の軸ロックとして扱う。
        var Inverse=Rotation.Conjugate();
        var Sum=Deferred+Impulse;
        if(!Inverse.TryRotate(Sum,out var Local)){throw new OverflowException();}
        LogicalScalar 選んだ値11;
        if(Inertia.R.IsZero){
            選んだ値11=LogicalScalar.Zero;
        }else{
            選んだ値11=Local.R/Inertia.R;
        }
        LogicalScalar 選んだ値5;
        if(Inertia.U.IsZero){
            選んだ値5=LogicalScalar.Zero;
        }else{
            選んだ値5=Local.U/Inertia.U;
        }
        LogicalScalar 選んだ値;
        if(Inertia.F.IsZero){
            選んだ値=LogicalScalar.Zero;
        }else{
            選んだ値=Local.F/Inertia.F;
        }
        var LocalChange=new Logical.Vector3(
            選んだ値11,
            選んだ値5,
            選んだ値);
        if(!Rotation.TryRotate(LocalChange,out var Change)){throw new OverflowException();}
        if(Change==Logical.Vector3.Zero){
            Deferred=Sum;
            return Initial;
        }
        if(!Inverse.TryRotate(Change,out var ActualLocalChange)
            ||!Rotation.TryRotate(new(ActualLocalChange.R*Inertia.R,ActualLocalChange.U*Inertia.U,ActualLocalChange.F*Inertia.F),out var Applied)){
            throw new OverflowException();
        }
        Deferred=Sum-Applied;
        return Initial+Change;
    }
    private static LogicalScalar ResolveAngularAxis(LogicalScalar Impulse,LogicalScalar Projected,LogicalScalar Deferred,
        Logical.Vector3 Factors,out LogicalScalar NextDeferred){
        if(Impulse.IsZero){
            NextDeferred=Deferred;
            return LogicalScalar.Zero;
        }
        var Sum=Deferred+Impulse;
        LogicalScalar Change;
        if(Deferred.IsZero){
            Change=Projected;
        }else{
            Change=Sum/Factors.R/Factors.U/Factors.F;
        }
        // 除算と逆順に掛けて、表現できない慣性の積を作らずに反映分を求める。
        if(Change.IsZero){
            NextDeferred=Sum;
        }else{
            NextDeferred=Sum-Change*Factors.F*Factors.U*Factors.R;
        }
        return Change;
    }
    private static void ApplyLinearImpulseKeepingRemainder(Logical.Vector3 Impulse,LogicalScalar Mass,
        ref Logical.Vector3 Velocity,ref Logical.Vector3 Deferred){
        var Speed=new PhysicsComponents.Physics<LogicalScalar>.Velocity(Velocity.R,Velocity.U,Velocity.F);
        var Remainder=new PhysicsComponents.Physics<LogicalScalar>.LinearImpulseRemainder(Deferred.R,Deferred.U,Deferred.F);
        if(!PhysicsComponents.Physics<LogicalScalar>.TryApplyLinearImpulse<ProfileScalarMath>(
            ref Speed,ref Remainder,new(new(Mass)),new(Impulse.R,Impulse.U,Impulse.F))){
            throw new OverflowException();
        }
        Velocity=new(Speed.R,Speed.U,Speed.F);
        Deferred=new(Remainder.R,Remainder.U,Remainder.F);
    }
    private static LogicalScalar EffectiveMass(CachedContact Contact,in CachedPoint Point,Logical.Vector3 Direction){
        var First=Contact.FirstResponse;
        var Second=Contact.SecondResponse;
        Logical.Vector3 FirstArm=Point.Position-First.Position;
        Logical.Vector3 SecondArm=Point.Position-Second.Position;
        var FirstInverse=InverseMass(First);
        var SecondInverse=InverseMass(Second);
        var Result=FirstInverse+SecondInverse;
        return Result+ContactAngularInverseMass(First,FirstArm,Direction,FirstInverse)
            +ContactAngularInverseMass(Second,SecondArm,Direction,SecondInverse);
    }
    private static LogicalScalar ContactInverseMass(Body Body,Logical.Vector3 Arm,Logical.Vector3 Direction){
        var Inverse=InverseMass(Body);
        return Inverse+ContactAngularInverseMass(Body,Arm,Direction,Inverse);
    }
    private static LogicalScalar ContactAngularInverseMass(Body Body,Logical.Vector3 Arm,Logical.Vector3 Direction,LogicalScalar Inverse){
        if(!CanResolveContactRotation(Body,Inverse)){return LogicalScalar.Zero;}
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        if(Body.Collider.Shape==ColliderShape.Sphere&&!TryGetSphereInertiaFactors(Body,out _)){
            return WideSphereContactAngularInverseMass(Body,Arm,Direction);
        }
#endif
        var Angular=ApplyInverseInertia(Body,Logical.Vector3.Cross(Arm,Direction));
        return Logical.Vector3.Dot(Logical.Vector3.Cross(Angular,Arm),Direction);
    }
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
    private static LogicalScalar WideSphereContactAngularInverseMass(Body Body,Logical.Vector3 Arm,Logical.Vector3 Direction){
        var R=ProfileScalarMath.ReadFixedInteger(Arm.R);
        var U=ProfileScalarMath.ReadFixedInteger(Arm.U);
        var F=ProfileScalarMath.ReadFixedInteger(Arm.F);
        var DR=ProfileScalarMath.ReadFixedInteger(Direction.R);
        var DU=ProfileScalarMath.ReadFixedInteger(Direction.U);
        var DF=ProfileScalarMath.ReadFixedInteger(Direction.F);
        var CrossR=U*DF-F*DU;
        var CrossU=F*DR-R*DF;
        var CrossF=R*DU-U*DR;
        var Squared=CrossR*CrossR+CrossU*CrossU+CrossF*CrossF;
        if(Squared.IsZero){return LogicalScalar.Zero;}
        // 球の回転項は |腕 × 方向|² / 慣性。分子と分母はどちらも保存型の小数ビット数の4倍で表す。
        var Result=WideFixedInteger.Divide(Squared,GetWideSphereInertiaNumerator(Body),ProfileScalarMath.FixedFractionBits);
        if(ProfileScalarMath.TryCreateFixedInteger(Result,out var Value)){
            return Value;
        }else{
            throw new OverflowException("Sphere contact inverse mass cannot be represented.");
        }
    }
#endif
    // 球の慣性は因子ごとに扱えるため、逆質量が丸めでゼロでも角力積を反映または保持できる。
    private static bool CanResolveContactRotation(Body Body,LogicalScalar InverseMass)=>
        !InverseMass.IsZero||Body.Collider.Shape==ColliderShape.Sphere&&IsDynamic(Body);
    private static Logical.Vector3 ApplyInverseInertia(Body Body,Logical.Vector3 WorldTorque){
        if(WorldTorque==Logical.Vector3.Zero
            ||Body.RigidBody is not{MotionType:PhysicsMotionType.Dynamic,Mass:var Mass}){return Logical.Vector3.Zero;}
        Logical.Vector3 Inertia;
        if(Body.Collider.Shape==ColliderShape.Sphere){
            if(!TryGetSphereInertiaFactors(Body,out var Factors)){
                Logical.Vector3 Deferred=default;
                return ResolveWideSphereAngularImpulse(Body,WorldTorque,ref Deferred);
            }
            // 球は全方向で慣性が等しい。表現できる因子はまとめ、段階的な除算の丸めを減らす。
            if(Factors.U!=LogicalScalar.One||Factors.F!=LogicalScalar.One){
                return WorldTorque/Factors.R/Factors.U/Factors.F;
            }
            Inertia=new Logical.Vector3(Factors.R,Factors.R,Factors.R);
        }else{
            Inertia=CalculateInertia(Body,Mass);
        }
        LogicalQuaternion InverseRotation=Body.Rotation.Conjugate();
        if(!InverseRotation.TryRotate(WorldTorque,out Logical.Vector3 Local)){throw new OverflowException();}
        LogicalScalar 選んだ値12;
        if(Inertia.R.IsZero){
            選んだ値12=LogicalScalar.Zero;
        }else{
            選んだ値12=Local.R/Inertia.R;
        }
        LogicalScalar 選んだ値6;
        if(Inertia.U.IsZero){
            選んだ値6=LogicalScalar.Zero;
        }else{
            選んだ値6=Local.U/Inertia.U;
        }
        LogicalScalar 選んだ値2;
        if(Inertia.F.IsZero){
            選んだ値2=LogicalScalar.Zero;
        }else{
            選んだ値2=Local.F/Inertia.F;
        }
        Local=new Logical.Vector3(
            選んだ値12,
            選んだ値6,
            選んだ値2);
        if(Body.Rotation.TryRotate(Local,out Logical.Vector3 World)){
            return World;
        }else{
            throw new OverflowException();
        }
    }
    private static Logical.Vector3 CalculateInertia(Body Body,LogicalScalar Mass){
        if(Body.Collider.Shape==ColliderShape.Capsule){
            LogicalScalar Radius=Body.Collider.Radius;
            LogicalScalar HalfHeight=Body.Collider.HalfHeight;
            LogicalScalar CylinderWeight=LogicalScalar.FromInt64(2)*Radius*Radius*HalfHeight;
            LogicalScalar SphereWeight=LogicalScalar.FromSingle(4f/3f)*Radius*Radius*Radius;
            LogicalScalar TotalWeight=CylinderWeight+SphereWeight;
            LogicalScalar CylinderMass;
            if(TotalWeight.IsZero){
                CylinderMass=LogicalScalar.Zero;
            }else{
                CylinderMass=Mass*CylinderWeight/TotalWeight;
            }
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
        Logical.Vector3 Half;
        if(Body.Asset is null){
            Half=Body.Collider.HalfExtents;
        }else{
            Half=(Body.Asset.Bounds.Max-Body.Asset.Bounds.Min)/LogicalScalar.FromInt64(2);
        }
        LogicalScalar Third=LogicalScalar.One/LogicalScalar.FromInt64(3);
        return new Logical.Vector3(
            Mass*Third*(Half.U*Half.U+Half.F*Half.F),
            Mass*Third*(Half.R*Half.R+Half.F*Half.F),
            Mass*Third*(Half.R*Half.R+Half.U*Half.U));
    }
    private static LogicalScalar DampingFactor(LogicalScalar Damping,LogicalScalar DeltaSeconds){
        if(PhysicsComponents.Physics<LogicalScalar>.TryGetDampingFactor<ProfileScalarMath>(Damping,DeltaSeconds,out var Factor)){
            return Factor;
        }else{
            throw new OverflowException();
        }
    }
    private static Logical.Vector3 PointVelocity(Body Body,Logical.Vector3 Point)=>
        PointVelocity(Body.Velocity,Point-Body.Position);
    private static Logical.Vector3 PointVelocity(in PhysicsVelocity Velocity,Logical.Vector3 Arm)=>
        Velocity.Linear+Logical.Vector3.Cross(Velocity.Angular,Arm);
    private static LogicalScalar InverseMass(Body Body){
        if(Body.RigidBody is{MotionType:PhysicsMotionType.Dynamic,Mass:var Mass}){
            return LogicalScalar.One/Mass;
        }else{
            return LogicalScalar.Zero;
        }
    }
    private static LogicalQuaternion IntegrateRotation(LogicalQuaternion Rotation,Logical.Vector3 AngularVelocity,LogicalScalar DeltaSeconds){
        if(AngularVelocity==default){return Rotation;}
        var Pose=new Space<LogicalScalar>.Rotation(Rotation.R,Rotation.U,Rotation.F,Rotation.W);
        if(!PhysicsComponents.Physics<LogicalScalar>.TryAdvanceRotation<ProfileScalarMath>(
            ref Pose,new(AngularVelocity.R,AngularVelocity.U,AngularVelocity.F),DeltaSeconds)){throw new OverflowException();}
        return new(Pose.R,Pose.U,Pose.F,Pose.W);
    }
    private void UpdateSleep(Body Body,ulong Tick){
        if(Body.RigidBody is not{AllowSleep:true}){Body.SleepTicks=0;return;}
        if(Body.Velocity.Linear.LengthSquared<=SleepLinearSquared&&Body.Velocity.Angular.LengthSquared<=SleepLinearSquared){
            if(Body.SleepTicks>=60){return;}
            if(++Body.SleepTicks==60){
                Body.IsSleeping=true;
                Body.Velocity=PhysicsVelocity.Zero;
                this.MutableEvents.Add(new PhysicsEvent(Tick,BuildPairId(Body.StableId,Body.StableId),PhysicsEventType.Sleep,Body.Entity,default,default,default));
            }
        }else{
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
    private static void Wake(Body Body,ulong Tick,List<PhysicsEvent>Events){
        if(!Body.IsSleeping){Body.SleepTicks=0;return;}
        Body.IsSleeping=false;
        Body.SleepTicks=0;
        Events.Add(new PhysicsEvent(Tick,BuildPairId(Body.StableId,Body.StableId),PhysicsEventType.Wake,Body.Entity,default,default,default));
    }
    private static bool IsDynamic(Body Body)=>Body.RigidBody is{MotionType:PhysicsMotionType.Dynamic}&&!Body.Faulted;
    /// <summary>接触した物体を動かすボディ。起きている動的ボディ、または目標値で駆動されるキネマティックボディ。</summary>
    private static bool IsAwakeDynamic(Body Body)=>IsDynamic(Body)&&!Body.IsSleeping||Body.RigidBody is{MotionType:PhysicsMotionType.Kinematic}&&!Body.Faulted;
    private PhysicsUpdateStatus ValidateAndCalculateBounds(
        in PhysicsBodyDescription Description,out PhysicsAabb Bounds,out PhysicsShapeAsset?Asset){
        Bounds=default;
        Asset=null;
        if(Description.StableId==0||Description.Collider.Layer.Value>=64){return PhysicsUpdateStatus.InvalidInput;}
        if(!Description.Rotation.TryNormalize(out _)){return PhysicsUpdateStatus.InvalidInput;}
        if(Description.Collider.Shape==ColliderShape.StaticTriangleMesh
            &&Description.RigidBody is not(null or{MotionType:PhysicsMotionType.Kinematic})){return PhysicsUpdateStatus.InvalidShape;}
        if(Description.RigidBody is{Mass:var Mass}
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
        }catch(OverflowException){return PhysicsUpdateStatus.NumericOverflow;}
    }
    private bool TryResolveAsset(in Collider Collider,out PhysicsShapeAsset?Asset){
        Asset=null;
        if(Collider.Shape is not(ColliderShape.ConvexAsset or ColliderShape.StaticTriangleMesh or ColliderShape.Compound)){return true;}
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
        foreach(KeyValuePair<(ulong First,ulong Second),CachedContact>Pair in this.ContactCache){
            if(Pair.Key.First!=StableId&&Pair.Key.Second!=StableId){continue;}
            this.ContactRemovalScratch.Add(Pair.Key);
            Body Other;
            if(Pair.Key.First==StableId){
                Other=Pair.Value.Second;
            }else{
                Other=Pair.Value.First;
            }
            if(Other.StableId!=StableId&&Other.IsSleeping){Other.WakeRequested=true;}
        }
        foreach((ulong First,ulong Second)Key in this.ContactRemovalScratch){this.ContactCache.Remove(Key);}
        this.ContactRemovalScratch.Clear();
    }
    private static bool CanCollide(Body First,Body Second)=>
        First.Collider.CollidesWith.Contains(Second.Collider.Layer)
        &&Second.Collider.CollidesWith.Contains(First.Collider.Layer)
        &&First.TerrainOwner?.Faulted!=true&&Second.TerrainOwner?.Faulted!=true
        &&!ReferenceEquals(First.TerrainOwner??First,Second.TerrainOwner??Second);
    private bool TryGetContact((ulong First,ulong Second)Key,out CachedContact Contact){
        int Minimum=0;
        int Maximum=this.ContactCache.Count-1;
        while(Minimum<=Maximum){
            int Index=Minimum+(Maximum-Minimum)/2;
            (ulong First,ulong Second)Candidate=this.ContactCache.Keys[Index];
            int Result=Candidate.First.CompareTo(Key.First);
            if(Result==0){Result=Candidate.Second.CompareTo(Key.Second);}
            if(Result==0){
                Contact=this.ContactCache.Values[Index];
                return true;
            }
            if(Result<0){Minimum=Index+1;}else{Maximum=Index-1;}
        }
        Contact=null!;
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
        Logical.Vector3 CandidateNormal;
        if(Direction>LogicalScalar.Zero){
            CandidateNormal=-Axis;
        }else{
            CandidateNormal=Axis;
        }
        if(First>Second){(First,Second)=(Second,First);}
        if(First>Near){Near=First;Normal=CandidateNormal;}
        if(Second<Far){Far=Second;}
        return Near<=Far&&Far>=LogicalScalar.Zero;
    }
    private static ulong BuildPairId(ulong First,ulong Second){
        if(First>Second){(First,Second)=(Second,First);}
        ulong Hash=14695981039346656037UL;
        Hash=(Hash^First)*1099511628211UL;
        return(Hash^Second)*1099511628211UL;
    }
    private static ulong SphereDemotionPhase(ulong First,ulong Second){
        // 連番の安定 ID でも判定を分散させるため、乗算ハッシュの上位4ビットを使う。
        return unchecked(BuildPairId(First,Second)*0x9E3779B97F4A7C15UL)>>60;
    }
    private static LogicalScalar Min(LogicalScalar Left,LogicalScalar Right){
        if(Left<Right){
            return Left;
        }else{
            return Right;
        }
    }
    private static LogicalScalar Abs(LogicalScalar Value){
        if(Value<0){
            return-Value;
        }else{
            return Value;
        }
    }
    private static LogicalScalar Max(LogicalScalar Left,LogicalScalar Right){
        if(Left>Right){
            return Left;
        }else{
            return Right;
        }
    }
    private static LogicalScalar Clamp(LogicalScalar Value,LogicalScalar Minimum,LogicalScalar Maximum){
        if(Value<Minimum){
            return Minimum;
        }else if(Value>Maximum){
            return Maximum;
        }else{
            return Value;
        }
    }
    private sealed class PhysicsRayHitComparer:IComparer<PhysicsRayHit>{
        internal static readonly PhysicsRayHitComparer Instance=new();
        public int Compare(PhysicsRayHit Left,PhysicsRayHit Right){
            int Result=Left.Distance.CompareTo(Right.Distance);
            if(Result!=0){
                return Result;
            }else{
                return Left.StableId.CompareTo(Right.StableId);
            }
        }
    }
}
