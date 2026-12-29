using System.Text;
using CSharpGameEngine.Contracts;
using Fixed64=CSharpGameEngine.Numerics.FixedScalar<CSharpGameEngine.Numerics.Q32_32>;
using Fixed128=CSharpGameEngine.Numerics.FixedScalar<CSharpGameEngine.Numerics.Q64_64>;
using Fixed192=CSharpGameEngine.Numerics.FixedScalar<CSharpGameEngine.Numerics.Q96_96>;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>固定小数点の並びを持つ部品。</summary>
public struct FixedSeries {
    public int Count;
    public Fixed64[]?Depth;
    public Fixed128[]?Wide;
    public Fixed192[]?Widest;
}
[RunsAfter(typeof(SnapshotSpaceSpawn))]
internal struct FixedSeriesSpawn:ISystem {
    public void Spawn(ref FixedSeries Series){}
}
/// <summary>固定小数点の並びを、保存、復元、状態のハッシュに含められるか。</summary>
public sealed class FixedSeriesSnapshotSpec {
    private static readonly WorldCellId Cell=WorldCellId.Parse("30000000-0000-5000-8000-000000000001");
    private static readonly PersistentEntityId Persistent=PersistentEntityId.Parse("40000000-0000-5000-8000-000000000001");
    private static readonly string EventHash=new('0',64);
    [Fact,Trait("Category","Unit")]public void RestoreReturnsEveryValue(){
        {
            //端の値と、並びごとに違う長さ
            Check(new(){ Count=3,Depth=[Raw(0),Raw(1),Raw(-1),Raw(1L<<32),Raw(long.MaxValue),Raw(long.MinValue)],Wide=[new(new(ulong.MaxValue,long.MinValue)),new(new(7,-2))],Widest=[new(new(13,2,1))] });
        }
        {
            //無い並びと、長さ 0 の並びは別の状態
            Check(new(){ Depth=null,Wide=[],Widest=null });
            Check(new(){ Depth=[],Wide=null,Widest=[] });
        }
        {
            //128×128 マス
            var Values=new Fixed64[128*128];
            var Random=new Random(20261224);
            for(var Index=0;Index<Values.Length;Index++){ Values[Index]=Raw(Random.NextInt64(long.MinValue,long.MaxValue)); }
            Check(new(){ Count=Values.Length,Depth=Values });
        }
    }
    [Fact,Trait("Category","Unit")]public void RestoredSeriesAreCopies(){
        var Original=new Fixed64[]{ Raw(1),Raw(2) };
        var Source=Create(new(){ Depth=Original });
        var Saved=Source.CaptureSnapshot(1,EventHash);
        {
            //保存した後に元を書き換えても、保存した値は変わらない
            Original[0]=Raw(99);
            var Before=new Fixed64[]{ Raw(5),Raw(6) };
            var Target=Create(new(){ Depth=Before });
            Restore(Target,Saved);
            Assert.Equal([Raw(1),Raw(2)],Read(Target).Depth!);
            //復元先が持っていた並びは、ほかの所が使っているかもしれないので書き換えない
            Assert.Equal([Raw(5),Raw(6)],Before);
        }
        {
            //同じ保存から作った 2 つの世界は、並びを共有しない
            var First=Create(new());
            var Second=Create(new());
            Restore(First,Saved);
            Restore(Second,Saved);
            Read(First).Depth![1]=Raw(77);
            Assert.Equal(Raw(2),Read(Second).Depth![1]);
        }
    }
    [Fact,Trait("Category","Unit")]public void StateHashFollowsEveryBit(){
        string Hash(params long[]Values)=>Create(new(){ Depth=[..Values.Select(Raw)] }).ComputeStateHash();
        var Base=Hash(3,4,5);
        Assert.Equal(Base,Hash(3,4,5));
        Assert.DoesNotContain(World.StateHashExcludedComponents,static Name=>Name.Contains(nameof(FixedSeries),StringComparison.Ordinal));
        for(var Index=0;Index<3;Index++){
            for(var Bit=0;Bit<64;Bit++){
                long[]Values=[3,4,5];
                Values[Index]^=1L<<Bit;
                Assert.NotEqual(Base,Hash(Values));
            }
        }
        {
            //順番、長さ、無い並び
            Assert.NotEqual(Base,Hash(4,3,5));
            Assert.NotEqual(Base,Hash(3,4,5,0));
            Assert.NotEqual(Create(new()).ComputeStateHash(),Hash());
        }
        {
            //並びの中身を直接書き換えた場合
            Fixed64[]Values=[Raw(3),Raw(4),Raw(5)];
            var Changed=Create(new(){ Depth=Values });
            Assert.Equal(Base,Changed.ComputeStateHash());
            Values[2]=Raw(6);
            Assert.NotEqual(Base,Changed.ComputeStateHash());
        }
    }
    [Fact,Trait("Category","Unit")]public void PayloadIsCompactAndHasAFixedLayout(){
        {
            //下位のバイトから並べた値を、URL 用の Base64 で書く。正解は別の言語（Python の struct と base64）で作った
            Assert.Equal("""{"Count":3,"Depth":"AAAAAAEAAAD__________wAAAAAAAACA","Wide":"BwAAAAAAAAD-_________w","Widest":"DQAAAAAAAAACAAAAAAAAAAEAAAAAAAAA"}""",
                Payload(new(){ Count=3,Depth=[Raw(1L<<32),Raw(-1),Raw(long.MinValue)],Wide=[new(new(7,-2))],Widest=[new(new(13,2,1))] }));
            Assert.Equal("""{"Count":0,"Depth":"","Wide":null,"Widest":null}""",Payload(new(){ Depth=[] }));
        }
        {
            //値そのものの 1.4 倍以下
            var Values=new Fixed64[128*128];
            Array.Fill(Values,Raw(-1));
            Assert.InRange(Payload(new(){ Depth=Values }).Length,Values.Length*8,Values.Length*8*14/10);
        }
    }
    [Theory,Trait("Category","Unit")]
    [InlineData("値の途中で切れている","\"AAAAAAEA\"")]
    [InlineData("余りのビットが 0 でない","\"AAAAAAEAAAB\"")]
    [InlineData("空白が入っている","\"AAAAAAEA AAA\"")]
    [InlineData("詰め物が付いている","\"AAAAAAEAAAA=\"")]
    [InlineData("文字列でない","5")]
    [InlineData("数の並び","[1,2]")]
    [InlineData("使えない文字","\"AAAAAAEAAA!\"")]
    public void BrokenPayloadIsRejectedWithoutChangingTheWorld(string Name,string Depth){
        var World=Create(new(){ Count=9,Depth=[Raw(42)] });
        var Before=World.ComputeStateHash();
        Assert.True(EcsSnapshotArtifactCodec.TryRead(World.CaptureSnapshot(1,EventHash),World.SnapshotSchemaFingerprint,out var Document,out var Error),Error.Message);
        var Saved=Assert.Single(Document!.Entities);
        var Broken=Assert.Single(Saved.Components) with{ Payload=Encoding.UTF8.GetBytes("{\"Count\":1,\"Depth\":"+Depth+",\"Wide\":null,\"Widest\":null}") };
        var Result=World.RestoreSnapshot(EcsSnapshotArtifactCodec.Write(Document.SchemaFingerprint,1,EventHash,Document.CapturedCells,[Saved with{ Components=[Broken] }]));
        Assert.False(Result.Succeeded,Name);
        Assert.Equal(EcsSnapshotErrorCode.ComponentMismatch,Result.Error.Code);
        Assert.Equal(Before,World.ComputeStateHash());
    }
    private static Fixed64 Raw(long Value)=>new(new(Value));
    private static World Create(FixedSeries Series){
        World World=new();
        World.AttachToCell(Cell,Persistent,World.Create(Series));
        return World;
    }
    private static FixedSeries Read(World World){
        Assert.True(World.TryResolve(Persistent,out var Entity));
        Assert.True(World.TryGetComponent(Entity,out FixedSeries Series));
        return Series;
    }
    private static void Restore(World World,byte[]Saved){
        var Result=World.RestoreSnapshot(Saved);
        Assert.True(Result.Succeeded,Result.Error.Message);
        Assert.False(Result.ValuesRounded);
    }
    private static string Payload(FixedSeries Series){
        Assert.True(EcsSnapshotArtifactCodec.TryRead(Create(Series).CaptureSnapshot(1,EventHash),World.SnapshotSchemaFingerprint,out var Document,out var Error),Error.Message);
        return Encoding.UTF8.GetString(Assert.Single(Assert.Single(Document!.Entities).Components).Payload);
    }
    private static void Check(FixedSeries Series){
        var Source=Create(Series);
        var Saved=Source.CaptureSnapshot(1,EventHash);
        var Target=Create(new(){ Count=-1,Depth=[Raw(8)],Wide=[default],Widest=[default,default] });
        Restore(Target,Saved);
        var Actual=Read(Target);
        Assert.Equal(Series.Count,Actual.Count);
        Assert.Equal(Series.Depth,Actual.Depth);
        Assert.Equal(Series.Wide,Actual.Wide);
        Assert.Equal(Series.Widest,Actual.Widest);
        Assert.Equal(Source.ComputeStateHash(),Target.ComputeStateHash());
        Assert.Equal(Saved,Target.CaptureSnapshot(1,EventHash));
    }
}
