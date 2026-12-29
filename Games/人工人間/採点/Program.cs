using System.Diagnostics;
using 人工人間;

// 使い方:
//   採点 作る [種の数]     単純な作り方で住民を作り、種ごとに採点して幅をまとめる
//   採点 本命 [種の数]     本命の作り方で作り、使った表だけで採点する。取っておいた表は開かない
//   採点 最後の採点 [種の数]  本命の作り方を、取っておいた表も入れて採点する。結果を見て作り方を直したら、その表はもう目隠しに使えない
//   採点 壊す              種 1 の住民をわざと壊し、統計からの外れがどう変わるかを並べる
// 統計の置き場は、環境変数 PEOPLE_STATISTICS か、この場所から上へたどって見つける。
// 取っておいた表を開くと、統計庫の帳簿の「開封の記録」に 1 行足す。表は保管場所へ移したので、環境変数 STATISTICS_VAULT に場所を書く。
Console.OutputEncoding=System.Text.Encoding.UTF8;
if(args.Length<1||args[0] is not ("作る" or "本命" or "最後の採点" or "壊す")){
    Console.Error.WriteLine("使い方: 作る [種の数] | 本命 [種の数] | 最後の採点 [種の数] | 壊す");
    return 2;
}
var 根=統計の置き場();
人口の統計 統計=new(根);
単純な作り方 作り方=new(統計);
List<目標の表>表=目標.使った表(統計);
if(args[0]!="本命"){
    if(目標.取っておく置き場(根) is null){
        Console.Error.WriteLine("取っておく表がないので、採点しない。環境変数 STATISTICS_VAULT に、リポジトリの外の保管場所を書く");
        return 1;
    }
    開封を記録する();
    表.AddRange(目標.取っておいた表(根,統計));
}
if(args[0]=="壊す"){ return 壊す(); }

var 種の数=20;
if(args.Length>1){ 種の数=int.Parse(args[1]); }
var 本命か=args[0] is "本命" or "最後の採点";
List<(目標の表 表,int 重み,int 単位)>見本=[(目標.世帯の所得の表(統計),採点.見本の重み,100)];
// 住宅の調査の表は、市の一式に入っていない。ない市では、この表で採点しない。
foreach(var 年 in new[]{ 2023,2018 }){
    if(!File.Exists(人工人間.統計の置き場.市の表(根,$"世帯の所得と家族の種類_住宅{年}.csv"))){
        Console.WriteLine($"{年}年の住宅の調査の表がないので、その表では採点しない");
        continue;
    }
    見本.Add((目標.住宅の調査の表(根,統計,年),採点.住宅の調査の重み,10));
}
if(args[0]=="最後の採点"){
    見本.Add((目標.取っておいた見本の表(根),採点.見本の重み,100));
    見本.Add((目標.取っておいた2017年の表(根,統計),採点.見本の重み,100));
}
var 名前="単純な作り方";
Func<ulong,人口>作る=作り方.作る;
var 同時=1;
if(本命か){
    名前="本命の作り方";
    作る=new 本命の作り方(統計,new(根)).作る;
    同時=Environment.ProcessorCount;
}
平均年収? 平均年収=null;
if(args[0]=="最後の採点"){ 平均年収=平均年収.読む(根); }
var 全部=new 採点の結果[種の数];
var 年収の結果=new (double 外れ,double 上限)[種の数];
var 見本の結果=new (表の結果 結果,double[]揺れ)[種の数][];
Parallel.For(0,種の数,new(){ MaxDegreeOfParallelism=同時 },番=>{
    var 時=Stopwatch.StartNew();
    var 人口=作る((ulong)番+1);
    var 作る時間=時.ElapsedMilliseconds;
    全部[番]=採点.する(人口,表,統計.町の名.Length);
    見本の結果[番]=[..見本.Select(組=>(採点.比べる(組.表,組.表.数える(人口)),採点.見本の揺れ(組.表,人口,組.重み,採点.見本の回数,new((ulong)番+1,20,0),組.単位)))];
    if(平均年収 is not null){
        var 年収=平均年収.世帯の年収(人口);
        年収の結果[番]=(平均年収.外れ(年収),採点.揺れの上限(平均年収.揺れ(年収,new((ulong)番+1,21,0))));
    }
    if(番==0&&args[0]=="本命"){ 外れを並べる(人口); }
    if(番==0){ Console.WriteLine($"種 1: {人口.人.Length} 人、{人口.世帯.Length} 世帯（施設の {統計.施設の人} 人は 1 人ずつ数える）、作る {作る時間} ms、採点 {時.ElapsedMilliseconds-作る時間} ms"); }
});
foreach(var 一つ in 全部[0].表){
    if(!一つ.取っておいた){ Console.WriteLine($"  最も外れた欄 {一つ.名}: {一つ.最も外れた欄}"); }
}
Console.WriteLine($"{名前}、{種の数} 通り。数は最小〜最大。");
Console.WriteLine("| 表 | 1,000人以上の欄 | 外れ | 1,000人未満の欄 | 外れ | 1,000人以上の外れの中央値 | 合格 |");
Console.WriteLine("|---|---|---|---|---|---|---|");
for(var 番=0;番<表.Count;番++){
    var 並び=全部.Select(結果=>結果.表[番]).ToArray();
    var 名=並び[0].名;
    if(並び[0].取っておいた){ 名="（取っておいた）"+名; }
    Console.WriteLine($"| {名} | {並び[0].大きい欄} | {幅(並び.Select(static 一つ=>一つ.大きい欄の外れ))} | {並び[0].小さい欄} | {幅(並び.Select(static 一つ=>一つ.小さい欄の外れ))} | {並び.Min(static 一つ=>一つ.大きい欄の中央値):P1}〜{並び.Max(static 一つ=>一つ.大きい欄の中央値):P1} | {並び.Count(static 一つ=>一つ.合格)}/{種の数} |");
}
// 比べる相手は、同じ種の数だけ作った単純な作り方のうち、最も外れの小さい物とする。
// 単純な作り方は、人の少ない町では世帯を作れずに止まる。その時は比べる相手がないので、見本の表の合否を出さない。
var 単純=new double[種の数][];
var 単純の年収=new double[種の数];
try{
    Parallel.For(0,種の数,番=>{
        var 人口=作り方.作る((ulong)番+1);
        if(平均年収 is not null){ 単純の年収[番]=平均年収.外れ(平均年収.世帯の年収(人口)); }
        単純[番]=[..見本.Select(組=>採点.比べる(組.表,組.表.数える(人口)).大きい欄の中央値)];
    });
}catch(AggregateException){
    Console.WriteLine("比べる相手の「単純な作り方」では、この町の世帯を作れない。見本の調査の表は、合否を出さない。");
    Console.WriteLine($"あり得ない物: {全部.Sum(static 結果=>結果.あり得ない.Values.Sum())} 件");
    Console.WriteLine($"使った表の線を全部通った住民: {全部.Count(static 結果=>結果.合格)}/{種の数}");
    return 0;
}
Console.WriteLine($"見本の調査の表。1 世帯が市の何世帯分を代表するか: {string.Join("、",見本.Select(static 組=>$"{組.表.名} {組.重み}"))}");
Console.WriteLine("| 表 | 1,000以上の欄 | 外れの中央値 | 揺れの真ん中 | 揺れの上限（20回に19回） | 単純な作り方の外れ | 合格 |");
Console.WriteLine("|---|---|---|---|---|---|---|");
var 見本も合格=Enumerable.Repeat(true,種の数).ToArray();
for(var 番=0;番<見本.Count;番++){
    var 最小=単純.Min(行=>行[番]);
    var 一つ=見本の結果.Select(行=>行[番]).ToArray();
    var 合格=一つ.Select(組=>採点.見本の合格(組.結果,組.揺れ,最小)).ToArray();
    for(var 種=0;種<種の数;種++){ 見本も合格[種]&=合格[種]; }
    Console.WriteLine($"| {見本[番].表.名} | {一つ[0].結果.大きい欄} | {割合の幅(一つ.Select(static 組=>組.結果.大きい欄の中央値))} | {割合の幅(一つ.Select(static 組=>採点.中央値([..組.揺れ])))} | {割合の幅(一つ.Select(static 組=>採点.揺れの上限(組.揺れ)))} | {割合の幅(単純.Select(行=>行[番]))} | {合格.Count(static 値=>値)}/{種の数} |");
}
if(平均年収 is not null){
    var 合格=年収の結果.Select(組=>組.外れ<=組.上限&&組.外れ<単純の年収.Min()).ToArray();
    for(var 種=0;種<種の数;種++){ 見本も合格[種]&=合格[種]; }
    Console.WriteLine($"家族の種類ごとの平均年収（2014、2019、2024年。調べた世帯 {平均年収.世帯の数.Sum()}）: 外れの平均 {割合の幅(年収の結果.Select(static 組=>組.外れ))}、揺れの上限 {割合の幅(年収の結果.Select(static 組=>組.上限))}、単純な作り方 {割合の幅(単純の年収)}、合格 {合格.Count(static 値=>値)}/{種の数}");
}
Console.WriteLine($"あり得ない物: {全部.Sum(static 結果=>結果.あり得ない.Values.Sum())} 件 {string.Join("、",全部.SelectMany(static 結果=>結果.あり得ない).GroupBy(static 組=>組.Key).Select(static 組=>$"{組.Key} {組.Sum(static 一つ=>一つ.Value)}"))}");
Console.WriteLine($"同じ家族の写し（3人以上の世帯）: {全部.Min(static 結果=>結果.写しの割合):P2}〜{全部.Max(static 結果=>結果.写しの割合):P2}");
Console.WriteLine($"全部の線を通った住民: {全部.Where((結果,番)=>結果.合格&&見本も合格[番]).Count()}/{種の数}");
return 0;

int 壊す(){
    var 元=作り方.作る(1);
    var 前=採点.する(元,表,統計.町の名.Length);
    Console.WriteLine("単純な作り方の住民を全部壊した時の、線を外れた欄の数（使った表と、取っておいた表の中央値）");
    foreach(var (名,方法) in 壊し方.一覧){
        var 人口=元.写す();
        var 割合=1000;
        if(名=="ひとり親の世帯を減らす"){ 割合=500; }
        方法(人口,new(1,99,0),割合);
        var 後=採点.する(人口,表,統計.町の名.Length);
        Console.WriteLine($"{名}: あり得ない物 {前.あり得ない.Values.Sum()} → {後.あり得ない.Values.Sum()}");
        for(var 番=0;番<表.Count;番++){
            var (甲,乙)=(前.表[番],後.表[番]);
            if(甲==乙){ continue; }
            if(甲.取っておいた){
                Console.WriteLine($"    （取っておいた）{甲.名}: 中央値 {甲.大きい欄の中央値:P1} → {乙.大きい欄の中央値:P1}");
            }else{
                Console.WriteLine($"    {甲.名}: {甲.大きい欄の外れ+甲.小さい欄の外れ} → {乙.大きい欄の外れ+乙.小さい欄の外れ}");
            }
        }
    }
    return 0;
}

void 外れを並べる(人口 人口){
    foreach(var 一つ in 表){
        if(一つ.取っておいた){ continue; }
        var 数=一つ.数える(人口);
        for(var 欄=0;欄<数.Length;欄++){
            var 線=Math.Max(表の結果.小さい欄の線,一つ.目標[欄]*表の結果.使った表の線);
            if(Math.Abs(数[欄]-一つ.目標[欄])>線){ Console.WriteLine($"  外れ {一つ.名}: {一つ.欄の名[欄]}（統計 {一つ.目標[欄]:F0}、作った {数[欄]}）"); }
        }
    }
}

static string 割合の幅(IEnumerable<double>数){
    var 並び=数.ToArray();
    return $"{並び.Min():P1}〜{並び.Max():P1}";
}

static string 幅(IEnumerable<int>数){
    var 並び=数.ToArray();
    return $"{並び.Min()}〜{並び.Max()}";
}

// 書けない時は、開かずに止まる。
void 開封を記録する()=>File.AppendAllText(Path.Combine(根,"..","tools","統計庫","帳簿","開封の記録.csv"),$"{DateTime.UtcNow:yyyy-MM-dd},採点 {args[0]},取っておく表の全部,表ごとの外れの幅と合否だけ\n");

static string 統計の置き場(){
    if(Environment.GetEnvironmentVariable("PEOPLE_STATISTICS") is { Length:>0 } 指定){ return 指定; }
    for(var 所=new DirectoryInfo(AppContext.BaseDirectory);所 is not null;所=所.Parent){
        var 候補=Path.Combine(所.FullName,"統計");
        if(Directory.Exists(Path.Combine(候補,"一宮市"))){ return 候補; }
    }
    throw new DirectoryNotFoundException("統計の置き場が見つからない");
}
