using System.Buffers;
using System.Diagnostics;
using System.Text.Json;
using AIGameEngine.Execution;
using AIGameEngine.Runtime.Physics;

namespace AIGameEngine.Entities.Tests;

[Collection(nameof(RowSchedulerSpec))]
public sealed class FrameRecorderSpec{
    [Fact,Trait("Category","Unit")]
    public void Write(){
        {
            //区間、中の処理、ティック、件数が、フレームごとに残る
            FrameRecorder Recorder=new();
            for(var Frame=0;Frame<3;Frame++){
                Recorder.BeginFrame();
                Assert.Same(Recorder,FrameRecorder.Active);
                Recorder.BeginTick();
                Recorder.Begin("Group","Outer");
                Recorder.AddRows(7);
                var Token=FrameRecorder.Enter("Inner",Waits:true);
                FrameRecorder.Leave(Token,Rows:2);
                Recorder.Begin("Group","Next");
                Recorder.End();
                Recorder.EndTick(5);
                Recorder.EndFrame();
                Assert.Null(FrameRecorder.Active);
            }
            using var Json=Read(Recorder,new Dictionary<string,string>{["Outer"]="why"});
            Assert.Equal(["Outer","Inner","Next"],Json.RootElement.GetProperty("sections").EnumerateArray().Select(static S=>S.GetProperty("name").GetString()));
            Assert.Equal("why",Json.RootElement.GetProperty("sections")[0].GetProperty("serialReason").GetString());
            Assert.True(Json.RootElement.GetProperty("sections")[1].GetProperty("waits").GetBoolean());
            Assert.Equal([0,1,2],Json.RootElement.GetProperty("frames").EnumerateArray().Select(static F=>F[0].GetInt32()));
            Assert.All(Json.RootElement.GetProperty("frames").EnumerateArray(),static F=>Assert.Equal(1,F[3].GetInt32()));
            var First=Records(Json).Where(static R=>R[0].GetInt32()==0).Select(static R=>(R[1].GetInt32(),R[2].GetInt32(),R[5].GetInt32()));
            Assert.Equal([(0,1,2),(0,0,7),(0,2,0),(4,-1,5)],First);
        }
        {
            //測っていないときは、何もしない
            Assert.Null(FrameRecorder.Active);
            Assert.Equal(-1,FrameRecorder.Enter("Nothing"));
            FrameRecorder.Leave(-1);
        }
        {
            //途中で抜けて開いたままの区間は、次のフレームを始めるときに閉じる
            FrameRecorder Recorder=new();
            Recorder.BeginFrame();
            Recorder.Begin("Group","Open");
            _=FrameRecorder.Enter("Deep");
            Recorder.BeginFrame();
            Recorder.EndFrame();
            using var Json=Read(Recorder);
            Assert.Equal(2,Json.RootElement.GetProperty("frames").GetArrayLength());
            Assert.Equal(2,Records(Json).Count());
        }
        {
            //古いフレームから上書きし、一部が欠けたフレームは書き出さない
            FrameRecorder Recorder=new(FrameCapacity:4,RecordCapacity:16);
            void Fill(int Count){
                for(var Frame=0;Frame<Count;Frame++){
                    Recorder.BeginFrame();
                    for(var Index=0;Index<5;Index++){Recorder.Begin("Group","Same");}
                    Recorder.EndFrame();
                }
            }
            Fill(10);
            using var Json=Read(Recorder);
            Assert.Equal([7,8,9],Json.RootElement.GetProperty("frames").EnumerateArray().Select(static F=>F[0].GetInt32()));
            Assert.All(Records(Json).GroupBy(static R=>R[0].GetInt32()),static Frame=>Assert.Equal(5,Frame.Count()));
            {
                //フレームの中で確保した量を、そのフレームに書く。外で確保した分は入れない
                FrameRecorder Counting=new();
                var Kept=new byte[3][];
                for(var Frame=0;Frame<3;Frame++){
                    Counting.BeginFrame();
                    if(Frame==1){Kept[Frame]=new byte[1_000_000];}
                    Counting.EndFrame();
                    if(Frame==1){Kept[2]=new byte[1_000_000];}
                }
                using var Counted=Read(Counting);
                long[]Sizes=[..Counted.RootElement.GetProperty("frames").EnumerateArray().Select(static F=>F[4].GetInt64())];
                Assert.InRange(Sizes[0],0,900_000);
                Assert.InRange(Sizes[1],1_000_000,1_900_000);
                Assert.InRange(Sizes[2],0,900_000);
                GC.KeepAlive(Kept);
            }
            //名前が出そろった後は確保しない
            var Before=GC.GetAllocatedBytesForCurrentThread();
            Fill(100);
            Assert.Equal(0,GC.GetAllocatedBytesForCurrentThread()-Before);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void AddWork(){
        {
            //分けて動かすと、使った本数と、全部の仕事がどれかのスレッドに残る
            foreach(var Workers in new[]{1,2,8}){
                using RowScheduler Scheduler=new(Workers,new RowSchedulerOverride(64));
                NamedLoop Loop=new();
                RowBatch Batch=new();
                FrameRecorder Recorder=new();
                Recorder.BeginFrame();
                Recorder.Begin("Group","A + B");
                Batch.Begin();
                Batch.Add(Loop,6400);
                Batch.Add(Loop,640);
                Scheduler.Run(Batch,Recorder);
                Recorder.EndFrame();
                using var Json=Read(Recorder);
                var Section=Records(Json).Single(static R=>R[1].GetInt32()==0);
                Assert.Equal((7040,Workers),(Section[5].GetInt32(),Section[6].GetInt32()));
                Assert.Equal([6400,640],Records(Json).Where(static R=>R[1].GetInt32()==3).Select(static R=>R[5].GetInt32()));
                var Work=Records(Json).Where(static R=>R[1].GetInt32()==2).ToArray();
                Assert.Equal(Workers==1?0:110,Work.Sum(static R=>R[7].GetInt32()));
                Assert.InRange(Work.Length,Workers==1?0:1,Workers==1?0:Workers);
                if(Workers>1){
                    var Split=Records(Json).Single(static R=>R[1].GetInt32()==1);
                    Assert.All(Work,R=>Assert.True(R[3].GetInt64()>=Split[3].GetInt64()&&R[3].GetInt64()+R[4].GetInt64()<=Split[3].GetInt64()+Split[4].GetInt64()));
                }
            }
        }
        {
            //仕事の例外でも、記録が壊れず、次も使える
            using RowScheduler Scheduler=new(4,new RowSchedulerOverride(64));
            FrameRecorder Recorder=new();
            RowBatch Batch=new();
            for(var Frame=0;Frame<2;Frame++){
                Recorder.BeginFrame();
                Recorder.Begin("Group","Failing");
                Batch.Begin();
                Batch.Add(new NamedLoop{Fails=Frame==0},6400);
                if(Frame==0){Assert.Throws<InvalidOperationException>(()=>Scheduler.Run(Batch,Recorder));}
                else{Scheduler.Run(Batch,Recorder);}
                Recorder.EndFrame();
            }
            using var Json=Read(Recorder);
            Assert.Equal(100,Records(Json).Where(static R=>R[0].GetInt32()==1&&R[1].GetInt32()==2).Sum(static R=>R[7].GetInt32()));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void RecordsThePhysicsStep(){
        //移動、接触を探す処理、解く処理の区間が残り、解く処理は動いたスレッドごとに残る。記録の有無で状態は変わらない
        static DeterministicPhysicsWorld Fill(DeterministicPhysicsWorld World){
            void Add(int Id,int?Mass,Logical.Vector3 Position,Logical.Vector3 Half)=>
                Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(new Entity(Id,1),(ulong)Id,new Collider{Shape=ColliderShape.Box,HalfExtents=Half},
                    Mass is {}Value?new RigidBody{MotionType=PhysicsMotionType.Dynamic,Mass=Value,GravityFactor=1}:null,Position,LogicalQuaternion.Identity,PhysicsVelocity.Zero)));
            Add(1,null,new(0,-1,0),new(400,1,4));
            for(var Index=0;Index<64;Index++){Add(Index+2,1,new(Index*4-128,LogicalScalar.FromRatio(1,2),0),new(LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2)));}
            return World;
        }
        var Plain=Fill(new(4));
        var Recorded=Fill(new(4));
        FrameRecorder Recorder=new();
        for(var Tick=1UL;Tick<=5;Tick++){
            Plain.Step(Tick);
            Recorder.BeginFrame();
            Recorded.Step(Tick);
            Recorder.EndFrame();
        }
        for(var Id=2;Id<66;Id++){
            Assert.True(Plain.TryGetBodyState(new Entity(Id,1),out var Expected));
            Assert.True(Recorded.TryGetBodyState(new Entity(Id,1),out var Actual));
            Assert.Equal(Expected,Actual);
        }
        using var Json=Read(Recorder);
        Assert.Equal(["(位置の更新)","(接触を探す)","(接触を解く)","(範囲の更新)"],Json.RootElement.GetProperty("sections").EnumerateArray().Select(static S=>S.GetProperty("name").GetString()));
        Assert.Contains(Records(Json),static R=>R[1].GetInt32()==1&&R[5].GetInt32()>=64&&R[7].GetInt32()==64);
        //解く処理は、触れている塊ごとに 1 つの仕事になる。探す処理の分け方は時間で決まるので数えない
        var Solving=Json.RootElement.GetProperty("sections").EnumerateArray().Single(static S=>S.GetProperty("name").GetString()=="(接触を解く)").GetProperty("id").GetInt32();
        Assert.Equal(64,Records(Json).Where(R=>R[0].GetInt32()==4&&R[1].GetInt32()==2&&R[2].GetInt32()==Solving).Sum(static R=>R[7].GetInt32()));

        //本数を渡さなければ、ゲームのスレッド数の設定に従う。論理 CPU の数は使わない
        var Default=Fill(new());
        FrameRecorder DefaultRecorder=new();
        DefaultRecorder.BeginFrame();
        Default.Step(1);
        DefaultRecorder.EndFrame();
        using var DefaultJson=Read(DefaultRecorder);
        var DefaultSolving=DefaultJson.RootElement.GetProperty("sections").EnumerateArray().Single(static S=>S.GetProperty("name").GetString()=="(接触を解く)").GetProperty("id").GetInt32();
        var Splits=Records(DefaultJson).Where(R=>R[1].GetInt32()==1&&R[2].GetInt32()==DefaultSolving).Select(static R=>R[6].GetInt32());
        Assert.Equal(WorkerThreads.Count==1?[]:[WorkerThreads.Count],Splits);
        foreach(var World in new[]{Plain,Recorded,Default}){World.ReleaseWorkers();}
    }

    private static JsonDocument Read(FrameRecorder Recorder,IReadOnlyDictionary<string,string>?Reasons=null){
        ArrayBufferWriter<byte>Output=new();
        Recorder.Write(Output,8,Reasons);
        return JsonDocument.Parse(Output.WrittenMemory);
    }

    private static IEnumerable<JsonElement>Records(JsonDocument Json)=>
        Json.RootElement.GetProperty("lanes").EnumerateArray().SelectMany(static Lane=>Lane.GetProperty("records").EnumerateArray());

    private sealed class NamedLoop:RowLoop{
        internal bool Fails;
        public override string Name=>"Loop";
        public override void Execute(int Worker,int Job,int Start,int End){
            if(this.Fails&&Job==50){throw new InvalidOperationException();}
            Thread.SpinWait(200);
        }
    }
}
