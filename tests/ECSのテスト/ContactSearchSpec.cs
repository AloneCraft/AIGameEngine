using System.Buffers;
using System.Text.Json;
using CSharpGameEngine.Execution;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>触れている組を複数のスレッドで探しても、1 本で探したときと同じ結果になること。</summary>
[Collection(nameof(RowSchedulerSpec))]
public sealed class ContactSearchSpec {
    private static readonly LogicalScalar Half=LogicalScalar.FromRatio(1,2);

    [Fact,Trait("Category","Unit")]
    public void MatchesTheSingleThread(){
        {
            //形、関節、眠り、途中の追加と削除が混ざる場面。毎ティックの状態、出来事の順番、接触点がすべて同じ
            var Single=Fill(new(1));
            var Expected=Run(Single,null);
            foreach(var Workers in new[]{2,8,20}){
                FrameRecorder Recorder=new();
                var World=Fill(new(Workers));
                var Actual=Run(World,Recorder);
                World.ReleaseWorkers();
                Assert.Equal(Expected.Count,Actual.Count);
                for(var Tick=0;Tick<Expected.Count;Tick++){
                    Assert.True(Expected[Tick].Hash==Actual[Tick].Hash,$"{Workers} 本、{Tick+1} ティック目の状態が違う");
                    Assert.Equal(Expected[Tick].Events,Actual[Tick].Events);
                    Assert.Equal(Expected[Tick].Contacts,Actual[Tick].Contacts);
                }
                //実際に分けて動かしていること
                foreach(var Section in new[]{"(接触を探す)","(位置の更新)","(範囲の更新)"}){ Assert.True(HasSplit(Recorder,Section),$"{Workers} 本で {Section} が分かれていない"); }
            }
            Assert.True(Single.CollectContactManifolds([])>50);
        }
        {
            //やり直しても、前の結果や借りたスレッドに頼らない
            var World=Fill(new(8));
            var First=Run(World,null);
            World.Clear();
            World.ReleaseWorkers();
            Fill(World);
            Assert.Equal(First.Select(static Step=>Step.Hash),Run(World,null).Select(static Step=>Step.Hash));
            World.ReleaseWorkers();
        }
    }

    [Fact,Trait("Category","Unit")]
    public void OverflowWhileSearchingLeavesTheSameState(){
        //途中の剛体の判定で桁あふれしても、そこまでの結果と、取り除いた後の進み方が、本数によらず同じ
        var Expected=RunOverflow(1);
        foreach(var Workers in new[]{8,20,0}){ Assert.Equal(Expected,RunOverflow(Workers)); }
    }

    /// <summary><paramref name="Workers"/> が 0 なら、本数を指定しない（自動）。</summary>
    private static List<string>RunOverflow(int Workers){
        var World=Fill(Workers==0?new():new(Workers));
        //分けるかどうかは前の回の時間で決まるので、先に数回進める
        for(var Tick=1UL;Tick<=3;Tick++){ World.Step(Tick); }
        //半径が約 100 万の筒どうしは、範囲は求まるが、接触点の計算で桁あふれする。ほかの物から離して置く
        //192 ビットは整数部が 32 ビット広く、同じ大きさではあふれない。長さの 3 乗があふれるように、大きさと距離を 2^11 倍にする
        var Scale=LogicalScalar.TotalBits==192?1L<<11:1L;
        var Size=LogicalScalar.FromInt64((1L<<20)*Scale);
        var Huge=new Collider { Shape=ColliderShape.Capsule,Radius=Size,HalfHeight=Size };
        var Far=LogicalScalar.FromInt64(1_000_000_000*Scale);
        Add(World,4,Huge,null,new(Far,0,0));
        Add(World,85000,Huge,1,new(Far+Size,Size/2,Size/3));
        List<string>Result=[];
        var Error=Assert.Throws<OverflowException>(()=>World.Step(4));
        //分けて動かした回で起きたこと。分けたときだけ、仕事の後のまとめから投げる
        if(Workers>1){ Assert.Contains("ContactSearch.Complete",Error.StackTrace); }
        Snapshot(World,Result);
        Assert.True(World.Remove(new Entity(85000,1)));
        for(var Tick=5UL;Tick<=12;Tick++){
            World.Step(Tick);
            Snapshot(World,Result);
        }
        World.ReleaseWorkers();
        return Result;
    }

    private static void Snapshot(DeterministicPhysicsWorld World,List<string>Result){
        List<PhysicsContactManifold>Contacts=[];
        World.CollectContactManifolds(Contacts);
        Result.Add(World.ComputeStateHash().ToString("x16"));
        Result.AddRange(World.Events.ToArray().Select(static Event=>Event.ToString()));
        Result.AddRange(Contacts.Select(static Contact=>Contact.ToString()));
    }

    private static List<(ulong Hash,PhysicsEvent[] Events,string[] Contacts)>Run(DeterministicPhysicsWorld World,FrameRecorder?Recorder){
        List<(ulong,PhysicsEvent[],string[])>Result=[];
        List<PhysicsContactManifold>Contacts=[];
        for(var Tick=1UL;Tick<=40;Tick++){
            //床に置いた物を眠らせ、後から起こす物をぶつける
            if(Tick==5){ for(var Id=0;Id<20;Id++){ World.Commands.Sleep(Tick,1,(uint)Id,new Entity(500+Id,1)); } }
            if(Tick==15){ for(var Id=10;Id<60;Id+=7){ Assert.True(World.Remove(new Entity(Id,1))); } }
            if(Tick==20){ for(var Id=0;Id<20;Id++){ Add(World,1000+Id,new Collider { Shape=ColliderShape.Sphere,Radius=Half },1,new(Id*2-10,LogicalScalar.FromRatio(17,10),20)); } }
            Recorder?.BeginFrame();
            World.Step(Tick);
            Recorder?.EndFrame();
            Contacts.Clear();
            World.CollectContactManifolds(Contacts);
            Result.Add((World.ComputeStateHash(),World.Events.ToArray(),Contacts.Select(static Contact=>Contact.ToString()).ToArray()));
        }
        return Result;
    }

    private static DeterministicPhysicsWorld Fill(DeterministicPhysicsWorld World){
        if(!World.Shapes.TryGet("floor",out _)){ AddShapes(World.Shapes); }
        Add(World,1,new Collider { Shape=ColliderShape.StaticTriangleMesh,Asset="floor" },null,Logical.Vector3.Zero);
        Add(World,2,new Collider { Shape=ColliderShape.Box,HalfExtents=new(1,4,12) },null,new(-13,0,0));
        Add(World,3,new Collider { Shape=ColliderShape.Box,HalfExtents=new(30,1,2) },null,new(0,-1,20));
        for(var Index=0;Index<20;Index++){ Add(World,500+Index,new Collider { Shape=ColliderShape.Box,HalfExtents=new(Half,Half,Half) },1,new(Index*2-10,Half,20)); }
        for(var Index=0;Index<150;Index++){
            Collider Shape=(Index%6) switch {
                0=>new(){ Shape=ColliderShape.Box,HalfExtents=new(Half,Half,Half) },
                1=>new(){ Shape=ColliderShape.Sphere,Radius=Half },
                2=>new(){ Shape=ColliderShape.Capsule,Radius=LogicalScalar.FromRatio(1,4),HalfHeight=LogicalScalar.FromRatio(1,4) },
                3=>new(){ Shape=ColliderShape.ConvexAsset,Asset="rock" },
                4=>new(){ Shape=ColliderShape.Compound,Asset="pair" },
                _=>new(){ Shape=ColliderShape.Box,HalfExtents=new(Half,LogicalScalar.FromRatio(1,4),Half),IsTrigger=Index%24==5 },
            };
            var Layer=Index/50;
            var Step=LogicalScalar.FromRatio(9,8);
            Add(World,Index+10,Shape,1+Index%3,new((Index%10-5)*Step+LogicalScalar.FromRatio(Layer,5),1+Layer*Step,(Index/10%5-2)*Step));
        }
        return World;
    }

    private static void AddShapes(PhysicsShapeCatalog Shapes){
        List<Logical.Vector3>Vertices=[];
        List<int>Indices=[];
        for(var F=0;F<=12;F++){
            for(var R=0;R<=12;R++){ Vertices.Add(new(R*2-12,LogicalScalar.FromRatio((R*7+F*5)%4,8),F*2-12)); }
        }
        for(var F=0;F<12;F++){
            for(var R=0;R<12;R++){
                var At=F*13+R;
                Indices.AddRange([At,At+13,At+1,At+1,At+13,At+14]);
            }
        }
        Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("floor",Vertices,Indices));
        Logical.Vector3[]Corners=[new(Half,Half,Half),new(Half,-Half,-Half),new(-Half,Half,-Half),new(-Half,-Half,Half)];
        var Rock=PhysicsShapeAsset.CreateConvexPolyhedron("rock",Corners,[0,1,2,0,3,1,0,2,3,1,3,2]);
        Shapes.Add(Rock);
        var Side=PhysicsShapeAsset.CreateConvexPolyhedron("side",Corners.Select(static Corner=>Corner+new Logical.Vector3(Half,0,0)).ToArray(),[0,1,2,0,3,1,0,2,3,1,3,2]);
        Shapes.Add(PhysicsShapeAsset.CreateCompound("pair",[Rock,Side]));
    }

    private static void Add(DeterministicPhysicsWorld World,int Id,Collider Collider,int?Mass,Logical.Vector3 Position)=>
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(new Entity(Id,1),(ulong)Id,Collider,
            Mass is { }Value?new RigidBody { MotionType=PhysicsMotionType.Dynamic,Mass=Value }:null,Position,LogicalQuaternion.Identity,PhysicsVelocity.Zero)));

    private static bool HasSplit(FrameRecorder Recorder,string Name){
        ArrayBufferWriter<byte>Output=new();
        Recorder.Write(Output,8,null);
        using var Json=JsonDocument.Parse(Output.WrittenMemory);
        //ほかの処理も分かれるので、指定した区間だけを見る
        var Searching=Json.RootElement.GetProperty("sections").EnumerateArray().Where(S=>S.GetProperty("name").GetString()==Name).Select(static S=>S.GetProperty("id").GetInt32()).ToHashSet();
        return Json.RootElement.GetProperty("lanes").EnumerateArray().SelectMany(static Lane=>Lane.GetProperty("records").EnumerateArray())
            .Any(R=>R[1].GetInt32()==1&&Searching.Contains(R[2].GetInt32())&&R[6].GetInt32()>1);
    }
}
