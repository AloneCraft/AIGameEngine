using System.Globalization;

namespace 人工人間.社会;

/// <summary>2020 年から 5 年の 20〜59 歳の未婚者の増減を、1 人ずつ追って、結婚、転出、死亡、転入、年齢の出入りに分ける。国勢調査の 2025 年の値は比べるだけに使う［Validation_Lv2 の「未婚者の内訳」］。</summary>
internal static class 未婚の内訳 {
    private const int 月数=60;
    private const int 欄の数=8;
    private static readonly string[]流れの名=["始めの未婚者","結婚した","転出した","亡くなった","60歳以上になった","20歳になった","転入した","終わりの未婚者"];
    private static readonly string[]性の名=["1_男","2_女"];

    private sealed class 集計 {
        /// <summary>［性］［流れ］。</summary>
        internal readonly double[,]流れ=new double[2,欄の数];
        /// <summary>［性］［20〜24 歳からの 5 歳の組］［全員、未婚、結婚したことがある］。始めは 5 歳若い人、終わりはその組の人。</summary>
        internal readonly double[,,]始め=new double[2,組の数,3],終わり=new double[2,組の数,3];
        internal double 結婚;
        /// <summary>始めに 20〜29 歳の未婚者の行き先。［性］［始め、結婚した、転出した、亡くなった］と、終わりに 25〜34 歳の未婚の転入者。</summary>
        internal readonly double[,]若い=new double[2,5];
        internal int 悪い;
    }

    private const int 組の数=8;

    internal static int する(int くじの数){
        var (住民,率)=振り返り.始めの住民(2020);
        var 結果=new 集計[くじの数];
        Parallel.For(0,くじの数,new(){ MaxDegreeOfParallelism=4 },番=>{ 結果[番]=追う(住民,率,(ulong)番+1); });
        Console.WriteLine($"2020年10月から{月数}か月、くじ {くじの数} 通りの平均。20〜59歳。つじつまの合わない物 {結果.Sum(static 一つ=>一つ.悪い)} 件");
        Console.WriteLine($"5年の結婚の件数 {結果.Average(static 一つ=>一つ.結婚):N0}（実際の2021〜2025年 {Enumerable.Range(2021,5).Sum(static 年=>世界.始めの年の数("年ごとの結婚と離婚.csv",年)):N0}）");
        Console.WriteLine("| 未婚者の出入り | 男 | 女 |");
        Console.WriteLine("|---|---|---|");
        for(var 欄=0;欄<欄の数;欄++){
            Console.WriteLine($"| {流れの名[欄]} | {結果.Average(一つ=>一つ.流れ[0,欄]):N0} | {結果.Average(一つ=>一つ.流れ[1,欄]):N0} |");
        }
        var (前,後)=(国勢調査(""),国勢調査("2025年",true));
        Console.WriteLine("同じ年に生まれた人の、5年の増減（シミュレーション／国勢調査）");
        Console.WriteLine("| 性 | 2025年の年齢 | 全員 | 未婚 | 結婚したことがある | 未婚の始めの数 |");
        Console.WriteLine("|---|---|---|---|---|---|");
        for(var 性=0;性<2;性++){
            var 合計=new double[7];
            for(var 組=0;組<組の数;組++){
                var 数=new double[7];
                for(var 列=0;列<3;列++){
                    数[列*2]=結果.Average(一つ=>一つ.終わり[性,組,列]-一つ.始め[性,組,列]);
                    数[列*2+1]=後[性][組+1][列]-前[性][組][列];
                }
                数[6]=結果.Average(一つ=>一つ.始め[性,組,1]);
                for(var 列=0;列<7;列++){ 合計[列]+=数[列]; }
                書く(性,$"{20+組*5}〜{24+組*5}",数,前[性][組][1]);
            }
            書く(性,"計",合計,前[性].Take(組の数).Sum(static 一つ=>一つ[1]));
        }
        若い人を書く(住民,率,結果);
        return Convert.ToInt32(結果.Sum(static 一つ=>一つ.悪い)>0);
        static void 書く(int 性,string 年齢,double[]数,double 実際の始め)=>Console.WriteLine($"| {性の名[性][2..]} | {年齢} | {数[0]:N0}／{数[1]:N0} | {数[2]:N0}／{数[3]:N0} | {数[4]:N0}／{数[5]:N0} | {数[6]:N0}／{実際の始め:N0} |");
    }

    /// <summary>
    /// 始めに 20〜29 歳の未婚者が、5 年で未婚でなくなる割合。式の見込みは、全国の年齢ごとの初婚率に、一宮市の件数に合う倍率を掛けた物である。
    /// 結婚の水準は直前 5 年の傾きを始めの日まで伸ばした件数に合わせる。始めの年の件数に合わせた場合の見込みも、比べるために出す。
    /// </summary>
    private static void 若い人を書く(人口 住民,動態の率 率,集計[]結果){
        var 始めの年の件数=世界.始めの年の数("年ごとの結婚と離婚.csv",2020);
        var 五年の平均=率.結婚の傾向!.Value.件数;
        var 目標=結婚の決まり.目標(住民,率,五年の平均*住民.人.Length/率.総人口,2020);
        var (前,後)=(国勢調査("_2015"),国勢調査(""));
        var 今=国勢調査("2025年",true);
        foreach(var (名,値) in ((string,動態の率.傾向?)[])[("出生",率.出生の傾向),("結婚",率.結婚の傾向),("離婚",率.離婚の傾向)]){
            Console.WriteLine($"{名}の傾向: 始めの日の1年の件数 {値!.Value.件数:N0}、1人あたりの1年の動き {Math.Exp(値.Value.流れ)-1:P1}");
        }
        Console.WriteLine($"始めに20〜29歳の未婚者が、5年で未婚でなくなる割合。件数は、直前5年の傾きを始めの日まで伸ばした {五年の平均:N0}、2020年 {始めの年の件数:N0}");
        Console.WriteLine("| 何の割合 | 男 | 女 |");
        Console.WriteLine("|---|---|---|");
        double[]式=new double[2],少ない式=new double[2];
        for(var 性=0;性<2;性++){
            var (人数,和)=(0,0.0);
            foreach(ref readonly var 人 in 住民.人.AsSpan()){
                if(人.性!=性||人.配偶!=配偶.未婚||人.年齢 is <20 or >=30){ continue; }
                var 残る=1.0;
                for(var 年=0;年<5;年++){ 残る*=Math.Pow(1-目標[性][人.年齢+年],12); }
                人数++;
                和+=1-Math.Pow(残る,始めの年の件数/五年の平均);
                式[性]+=1-残る;
            }
            式[性]/=人数;
            少ない式[性]=和/人数;
        }
        void 書く(string 名,Func<int,double>値)=>Console.WriteLine($"| {名} | {値(0):P1} | {値(1):P1} |");
        static double 減った(double[][][]始め,double[][][]終わり,int 性)=>1-(終わり[性][2][1]+終わり[性][3][1])/(始め[性][1][1]+始め[性][2][1]);
        double 平均(int 性,int 欄)=>結果.Average(一つ=>一つ.若い[性,欄]/一つ.若い[性,0]);
        書く("実績 2015→2020年（結婚と出入りを合わせた減り）",性=>減った(前,後,性));
        書く("実績 2020→2025年（同じ。比べるだけ）",性=>減った(後,今,性));
        書く("式の見込みの結婚（直前5年の傾きを伸ばした件数）",性=>式[性]);
        書く("式の見込みの結婚（2020年の件数）",性=>少ない式[性]);
        書く("シミュレーションで起きた結婚",性=>平均(性,1));
        書く("シミュレーションの転出",性=>平均(性,2));
        書く("シミュレーションの死亡",性=>平均(性,3));
        書く("シミュレーションの未婚の転入（始めの未婚者に対して）",性=>平均(性,4));
    }

    private static 集計 追う(人口 住民,動態の率 率,ulong 種){
        using 世界 世界=new(住民,種,2020,率,true,new(効き:アプリの効き.合わせた値,感染症:広まり.感染症));
        var 始め=数える(世界);
        for(var 月=0;月<月数;月++){ 世界.進める(); }
        var 終わり=数える(世界);
        var 去った=世界.故人たち().ToDictionary(static 一つ=>一つ.身元.番号,static 一つ=>一つ.転出);
        集計 結果=new(){ 結婚=世界.記録().Sum(static 月=>(double)月.結婚),悪い=検査.する(世界).Values.Sum() };
        foreach(var (番号,(性,年齢,未婚)) in 始め){
            if(年齢 is >=15 and <55){ 足す(結果.始め,性,(年齢-15)/5,未婚); }
            if(年齢 is <20 or >=60||!未婚){ continue; }
            結果.流れ[性,0]++;
            if(年齢<30){
                結果.若い[性,0]++;
                if(終わり.TryGetValue(番号,out var 先)){
                    結果.若い[性,1]+=Convert.ToInt32(!先.未婚);
                }else if(去った[番号]){
                    結果.若い[性,2]++;
                }else{
                    結果.若い[性,3]++;
                }
            }
            if(!終わり.TryGetValue(番号,out var 後)){
                if(去った[番号]){
                    結果.流れ[性,2]++;
                }else{
                    結果.流れ[性,3]++;
                }
            }else if(!後.未婚){
                結果.流れ[性,1]++;
            }else if(後.年齢>=60){
                結果.流れ[性,4]++;
            }
        }
        foreach(var (番号,(性,年齢,未婚)) in 終わり){
            if(年齢 is >=20 and <60){ 足す(結果.終わり,性,(年齢-20)/5,未婚); }
            if(年齢 is <20 or >=60||!未婚){ continue; }
            結果.流れ[性,7]++;
            if(!始め.TryGetValue(番号,out var 前)){
                結果.流れ[性,6]++;
                if(年齢 is >=25 and <35){ 結果.若い[性,4]++; }
            }else if(前.年齢<20){
                結果.流れ[性,5]++;
            }
        }
        return 結果;
        static void 足す(double[,,]表,int 性,int 組,bool 未婚){
            表[性,組,0]++;
            if(未婚){
                表[性,組,1]++;
            }else{
                表[性,組,2]++;
            }
        }
    }

    private static Dictionary<int,(int 性,int 年齢,bool 未婚)>数える(世界 世界){
        Dictionary<int,(int,int,bool)>結果=[];
        foreach(var (_,人) in 世界.家族()){
            foreach(var 一人 in 人){ 結果.Add(一人.身元.番号,(一人.身元.性,一人.身元.年齢(世界.月),一人.暮らし.配偶==(byte)配偶.未婚)); }
        }
        return 結果;
    }

    /// <summary>［性］［15〜19 歳からの 5 歳の組］［全員、未婚、結婚したことがある］。配偶関係の分からない人は 0 人の表。</summary>
    private static double[][][]国勢調査(string 印,bool 後の年=false){
        var 所=Path.Combine(決まり.統計の根,"一宮市",$"年齢と配偶関係{印}.csv");
        if(後の年){ 所=Path.Combine(決まり.統計の根,印,"一宮市","年齢と配偶関係.csv"); }
        var 行=File.ReadLines(所).Select(static 行=>行.Split(',')).ToArray();
        return [..性の名.Select(性=>{
            double[]読む(string 配偶)=>[..行.First(一つ=>一つ[0]==性&&一つ[1].StartsWith(配偶,StringComparison.Ordinal)).Skip(3).Take(組の数+1).Select(static 値=>double.Parse(値,CultureInfo.InvariantCulture))];
            var (全員,未婚)=(読む("0_"),読む("1_"));
            return (double[][])[..全員.Select((値,組)=>(double[])[値,未婚[組],値-未婚[組]])];
        })];
    }
}
