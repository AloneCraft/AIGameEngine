using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using CSharpGameEngine.Contracts;

namespace CSharpGameEngine.Entities;

public enum EcsSnapshotErrorCode {
    None,InvalidHeader,UnsupportedVersion,InvalidLength,ChecksumMismatch,InvalidPayload,
    SchemaMismatch,WorldBusy,CellMismatch,EntityMissing,ArchetypeMismatch,ComponentMismatch,
}

public readonly record struct EcsSnapshotError(EcsSnapshotErrorCode Code,string Message) {
    public static EcsSnapshotError None=>new(EcsSnapshotErrorCode.None,string.Empty);
}

public sealed record EcsSnapshotComponentData(string TypeId,bool Enabled,byte[]Payload);
public sealed record EcsSnapshotEntityData(WorldCellId Cell,PersistentEntityId Persistent,string ArchetypeKey,bool Enabled,IReadOnlyList<EcsSnapshotComponentData>Components);

public sealed class EcsSnapshotDocument {
    public EcsSnapshotDocument(string SchemaFingerprint,ulong Tick,string StateHash,string EventHash,IReadOnlyList<WorldCellId>CapturedCells,IReadOnlyList<EcsSnapshotEntityData>Entities,EcsSnapshotSceneState?Scene=null){
        this.SchemaFingerprint=SchemaFingerprint;
        this.Tick=Tick;
        this.StateHash=StateHash;
        this.EventHash=EventHash;
        this.CapturedCells=CapturedCells;
        this.Entities=Entities;
        this.Scene=Scene;
    }
    public string SchemaFingerprint { get; }
    public ulong Tick { get; }
    public string StateHash { get; }
    public string EventHash { get; }
    public IReadOnlyList<WorldCellId>CapturedCells { get; }
    /// <summary>区画の Entity。区画に属さない物は入らない。</summary>
    public IReadOnlyList<EcsSnapshotEntityData>Entities { get; }
    /// <summary>区画に属さない部分。区画だけの保存（版 2）と、保留中の区画には無い。</summary>
    public EcsSnapshotSceneState?Scene { get; }
}

public sealed class EcsSnapshotPending {
    public EcsSnapshotPending(EcsSnapshotDocument Document,EcsSnapshotHandles Handles){
        this.Document=Document;
        this.Handles=Handles;
    }
    public EcsSnapshotDocument Document { get; }
    /// <summary>先に読み直した、区画に属さない物。後から読み込む区画の物が指す相手になる。</summary>
    public EcsSnapshotHandles Handles { get; }
    public int CellCount=>this.Document.CapturedCells.Count;
    public int EntityCount=>this.Document.Entities.Count;
    public bool IsEmpty=>this.CellCount==0;
    public ulong Tick=>this.Document.Tick;
    public string StateHash=>this.Document.StateHash;
    public string EventHash=>this.Document.EventHash;
}

public readonly record struct EcsSnapshotRestoreResult(bool Succeeded,int AppliedEntityCount,int RemovedEntityCount,EcsSnapshotPending?Pending,EcsSnapshotError Error) {
    /// <summary>今回の読み込みで、保留セルを含む保存済み数値を復元先の精度へ丸めたか。</summary>
    public bool ValuesRounded { get;init; }
    public static EcsSnapshotRestoreResult Reject(EcsSnapshotErrorCode Code,string Message)=>new(false,0,0,null,new EcsSnapshotError(Code,Message));
}

public sealed record EcsSnapshotComponentDescriptor(string TypeId,bool Transient,string Shape);

public sealed class EcsSnapshotArchetypeDescriptor {
    private EcsSnapshotArchetypeDescriptor(string Key,IReadOnlyList<EcsSnapshotComponentDescriptor>Components){ this.Key=Key;this.Components=Components; }
    public string Key { get; }
    public IReadOnlyList<EcsSnapshotComponentDescriptor>Components { get; }
    public static EcsSnapshotArchetypeDescriptor Create(params EcsSnapshotComponentDescriptor[]Components){
        ArgumentNullException.ThrowIfNull(Components);
        var Ordered=Components.OrderBy(static Component=>Component.TypeId,StringComparer.Ordinal).ToArray();
        if(Ordered.Length==0||Ordered.Any(static Component=>string.IsNullOrWhiteSpace(Component.TypeId)||string.IsNullOrWhiteSpace(Component.Shape))){ throw new InvalidOperationException("Snapshot archetype components must have canonical descriptors."); }
        if(Ordered.Select(static Component=>Component.TypeId).Distinct(StringComparer.Ordinal).Count()!=Ordered.Length){ throw new InvalidOperationException("Snapshot archetype component IDs must be unique."); }
        using var Hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach(var Component in Ordered){
            Append(Hash,Component.TypeId);
            if(Component.Transient){ Append(Hash,"transient"); }else{ Append(Hash,"persistent"); }
            Append(Hash,Component.Shape);
        }
        return new EcsSnapshotArchetypeDescriptor(Convert.ToHexString(Hash.GetHashAndReset()).ToLowerInvariant(),Ordered);
    }
    private static void Append(IncrementalHash Hash,string Value){
        byte[]Bytes=Encoding.UTF8.GetBytes(Value);
        Span<byte>Length=stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(Length,Bytes.Length);
        Hash.AppendData(Length);
        Hash.AppendData(Bytes);
    }
}

public static class EcsSnapshotSchema {
    public static string ComputeFingerprint(params EcsSnapshotArchetypeDescriptor[]Archetypes){
        ArgumentNullException.ThrowIfNull(Archetypes);
        string[]Keys=Archetypes.Select(static Archetype=>Archetype.Key).Order(StringComparer.Ordinal).ToArray();
        if(Keys.Distinct(StringComparer.Ordinal).Count()!=Keys.Length){ throw new InvalidOperationException("Snapshot archetype schemas must be unique."); }
        using var Hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach(string Key in Keys){ Hash.AppendData(Convert.FromHexString(Key)); }
        return Convert.ToHexString(Hash.GetHashAndReset()).ToLowerInvariant();
    }
}
