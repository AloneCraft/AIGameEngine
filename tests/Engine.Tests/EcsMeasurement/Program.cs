using System.Diagnostics;
using AIGameEngine.Authoring;
using AIGameEngine.Entities;
using AIGameEngine.Entities.Measurement;
using AIGameEngine.Execution;
using AIGameEngine.Generated;

namespace AIGameEngine.EcsMeasurement;

using World=AIGameEngine.Entities.World;

internal static class EcsMeasurementRunner{
    internal static int RunMain(string[] args){
// 使い方:
//   時間 <シーン> [ティック数]        1 ティックの平均時間（3 回のうち短い方）と、区間ごとの内訳
//   要約 <シーン> [ティック数] [出力]  2 回動かし、全ティックの要約値を比べる。出力を渡すと書き出す
//   記録 <シーン> <ティック数> <出力>  ティックごとの細かい記録を JSON で書き出す
//   比較 <シーン> [ティック数]        1 本と設定どおりの本数で 3 回ずつ記録し、並列化率と、1 本で動く処理を並べる
//   手間 <シーン> [ティック数]        記録の有無を交互に測り、遅れの割合を出す
// シーン: 広い / 多種 / 混在 / 入れ替わり / 追いかけ
// 環境変数 ECS_MEASURE_CPU に論理 CPU の番号を渡すと、そこだけで時間を測る。速さの違うコアが混ざる CPU で、2 つの版を比べるときに使う。
// 環境変数 ECS_MEASURE_PAUSE にミリ秒を渡すと、ティックの間に休む。実際のゲームのように、作業スレッドが眠ってから起きる条件になる。
Console.OutputEncoding=System.Text.Encoding.UTF8;
if(args.Length<2||args[0] is not ("時間" or "要約" or "記録" or "比較" or "手間")||args[0]=="記録"&&args.Length!=4||!Scenes.All.TryGetValue(args[1],out var Scene)){
    Console.Error.WriteLine("使い方: 時間|要約|記録|比較|手間 <"+string.Join("|",Scenes.All.Keys)+"> [ティック数] [要約の出力ファイル]");
    return 2;
}
switch(args[0]){
    case "記録":return Record(Scene,int.Parse(args[2]),args[3]);
    case "比較":return Compare(args[1],args.Length>2?int.Parse(args[2]):Scene.TimedTicks);
    case "手間":return Overhead(Scene,args.Length>2?int.Parse(args[2]):Scene.TimedTicks);
}
return args[0]=="時間"?Time(Scene,args.Length>2?int.Parse(args[2]):Scene.TimedTicks):Hash(Scene,args.Length>2?int.Parse(args[2]):Scene.HashedTicks,args.Length>3?args[3]:null);
    }

static int Time(Scene Scene,int Ticks){
    const int Runs=3;
    if(OperatingSystem.IsWindows()&&int.TryParse(Environment.GetEnvironmentVariable("ECS_MEASURE_CPU"),out var Cpu)){
        using var Self=Process.GetCurrentProcess();
        Self.ProcessorAffinity=(nint)(1L<<Cpu);
        Self.PriorityClass=ProcessPriorityClass.AboveNormal;
    }
    _=int.TryParse(Environment.GetEnvironmentVariable("ECS_MEASURE_PAUSE"),out var Pause);
    // 同じ入力なら同じ仕事になるので、ティックごとに一番短い回を採り、ほかの処理の割り込みを除く。
    var Best=new long[Ticks];
    Array.Fill(Best,long.MaxValue);
    var Alive=0;
    var All=0L;
    for(var Repeat=0;Repeat<Runs;Repeat++){
        using var Run=new Run(Scene);
        for(var Index=0;Index<Scene.WarmupTicks;Index++){Run.Tick();}
        // 全体の時間は、測定の仕組みを外して測る。
        for(var Index=0;Index<Ticks;Index++){
            if(Pause>0){Thread.Sleep(Pause);}
            var Started=Stopwatch.GetTimestamp();
            Run.Tick();
            var Elapsed=Stopwatch.GetTimestamp()-Started;
            All+=Elapsed;
            Best[Index]=Math.Min(Best[Index],Elapsed);
        }
        Alive=Run.World.GetStatistics().AliveEntityCount;
    }
    static double Microseconds(long Value)=>Value*1e6/Stopwatch.Frequency;
    Console.WriteLine($"全体 {Microseconds(Best.Sum())/Ticks:F2} us/ティック  平均 {Microseconds(All)/Ticks/Runs:F2} us  Entity {Alive} ティック {Ticks}");
    if(Pause>0){return 0;}
    using var Measured=new Run(Scene);
    for(var Index=0;Index<Scene.WarmupTicks;Index++){Measured.Tick();}
    Measured.World.Measurement=new SimulationMeasurement(MeasuresTimes:true,HashesTicks:false);
    for(var Index=0;Index<Ticks;Index++){Measured.Tick();}
    var Times=Measured.World.Measurement.GetTimes();
    var Sum=Times.Sum(static Time=>Time.TotalNanoseconds);
    foreach(var Phase in Times.GroupBy(static Time=>Time.Phase)){
        var Total=Phase.Sum(static Time=>Time.TotalNanoseconds);
        Console.WriteLine($"  {Phase.Key} {Total/1e3/Ticks:F2} us {100.0*Total/Sum:F1}%");
        foreach(var Time in Phase.OrderByDescending(static Time=>Time.TotalNanoseconds)){
            Console.WriteLine($"    {Time.Name.Split('.')[^1]} {Time.TotalNanoseconds/1e3/Ticks:F2} us 最大 {Time.MaximumNanoseconds/1e3:F2} us");
        }
    }
    return 0;
}

static int Record(Scene Scene,int Ticks,string Output){
    using var Run=new Run(Scene);
    for(var Index=0;Index<Scene.WarmupTicks;Index++){Run.Tick();}
    FrameRecorder Recorder=new(Ticks);
    Run.World.Measurement=new SimulationMeasurement(MeasuresTimes:false,HashesTicks:false,Recorder);
    for(var Index=0;Index<Ticks;Index++){Run.Tick();}
    Recorder.Write(Output,WorkerThreads.Count,GeneratedSerialReasons.Create());
    return 0;
}

static int Compare(string Name,int Ticks){
    var Folder=Directory.CreateTempSubdirectory("ecs-profile");
    try{
        List<ProfileRecording>One=[],Many=[];
        for(var Repeat=0;Repeat<3;Repeat++){
            foreach(var Single in new[]{true,false}){
                var Output=Path.Combine(Folder.FullName,$"{Repeat}-{Single}.json");
                ProcessStartInfo Info=new(Environment.ProcessPath!){UseShellExecute=false,ArgumentList={"記録",Name,Ticks.ToString(),Output}};
                if(Single){Info.Environment[WorkerThreads.Variable]="1";}
                using var Child=Process.Start(Info)!;
                Child.WaitForExit();
                if(Child.ExitCode!=0){return Child.ExitCode;}
                (Single?One:Many).Add(ProfileRecording.Load(Output));
            }
        }
        Console.Write(ProfileText.Table(ProfileAnalysis.Analyze(Many,One)));
        return 0;
    }finally{Folder.Delete(recursive:true);}
}

static int Overhead(Scene Scene,int Ticks){
    // 同じ World を続けて動かし、記録なしと記録ありを 1 ティックずつ交互に測る。作りかけの状態の差が偏らないように、次の回で入れ替える。
    const int Runs=6;
    long[][]Best=[new long[Ticks],new long[Ticks]];
    foreach(var Times in Best){Array.Fill(Times,long.MaxValue);}
    var Allocated=0L;
    for(var Repeat=0;Repeat<Runs;Repeat++){
        using var Run=new Run(Scene);
        SimulationMeasurement Measurement=new(MeasuresTimes:false,HashesTicks:false,new FrameRecorder());
        for(var Index=0;Index<Scene.WarmupTicks;Index++){
            Run.World.Measurement=Index%2==0?Measurement:null;
            Run.Tick();
        }
        for(var Index=0;Index<Ticks;Index++){
            var Records=(Index+Repeat)%2;
            Run.World.Measurement=Records==1?Measurement:null;
            var Before=GC.GetAllocatedBytesForCurrentThread();
            var Started=Stopwatch.GetTimestamp();
            Run.Tick();
            var Elapsed=Stopwatch.GetTimestamp()-Started;
            var Bytes=GC.GetAllocatedBytesForCurrentThread()-Before;
            Allocated+=Records==1?Bytes:-Bytes;
            Best[Records][Index]=Math.Min(Best[Records][Index],Elapsed);
        }
    }
    var (Off,On)=(Best[0].Sum()*1e6/Stopwatch.Frequency/Ticks,Best[1].Sum()*1e6/Stopwatch.Frequency/Ticks);
    Console.WriteLine($"記録なし {Off:F2} us/ティック  記録あり {On:F2} us  遅れ {100*(On/Off-1):F1}%  確保の差 {Allocated/(double)(Ticks*Runs/2):F0} バイト/ティック");
    return 0;
}

static int Hash(Scene Scene,int Ticks,string?Output){
    static IReadOnlyList<SimulationTickHash> Once(Scene Scene,int Ticks){
        using var Run=new Run(Scene);
        // 記録しながらでも要約値が変わらないことを確かめるときは、環境変数 ECS_MEASURE_RECORD を渡す。
        Run.World.Measurement=new SimulationMeasurement(MeasuresTimes:false,HashesTicks:true,Environment.GetEnvironmentVariable("ECS_MEASURE_RECORD") is null?null:new FrameRecorder());
        for(var Index=0;Index<Ticks;Index++){Run.Tick();}
        return Run.World.Measurement.Hashes;
    }
    // 別々の World なので同時に動かせる。
    var Other=Task.Run(()=>Once(Scene,Ticks));
    var First=Once(Scene,Ticks);
    var Second=Other.Result;
    var Difference=SimulationMeasurement.FirstDifference(First,Second);
    if(Output is not null){File.WriteAllLines(Output,First.Select(static Entry=>$"{Entry.Tick}\t{Entry.Hash}"));}
    Console.WriteLine($"{Ticks} ティック、異なる要約値 {First.Select(static Entry=>Entry.Hash).Distinct().Count()} 種類、最後 {First[^1].Hash[..16]}、"+(Difference is {} Tick?$"ティック {Tick} で食い違った":"2 回とも一致"));
    if(World.StateHashExcludedComponents.Count>0){Console.WriteLine("要約値に入らない部品: "+string.Join("、",World.StateHashExcludedComponents));}
    return Difference is null?0:1;
}
}

/// <summary>1 つの World と、その生成されたループ。</summary>
internal sealed class Run:IDisposable{
    private State State;
    private GeneratedSystemSet Systems;
    internal World World=>this.State.World;

    internal Run(Scene Scene){
        this.State=new State(new World());
        this.State.Enabled=true;
        Scene.Fill(this.State.World);
    }

    internal void Tick()=>GeneratedGameLoop.RunBakeTick(ref this.State,ref this.Systems);

    public void Dispose(){
        GeneratedGameLoop.Shutdown(ref this.State,ref this.Systems);
    }
}

internal delegate void SceneFill(World World);

internal sealed record Scene(SceneFill Fill,int WarmupTicks,int TimedTicks,int HashedTicks);

/// <summary>形と規模の違うシーン。</summary>
internal static class Scenes{
    internal static readonly Dictionary<string,Scene>All=new(StringComparer.Ordinal){
        // 1 つの構成に 20 万行（チャンク 49 個）。1 行の計算は軽い。ループそのものと変更番号の重さが出る。
        ["広い"]=new(Wide,10,60,6),
        // 構成が 6 種類で、合わせて 384 個。行が少なく、システムを呼ぶ手間の割合が大きい。
        ["多種"]=new(static (World World)=>Varied(World,1),2000,20000,2000),
        // 多種と同じ構成で、合わせて 6144 個。1 つずつは軽いが、まとめれば分ける価値がある。
        ["混在"]=new(static (World World)=>Varied(World,16),500,3000,1000),
        // 2 万個が生まれて消え、構成を移る。構造変更、イベント、親の参照を通る。
        ["入れ替わり"]=new(Churn,250,300,120),
        // 5 万個が、離れた行の位置を読む。State を読むだけのシステムの重さが出る。
        ["追いかけ"]=new(Following,10,100,60),
    };

    private static void Wide(World World){
        for(var Index=0;Index<200_000;Index++){
            World.Create(new MeasurePosition{R=LogicalScalar.FromInt64(Index)},new MeasureVelocity{R=LogicalScalar.FromInt64(Index%7),U=LogicalScalar.FromInt64(Index%50),F=LogicalScalar.One},new Age());
        }
    }

    private static void Varied(World World,int Scale){
        for(var Index=0;Index<64*Scale;Index++){
            Heat Heat=new(){Value=LogicalScalar.FromRatio(Index,64)};
            Charge Charge=new(){Value=LogicalScalar.FromRatio(64-Index,64)};
            Hunger Hunger=new(){Value=Index};
            MeasureVelocity MeasureVelocity=new(){U=LogicalScalar.FromInt64(Index)};
            World.Create(Heat,Charge,Hunger,new Score(),new Age());
            World.Create(Heat,Charge,Hunger,new Score());
            World.Create(Heat,Charge,new Score(),new Age());
            World.Create(Heat,Hunger,new Score());
            World.Create(Heat,Charge,MeasureVelocity);
            World.Create(new MeasurePosition(),MeasureVelocity,Heat,Charge,Hunger,new Score(),new Age());
        }
    }

    private static void Following(World World){
        const int Count=50_000;
        var Targets=new Entity[Count];
        for(var Index=0;Index<Count;Index++){
            Targets[Index]=World.Create(new MeasurePosition{R=LogicalScalar.FromInt64(Index)},new MeasureVelocity{R=LogicalScalar.FromInt64(Index%7),U=LogicalScalar.FromInt64(Index%50)},new Age());
        }
        for(var Index=0;Index<Count;Index++){World.Create(new Chase{Target=Targets[(int)(Index*7919L%Count)]});}
    }

    private static void Churn(World World){
        for(var Index=0;Index<20_000;Index++){
            World.Create(new MeasurePosition{R=LogicalScalar.FromInt64(Index)},new MeasureVelocity{R=LogicalScalar.FromRatio(Index%13,8),U=LogicalScalar.FromInt64(Index%29)},new Life{Remaining=1+Index%200});
        }
    }
}
