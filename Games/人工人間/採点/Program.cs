using System.Diagnostics;
using 人工人間;

// 使い方:
//   採点 作る [種の数]     単純な作り方で住民を作り、種ごとに採点して幅をまとめる
//   採点 壊す              種 1 の住民をわざと壊し、統計からの外れがどう変わるかを並べる
// 統計の置き場は、環境変数 PEOPLE_STATISTICS か、この場所から上へたどって見つける。
Console.OutputEncoding=System.Text.Encoding.UTF8;
if(args.Length<1||args[0] is not ("作る" or "壊す")){
    Console.Error.WriteLine("使い方: 作る [種の数] | 壊す");
    return 2;
}
var 根=統計の置き場();
人口の統計 統計=new(根);
単純な作り方 作り方=new(統計);
List<目標の表>表=[..目標.使った表(統計),..目標.取っておいた表(根,統計)];
if(args[0]=="壊す"){ return 壊す(); }

var 種の数=20;
if(args.Length>1){ 種の数=int.Parse(args[1]); }
List<採点の結果>全部=[];
for(var 種=1;種<=種の数;種++){
    var 時=Stopwatch.StartNew();
    var 人口=作り方.作る((ulong)種);
    var 作る=時.ElapsedMilliseconds;
    var 結果=採点.する(人口,表,統計.町の名.Length);
    全部.Add(結果);
    if(種==1){
        Console.WriteLine($"種 1: {人口.人.Length} 人、{人口.世帯.Length} 世帯（施設の {統計.施設の人} 人は 1 人ずつ数える）、作る {作る} ms、採点 {時.ElapsedMilliseconds-作る} ms");
        foreach(var 一つ in 結果.表){
            if(!一つ.取っておいた){ Console.WriteLine($"  最も外れた欄 {一つ.名}: {一つ.最も外れた欄}"); }
        }
    }
}
Console.WriteLine($"単純な作り方、{種の数} 通り。数は最小〜最大。");
Console.WriteLine("| 表 | 1,000人以上の欄 | 外れ | 1,000人未満の欄 | 外れ | 1,000人以上の外れの中央値 | 合格 |");
Console.WriteLine("|---|---|---|---|---|---|---|");
for(var 番=0;番<表.Count;番++){
    var 並び=全部.Select(結果=>結果.表[番]).ToArray();
    var 名=並び[0].名;
    if(並び[0].取っておいた){ 名="（取っておいた）"+名; }
    Console.WriteLine($"| {名} | {並び[0].大きい欄} | {幅(並び.Select(static 一つ=>一つ.大きい欄の外れ))} | {並び[0].小さい欄} | {幅(並び.Select(static 一つ=>一つ.小さい欄の外れ))} | {並び.Min(static 一つ=>一つ.大きい欄の中央値):P1}〜{並び.Max(static 一つ=>一つ.大きい欄の中央値):P1} | {並び.Count(static 一つ=>一つ.合格)}/{種の数} |");
}
Console.WriteLine($"あり得ない物: {全部.Sum(static 結果=>結果.あり得ない.Values.Sum())} 件 {string.Join("、",全部.SelectMany(static 結果=>結果.あり得ない).GroupBy(static 組=>組.Key).Select(static 組=>$"{組.Key} {組.Sum(static 一つ=>一つ.Value)}"))}");
Console.WriteLine($"同じ家族の写し（3人以上の世帯）: {全部.Min(static 結果=>結果.写しの割合):P2}〜{全部.Max(static 結果=>結果.写しの割合):P2}");
Console.WriteLine($"全部の線を通った住民: {全部.Count(static 結果=>結果.合格)}/{種の数}");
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

static string 幅(IEnumerable<int>数){
    var 並び=数.ToArray();
    return $"{並び.Min()}〜{並び.Max()}";
}

static string 統計の置き場(){
    if(Environment.GetEnvironmentVariable("PEOPLE_STATISTICS") is { Length:>0 } 指定){ return 指定; }
    for(var 所=new DirectoryInfo(AppContext.BaseDirectory);所 is not null;所=所.Parent){
        var 候補=Path.Combine(所.FullName,"統計");
        if(Directory.Exists(Path.Combine(候補,"一宮市"))){ return 候補; }
    }
    throw new DirectoryNotFoundException("統計の置き場が見つからない");
}
