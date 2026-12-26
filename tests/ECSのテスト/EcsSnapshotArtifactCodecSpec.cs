using System.Buffers.Binary;
using System.Security.Cryptography;
using CSharpGameEngine.Contracts;

namespace CSharpGameEngine.Entities.Tests;

/// <summary>区画に属さない部分が壊れた保存は、World に触れる前に断る。</summary>
public sealed class EcsSnapshotArtifactCodecSpec {
    private const int HeaderSize=80;
    private const int StateStart=HeaderSize+72;
    private static readonly string EventHash=new('0',64);

    /// <summary>場面、空き番号、空き場面、区画の物、ほかを指す部品が全部ある保存。</summary>
    private static byte[]Artifact(){
        World World=new();
        var Loose=World.Create(new Position { X=1f });
        World.Create(new Position { X=2f });
        var Extra=World.BeginSceneInstance();
        var Scene=World.BeginSceneInstance("global::Example.Stage");
        var Root=World.AttachToScene(Scene,World.Create(new Link { Target=Loose }));
        World.EndSceneInstance(Scene,Root);
        World.UnloadScene(Extra);
        World.TakeSceneOrdinal(5);
        World.TakeSceneOrdinal(6);
        World.AttachToCell(WorldCellId.Parse("30000000-0000-5000-8000-000000000001"),PersistentEntityId.Parse("40000000-0000-5000-8000-000000000001"),World.Create(new Link { Target=Root }));
        World.Destroy(World.Create(new Position()));
        return World.CaptureSnapshot(1,EventHash);
    }

    [Fact,Trait("Category","Unit")]
    public void Write(){
        Assert.True(EcsSnapshotArtifactCodec.TryRead(Artifact(),World.SnapshotSchemaFingerprint,out var Document,out _));
        var Valid=Document!.Scene!;
        byte[]Save(EcsSnapshotSceneState Scene)=>EcsSnapshotArtifactCodec.Write(Document.SchemaFingerprint,Document.Tick,EventHash,Document.CapturedCells,Document.Entities,Scene);
        //読んだ物をそのまま書くと、同じ保存になる
        Assert.Equal(Artifact(),Save(Valid));
        Assert.Equal((3,1,1,1,2),(Valid.Entities.Count,Valid.Scenes.Count,Valid.FreeEntities.Count,Valid.FreeScenes.Count,Valid.Ordinals.Count));
        EcsSnapshotSceneState With(int Index,Func<EcsSnapshotSceneEntity,EcsSnapshotSceneEntity>Change)=>
            Valid with { Entities=[..Valid.Entities.Select((Entry,At)=>At==Index?Change(Entry):Entry)] };
        var Scene=Valid.Scenes[0];
        Dictionary<string,EcsSnapshotSceneState>Broken=new(){
            ["番号が重なる"]=With(1,static Entry=>Entry with { Handle=new(0,1) }),
            ["番号が大きすぎる"]=With(2,static Entry=>Entry with { Handle=new(int.MaxValue,1) }),
            ["番号が負"]=With(0,static Entry=>Entry with { Handle=new(-1,1) }),
            ["世代が無い"]=With(0,static Entry=>Entry with { Handle=new(0,0) }),
            ["無い場面に付く"]=With(0,static Entry=>Entry with { SceneSlot=9 }),
            ["空いた場面に付く"]=With(0,Entry=>Entry with { SceneSlot=Valid.FreeScenes[0].Slot }),
            ["行が重なる"]=With(1,static Entry=>Entry with { Row=0 }),
            ["行が抜ける"]=With(1,static Entry=>Entry with { Row=2 }),
            ["行が負"]=With(0,static Entry=>Entry with { Row=-1 }),
            ["区画の物と同じ ID"]=With(0,Entry=>Entry with { Data=Entry.Data with { Persistent=Document.Entities[0].Persistent } }),
            ["区画に入っている"]=With(0,Entry=>Entry with { Data=Entry.Data with { Cell=Document.CapturedCells[0] } }),
            ["使っている番号が空き"]=Valid with { FreeEntities=[new(0,1)] },
            ["空き番号が重なる"]=Valid with { FreeEntities=[..Valid.FreeEntities,..Valid.FreeEntities] },
            ["使っている場面が空き"]=Valid with { FreeScenes=[Scene.Handle] },
            ["場面が重なる"]=Valid with { Scenes=[Scene,Scene] },
            ["場面の世代が無い"]=Valid with { FreeScenes=[new(Valid.FreeScenes[0].Slot,0)] },
            ["場面の根がいない"]=Valid with { Scenes=[Scene with { Root=EcsSnapshotReference.At(99) }] },
            ["場面の中の物がいない"]=Valid with { Scenes=[Scene with { Entities=[EcsSnapshotReference.At(99)] }] },
            ["序数の順が逆"]=Valid with { Ordinals=[..Valid.Ordinals.Reverse()] },
            ["序数が 0"]=Valid with { Ordinals=[new(5,0)] },
        };
        foreach(var Pair in Broken){ Assert.True(Record.Exception(()=>Save(Pair.Value)) is ArgumentException,Pair.Key); }
    }

    [Fact,Trait("Category","Unit")]
    public void TryRead(){
        var Valid=Artifact();
        Assert.True(EcsSnapshotArtifactCodec.TryRead(Valid,World.SnapshotSchemaFingerprint,out var Document,out _));
        //区画に属さない Entity 3、場面 1、空き 1、空き場面 1 の世代が、最後に並ぶ
        var StateEnd=Valid.Length-6*sizeof(int);
        EcsSnapshotErrorCode Read(byte[]Bytes){
            EcsSnapshotArtifactCodec.TryRead(Resign(Bytes,StateEnd),World.SnapshotSchemaFingerprint,out _,out var Error);
            return Error.Code;
        }
        Assert.Equal(EcsSnapshotErrorCode.None,Read(Valid));
        {
            //世代が 0、後ろが足りない、余る
            for(var Index=0;Index<6;Index++){
                var Broken=(byte[])Valid.Clone();
                Broken.AsSpan(StateEnd+Index*sizeof(int),sizeof(int)).Clear();
                Assert.Equal(EcsSnapshotErrorCode.InvalidPayload,Read(Broken));
            }
            Assert.Equal(EcsSnapshotErrorCode.InvalidPayload,Read(Valid[..^1]));
            Assert.Equal(EcsSnapshotErrorCode.InvalidPayload,Read([..Valid,0]));
        }
        {
            //個数が大きすぎる。大きな場所を確保せずに断る
            var Broken=(byte[])Valid.Clone();
            var CellsOnly=EcsSnapshotArtifactCodec.Write(Document!.SchemaFingerprint,1,EventHash,Document.CapturedCells,Document.Entities);
            BinaryPrimitives.WriteInt32LittleEndian(Broken.AsSpan(CellsOnly.Length),int.MaxValue);
            var Before=GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(EcsSnapshotErrorCode.InvalidPayload,Read(Broken));
            Assert.True(GC.GetAllocatedBytesForCurrentThread()-Before<1<<20);
        }
        {
            //部品の値が、保存に無い物を指す。形は正しいので、World が値を調べて断る
            var Scene=Document!.Scene!;
            var Holder=Scene.Entities.Single(static Entry=>Entry.Data.Components.Any(static Component=>Component.TypeId.EndsWith(".Link",StringComparison.Ordinal)));
            foreach(var Target in new[] { "99","-2","1.5","{}","null","\"00000000-0000-0000-0000-000000000000\"","01" }){
                var Payload=System.Text.Encoding.UTF8.GetBytes("{\"Target\":"+Target+"}");
                var Changed=Scene with { Entities=[..Scene.Entities.Select(Entry=>Entry!=Holder?Entry:Entry with { Data=Entry.Data with { Components=[Entry.Data.Components[0] with { Payload=Payload }] } })] };
                AssertRejected(EcsSnapshotArtifactCodec.Write(Document.SchemaFingerprint,1,EventHash,Document.CapturedCells,Document.Entities,Changed));
            }
        }
    }

    [Fact,Trait("Category","Unit")]
    public void EveryDamagedByteIsReadSafely(){
        //要約値まで書き直した保存。どのバイトが壊れても例外を出さず、断ったときは何も変えない
        var Valid=Artifact();
        var StateEnd=Valid.Length-6*sizeof(int);
        var Rejected=0;
        for(var At=StateStart;At<Valid.Length;At++){
            foreach(var Change in new byte[] { 0x01,0x80,0xff }){
                var Broken=(byte[])Valid.Clone();
                Broken[At]^=Change;
                World Target=new();
                Target.Create(new Position { X=7f });
                var Before=Target.ComputeStateHash();
                if(Target.RestoreSnapshot(Resign(Broken,StateEnd)).Succeeded){ continue; }
                Assert.Equal(Before,Target.ComputeStateHash());
                Rejected++;
            }
        }
        Assert.True(Rejected>(Valid.Length-StateStart)*2,$"{Rejected}");
    }

    private static void AssertRejected(byte[]Broken){
        World Target=new();
        Target.Create(new Position { X=7f });
        var Before=Target.ComputeStateHash();
        Assert.False(Target.RestoreSnapshot(Broken).Succeeded);
        Assert.Equal(Before,Target.ComputeStateHash());
    }

    /// <summary>中身に合わせて、長さと要約値を書き直す。</summary>
    private static byte[]Resign(byte[]Source,int StateEnd){
        var Result=(byte[])Source.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(Result.AsSpan(12),Result.Length-HeaderSize);
        SHA256.HashData(Result.AsSpan(StateStart..Math.Min(StateEnd,Result.Length)),Result.AsSpan(HeaderSize+8,32));
        SHA256.HashData(Result.AsSpan(HeaderSize),Result.AsSpan(48,32));
        return Result;
    }
}
