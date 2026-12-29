using System.Diagnostics;
using System.Globalization;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Execution;
using 人工人間;
using 人工人間.社会;

// 使い方:
//   社会 進める [人口の数] [くじの数] [1なら実際の寿命の筋書き] [1なら選ぶ版]   本命の作り方で住民を作り、2025年12月まで動かして、実際の年ごとの数と並べる
//   社会 長く <年> [人数] [1なら選ぶ版] 長い年月を動かし、つじつまを調べる
//   社会 世代 [種の数]                 遺伝の決まりだけを 30 世代回す
//   社会 速さ [人数]                   スレッドの数（1、2、4）を変えて、時間と、結果の要約値を比べる
//   社会 暮らし [年] [人数]            学ぶ、働く、お金を動かし、年ごとの数を出す
//   社会 出生を調べる [月数] [2010か2020] その年の住民を選ぶ版で動かし、20〜44歳の女性の結婚、夫と住むか、子の望み、出生を毎年数える
//   社会 第一子を調べる [月数] [始めの年]  動かした後に初めて結婚した妻について、結婚からの年数ごとに、子のない妻 1 人が 1 年に第 1 子を産む数を出す。
//   社会 働きを調べる [月数] [始めの年]  2010年か2020年の世界で、性と年齢ごとに、働く、探す、家にいる、学校にいる人の割合を毎年数える
//   社会 振り返る [人口の数] [くじの数] [月数] [選ぶ版だけ] 2010年の住民を作り、2020年まで動かして、2020年の国勢調査と比べる。合わせる途中は、月数を短くし、選ぶ版だけを 1 にする
//   社会 広まり [始めの年] [くじの数] [広告] [口コミ] [慣れ] [会う数] [1なら書き出す]  2010 では、アプリの広まり方を 2020 年までの調査と比べ、2020 年の始めの日の使い方を書き出す。2020 では、比べる世界を並べる
//   社会 記録する <出力先.duckdb> [月数] [くじ]  2020 年の住民と、その後に起きた出来事を、DuckDB のファイルに書く。出力先はリポジトリの外にする
//   社会 交際を調べる [始めの年] [くじの数] [月数]  始めの日の後に、交際の数、長さ、結婚が落ち着いているかを半年ごとに数える
//   社会 2025年を予測する [人口の数] [くじの数] [版の名] [1なら実際の寿命の筋書き]  2025年10月の予測を 統計/予測 に書く。すでにあれば、同じ値になるかだけを確かめる
//   社会 2025年を採点する [答えの年] [版の名]   記録した予測を、国勢調査の一宮市の表と比べる。答えの年を 2020 にすると、採点の道具だけを試せる
Console.OutputEncoding=System.Text.Encoding.UTF8;
switch(args){
    case ["進める",..]:return 進める(数(1,4),数(2,5),数(3,0)==1,数(4,0)==1);
    case ["長く",_,..]:return 長く(数(1,0),数(2,決まり.統計.総人口),数(3,0)==1);
    case ["世代",..]:return 世代(数(1,20));
    case ["速さ",..]:return 速さ(数(1,決まり.統計.総人口));
    case ["一回",_]:return 一回(数(1,0));
    case ["暮らし",..]:return 暮らし(数(1,5),数(2,決まり.統計.総人口),数(3,0)==1);
    case ["価値観",..]:return 価値観(数(1,10),数(2,60_000));
    case ["記録する",_,..]:return 人の記録.書く(args[1],数(2,60),(ulong)数(3,1));
    case ["世帯の内訳",..]:return 世帯の内訳.する(数(1,20));
    case ["未婚の内訳",..]:return 未婚の内訳.する(数(1,20));
    case ["出生を調べる",..]:return 振り返り.出生を調べる(数(1,120),数(2,2010));
    case ["世帯を調べる",..]:return 振り返り.世帯を調べる(数(1,120),数(2,2010));
    case ["第一子を調べる",..]:return 振り返り.第一子を調べる(数(1,120),数(2,2010));
    case ["働きを調べる",..]:return 振り返り.働きを調べる(数(1,120),数(2,2010));
    case ["振り返る",..]:return 振り返り.する(数(1,2),数(2,5),数(3,120),数(4,0)==1);
    case ["広まり",..]:return 広まり.する(数(1,2010),数(2,4),数(3,アプリの効き.合わせた値.広告),数(4,アプリの効き.合わせた値.口コミ),数(5,アプリの効き.合わせた値.慣れ),数(6,アプリの効き.合わせた値.会う数),数(7,0)==1);
    case ["交際を調べる",..]:return 広まり.交際を調べる(数(1,2020),数(2,2),数(3,60));
    case ["2025年を予測する",..]:return 国勢調査2025.予測する(数(1,4),数(2,2),args.ElementAtOrDefault(3)??"",数(4,0)==1);
    case ["2025年を採点する",..]:return 国勢調査2025.採点する(数(1,2025),args.ElementAtOrDefault(2)??"");
    default:
        Console.Error.WriteLine("使い方: 進める [人口の数] [くじの数] | 長く <年> [人数] [1なら選ぶ版] | 世代 [種の数] | 速さ [人数] | 暮らし [年] [人数] | 振り返る [人口の数] [くじの数] [月数] [選ぶ版だけ] | 価値観 [年] [人数]");
        return 2;
}

int 数(int 番,int なければ){
    if(args.Length<=番){ return なければ; }
    return int.Parse(args[番],CultureInfo.InvariantCulture);
}

static int 進める(int 人口の数,int くじの数,bool 実際の寿命,bool 選ぶ){
    var 筋書き=人工人間.社会.筋書き.ふつう;
    if(実際の寿命){
        筋書き=人工人間.社会.筋書き.実際の寿命();
        Console.WriteLine("全国の実際の平均寿命を渡した筋書き。予測ではない");
    }
    const int 月数=63;
    // 世界どうしを並べて動かすので、1 つの世界は 1 本で動かす。
    if(WorkerThreads.Count!=1){ Console.Error.WriteLine($"{WorkerThreads.Variable}=1 を付けて動かす"); return 2; }
    var 住民=new 人口[人口の数];
    本命の作り方 作り方=new(決まり.統計,new(決まり.統計の根));
    Parallel.For(0,人口の数,new ParallelOptions{ MaxDegreeOfParallelism=4 },番=>住民[番]=作り方.作る((ulong)番+1));
    var 結果=new (List<月の記録>記録,SortedDictionary<string,int>検査,string[]文)[人口の数*くじの数];
    Parallel.For(0,結果.Length,new ParallelOptions{ MaxDegreeOfParallelism=4 },番=>{
        using 世界 世界=new(住民[番/くじの数],(ulong)番+1,選ぶ,筋書き);
        世界.進める(月数);
        string[]文=[];
        if(番==0){ 文=様子(世界); }
        結果[番]=(世界.記録(),検査.する(世界),文);
    });
    static Dictionary<int,int[]>年の表(string 名)=>File.ReadLines(統計の置き場.市の表(決まり.統計の根,名)).Skip(1).Select(static 行=>行.Split(',').Select(int.Parse).ToArray()).ToDictionary(static 行=>行[0],static 行=>行[1..]);
    var 結婚=年の表("年ごとの結婚と離婚.csv");
    // 年ごとに、出生、死亡、結婚、離婚の順に並べる。
    var 実際=年の表("年ごとの出生と死亡.csv").Where(一つ=>結婚.ContainsKey(一つ.Key)).ToDictionary(static 一つ=>一つ.Key,一つ=>(int[])[..一つ.Value,..結婚[一つ.Key]]);
    var 比べる=((string,int)[])[("出生",0),("死亡",1),("結婚",2),("離婚",3)];
    // 率の版には、結婚と離婚がない。
    if(!選ぶ){ 比べる=比べる[..2]; }
    foreach(var (何,列) in 比べる){
        Console.WriteLine($"{何}（{結果.Length} 通りの平均と、最小〜最大）");
        Console.WriteLine("| 年 | 動かした版 | 最小〜最大 | 2020年の数が続く | 2017→2020年の流れが続く | 実際 |");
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

static int 長く(int 年,int 人数,bool 選ぶ){
    using 世界 世界=new(new 単純な作り方(決まり.統計).作る(1,人数),1,選ぶ);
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

// 出会い、結婚、出生の選択と、価値観と、属性の仕組みを全部入れた選ぶ版で測る（作る順の段 7）。作る時間には、下見の世界の 24 か月を含む。
static int 一回(int 人数){
    var 作る時=Stopwatch.StartNew();
    using 世界 世界=new(new 単純な作り方(決まり.統計).作る(1,人数),1,true);
    var 作る秒=作る時.Elapsed.TotalSeconds;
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
    Console.WriteLine($"{人数:N0} 人、作るまで {作る秒:F1} 秒、1か月の真ん中 {時間[30]:F1} ms、最も長い月 {時間[^1]:F1} ms、プロセスの最大 {自分.PeakWorkingSet64/1e6:F0} MB");
    世界.World.Measurement=new SimulationMeasurement(MeasuresTimes:true,HashesTicks:true);
    世界.進める(3);
    var 要約=世界.World.Measurement.Hashes;
    if(要約.Select(static 一つ=>一つ.Hash).Distinct().Count()!=3){ throw new InvalidOperationException("状態が動いていない"); }
    Console.WriteLine(要約[^1].Hash);
    foreach(var 一つ in 世界.World.Measurement.GetTimes().OrderByDescending(static 一つ=>一つ.TotalNanoseconds).Take(5)){ Console.WriteLine($"  {一つ.Name.Split('.')[^1]} {一つ.TotalNanoseconds/3e6:F2} ms"); }
    return 0;
}

static int その年の数(月の記録 月,int 列){
    return 列 switch{ 0=>月.出生,1=>月.死亡,2=>月.結婚,_=>月.離婚 };
}

static string?拡張子(){
    if(OperatingSystem.IsWindows()){ return ".exe"; }
    return null;
}

// 同じ住民と種で、3 つの筋書きを動かし、価値観と、小さい子のいる母の働く割合の動きを並べる（作る順の段 5）。
static int 価値観(int 年,int 人数){
    var 時=Stopwatch.StartNew();
    人口 住民;
    if(人数==決まり.統計.総人口){
        住民=new 本命の作り方(決まり.統計,new(決まり.統計の根)).作る(1);
    }else{
        住民=new 単純な作り方(決まり.統計).作る(1,人数);
    }
    (string 名,筋書き 筋書き)[]筋書きの組=[("ふつう",人工人間.社会.筋書き.ふつう),("保育が使いにくい",new(保育の重さ:2500)),("影響を切る",new(影響:false))];
    var 結果=new (List<月の記録>記録,int 悪い)[筋書きの組.Length];
    Parallel.For(0,筋書きの組.Length,番=>{
        using 世界 世界=new(住民,1,true,筋書きの組[番].筋書き);
        世界.進める(年*12);
        結果[番]=(世界.記録(),検査.する(世界).Values.Sum());
    });
    Console.WriteLine($"{人数:N0} 人、{年} 年。15 歳以上の値の平均と散らばり（標準偏差）。値は -1,000 から 1,000。");
    Console.WriteLine();
    Console.WriteLine("| 年 | 筋書き | 伝統の平均 | 伝統の散らばり | 家族の平均 | 家族の散らばり | 小さい子の母のうち働く | 結婚 | 出生 |");
    Console.WriteLine("|---|---|---|---|---|---|---|---|---|");
    for(var 今=0;今<年;今++){
        for(var 番=0;番<筋書きの組.Length;番++){
            var 記録=結果[番].記録;
            var 年の分=記録.Skip(今*12).Take(12).ToList();
            var 四月=年の分.First(static 月=>月.月%12==6);
            var 末=年の分[^1];
            Console.WriteLine($"| {今+1} | {筋書きの組[番].名} | {四月.伝統の平均} | {四月.伝統の散らばり} | {四月.家族の平均} | {四月.家族の散らばり} | {末.働く小さい子の母/(double)Math.Max(1,末.小さい子の母):P1} | {年の分.Sum(static 月=>月.結婚):N0} | {年の分.Sum(static 月=>月.出生):N0} |");
        }
    }
    Console.WriteLine($"つじつまの合わない物: {結果.Sum(static 一つ=>一つ.悪い)} 件");
    Console.WriteLine($"{時.Elapsed.TotalSeconds:F1} 秒");
    return Convert.ToInt32(結果.Any(static 一つ=>一つ.悪い>0));
}

static int 暮らし(int 年,int 人数,bool 選ぶ){
    var 時=Stopwatch.StartNew();
    // 本命の作り方は、市の全員しか作れない。少ない人数で試す時は、単純な作り方を使う。
    人口 住民;
    if(人数==決まり.統計.総人口){
        住民=new 本命の作り方(決まり.統計,new(決まり.統計の根)).作る(1);
    }else{
        住民=new 単純な作り方(決まり.統計).作る(1,人数);
    }
    using 世界 世界=new(住民,1,選ぶ);
    Console.WriteLine($"作るまで {時.Elapsed.TotalSeconds:F1} 秒");
    Console.WriteLine("| 年 | 人口 | 出生 | 死亡 | 交際 | 結婚 | うちアプリ | 離婚 | 働く | 探す | 家にいる | 学校 | 失業率 | 雇われた | 辞めた | 仕事の収入(億円) | 年金(億円) | 使った(億円) | 世帯の残高(億円) |");
    Console.WriteLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
    for(var 今=1;今<=年;今++){
        世界.進める(12);
        var 年の分=世界.記録().TakeLast(12).ToArray();
        var 末=年の分[^1];
        long 残高=0;
        foreach(var (家,_) in 世界.家族()){ 残高+=世界.財布(家).残高-世界.財布(家).借り入れ; }
        Console.WriteLine($"| {今} | {末.人口:N0} | {年の分.Sum(static 月=>月.出生):N0} | {年の分.Sum(static 月=>月.死亡):N0} | {年の分.Sum(static 月=>月.交際):N0} | {年の分.Sum(static 月=>月.結婚):N0} | {年の分.Sum(static 月=>月.アプリで結婚):N0} | {年の分.Sum(static 月=>月.離婚):N0} | {末.働く:N0} | {末.探す:N0} | {末.家にいる:N0} | {末.学校:N0} | {末.探す/(double)(末.働く+末.探す):P1} | {年の分.Sum(static 月=>月.雇われた):N0} | {年の分.Sum(static 月=>月.辞めた):N0} | {年の分.Sum(static 月=>月.仕事の収入)/1e8:N0} | {年の分.Sum(static 月=>月.年金)/1e8:N0} | {年の分.Sum(static 月=>月.使った)/1e8:N0} | {残高/1e8:N0} |");
    }
    var 月=世界.月;
    var 区切り=new[]{15,20,25,30,35,40,45,50,55,60,65,70,75};
    foreach(var 性 in (byte[])[0,1]){
        var 行=new List<string>();
        for(var 区=0;区<区切り.Length;区++){
            var (働,全)=(0,0);
            foreach(var (_,人) in 世界.家族()){
                foreach(var 一人 in 人){
                    var 齢=一人.身元.年齢(月);
                    if(一人.身元.性!=性||齢<区切り[区]||区+1<区切り.Length&&齢>=区切り[区+1]){ continue; }
                    全++;
                    if(世界.仕事(一人.印).状態==(byte)仕事の状態.働く){ 働++; }
                }
            }
            行.Add($"{区切り[区]}〜 {働/(double)Math.Max(全,1):P0}");
        }
        string[]名=["男","女"];
        Console.WriteLine($"{名[性]}の働く割合: {string.Join("、",行)}");
    }
    // 学校にいる人を、年齢と学校で数える。
    var 学校の数=new SortedDictionary<string,int>(StringComparer.Ordinal);
    var 決定の数=new SortedDictionary<string,int>(StringComparer.Ordinal);
    foreach(var (_,人) in 世界.家族()){
        foreach(var 一人 in 人){
            var 仕事=世界.仕事(一人.印);
            if(仕事.状態==(byte)仕事の状態.学校){
                var 鍵=$"{(学校)世界.学び(一人.印).学校}{Math.Min(一人.身元.年齢(月),30):D2}";
                学校の数[鍵]=学校の数.GetValueOrDefault(鍵)+1;
            }
            if(世界.World.TryGetComponent(一人.印,out 理由 理由)&&理由.何!=0){
                var 鍵=$"{(決定)理由.何}:{理由.選んだ}";
                決定の数[鍵]=決定の数.GetValueOrDefault(鍵)+1;
            }
        }
    }
    Console.WriteLine($"学校にいる人: {string.Join("、",学校の数.Select(static 一つ=>$"{一つ.Key} {一つ.Value}"))}");
    Console.WriteLine($"最後の決定（候補の番号）: {string.Join("、",決定の数.Select(static 一つ=>$"{一つ.Key} {一つ.Value}"))}");
    var 結果=検査.する(世界);
    Console.WriteLine($"つじつまの合わない物: {結果.Values.Sum()} 件 {string.Join("、",結果.Select(static 一つ=>$"{一つ.Key} {一つ.Value}"))}");
    Console.WriteLine($"{時.Elapsed.TotalSeconds:F1} 秒");
    return Convert.ToInt32(結果.Count>0);
}
