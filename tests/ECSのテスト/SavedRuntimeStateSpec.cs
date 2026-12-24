using CSharpGameEngine.Contracts;
using Fixed64=CSharpGameEngine.Numerics.FixedScalar<CSharpGameEngine.Numerics.Q32_32>;
namespace CSharpGameEngine.Entities.Tests;
public struct AuthoredTank {
    public int Size;
}
/// <summary>エンジンが作るが、作り直せない状態。</summary>
[EcsSnapshotSaved]
public struct SavedTankState:IRuntimeComponent<AuthoredTank> {
    public Fixed64[]?Level;
    public int Ticks;
}
/// <summary>作り直せる状態。</summary>
public struct DerivedTankState:IRuntimeComponent {
    public int Ticks;
}
[RunsAfter(typeof(FixedSeriesSpawn))]
internal struct TankSpawn:ISystem {
    public void Spawn(ref AuthoredTank Tank,ref SavedTankState Saved,ref DerivedTankState Derived){}
}
/// <summary>印を付けた実行時の部品だけが、保存と復元に入るか。</summary>
public sealed class SavedRuntimeStateSpec {
    private static readonly WorldCellId Cell=WorldCellId.Parse("30000000-0000-5000-8000-000000000001");
    private static readonly PersistentEntityId Persistent=PersistentEntityId.Parse("40000000-0000-5000-8000-000000000001");
    private static readonly string EventHash=new('0',64);
    [Fact,Trait("Category","Unit")]public void OnlyMarkedRuntimeStateIsRestored(){
        var World=new World();
        var Tank=World.AttachToCell(Cell,Persistent,World.Create(new AuthoredTank{ Size=1 },new SavedTankState{ Level=[Raw(5),Raw(6)],Ticks=7 },new DerivedTankState{ Ticks=8 }));
        var Saved=World.CaptureSnapshot(1,EventHash);
        var Hash=World.ComputeStateHash();
        Assert.True(World.TrySetComponent(Tank,new SavedTankState{ Level=[Raw(1)],Ticks=2 }));
        Assert.True(World.TrySetComponent(Tank,new DerivedTankState{ Ticks=3 }));
        Assert.NotEqual(Hash,World.ComputeStateHash());
        var Result=World.RestoreSnapshot(Saved);
        Assert.True(Result.Succeeded,Result.Error.Message);
        Assert.True(World.TryResolve(Persistent,out var Restored));
        Assert.True(World.TryGetComponent(Restored,out SavedTankState State));
        Assert.Equal([Raw(5),Raw(6)],State.Level!);
        Assert.Equal(7,State.Ticks);
        Assert.True(World.TryGetComponent(Restored,out DerivedTankState Derived));
        Assert.NotEqual(8,Derived.Ticks);
    }
    [Fact,Trait("Category","Unit")]public void CodecFollowsTheMark(){
        Assert.False(EcsSnapshotComponentCodec<SavedTankState>.IsTransient);
        Assert.True(EcsSnapshotComponentCodec<DerivedTankState>.IsTransient);
    }
    private static Fixed64 Raw(long Value)=>new(new(Value));
}
