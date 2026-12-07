using System.Security.Cryptography;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;
using AIGameEngine.Contracts;
using AIGameEngine.Numerics;
using Fixed128=AIGameEngine.Numerics.FixedScalar<AIGameEngine.Numerics.Q64_64>;
using Fixed192=AIGameEngine.Numerics.FixedScalar<AIGameEngine.Numerics.Q96_96>;
namespace AIGameEngine.Tests;
using AIGameEngine.Entities;
public sealed partial class World{
    private static readonly WorldCellId CellA=WorldCellId.Parse("30000000-0000-5000-8000-000000000001");
    private static readonly WorldCellId CellB=WorldCellId.Parse("30000000-0000-5000-8000-000000000002");
    private static readonly PersistentEntityId EntityA=PersistentEntityId.Parse("40000000-0000-5000-8000-000000000001");
    private static readonly PersistentEntityId EntityB=PersistentEntityId.Parse("40000000-0000-5000-8000-000000000002");
    private static readonly string EventHash=Hash("events");
    [Fact,Trait("Category","Unit")]public void MessagePackRoundTripsAComponentAtTheMaximumJsonNestingDepth(){
        const int Depth=64;
        var Payload=Encoding.UTF8.GetBytes(new string('[',Depth)+"1"+new string(']',Depth));
        var Entity=new EcsSnapshotEntityData(CellA,EntityA,Hash("archetype"),true,[new("component",true,Payload)]);
        var Schema=Hash("schema");
        var Artifact=EcsSnapshotArtifactCodec.Write(Schema,42,EventHash,[CellA],[Entity]);
        Assert.True(EcsSnapshotArtifactCodec.TryRead(Artifact,Schema,out var Document,out var Error),Error.Message);
        Assert.Equal(Payload,Assert.Single(Assert.Single(Document!.Entities).Components).Payload);
    }
    [Fact,Trait("Category","Unit")]public void MessagePackStoresComponentMembersAndReadsVersion2Saves(){
        Entities.World World=new();
        World.AttachToCell(CellA,EntityA,World.Create(new Position{X=1f}));
        var Artifact=World.CaptureSnapshot(42,EventHash);
        Assert.Equal(3u,BinaryPrimitives.ReadUInt32LittleEndian(Artifact.AsSpan(8)));
        Assert.True(EcsSnapshotArtifactCodec.TryRead(Artifact,Entities.World.SnapshotSchemaFingerprint,out var Document,out var Error),Error.Message);
        var Expected=Assert.IsType<EcsSnapshotDocument>(Document);
        var Saved=Assert.Single(Expected.Entities);
        var Component=Assert.Single(Saved.Components);
        var Reader=new MessagePack.MessagePackReader(Artifact.AsMemory(80));
        Assert.Equal(5,Reader.ReadArrayHeader());
        Assert.Equal(42ul,Reader.ReadUInt64());
        Reader.Skip();Reader.Skip();Reader.Skip();
        Assert.Equal(1,Reader.ReadArrayHeader());
        Assert.Equal(5,Reader.ReadArrayHeader());
        Reader.Skip();Reader.Skip();Reader.Skip();Reader.Skip();
        Assert.Equal(1,Reader.ReadArrayHeader());
        Assert.Equal(3,Reader.ReadArrayHeader());
        Assert.Equal(Component.TypeId,Reader.ReadString());
        Assert.True(Reader.ReadBoolean());
        Assert.True(Reader.ReadMapHeader()>0);
        using var Buffer=new MemoryStream();
        using var Legacy=new BinaryWriter(Buffer,Encoding.UTF8,true);
        void WriteText(string Value){var Bytes=Encoding.UTF8.GetBytes(Value);Legacy.Write((ushort)Bytes.Length);Legacy.Write(Bytes);}
        Legacy.Write(42ul);
        Legacy.Write(Convert.FromHexString(Expected.StateHash));
        Legacy.Write(Convert.FromHexString(EventHash));
        Legacy.Write(1);WriteText(CellA.ToString());
        Legacy.Write(1);WriteText(CellA.ToString());WriteText(EntityA.ToString());
        Legacy.Write(Convert.FromHexString(Saved.ArchetypeKey));Legacy.Write(Saved.Enabled);
        Legacy.Write(1);WriteText(Component.TypeId);Legacy.Write(Component.Enabled);
        Legacy.Write(Component.Payload.Length);Legacy.Write(Component.Payload);
        Legacy.Flush();
        var Payload=Buffer.ToArray();
        var Version2=new byte[80+Payload.Length];
        "CGECSNP1"u8.CopyTo(Version2);
        BinaryPrimitives.WriteUInt32LittleEndian(Version2.AsSpan(8),2);
        BinaryPrimitives.WriteInt32LittleEndian(Version2.AsSpan(12),Payload.Length);
        Convert.FromHexString(Expected.SchemaFingerprint).CopyTo(Version2,16);
        SHA256.HashData(Payload).CopyTo(Version2,48);
        Payload.CopyTo(Version2,80);
        Assert.True(World.RestoreSnapshot(Version2).Succeeded);
        Assert.Equal(Artifact,World.CaptureSnapshot(42,EventHash));
        var Wide=Encoding.UTF8.GetBytes("{\"Value\":340282366920938463463374607431768211455}");
        var WideArtifact=EcsSnapshotArtifactCodec.Write(Expected.SchemaFingerprint,42,EventHash,[CellA],
            [Saved with{Components=[Component with{Payload=Wide}]}]);
        Assert.True(EcsSnapshotArtifactCodec.TryRead(WideArtifact,Expected.SchemaFingerprint,out var WideDocument,out Error),Error.Message);
        Assert.Equal(Wide,Assert.Single(Assert.Single(WideDocument!.Entities).Components).Payload);
        var InvalidPack=(byte[])Artifact.Clone();
        InvalidPack[80]=0xc0; // nil はルート配列として認めない。
        SHA256.HashData(InvalidPack.AsSpan(80)).CopyTo(InvalidPack,48);
        Assert.False(EcsSnapshotArtifactCodec.TryRead(InvalidPack,Expected.SchemaFingerprint,out _,out Error));
        Assert.Equal(EcsSnapshotErrorCode.InvalidPayload,Error.Code);
    }
    [Fact,Trait("Category","Unit")]public void RestoreReportsRoundedSavedNumbersIncludingPendingCells(){
        Entities.World Source=new();
        Source.AttachToCell(CellA,EntityA,Source.Create(new Position{X=1f}));
        var Original=Source.CaptureSnapshot(42,EventHash);
        Assert.True(EcsSnapshotArtifactCodec.TryRead(Original,Entities.World.SnapshotSchemaFingerprint,out var Document,out var Error),Error.Message);
        var Entity=Assert.Single(Document!.Entities);
        var Component=Assert.Single(Entity.Components);
        var Saved=Encoding.UTF8.GetString(Component.Payload);
        var HigherPrecision=Saved.Replace("\"X\":\"1\"","\"X\":\"1.000000059604644775390625\"",StringComparison.Ordinal);
        Assert.NotEqual(Saved,HigherPrecision);
        var Artifact=EcsSnapshotArtifactCodec.Write(Document.SchemaFingerprint,42,EventHash,[CellA],[Entity with{Components=[Component with{Payload=Encoding.UTF8.GetBytes(HigherPrecision)}]}]);
        Entities.World Target=new();
        var Read=Target.RestoreSnapshot(Artifact);
        Assert.True(Read.Succeeded,Read.Error.Message);
        Assert.True(Read.ValuesRounded);
        var Recreated=Target.AttachToCell(CellA,EntityA,Target.Create(new Position{X=-1f}));
        var Applied=Target.ApplyPendingSnapshot(Assert.IsType<EcsSnapshotPending>(Read.Pending));
        Assert.True(Applied.Succeeded,Applied.Error.Message);
        Assert.False(Applied.ValuesRounded);
        Assert.True(Target.TryGetComponent(Recreated,out Position Actual));
        Assert.Equal(1f,Actual.X);
        var Exact=Target.RestoreSnapshot(Original);
        Assert.True(Exact.Succeeded,Exact.Error.Message);
        Assert.False(Exact.ValuesRounded);
    }
    [Fact,Trait("Category","Unit")]public void GenericSpaceValuesUseOnlyTheirCoordinateStorage(){
        Assert.Equal(12,Unsafe.SizeOf<Space<float>.Position>());
        Assert.Equal(16,Unsafe.SizeOf<Space<float>.Rotation>());
        Assert.Equal(40,Unsafe.SizeOf<Space<float>.Transform>());
        Assert.Equal(24,Unsafe.SizeOf<Space<double>.Position>());
        Assert.Equal(32,Unsafe.SizeOf<Space<double>.Rotation>());
        Assert.Equal(80,Unsafe.SizeOf<Space<double>.Transform>());
        Assert.Equal(LogicalScalar.SerializedSize*3,Unsafe.SizeOf<Space<LogicalScalar>.Position>());
        Assert.Equal(LogicalScalar.SerializedSize*4,Unsafe.SizeOf<Space<LogicalScalar>.Rotation>());
        Assert.Equal(LogicalScalar.SerializedSize*10,Unsafe.SizeOf<Space<LogicalScalar>.Transform>());
    }
    [Fact,Trait("Category","Unit")]public void ClosedNestedComponentsHaveDistinctSnapshotIdsAndRestoreTheirValues(){
        Entities.World World=new();
        var LogicalValue=LogicalScalar.FromRatio(7,4);
        World.AttachToCell(CellA,EntityA,World.Create(
            new Space<float>.Position(1.25f,2f,3f),new Space<double>.Position(2.5,4,6),
            new Space<LogicalScalar>.Position(LogicalValue,LogicalScalar.One,LogicalScalar.Zero)));
        byte[]Snapshot=World.CaptureSnapshot(42,EventHash);
        Assert.True(EcsSnapshotArtifactCodec.TryRead(Snapshot,Entities.World.SnapshotSchemaFingerprint,out var Document,out var Error),Error.Message);
        var Components=Assert.Single(Document!.Entities).Components;
        Assert.Equal(3,Components.Count);
        Assert.Contains(Components,Component=>Component.TypeId.Contains("System.Single"));
        Assert.Contains(Components,Component=>Component.TypeId.Contains("System.Double"));
        Assert.Contains(Components,Component=>Component.TypeId.Contains("AIGameEngine.Numerics.LogicalScalar"));
        Entities.World Restored=new();
        Restored.AttachToCell(CellA,EntityA,Restored.Create(
            new Space<float>.Position(),new Space<double>.Position(),new Space<LogicalScalar>.Position()));
        var Result=Restored.RestoreSnapshot(Snapshot);
        Assert.True(Result.Succeeded,Result.Error.Message);
        Assert.True(Restored.TryResolve(EntityA,out Entity Recreated));
        Assert.True(Restored.TryGetComponent(Recreated,out Space<float>.Position SinglePosition));
        Assert.True(Restored.TryGetComponent(Recreated,out Space<double>.Position DoublePosition));
        Assert.True(Restored.TryGetComponent(Recreated,out Space<LogicalScalar>.Position LogicalPosition));
        Assert.Equal(1.25f,SinglePosition.R);
        Assert.Equal(2.5,DoublePosition.R);
        Assert.Equal(LogicalValue,LogicalPosition.R);
        Assert.Equal(Snapshot,Restored.CaptureSnapshot(42,EventHash));
    }
    [Fact,Trait("Category","Unit")]public void FixedPrecisionsCoexistAndRoundTripInTheSameWorld(){
        Assert.Equal(48,Unsafe.SizeOf<Space<Fixed128>.Position>());
        Assert.Equal(72,Unsafe.SizeOf<Space<Fixed192>.Position>());
        var Position128=new Space<Fixed128>.Position(new(new(7,-2)),Fixed128.One,default);
        var Position192=new Space<Fixed192>.Position(new(new(13,2,1)),default,Fixed192.One);
        Entities.World World=new();
        World.AttachToCell(CellA,EntityA,World.Create(Position128,Position192));
        byte[]Snapshot=World.CaptureSnapshot(42,EventHash);
        Assert.True(EcsSnapshotArtifactCodec.TryRead(Snapshot,Entities.World.SnapshotSchemaFingerprint,out var Document,out var Error),Error.Message);
        var Components=Assert.Single(Document!.Entities).Components;
        Assert.Equal(2,Components.Count);
        Assert.Contains(Components,Component=>Component.TypeId.Contains("Q64_64"));
        Assert.Contains(Components,Component=>Component.TypeId.Contains("Q96_96"));
        Entities.World Restored=new();
        Entity Recreated=Restored.AttachToCell(CellA,EntityA,Restored.Create(default(Space<Fixed128>.Position),default(Space<Fixed192>.Position)));
        var Result=Restored.RestoreSnapshot(Snapshot);
        Assert.True(Result.Succeeded,Result.Error.Message);
        Assert.True(Restored.TryGetComponent(Recreated,out Space<Fixed128>.Position Actual128));
        Assert.True(Restored.TryGetComponent(Recreated,out Space<Fixed192>.Position Actual192));
        Assert.Equal(Position128,Actual128);
        Assert.Equal(Position192,Actual192);
        Assert.Equal(Snapshot,Restored.CaptureSnapshot(42,EventHash));
    }
    [Fact,Trait("Category","Unit")]public void Fixed192PreservesASmallOffsetAtALargeOrigin(){
        var Origin=Fixed192.FromInt64(1L<<56);
        Fixed192 Offset=new(new(1,0,0));
        Assert.True(Fixed192.TryAdd(Origin,Offset,out var Point));
        Assert.True(Space<Fixed192>.TryRelativeTo<Fixed192>(new(Point,Origin,Origin),new(Origin,Origin,Origin),out var Relative));
        Assert.Equal(new Space<Fixed192>.Vector3(Offset,default,default),Relative);
        Assert.Equal(CoordinateConversionStatus.Rounded,
            Space<Fixed192>.ConvertVector<Fixed128,Fixed192,Fixed128>(Relative,out var Rounded));
        Assert.Equal(default(Space<Fixed128>.Vector3),Rounded);
        Fixed128 Negative=Fixed128.FromInt64(-3);
        Assert.Equal(CoordinateConversionStatus.Exact,
            Space<Fixed128>.ConvertVector<Fixed192,Fixed128,Fixed192>(new(Negative,Fixed128.One,default),out var Widened));
        Assert.Equal(new Space<Fixed192>.Vector3(Fixed192.FromInt64(-3),Fixed192.One,default),Widened);
    }
    [Fact,Trait("Category","Unit")]public void RestoreReturnsTheExactCanonicalCellState(){
        Entities.World World=new();
        State State=new(World){Enabled=true};
        Entity First=World.AttachToCell(CellA,EntityA,World.Create(new Position{X=1f,Y=2f,Z=3f}));
        World.SetEntityEnabled(First,false);
        byte[]Snapshot=World.CaptureSnapshot(42,EventHash);
        World.MoveArchetype(First,new Position{X=99f},ref State);
        World.PlaybackStructuralChanges(ref State);
        World.SetEntityEnabled(First,true);
        EcsSnapshotRestoreResult Result=World.RestoreSnapshot(Snapshot);
        Assert.True(Result.Succeeded,Result.Error.Message);
        Assert.Equal(1,Result.AppliedEntityCount);
        Assert.Null(Result.Pending);
        Assert.True(World.TryGetComponent(First,out Position Restored));
        Assert.Equal(1f,Restored.X);
        Assert.False(World.IsEntityEnabled(First));
        Assert.Equal(Snapshot,World.CaptureSnapshot(42,EventHash));
    }
    [Fact,Trait("Category","Unit")]public void CorruptionAndUnknownSchemaAreRejectedBeforeMutation(){
        Entities.World World=new();
        State State=new(World){Enabled=true};
        Entity First=World.AttachToCell(CellA,EntityA,World.Create(new Position{X=1f}));
        byte[]Snapshot=World.CaptureSnapshot(7,EventHash);
        World.MoveArchetype(First,new Position{X=9f},ref State);
        World.PlaybackStructuralChanges(ref State);
        byte[]Corrupt=(byte[])Snapshot.Clone();
        Corrupt[^1]^=0x5a;
        EcsSnapshotRestoreResult CorruptResult=World.RestoreSnapshot(Corrupt);
        Assert.False(CorruptResult.Succeeded);
        Assert.Equal(EcsSnapshotErrorCode.ChecksumMismatch,CorruptResult.Error.Code);
        Assert.True(World.TryGetComponent(First,out Position AfterCorruption));
        Assert.Equal(9f,AfterCorruption.X);
        byte[]WrongSchema=(byte[])Snapshot.Clone();
        WrongSchema[16]^=0x01;
        EcsSnapshotRestoreResult SchemaResult=World.RestoreSnapshot(WrongSchema);
        Assert.False(SchemaResult.Succeeded);
        Assert.Equal(EcsSnapshotErrorCode.SchemaMismatch,SchemaResult.Error.Code);
        Assert.True(World.TryGetComponent(First,out Position AfterSchema));
        Assert.Equal(9f,AfterSchema.X);
    }
    [Fact,Trait("Category","Unit")]public void RestoreRemovesEntitiesAbsentFromTheCapturedCell(){
        Entities.World World=new();
        World.AttachToCell(CellA,EntityA,World.Create(new Position{X=1f}));
        byte[]Snapshot=World.CaptureSnapshot(1,EventHash);
        Entity Added=World.AttachToCell(CellA,EntityB,World.Create(new Position{X=2f}));
        EcsSnapshotRestoreResult Result=World.RestoreSnapshot(Snapshot);
        Assert.True(Result.Succeeded,Result.Error.Message);
        Assert.Equal(1,Result.RemovedEntityCount);
        Assert.False(World.IsAlive(Added));
        Assert.False(World.TryResolve(EntityB,out _));
    }
    [Fact,Trait("Category","Unit")]public void UpdatePreservesUnloadedCellDeltaUntilThatCellLoadsAgain(){
        Entities.World Source=new();
        State SourceState=new(Source){Enabled=true};
        Entity Loaded=Source.AttachToCell(CellA,EntityA,Source.Create(new Position{X=1f}));
        Source.AttachToCell(CellB,EntityB,Source.Create(new Position{X=2f}));
        byte[]Initial=Source.CaptureSnapshot(10,EventHash);
        Source.UnloadCell(CellB);
        Source.MoveArchetype(Loaded,new Position{X=10f},ref SourceState);
        Source.PlaybackStructuralChanges(ref SourceState);
        byte[]Merged=Source.UpdateSnapshot(Initial,11,EventHash);
        Assert.True(EcsSnapshotArtifactCodec.TryRead(Merged,Entities.World.SnapshotSchemaFingerprint,out EcsSnapshotDocument?Document,out EcsSnapshotError ReadError),ReadError.Message);
        Assert.Equal(2,Document!.CapturedCells.Count);
        Assert.Equal(2,Document.Entities.Count);
        Entities.World Target=new();
        Entity TargetA=Target.AttachToCell(CellA,EntityA,Target.Create(new Position{X=-1f}));
        EcsSnapshotRestoreResult FirstPass=Target.RestoreSnapshot(Merged);
        Assert.True(FirstPass.Succeeded,FirstPass.Error.Message);
        Assert.NotNull(FirstPass.Pending);
        Assert.Equal(1,FirstPass.Pending!.CellCount);
        Assert.True(Target.TryGetComponent(TargetA,out Position RestoredA));
        Assert.Equal(10f,RestoredA.X);
        Entity TargetB=Target.AttachToCell(CellB,EntityB,Target.Create(new Position{X=-2f}));
        EcsSnapshotRestoreResult SecondPass=Target.ApplyPendingSnapshot(FirstPass.Pending);
        Assert.True(SecondPass.Succeeded,SecondPass.Error.Message);
        Assert.Null(SecondPass.Pending);
        Assert.True(Target.TryGetComponent(TargetB,out Position RestoredB));
        Assert.Equal(2f,RestoredB.X);
    }
    [Fact,Trait("Category","Unit")]public void DerivedRuntimeEntityLinksAreNotStoredAsAuthoritativeState(){
        Entities.World World=new();
        Entity ParentEntity=World.Create(new Position{X=4f});
        World.AttachToCell(CellA,EntityA,World.Create(new Position{X=1f},new Parent{Value=ParentEntity}));
        byte[]Snapshot=World.CaptureSnapshot(5,EventHash);
        Assert.True(EcsSnapshotArtifactCodec.TryRead(Snapshot,Entities.World.SnapshotSchemaFingerprint,out EcsSnapshotDocument?Document,out EcsSnapshotError Error),Error.Message);
        EcsSnapshotEntityData Entry=Assert.Single(Document!.Entities);
        EcsSnapshotComponentData Component=Assert.Single(Entry.Components);
        Assert.Equal(typeof(Position).FullName,Component.TypeId);
        Assert.DoesNotContain(typeof(Parent).FullName!,Encoding.UTF8.GetString(Snapshot),StringComparison.Ordinal);
    }
    [Fact,Trait("Category","Unit")]public void CaptureRejectsAPartialStructuralTick(){
        Entities.World World=new();
        Entity Entity=World.AttachToCell(CellA,EntityA,World.Create(new Position()));
        World.Commands.Destroy(Entity);
        Assert.Throws<InvalidOperationException>(()=>World.CaptureSnapshot(1,EventHash));
    }
    [Fact,Trait("Category","Unit")]public void CanonicalEnvelopeWithInvalidComponentPayloadIsRejectedBeforeMutation(){
        Entities.World World=new();
        State State=new(World){Enabled=true};
        Entity First=World.AttachToCell(CellA,EntityA,World.Create(new Position{X=1f}));
        byte[]Snapshot=World.CaptureSnapshot(12,EventHash);
        Assert.True(EcsSnapshotArtifactCodec.TryRead(Snapshot,Entities.World.SnapshotSchemaFingerprint,out EcsSnapshotDocument?Document,out EcsSnapshotError ReadError),ReadError.Message);
        EcsSnapshotEntityData Saved=Assert.Single(Document!.Entities);
        EcsSnapshotComponentData PositionData=Assert.Single(Saved.Components);
        var Invalid=Saved with{Components=[PositionData with{Payload="{}"u8.ToArray()}]};
        byte[]Forged=EcsSnapshotArtifactCodec.Write(Entities.World.SnapshotSchemaFingerprint,Document.Tick,Document.EventHash,Document.CapturedCells,[Invalid]);
        World.MoveArchetype(First,new Position{X=9f},ref State);
        World.PlaybackStructuralChanges(ref State);
        EcsSnapshotRestoreResult Result=World.RestoreSnapshot(Forged);
        Assert.False(Result.Succeeded);
        Assert.Equal(EcsSnapshotErrorCode.ComponentMismatch,Result.Error.Code);
        Assert.True(World.TryGetComponent(First,out Position After));
        Assert.Equal(9f,After.X);
    }
    [Fact,Trait("Category","Unit")]public void MissingSavedEntityRejectsTheWholeLoadedCellBeforeApplyingEarlierEntries(){
        Entities.World World=new();
        State State=new(World){Enabled=true};
        Entity First=World.AttachToCell(CellA,EntityA,World.Create(new Position{X=1f}));
        Entity Second=World.AttachToCell(CellA,EntityB,World.Create(new Position{X=2f}));
        byte[]Snapshot=World.CaptureSnapshot(13,EventHash);
        World.MoveArchetype(First,new Position{X=9f},ref State);
        World.PlaybackStructuralChanges(ref State);
        World.Destroy(Second);
        EcsSnapshotRestoreResult Result=World.RestoreSnapshot(Snapshot);
        Assert.False(Result.Succeeded);
        Assert.Equal(EcsSnapshotErrorCode.EntityMissing,Result.Error.Code);
        Assert.True(World.TryGetComponent(First,out Position After));
        Assert.Equal(9f,After.X);
    }
    [Fact,Trait("Category","Unit")]public void ArchetypeMismatchIsRejectedWithoutMovingOrMutatingTheEntity(){
        Entities.World World=new();
        State State=new(World){Enabled=true};
        Entity First=World.AttachToCell(CellA,EntityA,World.Create(new Position{X=1f}));
        byte[]Snapshot=World.CaptureSnapshot(14,EventHash);
        World.MoveArchetype(First,new Position{X=9f},new Velocity{X=3f},ref State);
        World.PlaybackStructuralChanges(ref State);
        EcsSnapshotRestoreResult Result=World.RestoreSnapshot(Snapshot);
        Assert.False(Result.Succeeded);
        Assert.Equal(EcsSnapshotErrorCode.ArchetypeMismatch,Result.Error.Code);
        Assert.True(World.TryGetComponent(First,out Position AfterPosition));
        Assert.True(World.TryGetComponent(First,out Velocity AfterVelocity));
        Assert.Equal(9f,AfterPosition.X);
        Assert.Equal(3f,AfterVelocity.X);
    }
    [Fact,Trait("Category","Unit")]public void RestoreRejectsAPartialStructuralTickWithoutApplyingCommands(){
        Entities.World World=new();
        Entity First=World.AttachToCell(CellA,EntityA,World.Create(new Position{X=1f}));
        byte[]Snapshot=World.CaptureSnapshot(15,EventHash);
        World.Commands.Destroy(First);
        EcsSnapshotRestoreResult Result=World.RestoreSnapshot(Snapshot);
        Assert.False(Result.Succeeded);
        Assert.Equal(EcsSnapshotErrorCode.WorldBusy,Result.Error.Code);
        Assert.True(World.IsAlive(First));
        Assert.True(World.TryResolve(EntityA,out Entity Resolved));
        Assert.Equal(First,Resolved);
    }
    private static string Hash(string Value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Value))).ToLowerInvariant();
}
[RunsAfter(typeof(HealthSpawn))]
internal struct SnapshotSpaceSpawn:ISystem{
    public void Spawn(
        ref Space<float>.Position SinglePosition,ref Space<double>.Position DoublePosition,
        ref Space<LogicalScalar>.Position LogicalPosition){
    }
    public void Spawn(ref Space<Fixed128>.Position Fixed128Position,ref Space<Fixed192>.Position Fixed192Position){
    }
}
