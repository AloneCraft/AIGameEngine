using System.Diagnostics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Execution;
using CSharpGameEngine.Generated;
using 人工人間;
using 人工人間.測定;

// 使い方:
//   測定 全部 [人数…]              人数（省くと 10万、一宮市、100万）とスレッドの数（1、2、4）を変えて、時間、メモリ、要約値を表にする
//   測定 時間 <人数> [月数]         1 か月の時間とメモリ、処理ごとの内訳
//   測定 要約 <人数> [月数]         全部の状態の要約値を書く
// スレッドの数は、環境変数 CGE_WORKER_THREADS で変える。
Console.OutputEncoding=System.Text.Encoding.UTF8;
if(args is ["全部",..]){
    int[]並び=[100_000,380_073,1_000_000];
    if(args.Length>1){ 並び=[..args.Skip(1).Select(int.Parse)]; }
    return 全部(並び);
}
if(args.Length<2||args[0] is not ("時間" or "要約")){
    Console.Error.WriteLine("使い方: 全部 [人数…] | 時間 <人数> [月数] | 要約 <人数> [月数]");
    return 2;
}
var 人数=int.Parse(args[1]);
var 月数=24;
if(args.Length>2){ 月数=int.Parse(args[2]); }
if(args[0]=="要約"){
    using var 組=new 世界(人数);
    組.World.Measurement=new SimulationMeasurement(MeasuresTimes:false,HashesTicks:true);
    for(var 月=0;月<月数;月++){ 組.進める(); }
    var 要約=組.World.Measurement.Hashes;
    Console.WriteLine($"{要約[^1].Hash} {要約.Select(static 一つ=>一つ.Hash).Distinct().Count()}");
    return 0;
}
return 時間(人数,月数);

static int 時間(int 人数,int 月数){
    GC.Collect();
    var 前=GC.GetTotalMemory(true);
    var 時=Stopwatch.StartNew();
    using var 組=new 世界(人数);
    var 作る=時.Elapsed.TotalMilliseconds;
    GC.Collect();
    var 後=GC.GetTotalMemory(true);
    // 最初の数か月は、入れ物の確保と機械語への変換が入るので除く。
    for(var 月=0;月<6;月++){ 組.進める(); }
    var かかった=new double[月数];
    for(var 月=0;月<月数;月++){
        時.Restart();
        組.進める();
        かかった[月]=時.Elapsed.TotalMilliseconds;
    }
    Array.Sort(かかった);
    using var 自分=Process.GetCurrentProcess();
    Console.WriteLine($"{WorkerThreads.Count} {かかった[月数/2]:F2} {かかった[^1]:F2} {(後-前)/1e6:F1} {自分.PeakWorkingSet64/1e6:F0} {組.World.GetStatistics().AliveEntityCount} {作る:F0}");
    組.World.Measurement=new SimulationMeasurement(MeasuresTimes:true,HashesTicks:false);
    for(var 月=0;月<月数;月++){ 組.進める(); }
    foreach(var 一つ in 組.World.Measurement.GetTimes().OrderByDescending(static 一つ=>一つ.TotalNanoseconds)){
        Console.WriteLine($"  {一つ.Name.Split('.')[^1]} {一つ.TotalNanoseconds/1e6/月数:F2} ms");
    }
    return 0;
}

static int 全部(int[]人数の並び){
    int[]本数=[1,2,4];
    Console.WriteLine("| 人数 | スレッド | 1か月の真ん中の時間 (ms) | 最も長い月 (ms) | World のメモリ (MB) | プロセスの最大 (MB) | 生きている物 |");
    Console.WriteLine("|---|---|---|---|---|---|---|");
    List<string>内訳=[];
    foreach(var 人数 in 人数の並び){
        foreach(var 本 in 本数){
            var 行=子を動かす(本,"時間",人数,24);
            var 値=行[0].Split(' ');
            if(int.Parse(値[0])!=本){ throw new InvalidOperationException($"スレッドの数が {本} にならない（{値[0]}）"); }
            Console.WriteLine($"| {人数:N0} | {本} | {値[1]} | {値[2]} | {値[3]} | {値[4]} | {int.Parse(値[5]):N0} |");
            内訳.AddRange([$"{人数:N0} 人、{本} 本の内訳:",..行[1..]]);
        }
    }
    内訳.ForEach(Console.WriteLine);
    // 要約値は時間を測らないので、同時に動かす。
    var 食い違い=false;
    foreach(var 人数 in 人数の並び){
        var 要約=本数.AsParallel().AsOrdered().WithDegreeOfParallelism(本数.Length).Select(本=>子を動かす(本,"要約",人数,3)[0]).ToArray();
        // 種類の数が月の数と違えば、状態が動いていない。
        食い違い|=要約.Distinct().Count()!=1||!要約[0].EndsWith(" 3",StringComparison.Ordinal);
        Console.WriteLine($"{人数:N0} 人の 3 か月後の要約値（{string.Join("、",本数)} 本）: {string.Join(" / ",要約.Select(static 値=>値[..12]))}");
    }
    if(食い違い){ Console.Error.WriteLine("スレッドの数で結果が変わった、または状態が動いていない"); }
    return Convert.ToInt32(食い違い);
}

// どう起動されても、同じ場所にある実行ファイルを子として動かす。
static string?拡張子(){
    if(OperatingSystem.IsWindows()){ return ".exe"; }
    return null;
}

static string[]子を動かす(int 本,string 何を,int 人数,int 月数){
    ProcessStartInfo 情報=new(Path.ChangeExtension(typeof(世界).Assembly.Location,拡張子())){ UseShellExecute=false,RedirectStandardOutput=true,StandardOutputEncoding=System.Text.Encoding.UTF8,ArgumentList={ 何を,$"{人数}",$"{月数}" } };
    情報.Environment[WorkerThreads.Variable]=$"{本}";
    using var 子=Process.Start(情報)!;
    var 文=子.StandardOutput.ReadToEnd();
    子.WaitForExit();
    if(子.ExitCode!=0){ throw new InvalidOperationException($"{何を} {人数} が失敗した"); }
    return 文.Split('\n',StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>単純な作り方の住民を入れた World と、生成されたループ。</summary>
internal sealed class 世界:IDisposable {
    private readonly WorldOwner 持ち主=new();
    private State 状態;
    private GeneratedSystemSet 処理;
    internal ref World World=>ref this.状態.World;

    internal 世界(int 人数){
        this.状態=this.持ち主.CreateState();
        this.状態.Enabled=true;
        入れる(ref this.状態.World,new 単純な作り方(new(統計の置き場())).作る(1,人数));
    }

    internal void 進める()=>GeneratedGameLoop.RunBakeTick(ref this.状態,ref this.処理);

    private static void 入れる(ref World World,人口 人口){
        var 家=new Entity[人口.世帯.Length];
        for(var 番=0;番<家.Length;番++){ 家[番]=World.Create(new 家{ 町=人口.世帯[番].町,家賃=20_000+番%7*5_000 }); }
        var 人=new Entity[人口.人.Length];
        for(var 番=0;番<人.Length;番++){
            ref readonly var 元=ref 人口.人[番];
            人[番]=World.Create(new 素性{ 番号=番,生まれた月=-元.年齢*12-番%12,性=元.性 },new 続柄{ 家=家[元.世帯] },new 仕事{ 年収=元.年収,産業=元.産業,働き=(byte)元.働き,学歴=(byte)元.学歴 },new 財布{ 円=元.年収*2_000L },new 望み());
        }
        // 相手と親は、全員を作った後でつなぐ。
        for(var 番=0;番<人.Length;番++){
            ref readonly var 元=ref 人口.人[番];
            続柄 続柄=new(){ 家=家[元.世帯] };
            if(元.相手>=0){ 続柄.相手=人[元.相手]; }
            if(元.父>=0){ 続柄.父=人[元.父]; }
            if(元.母>=0){ 続柄.母=人[元.母]; }
            if(!World.TrySetComponent(人[番],続柄)){ throw new InvalidOperationException("続柄を書けない"); }
        }
    }

    private static string 統計の置き場(){
        for(var 所=new DirectoryInfo(AppContext.BaseDirectory);所 is not null;所=所.Parent){
            var 候補=Path.Combine(所.FullName,"統計");
            if(Directory.Exists(Path.Combine(候補,"一宮市"))){ return 候補; }
        }
        throw new DirectoryNotFoundException("統計の置き場が見つからない");
    }

    public void Dispose(){
        GeneratedGameLoop.Shutdown(ref this.状態,ref this.処理);
        this.持ち主.Dispose();
    }
}
