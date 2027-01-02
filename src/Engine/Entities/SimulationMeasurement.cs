using System.Diagnostics;
using System.Globalization;
using System.Text;
using AIGameEngine.Execution;

namespace AIGameEngine.Entities;

/// <summary>測った区間 1 つ分の合計。時間はナノ秒。</summary>
public readonly record struct SimulationSectionTime(SystemPhase Phase,string Name,int Calls,long TotalNanoseconds,long MaximumNanoseconds);

/// <summary>固定ティック 1 回が終わった時点の、<c>World</c> の状態の要約値。</summary>
public readonly record struct SimulationTickHash(ulong Tick,string Hash);

/// <summary>
/// シミュレーションの測定（診断用）。生成されたループが、<see cref="World.Measurement"/> に入っているときだけ使う。
/// 時間は、システムと構造変更の区間ごとに分ける。要約値は固定ティックごとに求め、2 回の実行を <see cref="FirstDifference"/> で比べる。
/// 要約値の計算はキャッシュの中身を変えるので、時間を測る実行とは分ける。
/// フレームごとの細かい記録は <see cref="FrameRecorder"/> に渡す。
/// </summary>
/// <name ja="シミュレーション測定" en="Simulation measurement" es="Medición de simulación" zh="模拟测量" ko="시뮬레이션 측정"/>
public sealed class SimulationMeasurement(bool MeasuresTimes,bool HashesTicks,FrameRecorder?Recorder=null){
    /// <summary>区間ごとの時間を書き出すファイル。</summary>
    public const string TimingsVariable="CGE_SYSTEM_TIMINGS";
    /// <summary>ティックごとの要約値を書き出すファイル。</summary>
    public const string HashesVariable="CGE_STATE_HASHES";
    /// <summary>直近のフレームの記録を、終わるときに JSON で書き出すファイル。</summary>
    public const string ProfileVariable="CGE_PROFILE";
    public const string StructuralChanges="(構造変更)";

    private sealed class Section(SystemPhase Phase,string Name){
        public readonly SystemPhase Phase=Phase;
        public readonly string Name=Name;
        public int Calls;
        public long Total;
        public long Maximum;
    }

    private static readonly string[]PhaseNames=Enum.GetNames<SystemPhase>();

    private readonly Dictionary<(SystemPhase Phase,string Name),Section>Sections=[];
    private readonly List<Section>Order=[];
    private readonly List<SimulationTickHash>TickHashes=[];
    private readonly string?TimingsPath;
    private readonly string?HashesPath;
    private readonly string?ProfilePath;
    private Section?Current;
    private long Started;

    private SimulationMeasurement(string?TimingsPath,string?HashesPath,string?ProfilePath):this(TimingsPath is not null,HashesPath is not null,ProfilePath is null?null:new FrameRecorder()){
        this.ProfilePath=ProfilePath;
        this.TimingsPath=TimingsPath;
        this.HashesPath=HashesPath;
    }

    /// <summary>環境変数で書き出し先が指定されていれば作る。</summary>
    public static SimulationMeasurement?FromEnvironment(){
        var Timings=Environment.GetEnvironmentVariable(TimingsVariable) is {Length:>0}First?First:null;
        var Hashes=Environment.GetEnvironmentVariable(HashesVariable) is {Length:>0}Second?Second:null;
        var Profile=Environment.GetEnvironmentVariable(ProfileVariable) is {Length:>0}Third?Third:null;
        return Timings is null&&Hashes is null&&Profile is null?null:new SimulationMeasurement(Timings,Hashes,Profile);
    }

    /// <name ja="時間を測る" en="Measure times" es="Medir tiempos" zh="测量时间" ko="시간 측정"/>
    public bool MeasuresTimes{get;}=MeasuresTimes;
    /// <name ja="ティックの要約値を取る" en="Hash ticks" es="Hash de ticks" zh="计算 Tick 哈希" ko="틱 해시 계산"/>
    public bool HashesTicks{get;}=HashesTicks;
    /// <name ja="フレーム記録器" en="Frame recorder" es="Grabador de fotogramas" zh="帧记录器" ko="프레임 기록기"/>
    public FrameRecorder?Recorder{get;}=Recorder;
    public int Ticks{get;private set;}
    public IReadOnlyList<SimulationTickHash>Hashes=>this.TickHashes;

    /// <summary>区間を始める。前の区間が続いていれば、同じ時刻で終える。</summary>
    public void Begin(SystemPhase Phase,string Name){
        this.Recorder?.Begin(PhaseNames[(int)Phase],Name);
        if(!this.MeasuresTimes){return;}
        this.EndTime();
        if(!this.Sections.TryGetValue((Phase,Name),out var Next)){
            Next=new Section(Phase,Name);
            this.Sections.Add((Phase,Name),Next);
            this.Order.Add(Next);
        }
        this.Current=Next;
        this.Started=Stopwatch.GetTimestamp();
    }

    public void End(){
        this.Recorder?.End();
        this.EndTime();
    }

    /// <summary>今の区間が扱う行や命令の数を、記録に足す。</summary>
    public void AddRows(int Rows)=>this.Recorder?.AddRows(Rows);
    public void BeginFrame()=>this.Recorder?.BeginFrame();
    public void EndFrame()=>this.Recorder?.EndFrame();
    public void BeginTick()=>this.Recorder?.BeginTick();

    private void EndTime(){
        if(this.Current is not {}Section){return;}
        var Elapsed=Stopwatch.GetTimestamp()-this.Started;
        Section.Calls++;
        Section.Total+=Elapsed;
        Section.Maximum=Math.Max(Section.Maximum,Elapsed);
        this.Current=null;
    }

    public void EndTick(ulong Tick,string?Hash){
        this.Ticks++;
        this.Recorder?.EndTick(Tick);
        if(Hash is not null){this.TickHashes.Add(new(Tick,Hash));}
    }

    /// <summary>それまでの記録を捨てる。準備の回を結果から除くときに使う。</summary>
    public void Reset(){
        this.Current=null;
        this.Sections.Clear();
        this.Order.Clear();
        this.TickHashes.Clear();
        this.Ticks=0;
    }

    /// <summary>区間ごとの合計を、最初に動いた順で返す。</summary>
    public SimulationSectionTime[]GetTimes()=>[..this.Order.Select(static Section=>
        new SimulationSectionTime(Section.Phase,Section.Name,Section.Calls,Nanoseconds(Section.Total),Nanoseconds(Section.Maximum)))];

    /// <summary>2 回の実行で要約値が最初に食い違ったティック。すべて一致すれば null。片方が短いときは、その次のティックを返す。</summary>
    public static ulong?FirstDifference(IReadOnlyList<SimulationTickHash>First,IReadOnlyList<SimulationTickHash>Second){
        var Shared=Math.Min(First.Count,Second.Count);
        for(var Index=0;Index<Shared;Index++){
            if(First[Index]!=Second[Index]){return First[Index].Tick;}
        }
        if(First.Count==Second.Count){return null;}
        return First.Count>Shared?First[Shared].Tick:Second[Shared].Tick;
    }

    /// <summary>環境変数で指定された書き出し先へ、タブ区切りで書く。要約値に入らない部品は、一致の意味が変わるので名前を最後に書く。</summary>
    public void Write(IReadOnlyList<string>ExcludedComponents,IReadOnlyDictionary<string,string>?SerialReasons=null){
        if(this.ProfilePath is not null){this.Recorder!.Write(this.ProfilePath,WorkerThreads.Count,SerialReasons);}
        if(this.TimingsPath is not null){
            StringBuilder Text=new("phase\tname\tcalls\ttotalNanoseconds\tmaximumNanoseconds\n");
            foreach(var Time in this.GetTimes()){
                Text.Append(CultureInfo.InvariantCulture,$"{Time.Phase}\t{Time.Name}\t{Time.Calls}\t{Time.TotalNanoseconds}\t{Time.MaximumNanoseconds}\n");
            }
            File.WriteAllText(this.TimingsPath,Text.ToString());
        }
        if(this.HashesPath is not null){
            StringBuilder Text=new("tick\thash\n");
            foreach(var Entry in this.TickHashes){Text.Append(CultureInfo.InvariantCulture,$"{Entry.Tick}\t{Entry.Hash}\n");}
            foreach(var Name in ExcludedComponents){Text.Append(CultureInfo.InvariantCulture,$"excluded\t{Name}\n");}
            File.WriteAllText(this.HashesPath,Text.ToString());
        }
    }

    private static long Nanoseconds(long Elapsed)=>(long)((Int128)Elapsed*1_000_000_000/Stopwatch.Frequency);
}
