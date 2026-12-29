using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.World;

namespace CSharpGameEngine.Runtime.Physics;

/// <summary>ホストが所有するソルバー状態。参照座標枠の領域1つにつき1つ。</summary>
internal sealed class PhysicsDomainRuntime:IDisposable {
    private readonly DeterministicPhysicsWorld WorldStorage=new();
    private readonly HashSet<Entity>SeenEntities=[];
    private readonly HashSet<Entity>ManagedTerrain=[];
    private readonly List<Entity>RemovalScratch=[];
    private readonly List<PhysicsBodyState>StateScratch=[];
    private readonly Dictionary<Entity,PhysicsFaultType>SyncFailures=[];
    private PhysicsCachePlayer?CachePlayer;
    private bool Disposed;

    internal PhysicsDomainRuntime(ReferenceFrameId Frame){
        if(!Frame.IsValid){ throw new ArgumentException("A valid physics frame is required.",nameof(Frame)); }
        this.Frame=Frame;
    }

    internal ReferenceFrameId Frame { get; }
    internal Guid DebugId { get; }=Guid.NewGuid();
    internal IReadOnlyPhysicsWorld World=>this.WorldStorage;
    internal PhysicsCommands Commands=>this.WorldStorage.Commands;
    internal DeterministicPhysicsWorld MutableWorld=>this.WorldStorage;
    /// <summary>調理済み StaticMeshCollider の三角形。再生時に再利用できるよう、領域の存続中保持する。</summary>
    internal StaticMeshCollisionCooker StaticMeshes { get; }=new();
    internal StaticMeshColliderPlacements StaticMeshPlacements { get; }=new();
    private ConvexCollisionCooker ConvexFiles { get; }=new();
    /// <summary>物の大きさを当たりに掛ける。素材のファイルに書いた凸の形は、その大きさの形を用意して指し替える。</summary>
    internal bool TryScale(ref Collider Collider,in Logical.Vector3 Scale){
        if(ConvexCollisionCooker.Handles(Collider)){ return this.ConvexFiles.TryResolve(this.WorldStorage.Shapes,Scale,ref Collider); }
        return ColliderPlacement.TryScale(ref Collider,Scale);
    }
    internal PhysicsCachePlaybackState CacheState=>this.CachePlayer?.State??PhysicsCachePlaybackState.Stopped;
    internal bool IsManagedTerrain(Entity Entity)=>this.ManagedTerrain.Contains(Entity);

    internal bool TryLoadCache(
        Stream Input,in CSharpGameEngine.Runtime.Simulation.SimulationCacheIdentity Identity,
        bool AllowRealtimeHandoff,out string Error){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(!PhysicsCachePlayer.TryLoad(Input,Identity,AllowRealtimeHandoff,out PhysicsCachePlayer? Candidate,out Error)){ return false; }
        this.CachePlayer?.Dispose();
        this.CachePlayer=Candidate;
        return true;
    }

    internal bool OwnsPlaybackTick(ulong Tick){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(this.CachePlayer is null||this.CachePlayer.State is PhysicsCachePlaybackState.Stopped or PhysicsCachePlaybackState.HandedOffToRealtime){
            return false;
        }
        if(this.CachePlayer.State==PhysicsCachePlaybackState.Playing){ this.CachePlayer.TryApply(Tick,this.WorldStorage); }
        return true;
    }

    internal bool TryHandoffCache(ulong NextTick)=>
        this.CachePlayer is not null&&this.CachePlayer.TryHandoffToRealtime(NextTick);

    internal bool TryGetSyncFailure(Entity Entity,out PhysicsFaultType Failure)=>
        this.SyncFailures.TryGetValue(Entity,out Failure);

    internal void WriteCacheFrame(PhysicsCacheStreamWriter Writer,ulong Tick){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        ArgumentNullException.ThrowIfNull(Writer);
        this.StateScratch.Clear();
        try {
            this.WorldStorage.CollectBodyStates(this.StateScratch);
            Writer.WriteFrame(new PhysicsCacheFrame(Tick,this.StateScratch,this.WorldStorage.Events,this.WorldStorage.BondBreaks,this.WorldStorage.BondStrains));
        }
        finally { this.StateScratch.Clear(); }
    }

    internal readonly record struct JointSocketPlace(string Name,Entity Body,Logical.Vector3 Position);
    /// <summary>このティックの、関節のつなぎ先。</summary>
    internal List<JointSocketPlace>JointSockets { get; }=[];

    /// <summary>名前の合うつなぎ先のうち、いちばん近い物。同じ場面を何度も置いても、それぞれの中でつながる。</summary>
    internal JointSocketPlace?FindJointSocket(string Name,Logical.Vector3 Near,Entity Except){
        JointSocketPlace?Best=null;
        LogicalScalar Distance=default;
        foreach(var Socket in this.JointSockets){
            if(Socket.Body==Except||!string.Equals(Socket.Name,Name,StringComparison.Ordinal)){ continue; }
            var Offset=Socket.Position-Near;
            var Far=Max(Magnitude(Offset.R),Max(Magnitude(Offset.U),Magnitude(Offset.F)));
            if(Best is { } Held&&(Far>Distance||Far==Distance&&Socket.Body.Id>=Held.Body.Id)){ continue; }
            Best=Socket;
            Distance=Far;
        }
        return Best;
    }
    private static LogicalScalar Magnitude(LogicalScalar Value)=>Value<LogicalScalar.Zero?-Value:Value;
    private static LogicalScalar Max(LogicalScalar Left,LogicalScalar Right)=>Left>Right?Left:Right;

    internal void ApplyJoint(in PhysicsJointDescription Description,uint SnapshotRevision){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        switch(this.WorldStorage.UpsertJoint(Description,SnapshotRevision)){
            case PhysicsUpdateStatus.Success:this.SyncFailures.Remove(Description.Entity);break;
            case PhysicsUpdateStatus.InvalidMass:this.SyncFailures[Description.Entity]=PhysicsFaultType.InvalidMass;break;
            default:this.SyncFailures[Description.Entity]=PhysicsFaultType.InvalidShape;break;
        }
    }

    internal void BeginSynchronization(){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        this.JointSockets.Clear();
        this.WorldStorage.BeginJointSynchronization();
        this.SeenEntities.Clear();
    }

    internal static ulong ResolveStableId(Entity Entity,CSharpGameEngine.Entities.World EcsWorld){
        if(EcsWorld.TryGetComponent(Entity,out PhysicsStableId StableId)&&StableId.Value!=0){ return StableId.Value; }
        var Persistent=EcsWorld.GetPersistentEntityId(Entity);
        if(Persistent.IsValid){
            Span<byte> Bytes=stackalloc byte[16];
            Persistent.Value.ToGuid().TryWriteBytes(Bytes,bigEndian:true,out _);
            ulong Hash=14695981039346656037UL;
            foreach(byte Value in Bytes){Hash=unchecked((Hash^Value)*1099511628211UL);}
            // 一時 Entity のスロット由来 ID との衝突を避ける。
            return Hash|(1UL<<63);
        }
        return checked((ulong)Entity.Id+1UL);
    }

    internal PhysicsUpdateStatus SynchronizeTerrainCell(in PhysicsBodyDescription Terrain,ReferenceFrameSnapshot Frames,
        ReferenceFrameId TerrainFrame,Entity? ReactionBody,bool AdvanceWithFrame=false){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(!this.ManagedTerrain.Contains(Terrain.Entity)&&this.WorldStorage.TryGetBodyState(Terrain.Entity,out _)){
            return PhysicsUpdateStatus.InvalidInput;
        }
        var Result=ReactionBody is { } Owner
            ?this.WorldStorage.SynchronizeTerrainCell(Terrain,Frames,TerrainFrame,this.Frame,Owner)
            :AdvanceWithFrame?this.WorldStorage.SynchronizeMovingTerrainCell(Terrain,Frames,TerrainFrame,this.Frame)
            :this.WorldStorage.SynchronizeTerrainCell(Terrain,Frames,TerrainFrame,this.Frame);
        if(Result==PhysicsUpdateStatus.Success){this.ManagedTerrain.Add(Terrain.Entity);}
        return Result;
    }

    internal bool RemoveTerrainCell(Entity Entity){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(!this.ManagedTerrain.Remove(Entity)){return false;}
        this.SyncFailures.Remove(Entity);
        return this.WorldStorage.Remove(Entity);
    }

    /// <summary>
    /// 置いた三角形メッシュのボディが、この内容のまま物理ワールドにあれば、このティックも残して true を返す。違うか、なければ何もせず false
    /// （呼び出し側が <see cref="ApplyBody"/> で登録する）。
    /// </summary>
    internal bool TryKeepStaticMesh(Entity Entity,ulong StableId,string ShapeId,PhysicsLayer Layer,in PhysicsMaterial Material){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(this.ManagedTerrain.Contains(Entity)||!this.WorldStorage.HasStaticMesh(Entity,StableId,ShapeId,Layer,Material)){ return false; }
        this.SeenEntities.Add(Entity);
        if(this.SyncFailures.Count>0){ this.SyncFailures.Remove(Entity); }
        return true;
    }

    internal void ApplyBody(in PhysicsBodyDescription Description,uint SnapshotRevision=0){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(this.ManagedTerrain.Contains(Description.Entity)){
            this.SyncFailures[Description.Entity]=PhysicsFaultType.InvalidShape;
            return;
        }
        PhysicsUpdateStatus Status=this.WorldStorage.Synchronize(Description,SnapshotRevision);
        if(Status==PhysicsUpdateStatus.Success){
            this.SeenEntities.Add(Description.Entity);
            this.SyncFailures.Remove(Description.Entity);
            return;
        }
        this.WorldStorage.Remove(Description.Entity);
        this.StaticMeshPlacements.Remove(Description.Entity);
        this.SyncFailures[Description.Entity]=Status switch {
            PhysicsUpdateStatus.InvalidMass=>PhysicsFaultType.InvalidMass,
            PhysicsUpdateStatus.NumericOverflow=>PhysicsFaultType.NumericOverflow,
            PhysicsUpdateStatus.InvalidShape=>PhysicsFaultType.InvalidShape,
            _=>PhysicsFaultType.InvalidScale,
        };
    }

    internal void ReportSyncFailure(Entity Entity,PhysicsFaultType Failure){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(!this.ManagedTerrain.Contains(Entity)){this.WorldStorage.Remove(Entity);}
        this.StaticMeshPlacements.Remove(Entity);
        this.SyncFailures[Entity]=Failure;
    }

    /// <summary>物理の物ではない部品（流れる水など）が、直った後に知らせを消す。</summary>
    internal void ClearSyncFailure(Entity Entity)=>this.SyncFailures.Remove(Entity);

    internal void EndSynchronization(){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        this.WorldStorage.EndJointSynchronization();
        this.RemovalScratch.Clear();
        this.StateScratch.Clear();
        this.WorldStorage.CollectBodyStates(this.StateScratch);
        foreach(PhysicsBodyState Body in this.StateScratch){
            if(!this.SeenEntities.Contains(Body.Entity)&&!this.ManagedTerrain.Contains(Body.Entity)){ this.RemovalScratch.Add(Body.Entity); }
        }
        foreach(Entity Entity in this.RemovalScratch){
            this.WorldStorage.Remove(Entity);
            this.StaticMeshPlacements.Remove(Entity);
            this.SyncFailures.Remove(Entity);
        }
        this.RemovalScratch.Clear();
        this.StateScratch.Clear();
    }

    public void Dispose(){
        if(this.Disposed){ return; }
        this.Disposed=true;
        PhysicsDebugHub.Remove(this.DebugId);
        this.WorldStorage.Reset(0);
        this.WorldStorage.ReleaseWorkers();
        this.SeenEntities.Clear();
        this.ManagedTerrain.Clear();
        this.RemovalScratch.Clear();
        this.StateScratch.Clear();
        this.SyncFailures.Clear();
        this.StaticMeshPlacements.Clear();
        this.CachePlayer?.Dispose();
        this.CachePlayer=null;
    }
}
