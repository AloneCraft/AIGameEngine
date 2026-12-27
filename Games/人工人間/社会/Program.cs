using System.Diagnostics;
using System.Globalization;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Execution;
using 人工人間;
using 人工人間.社会;

// 使い方:
//   社会 進める [人口の数] [くじの数]   本命の作り方で住民を作り、2025年12月まで動かして、実際の年ごとの数と並べる
//   社会 長く <年> [人数]              長い年月を動かし、つじつまを調べる
//   社会 世代 [種の数]                 遺伝の決まりだけを 30 世代回す
//   社会 速さ [人数]                   スレッドの数（1、2、4）を変えて、時間と、結果の要約値を比べる
Console.OutputEncoding=System.Text.Encoding.UTF8;
switch(args){
    case ["進める",..]:return 進める(数(1,4),数(2,5));
    case ["長く",_,..]:return 長く(数(1,0),数(2,決まり.統計.総人口));
    case ["世代",..]:return 世代(数(1,20));
    case ["速さ",..]:return 速さ(数(1,決まり.統計.総人口));
    case ["一回",_]:return 一回(数(1,0));
    default:
        Console.Error.WriteLine("使い方: 進める [人口の数] [くじの数] | 長く <年> [人数] | 世代 [種の数] | 速さ [人数]");
        return 2;
}

int 数(int 番,int なければ){
    if(args.Length<=番){ return なければ; }
    return int.Parse(args[番],CultureInfo.InvariantCulture);
}

static int 進める(int 人口の数,int くじの数){
    const int 月数=63;
    // 世界どうしを並べて動かすので、1 つの世界は 1 本で動かす。
    if(WorkerThreads.Count!=1){ Console.Error.WriteLine($"{WorkerThreads.Variable}=1 を付けて動かす"); return 2; }
    var 住民=new 人口[人口の数];
    本命の作り方 作り方=new(決まり.統計,new(決まり.統計の根));
    Parallel.For(0,人口の数,new ParallelOptions{ MaxDegreeOfParallelism=4 },番=>住民[番]=作り方.作る((ulong)番+1));
    var 結果=new (List<月の記録>記録,SortedDictionary<string,int>検査,string[]文)[人口の数*くじの数];
    Parallel.For(0,結果.Length,new ParallelOptions{ MaxDegreeOfParallelism=4 },番=>{
        using 世界 世界=new(住民[番/くじの数],(ulong)番+1);
        世界.進める(月数);
        string[]文=[];
        if(番==0){ 文=様子(世界); }
        結果[番]=(世界.記録(),検査.する(世界),文);
    });
    var 実際=File.ReadLines(Path.Combine(決まり.統計の根,"一宮市","年ごとの出生と死亡.csv")).Skip(1).Select(static 行=>行.Split(',').Select(int.Parse).ToArray()).ToDictionary(static 行=>行[0]);
    foreach(var (何,列) in ((string,int)[])[("出生",1),("死亡",2)]){
        Console.WriteLine($"{何}（{結果.Length} 通りの平均と、最小〜最大）");
        Console.WriteLine("| 年 | 率で動かした版 | 最小〜最大 | 2020年の数が続く | 2017→2020年の流れが続く | 実際 |");
        Console.WriteLine("|---|---|---|---|---|---|");
        var 外れ=new double[3];
        for(var 年=2021;年<=2025;年++){
            // 0 の月が 2020 年 10 月なので、2021 年 1 月は 3。
            var 年の数=結果.Select(一つ=>一つ.記録.Where(月=>(月.月+9)/12==年-2020).Sum(月=>その年の数(月,列))).ToArray();
            double[]予測=[年の数.Average(),実際[2020][列],実際[2020][列]+(実際[2020][列]-実際[2017][列])/3.0*(年-2020)];
            for(var 番=0;番<3;番++){ 外れ[番]+=Math.Abs(予測[番]/実際[年][列]-1)/5; }
            Console.WriteLine($"| {年} | {予測[0]:N0} | {年の数.Min():N0}〜{年の数.Max():N0} | {予測[1]:N0} | {予測[2]:N0} | {実際[年][列]:N0} |");
        }
        Console.WriteLine($"| 5年の外れの平均 | {外れ[0]:P1} | | {外れ[1]:P1} | {外れ[2]:P1} | |");
    }
    var 初月=結果.Select(static 一つ=>一つ.記録[0]).ToArray();
    Console.WriteLine($"最初の月: 有配偶でない母の出生 {初月.Sum(static 月=>月.有配偶でない母の出生)/(double)初月.Sum(static 月=>月.出生):P1}");
    for(var 年=0;年<5;年++){
        var 組=結果.SelectMany(static 一つ=>一つ.記録).Where(月=>月.月/12==年).ToArray();
        Console.WriteLine($"{年+1} 年目: 有配偶でない母の出生 {組.Sum(static 月=>月.有配偶でない母の出生)/(double)組.Sum(static 月=>月.出生):P1}、父の分からない出生 {組.Sum(static 月=>月.父の分からない出生)/(double)組.Sum(static 月=>月.出生):P1}");
    }
    foreach(var 行 in 結果[0].文){ Console.WriteLine(行); }
    var 悪い=結果.SelectMany(static 一つ=>一つ.検査).ToArray();
    Console.WriteLine($"つじつまの合わない物: {悪い.Sum(static 一つ=>一つ.Value)} 件 {string.Join("、",悪い.Select(static 一つ=>$"{一つ.Key} {一つ.Value}").Distinct())}");
    return Convert.ToInt32(悪い.Length>0);
}

static int 長く(int 年,int 人数){
    using 世界 世界=new(new 単純な作り方(決まり.統計).作る(1,人数),1);
    var 悪い=0;
    var 時=Stopwatch.StartNew();
    foreach(var 行 in 様子(世界)){ Console.WriteLine(行); }
    for(var 今=1;今<=年;今++){
        世界.進める(12);
        if(今%10!=0&&今!=年){ continue; }
        var 結果=検査.する(世界);
        悪い+=結果.Values.Sum();
        Console.WriteLine($"{今} 年後: つじつまの合わない物 {結果.Values.Sum()} 件 {string.Join("、",結果.Select(static 一つ=>$"{一つ.Key} {一つ.Value}"))}");
        foreach(var 行 in 様子(世界)){ Console.WriteLine(行); }
    }
    Console.WriteLine($"{時.Elapsed.TotalSeconds:F0} 秒");
    return Convert.ToInt32(悪い>0);
}

// ひと目で様子が分かる数。
static string[]様子(世界 世界){
    var 月=世界.月;
    var 家族=世界.家族().ToArray();
    var 人=家族.SelectMany(static 一つ=>一つ.人).ToArray();
    var 年齢=人.Select(一人=>一人.身元.年齢(月)).ToArray();
    var 種類=new int[家族の種類.数];
    foreach(var (_,人たち) in 家族){
        人[]写し=[..人たち.Select(static 一人=>new 人{ 役=(役)一人.暮らし.役,性=一人.身元.性 })];
        var 番=家族の種類.調べる(写し);
        if(番>=0){ 種類[番]++; }
    }
    double[]分散=[..Enumerable.Range(0,遺伝.数).Select(特性=>世代の試し.分散([..人.Select(一人=>世代の試し.値(一人.遺伝,特性))]))];
    var 番号=人.ToDictionary(static 一人=>一人.身元.番号);
    var 親子=人.Where(一人=>番号.ContainsKey(一人.身元.母)).Select(一人=>(世代の試し.値(一人.遺伝,0),世代の試し.値(番号[一人.身元.母].遺伝,0))).ToArray();
    return [
        $"  人口 {人.Length:N0}、0〜14歳 {年齢.Count(static 齢=>齢<15)/(double)人.Length:P1}、65歳以上 {年齢.Count(static 齢=>齢>=65)/(double)人.Length:P1}、100歳以上 {年齢.Count(static 齢=>齢>=100):N0} 人、最高 {年齢.Max()} 歳",
        $"  世帯: 夫婦のみ {種類[0]:N0}、夫婦と子 {種類[1]:N0}、ひとり親と子 {種類[2]+種類[3]:N0}、ひとり {種類[15]:N0}、ほか {種類.Sum()-種類[0]-種類[1]-種類[2]-種類[3]-種類[15]:N0}、子だけになった家 {世界.市.子だけになった家}",
        $"  遺伝の分散 {string.Join("、",分散.Select(static 値=>$"{値:F3}"))}、母と子の相関 {世代の試し.相関([..親子.Select(static 組=>組.Item1)],[..親子.Select(static 組=>組.Item2)]):F3}",
    ];
}

static int 世代(int 種の数){
    const int 人数=40_000,世代=30;
    var 結果=new 世代の試し.結果[種の数][];
    Parallel.For(0,種の数,番=>結果[番]=世代の試し.する(遺伝の決まり.無関係,人数,世代,(ulong)番+1));
    var 幅=世代の試し.分散の揺れ(人数);
    var 平均の幅=世代の試し.平均の揺れ(人数,世代);
    Console.WriteLine($"{人数:N0} 人、{世代} 世代、{種の数} 通り。理論の揺れ（標準偏差）は、分散 {幅:F4}、平均 {平均の幅:F4}");
    Console.WriteLine("| 特性 | 分散の平均 | 最小〜最大 | 揺れ | 平均の最小〜最大 | 揺れ |");
    Console.WriteLine("|---|---|---|---|---|---|");
    for(var 特性=0;特性<遺伝.数;特性++){
        double[]分=[..結果.Select(一つ=>一つ[特性].分散)];
        double[]平=[..結果.Select(一つ=>一つ[特性].平均)];
        Console.WriteLine($"| {遺伝.名[特性]} | {分.Average():F3} | {分.Min():F3}〜{分.Max():F3} | {Math.Sqrt(世代の試し.分散(分)):F4} | {平.Min():F3}〜{平.Max():F3} | {Math.Sqrt(世代の試し.分散(平)):F4} |");
    }
    var 外=結果.SelectMany(static 一つ=>一つ).Count(一つ=>Math.Abs(一つ.分散-1)>4*幅||Math.Abs(一つ.平均)>4*平均の幅);
    Console.WriteLine($"理論の幅（標準偏差の 4 倍）を外れた数: {外}/{種の数*遺伝.数}");
    var 似た者=世代の試し.する(遺伝の決まり.無関係,人数,世代,1,1);
    Console.WriteLine($"身長の似た者どうしが結婚する時: 夫婦の相関 {似た者[0].夫婦の相関:F2}、分散 {似た者[0].分散:F3}（理論 {1/(1-似た者[0].夫婦の相関):F3}）、ほかの特性の分散 {似た者[1].分散:F3}");
    return Convert.ToInt32(外>0);
}

static int 速さ(int 人数){
    List<string>要約=[];
    foreach(var 本 in (int[])[1,2,4]){
        ProcessStartInfo 情報=new(Path.ChangeExtension(typeof(世界).Assembly.Location,拡張子())){ UseShellExecute=false,RedirectStandardOutput=true,StandardOutputEncoding=System.Text.Encoding.UTF8,ArgumentList={ "一回",$"{人数}" } };
        情報.Environment[WorkerThreads.Variable]=$"{本}";
        using var 子=Process.Start(情報)!;
        var 行=子.StandardOutput.ReadToEnd().Trim().Split('\n');
        子.WaitForExit();
        if(子.ExitCode!=0){ throw new InvalidOperationException($"{本} 本で失敗した"); }
        Console.WriteLine($"{本} 本: {行[0]}");
        要約.Add(行[1]);
        foreach(var 内訳 in 行[2..]){ Console.WriteLine(内訳); }
    }
    Console.WriteLine($"要約値: {string.Join(" / ",要約.Select(static 値=>値[..12]))}");
    return Convert.ToInt32(要約.Distinct().Count()!=1);
}

static int 一回(int 人数){
    using 世界 世界=new(new 単純な作り方(決まり.統計).作る(1,人数),1);
    世界.進める(6);
    var 時間=new double[60];
    Stopwatch 時=new();
    for(var 月=0;月<時間.Length;月++){
        時.Restart();
        世界.進める();
        時間[月]=時.Elapsed.TotalMilliseconds;
    }
    Array.Sort(時間);
    using var 自分=Process.GetCurrentProcess();
    Console.WriteLine($"{人数:N0} 人、1か月の真ん中 {時間[30]:F1} ms、最も長い月 {時間[^1]:F1} ms、プロセスの最大 {自分.PeakWorkingSet64/1e6:F0} MB");
    世界.World.Measurement=new SimulationMeasurement(MeasuresTimes:true,HashesTicks:true);
    世界.進める(3);
    var 要約=世界.World.Measurement.Hashes;
    if(要約.Select(static 一つ=>一つ.Hash).Distinct().Count()!=3){ throw new InvalidOperationException("状態が動いていない"); }
    Console.WriteLine(要約[^1].Hash);
    foreach(var 一つ in 世界.World.Measurement.GetTimes().OrderByDescending(static 一つ=>一つ.TotalNanoseconds).Take(5)){ Console.WriteLine($"  {一つ.Name.Split('.')[^1]} {一つ.TotalNanoseconds/3e6:F2} ms"); }
    return 0;
}

static int その年の数(月の記録 月,int 列){
    if(列==1){ return 月.出生; }
    return 月.死亡;
}

static string?拡張子(){
    if(OperatingSystem.IsWindows()){ return ".exe"; }
    return null;
}
