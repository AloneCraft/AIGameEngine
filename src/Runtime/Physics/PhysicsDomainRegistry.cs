using System.Runtime.InteropServices;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.World;
using CSharpGameEngine.World.Terrain;
namespace CSharpGameEngine.Runtime.Physics;
/// <summary>完了した局所ティックの地形反作用。力積は受信領域の軸で表す。</summary>
public readonly record struct TerrainReactionReport(ulong Tick,ReferenceFrameId ReceiverFrame,Entity Receiver,
    Logical.Vector3 LinearImpulse,Logical.Vector3 AngularImpulse);
/// <summary>局所地形の反作用を受ける剛体と、軌道上の天体および公開先の枠を対応づける。</summary>
public readonly record struct OrbitalTerrainBinding(ReferenceFrameId ReceiverFrame,Entity Receiver,OrbitalFrameBinding Orbit);
/// <summary>M0096 G：物理演算を実行するホスト。物理システムとキャラクターシステムはこれをコンテキストとして受け取るため、Windows エンジンホストに依存しない。生成コードは、このインターフェースを実装するエンジンホストを渡す。</summary>
public interface IPhysicsHost {
    PhysicsDomainRegistry Physics { get; }
}
/// <summary>
/// 1つのホストが持つ物理領域。アクティブな参照座標枠ごとに、初回利用時に作成する。システムがステップする座標枠を持つ。<paramref name="IsActiveFrame"/> は、ホストの
/// フレームグラフが現在保持している座標枠を示す。
/// </summary>
public sealed partial class PhysicsDomainRegistry(Func<ReferenceFrameId,bool>IsActiveFrame):IDisposable {
    private readonly Func<ReferenceFrameId,bool>IsActiveFrame=IsActiveFrame??throw new ArgumentNullException(nameof(IsActiveFrame));
    private readonly Dictionary<ReferenceFrameId,PhysicsDomainRuntime>Domains=[];
    internal readonly record struct SubstepRange(int Minimum,int Maximum){
        internal bool IsAdaptive=>this.Minimum!=this.Maximum;
    }
    private readonly Dictionary<ReferenceFrameId,SubstepRange>FrameSubsteps=[];
    private readonly Dictionary<ReferenceFrameId,PhysicsDomainRuntime>SimulatedDomains=[];
    private readonly List<(PhysicsDomainRuntime Domain,SubstepRange Substeps)>DomainOrder=[];
    private readonly Dictionary<(ReferenceFrameId Frame,Entity Cell),TerrainReactionRoute>TerrainReactionRoutes=[];
    private readonly List<TerrainReactionCapture>TerrainReactionCaptures=[];
    private readonly Dictionary<(ReferenceFrameId Frame,Entity Body),TerrainReactionImpulse>TerrainReactionTotals=[];
    private readonly List<TerrainReactionReport>LastTerrainReactionStorage=[];
    private OrbitalFixedUpdate? OrbitalUpdate;
    private CheckpointBody[] PendingBodyContinuations=[];
    private CheckpointPair[] PendingContactContinuations=[];
    private Dictionary<ReferenceFrameId,List<PhysicsCommand>>? PendingCheckpointCommands;
    private Dictionary<ReferenceFrameId,FrameDynamics>? PendingCheckpointDynamics;
    private readonly record struct CheckpointBody(ReferenceFrameId Frame,PersistentEntityId Persistent,Entity Entity,
        PhysicsBodyContinuation State);
    private readonly record struct CheckpointPair(ReferenceFrameId Frame,DeterministicPhysicsWorld.CheckpointContact Contact);
    private readonly record struct TerrainReactionRoute(ReferenceFrameId ReceiverFrame,Entity Receiver,ReferenceFrameSnapshot Frames,
        ReferenceFrameId TerrainFrame,PhysicsBodyDescription Terrain);
    private readonly record struct TerrainReactionCapture(PhysicsDomainRuntime Source,Entity Cell,TerrainReactionRoute Route,
        LogicalQuaternion Rotation,Logical.Vector3 ReceiverStart);
    private bool Disposed;
    /// <summary>既定の物理照会と物理キャッシュが対象にする座標枠。この枠は常にシミュレーションする。</summary>
    public ReferenceFrameId Frame { get;private set; }=ReferenceFrameId.Root;
    internal PhysicsDomainRuntime Active=>this.Get(this.Frame);
    internal int Substeps { get; init; }=1;
    public IReadOnlyPhysicsWorld World(ReferenceFrameId Frame)=>this.Get(Frame).World;
    /// <summary>指定した座標枠の物理コマンド。</summary>
    public PhysicsCommands Commands(ReferenceFrameId Frame)=>this.Get(Frame).Commands;
    /// <summary>直前に適用した反作用。参照範囲は次の Step 呼び出しまで有効。</summary>
    public ReadOnlySpan<TerrainReactionReport> LastTerrainReactions=>CollectionsMarshal.AsSpan(this.LastTerrainReactionStorage);

    /// <summary>通常の固定更新に軌道を接続する。登録された枠の並進と、グラフのティック末尾のコミットを物理が担当する。</summary>
    public void ConfigureOrbitalTimeline(ReferenceFrameGraph Graph,OrbitalTimeline Timeline,ReadOnlySpan<OrbitalTerrainBinding> Bindings){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        ArgumentNullException.ThrowIfNull(Graph);
        ArgumentNullException.ThrowIfNull(Timeline);
        if(this.OrbitalUpdate!=null){throw new InvalidOperationException("An orbital timeline is already configured for this registry.");}
        this.OrbitalUpdate=new(Graph,Timeline,Bindings);
    }

    private sealed class OrbitalFixedUpdate {
        internal ReferenceFrameGraph Graph {get;}
        internal OrbitalTimeline Timeline {get;}
        internal OrbitalTerrainBinding[] Bindings {get;}
        private readonly OrbitalFrameBinding[] Frames;
        private readonly OrbitalFrameSample[] Samples;
        private readonly Logical.Vector3[] BeforeImpulse;
        private readonly Dictionary<ReferenceFrameId,int> FrameIndices=[];
        private readonly Dictionary<(ReferenceFrameId Frame,Entity Body),int> Bodies=[];
        private readonly List<OrbitalPhysicalImpulse> Impulses=[];
        private readonly List<(PhysicsDomainRuntime Domain,int Orbit)> AffectedDomains=[];
        private readonly List<(DeterministicPhysicsWorld World,Logical.Vector3 Jump)> Rebases=[];
        private ulong LastStartedTick;

        internal OrbitalFixedUpdate(ReferenceFrameGraph Graph,OrbitalTimeline Timeline,ReadOnlySpan<OrbitalTerrainBinding> Bindings){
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
                if(!Current.TryTransformRigidPoint(default,Frame,Current.Root,out _,out var Rotation)
                    ||!Rotation.TryRotate(Impulse,out Impulse)){
                    throw new InvalidOperationException("The orbital impulse cannot be expressed in the inertial root.");
                }
            }
            this.Impulses.Add(new(Index,Mass,Impulse));
        }

        internal void Publish(ulong Tick){
            this.Impulses.Sort(static (Left,Right)=>Left.BodyIndex.CompareTo(Right.BodyIndex));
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
            foreach(var (Domain,Orbit) in this.AffectedDomains){
                // The frame commit can remove a domain that participated in this tick.
                if(!Snapshot.Contains(Domain.Frame)){continue;}
                var Jump=this.Samples[Orbit].Velocity-this.BeforeImpulse[Orbit];
                if(Jump==default){continue;}
                if(!Snapshot.TryTransformRigidPoint(default,Domain.Frame,Snapshot.Root,out _,out var ToRoot)
                    ||!ToRoot.Conjugate().TryRotate(Jump,out var LocalJump)
                    ||!Domain.MutableWorld.CanRebaseLinearVelocity(LocalJump)){
                    throw new InvalidOperationException("The orbital velocity jump cannot be represented in a live physics domain.");
                }
                this.Rebases.Add((Domain.MutableWorld,LocalJump));
            }
            foreach(var (World,Jump) in this.Rebases){World.RebaseLinearVelocity(Tick,Jump);}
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
        ReferenceFrameSnapshot Frames,ReferenceFrameId TerrainFrame,Entity? ReactionBody=null){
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
        ReferenceFrameSnapshot Frames,ReferenceFrameId TerrainFrame,ReferenceFrameId ReceiverFrame,Entity Receiver){
        if(DomainFrame==ReceiverFrame||Terrain.Collider.IsTrigger||!this.IsActiveFrame(ReceiverFrame)
            ||!this.Get(ReceiverFrame).MutableWorld.TryGetReactionReceiver(Receiver,out var State)
            ||!Frames.TryTransformRigidMotion(State.Position,default,ReceiverFrame,DomainFrame,out _,out _,out _)){
            return PhysicsUpdateStatus.InvalidInput;
        }
        var Status=this.SynchronizeMovingTerrainCell(DomainFrame,Terrain,Frames,TerrainFrame);
        if(Status==PhysicsUpdateStatus.Success){this.TerrainReactionRoutes[(DomainFrame,Terrain.Entity)]=new(ReceiverFrame,Receiver,Frames,TerrainFrame,Terrain);}
        return Status;
    }

    /// <summary>ゲームが登録したセルを領域から取り除く。</summary>
    public bool RemoveTerrainCell(ReferenceFrameId DomainFrame,Entity Entity){
        if(!this.Get(DomainFrame).RemoveTerrainCell(Entity)){return false;}
        this.TerrainReactionRoutes.Remove((DomainFrame,Entity));
        return true;
    }

    /// <summary>ルートを慣性系として固定ステップに使う領域の運動を設定する。null で解除する。</summary>
    public bool TryConfigureFrameDynamics(ReferenceFrameId Frame,ReferenceFrameSnapshot? Frames){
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
            &&Domain.CacheState is not (PhysicsCachePlaybackState.Stopped or PhysicsCachePlaybackState.HandedOffToRealtime)){
            throw new InvalidOperationException("The substep count cannot change during physics cache playback.");
        }
        this.FrameSubsteps[Frame]=Substeps;
    }

    internal SubstepRange GetSubstepRange(ReferenceFrameId Frame)=>
        this.FrameSubsteps.TryGetValue(Frame,out var Range)?Range:new(this.Substeps,this.Substeps);

    internal int GetSubsteps(ReferenceFrameId Frame)=>this.GetSubstepRange(Frame).Minimum;

    internal void BeginSynchronization(){
        this.BeginGravity();
        var Selected=this.Active;
        this.SimulatedDomains.Clear();
        this.DomainOrder.Clear();
        this.SimulatedDomains.Add(Selected.Frame,Selected);
        this.DomainOrder.Add((Selected,this.GetSubstepRange(Selected.Frame)));
        foreach(var Entry in this.FrameSubsteps){
            if(Entry.Key==Selected.Frame||!this.IsActiveFrame(Entry.Key)){ continue; }
            var Domain=this.Get(Entry.Key);
            this.SimulatedDomains.Add(Entry.Key,Domain);
            this.DomainOrder.Add((Domain,Entry.Value));
        }
        if(this.DomainOrder.Count>1){
            this.DomainOrder.Sort(static(Left,Right)=>Left.Domain.Frame.Value.CompareTo(Right.Domain.Frame.Value));
        }
        foreach(var Entry in this.DomainOrder){ Entry.Domain.BeginSynchronization(); }
    }

    internal bool TryGetSimulatedDomain(ReferenceFrameId Frame,out PhysicsDomainRuntime Domain)=>
        this.SimulatedDomains.TryGetValue(Frame,out Domain!);

    internal void Step(ulong Tick,int TickRate,bool Simulate){
        var Orbital=Simulate?this.OrbitalUpdate:null;
        bool RestoringPhysics=Simulate&&(this.PendingBodyContinuations.Length!=0||this.PendingContactContinuations.Length!=0);
        foreach(var Entry in this.DomainOrder){ Entry.Domain.EndSynchronization(); }
        if(RestoringPhysics){this.ValidateCheckpointPhysicsContinuation();}
        Orbital?.Begin(Tick,TickRate);
        this.LastTerrainReactionStorage.Clear();
        PhysicsDebugHub.EnsureStarted();
        try{
            if(RestoringPhysics){this.ApplyCheckpointPhysicsContinuation();}
            if(Orbital!=null){
                foreach(var (Domain,_) in this.DomainOrder){Orbital.ConfigureDomain(Domain);}
            }
            if(Simulate&&this.TerrainReactionRoutes.Count>0){this.BeginTerrainReactionCapture();}
            foreach(var (Domain,Substeps) in this.DomainOrder){
                if(!Simulate||Domain.OwnsPlaybackTick(Tick)){continue;}
                if(Substeps.IsAdaptive){Domain.MutableWorld.StepAdaptive(Tick,TickRate,Substeps.Minimum,Substeps.Maximum);}
                else{Domain.MutableWorld.Step(Tick,TickRate,Substeps.Minimum);}
            }
            if(this.TerrainReactionCaptures.Count>0){this.ApplyTerrainReactions(Tick);}
            Orbital?.Publish(Tick);
        }finally{
            foreach(var Capture in this.TerrainReactionCaptures){Capture.Source.MutableWorld.EndTerrainReactionCapture(Capture.Cell);}
            this.TerrainReactionCaptures.Clear();
            this.TerrainReactionTotals.Clear();
        }
        foreach(var (Domain,_) in this.DomainOrder){
            PhysicsDebugHub.PublishIfRequested(Domain.DebugId,Domain.MutableWorld,Tick);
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
        foreach(var ((Frame,Cell),Route) in this.TerrainReactionRoutes.OrderBy(Entry=>Entry.Key.Frame.Value)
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
            var Frames=Route.Frames;
            if(OrbitalRoute){
                Frames=Orbital!.Snapshot;
                if(!Frames.TryGetFrameDynamics(Frame,out var Dynamics)
                    ||Source.SynchronizeTerrainCell(Route.Terrain,Frames,Route.TerrainFrame,null,AdvanceWithFrame:true)!=PhysicsUpdateStatus.Success){
                    throw new InvalidOperationException($"Orbital terrain cell {Cell} could not synchronize with the current frame.");
                }
                Source.MutableWorld.ConfigureFrameDynamics(Dynamics);
            }
            if(!Target.MutableWorld.TryGetReactionReceiver(Route.Receiver,out var Receiver)
                ||!Frames.TryTransformRigidMotion(Receiver.Position,default,Route.ReceiverFrame,Frame,out var Origin,out var Rotation,out _)
                ||!Source.MutableWorld.TryCaptureTerrainReaction(Cell,Origin)){
                throw new InvalidOperationException($"Terrain cell {Cell} or its reaction receiver is unavailable in the synchronized frames.");
            }
            this.TerrainReactionCaptures.Add(new(Source,Cell,Route,Rotation.Conjugate(),Receiver.Position));
        }

    }

    private static bool IsLive(PhysicsDomainRuntime Domain)=>Domain.CacheState is PhysicsCachePlaybackState.Stopped or PhysicsCachePlaybackState.HandedOffToRealtime;

    private void ApplyTerrainReactions(ulong Tick){
        foreach(var Capture in this.TerrainReactionCaptures){
            var Reaction=Capture.Source.MutableWorld.EndTerrainReactionCapture(Capture.Cell);
            if(Reaction==default){continue;}
            var Key=(Capture.Route.ReceiverFrame,Capture.Route.Receiver);
            var World=this.SimulatedDomains[Key.ReceiverFrame].MutableWorld;
            if(!World.TryGetReactionReceiver(Key.Receiver,out var Receiver)){
                throw new InvalidOperationException($"Terrain reaction receiver {Key.Receiver} became unavailable while stepping.");
            }
            if(!Capture.Rotation.TryRotate(Reaction.Linear,out var Linear)||!Capture.Rotation.TryRotate(Reaction.Angular,out var Angular)){
                throw new OverflowException("Terrain reaction could not be represented in the receiving frame.");
            }
            // ティック末尾の剛体中心へモーメントの基準を移す。
            Angular+=Logical.Vector3.Cross(Capture.ReceiverStart-Receiver.Position,Linear);
            this.TerrainReactionTotals[Key]=this.TerrainReactionTotals.GetValueOrDefault(Key).Add(new(Linear,Angular));
        }
        foreach(var ((Frame,Body),Reaction) in this.TerrainReactionTotals.OrderBy(Entry=>Entry.Key.Frame.Value)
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
        if(!this.Domains.TryGetValue(Frame,out PhysicsDomainRuntime? Domain)){
            Domain=new PhysicsDomainRuntime(Frame);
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
        if(this.Disposed){ return; }
        this.Disposed=true;
        try {
            foreach(PhysicsDomainRuntime Domain in this.Domains.Values){ Domain.Dispose(); }
        }
        finally {
            this.Domains.Clear();
            this.FrameSubsteps.Clear();
            this.SimulatedDomains.Clear();
            this.DomainOrder.Clear();
            this.TerrainReactionRoutes.Clear();
            this.LastTerrainReactionStorage.Clear();
            this.PendingBodyContinuations=[];
            this.PendingContactContinuations=[];
            this.PendingCheckpointCommands=null;
            this.PendingCheckpointDynamics=null;
        }
    }
}
