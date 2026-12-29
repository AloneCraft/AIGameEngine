using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CSharpGameEngine.Contracts;

namespace CSharpGameEngine.Entities;

public interface ISystem {
}

/// <summary><see cref="State"/>インスタンスを所有する実行ホストを制御する。</summary>
public enum EngineExecutionMode {
    Runtime,
    EditorPreview,
}

public interface IArchetype {
}

public readonly record struct Entity(int Index,uint Generation) {
    public Entity(int Index):this(Index,1){}
    public int Id=>this.Index;
}

/// <summary>生成されたコンポーネント変更クエリを呼び出し側から参照するトークン。</summary>
public readonly record struct ChangeVersion(uint Value) {
    public bool IsNewerThan(ChangeVersion Baseline){
        var Difference=unchecked(this.Value-Baseline.Value);
        return Difference!=0&&Difference<0x80000000u;
    }
}

public readonly record struct WorldStatistics(int AliveEntityCount,int EntitySlotCount,int PendingDestroyCount,int PendingSceneUnloadCount,int PendingCellUnloadCount=0);

internal enum EntityCommandKind:byte {
    Create,
    Move,
    Destroy,
    SceneBegin,
    SceneAttach,
    SceneEnd,
    SceneUnload,
    CellUnload,
}

internal readonly record struct EntityCommand(EntityCommandKind Kind,int MoveIndex,Entity Entity,SceneInstance Scene,WorldCellId Cell);

/// <summary>World内の構造変更コマンドを一元的に順序付けるストリーム。</summary>
public sealed class EntityCommandBuffer {
    private readonly ChunkBuffer<EntityCommand>Items=new();
    private int PendingDestroyCount;
    private int PendingSceneUnloadCount;
    private int PendingCellUnloadCount;
    private int SystemExecutionDepth;
    internal int Count=>this.Items.Count;
    internal bool IsSystemExecuting=>this.SystemExecutionDepth>0;
    internal int Destroys=>this.PendingDestroyCount;
    internal int SceneUnloads=>this.PendingSceneUnloadCount;
    internal int CellUnloads=>this.PendingCellUnloadCount;
    public void Destroy(Entity Entity){
        this.Items.Add(new(EntityCommandKind.Destroy,-1,Entity,default,default));
        this.PendingDestroyCount=checked(this.PendingDestroyCount+1);
    }
    public void UnloadScene(SceneInstance Scene){
        this.Items.Add(new(EntityCommandKind.SceneUnload,-1,default,Scene,default));
        this.PendingSceneUnloadCount=checked(this.PendingSceneUnloadCount+1);
    }
    public void UnloadCell(WorldCellId Cell){
        if(!Cell.IsValid){ throw new ArgumentException("A valid world-cell ID is required.",nameof(Cell)); }
        this.Items.Add(new(EntityCommandKind.CellUnload,-1,default,default,Cell));
        this.PendingCellUnloadCount=checked(this.PendingCellUnloadCount+1);
    }
    internal void Create(int MoveIndex)=>this.Items.Add(new(EntityCommandKind.Create,MoveIndex,default,default,default));
    internal void Move(int MoveIndex)=>this.Items.Add(new(EntityCommandKind.Move,MoveIndex,default,default,default));
    internal void BeginScene(SceneInstance Scene)=>this.Items.Add(new(EntityCommandKind.SceneBegin,-1,default,Scene,default));
    internal void AttachScene(SceneInstance Scene,Entity Entity)=>this.Items.Add(new(EntityCommandKind.SceneAttach,-1,Entity,Scene,default));
    internal void EndScene(SceneInstance Scene,Entity Root)=>this.Items.Add(new(EntityCommandKind.SceneEnd,-1,Root,Scene,default));
    internal ref EntityCommand GetRefUnchecked(int Index)=>ref this.Items.GetRefUnchecked(Index);
    internal void BeginSystemExecution()=>this.SystemExecutionDepth=checked(this.SystemExecutionDepth+1);
    internal void EndSystemExecution(){
        if(this.SystemExecutionDepth<=0){ throw new InvalidOperationException("System execution is not active."); }
        this.SystemExecutionDepth--;
    }
    internal void CompletePlayback(){
        this.Items.Clear();
        this.PendingDestroyCount=0;
        this.PendingSceneUnloadCount=0;
        this.PendingCellUnloadCount=0;
    }
}

internal struct EntityLocation(Entity Entity,Archetype Archetype,int Index) {
    internal Entity Entity=Entity;
    internal Archetype Archetype=Archetype;
    internal int Index=Index;
    internal int SceneSlot=-1;
    internal WorldCellId Cell;
    internal PersistentEntityId Persistent;
    internal uint SnapshotRevision;
    internal bool Reserved;
}

internal sealed class WorldRuntimeState {
    internal int AliveEntityCount;
    internal uint ChangeVersion;
    internal SimulationMeasurement?Measurement;
    /// <summary>最後に読み直した保存の番号のうち、この World では別の番号になった物。</summary>
    internal Dictionary<Entity,Entity>?RestoredEntities;
    internal Dictionary<SceneInstance,SceneInstance>?RestoredScenes;
}

/// <summary>1つのECS Worldのストレージ位置を所有し、State値をコピーしても可変Worldの状態が分岐しないようにする。</summary>
public sealed class WorldOwner:IDisposable {
    private World Value;
    private bool Disposed;
    public WorldOwner(){ this.Value=new World(); }
    public WorldOwner(World World){ this.Value=World; }
    public ref World World {
        get {
            ObjectDisposedException.ThrowIf(this.Disposed,this);
            return ref this.Value;
        }
    }
    public State CreateState()=>new(this);
    public void Dispose(){
        if(this.Disposed){ return; }
        this.Disposed=true;
        this.Value=default;
    }
}

public partial struct State {
    private readonly WorldOwner Owner;

    public State(World World){
        this.Owner=new(World);
        this.Timing=SimulationTiming.Default;
        this.PlaybackState=SimulationPlaybackState.Running;
    }

    internal State(WorldOwner Owner){
        this.Owner=Owner??throw new ArgumentNullException(nameof(Owner));
        this.Timing=SimulationTiming.Default;
        this.PlaybackState=SimulationPlaybackState.Running;
    }

    public bool Enabled { get; set;}
    public SimulationTiming Timing { get;internal set; }
    public SimulationPlaybackState PlaybackState { get;private set; }
    /// <summary>開いている画面が、ゲームを止めているか。<c>UiScreen</c> から毎フレーム求め直すので、保存しない。</summary>
    /// <remarks><see cref="PlaybackState"/> とは混ぜない。画面を閉じた時に、ゲームや Studio が止めた分まで動き出すのを防ぐため。</remarks>
    internal bool IsHeldByScreen { get;set; }
    /// <summary>時計に合わせてティックを進めるか。</summary>
    internal readonly bool IsSimulationAdvancing=>this.PlaybackState==SimulationPlaybackState.Running&&!this.IsHeldByScreen;
    public float InterpolationAlpha { get;internal set; }
    private int PendingSimulationSteps;
    private long LastFrameTimestamp;
    public readonly ulong FixedTick=>this.Timing.Tick;
    public readonly int FixedTickRate=>this.Timing.TickRate;
    /// <summary>ADR-0072：前フレームからの実時間（秒）。フレーム内のシステム実行前に、生成されたループが設定する。</summary>
    public float FrameDeltaSeconds { get;internal set; }
    /// <summary>ADR-0072：固定シミュレーションティック1回分の時間（秒）。</summary>
    public readonly float FixedDeltaSeconds=>1f/this.FixedTickRate;
    /// <summary>呼び出し側（ゲームループ。固定ティックスケジューラーと同じカウンターを使う）が計測したフレーム。</summary>
    internal void SetFrameDelta(long ElapsedCounter,long CounterFrequency){
        if(CounterFrequency>0&&ElapsedCounter>0){
            this.FrameDeltaSeconds=(float)ElapsedCounter/CounterFrequency;
        }else{
            this.FrameDeltaSeconds=0f;
        }
        this.LastFrameTimestamp=System.Diagnostics.Stopwatch.GetTimestamp();
    }
    /// <summary>前フレームからの経過時間で計測するフレーム（エディターが独自のクロックで駆動するエディターフレーム）。最初の値は0。</summary>
    internal void MeasureFrameDelta(){
        var Now=System.Diagnostics.Stopwatch.GetTimestamp();
        if(this.LastFrameTimestamp==0){
            this.FrameDeltaSeconds=0f;
        }else{
            this.FrameDeltaSeconds=(float)(Now-this.LastFrameTimestamp)/System.Diagnostics.Stopwatch.Frequency;
        }
        this.LastFrameTimestamp=Now;
    }
    public readonly SystemPhase Phase=>this.Timing.Phase;

    public void SetSimulationTiming(ulong Tick,int TickRate,SystemPhase Phase){
        if(TickRate<=0){ throw new ArgumentOutOfRangeException(nameof(TickRate)); }
        this.Timing=new SimulationTiming(Tick,TickRate,Phase);
    }
    public void PauseSimulation(){
        this.PlaybackState=SimulationPlaybackState.Paused;
        this.PendingSimulationSteps=0;
    }
    public void ResumeSimulation(){
        this.PlaybackState=SimulationPlaybackState.Running;
        this.PendingSimulationSteps=0;
    }
    public void StepSimulation(){
        this.PlaybackState=SimulationPlaybackState.Paused;
        this.PendingSimulationSteps=checked(this.PendingSimulationSteps+1);
    }
    internal bool TryConsumeSimulationStep(){
        if(this.PlaybackState!=SimulationPlaybackState.Paused||this.PendingSimulationSteps<=0){
            return false;
        }
        this.PendingSimulationSteps--;
        return true;
    }
    /// <summary>ホストモードを取得または設定する。ユーザー作成のStateではRuntimeが安全な既定値。</summary>
    public EngineExecutionMode ExecutionMode { get; set; }

    public readonly bool IsEditorPreview => this.ExecutionMode==EngineExecutionMode.EditorPreview;

    public readonly ref World World=>ref this.Owner.World;
    /// <summary>並列の仕事が World を読むときの入口。<c>ref</c> はスレッドをまたいで持てない。</summary>
    internal readonly WorldOwner WorldOwner=>this.Owner;
}

[StructLayout(LayoutKind.Auto)]
// 部品の組み合わせの数だけ大きくなる構造体（見本のゲームで約 2.8 KB）。補助のメソッドには in で渡す。値で渡すと呼ぶ側のスタックが膨らみ、Android の AOT が止まることがある。
public partial struct World {
    /// <summary>
    /// Entityの位置表。行番号がそのまま<see cref="Entity.Id"/>であり、<b>ここではswap-backしない</b>
    /// (swap-backするのはArchetypeのSoA列の側で、その結果は<c>Index</c>の更新として反映される)。
    /// <c>SceneSlot</c>はこのEntityを生成した<see cref="SceneInstance"/>のスロット番号で、
    /// どのSceneにも属さないEntityは-1(ADR-0040)。<b>Component構成に一切影響しない</b>のが要点で、
    /// 所有権をComponentとして持たせるとあらゆる構成が「Scene所属版/非所属版」の2倍に増えてしまう。
    /// </summary>
    internal readonly ChunkBuffer<EntityLocation>EntityArchetypeIndices=new();
    internal readonly ChunkBuffer<int>FreeEntityIndices=new();
    private readonly WorldRuntimeState RuntimeState=new();

    internal readonly SceneInstanceTable SceneInstances=new();
    private readonly Dictionary<ulong,int>SceneOrdinals=new();
    private readonly Dictionary<WorldCellId,ChunkBuffer<Entity>>CellEntities=new();

    /// <summary>
    /// ADR-0078／M0113：このWorldにおける、次のシーン定義インスタンスの序数（最初は0、その後は生成順に1、2、…）。
    /// 生成された<c>Instantiate</c>で序数を使うと、2つ目以降のシーンインスタンスの物理安定IDが最初のものと異なる
    ///（<see cref="SceneStableIds.ForInstance"/>）。最初のインスタンスは定義そのもののIDを維持する。
    /// </summary>
    public int TakeSceneOrdinal(ulong SceneKey){
        this.SceneOrdinals.TryGetValue(SceneKey,out var Ordinal);
        this.SceneOrdinals[SceneKey]=Ordinal+1;
        return Ordinal;
    }
    private readonly Dictionary<PersistentEntityId,Entity>PersistentEntities=new();
    public EntityCommandBuffer Commands{get;}=new();

    /// <summary>
    /// System実行中に積まれた破棄要求。<see cref="ChunkList{T}"/>のrefを無効化しないよう、
    /// 適用はフレーム末尾の<c>PlaybackStructuralChanges</c>まで遅延する。
    /// </summary>
    /// <summary>
    /// 生きているEntityかどうか。破棄されたEntityの行には<see cref="Archetype"/>の墓石が書かれ、
    /// slot再利用時にはGenerationが進むため、古いハンドルが別のEntityに化けることは構造的に起こらない。
    /// </summary>
    public readonly bool IsAlive(Entity Entity){
        if((uint)Entity.Index>=(uint)this.EntityArchetypeIndices.Count||Entity.Generation==0){
            return false;
        }

        ref var Row=ref this.EntityArchetypeIndices.GetRefUnchecked(Entity.Index);
        return Row.Archetype!=Archetype.None&&Row.Entity==Entity;
    }

    /// <summary>
    /// 部品ごとの重載は生成器が作る。生成器自身がコードを調べるときは、まだ重載がないので、これで型を決める。
    /// 重載がある型ではそちらが選ばれ、ここへ来るのは、どのシステムもシーンも使わない型だけである。
    /// </summary>
    [Obsolete("No system or scene uses this component type, so the World does not store it.",error:true)]
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public readonly bool TryGetComponent<T>(Entity Entity,out T Value) where T:struct{
        Value=default;
        return false;
    }

    internal bool IsReserved(Entity Entity){
        if((uint)Entity.Index>=(uint)this.EntityArchetypeIndices.Count||Entity.Generation==0){ return false; }
        ref var Row=ref this.EntityArchetypeIndices.GetRefUnchecked(Entity.Index);
        return Row.Reserved&&Row.Entity==Entity;
    }

    /// <summary>O(1)で読み取り専用の診断スナップショットを返す。</summary>
    public WorldStatistics GetStatistics()=>new(this.RuntimeState.AliveEntityCount,this.EntityArchetypeIndices.Count,this.Commands.Destroys,this.Commands.SceneUnloads,this.Commands.CellUnloads);

    /// <summary>シミュレーションの測定。入れると、生成されたループが時間と要約値を記録する。通常は null。</summary>
    public SimulationMeasurement?Measurement{ readonly get=>this.RuntimeState.Measurement; set=>this.RuntimeState.Measurement=value; }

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

    internal ChangeVersion LatestChangeVersion=>new(this.RuntimeState.ChangeVersion);

    /// <summary>新しい番号を割り当てる。生成されたループは、システムを動かす前に実行順で 1 つずつ取る。システムの外からの書き込みは、そのつど取る。</summary>
    internal ChangeVersion AdvanceChangeVersion(){
        this.RuntimeState.ChangeVersion=unchecked(this.RuntimeState.ChangeVersion+1);
        if(this.RuntimeState.ChangeVersion==0){ this.RuntimeState.ChangeVersion=1; }
        return new ChangeVersion(this.RuntimeState.ChangeVersion);
    }

    /// <summary>位置表と空き番号を要約値に足す。空き番号の順番は、次に作る Entity の番号を決めるので含める。</summary>
    internal void AddEntityLocations(StateHasher Hasher){
        Hasher.Add(this.EntityArchetypeIndices.Count);
        for(var Index=0;Index<this.EntityArchetypeIndices.Count;Index++){
            ref var Row=ref this.EntityArchetypeIndices.GetRefUnchecked(Index);
            Hasher.Add(Row.Entity.Index);
            Hasher.Add((ulong)Row.Entity.Generation);
            Hasher.Add((int)Row.Archetype);
            Hasher.Add(Row.Index);
            Hasher.Add(Row.SceneSlot);
            Hasher.Add(Row.Reserved);
            Hasher.Add(Row.Cell.IsValid);
            if(Row.Cell.IsValid){ Hasher.Add(Row.Cell.ToString()); }
            Hasher.Add(Row.Persistent.IsValid);
            if(Row.Persistent.IsValid){ Hasher.Add(Row.Persistent.ToString()); }
        }
        Hasher.Add(this.FreeEntityIndices.Count);
        for(var Index=0;Index<this.FreeEntityIndices.Count;Index++){ Hasher.Add(this.FreeEntityIndices.GetRefUnchecked(Index)); }
    }

    internal uint GetSnapshotRevision(Entity Entity)=>this.IsAlive(Entity)
        ?this.EntityArchetypeIndices.GetRefUnchecked(Entity.Index).SnapshotRevision:0;

    internal Entity AllocateEntity(Archetype Archetype,int ArchetypeIndex){
        this.AssertDirectStructuralMutationAllowed();
        Entity Entity;
        if(this.FreeEntityIndices.TryRemoveLast(out var SlotIndex)){
            ref var Row=ref this.EntityArchetypeIndices.GetRefUnchecked(SlotIndex);
            Entity=Row.Entity;
            Row=new EntityLocation(Entity,Archetype,ArchetypeIndex);
        } else {
            Entity=new Entity(this.EntityArchetypeIndices.Count,1);
            this.EntityArchetypeIndices.Add(new EntityLocation(Entity,Archetype,ArchetypeIndex));
        }
        this.RuntimeState.AliveEntityCount=checked(this.RuntimeState.AliveEntityCount+1);
        return Entity;
    }

    internal Entity ReserveEntity(){
        Entity Entity;
        if(this.FreeEntityIndices.TryRemoveLast(out var SlotIndex)){
            ref var Row=ref this.EntityArchetypeIndices.GetRefUnchecked(SlotIndex);
            Entity=Row.Entity;
            Row=new EntityLocation(Entity,Archetype.None,-1){ Reserved=true };
        } else {
            Entity=new Entity(this.EntityArchetypeIndices.Count,1);
            this.EntityArchetypeIndices.Add(new EntityLocation(Entity,Archetype.None,-1){ Reserved=true });
        }
        return Entity;
    }

    internal bool ActivateReservedEntity(Entity Entity,Archetype Archetype,int ArchetypeIndex){
        if(!this.IsReserved(Entity)){ return false; }
        ref var Row=ref this.EntityArchetypeIndices.GetRefUnchecked(Entity.Index);
        Row.Archetype=Archetype;
        Row.Index=ArchetypeIndex;
        Row.Reserved=false;
        this.RuntimeState.AliveEntityCount=checked(this.RuntimeState.AliveEntityCount+1);
        return true;
    }

    internal void ReleaseEntity(Entity Entity){
        ref var Row=ref this.EntityArchetypeIndices.GetRefUnchecked(Entity.Index);
        if(Row.Persistent.IsValid&&this.PersistentEntities.TryGetValue(Row.Persistent,out var Registered)&&Registered==Entity){
            this.PersistentEntities.Remove(Row.Persistent);
        }
        var NextGeneration=Entity.Generation+1;
        // 読み直した保存の中で別の物を表す番号を、新しい物に渡さない。渡すと、その保存へ続けて書くときに相手を取り違える。
        if(this.RuntimeState.RestoredEntities is { }Restored){
            while(NextGeneration!=0&&Restored.ContainsKey(new Entity(Entity.Index,NextGeneration))){
                NextGeneration++;
            }
        }
        Row=new EntityLocation(new Entity(Entity.Index,NextGeneration),Archetype.None,-1);
        this.RuntimeState.AliveEntityCount--;
        if(NextGeneration!=0){ this.FreeEntityIndices.Add(Entity.Index); }
    }

    /// <summary>System実行中でも安全な破棄。実際の破棄はフレーム末尾に適用される。</summary>
    public bool DestroyDeferred(Entity Entity,ref State State){
        if(!this.IsAlive(Entity)){ return false; }
        this.Commands.Destroy(Entity);
        return true;
    }

    internal void AssertDirectStructuralMutationAllowed(){
        if(this.Commands.IsSystemExecuting){
            throw new InvalidOperationException("Direct structural mutation is forbidden during system execution. Queue it through World.Commands.");
        }
    }

    internal void BeginSystemExecution()=>this.Commands.BeginSystemExecution();

    internal void EndSystemExecution()=>this.Commands.EndSystemExecution();

    /// <summary>新しいSceneインスタンスを確保する。生成された<c>Instantiate</c>だけが呼ぶ。</summary>
    public SceneInstance BeginSceneInstance()=>this.BeginSceneInstance(null);

    public SceneInstance BeginSceneInstance(string? Definition){
        this.AssertDirectStructuralMutationAllowed();
        return this.SceneInstances.Allocate(Definition:Definition);
    }

    public SceneInstance BeginSceneInstanceDeferred()=>this.BeginSceneInstanceDeferred(null);

    public SceneInstance BeginSceneInstanceDeferred(string? Definition){
        var Instance=this.SceneInstances.Allocate(Active:false,Definition:Definition);
        this.Commands.BeginScene(Instance);
        return Instance;
    }

    /// <summary>
    /// 生成済みのEntityをSceneへ帰属させ、<b>そのまま返す</b>(生成コードが
    /// <c>World.AttachToScene(Instance, ArchetypeNN.Create(...))</c>と入れ子で書けるようにするため)。
    /// ゲームプレイが実行時に作ったEntityを後からSceneへ加えることもできる。
    /// </summary>
    public Entity AttachToScene(SceneInstance Instance,Entity Entity){
        this.AssertDirectStructuralMutationAllowed();
        if(this.SceneInstances.Resolve(Instance) is not { } Slot||!this.IsAlive(Entity)){
            return Entity;
        }

        ref var Location=ref this.EntityArchetypeIndices.GetRefUnchecked(Entity.Id);
        Location.Cell=default;
        Location.SceneSlot=Instance.Slot;
        Slot.Entities.Add(Entity);
        return Entity;
    }

    public Entity AttachToSceneDeferred(SceneInstance Instance,Entity Entity){
        if(this.SceneInstances.ResolvePending(Instance)is null||(!this.IsAlive(Entity)&&!this.IsReserved(Entity))){
            throw new InvalidOperationException("A deferred scene attachment requires matching pending handles.");
        }
        this.Commands.AttachScene(Instance,Entity);
        return Entity;
    }

    public void EndSceneInstance(SceneInstance Instance,Entity Root){
        this.AssertDirectStructuralMutationAllowed();
        if(this.SceneInstances.Resolve(Instance) is { } Slot){
            Slot.Root=Root;
        }
    }

    public void EndSceneInstanceDeferred(SceneInstance Instance,Entity Root){
        if(this.SceneInstances.ResolvePending(Instance)is null||(!this.IsAlive(Root)&&!this.IsReserved(Root))){
            throw new InvalidOperationException("A deferred scene root requires matching pending handles.");
        }
        this.Commands.EndScene(Instance,Root);
    }

    public bool IsSceneAlive(SceneInstance Instance){
        return this.SceneInstances.Resolve(Instance) is not null;
    }

    public Entity GetSceneRoot(SceneInstance Instance){
        return this.SceneInstances.Resolve(Instance) is { } Slot?Slot.Root:default;
    }

    /// <summary>
    /// このシーンインスタンスが追加したエンティティを、追加順で並べた一覧。
    /// 生成されたシーンではノード順（先行順：ノード、続いてその子ノード）となるため、インデックスNはシーンのN番目のノードを指す。
    /// </summary>
    public Entity[]GetSceneEntities(SceneInstance Instance){
        if(this.SceneInstances.Resolve(Instance) is not { } Slot){
            return [];
        }
        var Entities=new Entity[Slot.Entities.Count];
        for(var Index=0;Index<Entities.Length;Index++){
            Entities[Index]=Slot.Entities.GetRefUnchecked(Index);
        }
        return Entities;
    }

    /// <summary>このEntityを生成したScene。Scene直属でなければ<see cref="SceneInstance.None"/>。</summary>
    public SceneInstance GetOwningScene(Entity Entity){
        if(!this.IsAlive(Entity)){
            return SceneInstance.None;
        }

        return this.SceneInstances.ToInstance(this.EntityArchetypeIndices.GetRefUnchecked(Entity.Id).SceneSlot);
    }

    /// <summary>生成された Scene の定義名。手動のインスタンスや所有元のない Entity は null。</summary>
    public string? GetOwningSceneDefinition(Entity Entity)=>this.SceneInstances.Resolve(this.GetOwningScene(Entity))?.Definition;

    /// <summary>
    /// このSceneが生成したEntityだけを破棄する。<b>System実行中に呼んではならない</b> —
    /// swap-backが現在の<c>ref</c>を無効化するため。System内からは
    /// <see cref="UnloadSceneDeferred"/>を使うこと(実行中かどうかを知る手段が無いのでアサートは置けない)。
    /// </summary>
    public void UnloadScene(SceneInstance Instance){
        this.AssertDirectStructuralMutationAllowed();
        if(this.SceneInstances.Resolve(Instance) is not { } Slot){
            return;
        }

        for(var Index=Slot.Entities.Count-1;Index>=0;Index--){
            var Owned=Slot.Entities.GetRefUnchecked(Index);

            // 所有権は位置表のSceneSlotが正であり、この一覧は追記のみの記録にすぎない。別のSceneへ
            // 付け替えられたEntityは古い側の一覧にも残るため、現在の所有者が自分であることを確認してから
            // 破棄する(この確認が無いと、付け替え元のUnloadで新しいSceneのEntityを巻き添えに壊す)。
            if(this.IsAlive(Owned)&&this.EntityArchetypeIndices.GetRefUnchecked(Owned.Id).SceneSlot==Instance.Slot){
                this.Destroy(Owned);
            }
        }

        this.SceneInstances.Free(Instance);
    }

    public bool UnloadSceneDeferred(SceneInstance Instance,ref State State){
        this.Commands.UnloadScene(Instance);
        return true;
    }

    /// <summary>実行中のエンティティに、セルの排他的な所有権と安定IDを割り当てる。</summary>
    public Entity AttachToCell(WorldCellId Cell,PersistentEntityId Persistent,Entity Entity){
        this.AssertDirectStructuralMutationAllowed();
        if(!Cell.IsValid){ throw new ArgumentException("A valid world-cell ID is required.",nameof(Cell)); }
        if(!Persistent.IsValid){ throw new ArgumentException("A valid persistent entity ID is required.",nameof(Persistent)); }
        if(!this.IsAlive(Entity)){ throw new InvalidOperationException("A stale entity cannot be attached to a world cell."); }
        ref var Location=ref this.EntityArchetypeIndices.GetRefUnchecked(Entity.Id);
        if(Location.Persistent.IsValid&&Location.Persistent!=Persistent){
            throw new InvalidOperationException("A live entity cannot change its persistent identity.");
        }
        if(this.PersistentEntities.TryGetValue(Persistent,out var Existing)&&Existing!=Entity&&this.IsAlive(Existing)){
            throw new InvalidOperationException("The persistent entity ID already belongs to another live entity.");
        }
        if(Location.Cell==Cell&&Location.Persistent==Persistent){ return Entity; }
        if(!this.CellEntities.TryGetValue(Cell,out var Owned)){
            Owned=new ChunkBuffer<Entity>();
            this.CellEntities.Add(Cell,Owned);
        }
        Location.SceneSlot=-1;
        Location.Cell=Cell;
        Location.Persistent=Persistent;
        this.PersistentEntities[Persistent]=Entity;
        Owned.Add(Entity);
        return Entity;
    }

    public WorldCellId GetOwningCell(Entity Entity)=>this.IsAlive(Entity)?this.EntityArchetypeIndices.GetRefUnchecked(Entity.Id).Cell:default;

    public PersistentEntityId GetPersistentEntityId(Entity Entity)=>this.IsAlive(Entity)?this.EntityArchetypeIndices.GetRefUnchecked(Entity.Id).Persistent:default;

    public bool TryResolve(PersistentEntityId Persistent,out Entity Entity){
        if(Persistent.IsValid&&this.PersistentEntities.TryGetValue(Persistent,out Entity)&&this.IsAlive(Entity)){
            return true;
        }
        Entity=default;
        return false;
    }

    public bool HasOwnedCell(WorldCellId Cell)=>Cell.IsValid&&this.CellEntities.ContainsKey(Cell);

    public bool CanAttachToCell(WorldCellId Cell,PersistentEntityId Persistent){
        if(!Cell.IsValid||!Persistent.IsValid){ return false; }
        return !this.PersistentEntities.TryGetValue(Persistent,out var Existing)||!this.IsAlive(Existing);
    }

    public bool UnloadCell(WorldCellId Cell){
        this.AssertDirectStructuralMutationAllowed();
        if(!this.CellEntities.TryGetValue(Cell,out var Owned)){ return false; }
        for(var Index=Owned.Count-1;Index>=0;Index--){
            var Entity=Owned.GetRefUnchecked(Index);
            if(this.IsAlive(Entity)&&this.EntityArchetypeIndices.GetRefUnchecked(Entity.Id).Cell==Cell){
                this.Destroy(Entity);
            }
        }
        this.CellEntities.Remove(Cell);
        return true;
    }

    /// <summary>
    /// Scene定義からRuntimeのEntity群を構築する唯一の公開API。
    /// <c>new MainScene()</c>は行われず(SGが生成partialへprivateコンストラクターを出す)、
    /// Scene DSL自体も実行されない — 生成された<c>Instantiate</c>が
    /// <c>ArchetypeNN.Create</c>を直接呼ぶだけである。
    /// </summary>
    public SceneInstance InstantiateScene<TScene>()where TScene:ISceneDefinition{
        return TScene.Instantiate(ref this);
    }

    public SceneInstance InstantiateSceneDeferred<TScene>()where TScene:ISceneDefinition{
        return TScene.InstantiateDeferred(ref this);
    }

    public void InstantiateCell<TScene>(WorldCellId Cell)where TScene:ISceneDefinition{
        TScene.InstantiateCell(ref this,Cell);
    }

    /// <summary>
    /// 生成された<c>PlaybackStructuralChanges</c>からglobal enqueue orderで呼ばれる非Move command。
    /// <see cref="Destroy"/>は冪等なので二重破棄も安全。
    /// </summary>
    internal void PlaybackNonMoveStructuralCommand(in EntityCommand Command){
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

/// <summary>SoA列を分ける単位。すべての列で同じ。</summary>
internal static class ChunkLayout {
    internal const int Shift=12;
    internal const int Size=1<<Shift;
}

/// <summary>
/// 変更番号の列。行ごとの番号に加えて、チャンクごとに「最後に変わった番号」を持つ。
/// システムの間で取った番号と比べると、チャンクの番号が新しくなければ、中の行もすべて新しくない。そのため行を見ずに飛ばせる。
/// システムの実行中に <c>SetComponentEnabled</c> などを呼ぶと、行の番号がチャンクの番号より新しくなることはある。どちらもそのシステムより前の境界より新しいので、結果は変わらない。
/// </summary>
internal sealed class ChangeVersionColumn {
    private readonly ChunkList<ChangeVersion>Rows=new();
    private ChangeVersion[]Chunks=[];

    internal void EnsureCapacity(int RequiredCount){
        this.Rows.EnsureCapacity(RequiredCount);
        var Required=(RequiredCount+ChunkLayout.Size-1)>>ChunkLayout.Shift;
        if(Required>this.Chunks.Length){ Array.Resize(ref this.Chunks,Math.Max(Required,this.Chunks.Length*2)); }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ChangeVersion GetUnchecked(int Index)=>this.Rows.GetRefUnchecked(Index);

    /// <summary>行を書き換えたことを記録する。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void MarkUnchecked(int Index,ChangeVersion Version){
        this.Rows.GetRefUnchecked(Index)=Version;
        // 同じチャンクを複数のスレッドが受け持つ。毎行書くと、同じキャッシュ行を取り合って並列にした効果が消える。
        ref var Chunk=ref this.Chunks[Index>>ChunkLayout.Shift];
        if(Chunk.Value!=Version.Value){ Chunk=Version; }
    }

    /// <summary>削除で空いた行へ別の行を移す。移った行の方が新しければ、移った先のチャンクの番号も進める。新しさは <paramref name="Latest"/> からの古さで比べるので、番号が一巡しても取り違えない。</summary>
    internal void MoveUnchecked(int From,int To,ChangeVersion Latest){
        var Version=this.Rows.GetRefUnchecked(From);
        this.Rows.GetRefUnchecked(To)=Version;
        ref var Chunk=ref this.Chunks[To>>ChunkLayout.Shift];
        if(unchecked(Latest.Value-Version.Value)<unchecked(Latest.Value-Chunk.Value)){ Chunk=Version; }
    }

    /// <summary>2 つの行を入れ替える。どちらのチャンクも、入ってきた行より古くならない。</summary>
    internal void SwapUnchecked(int First,int Second,ChangeVersion Latest){
        var Version=this.Rows.GetRefUnchecked(First);
        this.MoveUnchecked(Second,First,Latest);
        this.Rows.GetRefUnchecked(Second)=Version;
        this.MoveUnchecked(Second,Second,Latest);
    }

    internal bool IsChunkNewerThan(int Chunk,ChangeVersion Since)=>this.Chunks[Chunk].IsNewerThan(Since);
}

/// <summary>SoA列の物理ストレージ。論理長は所有者が管理する。</summary>
public sealed class ChunkList<T>{
    private const int ChunkShift=ChunkLayout.Shift;
    private const int ChunkSize=ChunkLayout.Size;
    private const int ChunkMask=ChunkSize-1;

    private T[][]Chunks=[];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void EnsureCapacity(int RequiredCount){
        Debug.Assert(RequiredCount>=0,"CGE-ECS-UNCHECKED-001: requiredCount must be non-negative; remove this assertion after hot-path validation.");

        if(RequiredCount==0){
            return;
        }

        var ChunkIndex=(RequiredCount-1) >> ChunkShift;

        if(ChunkIndex>=this.Chunks.Length){
            var Length=this.Chunks.Length==0?1:this.Chunks.Length;
            while(Length<=ChunkIndex){
                Length<<=1;
            }

            Array.Resize(ref this.Chunks,Length);
        }

        if(this.Chunks[ChunkIndex]is null){
            this.Chunks[ChunkIndex]=new T[ChunkSize];
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ref T GetRefUnchecked(int Index){
        return ref this.Chunks[Index >> ChunkShift][Index&ChunkMask];
    }

    internal void SwapUnchecked(int First,int Second)=>
        (this.GetRefUnchecked(First),this.GetRefUnchecked(Second))=(this.GetRefUnchecked(Second),this.GetRefUnchecked(First));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ClearAtUnchecked(int Index){
        if(RuntimeHelpers.IsReferenceOrContainsReferences<T>()){
            this.GetRefUnchecked(Index)=default!;
        }
    }
}

/// <summary>位置表・構造変更キュー用の論理長を持つ内部バッファ。</summary>
internal sealed class ChunkBuffer<T>{
    private readonly ChunkList<T>Items=new();

    internal int Count { get;private set;}

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Add(T Item){
        var Index=this.Count;
        this.Items.EnsureCapacity(Index+1);
        this.Items.GetRefUnchecked(Index)=Item;
        this.Count=Index+1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ref T GetRefUnchecked(int Index){
        Debug.Assert((uint)Index<(uint)this.Count,"CGE-ECS-UNCHECKED-002: buffer index must be valid; remove this assertion after hot-path validation.");
        return ref this.Items.GetRefUnchecked(Index);
    }

    internal void Clear(){
        if(RuntimeHelpers.IsReferenceOrContainsReferences<T>()){
            for(var Index=0;Index<this.Count;Index++){
                this.Items.ClearAtUnchecked(Index);
            }
        }

        this.Count=0;
    }

    internal bool TryRemoveLast(out T Item){
        if(this.Count==0){ Item=default!;return false; }
        var Index=--this.Count;
        Item=this.Items.GetRefUnchecked(Index);
        this.Items.ClearAtUnchecked(Index);
        return true;
    }
}
