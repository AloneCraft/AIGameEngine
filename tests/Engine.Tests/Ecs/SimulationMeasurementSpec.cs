namespace AIGameEngine.Entities.Tests;

public sealed class SimulationMeasurementSpec{
    [Fact,Trait("Category","Unit")]
    public void StateHashFollowsTheStateOfTheWorld(){
        {
            //同じ操作なら一致し、読むだけでは変わらない
            var First=Sample(1f);
            Assert.Equal(First.ComputeStateHash(),First.ComputeStateHash());
            Assert.Equal(First.ComputeStateHash(),Sample(1f).ComputeStateHash());
        }
        {
            //部品の値
            Assert.NotEqual(Sample(1f).ComputeStateHash(),Sample(2f).ComputeStateHash());
        }
        {
            //部品の有効と、Entity の有効
            var Changed=Sample(1f);
            var Entity=Changed.Create(new Position());
            var Enabled=Changed.ComputeStateHash();
            Changed.SetComponentEnabled(Entity,EcsComponentType.Position,false);
            var ComponentDisabled=Changed.ComputeStateHash();
            Changed.SetComponentEnabled(Entity,EcsComponentType.Position,true);
            Changed.SetEntityEnabled(Entity,false);
            Assert.NotEqual(Enabled,ComponentDisabled);
            Assert.NotEqual(Enabled,Changed.ComputeStateHash());
            Assert.NotEqual(ComponentDisabled,Changed.ComputeStateHash());
            //変更番号だけの違いは含めない
            Changed.SetEntityEnabled(Entity,true);
            Assert.Equal(Enabled,Changed.ComputeStateHash());
        }
        {
            //保存しない部品も、実行中の状態なので含める
            World First=new();
            World Second=new();
            Entity[]Parents=[First.Create(new Position()),First.Create(new Position())];
            Second.Create(new Position());
            Second.Create(new Position());
            First.Create(new Position(),new Parent{Value=Parents[0]});
            Second.Create(new Position(),new Parent{Value=Parents[1]});
            Assert.NotEqual(First.ComputeStateHash(),Second.ComputeStateHash());
            //入らないのは、実行中だけの参照を持つエンジンの部品だけ。増えたら、比べられない状態が増えたことになる
            Assert.Equal([
                "AIGameEngine.Runtime.Animation.AnimationPlayerRuntime","AIGameEngine.Runtime.Animation.LocomotionRuntime","AIGameEngine.Runtime.Animation.SkeletalMeshRuntime",
                "AIGameEngine.Runtime.Behaviour.SequenceRuntime","AIGameEngine.Runtime.Windows.SplineRuntime","AIGameEngine.Runtime.Windows.TileMapViewRuntime","AIGameEngine.Vehicles.Vehicle"
            ],World.StateHashExcludedComponents.Order(StringComparer.Ordinal));
        }
        {
            //削除の順番だけが違うと、行の順と空き番号の順が変わる
            Assert.NotEqual(Destroyed(0,1).ComputeStateHash(),Destroyed(1,0).ComputeStateHash());
        }
    }

    [Fact,Trait("Category","Unit")]
    public void StateHashIsRejectedWhileASystemRuns(){
        using TrackedLoop Loop=new();
        var Entity=Loop.World.Create(new Tracked{Action=TrackedAction.Hash});

        Loop.Tick();

        Assert.True(Loop.World.TryGetComponent(Entity,out Tracked Result));
        Assert.True(Result.Rejected);
    }

    [Fact,Trait("Category","Unit")]
    public void HashesEachTickOfTheGeneratedLoop(){
        IReadOnlyList<SimulationTickHash>Run(int Runs){
            using TrackedLoop Loop=new();
            Loop.World.Create(new Tracked{Runs=Runs});
            Loop.World.Measurement=new SimulationMeasurement(MeasuresTimes:false,HashesTicks:true);
            for(var Index=0;Index<5;Index++){Loop.Tick();}
            Assert.Equal(5,Loop.World.Measurement.Ticks);
            Assert.Empty(Loop.World.Measurement.GetTimes());
            return Loop.World.Measurement.Hashes;
        }
        var First=Run(0);
        Assert.Equal([0UL,1UL,2UL,3UL,4UL],First.Select(static Entry=>Entry.Tick));
        Assert.Equal(5,First.Select(static Entry=>Entry.Hash).Distinct().Count());
        Assert.Null(SimulationMeasurement.FirstDifference(First,Run(0)));
        Assert.Equal(0UL,SimulationMeasurement.FirstDifference(First,Run(1)));
    }

    [Fact,Trait("Category","Unit")]
    public void TimesEachSystemAndTheStructuralChanges(){
        using TrackedLoop Loop=new();
        Loop.World.Create(new Tracked());
        SimulationMeasurement Measurement=new(MeasuresTimes:true,HashesTicks:false);
        Loop.World.Measurement=Measurement;
        for(var Index=0;Index<3;Index++){Loop.Tick();}

        var Times=Measurement.GetTimes();
        var System=Assert.Single(Times,static Time=>Time.Name.EndsWith(".TrackedSystem",StringComparison.Ordinal));
        Assert.Equal((SystemPhase.FixedSimulation,3),(System.Phase,System.Calls));
        Assert.True(System.TotalNanoseconds>=System.MaximumNanoseconds&&System.MaximumNanoseconds>0);
        Assert.Contains(Times,static Time=>Time.Name==SimulationMeasurement.StructuralChanges);
        Assert.Empty(Measurement.Hashes);

        Measurement.Reset();
        Assert.Empty(Measurement.GetTimes());
        Assert.Equal(0,Measurement.Ticks);
    }

    [Fact,Trait("Category","Unit")]
    public void RecordsEachFrameOfTheGeneratedLoop(){
        using TrackedLoop Loop=new();
        Loop.World.Create(new Tracked());
        AIGameEngine.Execution.FrameRecorder Recorder=new();
        Loop.World.Measurement=new SimulationMeasurement(MeasuresTimes:false,HashesTicks:false,Recorder);
        for(var Index=0;Index<3;Index++){Loop.Tick();}

        System.Buffers.ArrayBufferWriter<byte>Output=new();
        Recorder.Write(Output,1,AIGameEngine.Generated.GeneratedSerialReasons.Create());
        using var Json=System.Text.Json.JsonDocument.Parse(Output.WrittenMemory);
        var Sections=Json.RootElement.GetProperty("sections").EnumerateArray().ToArray();
        var Tracked=Assert.Single(Sections,static S=>S.GetProperty("name").GetString()!.EndsWith(".TrackedSystem",StringComparison.Ordinal));
        Assert.Equal("FixedSimulation",Tracked.GetProperty("group").GetString());
        Assert.Contains("ref State",Tracked.GetProperty("serialReason").GetString());
        Assert.Contains(Sections,static S=>S.GetProperty("name").GetString()==SimulationMeasurement.StructuralChanges);
        Assert.All(Json.RootElement.GetProperty("frames").EnumerateArray(),static F=>Assert.Equal(1,F[3].GetInt32()));
        //システムの区間は 1 ティックに 1 回で、回した行の数が入る
        var Id=Tracked.GetProperty("id").GetInt32();
        Assert.Equal([1,1,1],Json.RootElement.GetProperty("lanes")[0].GetProperty("records").EnumerateArray()
            .Where(R=>R[1].GetInt32()==0&&R[2].GetInt32()==Id).Select(static R=>R[5].GetInt32()));
    }

    [Fact,Trait("Category","Unit")]
    public void FirstDifference(){
        SimulationTickHash[]Hashes=[new(3,"a"),new(4,"b"),new(5,"c")];
        {
            //すべて同じ、どちらも空
            Assert.Null(SimulationMeasurement.FirstDifference(Hashes,[..Hashes]));
            Assert.Null(SimulationMeasurement.FirstDifference([],[]));
        }
        {
            //途中で違う
            Assert.Equal(4UL,SimulationMeasurement.FirstDifference(Hashes,[new(3,"a"),new(4,"x"),new(5,"c")]));
        }
        {
            //片方が短い
            Assert.Equal(5UL,SimulationMeasurement.FirstDifference(Hashes,Hashes[..2]));
            Assert.Equal(3UL,SimulationMeasurement.FirstDifference([],Hashes));
        }
    }

    private static World Sample(float Value){
        World World=new();
        World.Create(new Position{X=Value});
        World.Create(new Position(),new Velocity{Y=3f});
        return World;
    }

    private static World Destroyed(int First,int Second){
        World World=new();
        State State=new(World);
        Entity[]Entities=[World.Create(new Position()),World.Create(new Position()),World.Create(new Position())];
        World.DestroyDeferred(Entities[First]);
        World.PlaybackStructuralChanges(ref State);
        World.DestroyDeferred(Entities[Second]);
        World.PlaybackStructuralChanges(ref State);
        return World;
    }
}
