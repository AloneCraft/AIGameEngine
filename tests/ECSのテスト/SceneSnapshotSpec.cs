using CSharpGameEngine.Contracts;
using CSharpGameEngine.Execution;
using CSharpGameEngine.Generated;
using CSharpGameEngine.Runtime.Physics;

namespace CSharpGameEngine.Entities.Tests;

/// <summary>区画に属さない Entity の保存と読み直し、コンポーネントの中の Entity の付け替え（機能票 ecs.snapshot-scene）。</summary>
[Collection(nameof(RowSchedulerSpec))]
public sealed class SceneSnapshotSpec {
    private static readonly WorldCellId CellA=WorldCellId.Parse("30000000-0000-5000-8000-000000000001");
    private static readonly WorldCellId CellB=WorldCellId.Parse("30000000-0000-5000-8000-000000000002");
    private static readonly PersistentEntityId EntityA=PersistentEntityId.Parse("40000000-0000-5000-8000-000000000001");
    private static readonly PersistentEntityId EntityB=PersistentEntityId.Parse("40000000-0000-5000-8000-000000000002");
    private static readonly string EventHash=new('0',64);
    /// <summary>版 2 のエンジン（7c7317c）が書いた保存。CellA に、X=1,Y=2,Z=3 の EntityA と、無効で X=4.5 の EntityB がいる。</summary>
    private const string VersionTwo="Q0dFQ1NOUDECAAAA6gEAAPNK+PmiKzbswfWiDZKhfTSbwKlemgtcZhpMvYmeGDRh9THw2U7qMtQMwGdQXzybQ2BNVKJJm4/NGN5m4q98vV4qAAAAAAAAALHDClQzn4xLUUsBwyxcpfCI/Tfe+NCQUVNxBEn7myluAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAABAAAAJAAzMDAwMDAwMC0wMDAwLTUwMDAtODAwMC0wMDAwMDAwMDAwMDECAAAAJAAzMDAwMDAwMC0wMDAwLTUwMDAtODAwMC0wMDAwMDAwMDAwMDEkADQwMDAwMDAwLTAwMDAtNTAwMC04MDAwLTAwMDAwMDAwMDAwMegvPl6PfdZudArdxaBuYkvM5ApEep2kb/zsXuO72yb9AQEAAAAoAENTaGFycEdhbWVFbmdpbmUuRW50aXRpZXMuVGVzdHMuUG9zaXRpb24BGQAAAHsiWCI6IjEiLCJZIjoiMiIsIloiOiIzIn0kADMwMDAwMDAwLTAwMDAtNTAwMC04MDAwLTAwMDAwMDAwMDAwMSQANDAwMDAwMDAtMDAwMC01MDAwLTgwMDAtMDAwMDAwMDAwMDAy6C8+Xo991m50Ct3FoG5iS8zkCkR6naRv/Oxe47vbJv0AAQAAACgAQ1NoYXJwR2FtZUVuZ2luZS5FbnRpdGllcy5UZXN0cy5Qb3NpdGlvbgEbAAAAeyJYIjoiNC41IiwiWSI6IjAiLCJaIjoiMCJ9";

    /// <summary>場面 1 つ（根、子、随伴する部品を持つ子）と、場面の外の物。</summary>
    private readonly record struct Stage(SceneInstance Scene,Entity Loose,Entity Root,Entity Child,Entity Lamp);

    private static Stage Build(ref World World){
        var Loose=World.Create(new Position { X=1f });
        World.TakeSceneOrdinal(77);
        var Scene=World.BeginSceneInstance("global::Example.Stage");
        var Root=World.AttachToScene(Scene,World.Create(default(SceneNodeTag)));
        var Child=World.AttachToScene(Scene,World.Create(new Position { X=2f },new Parent { Value=Root }));
        var Lamp=World.AttachToScene(Scene,World.Create(new Emblem { Value=3 },new EmblemRuntime(),new PhysicsStableId { Value=900 },new Parent { Value=Child }));
        World.EndSceneInstance(Scene,Root);
        return new(Scene,Loose,Root,Child,Lamp);
    }

    [Fact,Trait("Category","Unit")]
    public void AnEmptyWorldReceivesEveryEntity(){
        World Source=new();
        var Stage=Build(ref Source);
        //途中で消えた物がある番号の並び。消えた番号は、次に作る Entity が使う
        var Gap=Source.Create(new Position { X=50f });
        var Tail=Source.Create(new Position { X=60f },new Velocity { Y=6f });
        Source.Destroy(Source.Create(new Position()));
        Source.Destroy(Gap);
        Source.SetEntityEnabled(Stage.Child,false);
        Source.SetComponentEnabled(Tail,EcsComponentType.Velocity,false);
        var Snapshot=Source.CaptureSnapshot(42,EventHash);

        World Target=new();
        var Result=Target.RestoreSnapshot(Snapshot);

        Assert.True(Result.Succeeded,Result.Error.Message);
        Assert.Null(Result.Pending);
        Assert.Equal(5,Result.AppliedEntityCount);
        Assert.Equal(0,Result.RemovedEntityCount);
        Assert.Equal(5,Target.GetStatistics().AliveEntityCount);
        Assert.Equal(Snapshot,Target.CaptureSnapshot(42,EventHash));
        //親、物理の ID、行の順番、空き番号、番号の世代まで同じ
        Assert.Equal(Source.ComputeStateHash(),Target.ComputeStateHash());
        Assert.True(Target.TryGetComponent(Stage.Child,out Position Position));
        Assert.Equal(2f,Position.X);
        Assert.False(Target.IsEntityEnabled(Stage.Child));
        Assert.False(Target.IsComponentEnabled(Tail,EcsComponentType.Velocity));
        Assert.True(Target.TryGetComponent(Stage.Lamp,out Parent Parent));
        Assert.Equal(Stage.Child,Parent.Value);
        Assert.True(Target.TryGetComponent(Stage.Lamp,out PhysicsStableId StableId));
        Assert.Equal(900UL,StableId.Value);
        //随伴する部品は保存せず、場面が作るときと同じ初めの値から始める
        Assert.True(Target.TryGetComponent(Stage.Lamp,out EmblemRuntime Runtime));
        Assert.Equal(5,Runtime.Serial);
        {
            //場面のまとまりも戻る
            Assert.True(Target.IsSceneAlive(Stage.Scene));
            Assert.Equal(Stage.Root,Target.GetSceneRoot(Stage.Scene));
            Assert.Equal([Stage.Root,Stage.Child,Stage.Lamp],Target.GetSceneEntities(Stage.Scene));
            Assert.Equal("global::Example.Stage",Target.GetOwningSceneDefinition(Stage.Lamp));
            Assert.True(Target.GetOwningScene(Stage.Loose).IsNone);
            Assert.Equal(1,Target.TakeSceneOrdinal(77));
            Target.UnloadScene(Stage.Scene);
            Assert.Equal(2,Target.GetStatistics().AliveEntityCount);
        }
        {
            //次に作る Entity も同じ番号になる
            Source.UnloadScene(Stage.Scene);
            for(var Index=0;Index<8;Index++){ Assert.Equal(Source.Create(new Position()),Target.Create(new Position())); }
        }
    }

    [Fact,Trait("Category","Unit")]
    public void AWorldThatAlreadyLoadedTheSceneIsBroughtToTheSavedState(){
        World Source=new();
        var Stage=Build(ref Source);
        Assert.True(Source.TrySetComponent(Stage.Child,new Position { X=20f }));
        Source.Destroy(Stage.Loose);
        var Spawned=Source.Create(new Emblem { Value=30 },new EmblemRuntime());
        //読み直す側の余分な物は、消しても番号が空き番号として残る。元の World にも同じ空き番号を作り、残りが全部一致することを見る
        Source.Destroy(Source.Create(new Position()));
        var Snapshot=Source.CaptureSnapshot(42,EventHash);

        World Target=new();
        var Same=Build(ref Target);
        Assert.Equal(Stage,Same);
        var Extra=Target.Create(new Position { X=99f });
        Assert.True(Target.TrySetComponent(Same.Lamp,new EmblemRuntime { Serial=1234 }));
        var Result=Target.RestoreSnapshot(Snapshot);

        Assert.True(Result.Succeeded,Result.Error.Message);
        Assert.Equal(4,Result.AppliedEntityCount);
        Assert.Equal(2,Result.RemovedEntityCount);
        Assert.False(Target.IsAlive(Extra));
        Assert.True(Target.TryGetComponent(Same.Child,out Position Position));
        Assert.Equal(20f,Position.X);
        Assert.Equal(Snapshot,Target.CaptureSnapshot(42,EventHash));
        //起動した側が持つ実行中の状態（画面や音の部品など）は、作り直さずに残す
        Assert.True(Target.TryGetComponent(Same.Lamp,out EmblemRuntime Runtime));
        Assert.Equal(1234,Runtime.Serial);
        Assert.Single(All(Target),Entity=>Target.TryGetComponent(Entity,out Emblem Emblem)&&Emblem.Value==30);
        Assert.True(Source.IsAlive(Spawned));
    }

    [Fact,Trait("Category","Unit")]
    public void InnerEntitiesPointToTheSamePartner(){
        World Source=new();
        var Stage=Build(ref Source);
        var Dead=Source.Create(new Position());
        Source.Destroy(Dead);
        var Reused=Source.Create(new Position { X=7f });
        Assert.Equal(Dead.Index,Reused.Index);
        var InCell=Source.AttachToCell(CellA,EntityA,Source.Create(new Position { X=8f }));
        var Copy=Source.Create(new EmblemCopy { Owner=Stage.Lamp });
        var Self=Source.Create(new LinkTree());
        LinkTree Full=new(){
            Count=4,Maybe=Stage.Child,Pair=new(){ First=Self,Second=new(Stage.Lamp,11) },Hold=new LinkHold(InCell,12),Scene=Stage.Scene,
        };
        Assert.True(Source.TrySetComponent(Self,Full));
        //相手のいない値：消えた相手、作っていない値、範囲の外、保存しない物、値の無い Entity?
        var Empty=Source.Create(new LinkTree { Maybe=null,Pair=new(){ First=Dead,Second=new(default,13) },Hold=new LinkHold(new Entity(-5),14),Scene=default });
        var Lost=Source.Create(new LinkTree { Maybe=Dead,Pair=new(){ First=Copy,Second=new(new Entity(1<<20),15) },Scene=SceneInstance.None });
        var Forward=Source.Create(new Link());
        var Backward=Source.Create(new Link { Target=Forward });
        Assert.True(Source.TrySetComponent(Forward,new Link { Target=Backward }));
        var CellHolder=Source.AttachToCell(CellA,EntityB,Source.Create(new Link { Target=Stage.Lamp }));
        var Snapshot=Source.CaptureSnapshot(1,EventHash);

        //番号が全部ずれる World。区画と、エンジンが作った物が、前の番号を使っている
        World Target=new();
        for(var Index=0;Index<3;Index++){ Target.Create(new EmblemCopy()); }
        var MovedCell=Target.AttachToCell(CellA,EntityA,Target.Create(new Position()));
        for(var Index=0;Index<40;Index++){ Target.Create(new EmblemCopy()); }
        var MovedHolder=Target.AttachToCell(CellA,EntityB,Target.Create(new Link()));
        var Result=Target.RestoreSnapshot(Snapshot);

        Assert.True(Result.Succeeded,Result.Error.Message);
        var Alive=All(Target);
        Entity Find(int Weight)=>Assert.Single(Alive,Entity=>Target.TryGetComponent(Entity,out LinkTree Tree)&&Tree.Pair.Second.Weight==Weight);
        var MovedChild=Assert.Single(Alive,Entity=>Target.TryGetComponent(Entity,out Position Position)&&Position.X==2f);
        var MovedLamp=Assert.Single(Alive,Entity=>Target.TryGetComponent(Entity,out Emblem Emblem)&&Emblem.Value==3);
        Assert.NotEqual(Stage.Child,MovedChild);
        {
            //生きている相手。入れ子、Entity?、読み取り専用の値、自分自身、区画の物、場面
            var Moved=Find(11);
            Assert.True(Target.TryGetComponent(Moved,out LinkTree Tree));
            Assert.Equal(4,Tree.Count);
            Assert.Equal(MovedChild,Tree.Maybe);
            Assert.Equal(Moved,Tree.Pair.First);
            Assert.Equal(new LinkHold(MovedLamp,11),Tree.Pair.Second);
            Assert.Equal(new LinkHold(MovedCell,12),Tree.Hold);
            Assert.Equal(Target.GetOwningScene(MovedLamp),Tree.Scene);
            Assert.True(Target.IsSceneAlive(Tree.Scene));
        }
        {
            //いない相手は、別の物を指さず、無効な Entity になる
            Assert.True(Target.TryGetComponent(Find(13),out LinkTree Tree));
            Assert.Null(Tree.Maybe);
            Assert.Equal(default,Tree.Pair.First);
            Assert.Equal(new LinkHold(default,13),Tree.Pair.Second);
            Assert.Equal(new LinkHold(default,14),Tree.Hold);
            Assert.False(Target.IsSceneAlive(Tree.Scene));
            Assert.True(Target.TryGetComponent(Find(15),out LinkTree Other));
            Assert.Equal((Entity?)default(Entity),Other.Maybe);
            Assert.Equal(default,Other.Pair.First);
            Assert.Equal(new LinkHold(default,15),Other.Pair.Second);
            Assert.Null(Other.Hold);
            Assert.True(Source.IsAlive(Empty)&&Source.IsAlive(Lost));
        }
        {
            //互いに指し合う物
            var Links=Alive.Where(Entity=>Target.TryGetComponent(Entity,out Link _)&&Entity!=MovedHolder).ToArray();
            Assert.Equal(2,Links.Length);
            Assert.True(Target.TryGetComponent(Links[0],out Link First));
            Assert.True(Target.TryGetComponent(Links[1],out Link Second));
            Assert.Equal((Links[1],Links[0]),(First.Target,Second.Target));
        }
        {
            //区画の物から場面の物へ、親子の親
            Assert.True(Target.TryGetComponent(MovedHolder,out Link Link));
            Assert.Equal(MovedLamp,Link.Target);
            Assert.True(Target.TryGetComponent(MovedLamp,out Parent Parent));
            Assert.Equal(MovedChild,Parent.Value);
            Assert.True(Source.IsAlive(CellHolder));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void APartnerInAnUnloadedCellBecomesInvalid(){
        World Source=new();
        var Far=Source.AttachToCell(CellB,EntityB,Source.Create(new Position { X=2f }));
        var Near=Source.Create(new Link { Target=Far });
        Source.AttachToCell(CellB,EntityA,Source.Create(new Link { Target=Near }));
        var Snapshot=Source.CaptureSnapshot(1,EventHash);

        World Target=new();
        var Blocker=Target.AttachToCell(CellA,PersistentEntityId.Parse("40000000-0000-5000-8000-000000000009"),Target.Create(new Position()));
        var First=Target.RestoreSnapshot(Snapshot);

        Assert.True(First.Succeeded,First.Error.Message);
        Assert.NotNull(First.Pending);
        var Restored=Assert.Single(All(Target),Entity=>Target.TryGetComponent(Entity,out Link _));
        Assert.True(Target.TryGetComponent(Restored,out Link Link));
        Assert.Equal(default,Link.Target);
        {
            //後から読み込んだ区画の物は、もう戻っている物を指せる。戻した物は巻き戻さない
            Target.AttachToCell(CellB,EntityB,Target.Create(new Position()));
            var Holder=Target.AttachToCell(CellB,EntityA,Target.Create(new Link()));
            Assert.True(Target.TrySetComponent(Restored,new Link { Target=Blocker }));
            var Second=Target.ApplyPendingSnapshot(First.Pending);
            Assert.True(Second.Succeeded,Second.Error.Message);
            Assert.True(Target.TryGetComponent(Holder,out Link Back));
            Assert.Equal(Restored,Back.Target);
            Assert.True(Target.TryGetComponent(Restored,out Link Kept));
            Assert.Equal(Blocker,Kept.Target);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void TheSameWorldGoesBack(){
        World World=new();
        State State=new(World){ Enabled=true };
        var Stage=Build(ref World);
        var Watcher=World.Create(new Link { Target=Stage.Loose });
        var Rows=Enumerable.Range(0,6).Select(Index=>World.Create(new Position { X=100+Index })).ToArray();
        World.Destroy(Rows[1]);
        var Snapshot=World.CaptureSnapshot(5,EventHash);
        var Expected=StateOf(Snapshot);

        {
            //変わっていない物は、変わったものとして拾われない
            Assert.True(World.TrySetComponent(Rows[3],new Position { X=-1f }));
            var Before=World.CaptureChangeVersion();
            Assert.True(World.RestoreSnapshot(Snapshot).Succeeded);
            Span<Entity>Changed=stackalloc Entity[16];
            Assert.Equal(1,World.CollectChanged(EcsComponentType.Position,Before,Changed));
            Assert.Equal(Rows[3],Changed[0]);
            Assert.Equal(Snapshot,World.CaptureSnapshot(5,EventHash));
        }
        {
            //壊す、作る、部品の組を変える、場面を消す
            World.Destroy(Stage.Loose);
            World.Destroy(Rows[0]);
            var Newcomer=World.Create(new Position { X=555f });
            Assert.True(World.MoveArchetype(Rows[2],new Position { X=1f },new Velocity(),ref State));
            World.PlaybackStructuralChanges(ref State);
            World.UnloadScene(Stage.Scene);
            World.BeginSceneInstance("global::Example.Other");
            World.TakeSceneOrdinal(77);
            Assert.True(World.RestoreSnapshot(Snapshot).Succeeded);
            Assert.Equal(Expected,StateOf(World.CaptureSnapshot(5,EventHash)));
            Assert.False(World.IsAlive(Newcomer));
            //生き続けた物の番号は変わらない。一度消えた物は、古い番号のままでは生き返らない
            Assert.True(World.IsAlive(Rows[2])&&World.IsAlive(Watcher));
            Assert.False(World.IsAlive(Stage.Loose)||World.IsAlive(Rows[0])||World.IsSceneAlive(Stage.Scene));
            Assert.True(World.TryGetComponent(Watcher,out Link Link));
            Assert.True(World.TryGetComponent(Link.Target,out Position Position));
            Assert.Equal(1f,Position.X);
            Assert.Equal(1,World.TakeSceneOrdinal(77));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void EntitiesMadeByTheEngineAreLeftAlone(){
        World Source=new();
        Source.Create(new EmblemCopy());
        Source.Create(new Position { X=1f });
        var Snapshot=Source.CaptureSnapshot(1,EventHash);
        World Target=new();
        var Live=Target.Create(new EmblemCopy());
        var Result=Target.RestoreSnapshot(Snapshot);
        Assert.True(Result.Succeeded,Result.Error.Message);
        Assert.Equal((1,0),(Result.AppliedEntityCount,Result.RemovedEntityCount));
        Assert.True(Target.IsAlive(Live));
        Assert.Equal(2,Target.GetStatistics().AliveEntityCount);
        {
            //残らない場面に付いていた物は、場面と一緒に消える。残る場面の物は、場面を消すときに消える
            World World=new();
            var Kept=World.BeginSceneInstance("global::Example.Kept");
            World.AttachToScene(Kept,World.Create(new Position()));
            var Saved=World.CaptureSnapshot(1,EventHash);
            var Stays=World.AttachToScene(Kept,World.Create(new EmblemCopy()));
            var Leaves=World.AttachToScene(World.BeginSceneInstance("global::Example.Extra"),World.Create(new EmblemCopy()));
            Assert.True(World.RestoreSnapshot(Saved).Succeeded);
            Assert.Equal((true,false),(World.IsAlive(Stays),World.IsAlive(Leaves)));
            World.UnloadScene(Kept);
            Assert.Equal(0,World.GetStatistics().AliveEntityCount);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void AnEntityMovedFromACellToASceneKeepsItsId(){
        World Source=new();
        var Moved=Source.AttachToCell(CellA,EntityA,Source.Create(new Position { X=1f }));
        Source.Create(new Link { Target=Moved });
        var Before=Source.CaptureSnapshot(1,EventHash);
        var Scene=Source.BeginSceneInstance();
        Source.AttachToScene(Scene,Moved);
        Assert.True(Source.TrySetComponent(Moved,new Position { X=2f }));
        Source.UnloadCell(CellA);
        Assert.True(Source.IsAlive(Moved));
        foreach(var Snapshot in new[] { Source.CaptureSnapshot(2,EventHash),Source.UpdateSnapshot(Before,2,EventHash) }){
            World Target=new();
            Assert.True(Target.RestoreSnapshot(Snapshot).Succeeded);
            Assert.True(Target.TryResolve(EntityA,out var Restored));
            Assert.True(Target.GetOwningCell(Restored)==default&&!Target.GetOwningScene(Restored).IsNone);
            Assert.True(Target.TryGetComponent(Restored,out Position Position));
            Assert.Equal(2f,Position.X);
            var Holder=Assert.Single(All(Target),Entity=>Target.TryGetComponent(Entity,out Link _));
            Assert.True(Target.TryGetComponent(Holder,out Link Link));
            Assert.Equal(Restored,Link.Target);
        }
        {
            //保存に無い区画の物が、同じ ID を使っている。何も変えずに断る
            World Target=new();
            Target.AttachToCell(CellB,EntityA,Target.Create(new Position { X=9f }));
            Target.Create(new Position { X=8f });
            var State=Target.ComputeStateHash();
            Assert.Equal(EcsSnapshotErrorCode.CellMismatch,Target.RestoreSnapshot(Source.CaptureSnapshot(2,EventHash)).Error.Code);
            Assert.Equal(State,Target.ComputeStateHash());
        }
    }

    [Fact,Trait("Category","Unit")]
    public void AnUpdatedSnapshotKeepsLinksFromUnloadedCells(){
        World World=new();
        var Kept=World.Create(new Position { X=1f });
        var Lost=World.Create(new Position { X=2f });
        World.AttachToCell(CellB,EntityA,World.Create(new Link { Target=Kept }));
        World.AttachToCell(CellB,EntityB,World.Create(new Link { Target=Lost }));
        var Initial=World.CaptureSnapshot(1,EventHash);
        World.UnloadCell(CellB);
        World.Destroy(Lost);
        //同じ番号を使う別の物。古い保存の相手と取り違えてはならない
        Entity Newcomer;
        do{ Newcomer=World.Create(new Position { X=3f }); }while(Newcomer.Index!=Lost.Index);
        var Merged=World.UpdateSnapshot(Initial,2,EventHash);

        World Target=new();
        var First=Target.AttachToCell(CellB,EntityA,Target.Create(new Link()));
        var Second=Target.AttachToCell(CellB,EntityB,Target.Create(new Link { Target=First }));
        var Result=Target.RestoreSnapshot(Merged);
        Assert.True(Result.Succeeded,Result.Error.Message);
        Assert.True(Target.TryGetComponent(First,out Link ToKept));
        Assert.True(Target.TryGetComponent(ToKept.Target,out Position Position));
        Assert.Equal(1f,Position.X);
        Assert.True(Target.TryGetComponent(Second,out Link ToLost));
        Assert.Equal(default,ToLost.Target);
        {
            //番号がずれて戻った World でも、戻した保存に続けて書ける
            var Again=Target.UpdateSnapshot(Merged,3,EventHash);
            Target.UnloadCell(CellB);
            var Continued=Target.UpdateSnapshot(Again,4,EventHash);
            World Last=new();
            var Holder=Last.AttachToCell(CellB,EntityA,Last.Create(new Link()));
            Last.AttachToCell(CellB,EntityB,Last.Create(new Link()));
            Assert.True(Last.RestoreSnapshot(Continued).Succeeded);
            Assert.True(Last.TryGetComponent(Holder,out Link Link));
            Assert.True(Last.TryGetComponent(Link.Target,out Position Same));
            Assert.Equal(1f,Same.X);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void ANewEntityIsNotTakenForTheSavedOne(){
        //保存した時の番号は (0, 3)。読み直す側では区画の物が 0 番を使っているので、別の番号で戻る
        World Source=new();
        Source.Destroy(Source.Create(new Position()));
        Source.Destroy(Source.Create(new Position()));
        Assert.Equal(new Entity(0,3),Source.Create(new Position { X=1f }));
        World Target=new();
        Target.AttachToCell(CellA,EntityA,Target.Create(new Position()));
        Assert.True(Target.RestoreSnapshot(Source.CaptureSnapshot(1,EventHash)).Succeeded);
        //0 番が空いた後、世代が 3 を超えるまで作り直す。どの世代の物も、続けて書いた保存で取り違えない
        Target.UnloadCell(CellA);
        for(var Round=0;Round<4;Round++){
            var Newcomer=Target.Create(new Position { X=100f+Round });
            Assert.Equal(0,Newcomer.Index);
            Target.AttachToCell(CellB,EntityB,Target.Create(new Link { Target=Newcomer }));
            var Previous=Target.CaptureSnapshot(2,EventHash);
            Target.UnloadCell(CellB);
            var Updated=Target.UpdateSnapshot(Previous,3,EventHash);
            World Last=new();
            var Holder=Last.AttachToCell(CellB,EntityB,Last.Create(new Link()));
            Assert.True(Last.RestoreSnapshot(Updated).Succeeded);
            Assert.True(Last.TryGetComponent(Holder,out Link Link));
            Assert.True(Last.TryGetComponent(Link.Target,out Position Position));
            Assert.Equal(100f+Round,Position.X);
            Target.Destroy(Newcomer);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void VersionTwoRestoresOnlyItsCells(){
        var Old=OldArtifact();
        World World=new();
        var Loose=World.Create(new Position { X=70f });
        var First=World.AttachToCell(CellA,EntityA,World.Create(new Position()));
        var Second=World.AttachToCell(CellA,EntityB,World.Create(new Position()));
        var Result=World.RestoreSnapshot(Old);
        Assert.True(Result.Succeeded,Result.Error.Message);
        Assert.Equal(2,Result.AppliedEntityCount);
        Assert.True(World.TryGetComponent(First,out Position A));
        Assert.True(World.TryGetComponent(Second,out Position B));
        Assert.True(World.TryGetComponent(Loose,out Position C));
        Assert.Equal((1f,2f,3f,4.5f,70f),(A.X,A.Y,A.Z,B.X,C.X));
        Assert.False(World.IsEntityEnabled(Second));
        {
            //区画の部分の書き方は、版 2 と 1 バイトも変わらない
            var New=World.CaptureSnapshot(42,EventHash);
            Assert.Equal(3,BitConverter.ToInt32(New,8));
            Assert.Equal(Old[152..],New[152..Old.Length]);
        }
        {
            //知らない版は、何も変えずに断る
            foreach(var Version in new byte[] { 1,4 }){
                var Unknown=(byte[])Old.Clone();
                Unknown[8]=Version;
                var Before=World.ComputeStateHash();
                Assert.Equal(EcsSnapshotErrorCode.UnsupportedVersion,World.RestoreSnapshot(Unknown).Error.Code);
                Assert.Equal(Before,World.ComputeStateHash());
            }
        }
    }

    [Fact,Trait("Category","Unit")]
    public void ContinuingFromTheSnapshotGivesTheSameTicks(){
        var Expected=Play(new RowScheduler(1),null,out var Snapshot);
        foreach(var Workers in new[] { 1,3,8 }){
            foreach(var JobRows in new[] { 0,64 }){
                var Override=new RowSchedulerOverride(JobRows,Scrambled:Workers!=1);
                //保存した時点までを並列で進めても、同じ保存になる
                Assert.Equal(Expected,Play(new RowScheduler(Workers,Override),null,out var Same));
                Assert.Equal(Snapshot,Same);
                //別の World へ読み直して、続きを進める
                Assert.Equal(Expected,Play(new RowScheduler(Workers,Override),Snapshot,out _));
            }
        }
    }

    /// <summary>10 ティック目で保存し、その後 20 ティックの要約値を返す。<paramref name="From"/> があれば、何も無い World へ読み直して 10 ティック目から始める。</summary>
    private static List<string>Play(RowScheduler Scheduler,byte[]?From,out byte[]Saved){
        using WorldOwner Owner=new();
        GeneratedSystemSet Systems=default;
        Systems.ParallelRows=Scheduler;
        var State=Owner.CreateState();
        State.Enabled=true;
        ref var World=ref Owner.World;
        Saved=[];
        if(From is null){
            List<Entity>Made=[];
            for(var Index=0;Index<1500;Index++){
                var Entity=World.Create(new Pulse { Value=Index*2 });
                Made.Add(Entity);
                if(Index%7==0){ World.SetEntityEnabled(Entity,false); }
                if(Index%2==0){ World.Create(new WaveFoam(),new WaveTide { Value=-Index }); }
                if(Index%5==0){ World.Create(new WaveGlance { Target=Entity }); }
                if(Index%3==0){ World.Create(new Echo(),new Parent { Value=Entity }); }
            }
            for(var Index=0;Index<Made.Count;Index+=11){ World.Destroy(Made[Index]); }
        }else{
            var Result=World.RestoreSnapshot(From);
            Assert.True(Result.Succeeded,Result.Error.Message);
            State.SetSimulationTiming(10,State.FixedTickRate,SystemPhase.FixedSimulation);
        }
        List<string>Hashes=[];
        for(var Tick=From is null?0:10;Tick<30;Tick++){
            if(Tick==10){
                Saved=World.CaptureSnapshot(10,EventHash);
                Hashes.Add(StateOf(Saved));
            }
            GeneratedGameLoop.RunBakeTick(ref State,ref Systems);
            World.Create(new Pulse { Value=Tick });
            //消えた相手を指す古い番号は、読み直すと無効な Entity になる。そのため、値をそのまま足す ComputeStateHash ではなく、保存の要約値で比べる
            if(Tick>=10){ Hashes.Add(StateOf(World.CaptureSnapshot(10,EventHash))); }
        }
        GeneratedGameLoop.Shutdown(ref State,ref Systems);
        Scheduler.Dispose();
        return Hashes;
    }

    /// <summary>生きている Entity を番号順に。</summary>
    private static Entity[]All(World World){
        List<Entity>Result=[];
        for(var Index=0;Index<World.GetStatistics().EntitySlotCount;Index++){
            for(var Generation=1U;Generation<8;Generation++){
                if(World.IsAlive(new(Index,Generation))){ Result.Add(new(Index,Generation)); }
            }
        }
        Assert.Equal(World.GetStatistics().AliveEntityCount,Result.Count);
        return [..Result];
    }

    /// <summary>保存に書かれた、状態の要約値。番号の世代は含まない。</summary>
    private static string StateOf(byte[]Snapshot)=>Convert.ToHexString(Snapshot.AsSpan(88,32));

    /// <summary>前のエンジンの保存。部品の一覧はこの試験の組み立てで増えるので、一覧の指紋だけを今の物に差し替える。</summary>
    private static byte[]OldArtifact(){
        var Old=Convert.FromBase64String(VersionTwo);
        Convert.FromHexString(World.SnapshotSchemaFingerprint).CopyTo(Old,16);
        return Old;
    }
}

/// <summary>ほかの Entity を 1 つ指す部品。</summary>
public struct Link {
    public Entity Target;
}

/// <summary>読み取り専用の値の中の Entity。</summary>
public readonly record struct LinkHold(Entity Holder,int Weight);

public struct LinkPair {
    public Entity First;
    public LinkHold Second;
}

/// <summary>入れ子の値と、無いことがある値の中の Entity。</summary>
public struct LinkTree {
    public int Count;
    public Entity?Maybe;
    public LinkPair Pair;
    public LinkHold?Hold;
    public SceneInstance Scene;
}

public struct Emblem {
    public int Value;
}

/// <summary><see cref="Emblem"/> に随伴する、保存しない部品。</summary>
public struct EmblemRuntime():IRuntimeComponent<Emblem> {
    public int Serial=5;
}

/// <summary>随伴先の無い、エンジンが実行中に作る物の部品。</summary>
public struct EmblemCopy:IRuntimeComponent {
    public Entity Owner;
}

[RunsAfter(typeof(HealthSpawn))]
internal struct SceneSnapshotSpawn:ISystem {
    public void Spawn(ref Link Link){
    }

    public void Spawn(ref LinkTree LinkTree){
    }

    public void Spawn(ref Emblem Emblem,ref EmblemRuntime Runtime){
    }

    public void Spawn(ref Emblem Emblem,ref EmblemRuntime Runtime,ref PhysicsStableId StableId,ref Parent Parent){
    }

    public void Spawn(ref EmblemCopy EmblemCopy){
    }
}
