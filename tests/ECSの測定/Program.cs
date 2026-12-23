using System.Diagnostics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Entities.Measurement;
using CSharpGameEngine.Generated;

// 使い方:
//   時間 <シーン> [ティック数]        1 ティックの平均時間（3 回のうち短い方）と、区間ごとの内訳
//   要約 <シーン> [ティック数] [出力]  2 回動かし、全ティックの要約値を比べる。出力を渡すと書き出す
// シーン: 広い / 多種 / 入れ替わり
// 環境変数 ECS_MEASURE_CPU に論理 CPU の番号を渡すと、そこだけで時間を測る。速さの違うコアが混ざる CPU で、2 つの版を比べるときに使う。
Console.OutputEncoding=System.Text.Encoding.UTF8;
if(args.Length<2||args[0] is not ("時間" or "要約")||!Scenes.All.TryGetValue(args[1],out var Scene)){
    Console.Error.WriteLine("使い方: 時間|要約 <"+string.Join("|",Scenes.All.Keys)+"> [ティック数] [要約の出力ファイル]");
    return 2;
}
return args[0]=="時間"?Time(Scene,args.Length>2?int.Parse(args[2]):Scene.TimedTicks):Hash(Scene,args.Length>2?int.Parse(args[2]):Scene.HashedTicks,args.Length>3?args[3]:null);

static int Time(Scene Scene,int Ticks){
    const int Runs=3;
    if(OperatingSystem.IsWindows()&&int.TryParse(Environment.GetEnvironmentVariable("ECS_MEASURE_CPU"),out var Cpu)){
        using var Self=Process.GetCurrentProcess();
        Self.ProcessorAffinity=(nint)(1L<<Cpu);
        Self.PriorityClass=ProcessPriorityClass.AboveNormal;
    }
    // 同じ入力なら同じ仕事になるので、ティックごとに一番短い回を採り、ほかの処理の割り込みを除く。
    var Best=new long[Ticks];
    Array.Fill(Best,long.MaxValue);
    var Alive=0;
    for(var Repeat=0;Repeat<Runs;Repeat++){
        using var Run=new Run(Scene);
        for(var Index=0;Index<Scene.WarmupTicks;Index++){ Run.Tick(); }
        // 全体の時間は、測定の仕組みを外して測る。
        for(var Index=0;Index<Ticks;Index++){
            var Started=Stopwatch.GetTimestamp();
            Run.Tick();
            Best[Index]=Math.Min(Best[Index],Stopwatch.GetTimestamp()-Started);
        }
        Alive=Run.World.GetStatistics().AliveEntityCount;
    }
    static double Microseconds(long Value)=>Value*1e6/Stopwatch.Frequency;
    Console.WriteLine($"全体 {Microseconds(Best.Sum())/Ticks:F2} us/ティック  Entity {Alive} ティック {Ticks}");
    using var Measured=new Run(Scene);
    for(var Index=0;Index<Scene.WarmupTicks;Index++){ Measured.Tick(); }
    Measured.World.Measurement=new SimulationMeasurement(MeasuresTimes:true,HashesTicks:false);
    for(var Index=0;Index<Ticks;Index++){ Measured.Tick(); }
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

static int Hash(Scene Scene,int Ticks,string?Output){
    static IReadOnlyList<SimulationTickHash> Once(Scene Scene,int Ticks){
        using var Run=new Run(Scene);
        Run.World.Measurement=new SimulationMeasurement(MeasuresTimes:false,HashesTicks:true);
        for(var Index=0;Index<Ticks;Index++){ Run.Tick(); }
        return Run.World.Measurement.Hashes;
    }
    // 別々の World なので同時に動かせる。
    var Other=Task.Run(()=>Once(Scene,Ticks));
    var First=Once(Scene,Ticks);
    var Second=Other.Result;
    var Difference=SimulationMeasurement.FirstDifference(First,Second);
    if(Output is not null){ File.WriteAllLines(Output,First.Select(static Entry=>$"{Entry.Tick}\t{Entry.Hash}")); }
    Console.WriteLine($"{Ticks} ティック、異なる要約値 {First.Select(static Entry=>Entry.Hash).Distinct().Count()} 種類、最後 {First[^1].Hash[..16]}、"+(Difference is { } Tick?$"ティック {Tick} で食い違った":"2 回とも一致"));
    if(World.StateHashExcludedComponents.Count>0){ Console.WriteLine("要約値に入らない部品: "+string.Join("、",World.StateHashExcludedComponents)); }
    return Difference is null?0:1;
}

/// <summary>1 つの World と、その生成されたループ。</summary>
internal sealed class Run:IDisposable {
    private readonly WorldOwner Owner=new();
    private State State;
    private GeneratedSystemSet Systems;
    internal ref World World=>ref this.State.World;

    internal Run(Scene Scene){
        this.State=this.Owner.CreateState();
        this.State.Enabled=true;
        Scene.Fill(ref this.State.World);
    }

    internal void Tick()=>GeneratedGameLoop.RunBakeTick(ref this.State,ref this.Systems);

    public void Dispose(){
        GeneratedGameLoop.Shutdown(ref this.State,ref this.Systems);
        this.Owner.Dispose();
    }
}

internal delegate void SceneFill(ref World World);

internal sealed record Scene(SceneFill Fill,int WarmupTicks,int TimedTicks,int HashedTicks);

/// <summary>形と規模の違うシーン。</summary>
internal static class Scenes {
    internal static readonly Dictionary<string,Scene>All=new(StringComparer.Ordinal){
        // 1 つの構成に 20 万行（チャンク 49 個）。1 行の計算は軽い。ループそのものと変更番号の重さが出る。
        ["広い"]=new(Wide,10,60,6),
        // 構成が 6 種類で、合わせて 384 個。行が少なく、システムを呼ぶ手間の割合が大きい。
        ["多種"]=new(Varied,2000,20000,2000),
        // 2 万個が生まれて消え、構成を移る。構造変更、イベント、親の参照を通る。
        ["入れ替わり"]=new(Churn,250,300,120),
    };

    private static void Wide(ref World World){
        for(var Index=0;Index<200_000;Index++){
            World.Create(new Position{ R=LogicalScalar.FromInt64(Index) },new Velocity{ R=LogicalScalar.FromInt64(Index%7),U=LogicalScalar.FromInt64(Index%50),F=LogicalScalar.One },new Age());
        }
    }

    private static void Varied(ref World World){
        for(var Index=0;Index<64;Index++){
            Heat Heat=new(){ Value=LogicalScalar.FromRatio(Index,64) };
            Charge Charge=new(){ Value=LogicalScalar.FromRatio(64-Index,64) };
            Hunger Hunger=new(){ Value=Index };
            Velocity Velocity=new(){ U=LogicalScalar.FromInt64(Index) };
            World.Create(Heat,Charge,Hunger,new Score(),new Age());
            World.Create(Heat,Charge,Hunger,new Score());
            World.Create(Heat,Charge,new Score(),new Age());
            World.Create(Heat,Hunger,new Score());
            World.Create(Heat,Charge,Velocity);
            World.Create(new Position(),Velocity,Heat,Charge,Hunger,new Score(),new Age());
        }
    }

    private static void Churn(ref World World){
        for(var Index=0;Index<20_000;Index++){
            World.Create(new Position{ R=LogicalScalar.FromInt64(Index) },new Velocity{ R=LogicalScalar.FromRatio(Index%13,8),U=LogicalScalar.FromInt64(Index%29) },new Life{ Remaining=1+Index%200 });
        }
    }
}
