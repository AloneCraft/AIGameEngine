using CSharpGameEngine.Entities;
using CSharpGameEngine.Execution;

namespace 人工人間.社会;

/// <summary>
/// 10 年のバックテスト。2010 年 10 月 1 日の一宮市を、2010 年までに分かっていた統計だけで作り、120 か月動かして、2020 年の国勢調査と比べる。
/// 比べる単純な予測は「2010 年の値（割合）がそのまま続く」。2020 年の値は段 1 で見ているので、目隠しの試験ではない。
/// 同じ住民とくじで、2 つの版を動かす。率の版は、出生を率で決め、結婚と離婚を起こさない（段 2）。選ぶ版は、出会い、結婚、離婚、出生を選択から起こす（段 4）。
/// </summary>
internal static class 振り返り {
    private static readonly int[]区切り=[15,20,25,30,35,40,45,50,55,60,65,70,75,80,85];
    private static readonly string[]表の区切り=["01_15～19歳","02_20～24歳","03_25～29歳","04_30～34歳","05_35～39歳","06_40～44歳","07_45～49歳","08_50～54歳","09_55～59歳","10_60～64歳","11_65～69歳","12_70～74歳","13_75～79歳","14_80～84歳","15_85歳以上"];
    private static readonly string[]性の鍵=["1_男","2_女"];

    /// <summary>1 つの時点の、比べる数。</summary>
    private sealed class 姿 {
        internal double 人口;
        internal readonly double[]年齢の組=new double[3];
        /// <summary>［性×18＋5 歳ごとの年齢］。最後の区切りは 85 歳から。</summary>
        internal readonly double[]性と5歳=new double[36];
        /// <summary>［性］［年齢の区切り］。就業者、15 歳以上の人。</summary>
        internal readonly double[][]働く=[new double[区切り.Length],new double[区切り.Length]];
        internal readonly double[][]人=[new double[区切り.Length],new double[区切り.Length]];
        internal double 失業;
        internal double[]産業=[];
        /// <summary>25〜34 歳の卒業者の、中学まで、高校、短大と高専、大学、大学院。</summary>
        internal readonly double[]学歴=new double[5];
        internal double 世帯;
        internal double 施設の人;
        /// <summary>夫婦の世帯。先頭は子なし。続きは［子の数 1〜4 × 8＋末の子の年齢の区切り］。</summary>
        internal readonly double[]夫婦の子=new double[33];
        /// <summary>1 人の世帯。［15 歳からの 5 歳ごとの年齢］。最後の区切りは 85 歳から。</summary>
        internal readonly double[]ひとり=new double[15];
        /// <summary>18 歳から、親の家に子の立場で住む、夫か妻のいない人。［15 歳からの 5 歳ごとの年齢］。国勢調査の側は 0 のまま。</summary>
        internal readonly double[]親の家=new double[15];
        /// <summary>［性］［年齢の区切り］。有配偶の人。</summary>
        internal readonly double[][]有配偶=[new double[区切り.Length],new double[区切り.Length]];
        internal readonly double[][]死別=[new double[区切り.Length],new double[区切り.Length]];
        internal readonly double[][]離別=[new double[区切り.Length],new double[区切り.Length]];
    }

    private static readonly string[]版の名=["率の版","選ぶ版"];

    internal static int する(int 人口の数,int くじの数,int 月数,bool 選ぶ版だけ){
        if(WorkerThreads.Count!=1){
            Console.Error.WriteLine($"{WorkerThreads.Variable}=1 を付けて動かす");
            return 2;
        }
        var 根=Path.Combine(決まり.統計の根,"2010年");
        人口の統計 統計=new(根,所得の年);
        var 全国=全国の表(Path.Combine(根,"全国"));
        動態の率 率=new(根,統計,"2005","2003-2007");
        本命の作り方 作り方=new(統計,new(根,全国.母,全国.年金,全国.働き));
        var 住民=new 人口[人口の数];
        Parallel.For(0,人口の数,new ParallelOptions{ MaxDegreeOfParallelism=4 },番=>住民[番]=作り方.作る((ulong)番+1));
        var 結果=new (姿 姿,List<月の記録>記録,SortedDictionary<string,int>悪い)[2][];
        for(var 版=0;版<2;版++){
            var 選ぶ=版==1;
            if(選ぶ版だけ&&!選ぶ){ continue; }
            var 一つの版=new (姿 姿,List<月の記録>記録,SortedDictionary<string,int>悪い)[人口の数*くじの数];
            Parallel.For(0,一つの版.Length,new ParallelOptions{ MaxDegreeOfParallelism=4 },番=>{
                using 世界 世界=new(住民[番/くじの数],(ulong)番+1,2010,率,選ぶ);
                世界.進める(月数);
                一つの版[番]=(数える(世界),世界.記録(),検査.する(世界));
            });
            結果[版]=一つの版;
        }
        結果[0]??=結果[1];
        var 前=表から(根,統計);
        var 後=表から(決まり.統計の根,決まり.統計);
        Console.WriteLine($"2010 年 10 月から {月数} か月。人口 {人口の数} 通り × くじ {くじの数} 通りの平均。所得の表は {所得の年} 年。");
        Console.WriteLine();
        年ごと([..結果.Select(static 版=>版.Select(static 一つ=>一つ.記録).ToArray())]);
        比べる([..結果.Select(static 版=>版.Select(static 一つ=>一つ.姿).ToArray())],前,後,統計.産業の名);
        var 悪い=結果.Sum(static 版=>版.Sum(static 一つ=>一つ.悪い.Values.Sum()));
        Console.WriteLine($"つじつまの合わない物: {悪い} 件 {string.Join("、",結果.SelectMany(static 版=>版.SelectMany(static 一つ=>一つ.悪い)).Where(static 組=>組.Value>0).GroupBy(static 組=>組.Key).Select(static 組=>$"{組.Key} {組.Sum(static 一つ=>一つ.Value)}"))}");
        return Convert.ToInt32(悪い>0);
    }

    /// <summary>2010 年より前で一番新しい、所得の表の年。</summary>
    private const string 所得の年="2007";

    /// <summary>2010 年の世界で、性と年齢ごとに、働く、探す、家にいる、学校にいる人の割合を、毎年数える。働く割合の外れの理由を調べる時に使う。</summary>
    internal static int 働きを調べる(int 月数,int 始めの年=2010){
        var (住民,率)=始めの住民(始めの年);
        using 世界 世界=new(住民,1,始めの年,率,true);
        Console.WriteLine($"家にいる人が 1 か月に働くことを考える割合（百分の）: {string.Join(" ",決まり.版(世界.市.版).暮らし.働くことを考える(率.働く見込みの動き(0),率.働く見込みの動き(12)).Select(static 値=>$"{値/1e7:F1}"))}、働く側の定数: {string.Join(" ",決まり.版(世界.市.版).暮らし.働く側の定数)}、出産の後の定数: {string.Join(" ",決まり.版(世界.市.版).暮らし.出産の後の定数)}");
        Console.WriteLine("| 月 | 性 | 年齢 | 人 | 働く | 探す | 家にいる | 学校（うち働く） |");
        Console.WriteLine("|---|---|---|---|---|---|---|---|");
        for(var 月=0;月<=月数;月+=12){
            var 数=new double[2,区切り.Length,6];
            foreach(var (_,人) in 世界.家族()){
                foreach(var 一人 in 人){
                    var 齢=一人.身元.年齢(世界.月);
                    if(齢<15){ continue; }
                    var 仕事=世界.仕事(一人.印);
                    var 区=Array.FindLastIndex(区切り,低=>低<=齢);
                    数[一人.身元.性,区,0]++;
                    数[一人.身元.性,区,仕事.状態]++;
                    if(仕事.状態==(byte)仕事の状態.学校&&仕事.月の収入>0){ 数[一人.身元.性,区,5]++; }
                }
            }
            for(var 性=0;性<2;性++){
                for(var 区=0;区<区切り.Length;区++){
                    string 割合(int 何)=>(数[性,区,何]/Math.Max(1,数[性,区,0])).ToString("P1",System.Globalization.CultureInfo.InvariantCulture);
                    Console.WriteLine($"| {月} | {人口の統計.性の名[性][2..]} | {区切り[区]}〜 | {数[性,区,0]:N0} | {割合(2)} | {割合(3)} | {割合(4)} | {割合(1)}（{割合(5)}） |");
                }
            }
            母の働き(世界);
            世界.進める(12);
        }
        return 0;
    }

    /// <summary>25〜44 歳の女性を、夫と住むかと、末の子の年齢で分け、人数と、働くか探す人の割合を出す。</summary>
    private static void 母の働き(世界 世界){
        string[]組=["夫と住まない","夫と住み、子なし","末の子 0 歳","末の子 1〜2 歳","末の子 3〜5 歳","末の子 6 歳から"];
        var 数=new int[4,組.Length,2];
        foreach(var (_,人) in 世界.家族()){
            var 末=int.MaxValue;
            foreach(var 一人 in 人){
                if(一人.暮らし.役==(byte)役.子){ 末=Math.Min(末,一人.身元.年齢(世界.月)); }
            }
            foreach(var 一人 in 人){
                var 齢=一人.身元.年齢(世界.月);
                if(一人.身元.性!=1||齢 is <25 or >=45){ continue; }
                var 種=0;
                if(一人.暮らし.役==(byte)役.妻){
                    種=末 switch{
                        <1=>2,
                        <3=>3,
                        <6=>4,
                        int.MaxValue=>1,
                        _=>5,
                    };
                }
                数[(齢-25)/5,種,0]++;
                数[(齢-25)/5,種,1]+=Convert.ToInt32((仕事の状態)世界.仕事(一人.印).状態 is 仕事の状態.働く or 仕事の状態.探す);
            }
        }
        for(var 区=0;区<4;区++){
            Console.WriteLine($"母 {世界.月} 女 {25+5*区}〜：{string.Join("、",組.Select((名,種)=>$"{名} {数[区,種,0]:N0} 人 {(100.0*数[区,種,1]/Math.Max(1,数[区,種,0])).ToString("F1",System.Globalization.CultureInfo.InvariantCulture)}%"))}");
        }
    }

    /// <summary>
    /// 動かした後に初めて結婚した、子のない妻を追い、結婚した年齢の 5 歳ごとと、結婚からの年数ごとに、1 年に第 1 子を産む数を出す。
    /// 全国の人口動態統計（結婚期間と母の年齢ごとの第 1 子）と比べるため。
    /// </summary>
    internal static int 第一子を調べる(int 月数,int 始めの年){
        const int 年の数=動態の率.結婚の年数の数;
        var (住民,率)=始めの住民(始めの年);
        using 世界 世界=new(住民,1,始めの年,率,true);
        var 版=決まり.版(世界.市.版);
        Console.WriteLine($"定数：子のない夫婦 {string.Join(" / ",版.第一子.Chunk(年の数).Select(static 一つ=>string.Join(" ",一つ)))}、子のある夫婦 {string.Join(" ",版.子を持つ)}");
        HashSet<Entity>未婚=[];
        Dictionary<Entity,(int 月,int 区)>待つ=[];
        // ［結婚した年齢 20〜39 歳を 5 歳ごと］［結婚からの年数］。
        var 産んだ=new double[4,年の数];
        var 居た月=new double[4,年の数];
        var 結婚=new int[4];
        // ［何人目の子］この 1 年に生まれた数。［子の数］夫と住む 20〜49 歳の妻の数と、そのうちまだ子を望む妻の数。
        var 生まれた=new int[5];
        for(var 回=0;回<=月数;回++){
            if(回>0){ 世界.進める(); }
            var 月=世界.月;
            if(回%12==0){
                var 妻=new int[4];
                var 望む=new int[4];
                foreach(var (_,人) in 世界.家族()){
                    foreach(var (印,身元,暮らし,_) in 人){
                        if(身元.性!=1||暮らし.相手==default||身元.年齢(月) is <20 or >=50){ continue; }
                        var 数=世界.World.出産を読む(印).子の数;
                        妻[Math.Min(3,数)]++;
                        if(結婚の決まり.夫婦の望み(世界.World.好みを読む(印).子の希望,世界.World.好みを読む(暮らし.相手).子の希望)>数){ 望む[Math.Min(3,数)]++; }
                    }
                }
                Console.WriteLine($"{始めの年+回/12} 生まれた子（1 人目から） {string.Join(" ",生まれた[1..])}、夫と住む妻（子 0、1、2、3 人から） {string.Join(" ",妻)}、そのうちまだ望む {string.Join(" ",望む)}");
                Array.Clear(生まれた);
            }
            foreach(var (_,人) in 世界.家族()){
                foreach(var (印,身元,暮らし,_) in 人){
                    if(身元.性!=1){ continue; }
                    var 出産=世界.World.出産を読む(印);
                    var 子の数=出産.子の数;
                    if(回>0&&出産.最後の月==月-1){ 生まれた[Math.Min(4,子の数)]++; }
                    if(暮らし.配偶==(byte)配偶.未婚){
                        未婚.Add(印);
                    }else if(未婚.Remove(印)&&暮らし.相手!=default&&子の数==0&&身元.年齢(月) is >=20 and <40){
                        var 区=(身元.年齢(月)-20)/5;
                        結婚[区]++;
                        待つ.Add(印,(月,区));
                    }else if(待つ.TryGetValue(印,out var 初め)){
                        var 年=(月-初め.月-1)/12;
                        if(暮らし.相手==default||年>=年の数){
                            待つ.Remove(印);
                            continue;
                        }
                        居た月[初め.区,年]++;
                        if(子の数==0){ continue; }
                        産んだ[初め.区,年]++;
                        待つ.Remove(印);
                    }
                }
            }
        }
        for(var 区=0;区<4;区++){
            Console.WriteLine($"{20+5*区}〜{24+5*区} 歳で結婚 {結婚[区]:N0} 件、結婚からの年数ごとの、子のない妻 1 人の 1 年の第 1 子: {string.Join(" ",Enumerable.Range(0,年の数).Select(年=>$"{1-Math.Exp(-12*産んだ[区,年]/Math.Max(1,居た月[区,年])):F2}"))}");
        }
        return 0;
    }

    /// <summary>
    /// 1 人の世帯が何から生まれたかを数える。終わりに 1 人で暮らす人を、始めの日にいた所（ひとり、親の家、夫婦、そのほか）と、転入して来た人に分ける。
    /// 続けて、同じ年齢の始めの日の人に対する割合を、始めと終わりで比べる。
    /// </summary>
    internal static int 世帯を調べる(int 月数,int 始めの年){
        var (住民,率)=始めの住民(始めの年);
        using 世界 世界=new(住民,1,始めの年,率,true);
        static int 組(int 年齢)=>Math.Clamp(年齢/5-3,0,14);
        static int 所(暮らし 暮らし)=>(役)暮らし.役 switch{ 役.ひとり=>0,役.子=>1,役.夫 or 役.妻=>2,_=>3 };
        Dictionary<int,int>始め=[];
        // ［0 が始め、1 が終わり］［配偶があった人か］［年齢の組］
        var 独身=new double[2,2,15];
        var ひとり=new double[2,2,15];
        var 元=new int[15,5];
        var 家の数=new int[2];
        for(var 回=0;回<2;回++){
            if(回==1){ 世界.進める(月数); }
            foreach(var (家,人) in 世界.家族()){
                if(!家.施設){ 家の数[回]++; }
                foreach(var 一人 in 人){
                    if(回==0){ 始め[一人.身元.番号]=所(一人.暮らし); }
                    var 齢=一人.身元.年齢(世界.月);
                    if(齢<15||一人.暮らし.相手!=default){ continue; }
                    var 結婚した=Convert.ToInt32(一人.暮らし.配偶!=(byte)配偶.未婚);
                    独身[回,結婚した,組(齢)]++;
                    if((役)一人.暮らし.役!=役.ひとり){ continue; }
                    ひとり[回,結婚した,組(齢)]++;
                    if(回==1){ 元[組(齢),始め.GetValueOrDefault(一人.身元.番号,4)]++; }
                }
            }
        }
        Console.WriteLine($"離婚して戻る割合（年代ごと） {string.Join(" ",決まり.版(世界.市.版).戻る割合.Select(static 値=>$"{値:P0}"))}。離婚 {世界.記録().Sum(static 月=>月.離婚):N0} 件、離婚して戻った {世界.記録().Sum(static 月=>月.離婚して戻った):N0}、転入して戻った {世界.記録().Sum(static 月=>月.転入して戻った):N0}");
        Console.WriteLine($"{始めの年} 年から {月数} か月。世帯 {家の数[0]:N0} → {家の数[1]:N0}");
        Console.WriteLine("| 年齢 | 始めの 1 人の世帯 | 終わり | 元もひとり | 親の家から | 夫婦から | そのほかから | 転入 | 未婚のうちひとり：始め | 終わり | 結婚した人（相手のいない）のうちひとり：始め | 終わり |");
        Console.WriteLine("|---|---|---|---|---|---|---|---|---|---|---|---|");
        for(var 番=0;番<15;番++){
            string 割合(int 回,int 種)=>$"{ひとり[回,種,番]/Math.Max(1,独身[回,種,番]):P1}";
            Console.WriteLine($"| {15+番*5}〜 | {ひとり[0,0,番]+ひとり[0,1,番]:N0} | {ひとり[1,0,番]+ひとり[1,1,番]:N0} | {string.Join(" | ",Enumerable.Range(0,5).Select(所=>元[番,所]))} | {割合(0,0)} | {割合(1,0)} | {割合(0,1)} | {割合(1,1)} |");
        }
        return 0;
    }

    /// <summary>
    /// 選ぶ版の出生が減る理由を調べる。2010 年の住民を 1 つ作り、選ぶ版で動かし、毎年 10 月に、20〜44 歳の女性を 5 歳ごとに数える。
    /// 人数、有配偶、夫と住む、子をまだ望む（夫と住み、2 人の望む子の数の少ない方が今の子の数より多い）、交際中、この 1 年に産んだ人の割合を出す。
    /// </summary>
    internal static int 出生を調べる(int 月数,int 始めの年=2010){
        var (住民,率)=始めの住民(始めの年);
        using 世界 世界=new(住民,1,始めの年,率,true);
        var 版=決まり.版(世界.市.版);
        for(var 性=0;性<結婚の決まり.種類の数;性++){
            Console.WriteLine($"{((string[])["未婚の男","未婚の女","再婚の男","再婚の女"])[性]} 結婚の定数（2 歳から 5 歳ごとの節）: {string.Join(" ",版.結婚の定数[性])}");
            Console.WriteLine($"  目標（千分の、1 か月、18 歳から 2 歳ごと）: {string.Join(" ",版.結婚の目標[性].Skip(18).Where(static (_,番)=>番%2==0).Select(static 値=>$"{値*1000:F2}"))}");
        }
        Console.WriteLine($"子を持つかの定数: {string.Join(" ",版.子を持つ)}、出生の倍率 {版.出生の倍率:F3}");
        Console.WriteLine("年 | 年齢 | 人数 | 有配偶 | 夫と住む | 子を望む | 交際中 | 1年に産んだ | 産んだ人数");
        Dictionary<Entity,int>前の未婚=[];
        for(var 年=0;年*12<=月数;年++){
            if(年>0){ 世界.進める(12); }
            // 1 年前に未婚だった人のうち、今、未婚でない人の割合を、1 年前の性と年齢 5 歳ごとに、1 か月の割合に直す。
            var 未婚だった=new double[2,12];
            var 結婚した=new double[2,12];
            // 今の相手のいない人に、目標の割合を 1 年分掛けた件数［男、女］。
            var 目標の件数=new double[2];
            Dictionary<Entity,int>今の未婚=[];
            foreach(var (_,人) in 世界.家族()){
                foreach(var 一人 in 人){
                    var 齢=一人.身元.年齢(世界.月);
                    if(一人.暮らし.配偶!=(byte)配偶.有配偶&&齢 is >=結婚の決まり.最低 and <=結婚の決まり.最高){ 目標の件数[一人.身元.性]+=12*版.結婚の目標[結婚の決まり.種類(一人.身元.性,一人.暮らし.配偶)][齢]; }
                    if(前の未婚.TryGetValue(一人.印,out var 前)){
                        未婚だった[前/100,前%100]++;
                        if(一人.暮らし.配偶!=(byte)配偶.未婚){ 結婚した[前/100,前%100]++; }
                    }
                    if(一人.暮らし.配偶==(byte)配偶.未婚&&齢 is >=結婚の決まり.最低 and <=結婚の決まり.最高){ 今の未婚[一人.印]=一人.身元.性*100+齢/5; }
                }
            }
            Console.WriteLine($"{始めの年+年} 今の相手のいない人の、目標どおりの 1 年の結婚: 男 {目標の件数[0]:N0}、女 {目標の件数[1]:N0}");
            if(年>0){
                Console.WriteLine($"{始めの年+年} 月ごとの出生: {string.Join(" ",世界.記録().TakeLast(12).Select(static 一つ=>一つ.出生))}");
                var 結婚=世界.記録().TakeLast(12).Sum(static 一つ=>一つ.結婚);
                Console.WriteLine($"{始めの年+年} 結婚 {結婚:N0} 件。1 年前に未婚で、今は未婚でない人: 男 {Enumerable.Range(0,12).Sum(組=>結婚した[0,組]):N0}、女 {Enumerable.Range(0,12).Sum(組=>結婚した[1,組]):N0}（年齢 5 歳ごと、15 歳から。男 {string.Join(" ",Enumerable.Range(3,8).Select(組=>結婚した[0,組]))}、女 {string.Join(" ",Enumerable.Range(3,8).Select(組=>結婚した[1,組]))}）");
                for(var 性=0;性<2;性++){
                    Console.WriteLine($"{始めの年+年} {性の鍵[性]} 1 年前に未婚だった人が 1 か月に結婚した割合（千分の）: {string.Join(" ",Enumerable.Range(3,9).Select(組=>$"{-Math.Log(1-結婚した[性,組]/Math.Max(1,未婚だった[性,組]))/12*1000:F2}"))}");
                }
            }
            前の未婚=今の未婚;
            var 数=new double[5,7];
            foreach(var (_,人) in 世界.家族()){
                foreach(var 一人 in 人){
                    var 齢=一人.身元.年齢(世界.月);
                    if(一人.身元.性!=1||齢<20||齢>=45){ continue; }
                    var 区=(齢-20)/5;
                    数[区,0]++;
                    if(一人.暮らし.配偶==(byte)配偶.有配偶){ 数[区,1]++; }
                    var 出産=世界.World.出産を読む(一人.印);
                    if(一人.暮らし.相手!=default){
                        数[区,2]++;
                        var 望み=結婚の決まり.夫婦の望み(世界.World.好みを読む(一人.印).子の希望,世界.World.好みを読む(一人.暮らし.相手).子の希望);
                        if(望み>出産.子の数){ 数[区,3]++; }
                    }
                    if(世界.World.TryGetComponent(一人.印,out 交際 交際)&&交際.関係!=default){ 数[区,4]++; }
                    if(出産.最後の月>世界.月-12){
                        数[区,5]++;
                    }
                }
            }
            for(var 区=0;区<5;区++){
                var 全=Math.Max(1,数[区,0]);
                Console.WriteLine($"{始めの年+年} | {20+区*5}〜 | {数[区,0]:N0} | {数[区,1]/全:P0} | {数[区,2]/全:P0} | {数[区,3]/全:P0} | {数[区,4]/全:P0} | {数[区,5]/全:P1} | {数[区,5]:N0}");
            }
        }
        return 0;
    }

    private static (人口 住民,動態の率 率)二〇一〇年(){
        var 根=Path.Combine(決まり.統計の根,"2010年");
        人口の統計 統計=new(根,所得の年);
        var 全国=全国の表(Path.Combine(根,"全国"));
        動態の率 率=new(根,統計,"2005","2003-2007");
        return (new 本命の作り方(統計,new(根,全国.母,全国.年金,全国.働き)).作る(1),率);
    }

    internal static (人口 住民,動態の率 率)始めの住民(int 始めの年){
        if(始めの年==2020){ return (new 本命の作り方(決まり.統計,new(決まり.統計の根)).作る(1),決まり.率); }
        return 二〇一〇年();
    }

    private static (string 母,string 年金,string 働き)全国の表(string 所){
        string 年(string 頭,string 尾){
            var 名=Path.GetFileNameWithoutExtension(Directory.GetFiles(所,頭+"*.csv").Single());
            return 名[頭.Length..^尾.Length];
        }
        return (年("末の子の年齢と母の仕事_",""),年("厚生年金の月額_",""),年("妻の年齢と夫婦の働き方_",""));
    }

    private static 姿 数える(世界 世界){
        姿 姿=new(){ 産業=new double[決まり.統計.産業の名.Length] };
        var 月=世界.月;
        foreach(var (家,人) in 世界.家族()){
            if(家.施設){ 姿.施設の人+=人.Count(); }
            if(!家.施設){
                姿.世帯++;
                if(人.Count()==1){ 姿.ひとり[Math.Clamp(人.First().身元.年齢(月)/5-3,0,14)]++; }
                if(夫婦の子の欄([..人.Select(一人=>((役)一人.暮らし.役,一人.身元.年齢(月)))]) is var 欄 and >=0){ 姿.夫婦の子[欄]++; }
            }
            foreach(var 一人 in 人){
                var 齢=一人.身元.年齢(月);
                姿.人口++;
                姿.性と5歳[一人.身元.性*18+Math.Min(齢/5,17)]++;
                if(齢<15){
                    姿.年齢の組[0]++;
                }else if(齢<65){
                    姿.年齢の組[1]++;
                }else{
                    姿.年齢の組[2]++;
                }
                if(齢<15){ continue; }
                if(齢>=18&&!家.施設&&(役)一人.暮らし.役==役.子&&一人.暮らし.相手==default){ 姿.親の家[Math.Min(齢/5-3,14)]++; }
                var 区=Array.FindLastIndex(区切り,低=>低<=齢);
                var 仕事=世界.仕事(一人.印);
                姿.人[一人.身元.性][区]++;
                if(一人.暮らし.配偶==(byte)配偶.有配偶){ 姿.有配偶[一人.身元.性][区]++; }
                if(一人.暮らし.配偶==(byte)配偶.死別){ 姿.死別[一人.身元.性][区]++; }
                if(一人.暮らし.配偶==(byte)配偶.離別){ 姿.離別[一人.身元.性][区]++; }
                // 学校に通いながら働く人は、国勢調査では就業者に入る。産業は持たないので、産業の割合には入れない。
                if(仕事.月の収入>0){ 姿.働く[一人.身元.性][区]++; }
                if(仕事.状態==(byte)仕事の状態.働く){ 姿.産業[仕事.産業]++; }
                if(仕事.状態==(byte)仕事の状態.探す){ 姿.失業++; }
                if(齢 is >=25 and <35&&仕事.状態!=(byte)仕事の状態.学校){ 姿.学歴[お金の決まり.学歴の段((学歴)世界.学び(一人.印).学歴)]++; }
            }
        }
        return 姿;
    }

    /// <summary>夫婦の世帯の、子の数と末の子の年齢の欄。夫と妻がそろっていない家は −1。</summary>
    private static int 夫婦の子の欄(List<(役 役,int 年齢)>家族){
        if(家族.Count(static 一人=>一人.役 is 役.夫 or 役.妻)<2){ return -1; }
        var 子=家族.Where(static 一人=>一人.役==役.子).Select(static 一人=>一人.年齢).ToArray();
        if(子.Length==0){ return 0; }
        return 1+(Math.Min(子.Length,4)-1)*8+目標.末の子の区切り(子.Min());
    }

    /// <summary>国勢調査の表から、同じ数を取る。年齢の分からない人の分は、分かる人の割合で分けない（割合で比べるので消える）。</summary>
    private static 姿 表から(string 根,人口の統計 統計){
        string 所(string 名)=>Path.Combine(根,"一宮市",名+".csv");
        姿 姿=new(){ 人口=統計.総人口,産業=new double[統計.産業の名.Length] };
        for(var 齢=0;齢<=人口の統計.最高年齢;齢++){
            var 数=統計.年齢[0][齢]+統計.年齢[1][齢];
            for(var 性=0;性<2;性++){ 姿.性と5歳[性*18+Math.Min(齢/5,17)]+=統計.年齢[性][齢]; }
            if(齢<15){
                姿.年齢の組[0]+=数;
            }else if(齢<65){
                姿.年齢の組[1]+=数;
            }else{
                姿.年齢の組[2]+=数;
            }
        }
        var 働=new 統計の表(所("年齢と働いているか"),"男女","年齢");
        for(var 性=0;性<2;性++){
            for(var 区=0;区<区切り.Length;区++){
                var 鍵=$"{性の鍵[性]}|{表の区切り[区]}";
                if(!働.鍵の列.Contains(鍵)){
                    // 85 歳以上が細かく分かれている表は、足し合わせる。
                    foreach(var 細かい in 働.鍵の列.Where(鍵_=>鍵_.StartsWith(性の鍵[性]+"|",StringComparison.Ordinal)&&年齢の下限(鍵_)>=85)){
                        姿.働く[性][区]+=働.値(細かい,"11_就業者")*不詳を分ける(働,細かい);
                        姿.人[性][区]+=働.値(細かい,"0_総数");
                    }
                    continue;
                }
                姿.働く[性][区]=働.値(鍵,"11_就業者")*不詳を分ける(働,鍵);
                姿.人[性][区]=働.値(鍵,"0_総数");
            }
        }
        姿.失業=働.値("0_総数|00_総数","12_完全失業者")*不詳を分ける(働,"0_総数|00_総数");
        // 有配偶の割合は、配偶関係の 4 つの和を分母にする（配偶関係の分からない人を除く）。
        var 配=new 統計の表(所("年齢と配偶関係"),"男女","配偶関係");
        for(var 性=0;性<2;性++){
            for(var 区=0;区<区切り.Length;区++){
                var 列=表の区切り[区];
                if(区==区切り.Length-1){ 列="R4_（再掲）85歳以上"; }
                var 四つ=((string[])["1_未婚","2_有配偶","3_死別","4_離別"]).Sum(種=>配.値($"{性の鍵[性]}|{種}",列));
                foreach(var (種,先) in ((string,double[][])[])[("2_有配偶",姿.有配偶),("3_死別",姿.死別),("4_離別",姿.離別)]){ 先[性][区]=配.値($"{性の鍵[性]}|{種}",列)/Math.Max(1,四つ)*姿.人[性][区]; }
            }
        }
        var 産=new 統計の表(所("年齢と産業"),"男女","産業3部門","産業");
        for(var 番=0;番<統計.産業の名.Length;番++){
            var 鍵=産.鍵の列.First(鍵_=>鍵_.StartsWith("0_総数|",StringComparison.Ordinal)&&鍵_.EndsWith("|"+統計.産業の名[番],StringComparison.Ordinal));
            姿.産業[番]=産.値(鍵,"00_総数");
        }
        var 学=new 統計の表(所("年齢と学歴"),"男女","年齢");
        string[]学歴の列=["11_（卒業者）小学校","12_（卒業者）中学校","13_（卒業者）高校・旧中","14_（卒業者）短大・高専","15_（卒業者）大学","16_（卒業者）大学院"];
        int[]段=[0,0,1,2,3,4];
        foreach(var 年齢 in (string[])["03_25～29歳","04_30～34歳"]){
            for(var 番=0;番<学歴の列.Length;番++){ 姿.学歴[段[番]]+=学.値("0_総数|"+年齢,学歴の列[番]); }
        }
        姿.世帯=統計.世帯の数;
        姿.施設の人=統計.施設の人;
        // 年齢の分からない 1 人の世帯は、分かる世帯の割合で分ける［仮定］。
        for(var 番=0;番<15;番++){ 姿.ひとり[番]=統計.世帯主の表.値(統計.世帯主の表.鍵の列.Single(鍵=>鍵.StartsWith($"0_総数|{番+2:D2}_",StringComparison.Ordinal)),"3_単独世帯"); }
        var 全部=統計.世帯主の表.値("0_総数|00_総数","3_単独世帯")/姿.ひとり.Sum();
        for(var 番=0;番<15;番++){ 姿.ひとり[番]*=全部; }
        姿.夫婦の子[0]=統計.子の表.値("1_子供なし|0_総数","0_総数");
        for(var 番=0;番<32;番++){ 姿.夫婦の子[番+1]=統計.子の表.値($"{目標.子の数[番/8+1]}|{目標.末の子[番%8]}","0_総数"); }
        return 姿;
    }

    /// <summary>
    /// 働いているか分からない人を、同じ性と年齢の、分かる人の割合で分ける時に掛ける倍率。
    /// 2020 年の表は国が補ってあるので 1 になる。2010 年の表は補っていないので、そのまま割ると、働く人の割合が約 3〜5 ポイント低く出る。
    /// </summary>
    internal static double 不詳を分ける(統計の表 働,string 鍵){
        var 分かる=働.値(鍵,"1_労働力人口")+働.値(鍵,"2_非労働力人口");
        if(分かる==0){ return 1; }
        return 働.値(鍵,"0_総数")/分かる;
    }

    private static int 年齢の下限(string 鍵){
        var 名=鍵[(鍵.IndexOf('|')+1)..];
        var 数=new string([..名.SkipWhile(static 字=>字!='_').Skip(1).TakeWhile(char.IsAsciiDigit)]);
        if(数.Length==0){ return -1; }
        return int.Parse(数,System.Globalization.CultureInfo.InvariantCulture);
    }

    private static void 年ごと(List<月の記録>[][]記録){
        Dictionary<int,int[]>読む(string 名)=>File.ReadLines(Path.Combine(決まり.統計の根,"一宮市",名+".csv")).Skip(1).Select(static 行=>行.Split(',').Select(int.Parse).ToArray()).ToDictionary(static 行=>行[0]);
        var 動態=読む("年ごとの出生と死亡");
        var 結婚=読む("年ごとの結婚と離婚");
        (string 名,Func<月の記録,int>何,Dictionary<int,int[]>実際,int 列)[]物=[
            ("出生",static 月=>月.出生,動態,1),
            ("死亡",static 月=>月.死亡,動態,2),
            ("結婚",static 月=>月.結婚,結婚,1),
            ("離婚",static 月=>月.離婚,結婚,2),
        ];
        foreach(var (名,何,実際,列) in 物){
            Console.WriteLine($"| 年 | {名}：率の版 | {名}：選ぶ版 | {名}：2010年が続く | {名}：実際 |");
            Console.WriteLine("|---|---|---|---|---|");
            var 外れ=new double[3];
            var 年数=0;
            for(var 年=2011;年<=2019;年++){
                if(!実際.TryGetValue(年,out var 本当)){ continue; }
                // 0 の月が 2010 年 10 月なので、2011 年 1 月は 3。
                var 版=記録.Select(一つの版=>一つの版.Average(一つ=>一つ.Where(月=>(月.月+9)/12==年-2010).Sum(何))).ToArray();
                var 続く=実際[2010][列];
                外れ[0]+=Math.Abs(版[0]/本当[列]-1);
                外れ[1]+=Math.Abs(版[1]/本当[列]-1);
                外れ[2]+=Math.Abs(続く/(double)本当[列]-1);
                年数++;
                Console.WriteLine($"| {年} | {版[0]:N0} | {版[1]:N0} | {続く:N0} | {本当[列]:N0} |");
            }
            Console.WriteLine($"| 外れの平均 | {外れ[0]/年数:P1} | {外れ[1]/年数:P1} | {外れ[2]/年数:P1} | |");
            Console.WriteLine();
        }
        Console.WriteLine($"選ぶ版の、10 年の交際の始まり {記録[1].Average(static 一つ=>一つ.Sum(static 月=>月.交際)):N0}、アプリでの結婚 {記録[1].Average(static 一つ=>一つ.Sum(static 月=>月.アプリで結婚)):N0}、後におとなが残らないため成り立たなかった結婚 {記録[1].Average(static 一つ=>一つ.Sum(static 月=>月.住めなかった結婚)):N0}。");
        Console.WriteLine($"選ぶ版の、10 年に親の家へ戻った人：離婚 {記録[1].Average(static 一つ=>一つ.Sum(static 月=>月.離婚して戻った)):N0}、転入 {記録[1].Average(static 一つ=>一つ.Sum(static 月=>月.転入して戻った)):N0}");
        Console.WriteLine($"選ぶ版の、10 年の独立 {記録[1].Average(static 一つ=>一つ.Sum(static 月=>月.独立)):N0}、施設に入った人 {記録[1].Average(static 一つ=>一つ.Sum(static 月=>月.施設に入った人)):N0}。");
        Console.WriteLine($"転入 − 転出（10 年）: 率の版 {記録[0].Average(static 一つ=>一つ.Sum(static 月=>月.転入-月.転出)):N0}、選ぶ版 {記録[1].Average(static 一つ=>一つ.Sum(static 月=>月.転入-月.転出)):N0}");
        Console.WriteLine();
    }

    private static void 比べる(姿[][]結果,姿 前,姿 後,string[]産業の名){
        Console.WriteLine("| 物 | 率の版 | 選ぶ版 | 2010年が続く | 2020年の実際 |");
        Console.WriteLine("|---|---|---|---|---|");
        void 行(string 名,Func<姿,double>何,string 形){
            Console.WriteLine($"| {名} | {結果[0].Average(何).ToString(形)} | {結果[1].Average(何).ToString(形)} | {何(前).ToString(形)} | {何(後).ToString(形)} |");
        }
        行("人口",static 姿=>姿.人口,"N0");
        行("15歳未満の割合",static 姿=>姿.年齢の組[0]/姿.年齢の組.Sum(),"P1");
        行("65歳以上の割合",static 姿=>姿.年齢の組[2]/姿.年齢の組.Sum(),"P1");
        行("一般世帯の数",static 姿=>姿.世帯,"N0");
        行("施設に住む人",static 姿=>姿.施設の人,"N0");
        double 年齢の外れ(Func<int,double>予測)=>Enumerable.Range(0,36).Sum(番=>Math.Abs(予測(番)-後.性と5歳[番]))/後.性と5歳.Sum();
        Console.WriteLine($"| 性と5歳ごとの人口の外れ | {年齢の外れ(番=>結果[0].Average(姿=>姿.性と5歳[番])):P2} | {年齢の外れ(番=>結果[1].Average(姿=>姿.性と5歳[番])):P2} | {年齢の外れ(番=>前.性と5歳[番]):P2} | |");
        行("就業者",static 姿=>姿.働く.Sum(static 行_=>行_.Sum()),"N0");
        行("完全失業者",static 姿=>姿.失業,"N0");
        Console.WriteLine();
        Console.WriteLine("| 性 | 年齢 | 率の版 | 選ぶ版 | 2020年の実際 | 選ぶ版の差 |");
        Console.WriteLine("|---|---|---|---|---|---|");
        for(var 番=0;番<36;番++){
            var 予測=結果.Select(版=>版.Average(姿=>姿.性と5歳[番])).ToArray();
            Console.WriteLine($"| {"男女"[番/18]} | {番%18*5}〜 | {予測[0]:N0} | {予測[1]:N0} | {後.性と5歳[番]:N0} | {予測[1]-後.性と5歳[番]:N0} |");
        }
        Console.WriteLine();
        性と年齢("働く人の割合",static 姿=>姿.働く,結果,前,後);
        性と年齢("有配偶の割合",static 姿=>姿.有配偶,結果,前,後);
        性と年齢("死別の割合",static 姿=>姿.死別,結果,前,後);
        性と年齢("離別の割合",static 姿=>姿.離別,結果,前,後);
        夫婦の子の表(結果,前,後);
        ひとりの表(結果,前,後);
        割合の表("産業",産業の名,static 姿=>姿.産業,結果,前,後,"F2");
        割合の表("25〜34歳の最後の学校",["中学まで","高校","短大と高専","大学","大学院"],static 姿=>姿.学歴,結果,前,後,"F1");
    }

    /// <summary>夫婦の世帯の、子の数の割合と、その内訳の世帯の数。</summary>
    private static void 夫婦の子の表(姿[][]結果,姿 前,姿 後){
        double[]数(姿 姿)=>[姿.夫婦の子[0],..Enumerable.Range(0,4).Select(子=>姿.夫婦の子[(1+子*8)..(9+子*8)].Sum())];
        割合の表("夫婦の世帯の子の数",["0人","1人","2人","3人","4人から"],数,結果,前,後,"F2");
        Console.WriteLine("| 夫婦の世帯（選ぶ版／2010年／2020年の実際） | 1人 | 2人 | 3人から |");
        Console.WriteLine("|---|---|---|---|");
        for(var 末=0;末<8;末++){
            string 欄(int[]子)=>string.Join("／",((姿[][])[結果[1],[前],[後]]).Select(組=>組.Average(姿=>子.Sum(数=>姿.夫婦の子[1+数*8+末])).ToString("N0")));
            Console.WriteLine($"| 末の子 {目標.末の子[末][2..]} | {欄([0])} | {欄([1])} | {欄([2,3])} |");
        }
        Console.WriteLine();
    }

    private static void ひとりの表(姿[][]結果,姿 前,姿 後){
        Console.WriteLine("| 1 人の世帯の年齢 | 率の版 | 選ぶ版 | 2010年が続く | 2020年の実際 | 選ぶ版で、親の家に住む子 |");
        Console.WriteLine("|---|---|---|---|---|---|");
        for(var 番=0;番<15;番++){
            Console.WriteLine($"| {15+番*5}〜 | {結果[0].Average(姿=>姿.ひとり[番]):N0} | {結果[1].Average(姿=>姿.ひとり[番]):N0} | {前.ひとり[番]:N0} | {後.ひとり[番]:N0} | {結果[1].Average(姿=>姿.親の家[番]):N0} |");
        }
        Console.WriteLine();
    }

    /// <summary>性と年齢ごとの割合。外れは、割合の差（ポイント）の平均。</summary>
    private static void 性と年齢(string 名,Func<姿,double[][]>何,姿[][]結果,姿 前,姿 後){
        Console.WriteLine($"| 性 | 年齢 | {名}：率の版 | 選ぶ版 | 2010年が続く | 2020年の実際 |");
        Console.WriteLine("|---|---|---|---|---|---|");
        var 外れ=new double[3];
        var 数=0;
        for(var 性=0;性<2;性++){
            for(var 区=0;区<区切り.Length;区++){
                double 割合(姿 姿)=>何(姿)[性][区]/Math.Max(1,姿.人[性][区]);
                var 版=結果.Select(一つの版=>一つの版.Average(割合)).ToArray();
                var 実際=割合(後);
                外れ[0]+=Math.Abs(版[0]-実際);
                外れ[1]+=Math.Abs(版[1]-実際);
                外れ[2]+=Math.Abs(割合(前)-実際);
                数++;
                Console.WriteLine($"| {性の名[性]} | {区切り[区]}〜 | {版[0]:P1} | {版[1]:P1} | {割合(前):P1} | {実際:P1} |");
            }
        }
        Console.WriteLine($"| 平均の外れ（ポイント） | | {外れ[0]/数*100:F1} | {外れ[1]/数*100:F1} | {外れ[2]/数*100:F1} | |");
        Console.WriteLine();
    }

    private static void 割合の表(string 名,string[]区分,Func<姿,double[]>何,姿[][]結果,姿 前,姿 後,string 形){
        Console.WriteLine($"| {名} | 率の版 | 選ぶ版 | 2010年が続く | 2020年の実際 |");
        Console.WriteLine("|---|---|---|---|---|");
        var 外れ=new double[3];
        for(var 番=0;番<区分.Length;番++){
            double 割合(姿 姿)=>何(姿)[番]/何(姿).Sum();
            var 版=結果.Select(一つの版=>一つの版.Average(割合)).ToArray();
            外れ[0]+=Math.Abs(版[0]-割合(後));
            外れ[1]+=Math.Abs(版[1]-割合(後));
            外れ[2]+=Math.Abs(割合(前)-割合(後));
            Console.WriteLine($"| {区分[番]} | {版[0]:P1} | {版[1]:P1} | {割合(前):P1} | {割合(後):P1} |");
        }
        Console.WriteLine($"| 平均の外れ（ポイント） | {(外れ[0]/区分.Length*100).ToString(形)} | {(外れ[1]/区分.Length*100).ToString(形)} | {(外れ[2]/区分.Length*100).ToString(形)} | |");
        Console.WriteLine();
    }

    private static readonly string[]性の名=["男","女"];
}
