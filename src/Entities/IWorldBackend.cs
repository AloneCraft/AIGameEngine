using System.ComponentModel;
using CSharpGameEngine.Contracts;

namespace CSharpGameEngine.Entities;

/// <summary>
/// 生成されたゲーム／テスト固有の Archetype ストレージ・構造変更再生・スナップショット・空間同期を
/// <see cref="World"/> クラスへ接続するためのバックエンド契約。
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IWorldBackend {
    void Destroy(World World,Entity Entity);
    void PlaybackStructuralChanges(World World,ref State State);
    bool TryGetComponent<T>(World World,Entity Entity,out T Value) where T:struct;
    bool TrySetComponent<T>(World World,Entity Entity,in T Value) where T:struct;
    bool IsEntityEnabled(World World,Entity Entity);
    bool SetEntityEnabled(World World,Entity Entity,bool Enabled);
    bool IsComponentEnabled<T>(World World,Entity Entity) where T:struct;
    bool SetComponentEnabled<T>(World World,Entity Entity,bool Enabled) where T:struct;
    Entity Create<T1>(World World,in T1 C1) where T1:struct;
    Entity CreateDeferred<T1>(World World,in T1 C1) where T1:struct;
    Entity CreateDeferred<T1,T2>(World World,in T1 C1,in T2 C2) where T1:struct where T2:struct;
    Entity CreateDeferred<T1,T2,T3>(World World,in T1 C1,in T2 C2,in T3 C3) where T1:struct where T2:struct where T3:struct;
    Entity CreateDeferred<T1,T2,T3,T4>(World World,in T1 C1,in T2 C2,in T3 C3,in T4 C4) where T1:struct where T2:struct where T3:struct where T4:struct;
    Entity CreateDeferred<T1,T2,T3,T4,T5>(World World,in T1 C1,in T2 C2,in T3 C3,in T4 C4,in T5 C5) where T1:struct where T2:struct where T3:struct where T4:struct where T5:struct;
    Entity CreateDeferred<T1,T2,T3,T4,T5,T6>(World World,in T1 C1,in T2 C2,in T3 C3,in T4 C4,in T5 C5,in T6 C6) where T1:struct where T2:struct where T3:struct where T4:struct where T5:struct where T6:struct;
    Entity CreateDeferred<T1,T2,T3,T4,T5,T6,T7>(World World,in T1 C1,in T2 C2,in T3 C3,in T4 C4,in T5 C5,in T6 C6,in T7 C7) where T1:struct where T2:struct where T3:struct where T4:struct where T5:struct where T6:struct where T7:struct;
    Entity CreateDeferred<T1,T2,T3,T4,T5,T6,T7,T8>(World World,in T1 C1,in T2 C2,in T3 C3,in T4 C4,in T5 C5,in T6 C6,in T7 C7,in T8 C8) where T1:struct where T2:struct where T3:struct where T4:struct where T5:struct where T6:struct where T7:struct where T8:struct;
    string SnapshotSchemaFingerprint { get; }
    byte[]CaptureSnapshot(World World,ulong Tick,string EventHash);
    byte[]UpdateSnapshot(World World,ReadOnlySpan<byte>PreviousArtifact,ulong Tick,string EventHash);
    EcsSnapshotRestoreResult RestoreSnapshot(World World,ReadOnlySpan<byte>Artifact);
    EcsSnapshotRestoreResult ApplyPendingSnapshot(World World,EcsSnapshotPending Pending);
    string ComputeStateHash(World World);
    void SynchronizeGlobalSpatialIndex(World World);
}

internal sealed class EmptyWorldBackend:IWorldBackend {
    internal static readonly EmptyWorldBackend Instance=new();

    public string SnapshotSchemaFingerprint=>string.Empty;

    public void Destroy(World World,Entity Entity)=>World.AssertDirectStructuralMutationAllowed();

    public void PlaybackStructuralChanges(World World,ref State State){
        for(int Index=0;Index<World.Commands.Count;Index++){
            ref var Command=ref World.Commands.GetRefUnchecked(Index);
            World.PlaybackNonMoveStructuralCommand(in Command);
        }
        World.Commands.CompletePlayback();
    }

    public bool TryGetComponent<T>(World World,Entity Entity,out T Value) where T:struct { Value=default;return false; }
    public bool TrySetComponent<T>(World World,Entity Entity,in T Value) where T:struct=>false;
    public bool IsEntityEnabled(World World,Entity Entity)=>false;
    public bool SetEntityEnabled(World World,Entity Entity,bool Enabled)=>false;
    public bool IsComponentEnabled<T>(World World,Entity Entity) where T:struct=>false;
    public bool SetComponentEnabled<T>(World World,Entity Entity,bool Enabled) where T:struct=>false;

    private static Entity MissingArchetype()=>throw new InvalidOperationException("No generated ECS archetype backend is bound to this World.");
    public Entity Create<T1>(World World,in T1 C1) where T1:struct=>MissingArchetype();
    public Entity CreateDeferred<T1>(World World,in T1 C1) where T1:struct=>MissingArchetype();
    public Entity CreateDeferred<T1,T2>(World World,in T1 C1,in T2 C2) where T1:struct where T2:struct=>MissingArchetype();
    public Entity CreateDeferred<T1,T2,T3>(World World,in T1 C1,in T2 C2,in T3 C3) where T1:struct where T2:struct where T3:struct=>MissingArchetype();
    public Entity CreateDeferred<T1,T2,T3,T4>(World World,in T1 C1,in T2 C2,in T3 C3,in T4 C4) where T1:struct where T2:struct where T3:struct where T4:struct=>MissingArchetype();
    public Entity CreateDeferred<T1,T2,T3,T4,T5>(World World,in T1 C1,in T2 C2,in T3 C3,in T4 C4,in T5 C5) where T1:struct where T2:struct where T3:struct where T4:struct where T5:struct=>MissingArchetype();
    public Entity CreateDeferred<T1,T2,T3,T4,T5,T6>(World World,in T1 C1,in T2 C2,in T3 C3,in T4 C4,in T5 C5,in T6 C6) where T1:struct where T2:struct where T3:struct where T4:struct where T5:struct where T6:struct=>MissingArchetype();
    public Entity CreateDeferred<T1,T2,T3,T4,T5,T6,T7>(World World,in T1 C1,in T2 C2,in T3 C3,in T4 C4,in T5 C5,in T6 C6,in T7 C7) where T1:struct where T2:struct where T3:struct where T4:struct where T5:struct where T6:struct where T7:struct=>MissingArchetype();
    public Entity CreateDeferred<T1,T2,T3,T4,T5,T6,T7,T8>(World World,in T1 C1,in T2 C2,in T3 C3,in T4 C4,in T5 C5,in T6 C6,in T7 C7,in T8 C8) where T1:struct where T2:struct where T3:struct where T4:struct where T5:struct where T6:struct where T7:struct where T8:struct=>MissingArchetype();

    public byte[]CaptureSnapshot(World World,ulong Tick,string EventHash)=>throw new InvalidOperationException("No generated ECS snapshot backend is bound to this World.");
    public byte[]UpdateSnapshot(World World,ReadOnlySpan<byte>PreviousArtifact,ulong Tick,string EventHash)=>throw new InvalidOperationException("No generated ECS snapshot backend is bound to this World.");
    public EcsSnapshotRestoreResult RestoreSnapshot(World World,ReadOnlySpan<byte>Artifact)=>EcsSnapshotRestoreResult.Reject(EcsSnapshotErrorCode.SchemaMismatch,"No generated ECS snapshot backend is bound to this World.");
    public EcsSnapshotRestoreResult ApplyPendingSnapshot(World World,EcsSnapshotPending Pending)=>EcsSnapshotRestoreResult.Reject(EcsSnapshotErrorCode.SchemaMismatch,"No generated ECS snapshot backend is bound to this World.");
    public string ComputeStateHash(World World){
        if(World.Commands.Count!=0||World.Commands.IsSystemExecuting){ throw new InvalidOperationException("A state hash requires a completed structural barrier."); }
        using var Hasher=new StateHasher();
        World.AddEntityLocations(Hasher);
        return Hasher.Finish();
    }
    public void SynchronizeGlobalSpatialIndex(World World){}
}
