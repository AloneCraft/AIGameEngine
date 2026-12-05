using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Numerics.World;
using AIGameEngine.Numerics.World.Terrain;
namespace AIGameEngine.Runtime.Physics;
/// <summary>完了した局所ティックの地形反作用。力積は受信領域の軸で表す。</summary>
public readonly record struct TerrainReactionReport(ulong Tick,ReferenceFrameId ReceiverFrame,Entity Receiver,
    Logical.Vector3 LinearImpulse,Logical.Vector3 AngularImpulse);
/// <summary>局所地形の反作用を受ける剛体と、軌道上の天体および公開先の枠を対応づける。</summary>
public readonly record struct OrbitalTerrainBinding(ReferenceFrameId ReceiverFrame,Entity Receiver,OrbitalFrameBinding Orbit);
internal readonly record struct CrossFrameContactSolveExecution(ulong Tick,ContactSolveExecution Solve,int CoupledLocalConstraints);
/// <summary>M0096 G：物理演算を実行するホスト。物理システムとキャラクターシステムはこれをコンテキストとして受け取るため、Windows エンジンホストに依存しない。生成コードは、このインターフェースを実装するエンジンホストを渡す。</summary>
public interface IPhysicsHost{
    PhysicsDomainRegistry Physics{get;}
}
/// <summary>
/// 1つのホストが持つ物理領域。アクティブな参照座標枠ごとに、初回利用時に作成する。システムがステップする座標枠を持つ。<paramref name="IsActiveFrame"/> は、ホストの
/// フレームグラフが現在保持している座標枠を示す。
/// </summary>
public sealed partial class PhysicsDomainRegistry(Func<ReferenceFrameId,bool>IsActiveFrame):IDisposable{
    private readonly Func<ReferenceFrameId,bool>IsActiveFrame=IsActiveFrame??throw new ArgumentNullException(nameof(IsActiveFrame));
    private readonly Dictionary<ReferenceFrameId,PhysicsDomainRuntime>Domains=[];
    internal readonly record struct SubstepRange(int Minimum,int Maximum){
        internal bool IsAdaptive=>this.Minimum!=this.Maximum;
    }
    private readonly Dictionary<ReferenceFrameId,SubstepRange>FrameSubsteps=[];
    private readonly Dictionary<ReferenceFrameId,PhysicsDomainRuntime>SimulatedDomains=[];
    private readonly List<(PhysicsDomainRuntime Domain,SubstepRange Substeps)>DomainOrder=[];
    private PhysicsTerrainRegion[]FixedStepTerrain=[];
    private readonly Dictionary<(ReferenceFrameId Frame,Entity Cell),TerrainReactionRoute>TerrainReactionRoutes=[];
    private readonly List<TerrainReactionCapture>TerrainReactionCaptures=[];
    private readonly Dictionary<(ReferenceFrameId Frame,Entity Body),TerrainReactionImpulse>TerrainReactionTotals=[];
    private readonly List<TerrainReactionReport>LastTerrainReactionStorage=[];
    private Func<ReferenceFrameSnapshot>?CrossFrameContactSnapshot;
    internal const int MaximumCrossFrameImpactSamples=8;
    private List<CrossFrameSphereImpactSample>?CrossFrameImpactSamples;
    internal IReadOnlyList<CrossFrameSphereImpactSample>?RecordedCrossFrameSphereImpacts=>this.CrossFrameImpactSamples;
    internal void EnableCrossFrameImpactCapture()=>this.CrossFrameImpactSamples??=new(MaximumCrossFrameImpactSamples+1);
    private bool CaptureSpherePrecision;
    internal void EnableSpherePrecisionCapture(){
        if(this.CaptureSpherePrecision){return;}
        this.CaptureSpherePrecision=true;
        foreach(var Domain in this.Domains.Values){Domain.MutableWorld.EnableSpherePrecisionCapture();}
    }
    private readonly List<PhysicsCrossFrameContact>CrossFrameContactScratch=[];
    private readonly List<PhysicsContactCandidatePair>CrossFrameCandidateScratch=[];
    private readonly List<PhysicsCrossFrameContact>CrossFramePositionScratch=[];
    private readonly List<(PhysicsDomainRuntime First,PhysicsDomainRuntime Second,DeterministicPhysicsWorld.CrossFrameConstraint Constraint)>CrossFrameConstraints=[];
    private readonly List<(DeterministicPhysicsWorld World,DeterministicPhysicsWorld.LocalFrameContact Contact,bool Changed)>CoupledLocalContacts=[];
    private readonly List<(PhysicsDomainRuntime First,PhysicsDomainRuntime Second,PhysicsContactCandidatePair Pair)>CrossFramePositionPairs=[];
    private readonly List<int>CrossFrameParents=[];
    private readonly Dictionary<(ReferenceFrameId Frame,ulong StableId),int>CrossFrameBodyContacts=[];
    private readonly Dictionary<int,CrossFrameIsland>CrossFrameIslandByRoot=[];
    private readonly List<CrossFrameIsland>CrossFrameIslands=[];
    private int CrossFrameWorkers=1;
    /// <summary>領域内の接触拘束を解くワーカー上限。ブラウザーでは1。</summary>
    public int ContactWorkerLimit{get;private set;}=既定のワーカー上限();
    private static int 既定のワーカー上限(){
        if(OperatingSystem.IsBrowser()){
            return 1;
        }else{
            return Environment.ProcessorCount;
        }
    }
    internal CrossFrameContactSolveExecution?LastCrossFrameContactSolve{get;private set;}
    internal int LastCrossFrameIslandCount=>this.LastCrossFrameContactSolve?.Solve.IslandCount??0;
    private const int CrossFrameVelocityIterations=8;
    private sealed class CrossFrameIsland{
        internal readonly List<int>Constraints=[];
        internal readonly List<int>LocalContacts=[];
        internal ExceptionDispatchInfo?Failure;
    }
    private OrbitalFixedUpdate?OrbitalUpdate;
    internal OrbitalConservationSample?ReadOrbitalConservation(){
        if(this.OrbitalUpdate is{}Orbit){
            return Orbit.Timeline.ReadConservation(Orbit.Snapshot);
        }else{
            return null;
        }
    }
    private CheckpointBody[]PendingBodyContinuations=[];
    private CheckpointPair[]PendingContactContinuations=[];
    private Dictionary<ReferenceFrameId,List<PhysicsCommand>>?PendingCheckpointCommands;
    private Dictionary<ReferenceFrameId,FrameDynamics>?PendingCheckpointDynamics;
    private readonly record struct CheckpointBody(ReferenceFrameId Frame,PersistentEntityId Persistent,Entity Entity,
        PhysicsBodyContinuation State);
    private readonly record struct CheckpointPair(ReferenceFrameId Frame,DeterministicPhysicsWorld.CheckpointContact Contact);
    private readonly record struct TerrainReactionRoute(ReferenceFrameId ReceiverFrame,Entity Receiver,ReferenceFrameSnapshot Frames,
        ReferenceFrameId TerrainFrame,PhysicsBodyDescription Terrain,PhysicsTerrainRegion?Region);
    private readonly record struct TerrainReactionCapture(PhysicsDomainRuntime Source,Entity Cell,TerrainReactionRoute Route,
        LogicalQuaternion Rotation,Logical.Vector3 ReceiverStart);
    private bool Disposed;
    /// <summary>既定の物理照会と物理キャッシュが対象にする座標枠。この枠は常にシミュレーションする。</summary>
    public ReferenceFrameId Frame{get;private set;}=ReferenceFrameId.Root;
    internal PhysicsDomainRuntime Active=>this.Get(this.Frame);
    internal int Substeps{get;init;}=1;
    public IReadOnlyPhysicsWorld World(ReferenceFrameId Frame)=>this.Get(Frame).World;
    /// <summary>同じ参照座標系の距離ジョイントを設定する。固定ティックの間に呼ぶ。</summary>
    public void ConfigureDistanceJoints(ReferenceFrameId Frame,ReadOnlySpan<PhysicsDistanceJoint>Joints,int Iterations=8){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        this.Get(Frame).ConfigureDistanceJoints(Joints,Iterations);
    }
    public bool?GetLastDistanceJointSolve(ReferenceFrameId Frame)=>this.Get(Frame).MutableWorld.LastDistanceJointSolve;
    public int GetSceneDistanceJointFailureCount(ReferenceFrameId Frame)=>this.Get(Frame).SceneDistanceJointFailureCount;
    /// <summary>現在のコライダー境界から二領域の接触候補を取得する。結果は指定順の領域内安定 ID で整列する。</summary>
    public PhysicsQueryResult CollectDiscreteContactCandidates(ReferenceFrameSnapshot Frames,ReferenceFrameId FirstFrame,
        ReferenceFrameId SecondFrame,List<PhysicsContactCandidatePair>Results){
        ArgumentNullException.ThrowIfNull(Frames);
        ArgumentNullException.ThrowIfNull(Results);
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(FirstFrame==SecondFrame||!Frames.Contains(FirstFrame)||!Frames.Contains(SecondFrame)
            ||!this.IsActiveFrame(FirstFrame)||!this.IsActiveFrame(SecondFrame)){
            return new(PhysicsQueryStatus.InvalidInput,0);
        }
        if(!this.Domains.TryGetValue(FirstFrame,out var First)||!this.Domains.TryGetValue(SecondFrame,out var Second)){
            return new(PhysicsQueryStatus.Success,0);
        }
        var Start=Results.Count;
        First.MutableWorld.CollectContactCandidates(Second.MutableWorld,
            Bounds=>ProjectContactBounds(Bounds,Frames,FirstFrame,SecondFrame),Results);
        var Count=Results.Count-Start;
        Results.Sort(Start,Count,ContactCandidatePairOrder);
        return new(PhysicsQueryStatus.Success,Count);
    }
    private static readonly IComparer<PhysicsContactCandidatePair>ContactCandidatePairOrder=
        Comparer<PhysicsContactCandidatePair>.Create(static(A,B)=>{
            var First=A.First.StableId.CompareTo(B.First.StableId);
            if(First!=0){
                return First;
            }else{
                return A.Second.StableId.CompareTo(B.Second.StableId);
            }
        });
    /// <summary>指定した二領域の現在の形状から接触点を取得する。変換や狭域判定で失敗したときは結果を追加しない。</summary>
    public PhysicsQueryResult CollectDiscreteContactsAcrossFrames(ReferenceFrameSnapshot Frames,ReferenceFrameId FirstFrame,
        ReferenceFrameId SecondFrame,List<PhysicsCrossFrameContact>Results){
        ArgumentNullException.ThrowIfNull(Results);
        List<PhysicsContactCandidatePair>Candidates=[];
        var CandidatesResult=this.CollectDiscreteContactCandidates(Frames,FirstFrame,SecondFrame,Candidates);
        if(CandidatesResult.Status!=PhysicsQueryStatus.Success||Candidates.Count==0){return CandidatesResult;}
        var First=this.Domains[FirstFrame].MutableWorld;
        var Second=this.Domains[SecondFrame].MutableWorld;
        var Start=Results.Count;
        foreach(var Pair in Candidates){
            var Status=First.CollectContactsInFirstFrame(Second,Frames,FirstFrame,SecondFrame,Pair,Results,false);
            if(Status==PhysicsQueryStatus.Success){continue;}
            Results.RemoveRange(Start,Results.Count-Start);
            return new(Status,0);
        }
        return new(PhysicsQueryStatus.Success,Results.Count-Start);
    }
    /// <summary>固定した座標枠で、二つの球が指定変位で並進するときの最初の接近接触を調べる。各変位は球の所属領域の軸で指定する。</summary>
    public PhysicsQueryResult SweepSpherePairAcrossFrames(ReferenceFrameSnapshot Frames,
        ReferenceFrameId FirstFrame,Entity First,Logical.Vector3 FirstDisplacement,
        ReferenceFrameId SecondFrame,Entity Second,Logical.Vector3 SecondDisplacement,out PhysicsCrossFrameSphereImpact Impact){
        ArgumentNullException.ThrowIfNull(Frames);
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        Impact=default;
        if(FirstFrame==SecondFrame||!Frames.Contains(FirstFrame)||!Frames.Contains(SecondFrame)
            ||!this.IsActiveFrame(FirstFrame)||!this.IsActiveFrame(SecondFrame)
            ||!this.Domains.TryGetValue(FirstFrame,out var FirstDomain)||!this.Domains.TryGetValue(SecondFrame,out var SecondDomain)){
            return new(PhysicsQueryStatus.InvalidInput,0);
        }
        return FirstDomain.MutableWorld.SweepSpherePairInFirstFrame(SecondDomain.MutableWorld,Frames,
            FirstFrame,First,FirstDisplacement,SecondFrame,Second,SecondDisplacement,out Impact);
    }
    private static PhysicsAabb ProjectContactBounds(in PhysicsAabb Bounds,ReferenceFrameSnapshot Frames,ReferenceFrameId From,ReferenceFrameId To){
        var Full=new PhysicsAabb(new(LogicalScalar.MinValue,LogicalScalar.MinValue,LogicalScalar.MinValue),
            new(LogicalScalar.MaxValue,LogicalScalar.MaxValue,LogicalScalar.MaxValue));
#if CGE_NUMERIC_FLOAT || CGE_NUMERIC_DOUBLE
        return Full;
#else
        var Min=Full.Max;
        var Max=Full.Min;
        for(var Corner=0;Corner<8;Corner++){
            LogicalScalar 選んだ値;
            if((Corner&1)==0){
                選んだ値=Bounds.Min.R;
            }else{
                選んだ値=Bounds.Max.R;
            }
            LogicalScalar 選んだ値2;
            if((Corner&2)==0){
                選んだ値2=Bounds.Min.U;
            }else{
                選んだ値2=Bounds.Max.U;
            }
            LogicalScalar 選んだ値3;
            if((Corner&4)==0){
                選んだ値3=Bounds.Min.F;
            }else{
                選んだ値3=Bounds.Max.F;
            }
            var Point=new Logical.Vector3(選んだ値,
                選んだ値2,選んだ値3);
            // A branch that cannot be expressed in this frame may still contain overlapping children.
            if(!Frames.TryTransformRigidPoint(Point,From,To,out var Projected,out _)){return Full;}
            Min=new(Lower(Min.R,Projected.R),Lower(Min.U,Projected.U),Lower(Min.F,Projected.F));
            Max=new(Upper(Max.R,Projected.R),Upper(Max.U,Projected.U),Upper(Max.F,Projected.F));
        }
        // Even at Q32.32, this covers over 65,000 quanta across the bounded frame path.
        return new PhysicsAabb(Min,Max).ExpandClamped(LogicalScalar.FromRatio(1,65_536));
        static LogicalScalar Lower(LogicalScalar A,LogicalScalar B){
            if(A<B){
                return A;
            }else{
                return B;
            }
        }
        static LogicalScalar Upper(LogicalScalar A,LogicalScalar B){
            if(A>B){
                return A;
            }else{
                return B;
            }
        }
#endif
    }
    /// <summary>指定した領域のコライダーを調べ、位置と法線をレイの座標枠の軸で返す。</summary>
    public PhysicsQueryResult RaycastInFrame(ReferenceFrameSnapshot Frames,ReferenceFrameId RayFrame,ReferenceFrameId TargetFrame,
        in PhysicsRay Ray,PhysicsLayerMask Layers,List<PhysicsRayHit>Results){
        ArgumentNullException.ThrowIfNull(Frames);
        ArgumentNullException.ThrowIfNull(Results);
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(!this.IsActiveFrame(TargetFrame)){
            return new(PhysicsQueryStatus.InvalidInput,0);
        }
        return Ray.RaycastInFrame(Frames,RayFrame,TargetFrame,this.Domains.GetValueOrDefault(TargetFrame)?.World,Layers,Results);
    }
    /// <summary>複数の領域を照会し、レイの枠で表したヒットを距離順で追加する。失敗時に結果は追加しない。</summary>
    public PhysicsQueryResult RaycastAcrossFrames(ReferenceFrameSnapshot Frames,ReferenceFrameId RayFrame,
        ReadOnlySpan<ReferenceFrameId>TargetFrames,in PhysicsRay Ray,PhysicsLayerMask Layers,List<FramedPhysicsRayHit>Results){
        ArgumentNullException.ThrowIfNull(Frames);
        ArgumentNullException.ThrowIfNull(Results);
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        List<PhysicsRayHit>DomainHits=[];
        if(TargetFrames.IsEmpty){return Ray.RaycastInFrame(Frames,RayFrame,RayFrame,null,Layers,DomainHits);}
        var Start=Results.Count;
        HashSet<ReferenceFrameId>Visited=[];
        foreach(var TargetFrame in TargetFrames){
            if(!Visited.Add(TargetFrame)){continue;}
            DomainHits.Clear();
            var Result=this.RaycastInFrame(Frames,RayFrame,TargetFrame,Ray,Layers,DomainHits);
            if(Result.Status!=PhysicsQueryStatus.Success){
                Results.RemoveRange(Start,Results.Count-Start);
                return Result;
            }
            foreach(var Hit in DomainHits){Results.Add(new(TargetFrame,Hit));}
        }
        var Added=Results.Count-Start;
        Results.Sort(Start,Added,FramedRayHitOrder);
        return new(PhysicsQueryStatus.Success,Added);
    }
    private static readonly IComparer<FramedPhysicsRayHit>FramedRayHitOrder=Comparer<FramedPhysicsRayHit>.Create(static(A,B)=>{
        var Distance=A.Hit.Distance.CompareTo(B.Hit.Distance);
        if(Distance!=0){return Distance;}
        var Frame=A.ColliderFrame.Value.CompareTo(B.ColliderFrame.Value);
        if(Frame!=0){
            return Frame;
        }else{
            return A.Hit.StableId.CompareTo(B.Hit.StableId);
        }
    });
    /// <summary>指定した座標枠の物理コマンド。</summary>
    public PhysicsCommands Commands(ReferenceFrameId Frame)=>this.Get(Frame).Commands;
    /// <summary>直前に適用した反作用。参照範囲は次の Step 呼び出しまで有効。</summary>
    public ReadOnlySpan<TerrainReactionReport>LastTerrainReactions=>CollectionsMarshal.AsSpan(this.LastTerrainReactionStorage);
    /// <summary>通常の固定更新に軌道を接続する。登録された枠の並進と、グラフのティック末尾のコミットを物理が担当する。</summary>
    public void ConfigureOrbitalTimeline(ReferenceFrameGraph Graph,OrbitalTimeline Timeline,ReadOnlySpan<OrbitalTerrainBinding>Bindings){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        ArgumentNullException.ThrowIfNull(Graph);
        ArgumentNullException.ThrowIfNull(Timeline);
        if(this.OrbitalUpdate!=null){throw new InvalidOperationException("An orbital timeline is already configured for this registry.");}
        this.OrbitalUpdate=new(Graph,Timeline,Bindings);
    }
    private sealed class OrbitalFixedUpdate{
        internal ReferenceFrameGraph Graph{get;}
        internal OrbitalTimeline Timeline{get;}
        internal OrbitalTerrainBinding[]Bindings{get;}
        private readonly OrbitalFrameBinding[]Frames;
        private readonly OrbitalFrameSample[]Samples;
        private readonly Logical.Vector3[]BeforeImpulse;
        private readonly Dictionary<ReferenceFrameId,int>FrameIndices=[];
        private readonly Dictionary<(ReferenceFrameId Frame,Entity Body),int>Bodies=[];
        private readonly List<OrbitalPhysicalImpulse>Impulses=[];
        private readonly List<(PhysicsDomainRuntime Domain,int Orbit)>AffectedDomains=[];
        private readonly List<(DeterministicPhysicsWorld World,Logical.Vector3 Jump)>Rebases=[];
        private ulong LastStartedTick;
        internal OrbitalFixedUpdate(ReferenceFrameGraph Graph,OrbitalTimeline Timeline,ReadOnlySpan<OrbitalTerrainBinding>Bindings){
            if(Bindings.IsEmpty){throw new ArgumentException("At least one orbital terrain binding is required.",nameof(Bindings));}
            if(Graph.Current.Tick<Timeline.StartTick||Graph.Current.Tick>Timeline.EndTick){
                throw new ArgumentException("The initial frame tick must be retained by the orbital timeline.",nameof(Graph));
            }
            this.Graph=Graph;
            this.Timeline=Timeline;
            this.Bindings=Bindings.ToArray();
            this.Frames=new OrbitalFrameBinding[Bindings.Length];
            this.Samples=new OrbitalFrameSample[Bindings.Length];
            this.BeforeImpulse=new Logical.Vector3[Bindings.Length];
            var Indices=new HashSet<int>();
            for(int I=0;I<Bindings.Length;I++){
                ref readonly var Binding=ref Bindings[I];
                var Orbit=Binding.Orbit;
                if((uint)Orbit.BodyIndex>=(uint)Timeline.BodyCount||!Indices.Add(Orbit.BodyIndex)||!this.FrameIndices.TryAdd(Orbit.Frame,I)
                    ||!Graph.Current.TryGetParent(Orbit.Frame,out var Parent)||Parent!=Graph.Current.Root
                    ||!Graph.Current.Contains(Binding.ReceiverFrame)
                    ||!this.Bodies.TryAdd((Binding.ReceiverFrame,Binding.Receiver),Orbit.BodyIndex)){
                    throw new ArgumentException("Each orbital receiver must map to a distinct body and frame under the inertial root.",nameof(Bindings));
                }
                this.Frames[I]=Orbit;
            }
        }
        internal ReferenceFrameSnapshot Snapshot=>this.Graph.Current;
        internal bool Receives(ReferenceFrameId Frame,Entity Body)=>this.Bodies.ContainsKey((Frame,Body));
        internal void Begin(ulong Tick,int TickRate){
            if(Tick==0||Tick<=this.LastStartedTick||this.Graph.Current.Tick!=Tick-1||TickRate!=this.Timeline.LocalTicksPerSecond){
                throw new InvalidOperationException("Orbital physics requires sequential ticks at the timeline's local tick rate.");
            }
            foreach(var Binding in this.Frames){
                if(!this.Graph.Current.TryGetParent(Binding.Frame,out var Parent)||Parent!=this.Graph.Current.Root){
                    throw new InvalidOperationException("An orbital frame no longer has its configured inertial parent.");
                }
            }
            RequireSuccess(this.Timeline.AdvanceWindow(Tick));
            this.Impulses.Clear();
            this.AffectedDomains.Clear();
            this.Rebases.Clear();
            this.LastStartedTick=Tick;
        }
        internal void ConfigureDomain(PhysicsDomainRuntime Domain){
            var Snapshot=this.Graph.Current;
            var Frame=Domain.Frame;
            while(Frame!=Snapshot.Root){
                if(this.FrameIndices.TryGetValue(Frame,out int Index)){
                    if(!IsLive(Domain)||!Snapshot.TryGetFrameDynamics(Domain.Frame,out var Dynamics)){
                        throw new InvalidOperationException("The orbital frame domain requires live physics and a rigid reference frame.");
                    }
                    Domain.MutableWorld.ConfigureFrameDynamics(Dynamics);
                    this.AffectedDomains.Add((Domain,Index));
                    return;
                }
                if(!Snapshot.TryGetParent(Frame,out Frame)){return;}
            }
        }
        internal void Capture(ReferenceFrameId Frame,Entity Body,LogicalScalar Mass,Logical.Vector3 Impulse){
            if(Impulse==default||!this.Bodies.TryGetValue((Frame,Body),out int Index)){return;}
            var Current=this.Graph.Current;
            if(Frame!=Current.Root){
                if(!Current.TryGetRigidRotation(Frame,Current.Root,out var Rotation)
                    ||!Rotation.TryRotate(Impulse,out Impulse)){
                    throw new InvalidOperationException("The orbital impulse cannot be expressed in the inertial root.");
                }
            }
            this.Impulses.Add(new(Index,Mass,Impulse));
        }
        internal void Publish(ulong Tick){
            this.Impulses.Sort(static(Left,Right)=>Left.BodyIndex.CompareTo(Right.BodyIndex));
            bool Rebase=this.Impulses.Count!=0&&this.AffectedDomains.Count!=0;
            if(Rebase){
                for(int I=0;I<this.Frames.Length;I++){
                    RequireSuccess(this.Timeline.Sample(Tick,this.Frames[I].BodyIndex,out var Before));
                    this.BeforeImpulse[I]=Before.Velocity;
                }
            }
            RequireSuccess(this.Timeline.ApplyPhysicalImpulses(Tick,CollectionsMarshal.AsSpan(this.Impulses)));
            RequireSuccess(this.Timeline.Enqueue(this.Graph,this.Graph.Current.Root,Tick,this.Frames,this.Samples));
            if(!this.Graph.TryCommit(Tick,out _,out var Error)){
                throw new InvalidOperationException($"Orbital frame commit failed: {Error.Message}");
            }
            if(Rebase){this.ApplyFrameVelocityJumps(Tick);}
        }
        private void ApplyFrameVelocityJumps(ulong Tick){
            var Snapshot=this.Graph.Current;
            foreach(var(Domain,Orbit)in this.AffectedDomains){
                // The frame commit can remove a domain that participated in this tick.
                if(!Snapshot.Contains(Domain.Frame)){continue;}
                var Jump=this.Samples[Orbit].Velocity-this.BeforeImpulse[Orbit];
                if(Jump==default){continue;}
                if(!Snapshot.TryGetRigidRotation(Domain.Frame,Snapshot.Root,out var ToRoot)
                    ||!ToRoot.Conjugate().TryRotate(Jump,out var LocalJump)
                    ||!Domain.MutableWorld.CanRebaseLinearVelocity(LocalJump)){
                    throw new InvalidOperationException("The orbital velocity jump cannot be represented in a live physics domain.");
                }
                this.Rebases.Add((Domain.MutableWorld,LocalJump));
            }
            foreach(var(World,Jump)in this.Rebases){World.RebaseLinearVelocity(Tick,Jump);}
        }
        private static void RequireSuccess(OrbitalStepStatus Status){
            if(Status!=OrbitalStepStatus.Success){throw new InvalidOperationException($"Orbital fixed update failed: {Status}.");}
        }
    }
    /// <summary>指定領域に地形の形状を登録し、後から同期するためのボディ記述を作成する。</summary>
    public PhysicsBodyDescription CreateTerrainCell(ReferenceFrameId DomainFrame,Entity Entity,string AssetId,TerrainCellMesh Cell)=>
        PhysicsBodyDescription.CreateStaticTerrainCell(Entity,AssetId,Cell,this.Get(DomainFrame).MutableWorld.Shapes);
    /// <summary>ゲームが寿命を管理する地形セルを同期する。反作用を受ける Entity は同じ領域で同期済みの動的剛体。</summary>
    public PhysicsUpdateStatus SynchronizeTerrainCell(ReferenceFrameId DomainFrame,in PhysicsBodyDescription Terrain,
        ReferenceFrameSnapshot Frames,ReferenceFrameId TerrainFrame,Entity?ReactionBody=null){
        var Status=this.Get(DomainFrame).SynchronizeTerrainCell(Terrain,Frames,TerrainFrame,ReactionBody);
        if(Status==PhysicsUpdateStatus.Success){this.TerrainReactionRoutes.Remove((DomainFrame,Terrain.Entity));}
        return Status;
    }
    /// <summary>外部の参照系の運動を、次の固定ティックだけ無限質量の地形セルに適用する。</summary>
    public PhysicsUpdateStatus SynchronizeMovingTerrainCell(ReferenceFrameId DomainFrame,in PhysicsBodyDescription Terrain,
        ReferenceFrameSnapshot Frames,ReferenceFrameId TerrainFrame){
        var Status=this.Get(DomainFrame).SynchronizeTerrainCell(Terrain,Frames,TerrainFrame,null,AdvanceWithFrame:true);
        if(Status==PhysicsUpdateStatus.Success){this.TerrainReactionRoutes.Remove((DomainFrame,Terrain.Entity));}
        return Status;
    }
    /// <summary>外部駆動のセルの接触力積を、固定ティック終了時に別の領域の動的剛体へ集約する。</summary>
    public PhysicsUpdateStatus SynchronizeMovingTerrainCell(ReferenceFrameId DomainFrame,in PhysicsBodyDescription Terrain,
        ReferenceFrameSnapshot Frames,ReferenceFrameId TerrainFrame,ReferenceFrameId ReceiverFrame,Entity Receiver)=>
        this.SynchronizeMovingTerrainCell(DomainFrame,Terrain,Frames,TerrainFrame,ReceiverFrame,Receiver,null);
    internal PhysicsUpdateStatus SynchronizeMovingTerrainCell(ReferenceFrameId DomainFrame,in PhysicsBodyDescription Terrain,
        ReferenceFrameSnapshot Frames,ReferenceFrameId TerrainFrame,ReferenceFrameId ReceiverFrame,Entity Receiver,PhysicsTerrainRegion?Region){
        if(Terrain.Collider.IsTrigger||!this.CanRouteTerrainReaction(Frames,DomainFrame,ReceiverFrame,Receiver)){
            return PhysicsUpdateStatus.InvalidInput;
        }
        var Status=this.SynchronizeMovingTerrainCell(DomainFrame,Terrain,Frames,TerrainFrame);
        if(Status==PhysicsUpdateStatus.Success){
            this.TerrainReactionRoutes[(DomainFrame,Terrain.Entity)]=new(ReceiverFrame,Receiver,Frames,TerrainFrame,Terrain,Region);
        }
        return Status;
    }
    internal bool CanRouteTerrainReaction(ReferenceFrameSnapshot Frames,ReferenceFrameId DomainFrame,ReferenceFrameId ReceiverFrame,Entity Receiver)=>
        DomainFrame!=ReceiverFrame&&this.IsActiveFrame(ReceiverFrame)
        &&this.Get(ReceiverFrame).MutableWorld.TryGetReactionReceiver(Receiver,out var State)
        &&Frames.TryTransformRigidPoint(State.Position,ReceiverFrame,DomainFrame,out _,out _);
    /// <summary>ゲームが登録したセルを領域から取り除く。</summary>
    public bool RemoveTerrainCell(ReferenceFrameId DomainFrame,Entity Entity){
        if(!this.Get(DomainFrame).RemoveTerrainCell(Entity)){return false;}
        this.TerrainReactionRoutes.Remove((DomainFrame,Entity));
        return true;
    }
    /// <summary>ルートを慣性系として固定ステップに使う領域の運動を設定する。null で解除する。</summary>
    public bool TryConfigureFrameDynamics(ReferenceFrameId Frame,ReferenceFrameSnapshot?Frames){
        var Domain=this.Get(Frame);
        if(Frames==null){
            Domain.MutableWorld.ConfigureFrameDynamics(null);
            return true;
        }
        if(!Frames.TryGetFrameDynamics(Frame,out var Dynamics)){return false;}
        Domain.MutableWorld.ConfigureFrameDynamics(Dynamics);
        return true;
    }
    /// <summary>指定した座標枠を次の固定ティックから独立して進める。</summary>
    public void ConfigureFrameSubsteps(ReferenceFrameId Frame,int Substeps){
        DeterministicPhysicsWorld.ValidateSubsteps(Substeps);
        this.SetFrameSubsteps(Frame,new(Substeps,Substeps));
    }
    /// <summary>指定した座標枠のサブステップ数を、固定ティックごとに指定範囲内で選ぶ。</summary>
    public void ConfigureFrameAdaptiveSubsteps(ReferenceFrameId Frame,int MinimumSubsteps,int MaximumSubsteps){
        DeterministicPhysicsWorld.ValidateSubsteps(MinimumSubsteps);
        DeterministicPhysicsWorld.ValidateSubsteps(MaximumSubsteps);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaximumSubsteps,MinimumSubsteps);
        this.SetFrameSubsteps(Frame,new(MinimumSubsteps,MaximumSubsteps));
    }
    private void SetFrameSubsteps(ReferenceFrameId Frame,SubstepRange Substeps){
        var Domain=this.Get(Frame);
        if(this.GetSubstepRange(Frame)!=Substeps
            &&Domain.CacheState is not(PhysicsCachePlaybackState.Stopped or PhysicsCachePlaybackState.HandedOffToRealtime)){
            throw new InvalidOperationException("The substep count cannot change during physics cache playback.");
        }
        this.FrameSubsteps[Frame]=Substeps;
    }
    internal SubstepRange GetSubstepRange(ReferenceFrameId Frame){
        if(this.FrameSubsteps.TryGetValue(Frame,out var Range)){
            return Range;
        }else{
            return new(this.Substeps,this.Substeps);
        }
    }
    internal int GetSubsteps(ReferenceFrameId Frame)=>this.GetSubstepRange(Frame).Minimum;
    /// <summary>ライブ領域間で動的剛体の接触を解く。領域間の球 CCD ではサブステップ中、離散接触では固定ティック末尾の姿勢を参照する。</summary>
    public void ConfigureCrossFrameContacts(Func<ReferenceFrameSnapshot>?Snapshot)=>
        this.ConfigureCrossFrameContacts(Snapshot,this.ContactWorkerLimit);
    /// <summary>領域内と領域間の独立した接触拘束に同じワーカー上限を指定する。固定ティックの間に呼ぶ。</summary>
    public void ConfigureContactWorkers(int MaximumWorkers){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaximumWorkers);
        if(OperatingSystem.IsBrowser()){
            this.ContactWorkerLimit=1;
        }else{
            this.ContactWorkerLimit=MaximumWorkers;
        }
        this.CrossFrameWorkers=this.ContactWorkerLimit;
        foreach(var Domain in this.Domains.Values){Domain.MutableWorld.ConfigureContactWorkers(this.ContactWorkerLimit);}
    }
    /// <summary>領域間の独立した接触 Island を処理する最大ワーカー数も指定する。</summary>
    public void ConfigureCrossFrameContacts(Func<ReferenceFrameSnapshot>?Snapshot,int MaximumWorkers){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaximumWorkers);
        this.CrossFrameContactSnapshot=Snapshot;
        if(OperatingSystem.IsBrowser()){
            this.CrossFrameWorkers=1;
        }else{
            this.CrossFrameWorkers=MaximumWorkers;
        }
    }
    internal void BeginSynchronization(){
        var Selected=this.Active;
        this.SimulatedDomains.Clear();
        this.DomainOrder.Clear();
        this.SimulatedDomains.Add(Selected.Frame,Selected);
        this.DomainOrder.Add((Selected,this.GetSubstepRange(Selected.Frame)));
        foreach(var Entry in this.FrameSubsteps){
            if(Entry.Key==Selected.Frame||!this.IsActiveFrame(Entry.Key)){continue;}
            var Domain=this.Get(Entry.Key);
            this.SimulatedDomains.Add(Entry.Key,Domain);
            this.DomainOrder.Add((Domain,Entry.Value));
        }
        if(this.DomainOrder.Count>1){
            this.DomainOrder.Sort(static(Left,Right)=>Left.Domain.Frame.Value.CompareTo(Right.Domain.Frame.Value));
        }
        foreach(var Entry in this.DomainOrder){Entry.Domain.BeginSynchronization();}
    }
    internal bool TryGetSimulatedDomain(ReferenceFrameId Frame,out PhysicsDomainRuntime Domain)=>
        this.SimulatedDomains.TryGetValue(Frame,out Domain!);
    internal void RegisterFixedStepTerrain(PhysicsTerrainRegion Region){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(!this.FixedStepTerrain.Contains(Region)){this.FixedStepTerrain=[..this.FixedStepTerrain,Region];}
    }
    internal void UnregisterFixedStepTerrain(PhysicsTerrainRegion Region){
        if(this.FixedStepTerrain.Contains(Region)){
            this.FixedStepTerrain=this.FixedStepTerrain.Where(Existing=>!ReferenceEquals(Existing,Region)).ToArray();
        }
    }
    internal void Step(ulong Tick,int TickRate,bool Simulate){
        OrbitalFixedUpdate?Orbital;
        if(Simulate){
            Orbital=this.OrbitalUpdate;
        }else{
            Orbital=null;
        }
        Func<ReferenceFrameSnapshot>?CrossFrameSnapshot;
        if(Simulate&&this.DomainOrder.Count>1){
            CrossFrameSnapshot=this.CrossFrameContactSnapshot;
        }else{
            CrossFrameSnapshot=null;
        }
        bool RestoringPhysics=Simulate&&(this.PendingBodyContinuations.Length!=0||this.PendingContactContinuations.Length!=0);
        foreach(var Entry in this.DomainOrder){Entry.Domain.EndSynchronization();}
        if(RestoringPhysics){this.ValidateCheckpointPhysicsContinuation();}
        Orbital?.Begin(Tick,TickRate);
        this.LastTerrainReactionStorage.Clear();
        this.LastCrossFrameContactSolve=null;
        PhysicsDebugHub.EnsureStarted();
        try{
            if(RestoringPhysics){this.ApplyCheckpointPhysicsContinuation();}
            if(Orbital!=null){
                foreach(var(Domain,_)in this.DomainOrder){Orbital.ConfigureDomain(Domain);}
            }
            if(Simulate&&this.FixedStepTerrain.Length>0){
                var Duration=DeterministicPhysicsWorld.StepDuration(TickRate);
                foreach(var Region in this.FixedStepTerrain){
                    if(this.SimulatedDomains.TryGetValue(Region.Frame,out var Domain)&&IsLive(Domain)){
                        Region.SynchronizeFixedStep(Tick,Duration);
                    }
                }
            }
            if(Simulate&&this.TerrainReactionRoutes.Count>0){this.BeginTerrainReactionCapture();}
            bool Coupled=CrossFrameSnapshot!=null&&this.TryStepCoupledSphereSweeps(CrossFrameSnapshot,Tick,TickRate);
            foreach(var(Domain,Substeps)in this.DomainOrder){
                // 連成でライブ領域を進めたときも、キャッシュのフレームをこのティックに適用する。
                if(!Simulate||Domain.OwnsPlaybackTick(Tick)||Coupled){continue;}
                if(Substeps.IsAdaptive){
                    Domain.MutableWorld.StepAdaptive(Tick,TickRate,Substeps.Minimum,Substeps.Maximum,CrossFrameSnapshot!=null);
                }else{Domain.MutableWorld.Step(Tick,TickRate,Substeps.Minimum,CrossFrameSnapshot!=null);}
            }
            if(CrossFrameSnapshot!=null){
                this.SolveCrossFrameContacts(CrossFrameSnapshot(),Tick);
            }
            if(this.TerrainReactionCaptures.Count>0){this.ApplyTerrainReactions(Tick);}
            Orbital?.Publish(Tick);
        }finally{
            if(CrossFrameSnapshot!=null){
                foreach(var(Domain,_)in this.DomainOrder){Domain.MutableWorld.FinishCoupledContactEvents();}
            }
            foreach(var Capture in this.TerrainReactionCaptures){Capture.Source.MutableWorld.EndTerrainReactionCapture(Capture.Cell);}
            this.TerrainReactionCaptures.Clear();
            this.TerrainReactionTotals.Clear();
        }
        foreach(var(Domain,_)in this.DomainOrder){
            PhysicsDebugHub.PublishIfRequested(Domain.DebugId,Domain.MutableWorld,Tick);
        }
    }
    private sealed class CoupledSweepDomain(PhysicsDomainRuntime Domain,CompletedPhysicsStep Step){
        internal readonly ReferenceFrameId Frame=Domain.Frame;
        internal readonly DeterministicPhysicsWorld World=Domain.MutableWorld;
        internal readonly CompletedPhysicsStep Step=Step;
        internal readonly bool HasTerrain=Domain.MutableWorld.HasCrossFrameTerrain;
        internal DeterministicPhysicsWorld.SphereSweepWindow Window;
        internal int Substep;
        internal bool LocalCcd;
        internal bool IsLast=>this.Substep==this.Step.Substeps-1;
    }
    private bool TryStepCoupledSphereSweeps(Func<ReferenceFrameSnapshot>ReadFrames,ulong Tick,int TickRate){
        var HasContinuousSphere=false;
        int LiveCount=0;
        foreach(var(Domain,_)in this.DomainOrder){
            if(!IsLive(Domain)){continue;}
            LiveCount++;
            HasContinuousSphere|=Domain.MutableWorld.HasCrossFrameSphereCcd;
        }
        if(!HasContinuousSphere||LiveCount<2){return false;}
        // キャッシュ再生は領域内の状態の再現を担当し、ライブの掃引へは参加しない。
        List<(PhysicsDomainRuntime Domain,SubstepRange Substeps)>LiveDomains;
        if(LiveCount==this.DomainOrder.Count){
            LiveDomains=this.DomainOrder;
        }else{
            LiveDomains=this.DomainOrder.Where(static Entry=>IsLive(Entry.Domain)).ToList();
        }
        // 固定ティック末尾の姿勢・速度と一定加速度から、各サブステップの相対並進を求める。
        var Frames=ReadFrames();
        var TickSeconds=DeterministicPhysicsWorld.StepDuration(TickRate);
        Dictionary<ReferenceFrameId,DeterministicPhysicsWorld.CrossFrameRootMotion?>FrameMotions=[];
        List<(int First,int Second,Func<PhysicsAabb,PhysicsAabb>Project,Func<PhysicsAabb,PhysicsAabb>ReverseProject,
            DeterministicPhysicsWorld.CrossFrameLinearMotion SecondInFirst,DeterministicPhysicsWorld.CrossFrameLinearMotion FirstInSecond)>Pairs=[];
        List<(int First,int Second,DeterministicPhysicsWorld.RotatingSphereFrames Motion,
            Func<PhysicsAabb,PhysicsAabb>ProjectFirst,Func<PhysicsAabb,PhysicsAabb>ProjectSecond)>RotatingPairs=[];
        for(var Index=0;Index<LiveDomains.Count-1;Index++){
            var First=LiveDomains[Index].Domain.Frame;
            for(var Other=Index+1;Other<LiveDomains.Count;Other++){
                var Second=LiveDomains[Other].Domain.Frame;
                if(DeterministicPhysicsWorld.CrossFrameLinearMotion.TryBetween(Frames,Second,First,out var SecondInFirst,out var Orientation)
                    &&Orientation.Conjugate().TryRotate(SecondInFirst.EndVelocity,out var SecondVelocityInSecond)
                    &&Orientation.Conjugate().TryRotate(SecondInFirst.Acceleration,out var AccelerationInSecond)){
                    Pairs.Add((Index,Other,Bounds=>ProjectContactBounds(Bounds,Frames,First,Second),
                        Bounds=>ProjectContactBounds(Bounds,Frames,Second,First),
                        SecondInFirst,new(-SecondVelocityInSecond,-AccelerationInSecond)));
                }else if(GetMotion(First)is{}FirstMotion&&GetMotion(Second)is{}SecondMotion
                    &&(FirstMotion.HasRotation||SecondMotion.HasRotation)){
                    RotatingPairs.Add((Index,Other,new(FirstMotion,SecondMotion),
                        Bounds=>ProjectContactBounds(Bounds,Frames,First,Frames.Root),
                        Bounds=>ProjectContactBounds(Bounds,Frames,Second,Frames.Root)));
                }
            }
        }
        if(Pairs.Count==0&&RotatingPairs.Count==0){return false;}
        List<CoupledSweepDomain>Domains=new(LiveDomains.Count);
        Dictionary<(ReferenceFrameId First,ReferenceFrameId Second,ulong FirstId,ulong SecondId),LogicalScalar>Solved=[];
        try{
            foreach(var(Domain,Range)in LiveDomains){
                var World=Domain.MutableWorld;
                var Count=World.GetStepSubstepCount(Tick,TickRate,Range.Minimum,Range.Maximum);
                Domains.Add(new(Domain,World.BeginStep(Tick,TickRate,Count)));
            }
            var Step=Domains[0].Step;
            var TickEnd=Step.SubstepSeconds*(Step.Substeps-1)+Step.LastSubstepSeconds;
            var Time=LogicalScalar.Zero;
            while(Time<TickEnd){
                // 現在の軌道が保証される最初の境界で区切り、終了した領域だけを積分し直す。
                var Boundary=TickEnd;
                foreach(var Domain in Domains){
                    if(Domain.Window.End==Time){
                        if(Domain.Substep>0){ReopenImpacts(Domain.Frame,Time);}
                        LogicalScalar Seconds;
                        if(Domain.IsLast){
                            Seconds=Domain.Step.LastSubstepSeconds;
                        }else{
                            Seconds=Domain.Step.SubstepSeconds;
                        }
                        Domain.Window=new(Time,Seconds);
                        Domain.LocalCcd=Domain.World.AdvanceSubstepMotion(Tick,Seconds,Domain.Substep==0,Domain.IsLast,TrackCrossFrameSpheres:true);
                        if(Domain.LocalCcd){Domain.World.BeginSphereSweeps();}
                        Domain.World.IndexCrossFrameSweeps();
                    }
                    if(Domain.Window.End<Boundary){Boundary=Domain.Window.End;}
                }
                ResolveSweeps(Time,Boundary,TickEnd);
                foreach(var Domain in Domains){
                    if(Domain.Window.End!=Boundary){continue;}
                    Domain.World.EndSphereSweeps();
                    Domain.World.FinishSubstep(Tick,Domain.Window.Seconds,Domain.IsLast,DeferContactEvents:Domain.IsLast);
                    Domain.Substep++;
                }
                Time=Boundary;
            }
            foreach(var Domain in Domains){Domain.World.CompleteStep(Domain.Step,DeferFinalContactEvents:true);}
        }finally{
            foreach(var Domain in Domains){
                Domain.World.EndSphereSweeps();
                Domain.World.EndStepCommands();
            }
        }
        return true;
        DeterministicPhysicsWorld.CrossFrameRootMotion?GetMotion(ReferenceFrameId Frame){
            if(FrameMotions.TryGetValue(Frame,out var Cached)){return Cached;}
            DeterministicPhysicsWorld.CrossFrameRootMotion?Motion;
            if(DeterministicPhysicsWorld.CrossFrameRootMotion.TryCreate(Frames,Frame,TickSeconds,out var Created)){
                Motion=Created;
            }else{
                Motion=null;
            }
            FrameMotions.Add(Frame,Motion);
            return Motion;
        }
        void ResolveSweeps(LogicalScalar Start,LogicalScalar Boundary,LogicalScalar TickEnd){
            while(Start<=Boundary){
                var Earliest=Boundary;
                var First=-1;
                var Second=-1;
                DeterministicPhysicsWorld.SphereImpact Local=default;
                DeterministicPhysicsWorld.CrossFrameSphereHit Cross=default;
                for(var Index=0;Index<Domains.Count;Index++){
                    var Domain=Domains[Index];
                    var Window=Domain.Window;
                    if(!Domain.LocalCcd||!Domain.World.TryFindSphereImpact(Window.FractionAt(Start),Window.Seconds,out var Candidate)){continue;}
                    var Time=Window.TimeAt(Candidate.Time);
                    if(Time<Start){Time=Start;}
                    if(Time>Earliest||First>=0&&Time==Earliest){continue;}
                    Earliest=Time;
                    First=Index;
                    Local=Candidate;
                }
                foreach(var(A,B,Project,ReverseProject,SecondInFirst,FirstInSecond)in Pairs){
                    // 同時刻では先に領域内の衝突を解き、次の検索で領域間の候補を判定し直す。
                    var Left=Domains[A];
                    var Right=Domains[B];
                    var Interval=new DeterministicPhysicsWorld.CrossFrameSweepInterval(
                        Left.Window,Right.Window,TickEnd,Start,Boundary,SecondInFirst,FirstInSecond);
                    if(Left.World.TryFindCrossFrameSphereImpact(Right.World,Frames,Left.Frame,Right.Frame,Project,
                        Interval,Solved,out var Candidate)){ConsiderCross(A,B,Candidate);}
                    if(Right.HasTerrain&&Left.World.TryFindCrossFrameTerrainImpact(Right.World,Frames,Left.Frame,Right.Frame,Project,
                        Interval,Solved,out Candidate)){ConsiderCross(A,B,Candidate);}
                    if(Left.HasTerrain&&Right.World.TryFindCrossFrameTerrainImpact(Left.World,Frames,Right.Frame,Left.Frame,ReverseProject,
                        new(Right.Window,Left.Window,TickEnd,Start,Boundary,FirstInSecond,SecondInFirst),Solved,out Candidate)){
                        ConsiderCross(B,A,Candidate);
                    }
                }
                foreach(var(A,B,Motion,ProjectFirst,ProjectSecond)in RotatingPairs){
                    var Left=Domains[A];
                    var Right=Domains[B];
                    var Interval=new DeterministicPhysicsWorld.CrossFrameSweepInterval(
                        Left.Window,Right.Window,TickEnd,Start,Boundary,default,default);
                    if(Left.World.TryFindRotatingCrossFrameSphereImpact(Right.World,Motion,ProjectFirst,ProjectSecond,
                        Interval,Solved,out var Candidate)){ConsiderCross(A,B,Candidate);}
                    if(Right.HasTerrain&&Left.World.TryFindRotatingCrossFrameTerrainImpact(Right.World,GetMotion,Motion,
                        ProjectFirst,ProjectSecond,Interval,Solved,out Candidate)){ConsiderCross(A,B,Candidate);}
                    if(Left.HasTerrain&&Right.World.TryFindRotatingCrossFrameTerrainImpact(Left.World,GetMotion,new(Motion.Second,Motion.First),
                        ProjectSecond,ProjectFirst,new(Right.Window,Left.Window,TickEnd,Start,Boundary,default,default),Solved,out Candidate)){
                        ConsiderCross(B,A,Candidate);
                    }
                }
                if(First<0){break;}
                var FirstDomain=Domains[First];
                if(Second<0){
                    FirstDomain.World.ApplySphereImpact(Local,Tick,FirstDomain.Window.Seconds);
                    ReopenImpacts(FirstDomain.Frame,Earliest,Local.Key.First,Local.Key.Second);
                }else{
                    var SecondDomain=Domains[Second];
                    List<CrossFrameSphereImpactSample>?Samples;
                    if(this.CrossFrameImpactSamples is{Count:<=MaximumCrossFrameImpactSamples}Capture){
                        Samples=Capture;
                    }else{
                        Samples=null;
                    }
                    FirstDomain.World.ApplyCrossFrameSphereImpact(SecondDomain.World,Frames,FirstDomain.Frame,SecondDomain.Frame,
                        Cross,Tick,TickEnd,FirstDomain.Window,SecondDomain.Window,Samples);
                    ReopenImpacts(FirstDomain.Frame,Earliest,Cross.Key.First);
                    if(FirstDomain.LocalCcd){FirstDomain.World.FindSpherePairs();}
                    if(Cross.Second>=0){
                        ReopenImpacts(SecondDomain.Frame,Earliest,Cross.Key.Second);
                        if(SecondDomain.LocalCcd){SecondDomain.World.FindSpherePairs();}
                        SecondDomain.World.IndexCrossFrameSweeps();
                    }
                    Solved.Add((FirstDomain.Frame,SecondDomain.Frame,Cross.Key.First,Cross.Key.Second),Earliest);
                }
                FirstDomain.World.IndexCrossFrameSweeps();
                Start=Earliest;
                void ConsiderCross(int A,int B,in DeterministicPhysicsWorld.CrossFrameSphereHit Candidate){
                    if(Candidate.Time>Earliest||First>=0&&Candidate.Time==Earliest){return;}
                    Earliest=Candidate.Time;
                    First=A;
                    Second=B;
                    Cross=Candidate;
                }
            }
        }
        void ReopenImpacts(ReferenceFrameId Frame,LogicalScalar Time,ulong?FirstId=null,ulong?SecondId=null){
            // 進路が変わった物体の過去の接触を再探索する。同時刻の接触は再解決しない。
            foreach(var(Key,SolvedTime)in Solved){
                if(SolvedTime>=Time){continue;}
                if((Key.First==Frame&&(FirstId==null||Key.FirstId==FirstId||Key.FirstId==SecondId))
                    ||(Key.Second==Frame&&(FirstId==null||Key.SecondId==FirstId||Key.SecondId==SecondId))){
                    Solved.Remove(Key);
                }
            }
        }
    }
    private void SolveCrossFrameContacts(ReferenceFrameSnapshot Frames,ulong Tick){
        try{
            for(var Index=0;Index<this.DomainOrder.Count-1;Index++){
                var First=this.DomainOrder[Index].Domain;
                if(!IsLive(First)){continue;}
                for(var OtherIndex=Index+1;OtherIndex<this.DomainOrder.Count;OtherIndex++){
                    var Second=this.DomainOrder[OtherIndex].Domain;
                    if(!IsLive(Second)){continue;}
                    var Result=this.CollectDiscreteContactCandidates(Frames,First.Frame,Second.Frame,this.CrossFrameCandidateScratch);
                    if(Result.Status!=PhysicsQueryStatus.Success){
                        throw new InvalidOperationException($"Cross-frame candidates for {First.Frame}/{Second.Frame} failed: {Result.Status}.");
                    }
                    foreach(var Pair in this.CrossFrameCandidateScratch){
                        // 速度ソルバーの第一ボディを動的剛体にそろえる。動的同士は従来の安定順を保つ。
                        if(First.MutableWorld.CanSolveDiscretePair(Second.MutableWorld,Pair)){
                            PrepareContacts(First,Second,Pair);
                        }else{
                            var Reversed=new PhysicsContactCandidatePair(Pair.Second,Pair.First);
                            if(Second.MutableWorld.CanSolveDiscretePair(First.MutableWorld,Reversed)){
                                PrepareContacts(Second,First,Reversed);
                            }
                        }
                    }
                    this.CrossFrameCandidateScratch.Clear();
                }
            }
            this.SolveCrossFrameIslands(Tick);
            if(this.TerrainReactionCaptures.Count>0){
                foreach(var(First,Second,Constraint)in this.CrossFrameConstraints){
                    Second.MutableWorld.CaptureDiscreteTerrainReaction(Frames,First.Frame,Constraint);
                }
            }
            foreach(var(First,Second,Pair)in this.CrossFramePositionPairs){
                var Status=First.MutableWorld.CorrectCrossFramePosition(Second.MutableWorld,Frames,
                    First.Frame,Second.Frame,Tick,Pair,this.CrossFramePositionScratch);
                if(Status!=PhysicsQueryStatus.Success){
                    throw new InvalidOperationException($"Cross-frame position correction for {First.Frame}/{Second.Frame} failed: {Status}.");
                }
            }
        }finally{
            this.CrossFrameCandidateScratch.Clear();
            this.CrossFrameContactScratch.Clear();
            this.CrossFramePositionScratch.Clear();
            this.CrossFrameConstraints.Clear();
            this.CrossFramePositionPairs.Clear();
        }
        void PrepareContacts(PhysicsDomainRuntime First,PhysicsDomainRuntime Second,PhysicsContactCandidatePair Pair){
            var Status=First.MutableWorld.CollectContactsInFirstFrame(Second.MutableWorld,Frames,
                First.Frame,Second.Frame,Pair,this.CrossFrameContactScratch,false);
            if(Status!=PhysicsQueryStatus.Success){
                throw new InvalidOperationException($"Cross-frame contacts for {First.Frame}/{Second.Frame} failed: {Status}.");
            }
            if(this.CrossFrameContactScratch.Count==0){return;}
            foreach(var Contact in this.CrossFrameContactScratch){
                if(First.MutableWorld.TryPrepareCrossFrameConstraint(Second.MutableWorld,Frames,
                    First.Frame,Second.Frame,Contact,out var Constraint)){
                    this.CrossFrameConstraints.Add((First,Second,Constraint));
                }
            }
            this.CrossFramePositionPairs.Add((First,Second,Pair));
            this.CrossFrameContactScratch.Clear();
        }
    }
    private void SolveCrossFrameIslands(ulong Tick){
        var CrossFrameCount=this.CrossFrameConstraints.Count;
        if(CrossFrameCount==0){return;}
        var IslandCount=0;
        var CoupledLocalCount=0;
        try{
            for(var Index=0;Index<CrossFrameCount;Index++){
                var Entry=this.CrossFrameConstraints[Index];
                this.CrossFrameParents.Add(Index);
                Join(Entry.First.Frame,Entry.Constraint.Contact.Pair.First.StableId,Index);
                if(Entry.Constraint.SecondIsDynamic){Join(Entry.Second.Frame,Entry.Constraint.Contact.Pair.Second.StableId,Index);}
            }
            // 局所接触の連鎖を含めて動的剛体を結ぶ。静的な床を共有するだけの剛体は連結しない。
            foreach(var(Domain,_)in this.DomainOrder){
                var World=Domain.MutableWorld;
                if(!IsLive(Domain)||Domain.OwnsPlaybackTick(Tick)||World.LastCompletedStep is not{}Step||Step.Tick!=Tick){continue;}
                for(var ContactIndex=0;ContactIndex<World.LocalFrameContactCount;ContactIndex++){
                    if(!World.TryGetLocalFrameContact(ContactIndex,Step.LastSubstepSeconds,out var Local)){continue;}
                    var Index=CrossFrameCount+this.CoupledLocalContacts.Count;
                    this.CoupledLocalContacts.Add((World,Local,false));
                    this.CrossFrameParents.Add(Index);
                    if(Local.FirstDynamic!=0){Join(Domain.Frame,Local.FirstDynamic,Index);}
                    if(Local.SecondDynamic!=0){Join(Domain.Frame,Local.SecondDynamic,Index);}
                }
            }
            for(var Index=0;Index<CrossFrameCount;Index++){
                var Root=Find(Index);
                if(!this.CrossFrameIslandByRoot.TryGetValue(Root,out var Island)){
                    if(IslandCount==this.CrossFrameIslands.Count){this.CrossFrameIslands.Add(new());}
                    Island=this.CrossFrameIslands[IslandCount++];
                    this.CrossFrameIslandByRoot.Add(Root,Island);
                }
                Island.Constraints.Add(Index);
            }
            for(var Index=0;Index<this.CoupledLocalContacts.Count;Index++){
                if(this.CrossFrameIslandByRoot.TryGetValue(Find(CrossFrameCount+Index),out var Island)){
                    Island.LocalContacts.Add(Index);
                    CoupledLocalCount++;
                }
            }
            var Execution=new ContactSolveExecution(CrossFrameCount,IslandCount,this.CrossFrameWorkers);
            if(Execution.UsedParallelDispatch){
                Parallel.For(0,IslandCount,new ParallelOptions{
                    MaxDegreeOfParallelism=this.CrossFrameWorkers,TaskScheduler=TaskScheduler.Default
                },SolveIsland);
            }else{
                for(var Index=0;Index<IslandCount;Index++){SolveIsland(Index);}
            }
            for(var Index=0;Index<IslandCount;Index++){this.CrossFrameIslands[Index].Failure?.Throw();}
            foreach(var Entry in this.CrossFrameConstraints){
                Entry.First.MutableWorld.PublishCrossFrameWakeEvents(Entry.Second.MutableWorld,Tick,Entry.Constraint);
            }
            foreach(var Entry in this.CoupledLocalContacts){
                if(Entry.Changed){Entry.World.PublishLocalFrameWakeEvents(Tick,Entry.Contact);}
            }
            this.LastCrossFrameContactSolve=new(Tick,Execution,CoupledLocalCount);
        }finally{
            this.CoupledLocalContacts.Clear();
            this.CrossFrameParents.Clear();
            this.CrossFrameBodyContacts.Clear();
            this.CrossFrameIslandByRoot.Clear();
            for(var Index=0;Index<IslandCount;Index++){
                this.CrossFrameIslands[Index].Constraints.Clear();
                this.CrossFrameIslands[Index].LocalContacts.Clear();
                this.CrossFrameIslands[Index].Failure=null;
            }
        }
        void Join(ReferenceFrameId Frame,ulong StableId,int Index){
            var Key=(Frame,StableId);
            if(this.CrossFrameBodyContacts.TryAdd(Key,Index)){return;}
            var First=Find(this.CrossFrameBodyContacts[Key]);
            var Second=Find(Index);
            this.CrossFrameParents[Math.Max(First,Second)]=Math.Min(First,Second);
        }
        int Find(int Index){
            while(this.CrossFrameParents[Index]!=Index){
                var Parent=this.CrossFrameParents[Index];
                this.CrossFrameParents[Index]=this.CrossFrameParents[Parent];
                Index=Parent;
            }
            return Index;
        }
        void SolveIsland(int Index){
            var Island=this.CrossFrameIslands[Index];
            var Work=CollectionsMarshal.AsSpan(this.CrossFrameConstraints);
            var LocalWork=CollectionsMarshal.AsSpan(this.CoupledLocalContacts);
            try{
                for(var Iteration=0;Iteration<CrossFrameVelocityIterations;Iteration++){
                    foreach(var ContactIndex in Island.Constraints){
                        ref var Entry=ref Work[ContactIndex];
                        Entry.First.MutableWorld.SolveCrossFrameContact(Entry.Second.MutableWorld,ref Entry.Constraint);
                    }
                    foreach(var ContactIndex in Island.LocalContacts){
                        ref var Entry=ref LocalWork[ContactIndex];
                        Entry.Changed|=Entry.World.SolveLocalFrameContact(Entry.Contact);
                    }
                }
            }catch(Exception Error){Island.Failure=ExceptionDispatchInfo.Capture(Error);}
        }
    }
    private void ValidateCheckpointPhysicsContinuation(){
        foreach(var Saved in this.PendingBodyContinuations){
            if(!this.SimulatedDomains.TryGetValue(Saved.Frame,out var Domain)||!IsLive(Domain)
                ||!Domain.MutableWorld.CanRestoreBodyContinuation(Saved.Entity,Saved.State)){
                throw new InvalidOperationException("A checkpoint body continuation requires its synchronized live body.");
            }
        }
        foreach(var Saved in this.PendingContactContinuations){
            if(!this.SimulatedDomains.TryGetValue(Saved.Frame,out var Domain)||!IsLive(Domain)
                ||!Domain.MutableWorld.CanRestoreCheckpointContact(Saved.Contact)){
                throw new InvalidOperationException($"A checkpoint contact requires both synchronized live shapes (frame {Saved.Frame}, pair {Saved.Contact.First}/{Saved.Contact.Second}).");
            }
        }
    }
    private void ApplyCheckpointPhysicsContinuation(){
        foreach(var Saved in this.PendingBodyContinuations){
            this.SimulatedDomains[Saved.Frame].MutableWorld.RestoreBodyContinuation(Saved.Entity,Saved.State);
        }
        foreach(var Saved in this.PendingContactContinuations){
            this.SimulatedDomains[Saved.Frame].MutableWorld.RestoreCheckpointContact(Saved.Contact);
        }
        this.PendingBodyContinuations=[];
        this.PendingContactContinuations=[];
    }
    private void BeginTerrainReactionCapture(){
        foreach(var((Frame,Cell),Route)in this.TerrainReactionRoutes.OrderBy(Entry=>Entry.Key.Frame.Value)
            .ThenBy(Entry=>Entry.Key.Cell.Id).ThenBy(Entry=>Entry.Key.Cell.Generation)){
            if(!this.SimulatedDomains.TryGetValue(Frame,out var Source)){continue;}
            if(!this.SimulatedDomains.TryGetValue(Route.ReceiverFrame,out var Target)){
                throw new InvalidOperationException($"Terrain cell {Cell} requires its reaction receiver domain to step on the same tick.");
            }
            bool SourceLive=IsLive(Source),TargetLive=IsLive(Target);
            var Orbital=this.OrbitalUpdate;
            bool OrbitalRoute=Orbital?.Receives(Route.ReceiverFrame,Route.Receiver)==true;
            if(OrbitalRoute&&(!SourceLive||!TargetLive)){
                throw new InvalidOperationException("Orbital terrain reactions require live physics in both domains.");
            }
            if(!SourceLive&&!TargetLive){continue;}
            if(!SourceLive||!TargetLive){throw new InvalidOperationException("Terrain reaction domains must both run live or both use cache playback.");}
            var Frames=Route.Region?.ReactionFrames??Route.Frames;
            if(OrbitalRoute){
                Frames=Orbital!.Snapshot;
                if(!Frames.TryGetFrameDynamics(Frame,out var Dynamics)
                    ||Source.SynchronizeTerrainCell(Route.Terrain,Frames,Route.TerrainFrame,null,AdvanceWithFrame:true)!=PhysicsUpdateStatus.Success){
                    throw new InvalidOperationException($"Orbital terrain cell {Cell} could not synchronize with the current frame.");
                }
                Source.MutableWorld.ConfigureFrameDynamics(Dynamics);
            }
            // 力積の変換とモーメントの基準点には、このティックの姿勢だけを使う。
            if(!Target.MutableWorld.TryGetReactionReceiver(Route.Receiver,out var Receiver)
                ||!Frames.TryTransformRigidPoint(Receiver.Position,Route.ReceiverFrame,Frame,out var Origin,out var Rotation)
                ||!Source.MutableWorld.TryCaptureTerrainReaction(Cell,Origin,(Route.ReceiverFrame,Receiver.Position))){
                throw new InvalidOperationException($"Terrain cell {Cell} or its reaction receiver is unavailable in the synchronized frames.");
            }
            this.TerrainReactionCaptures.Add(new(Source,Cell,Route,Rotation.Conjugate(),Receiver.Position));
        }
    }
    private static bool IsLive(PhysicsDomainRuntime Domain)=>Domain.CacheState is PhysicsCachePlaybackState.Stopped or PhysicsCachePlaybackState.HandedOffToRealtime;
    private void ApplyTerrainReactions(ulong Tick){
        foreach(var Capture in this.TerrainReactionCaptures){
            var Reaction=Capture.Source.MutableWorld.EndTerrainReactionCapture(Capture.Cell,out var InReceiver);
            if(Reaction==default&&InReceiver==default){continue;}
            var Key=(Capture.Route.ReceiverFrame,Capture.Route.Receiver);
            var World=this.SimulatedDomains[Key.ReceiverFrame].MutableWorld;
            if(!World.TryGetReactionReceiver(Key.Receiver,out var Receiver)){
                throw new InvalidOperationException($"Terrain reaction receiver {Key.Receiver} became unavailable while stepping.");
            }
            if(!Capture.Rotation.TryRotate(Reaction.Linear,out var Linear)||!Capture.Rotation.TryRotate(Reaction.Angular,out var Angular)){
                throw new OverflowException("Terrain reaction could not be represented in the receiving frame.");
            }
            Linear+=InReceiver.Linear;
            Angular+=InReceiver.Angular;
            // ティック末尾の剛体中心へモーメントの基準を移す。
            Angular+=Logical.Vector3.Cross(Capture.ReceiverStart-Receiver.Position,Linear);
            this.TerrainReactionTotals[Key]=this.TerrainReactionTotals.GetValueOrDefault(Key).Add(new(Linear,Angular));
        }
        foreach(var((Frame,Body),Reaction)in this.TerrainReactionTotals.OrderBy(Entry=>Entry.Key.Frame.Value)
            .ThenBy(Entry=>Entry.Key.Body.Id).ThenBy(Entry=>Entry.Key.Body.Generation)){
            var Mass=this.SimulatedDomains[Frame].MutableWorld.ApplyTerrainReaction(Body,Tick,Reaction);
            if(Reaction!=default){this.LastTerrainReactionStorage.Add(new(Tick,Frame,Body,Reaction.Linear,Reaction.Angular));}
            this.OrbitalUpdate?.Capture(Frame,Body,Mass,Reaction.Linear);
        }
    }
    public void SetFrame(ReferenceFrameId Frame){
        this.Frame=this.Get(Frame).Frame;
    }
    internal PhysicsDomainRuntime Get(ReferenceFrameId Frame){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(!this.IsActiveFrame(Frame)){
            throw new ArgumentException($"The physics reference frame is not active: {Frame}.",nameof(Frame));
        }
        if(!this.Domains.TryGetValue(Frame,out PhysicsDomainRuntime?Domain)){
            Domain=new PhysicsDomainRuntime(Frame);
            Domain.MutableWorld.ConfigureContactWorkers(this.ContactWorkerLimit);
            if(this.CaptureSpherePrecision){Domain.MutableWorld.EnableSpherePrecisionCapture();}
            this.Domains.Add(Frame,Domain);
        }
        if(this.PendingCheckpointCommands?.Remove(Frame,out var Commands)==true){
            foreach(var Command in Commands){Domain.Commands.Enqueue(Command);}
        }
        if(this.PendingCheckpointDynamics?.Remove(Frame,out var Dynamics)==true){
            Domain.MutableWorld.ConfigureFrameDynamics(Dynamics);
        }
        return Domain;
    }
    public void Dispose(){
        if(this.Disposed){return;}
        this.Disposed=true;
        try{
            foreach(PhysicsDomainRuntime Domain in this.Domains.Values){Domain.Dispose();}
        }finally{
            this.Domains.Clear();
            this.FrameSubsteps.Clear();
            this.SimulatedDomains.Clear();
            this.DomainOrder.Clear();
            this.FixedStepTerrain=[];
            this.TerrainReactionRoutes.Clear();
            this.CrossFrameContactSnapshot=null;
            this.LastTerrainReactionStorage.Clear();
            this.PendingBodyContinuations=[];
            this.PendingContactContinuations=[];
            this.PendingCheckpointCommands=null;
            this.PendingCheckpointDynamics=null;
        }
    }
}
