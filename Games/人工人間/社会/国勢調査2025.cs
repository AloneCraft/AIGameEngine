using System.Globalization;
using CSharpGameEngine.Execution;

namespace 人工人間.社会;

/// <summary>
/// 2025 年 10 月 1 日の国勢調査での、最後の検証。予測を先に書き出して記録し、その後で一宮市の行を開いて採点する。
/// 予測は、2020 年 10 月の住民を選ぶ版で 60 か月動かした物。比べる項目と合格の線は、2025 年の表を開く前に決めた（Document/人工人間/Validation_Lv2.md）。
/// </summary>
internal static class 国勢調査2025 {
    private const int 月数=60;
    private static readonly string[]性=["男","女"];
    private static readonly string[]年齢=[..Enumerable.Range(0,18).Select(static 番=>$"{番*5}歳から")];
    private static readonly string[]家族=["夫婦のみ","夫婦と子","ひとり親と子","ひとり","そのほか"];
    private static readonly string[]子=["子0人","子1人","子2人","子3人から"];

    /// <summary>
    /// 比べる項目。割合の項目は、差（ポイント）の平均で比べる。人数の項目は、差の合計を実際の合計で割った割合で比べる。
    /// 線を通り、かつ、2020 年の値が続く予測より小さければ合格とする。
    /// </summary>
    private static readonly (string 組,bool 割合,double 線)[]項目=[
        ("人口",false,0.01),
        ("性と5歳ごとの人口",false,0.03),
        ("有配偶の割合",true,0.02),
        ("未婚の割合",true,0.02),
        ("一般世帯の数",false,0.015),
        ("家族の種類の割合",true,0.01),
        ("夫婦の世帯の子の数の割合",true,0.015),
    ];

    /// <summary>名のない物が、表を開く前に記録した予測。名を付けた物は、開いた後に作り方を直した版で、目隠しの検証には数えない。</summary>
    private static string 予測の場所(string 版の名)=>Path.Combine(決まり.統計の根,"予測",$"2025年10月{版の名}.csv");

    /// <summary>予測を書き出す。すでにあれば上書きせず、同じ値になるかだけを確かめる。</summary>
    internal static int 予測する(int 人口の数,int くじの数,string 版の名,bool 実際の寿命){
        var 所=予測の場所(版の名);
        var 筋書き=人工人間.社会.筋書き.ふつう;
        if(実際の寿命){
            筋書き=人工人間.社会.筋書き.実際の寿命();
            Console.WriteLine("全国の実際の平均寿命を渡した筋書き。予測ではない");
        }
        if(WorkerThreads.Count!=1){
            Console.Error.WriteLine($"{WorkerThreads.Variable}=1 を付けて動かす");
            return 2;
        }
        本命の作り方 作り方=new(決まり.統計,new(決まり.統計の根));
        var 住民=new 人口[人口の数];
        ParallelOptions 並べる=new(){ MaxDegreeOfParallelism=4 };
        Parallel.For(0,人口の数,並べる,番=>住民[番]=作り方.作る((ulong)番+1));
        var 結果=new Dictionary<(string,string),double>[人口の数*くじの数];
        Parallel.For(0,結果.Length,並べる,番=>{
            using 世界 世界=new(住民[番/くじの数],(ulong)番+1,true,筋書き);
            世界.進める(月数);
            結果[番]=数える(世界);
            var 悪い=検査.する(世界).Values.Sum();
            if(悪い>0){ throw new InvalidOperationException($"つじつまの合わない物が {悪い} 件ある"); }
        });
        List<string>行=["組,欄,予測,最小,最大"];
        foreach(var 鍵 in 結果[0].Keys){
            var 値=結果.Select(一つ=>一つ[鍵]).ToArray();
            行.Add(string.Create(CultureInfo.InvariantCulture,$"{鍵.Item1},{鍵.Item2},{値.Average():F5},{値.Min():F5},{値.Max():F5}"));
        }
        if(File.Exists(所)){
            var 同じ=File.ReadLines(所).SequenceEqual(行);
            Console.WriteLine($"記録した予測と同じ: {同じ}");
            return Convert.ToInt32(!同じ);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(所)!);
        File.WriteAllText(所,string.Join('\n',行)+"\n");
        Console.WriteLine($"{結果.Length} 通りの平均を {所} に書いた");
        return 0;
    }

    /// <summary>記録した予測を、国勢調査の一宮市の表と比べる。答えの年を 2020 にすると、採点の道具だけを試せる。</summary>
    internal static int 採点する(int 答えの年,string 版の名){
        var 答えの根=決まり.統計の根;
        if(答えの年!=2020){ 答えの根=Path.Combine(決まり.統計の根,$"{答えの年}年"); }
        var 前=表から(決まり.統計の根);
        var 後=表から(答えの根);
        var 予測=File.ReadLines(予測の場所(版の名)).Skip(1).Select(static 行=>行.Split(',')).ToDictionary(static 値=>(値[0],値[1]),static 値=>double.Parse(値[2],CultureInfo.InvariantCulture));
        if(!予測.Keys.ToHashSet().SetEquals(後.Keys)||!前.Keys.ToHashSet().SetEquals(後.Keys)){ throw new InvalidDataException("予測と表の欄がそろっていない"); }
        var 流れ=配偶の流れ(前);
        var 進めた=年を進める(前);
        Console.WriteLine("| 項目 | 選ぶ版の外れ | 線 | 2020年の値が続く | そのほかの単純な予測 | 合格 |");
        Console.WriteLine("|---|---|---|---|---|---|");
        var 合格の数=0;
        foreach(var (組,割合,線) in 項目){
            var 自分=外れ(予測,後,組,割合);
            var 続く=外れ(前,後,組,割合);
            var ほか="—";
            if(割合&&流れ.Keys.Any(鍵=>鍵.Item1==組)){ ほか=$"{外れ(流れ,後,組,割合)*100:F2}（2015→2020年の流れ）"; }
            if(組=="性と5歳ごとの人口"){ ほか=$"{外れ(進めた,後,組,割合)*100:F2}（年を5つ取るだけ）"; }
            var 合格=自分<=線&&自分<続く;
            合格の数+=Convert.ToInt32(合格);
            Console.WriteLine($"| {組} | {自分*100:F2} | {線*100:F1} | {続く*100:F2} | {ほか} | {合格} |");
        }
        Console.WriteLine($"合格 {合格の数}/{項目.Length}。単位は、割合の項目がポイント、人数の項目が %。");
        Console.WriteLine();
        Console.WriteLine("| 組 | 欄 | 2020年 | 予測 | 実際 |");
        Console.WriteLine("|---|---|---|---|---|");
        foreach(var 鍵 in 後.Keys){
            string 書く(double 値){
                if(項目.First(一つ=>一つ.組==鍵.Item1).割合){ return 値.ToString("P1",CultureInfo.InvariantCulture); }
                return 値.ToString("N0",CultureInfo.InvariantCulture);
            }
            Console.WriteLine($"| {鍵.Item1} | {鍵.Item2} | {書く(前[鍵])} | {書く(予測[鍵])} | {書く(後[鍵])} |");
        }
        return 0;
    }

    private static double 外れ(Dictionary<(string,string),double>予測,Dictionary<(string,string),double>実際,string 組,bool 割合){
        var 鍵=実際.Keys.Where(一つ=>一つ.Item1==組).ToArray();
        var 差=鍵.Sum(一つ=>Math.Abs(予測[一つ]-実際[一つ]));
        if(割合){ return 差/鍵.Length; }
        return 差/鍵.Sum(一つ=>実際[一つ]);
    }

    private static Dictionary<(string,string),double>数える(世界 世界){
        var 人数=new double[2,年齢.Length];
        var 有配偶=new double[2,年齢.Length];
        var 未婚=new double[2,年齢.Length];
        var 種類=new double[家族.Length];
        var 子の数=new double[子.Length];
        var 世帯=0;
        foreach(var (家,人たち) in 世界.家族()){
            var 夫婦=0;
            var 子ども=0;
            foreach(var 一人 in 人たち){
                var 区=Math.Min(一人.身元.年齢(世界.月)/5,年齢.Length-1);
                人数[一人.身元.性,区]++;
                if(一人.暮らし.配偶==(byte)配偶.有配偶){ 有配偶[一人.身元.性,区]++; }
                if(一人.暮らし.配偶==(byte)配偶.未婚){ 未婚[一人.身元.性,区]++; }
                if((役)一人.暮らし.役 is 役.夫 or 役.妻){ 夫婦++; }
                if((役)一人.暮らし.役==役.子){ 子ども++; }
            }
            if(家.施設){ continue; }
            世帯++;
            人[]写し=[..人たち.Select(static 一人=>new 人{ 役=(役)一人.暮らし.役,性=一人.身元.性 })];
            var 種=家族の種類.調べる(写し);
            if(種>=0){ 種類[家族の番(種)]++; }
            if(夫婦>=2){ 子の数[Math.Min(子ども,子.Length-1)]++; }
        }
        return まとめる(人数,有配偶,未婚,世帯,種類,子の数);
    }

    private static int 家族の番(int 種)=>種 switch{ 家族の種類.夫婦のみ=>0,家族の種類.夫婦と子=>1,家族の種類.男親と子 or 家族の種類.女親と子=>2,家族の種類.ひとり=>3,_=>4 };

    private static Dictionary<(string,string),double>まとめる(double[,]人数,double[,]有配偶,double[,]未婚,double 世帯,double[]種類,double[]子の数){
        Dictionary<(string,string),double>値=[];
        値[("人口","合計")]=人数.Cast<double>().Sum();
        for(var 番=0;番<2;番++){
            for(var 区=0;区<年齢.Length;区++){ 値[("性と5歳ごとの人口",$"{性[番]} {年齢[区]}")]=人数[番,区]; }
        }
        for(var 番=0;番<2;番++){
            for(var 区=3;区<年齢.Length;区++){
                値[("有配偶の割合",$"{性[番]} {年齢[区]}")]=有配偶[番,区]/人数[番,区];
                値[("未婚の割合",$"{性[番]} {年齢[区]}")]=未婚[番,区]/人数[番,区];
            }
        }
        値[("一般世帯の数","合計")]=世帯;
        for(var 番=0;番<家族.Length;番++){ 値[("家族の種類の割合",家族[番])]=種類[番]/種類.Sum(); }
        for(var 番=0;番<子.Length;番++){ 値[("夫婦の世帯の子の数の割合",子[番])]=子の数[番]/子の数.Sum(); }
        return 値;
    }

    /// <summary>国勢調査の一宮市の表から、同じ数を取る。年齢の分からない人は、同じ性の、分かる人の割合で分ける。</summary>
    private static Dictionary<(string,string),double>表から(string 根){
        string 所(string 名)=>Path.Combine(根,"一宮市",名+".csv");
        var 一歳=new 統計の表(所("人口_年齢各歳"),"男女");
        var 人数=new double[2,年齢.Length];
        for(var 番=0;番<2;番++){
            var 行=一歳.鍵の列.Single(鍵=>鍵.EndsWith("_"+性[番],StringComparison.Ordinal));
            foreach(var 列 in 一歳.値の列){
                if(列.StartsWith('R')||列.EndsWith("総数",StringComparison.Ordinal)||列.Contains("不詳",StringComparison.Ordinal)){ continue; }
                var 名=列[(列.IndexOf('_')+1)..];
                if(!char.IsAsciiDigit(名[0])){ continue; }
                人数[番,Math.Min(int.Parse(名[..名.IndexOf('歳')],CultureInfo.InvariantCulture)/5,年齢.Length-1)]+=一歳.値(行,列);
            }
            var 分かる=Enumerable.Range(0,年齢.Length).Sum(区=>人数[番,区]);
            var 全部=一歳.値(行,一歳.値の列.Single(static 列=>!列.StartsWith('R')&&列.EndsWith("総数",StringComparison.Ordinal)));
            for(var 区=0;区<年齢.Length;区++){ 人数[番,区]*=全部/分かる; }
        }
        var (有配偶,未婚)=配偶の割合(所("年齢と配偶関係"));
        for(var 番=0;番<2;番++){
            for(var 区=0;区<年齢.Length;区++){
                有配偶[番,区]*=人数[番,区];
                未婚[番,区]*=人数[番,区];
            }
        }
        var 主=new 統計の表(所("世帯主と家族の種類"),"世帯主の男女","世帯主の年齢");
        var 種類=new double[家族.Length];
        for(var 種=0;種<人口の統計.家族の列.Length;種++){
            // 2025 年の表は、見出しの読点の字だけが違う。
            var 列=主.値の列.Single(名=>名.Replace('、','，')==人口の統計.家族の列[種]);
            種類[家族の番(種)]+=主.値("0_総数|00_総数",列);
        }
        var 子の表=new 統計の表(所("夫婦の子の数と末の子"),"子供の有無・数","最年少の子供の年齢");
        double 組(string 名)=>子の表.値(名+"|0_総数","0_総数");
        return まとめる(人数,有配偶,未婚,主.値("0_総数|00_総数","0_総数"),種類,[組("1_子供なし"),組("21_子供が1人"),組("22_子供が2人"),組("23_子供が3人")+組("24_子供が4人以上")]);
    }

    /// <summary>［性 × 5 歳ごと］。有配偶と未婚の割合。配偶関係の分からない人は除く。</summary>
    private static (double[,]有配偶,double[,]未婚)配偶の割合(string 所){
        var 表=new 統計の表(所,"男女","配偶関係");
        var 有配偶=new double[2,年齢.Length];
        var 未婚=new double[2,年齢.Length];
        for(var 番=0;番<2;番++){
            for(var 区=3;区<年齢.Length;区++){
                // 85 歳から上の細かい区切りは、まとめて足す。
                var 列=表.値の列.Where(名=>!名.StartsWith('R')&&char.IsAsciiDigit(名[(名.IndexOf('_')+1)..][0])).Where(名=>{
                    var 後ろ=名[(名.IndexOf('_')+1)..];
                    return Math.Min(int.Parse(string.Concat(後ろ.TakeWhile(char.IsAsciiDigit)),CultureInfo.InvariantCulture)/5,年齢.Length-1)==区;
                }).ToArray();
                double 数(string 種)=>列.Sum(名=>表.値($"{番+1}_{性[番]}|{種}",名));
                var 全部=数("1_未婚")+数("2_有配偶")+数("3_死別")+数("4_離別");
                有配偶[番,区]=数("2_有配偶")/全部;
                未婚[番,区]=数("1_未婚")/全部;
            }
        }
        return (有配偶,未婚);
    }

    /// <summary>単純な予測：配偶関係の割合が、2015 年から 2020 年と同じだけ、もう 5 年動く。</summary>
    private static Dictionary<(string,string),double>配偶の流れ(Dictionary<(string,string),double>前){
        var (有配偶,未婚)=配偶の割合(Path.Combine(決まり.統計の根,"一宮市","年齢と配偶関係_2015.csv"));
        Dictionary<(string,string),double>値=[];
        for(var 番=0;番<2;番++){
            for(var 区=3;区<年齢.Length;区++){
                var 欄=$"{性[番]} {年齢[区]}";
                値[("有配偶の割合",欄)]=Math.Clamp(2*前[("有配偶の割合",欄)]-有配偶[番,区],0,1);
                値[("未婚の割合",欄)]=Math.Clamp(2*前[("未婚の割合",欄)]-未婚[番,区],0,1);
            }
        }
        return 値;
    }

    /// <summary>単純な予測：全員が 5 つ年を取るだけで、だれも亡くならず、移らない。0〜4 歳は 2020 年と同じ数とする。</summary>
    private static Dictionary<(string,string),double>年を進める(Dictionary<(string,string),double>前){
        Dictionary<(string,string),double>値=[];
        for(var 番=0;番<2;番++){
            for(var 区=0;区<年齢.Length;区++){
                double 前の(int 位)=>前[("性と5歳ごとの人口",$"{性[番]} {年齢[位]}")];
                var 数=前の(Math.Max(0,区-1));
                if(区==年齢.Length-1){ 数+=前の(区); }
                値[("性と5歳ごとの人口",$"{性[番]} {年齢[区]}")]=数;
            }
        }
        return 値;
    }
}
