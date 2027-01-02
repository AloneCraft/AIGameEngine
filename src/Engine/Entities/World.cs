using System.ComponentModel;
using AIGameEngine.Contracts;

namespace AIGameEngine.Entities;

[EditorBrowsable(EditorBrowsableState.Never)]
public struct EntityLocation(Entity Entity,int ArchetypeId,int Index){
    public Entity Entity=Entity;
    public int ArchetypeId=ArchetypeId;
    public int Index=Index;
    public int SceneSlot=-1;
    public WorldCellId Cell;
    public PersistentEntityId Persistent;
    public uint SnapshotRevision;
    public bool Reserved;
}

/// <name ja="ワールド" en="World" es="Mundo" zh="世界" ko="월드"/>
public sealed partial class World{
    public const int NoneArchetypeId=-1;
    private static Func<IWorldBackend>?DefaultBackendFactory;
    private IWorldBackend?BackendStorage;

    /// <summary>
    /// Entityの位置表。行番号がそのまま<see cref="Entity.Id"/>であり、<b>ここではswap-backしない</b>
    /// (swap-backするのはArchetypeのSoA列の側で、その結果は<c>Index</c>の更新として反映される)。
    /// <c>SceneSlot</c>はこのEntityを生成した<see cref="SceneInstance"/>のスロット番号で、
    /// どのSceneにも属さないEntityは-1(ADR-0040)。<b>Component構成に一切影響しない</b>のが要点で、
    /// 所有権をComponentとして持たせるとあらゆる構成が「Scene所属版/非所属版」の2倍に増えてしまう。
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public readonly ChunkBuffer<EntityLocation>EntityArchetypeIndices=new();
    [EditorBrowsable(EditorBrowsableState.Never)]
    public readonly ChunkBuffer<int>FreeEntityIndices=new();
    private int AliveEntityCount;
    private uint CurrentChangeVersion;
    /// <summary>最後に読み直した保存の番号のうち、この World では別の番号になった物。</summary>
    private Dictionary<Entity,Entity>?RestoredEntities;
    private Dictionary<SceneInstance,SceneInstance>?RestoredScenes;

    public EntityCommandBuffer Commands{get;}=new();

    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void RegisterDefaultBackendFactory(Func<IWorldBackend>Factory){
        DefaultBackendFactory=Factory??throw new ArgumentNullException(nameof(Factory));
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public TBackend GetOrCreateBackend<TBackend>(Func<TBackend>Factory) where TBackend:class,IWorldBackend{
        if(this.BackendStorage is TBackend Existing){return Existing;}
        var Created=Factory();
        this.BackendStorage=Created;
        return Created;
    }

    private IWorldBackend RequireBackend(){
        if(this.BackendStorage is {}Existing){return Existing;}
        if(DefaultBackendFactory is {}Factory){
            var Created=Factory();
            this.BackendStorage=Created;
            return Created;
        }
        return EmptyWorldBackend.Instance;
    }

    /// <summary>
    /// 生きているEntityかどうか。破棄されたEntityの行には墓石(-1)が書かれ、
    /// slot再利用時にはGenerationが進むため、古いハンドルが別のEntityに化けることは構造的に起こらない。
    /// </summary>
    public bool IsAlive(Entity Entity){
        if((uint)Entity.Index>=(uint)this.EntityArchetypeIndices.Count||Entity.Generation==0){
            return false;
        }
        ref var Row=ref this.EntityArchetypeIndices.GetRefUnchecked(Entity.Index);
        return Row.ArchetypeId!=NoneArchetypeId&&Row.Entity==Entity;
    }

    public void Destroy(Entity Entity)=>this.RequireBackend().Destroy(this,Entity);
    public void PlaybackStructuralChanges(ref State State)=>this.RequireBackend().PlaybackStructuralChanges(this,ref State);
    public bool TryGetComponent<T>(Entity Entity,out T Value) where T:struct=>this.RequireBackend().TryGetComponent(this,Entity,out Value);
    public bool TrySetComponent<T>(Entity Entity,in T Value) where T:struct=>this.RequireBackend().TrySetComponent(this,Entity,in Value);
    public bool IsEntityEnabled(Entity Entity)=>this.RequireBackend().IsEntityEnabled(this,Entity);
    public bool SetEntityEnabled(Entity Entity,bool Enabled)=>this.RequireBackend().SetEntityEnabled(this,Entity,Enabled);
    public bool IsComponentEnabled<T>(Entity Entity) where T:struct=>this.RequireBackend().IsComponentEnabled<T>(this,Entity);
    public bool SetComponentEnabled<T>(Entity Entity,bool Enabled) where T:struct=>this.RequireBackend().SetComponentEnabled<T>(this,Entity,Enabled);

    public Entity Create<T1>(in T1 C1) where T1:struct=>this.RequireBackend().Create(this,in C1);
    public Entity CreateDeferred<T1>(in T1 C1) where T1:struct=>this.RequireBackend().CreateDeferred(this,in C1);
    public Entity CreateDeferred<T1,T2>(in T1 C1,in T2 C2) where T1:struct where T2:struct=>this.RequireBackend().CreateDeferred(this,in C1,in C2);
    public Entity CreateDeferred<T1,T2,T3>(in T1 C1,in T2 C2,in T3 C3) where T1:struct where T2:struct where T3:struct=>this.RequireBackend().CreateDeferred(this,in C1,in C2,in C3);
    public Entity CreateDeferred<T1,T2,T3,T4>(in T1 C1,in T2 C2,in T3 C3,in T4 C4) where T1:struct where T2:struct where T3:struct where T4:struct=>this.RequireBackend().CreateDeferred(this,in C1,in C2,in C3,in C4);
    public Entity CreateDeferred<T1,T2,T3,T4,T5>(in T1 C1,in T2 C2,in T3 C3,in T4 C4,in T5 C5) where T1:struct where T2:struct where T3:struct where T4:struct where T5:struct=>this.RequireBackend().CreateDeferred(this,in C1,in C2,in C3,in C4,in C5);
    public Entity CreateDeferred<T1,T2,T3,T4,T5,T6>(in T1 C1,in T2 C2,in T3 C3,in T4 C4,in T5 C5,in T6 C6) where T1:struct where T2:struct where T3:struct where T4:struct where T5:struct where T6:struct=>this.RequireBackend().CreateDeferred(this,in C1,in C2,in C3,in C4,in C5,in C6);
    public Entity CreateDeferred<T1,T2,T3,T4,T5,T6,T7>(in T1 C1,in T2 C2,in T3 C3,in T4 C4,in T5 C5,in T6 C6,in T7 C7) where T1:struct where T2:struct where T3:struct where T4:struct where T5:struct where T6:struct where T7:struct=>this.RequireBackend().CreateDeferred(this,in C1,in C2,in C3,in C4,in C5,in C6,in C7);
    public Entity CreateDeferred<T1,T2,T3,T4,T5,T6,T7,T8>(in T1 C1,in T2 C2,in T3 C3,in T4 C4,in T5 C5,in T6 C6,in T7 C7,in T8 C8) where T1:struct where T2:struct where T3:struct where T4:struct where T5:struct where T6:struct where T7:struct where T8:struct=>this.RequireBackend().CreateDeferred(this,in C1,in C2,in C3,in C4,in C5,in C6,in C7,in C8);

    public string GetSnapshotSchemaFingerprint()=>this.RequireBackend().SnapshotSchemaFingerprint;
    public byte[]CaptureSnapshot(ulong Tick,string EventHash)=>this.RequireBackend().CaptureSnapshot(this,Tick,EventHash);
    public byte[]UpdateSnapshot(ReadOnlySpan<byte>PreviousArtifact,ulong Tick,string EventHash)=>this.RequireBackend().UpdateSnapshot(this,PreviousArtifact,Tick,EventHash);
    public EcsSnapshotRestoreResult RestoreSnapshot(ReadOnlySpan<byte>Artifact)=>this.RequireBackend().RestoreSnapshot(this,Artifact);
    public EcsSnapshotRestoreResult ApplyPendingSnapshot(EcsSnapshotPending Pending)=>this.RequireBackend().ApplyPendingSnapshot(this,Pending);
    public string ComputeStateHash()=>this.RequireBackend().ComputeStateHash(this);

    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool IsReserved(Entity Entity){
        if((uint)Entity.Index>=(uint)this.EntityArchetypeIndices.Count||Entity.Generation==0){return false;}
        ref var Row=ref this.EntityArchetypeIndices.GetRefUnchecked(Entity.Index);
        return Row.Reserved&&Row.Entity==Entity;
    }

    /// <summary>O(1)で読み取り専用の診断スナップショットを返す。</summary>
    public WorldStatistics GetStatistics()=>new(this.AliveEntityCount,this.EntityArchetypeIndices.Count,this.Commands.Destroys,this.Commands.SceneUnloads,this.Commands.CellUnloads);

    /// <summary>シミュレーションの測定。入れると、生成されたループが時間と要約値を記録する。通常は null。</summary>
    /// <name ja="測定" en="Measurement" es="Medición" zh="测量" ko="측정"/>
    /// <summary xml:lang="en">Simulation measurement. When set, the generated loop records times and hashes. Normally null.</summary>
    /// <summary xml:lang="es">Medición de la simulación. Si se asigna, el bucle generado registra tiempos y hashes. Normalmente es null.</summary>
    /// <summary xml:lang="zh">模拟测量。设置后，生成的循环会记录时间和哈希值。通常为 null。</summary>
    /// <summary xml:lang="ko">시뮬레이션 측정. 넣으면 생성된 루프가 시간과 해시값을 기록합니다. 보통은 null입니다.</summary>
    public SimulationMeasurement?Measurement{get;set;}

    /// <summary>
    /// 後続の生成済み変更クエリで使うため、完了したコンポーネント書き込み境界を記録する。
    /// システムの実行中には呼べない。書き込みの番号はシステムの実行ごとに 1 つなので、途中の番号を基準にすると、同じシステムのその後の書き込みを見落とす。
    /// </summary>
    public ChangeVersion CaptureChangeVersion(){
        if(this.Commands.IsSystemExecuting){
            throw new InvalidOperationException("CaptureChangeVersion is forbidden during system execution: later writes of the running system share its change version and would be missed. Capture it between ticks or frames.");
        }
        return this.LatestChangeVersion;
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public ChangeVersion LatestChangeVersion=>new(this.CurrentChangeVersion);

    /// <summary>新しい番号を割り当てる。生成されたループは、システムを動かす前に実行順で 1 つずつ取る。システムの外からの書き込みは、そのつど取る。</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public ChangeVersion AdvanceChangeVersion(){
        this.CurrentChangeVersion=unchecked(this.CurrentChangeVersion+1);
        if(this.CurrentChangeVersion==0){this.CurrentChangeVersion=1;}
        return new ChangeVersion(this.CurrentChangeVersion);
    }

    /// <summary>位置表と空き番号を要約値に足す。空き番号の順番は、次に作る Entity の番号を決めるので含める。</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void AddEntityLocations(StateHasher Hasher){
        Hasher.Add(this.EntityArchetypeIndices.Count);
        for(var Index=0;Index<this.EntityArchetypeIndices.Count;Index++){
            ref var Row=ref this.EntityArchetypeIndices.GetRefUnchecked(Index);
            Hasher.Add(Row.Entity.Index);
            Hasher.Add((ulong)Row.Entity.Generation);
            Hasher.Add(Row.ArchetypeId);
            Hasher.Add(Row.Index);
            Hasher.Add(Row.SceneSlot);
            Hasher.Add(Row.Reserved);
            Hasher.Add(Row.Cell.IsValid);
            if(Row.Cell.IsValid){Hasher.Add(Row.Cell.ToString());}
            Hasher.Add(Row.Persistent.IsValid);
            if(Row.Persistent.IsValid){Hasher.Add(Row.Persistent.ToString());}
        }
        Hasher.Add(this.FreeEntityIndices.Count);
        for(var Index=0;Index<this.FreeEntityIndices.Count;Index++){Hasher.Add(this.FreeEntityIndices.GetRefUnchecked(Index));}
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public uint GetSnapshotRevision(Entity Entity){
        if(this.IsAlive(Entity)){
            return this.EntityArchetypeIndices.GetRefUnchecked(Entity.Index).SnapshotRevision;
        }
        return 0;
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public Entity AllocateEntity(int ArchetypeId,int ArchetypeIndex){
        this.AssertDirectStructuralMutationAllowed();
        Entity Entity;
        if(this.FreeEntityIndices.TryRemoveLast(out var SlotIndex)){
            ref var Row=ref this.EntityArchetypeIndices.GetRefUnchecked(SlotIndex);
            Entity=Row.Entity;
            Row=new EntityLocation(Entity,ArchetypeId,ArchetypeIndex);
        }else{
            Entity=new Entity(this.EntityArchetypeIndices.Count,1);
            this.EntityArchetypeIndices.Add(new EntityLocation(Entity,ArchetypeId,ArchetypeIndex));
        }
        this.AliveEntityCount=checked(this.AliveEntityCount+1);
        return Entity;
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public Entity ReserveEntity(){
        Entity Entity;
        if(this.FreeEntityIndices.TryRemoveLast(out var SlotIndex)){
            ref var Row=ref this.EntityArchetypeIndices.GetRefUnchecked(SlotIndex);
            Entity=Row.Entity;
            Row=new EntityLocation(Entity,NoneArchetypeId,-1){Reserved=true};
        }else{
            Entity=new Entity(this.EntityArchetypeIndices.Count,1);
            this.EntityArchetypeIndices.Add(new EntityLocation(Entity,NoneArchetypeId,-1){Reserved=true});
        }
        return Entity;
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool ActivateReservedEntity(Entity Entity,int ArchetypeId,int ArchetypeIndex){
        if(!this.IsReserved(Entity)){return false;}
        ref var Row=ref this.EntityArchetypeIndices.GetRefUnchecked(Entity.Index);
        Row.ArchetypeId=ArchetypeId;
        Row.Index=ArchetypeIndex;
        Row.Reserved=false;
        this.AliveEntityCount=checked(this.AliveEntityCount+1);
        return true;
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public void ReleaseEntity(Entity Entity){
        ref var Row=ref this.EntityArchetypeIndices.GetRefUnchecked(Entity.Index);
        if(Row.Persistent.IsValid&&this.PersistentEntities.TryGetValue(Row.Persistent,out var Registered)&&Registered==Entity){
            this.PersistentEntities.Remove(Row.Persistent);
        }
        var NextGeneration=Entity.Generation+1;
        // 読み直した保存の中で別の物を表す番号を、新しい物に渡さない。渡すと、その保存へ続けて書くときに相手を取り違える。
        if(this.RestoredEntities is {}Restored){
            while(NextGeneration!=0&&Restored.ContainsKey(new Entity(Entity.Index,NextGeneration))){
                NextGeneration++;
            }
        }
        Row=new EntityLocation(new Entity(Entity.Index,NextGeneration),NoneArchetypeId,-1);
        this.AliveEntityCount--;
        if(NextGeneration!=0){this.FreeEntityIndices.Add(Entity.Index);}
    }

    /// <summary>System実行中でも安全な破棄。実際の破棄はフレーム末尾に適用される。</summary>
    public bool DestroyDeferred(Entity Entity){
        if(!this.IsAlive(Entity)){return false;}
        this.Commands.Destroy(Entity);
        return true;
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public void AssertDirectStructuralMutationAllowed(){
        if(this.Commands.IsSystemExecuting){
            throw new InvalidOperationException("Direct structural mutation is forbidden during system execution. Queue it through World.Commands.");
        }
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public void BeginSystemExecution()=>this.Commands.BeginSystemExecution();

    [EditorBrowsable(EditorBrowsableState.Never)]
    public void EndSystemExecution()=>this.Commands.EndSystemExecution();

    /// <summary>
    /// 生成された<c>PlaybackStructuralChanges</c>からglobal enqueue orderで呼ばれる非Move command。
    /// <see cref="Destroy"/>は冪等なので二重破棄も安全。
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void PlaybackNonMoveStructuralCommand(in EntityCommand Command){
        switch(Command.Kind){
            case EntityCommandKind.Destroy:this.Destroy(Command.Entity);break;
            case EntityCommandKind.SceneBegin:this.SceneInstances.Activate(Command.Scene);break;
            case EntityCommandKind.SceneAttach:this.AttachToScene(Command.Scene,Command.Entity);break;
            case EntityCommandKind.SceneEnd:this.EndSceneInstance(Command.Scene,Command.Entity);break;
            case EntityCommandKind.SceneUnload:this.UnloadScene(Command.Scene);break;
            case EntityCommandKind.CellUnload:this.UnloadCell(Command.Cell);break;
            default:throw new ArgumentOutOfRangeException(nameof(Command));
        }
    }
}
