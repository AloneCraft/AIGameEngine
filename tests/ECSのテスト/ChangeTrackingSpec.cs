using CSharpGameEngine.Contracts;
using CSharpGameEngine.Generated;

namespace CSharpGameEngine.Entities.Tests;

public sealed class ChangeTrackingSpec {
    [Fact]
    public void EnableBitsAndVersionsFilterOnlyMatchingLiveRows(){
        World World=new();
        var BeforeCreate=World.CaptureChangeVersion();
        var PositionOnly=World.Create(new Position { X=1f });
        var Moving=World.Create(new Position { X=2f },new Velocity { X=3f });
        var AfterCreate=World.CaptureChangeVersion();
        Span<Entity>Matches=stackalloc Entity[4];

        var CreatedCount=World.CollectChanged(EcsComponentType.Position,BeforeCreate,Matches);

        Assert.Equal(2,CreatedCount);
        Assert.Contains(PositionOnly,Matches[..CreatedCount].ToArray());
        Assert.Contains(Moving,Matches[..CreatedCount].ToArray());
        Assert.Equal(0,World.CollectChanged(EcsComponentType.Position,AfterCreate,Matches));

        Assert.True(World.SetEntityEnabled(PositionOnly,false));
        Assert.False(World.IsEntityEnabled(PositionOnly));
        Assert.Equal(1,World.CollectChanged(EcsComponentType.Position,BeforeCreate,Matches));
        Assert.Equal(Moving,Matches[0]);

        Assert.True(World.SetComponentEnabled(Moving,EcsComponentType.Position,false));
        Assert.False(World.IsComponentEnabled(Moving,EcsComponentType.Position));
        Assert.Equal(0,World.CollectChanged(EcsComponentType.Position,BeforeCreate,Matches));

        var BeforeEnable=World.CaptureChangeVersion();
        Assert.True(World.SetComponentEnabled(Moving,EcsComponentType.Position,true));
        Assert.True(World.TryGetComponentChangeVersion(Moving,EcsComponentType.Position,out var EnabledVersion));
        Assert.True(EnabledVersion.IsNewerThan(BeforeEnable));
        Assert.Equal(1,World.CollectChanged(EcsComponentType.Position,BeforeEnable,Matches));
        Assert.Equal(Moving,Matches[0]);

        var BeforeIdempotentSet=World.CaptureChangeVersion();
        Assert.True(World.SetComponentEnabled(Moving,EcsComponentType.Position,true));
        Assert.Equal(BeforeIdempotentSet,World.CaptureChangeVersion());
        Assert.False(World.SetComponentEnabled(PositionOnly,EcsComponentType.Velocity,false));
    }

    [Fact]
    public void ChangedQueryHonorsCapacityAndAllocatesNothingAfterWarmup(){
        World World=new();
        var Since=World.CaptureChangeVersion();
        for(var Index=0;Index<32;Index++){ World.Create(new Position { X=Index }); }
        Span<Entity>Matches=stackalloc Entity[7];
        _=World.CollectChanged(EcsComponentType.Position,Since,Matches);
        var Before=GC.GetAllocatedBytesForCurrentThread();

        var Count=World.CollectChanged(EcsComponentType.Position,Since,Matches);
        var After=GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(7,Count);
        Assert.Equal(Before,After);
    }

    [Fact]
    public void ArchetypeMovePreservesExistingEnableBitsAndEnablesOnlyNewComponents(){
        World World=new();
        State State=new(World);
        var Entity=World.Create(new Position());
        Assert.True(World.SetEntityEnabled(Entity,false));
        Assert.True(World.SetComponentEnabled(Entity,EcsComponentType.Position,false));

        Assert.True(World.MoveArchetype(Entity,new Position(),new Velocity(),ref State));
        World.PlaybackStructuralChanges(ref State);

        Assert.False(World.IsEntityEnabled(Entity));
        Assert.False(World.IsComponentEnabled(Entity,EcsComponentType.Position));
        Assert.True(World.IsComponentEnabled(Entity,EcsComponentType.Velocity));
    }

    [Fact]
    public void ChangeVersionComparisonHandlesWrapAndRejectsAmbiguousHistory(){
        Assert.True(new ChangeVersion(1).IsNewerThan(new ChangeVersion(uint.MaxValue)));
        Assert.True(new ChangeVersion(uint.MaxValue).IsNewerThan(new ChangeVersion(uint.MaxValue-1)));
        Assert.False(new ChangeVersion(4).IsNewerThan(new ChangeVersion(4)));
        Assert.False(new ChangeVersion(0x80000001u).IsNewerThan(new ChangeVersion(1)));
    }

    /// <summary>1 回の実行で書いた行は、メソッドとアーキタイプが違っても同じ番号になる。次の実行では別の番号になる。</summary>
    [Fact,Trait("Category","Unit")]
    public void EachSystemRunUsesOneVersion(){
        using TrackedLoop Loop=new();
        Entity[]Entities=[Loop.World.Create(new Tracked()),Loop.World.Create(new Tracked()),Loop.World.Create(new Tracked(),new TrackedTag())];
        var Before=Loop.World.CaptureChangeVersion();

        Loop.Tick();
        var First=Versions(Loop.World,Entities);
        var Between=Loop.World.CaptureChangeVersion();
        Loop.Tick();
        var Second=Versions(Loop.World,Entities);

        Assert.Single(First.Distinct());
        Assert.Single(Second.Distinct());
        Assert.True(First[0].IsNewerThan(Before));
        Assert.False(First[0].IsNewerThan(Between));
        Assert.True(Second[0].IsNewerThan(Between));
    }

    [Fact,Trait("Category","Unit")]
    public void ShutdownMarksTheRowsItWritesWithOneVersion(){
        TrackedLoop Loop=new();
        Entity[]Entities=[Loop.World.Create(new Tracked()),Loop.World.Create(new Tracked())];
        var Before=Loop.World.CaptureChangeVersion();

        Loop.Shutdown();

        var After=Versions(Loop.World,Entities);
        Assert.Single(After.Distinct());
        Assert.True(After[0].IsNewerThan(Before));
        Loop.Dispose();
    }

    /// <summary>途中の番号を基準にすると、同じシステムのその後の書き込みを見落とす。そのため実行中は受け付けない。</summary>
    [Fact,Trait("Category","Unit")]
    public void CaptureIsRejectedWhileASystemRuns(){
        using TrackedLoop Loop=new();
        var Entity=Loop.World.Create(new Tracked { Action=TrackedAction.Capture });

        Loop.Tick();

        Assert.True(Loop.World.TryGetComponent(Entity,out Tracked Result));
        Assert.True(Result.Rejected);
        _=Loop.World.CaptureChangeVersion();
    }

    /// <summary>システムの実行中に別の行を有効へ戻すと、その行だけ番号が進む。チャンクの番号が追いつかなくても、変更は拾う。</summary>
    [Fact,Trait("Category","Unit")]
    public void EnablingAnotherRowDuringASystemIsStillCollected(){
        using TrackedLoop Loop=new();
        var Sleeping=Loop.World.Create(new Tracked());
        var Waker=Loop.World.Create(new Tracked { Action=TrackedAction.Enable,Target=Sleeping });
        var Last=Loop.World.Create(new Tracked());
        Assert.True(Loop.World.SetComponentEnabled(Sleeping,EcsComponentType.Tracked,false));
        var Before=Loop.World.CaptureChangeVersion();

        Loop.Tick();

        Span<Entity>Matches=stackalloc Entity[4];
        Assert.Equal(3,Loop.World.CollectChanged(EcsComponentType.Tracked,Before,Matches));
        Assert.Equal([Sleeping,Waker,Last],Matches[..3].ToArray());
        Assert.Equal(0,Loop.World.CollectChanged(EcsComponentType.Tracked,Loop.World.CaptureChangeVersion(),Matches));
    }

    /// <summary>作成、削除、構成の移動、有効の切り替え、保存と読み込み、システムの書き込みを混ぜ、全行を調べた答えと比べる。</summary>
    [Fact,Trait("Category","Unit")]
    public void CollectChangedMatchesAScanOfEveryRow(){
        using TrackedLoop Loop=new();
        List<Entity>Alive=[];
        Random Random=new(20261223);
        // チャンクは 4096 行。境目をまたいで増減させる。
        for(var Index=0;Index<4096*2+3;Index++){ Alive.Add(Loop.World.Create(new Position { X=Index })); }
        for(var Index=0;Index<5;Index++){ Alive.Add(Loop.World.Create(new Tracked())); }
        List<ChangeVersion>Boundaries=[new ChangeVersion(0),Loop.World.CaptureChangeVersion()];
        var Matches=new Entity[20_000];
        for(var Step=0;Step<120;Step++){
            for(var Repeat=Random.Next(1,Step%10==0?900:4);Repeat>0;Repeat--){
                var Slot=Random.Next(Alive.Count);
                var Entity=Alive[Slot];
                switch(Random.Next(7)){
                    case 0:
                        Alive.Add(Loop.World.Create(new Position()));
                        break;
                    case 1:
                    case 2:
                        Assert.True(Loop.World.DestroyDeferred(Entity,ref Loop.State));
                        Alive[Slot]=Alive[^1];
                        Alive.RemoveAt(Alive.Count-1);
                        Loop.World.PlaybackStructuralChanges(ref Loop.State);
                        break;
                    case 3:
                        Loop.World.SetComponentEnabled(Entity,EcsComponentType.Position,Random.Next(2)==0);
                        break;
                    case 4:
                        Loop.World.SetEntityEnabled(Entity,Random.Next(4)!=0);
                        break;
                    case 5:
                        if(Loop.World.TryGetComponent(Entity,out Position Moved)){
                            Loop.World.MoveArchetype(Entity,Moved,new Velocity(),ref Loop.State);
                            Loop.World.PlaybackStructuralChanges(ref Loop.State);
                        }
                        break;
                    default:
                        if(Loop.World.TryGetComponent(Entity,out Position Back)){
                            Loop.World.MoveArchetype(Entity,Back,ref Loop.State);
                            Loop.World.PlaybackStructuralChanges(ref Loop.State);
                        }
                        break;
                }
            }
            if(Step%37==36){ Loop.Tick(); }
            foreach(var Since in Boundaries){
                foreach(var Component in new[] { EcsComponentType.Position,EcsComponentType.Velocity,EcsComponentType.Tracked }){
                    var Count=Loop.World.CollectChanged(Component,Since,Matches);
                    var Expected=Alive.Where(Entity=>Loop.World.IsEntityEnabled(Entity)&&Loop.World.IsComponentEnabled(Entity,Component)
                        &&Loop.World.TryGetComponentChangeVersion(Entity,Component,out var Version)&&Version.IsNewerThan(Since));
                    Assert.Equal(Expected.Select(static Entity=>Entity.Index).Order(),Matches[..Count].Select(static Entity=>Entity.Index).Order());
                }
            }
            if(Step%6==0){ Boundaries.Add(Loop.World.CaptureChangeVersion()); }
            if(Boundaries.Count>6){ Boundaries.RemoveAt(Random.Next(1,Boundaries.Count)); }
        }
    }

    [Fact,Trait("Category","Unit")]
    public void ChunkVersionsSkipOnlyUnchangedChunks(){
        ChangeVersionColumn Column=new();
        {
            //書いた行のチャンクだけが新しくなる
            for(var Index=0;Index<=ChunkLayout.Size*2;Index++){
                Column.EnsureCapacity(Index+1);
                Column.MarkUnchecked(Index,new(10));
            }
            Column.MarkUnchecked(ChunkLayout.Size,new(11));
            Assert.False(Column.IsChunkNewerThan(0,new(10)));
            Assert.True(Column.IsChunkNewerThan(1,new(10)));
            Assert.False(Column.IsChunkNewerThan(2,new(10)));
            Assert.Equal(new ChangeVersion(10),Column.GetUnchecked(ChunkLayout.Size-1));
            Assert.Equal(new ChangeVersion(11),Column.GetUnchecked(ChunkLayout.Size));
        }
        {
            //新しい行を移すと、移った先のチャンクも新しくなる
            Column.MarkUnchecked(ChunkLayout.Size*2,new(12));
            Column.MoveUnchecked(ChunkLayout.Size*2,3,new(12));
            Assert.Equal(new ChangeVersion(12),Column.GetUnchecked(3));
            Assert.True(Column.IsChunkNewerThan(0,new(11)));
        }
        {
            //古い行を移しても、移った先のチャンクは古くならない
            Column.MoveUnchecked(1,ChunkLayout.Size+1,new(12));
            Assert.Equal(new ChangeVersion(10),Column.GetUnchecked(ChunkLayout.Size+1));
            Assert.True(Column.IsChunkNewerThan(1,new(10)));
        }
        {
            //入れ替えると番号も入れ替わり、どちらのチャンクも、入ってきた行より古くならない
            ChangeVersionColumn Swapped=new();
            Swapped.EnsureCapacity(1);
            Swapped.EnsureCapacity(ChunkLayout.Size+1);
            Swapped.MarkUnchecked(0,new(5));
            Swapped.MarkUnchecked(ChunkLayout.Size,new(9));
            Swapped.SwapUnchecked(0,ChunkLayout.Size,new(9));
            Assert.Equal((new ChangeVersion(9),new ChangeVersion(5)),(Swapped.GetUnchecked(0),Swapped.GetUnchecked(ChunkLayout.Size)));
            Assert.True(Swapped.IsChunkNewerThan(0,new(8)));
            Swapped.SwapUnchecked(0,ChunkLayout.Size,new(9));
            Assert.Equal((new ChangeVersion(5),new ChangeVersion(9)),(Swapped.GetUnchecked(0),Swapped.GetUnchecked(ChunkLayout.Size)));
            Assert.True(Swapped.IsChunkNewerThan(1,new(8)));
        }
        {
            //番号が一巡した後も、移した行の新しさを取り違えない
            ChangeVersionColumn Wrapped=new();
            Wrapped.EnsureCapacity(1);
            Wrapped.EnsureCapacity(ChunkLayout.Size+1);
            Wrapped.MarkUnchecked(0,new(uint.MaxValue));
            Wrapped.MarkUnchecked(ChunkLayout.Size,new(2));
            Wrapped.MoveUnchecked(ChunkLayout.Size,0,new(3));
            Assert.True(Wrapped.IsChunkNewerThan(0,new(1)));
        }
        {
            //広げても番号は残る
            Column.EnsureCapacity(ChunkLayout.Size*9);
            Assert.True(Column.IsChunkNewerThan(0,new(11)));
            Assert.False(Column.IsChunkNewerThan(0,new(12)));
        }
    }

    /// <summary>保存した値を読み込んだ行だけが、変わったものとして拾われる。</summary>
    [Fact,Trait("Category","Unit")]
    public void RestoredRowsAreCollectedAsChanged(){
        World World=new();
        for(var Index=0;Index<ChunkLayout.Size;Index++){ World.Create(new Position { X=Index }); }
        var Saved=World.AttachToCell(WorldCellId.Parse("30000000-0000-5000-8000-000000000001"),PersistentEntityId.Parse("40000000-0000-5000-8000-000000000001"),World.Create(new Position { X=7f }));
        var Snapshot=World.CaptureSnapshot(1,new string('0',64));
        Assert.True(World.TrySetComponent(Saved,new Position { X=8f }));
        var Before=World.CaptureChangeVersion();

        var Result=World.RestoreSnapshot(Snapshot);

        Assert.True(Result.Succeeded,Result.Error.Message);
        Assert.True(World.TryGetComponent(Saved,out Position Position));
        Assert.Equal(7f,Position.X);
        Span<Entity>Matches=stackalloc Entity[4];
        Assert.Equal(1,World.CollectChanged(EcsComponentType.Position,Before,Matches));
        Assert.Equal(Saved,Matches[0]);
        Assert.Equal(0,World.CollectChanged(EcsComponentType.Position,World.CaptureChangeVersion(),Matches));
    }

    private static ChangeVersion[]Versions(World World,Entity[]Entities)=>[..Entities.Select(Entity=>{
        Assert.True(World.TryGetComponentChangeVersion(Entity,EcsComponentType.Tracked,out var Version));
        return Version;
    })];
}

/// <summary>1 つの World と、このプロジェクトのために生成されたループ。</summary>
internal sealed class TrackedLoop:IDisposable {
    private readonly WorldOwner Owner=new();
    private GeneratedSystemSet Systems;
    internal State State;
    internal ref World World=>ref this.State.World;

    internal TrackedLoop(){
        this.State=this.Owner.CreateState();
        this.State.Enabled=true;
    }

    internal void Tick()=>GeneratedGameLoop.RunBakeTick(ref this.State,ref this.Systems);

    internal void Shutdown()=>GeneratedGameLoop.Shutdown(ref this.State,ref this.Systems);

    public void Dispose()=>this.Owner.Dispose();
}

public enum TrackedAction {
    None,
    Capture,
    Enable,
    Hash,
}

/// <summary>システムの実行中に起きることを確かめる部品。何をするかを部品の値で決める。</summary>
public struct Tracked {
    public int Runs;
    public bool Rejected;
    public TrackedAction Action;
    public Entity Target;
}

public struct TrackedTag {
}

[RunsAfter(typeof(SnapshotSpaceSpawn)),RunsAfter(typeof(GenericEnginePositionSystem))]
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct TrackedSystem:ISystem {
    public void Update(ref Tracked Tracked,ref TrackedTag Tag)=>Tracked.Runs++;

    public void Update(ref Tracked Tracked,ref State State){
        Tracked.Runs++;
        switch(Tracked.Action){
            case TrackedAction.Capture:
                try{
                    _=State.World.CaptureChangeVersion();
                }catch(InvalidOperationException){
                    Tracked.Rejected=true;
                }
                break;
            case TrackedAction.Hash:
                try{
                    _=State.World.ComputeStateHash();
                }catch(InvalidOperationException){
                    Tracked.Rejected=true;
                }
                break;
            case TrackedAction.Enable:
                State.World.SetComponentEnabled(Tracked.Target,EcsComponentType.Tracked,true);
                break;
            default:
                break;
        }
    }

    public void Shutdown(ref Tracked Tracked)=>Tracked.Runs=-1;
}
