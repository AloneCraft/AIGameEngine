using System.Diagnostics;
using System.Globalization;

namespace 人工人間.社会;

/// <summary>マッチングアプリの広まりを、使う割合を与えずに出せるかを試す［要求］。比べ方は Validation_Lv2 の「段2」に書く。</summary>
internal static class 広まり {
    /// <summary>人と直接会う場で、感染症の間に会えなくなる割合（千分の）［仮定］。</summary>
    internal const int 感染症=500;
    /// <summary>結婚した夫婦のうち、アプリで出会った割合。2022 年に公表された民間の調査で、全国の値。合わせるのに使うのは、この 3 つだけ。</summary>
    private static readonly (string 名,int 始め,int 終わり,double 割合)[]合わせる値=[("2010〜2014年",2010,2014,0.024),("2015〜2019年",2015,2019,0.066),("2020年",2020,2020,0.179)];

    /// <summary>恋人がなく交際を望む独身の人のうち、使ったことがある人。民間の調査で、全国の値。合わせるのに使う。</summary>
    private static readonly (int 年,double 割合)[]経験の値=[(2017,0.156),(2018,0.181),(2019,0.235),(2020,0.255)];

    /// <summary>2020 年より後の、比べる値。調査の月（11 月）の前の 1 年に結婚した夫婦のうち、アプリで出会った割合。同じ会社の調査で、全国の値。合わせるのには使わない。</summary>
    private static readonly (int 年,double 割合)[]後の値=[(2023,0.25),(2024,0.298),(2025,0.304),(2026,0.363)];

    internal static int 暦の年(int 始めの年,int 月)=>始めの年+(月+9)/12;

    internal static int する(int 始めの年,int くじの数,int 広告,int 口コミ,int 慣れ,int 会う数,bool 書き出す){
        var 時=Stopwatch.StartNew();
        var (住民,率)=振り返り.始めの住民(始めの年);
        アプリの効き 効き=new(広告,口コミ,慣れ,会う数);
        (string 名,筋書き 筋書き)[]世界の組=[("広まる",new(効き:効き,感染症:感染症))];
        var 月数=123;
        if(始めの年!=2010){
            月数=75;
            世界の組=[..世界の組,
                ("2020年のまま",new(効き:効き,感染症:感染症,アプリ:アプリの動き.止める)),
                ("周りの影響なし",new(効き:効き with{ 口コミ=0,慣れ=0 },感染症:感染症)),
                ("感染症なし",new(効き:効き))];
        }
        var 記録=new List<月の記録>[世界の組.Length*くじの数];
        var 使い方=new アプリの周り[くじの数];
        var 段ごと=new int[くじの数][,,,];
        var ためらいごと=new int[記録.Length][,];
        var 悪い=new int[記録.Length];
        Parallel.For(0,記録.Length,new(){ MaxDegreeOfParallelism=4 },番=>{
            using 世界 世界=new(住民,(ulong)(番%くじの数)+1,始めの年,率,true,世界の組[番/くじの数].筋書き);
            for(var 月=0;月<月数;月++){
                if(月==120&&番<くじの数){ (使い方[番],段ごと[番])=周りを数える(世界,(ulong)番+1); }
                世界.進める();
            }
            記録[番]=世界.記録();
            ためらいごと[番]=ためらいごとに数える(世界,(ulong)(番%くじの数)+1);
            悪い[番]=検査.する(世界).Values.Sum();
        });
        Console.WriteLine($"{始めの年}年から、くじ {くじの数} 通り。広告 {広告}、口コミ {口コミ}、慣れ {慣れ}、会う数 {会う数}。つじつまの合わない物 {悪い.Sum()} 件");
        Console.WriteLine("| 世界 | 年 | 交際の始まり | 結婚 | うちアプリ | アプリの割合 | 未婚者（20〜59歳） | 未婚者千人あたりの結婚 | アプリを使う割合 | 使った経験 |");
        Console.WriteLine("|---|---|---|---|---|---|---|---|---|---|");
        for(var 組=0;組<世界の組.Length;組++){
            var 全部=記録.Skip(組*くじの数).Take(くじの数).SelectMany(static 一つ=>一つ).ToArray();
            double 和(int 年,Func<月の記録,int>値)=>全部.Where(月=>暦の年(始めの年,月.月)==年).Sum(月=>(double)値(月))/くじの数;
            for(var 年=始めの年+1;年<=暦の年(始めの年,月数-1);年++){
                var (結婚,アプリ,未婚)=(和(年,static 月=>月.結婚),和(年,static 月=>月.アプリで結婚),和(年,static 月=>月.未婚の人)/12);
                Console.WriteLine($"| {世界の組[組].名} | {年} | {和(年,static 月=>月.交際):N0} | {結婚:N0} | {アプリ:N0} | {アプリ/結婚:P1} | {未婚:N0} | {1000*結婚/未婚:F1} | {和(年,static 月=>月.アプリを使う)/和(年,static 月=>月.相手のない人):P1} | {和(年,static 月=>月.アプリの経験)/和(年,static 月=>月.恋人のない人):P1} |");
            }
        }
        for(var 組=0;組<世界の組.Length;組++){
            Console.WriteLine($"{世界の組[組].名}：終わりの月に、恋人がなく交際を望む20〜49歳のうち、使ったことがある人。ためらいの弱い順の3組: "+string.Join("、",Enumerable.Range(0,3).Select(段=>{
                var 中=ためらいごと.Skip(組*くじの数).Take(くじの数).ToArray();
                return $"{中.Sum(一つ=>(double)一つ[段,1])/中.Sum(一つ=>(double)一つ[段,0]):P1}";
            })));
        }
        if(始めの年==2010){
            var 全部=記録.SelectMany(static 一つ=>一つ).ToArray();
            var 外れの和=0.0;
            foreach(var (名,始め,終わり,割合) in 合わせる値){
                var 中=全部.Where(月=>暦の年(始めの年,月.月) is var 年&&年>=始め&&年<=終わり).ToArray();
                外れの和+=Math.Abs(中.Sum(static 月=>(double)月.アプリで結婚)/中.Sum(static 月=>月.結婚)-割合);
                Console.WriteLine($"{名}に結婚した夫婦のうちアプリ: {中.Sum(static 月=>(double)月.アプリで結婚)/中.Sum(static 月=>月.結婚):P1}（調査 {割合:P1}）");
            }
            foreach(var (年,割合) in 経験の値){
                var 中=全部.Where(月=>暦の年(始めの年,月.月)==年).ToArray();
                外れの和+=Math.Abs(中.Sum(static 月=>(double)月.アプリの経験)/中.Sum(static 月=>(double)月.恋人のない人)-割合);
            }
            Console.WriteLine($"合わせる 7 つの調査の値との、外れの合計: {100*外れの和:F1} ポイント");
            // 確かめ用。合わせるのには使わない。
            var 公的=全部.Where(static 月=>月.月>=93).ToArray();
            Console.WriteLine($"確かめ: 2018年7月〜2020年12月に結婚した夫婦のうちアプリ: {公的.Sum(static 月=>(double)月.アプリで結婚)/公的.Sum(static 月=>月.結婚):P1}（公的な調査、2018年7月〜2021年6月 13.6%）");
            if(書き出す){ 書く(使い方,段ごと); }
        }
        if(始めの年==2020){
            for(var 組=0;組<世界の組.Length;組++){
                var この世界=記録.Skip(組*くじの数).Take(くじの数).ToArray();
                採点する(世界の組[組].名,[..この世界.SelectMany(static 一つ=>一つ)]);
                if(くじの数>1){ 散らばりを書く([..この世界.Select(static 一つ=>測る([..一つ]))]); }
            }
        }
        Console.WriteLine($"{時.Elapsed.TotalSeconds:F0} 秒");
        return Convert.ToInt32(悪い.Sum()>0);
    }

    /// <summary>始めに決めた線（Validation_Lv2 の「段2」）と比べる 4 つの値。</summary>
    private readonly record struct 測った値(double[]アプリ,double アプリの外れ,double 続く外れ,double 件数の外れ,double 続く件数の外れ,double 増え方,double 実際の増え方,double 動き,double 実際の動き){
        internal bool アプリの合格=>this.アプリの外れ<=0.05&&this.アプリの外れ<this.続く外れ;
        internal bool 件数の合格=>this.件数の外れ<=0.1&&this.件数の外れ<this.続く件数の外れ;
        internal bool 増え方の合格=>Math.Abs(this.増え方-this.実際の増え方)<=0.03;
        internal bool 動きの合格=>Math.Sign(this.動き)==Math.Sign(this.実際の動き)&&Math.Abs(this.動き-this.実際の動き)<=0.1;
    }

    private static 測った値 測る(月の記録[]記録){
        var アプリ=後の値.Select(組=>{
            var 中=記録.Where(月=>月.月>12*(組.年-2021)&&月.月<=12*(組.年-2020)).ToArray();
            return 中.Sum(static 月=>(double)月.アプリで結婚)/中.Sum(static 月=>月.結婚);
        }).ToArray();
        var アプリの外れ=アプリ.Zip(後の値,static (値,組)=>Math.Abs(値-組.割合)).Average();
        var 続く外れ=後の値.Average(static 組=>Math.Abs(合わせる値[^1].割合-組.割合));
        var 世界の数=記録.Count(static 月=>月.月==0);
        var 件数=Enumerable.Range(2021,5).ToDictionary(static 年=>年,static 年=>世界.始めの年の数("年ごとの結婚と離婚.csv",年));
        double 結婚(int 年)=>記録.Where(月=>暦の年(2020,月.月)==年).Sum(static 月=>(double)月.結婚)/世界の数;
        var 件数の外れ=件数.Average(組=>Math.Abs(結婚(組.Key)/組.Value-1));
        var 続く件数=世界.始めの年の数("年ごとの結婚と離婚.csv",2020);
        var 続く件数の外れ=件数.Average(組=>Math.Abs(続く件数/組.Value-1));
        var (実際の始め,実際の終わり)=(未婚者(""),未婚者("2025年"));
        double 未婚(int 月の番号)=>記録.Where(月=>月.月==月の番号).Average(static 月=>(double)月.未婚の人);
        var (増え方,実際の増え方)=(未婚(60)/未婚(0)-1,実際の終わり/実際の始め-1);
        // 年の真ん中の未婚者は、2 つの国勢調査をまっすぐ結んで求める［推定］。
        double 実際の未婚(int 年)=>実際の始め+(実際の終わり-実際の始め)*(年-2020.25)/5;
        double 起きやすさ(int 年)=>結婚(年)/(記録.Where(月=>暦の年(2020,月.月)==年).Sum(static 月=>(double)月.未婚の人)/世界の数/12);
        var (動き,実際の動き)=(起きやすさ(2025)/起きやすさ(2021)-1,件数[2025]/実際の未婚(2025)/(件数[2021]/実際の未婚(2021))-1);
        return new(アプリ,アプリの外れ,続く外れ,件数の外れ,続く件数の外れ,増え方,実際の増え方,動き,実際の動き);
    }

    private static void 採点する(string 名,月の記録[]記録){
        var 値=測る(記録);
        Console.WriteLine($"【{名}】");
        Console.WriteLine($"  アプリの割合 {string.Join("、",値.アプリ.Zip(後の値,static (値,組)=>$"{組.年}年 {値:P1}（調査 {組.割合:P1}）"))}。外れの平均 {値.アプリの外れ:P1}、2020年が続く {値.続く外れ:P1} → {判定(値.アプリの合格)}");
        Console.WriteLine($"  結婚の件数の外れの平均 {値.件数の外れ:P1}、2020年が続く {値.続く件数の外れ:P1} → {判定(値.件数の合格)}");
        Console.WriteLine($"  未婚者の5年の増え方 {値.増え方:P1}（実際 {値.実際の増え方:P1}） → {判定(値.増え方の合格)}");
        Console.WriteLine($"  未婚者が結婚する割合の、2021年から2025年の動き {値.動き:P1}（実際 {値.実際の動き:P1}） → {判定(値.動きの合格)}");
    }

    /// <summary>くじ 1 通りごとの値の、平均と、平均の標準誤差と、幅と、1 通りで線を通った数。合否は、全部のくじを合わせた値で決め、この数は使わない。</summary>
    private static void 散らばりを書く(測った値[]並び){
        foreach(var (名,値,合格) in ((string,Func<測った値,double>,Func<測った値,bool>)[])[
            ("アプリの外れ",static 一つ=>一つ.アプリの外れ,static 一つ=>一つ.アプリの合格),
            ("結婚の件数の外れ",static 一つ=>一つ.件数の外れ,static 一つ=>一つ.件数の合格),
            ("未婚者の増え方",static 一つ=>一つ.増え方,static 一つ=>一つ.増え方の合格),
            ("結婚する割合の動き",static 一つ=>一つ.動き,static 一つ=>一つ.動きの合格)]){
            var 数=並び.Select(値).ToArray();
            var 平均=数.Average();
            var 誤差=Math.Sqrt(数.Sum(一つ=>(一つ-平均)*(一つ-平均))/(数.Length-1)/数.Length);
            Console.WriteLine($"  散らばり {名}: 平均 {平均:P2}、標準誤差 {誤差:P2}、{数.Min():P1}〜{数.Max():P1}、1 通りで通る {並び.Count(合格)}/{並び.Length}");
        }
    }

    private static string 判定(bool 合格){
        if(合格){ return "合格"; }
        return "不合格";
    }

    /// <summary>国勢調査の、20〜59 歳の未婚の人。</summary>
    private static double 未婚者(string 年){
        var 行=File.ReadLines(Path.Combine(決まり.統計の根,年,"一宮市","年齢と配偶関係.csv")).Select(static 行=>行.Split(',')).First(static 行=>行[0]=="0_総数"&&行[1]=="1_未婚");
        return 行.Skip(4).Take(8).Sum(static 値=>double.Parse(値,CultureInfo.InvariantCulture));
    }

    /// <summary>始めの日の後に、交際の数と長さが落ち着いているかを、半年ごとに数える。使う割合は止め、感染症はなしで動かす。</summary>
    internal static int 交際を調べる(int 始めの年,int くじの数,int 月数){
        var (住民,率)=振り返り.始めの住民(始めの年);
        var 行=new double[くじの数][][];
        Parallel.For(0,くじの数,new(){ MaxDegreeOfParallelism=4 },番=>{
            using 世界 世界=new(住民,(ulong)番+1,始めの年,率,true,new(アプリ:アプリの動き.止める));
            行[番]=[..Enumerable.Range(0,月数/6).Select(_=>{
                世界.進める(6);
                double[]数=new double[7];
                foreach(var (_,人) in 世界.家族()){
                    foreach(var 一人 in 人){
                        if(一人.身元.性!=0||!世界.World.TryGetComponent(一人.印,out 交際 交際)||!世界.World.TryGetComponent(交際.関係,out 関係 関係)){ continue; }
                        数[0]++;
                        数[1]+=Convert.ToInt32(世界.月-関係.始めた月>=結婚の決まり.結婚を考える月);
                        数[2]+=関係.満足;
                        数[3]+=世界.月-関係.始めた月;
                    }
                }
                数[2]/=数[0];
                数[3]/=数[0];
                foreach(var 月 in 世界.記録().TakeLast(6)){
                    数[4]+=月.交際;
                    数[5]+=月.結婚;
                    数[6]+=月.相手のない人/6.0;
                }
                return 数;
            })];
        });
        Console.WriteLine("| 月 | 交際中の組 | うち12か月から | 満足の平均 | 長さの平均（月） | 半年に始まる | 半年の結婚 | 相手のない人 | 12か月からの組が半年に結婚する割合 |");
        Console.WriteLine("|---|---|---|---|---|---|---|---|---|");
        for(var 段=0;段<行[0].Length;段++){
            var 数=Enumerable.Range(0,7).Select(列=>行.Average(一つ=>一つ[段][列])).ToArray();
            Console.WriteLine($"| {(段+1)*6} | {string.Join(" | ",数.Select(static 値=>$"{値:N0}"))} | {数[5]/数[1]:P1} |");
        }
        return 0;
    }

    /// <summary>ためらいの弱い順の 3 組ごとの、恋人がなく交際を望む人と、そのうち使ったことがある人。</summary>
    private static int[,]ためらいごとに数える(世界 世界,ulong 種){
        var 結果=new int[3,2];
        foreach(var (_,人) in 世界.家族()){
            foreach(var 一人 in 人){
                var 好み=世界.World.好みを読む(一人.印);
                if(一人.身元.年齢(世界.月) is <20 or >=50||一人.暮らし.配偶==(byte)配偶.有配偶||好み.結婚願望<アプリの決まり.交際を望む||世界.World.TryGetComponent(一人.印,out 交際 交際)&&交際.関係!=default){ continue; }
                // 正規分布に近いので、真ん中から散らばりの 0.43 倍ずつで、およそ 3 等分になる。
                var 離れ=(アプリの決まり.ためらい(種,一人.身元.番号)-アプリの決まり.ためらいの中心)/(double)アプリの決まり.ためらいの幅;
                var 段=Convert.ToInt32(離れ>-0.43)+Convert.ToInt32(離れ>0.43);
                結果[段,0]++;
                結果[段,1]+=Convert.ToInt32((好み.使う場&アプリの決まり.経験の印)!=0);
            }
        }
        return 結果;
    }

    private static (アプリの周り 周り,int[,,,]段ごと)周りを数える(世界 世界,ulong 種){
        アプリの周り 結果=new();
        // ［性］［年齢の組］［始めやすさの段］［相手のいない人、使う人、使ったが今は使っていない人］
        var 段ごと=new int[2,アプリの決まり.組の数,アプリの決まり.段の数,3];
        foreach(var (_,人) in 世界.家族()){
            foreach(var 一人 in 人){
                var 年齢=一人.身元.年齢(世界.月);
                if(年齢 is <結婚の決まり.最低 or >結婚の決まり.最高){ continue; }
                結果.足す(一人.身元.性,年齢,一人.暮らし.配偶==(byte)配偶.有配偶,一人.暮らし.配偶==(byte)配偶.未婚,世界.World.TryGetComponent(一人.印,out 交際 交際)&&交際.関係!=default,世界.World.好みを読む(一人.印));
                if(一人.暮らし.配偶==(byte)配偶.有配偶){ continue; }
                var 好み=世界.World.好みを読む(一人.印);
                var (性,組,段)=(一人.身元.性,アプリの決まり.組(年齢),アプリの決まり.段(アプリの決まり.始めやすさ(好み.結婚願望,種,一人.身元.番号)));
                段ごと[性,組,段,0]++;
                if(アプリの決まり.使っている(好み)){
                    段ごと[性,組,段,1]++;
                }else if((好み.使う場&アプリの決まり.経験の印)!=0){
                    段ごと[性,組,段,2]++;
                }
            }
        }
        return (結果,段ごと);
    }

    private static void 書く(アプリの周り[]使い方,int[][,,,]段ごと){
        var 所=Path.Combine(決まり.統計の根,"作った値",アプリの始め.名);
        Directory.CreateDirectory(Path.GetDirectoryName(所)!);
        List<string>行=["性,年齢,使う割合,夫婦のうちアプリで出会った割合"];
        List<string>段の行=["性,年齢,始めやすさの段,使う割合,使っていない人のうち使ったことがある割合"];
        for(var 性=0;性<2;性++){
            for(var 組=0;組<アプリの決まり.組の数;組++){
                double 割合(Func<アプリの周り,int[][]>上,Func<アプリの周り,int>下)=>使い方.Sum(一つ=>(double)上(一つ)[性][組])/Math.Max(1,使い方.Sum(一つ=>(double)下(一つ)));
                var 使う=割合(static 一つ=>一つ.使う,一つ=>一つ.相手なし[性][組]);
                var 夫婦=割合(static 一つ=>一つ.アプリの夫婦,一つ=>一つ.全員[性][組]-一つ.相手なし[性][組]);
                行.Add(string.Create(CultureInfo.InvariantCulture,$"{性},{(組+アプリの決まり.始めの組)*5},{使う:F5},{夫婦:F5}"));
                for(var 段=0;段<アプリの決まり.段の数;段++){
                    double 和(int 番)=>段ごと.Sum(一つ=>(double)一つ[性,組,段,番]);
                    段の行.Add(string.Create(CultureInfo.InvariantCulture,$"{性},{(組+アプリの決まり.始めの組)*5},{段},{和(1)/Math.Max(1,和(0)):F5},{和(2)/Math.Max(1,和(0)-和(1)):F5}"));
                }
            }
        }
        File.WriteAllText(所,string.Join('\n',行)+'\n');
        File.WriteAllText(Path.Combine(決まり.統計の根,"作った値",アプリの始め.段の名),string.Join('\n',段の行)+'\n');
        Console.WriteLine($"書き出した: {所}");
    }
}
