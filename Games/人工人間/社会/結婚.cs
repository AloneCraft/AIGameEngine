using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Simulation;

namespace 人工人間.社会;

/// <summary>出会いの場。アプリと結婚相談所は別々の場とする［決定、2026-12-27］。</summary>
internal enum 場:byte { 学校,職場,紹介,地域,アプリ,相談所 }

/// <summary>
/// 相手への好みと、望み。始めの日に分布から 1 人ずつ決める［仮定］。
/// 所得の向きは、男性は自分より低い相手、女性は自分より高い相手を好む傾向を、男女別の分布の中心のずれとして持つ［要求］。
/// 1 人ずつは分布から引くので、逆の好みの人も、気にしない人もいる。
/// </summary>
public struct 好み {
    /// <summary>相手との年齢差（相手 − 自分、年）の中心。</summary>
    public short 年齢差;
    /// <summary>許せる年齢差の幅（年）。</summary>
    public short 年齢の幅;
    /// <summary>相手の所得が自分より高いことを、どれだけ好むか（1,000 を 1）。負なら低い方を好む。</summary>
    public short 所得の向き;
    public short 学歴の向き;
    /// <summary>結婚したい強さ（0〜1,000）。</summary>
    public short 結婚願望;
    /// <summary>望む子の数（0〜4）の 2 倍に、半端のくじ（0 か 1）を足した値。夫婦の望む子の数は、結婚の決まり.夫婦の望みで求める。</summary>
    public byte 子の希望;
    /// <summary>今使っている出会いの場（ビットの組）。学校、職場、紹介、地域は、暮らしから決まるので持たない。</summary>
    public byte 使う場;
    /// <summary>今の夫か妻と出会った場の番号に 1 を足した値。分からなければ 0。</summary>
    public byte 出会った場;
    /// <summary>アプリを使い始めたか、前の交際が終わった月。会えないまま長くなると、やめやすい。</summary>
    public int 会えない始め;
}

/// <summary>今の交際。1 人が同時に持つ交際は 1 つまで［仮定］。</summary>
public struct 交際 {
    public Entity 関係;
}

/// <summary>2 人の関係を 1 つの実体とする［Marriage のデータ構造］。</summary>
public struct 関係 {
    public Entity 甲;
    public Entity 乙;
    public int 始めた月;
    /// <summary>満足（1,000 を 1）。月ごとに少し動く。</summary>
    public int 満足;
    public byte 場;
}

public readonly record struct 結婚する(Entity 甲,Entity 乙,byte 場):IEvent;

/// <summary>離婚して、この人が家を出る。</summary>
public readonly record struct 別れる(Entity 人):IEvent;

/// <summary>
/// 始めの日に続いている交際の形。下見の世界で、数と長さが落ち着いた後の交際から取る［推奨］。
/// 長く続いている組ほど満足が高いので、長さと満足は組のまま引く。
/// </summary>
internal sealed class 始めの交際 {
    private const int 組の数=結婚の決まり.最高/5+1;
    /// <summary>男の 5 歳ごとの、交際の長さ（月）と満足。</summary>
    private readonly List<(int 長さ,int 満足)>[]組=[..Enumerable.Range(0,組の数).Select(static _=>new List<(int,int)>())];
    /// <summary>相手のいない 18〜59 歳の人のうち、交際中の人の割合。</summary>
    internal double 割合{ get; private set; }

    internal void 足す(int 年齢,int 長さ,int 満足)=>this.組[Math.Min(年齢/5,組の数-1)].Add((長さ,満足));
    internal void 割合を決める(int 相手のない人)=>this.割合=2.0*this.組.Sum(static 一つ=>一つ.Count)/Math.Max(1,相手のない人);

    /// <summary>同じ年ごろの交際から 1 つを引く。同じ年ごろになければ、年の近い組から引く。</summary>
    internal (int 長さ,int 満足)引く(int 年齢,ref 乱数 乱数){
        var 中=Math.Min(年齢/5,組の数-1);
        var 並び=Enumerable.Range(0,組の数).OrderBy(番=>Math.Abs(番-中)).Select(番=>this.組[番]).First(static 一つ=>一つ.Count>0);
        return 並び[乱数.整数(並び.Count)];
    }
}

/// <summary>出会い、交際、結婚、離婚の数字。根拠の資料がない物は［仮定］。</summary>
internal static class 結婚の決まり {
    internal const int 最低=18,最高=59;
    /// <summary>1 か月に、場ごとに会う人の数［Marriage の性能要件：場ごとに数人まで］。</summary>
    internal const int 会う数=3;
    /// <summary>交際から結婚を考え始めるまでの月［仮定］。</summary>
    internal const int 結婚を考える月=12;
    /// <summary>
    /// 交際中の人が別れることを選ぶ見込み（1,000 を 1）。続ける見込みは、満足（始めは 1,000）＋変えたがらなさ（1,000）。
    /// 前の版の 500 では、1 人が 1 か月に約 11% の割合で別れを選び、12 か月続く交際が約 6% しかなく、結婚の起きやすさが年齢の目標に届かなかった。
    /// −500 では、1 人あたり約 3%、2 人の交際で約 6% になる［仮定。出生動向基本調査で、結婚した夫婦の交際の期間はおよそ 4 年。別れた交際の長さの資料はまだない］。
    /// </summary>
    internal const int 別れる見込み=-決め方.一/2;
    /// <summary>年齢差 1 年あたりの見込みの減り（1,000 を 1）［仮定］。</summary>
    internal const int 年齢差の重さ=250;
    /// <summary>
    /// 夫婦が、1 か月のうちに関係を考え直す割合（10 億分の 1）。［夫婦の若い方の年齢 ÷ 5］［20 歳未満の子がいれば 1］。
    /// 考え直した夫婦のうち、どちらかが別れることを選ぶ割合は決まっているので、始めの日の、一緒に住む夫婦の 1 年の離婚が、
    /// 合計は、始めの年より前の 5 年の傾きを始めの日まで伸ばした一宮市の件数に、年齢の形と、子のいない夫婦の割合は、始めの日より前の年の全国の件数に合うように決める［推奨］。
    /// 起きやすさは「年齢の値 × 子の有無の値」とする［仮定］。最後の組（80 歳から）の割合は、それより上の年齢にも使う。
    /// </summary>
    internal static int[][]考え直す割合(人口 人口,double 件数,double[]年齢の件数,double[]子の件数){
        var 夫婦=始めの夫婦(人口,年齢の件数.Length);
        var 選ぶ=決め方.選ぶ割合([暮らしの決まり.変えたがらなさ,0],[true,true],1);
        // 夫婦が 1 組もいない年齢の件数は、残りの年齢で受け持つ。
        var 全部=Enumerable.Range(0,夫婦.Length).Where(組=>夫婦[組].Sum()>0).Sum(組=>年齢の件数[組]);
        double[]離婚=[..夫婦.Select((数,組)=>Convert.ToInt32(数.Sum()>0)*件数*年齢の件数[組]/Math.Max(1,全部))];
        var 目標=件数*子の件数[1]/子の件数.Sum();
        // 子の有無の値（子のいない夫婦を 1 とする）を大きくするほど、子のいる夫婦の離婚が増えるので、はさんで求める。
        var (低,高)=(0.01,100.0);
        for(var 回=0;回<60;回++){
            var 中=Math.Sqrt(低*高);
            if(離婚.Zip(夫婦,(一つ,数)=>一つ*数[1]*中/Math.Max(1e-9,数[0]+数[1]*中)).Sum()<目標){
                低=中;
            }else{
                高=中;
            }
        }
        return [..離婚.Zip(夫婦,(一つ,数)=>{
            var 値=一つ/Math.Max(1e-9,数[0]+数[1]*低)/12/(1-(1-選ぶ)*(1-選ぶ));
            return (int[])[目盛へ(値),目盛へ(値*低)];
        })];
        static int 目盛へ(double 値)=>(int)Math.Round(1_000_000_000*Math.Min(1,値));
    }

    /// <summary>始めの日の、一緒に住む夫婦の数。［若い方の年齢の組］［20 歳未満の子がいれば 1］。</summary>
    internal static int[][]始めの夫婦(人口 人口,int 組の数){
        int[][]夫婦=[..Enumerable.Range(0,組の数).Select(static _=>new int[2])];
        foreach(ref readonly var 人 in 人口.人.AsSpan()){
            if(人.性!=1||人.相手<0){ continue; }
            var 子=0;
            foreach(ref readonly var 一人 in 人口.家族(人.世帯)){ 子|=Convert.ToInt32(未成年の子(人.役,一人.役,一人.年齢)); }
            夫婦[年齢の組(人.年齢,人口.人[人.相手].年齢,組の数)][子]++;
        }
        return 夫婦;
    }

    /// <summary>夫婦の若い方の年齢の、5 歳ごとの組。</summary>
    internal static int 年齢の組(int 甲,int 乙,int 組の数)=>Math.Min(Math.Min(甲,乙)/5,組の数-1);

    /// <summary>同じ家の人が、この夫婦の 20 歳未満の子か。孫と暮らす親の夫婦には、子がいると数えない。</summary>
    internal static bool 未成年の子(役 夫婦の役,役 一人の役,int 一人の年齢)=>夫婦の役 is 役.夫 or 役.妻&&一人の役==役.子&&一人の年齢<20;

    /// <summary>結婚の目標を持つ、年齢の数（0〜59 歳を 1 歳ごと）。</summary>
    internal const int 年齢の数=最高+1;
    /// <summary>
    /// 結婚へ進むかの定数を持つ節の数。節は 5 歳ごとの組の真ん中（2、7、12、…、57 歳）に置き、間の年齢は、となりの 2 つの節をまっすぐ結んだ値を使う。
    /// 1 歳ごとに定数を持つと、男女の両方が合わせ合う中で、年齢の向きにぎざぎざに揺れたため［推奨］。
    /// </summary>
    internal const int 節の数=年齢の数/5;

    /// <summary>下見の前の、結婚へ進むかの定数。どの節も −500 から始め、下見の中で合わせる［仮定］。</summary>
    internal static int[][]始めの定数(){
        var 定数=new int[種類の数][];
        for(var 種=0;種<種類の数;種++){
            定数[種]=new int[節の数];
            Array.Fill(定数[種],-決め方.一/2);
        }
        return 定数;
    }

    /// <summary>
    /// 始めの日からの月に、結婚へ進むかの定数へ足す大きさ。結婚は 2 人が選ぶので、起きやすさの動きの半分を、それぞれの定数に入れる［推奨］。
    /// 流れは、死亡の改善と同じ 20 年で止まる［仮定］。
    /// </summary>
    internal static int 流れの定数(double 流れ,int 月)=>(int)Math.Round(決め方.倍になる差*流れ*Math.Min(月/12.0,動態の率.改善が続く年)/Math.Log(2)/2);

    /// <summary>年齢が、となりの 2 つの節のどちらに、どれだけ近いか。下の節と、上の節の重さ（0〜1）。</summary>
    internal static (int 下,double 上の重さ)節(int 齢){
        var 位置=(齢-2)/5.0;
        var 下=Math.Clamp((int)Math.Floor(位置),0,節の数-2);
        return (下,Math.Clamp(位置-下,0,1));
    }

    /// <summary>節の定数から、1 歳ごとの定数を作る。</summary>
    internal static int 年齢の定数(int[]定数,int 齢){
        var (下,上の重さ)=節(齢);
        return (int)Math.Round(定数[下]*(1-上の重さ)+定数[下+1]*上の重さ);
    }

    /// <summary>
    /// 結婚の定数と目標を分ける種類。0 と 1 は未婚の男と女（初婚）、2 と 3 は死別か離別した男と女（再婚）。
    /// 再婚は年齢による下がり方が初婚とまったく違い、同じ定数では、全国で夫の約 2 割を占める再婚がほとんど起きなかった［実測］。
    /// </summary>
    internal const int 種類の数=4;
    internal static int 種類(byte 性,byte 配偶){
        if(配偶==(byte)人工人間.配偶.未婚){ return 性; }
        return 性+2;
    }

    /// <summary>
    /// ［種類］［年齢］。相手のいない人が、1 か月に結婚する割合の目標［推奨］。年齢による形は、始めの日より前に分かっていた全国の 1 歳ごとの初婚率と
    /// 再婚率から取る。水準は、始めの日の住民に掛けた 1 年の結婚の数が、始めの年より前の 5 年の傾きを始めの日まで伸ばした一宮市の件数に合うように、男女それぞれに 1 つの倍率で決める。
    /// 国勢調査どうしの未婚の割合の差から求める方法は、結婚している人が市に入り独身の人が出ていく分まで結婚に数えるので、やめた。
    /// </summary>
    internal static double[][]目標(人口 人口,動態の率 率,double 件数,int 始めの年){
        var 目標=new double[種類の数][];
        for(var 種=0;種<種類の数;種++){
            目標[種]=new double[年齢の数];
            Array.Fill(目標[種],最も小さい目標);
        }
        var 和=new double[2];
        foreach(ref readonly var 人 in 人口.人.AsSpan()){
            if(人.配偶!=配偶.有配偶&&人.年齢 is >=最低 and <=最高){ 和[人.性]+=率.始めの結婚(種類(人.性,(byte)人.配偶),人.年齢,始めの年); }
        }
        for(var 種=0;種<種類の数;種++){
            var 性=種%2;
            var 倍=1.0;
            if(和[性]>0&&件数>0){ 倍=件数*率.結婚の年齢の中[性]/和[性]; }
            for(var 齢=最低;齢<年齢の数;齢++){ 目標[種][齢]=Math.Max(最も小さい目標,率.始めの結婚(種,齢,始めの年)*倍/12); }
        }
        return 目標;
    }

    /// <summary>目標の割合の下限。0 にすると定数が下がり続けるので、小さな値で止める［仮定］。</summary>
    internal const double 最も小さい目標=0.0002;
    /// <summary>
    /// 1 回目の下見だけで使う。始めの月に始まった交際は、始めの日より前から続いていた物とみなす。続いている交際の長さは、毎月この割合（10 億分の 1）で
    /// 続くとした時の分布（幾何分布）からくじで決め、始めた月をその分前へずらす［仮定。別れる見込みから計算すると、2 人の交際が 1 か月に
    /// 終わる割合はおよそ 6%。前の版の 84% は、別れる見込みが 500 だった時の値］。
    /// </summary>
    internal const int 前からの交際が続く=940_000_000;
    /// <summary>
    /// 夫婦が望む子の数。2 人の望む数の平均。半端が出たら、2 人の半端のくじが違う時は上げ、同じ時は下げる（五分五分）［仮定。出生動向基本調査で、夫婦の予定の子の数はおよそ 2.0 人］。
    /// 偶数への丸めは、ほとんどの夫婦を 2 人に寄せ、3 人目の出生が全国の 4 分の 1 ほどになったため、使わない。
    /// </summary>
    internal static int 夫婦の望み(int 甲,int 乙)=>(甲/2+乙/2+((甲^乙)&1))/2;

    /// <summary>1 回目の下見の始めの月に、出会いをくり返す回数［仮定］。</summary>
    internal const int 始めに巡る数=12;
    /// <summary>始めの日の交際の数が、下見で落ち着いた割合に届くまで、出会いをくり返す回数の上限。</summary>
    internal const int 始めに巡る上限=60;

    /// <summary>場が使えるようになった年。アプリと相談所は筋書きとして渡す［筋書き、Marriage の制約：使えるようになる前には置かない］。</summary>
    internal static int 使える年(場 場){
        return 場 switch{
            場.アプリ=>2012,
            _=>1900,
        };
    }

    /// <summary>始めの日の好み。乱数から引く。</summary>
    internal static 好み 作る(byte 性,ref 乱数 乱数){
        int 正規(ref 乱数 乱数,int 中心,int 幅){
            var 和=0;
            for(var 回=0;回<4;回++){ 和+=乱数.整数(1001); }
            return 中心+(和-2000)*幅/577;
        }
        好み 好み=new(){ 年齢の幅=(short)(3+乱数.整数(6)),結婚願望=(short)Math.Clamp(正規(ref 乱数,700,250),0,1000),子の希望=(byte)(Math.Clamp((正規(ref 乱数,2000,1000)+500)/1000,0,4)*2) };
        // 男性は年下、女性は年上を少し好む［仮定］。所得は、男性は低い相手、女性は高い相手の側に中心をずらす［要求］。
        if(性==0){
            好み.年齢差=(short)(-2+乱数.整数(3));
            好み.所得の向き=(short)正規(ref 乱数,-200,300);
        }else{
            好み.年齢差=(short)(1+乱数.整数(3));
            好み.所得の向き=(short)正規(ref 乱数,400,300);
        }
        好み.学歴の向き=(short)正規(ref 乱数,100,200);
        好み.子の希望+=(byte)乱数.整数(2);
        return 好み;
    }
}

/// <summary>
/// 出会い、交際、結婚、離婚を決める。場ごとに、会える人の池を毎月作り、池の中で数人と会う。
/// 2 人とも相手を良いと思えば交際が始まり、交際が続けば、2 人とも望んだ時に結婚する。別れるのは 1 人でできる［Marriage の状態遷移］。
/// </summary>
[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(暮らしを決める))]
internal struct 出会いと交際:ISystem {
    private readonly record struct 見える人(Entity 印,int 番号,byte 性,int 年齢,int 収入,int 学歴,int 見た目,好み 好み,int 町,byte 産業,byte 学校);

    private ulong 種;
    private int 始めの年;
    private Dictionary<long,List<見える人>>? 池;
    private HashSet<Entity>? 今月;

    private bool 選ぶ;
    /// <summary>先に数えた、今月の周りの人の使い方。</summary>
    private アプリの周り? 周り;
    /// <summary>使う人の割合を保つ時の目標。広まる時は使わない。</summary>
    private アプリの始め? 保つ;
    private アプリの効き? 効き;
    private int 人口;
    private int[][]? 考え直す;
    private double 離婚の傾き;
    /// <summary>［種類］［年齢］今月の、結婚へ進むかの定数。節の定数から作る。</summary>
    private int[][]? 定数;
    /// <summary>下見の世界で使う。［種類］［年齢］先月の、相手のいない人の数と、結婚の見込みの和。</summary>
    private double[][]? 相手のない数;
    private double[][]? 結婚の見込み;
    /// <summary>下見の世界で使う。［種類］［節］前に定数を動かした後の、相手のいない人の延べの数と、目標の和と、見込みの和。</summary>
    private (double 数,double 目標,double 見込み)[][]? 節の積み;
    /// <summary>結婚の定数を 1 回動かすのに要る、相手のいない人の延べの数［仮定］。</summary>
    private const double 合わせる延べ人数=100;

    public void Update(in 市 市){
        this.種=市.種;
        this.始めの年=市.始めの年;
        var 版=決まり.版(市.版);
        this.選ぶ=版.選ぶ;
        this.考え直す=版.考え直す;
        this.離婚の傾き=0;
        if(!版.合わせる){ this.離婚の傾き=版.離婚の傾き; }
        this.人口=市.人口;
        this.効き=版.筋書き.アプリの効き;
        // 下見では、始めの日の使い方のままで、結婚の定数を合わせる。
        this.保つ=null;
        if(版.合わせる||版.筋書き.アプリ==アプリの動き.止める){ this.保つ=版.アプリの始め; }
        this.周り??=new();
        this.周り.消す();
        this.相手のない数??=表を作る<double>();
        this.結婚の見込み??=表を作る<double>();
        this.節の積み??=[..Enumerable.Range(0,結婚の決まり.種類の数).Select(static _=>new (double,double,double)[結婚の決まり.節の数])];
        if(版.結婚を合わせる){
            // 先月の見込みを目標と比べて、節の定数を動かす。年齢ごとの人数、目標、見込みを、その年齢の節の重さで節に配って比べる。
            // 2 倍違えば「倍になる差」の 3 割だけ動かす。2 人の両方の定数が動くので、揺れを抑える［仮定］。
            for(var 種=0;種<結婚の決まり.種類の数;種++){
                for(var 齢=結婚の決まり.最低;齢<結婚の決まり.年齢の数;齢++){
                    var (下,上の重さ)=結婚の決まり.節(齢);
                    foreach(var (節,重さ) in ((int,double)[])[(下,1-上の重さ),(下+1,上の重さ)]){
                        ref var 積み=ref this.節の積み[種][節];
                        積み.数+=重さ*this.相手のない数[種][齢];
                        積み.目標+=重さ*版.結婚の目標[種][齢]*this.相手のない数[種][齢];
                        積み.見込み+=重さ*this.結婚の見込み[種][齢];
                    }
                }
                // 人の少ない町では、1 か月分では見込みが揺れるので、延べの人数がたまるまで月をまたいで数える。
                for(var 節=0;節<結婚の決まり.節の数;節++){
                    var 積み=this.節の積み[種][節];
                    if(積み.数<合わせる延べ人数){ continue; }
                    this.節の積み[種][節]=default;
                    var 比=4.0;
                    if(積み.見込み>0){ 比=Math.Clamp(積み.目標/積み.見込み,0.25,4); }
                    版.結婚の定数[種][節]+=(int)Math.Round(0.3*決め方.倍になる差*Math.Log2(比));
                }
            }
        }
        this.定数??=表を作る<int>();
        for(var 種=0;種<結婚の決まり.種類の数;種++){
            for(var 齢=0;齢<結婚の決まり.年齢の数;齢++){this.定数[種][齢]=結婚の決まり.年齢の定数(版.結婚の定数[種],齢); }
        }
        foreach(var 一つ in this.相手のない数){ Array.Clear(一つ); }
        foreach(var 一つ in this.結婚の見込み){ Array.Clear(一つ); }
        this.池??=[];
        foreach(var 一つ in this.池.Values){ 一つ.Clear(); }
        this.今月??=[];
        this.今月.Clear();
    }

    private static 値[][]表を作る<値>()=>[..Enumerable.Range(0,結婚の決まり.種類の数).Select(static _=>new 値[結婚の決まり.年齢の数])];

    /// <summary>周りの人のアプリの使い方を、全員分、先に数える。</summary>
    public void Update(in 身元 身元,in 暮らし 暮らし,in 好み 好み,in 交際 交際,in State State){
        var 年齢=身元.年齢((int)State.FixedTick);
        if(!this.選ぶ||年齢<結婚の決まり.最低||年齢>結婚の決まり.最高){ return; }
        this.周り!.足す(身元.性,年齢,暮らし.配偶==(byte)配偶.有配偶,暮らし.配偶==(byte)配偶.未婚,交際.関係!=default,好み);
    }

    /// <summary>アプリを使い始めるか、続けるか、やめるかを、本人が決める。</summary>
    private readonly void アプリを決める(in 身元 身元,int 年齢,int 月,int 年,ref 好み 好み,ref 乱数 乱数){
        var 周り=this.周り!;
        var 組=アプリの決まり.組(年齢);
        var 使う=アプリの決まり.使っている(好み);
        var 替える=false;
        if(this.保つ is not null){
            替える=!使う&&乱数.整数(1_000_000_000)<アプリの決まり.保つ割合(this.保つ.使う[身元.性][組],周り.使う[身元.性][組],周り.相手なし[身元.性][組]);
        }else if(年>=結婚の決まり.使える年(場.アプリ)){
            var 候補=周り.候補(身元.性,組,this.人口);
            if(使う){
                替える=アプリの決まり.やめる(月-好み.会えない始め,候補,ref 乱数);
            }else if(乱数.整数(1_000_000_000)<アプリの決まり.知る(周り.見聞き(組),this.効き!)){
                替える=アプリの決まり.始める(好み.結婚願望,アプリの決まり.ためらい(this.種,身元.番号),周り.結婚した人(組),候補,(好み.使う場&アプリの決まり.経験の印)!=0,this.効き!,this.種,身元.番号);
            }
        }
        if(!替える){ return; }
        好み.使う場=(byte)(好み.使う場^1<<(int)場.アプリ|アプリの決まり.経験の印);
        好み.会えない始め=月;
    }

    /// <summary>相手のいない人を、使える場の池に入れる。アプリを使うかは、本人が決める。</summary>
    public void Update(Entity 人,in 身元 身元,in 暮らし 暮らし,in 仕事 仕事,in 学び 学び,in 遺伝 遺伝,ref 好み 好み,in 交際 交際,in State State){
        var 月=(int)State.FixedTick;
        var 年齢=身元.年齢(月);
        if(!this.選ぶ||年齢<結婚の決まり.最低||年齢>結婚の決まり.最高||暮らし.配偶==(byte)配偶.有配偶){ return; }
        this.相手のない数![結婚の決まり.種類(身元.性,暮らし.配偶)][年齢]++;
        if(交際.関係!=default){ return; }
        var 年=this.始めの年+(月+9)/12;
        var 乱数=決まり.くじ(this.種,用途.場を使う,身元.番号,月);
        this.アプリを決める(身元,年齢,月,年,ref 好み,ref 乱数);
        if((好み.使う場&1<<(int)場.相談所)==0&&年齢>=28&&好み.結婚願望>800&&乱数.整数(1_000_000_000)<1_000_000){ 好み.使う場|=(byte)(1<<(int)場.相談所); }
        var 収入=仕事.月の収入;
        見える人 自分=new(人,身元.番号,身元.性,年齢,収入,お金の決まり.学歴の段((学歴)学び.学歴),遺伝.体の特徴/(遺伝.単位/1000),好み,State.World.家を読む(暮らし.家).町,仕事.産業,学び.学校);
        if(仕事.状態==(byte)仕事の状態.学校&&学び.学校>=(byte)社会.学校.短大){ this.入れる(場.学校,学び.学校,自分); }
        if(仕事.状態==(byte)仕事の状態.働く){ this.入れる(場.職場,仕事.産業,自分); }
        this.入れる(場.紹介,年齢/5,自分);
        this.入れる(場.地域,自分.町,自分);
        if(アプリの決まり.使っている(好み)){ this.入れる(場.アプリ,0,自分); }
        if((好み.使う場&1<<(int)場.相談所)!=0){ this.入れる(場.相談所,0,自分); }
    }

    private void 入れる(場 場,int 中,見える人 人){
        var 鍵=(long)場<<32|(uint)中;
        if(!this.池!.TryGetValue(鍵,out var 並び)){
            並び=[];
            this.池[鍵]=並び;
        }
        並び.Add(人);
    }

    /// <summary>
    /// 池ごとに、1 人ずつが数人と会う。互いに良いと思えば、交際を始める。
    /// 始めの月だけは、交際中の人の割合が、下見の世界で落ち着いた割合に届くまで、出会いをくり返す。1 回目の下見では 1 年分（12 回）くり返す［仮定］。
    /// </summary>
    public void Update(in 市 市,ref State State){
        var 月=(int)State.FixedTick;
        var 版=決まり.版(市.版);
        // 下見では、流れを止めて定数を合わせる。
        for(var 種=0;種<結婚の決まり.種類の数&&!版.合わせる;種++){
            for(var 齢=結婚の決まり.最低;齢<結婚の決まり.年齢の数;齢++){ this.定数![種][齢]+=結婚の決まり.流れの定数(版.率.結婚の流れ[種][齢]+版.結婚の傾き,月); }
        }
        var 巡る数=1;
        var 目標=int.MaxValue;
        if(月==0){
            巡る数=結婚の決まり.始めに巡る数;
            if(版.始めの交際 is not null){
                巡る数=結婚の決まり.始めに巡る上限;
                目標=(int)(版.始めの交際.割合*this.周り!.相手なし.Sum(static 一つ=>一つ.Sum()));
            }
        }
        foreach(var (鍵,並び) in this.池!.OrderBy(static 一つ=>一つ.Key)){
            if(並び.Count<2){ continue; }
            並び.Sort(static (甲,乙)=>甲.番号.CompareTo(乙.番号));
        }
        for(var 巡=0;巡<巡る数&&this.今月!.Count<目標;巡++){
            this.会う(市,月,巡,版.筋書き.会えない割合(市.始めの年,月-巡),版.始めの交際,目標,ref State);
        }
        var 記録=State.World.月の記録を読む(市.最後の記録);
        記録.相手のない人=this.周り!.相手なし.Sum(static 一つ=>一つ.Sum());
        記録.アプリを使う=this.周り.使う.Sum(static 一つ=>一つ.Sum());
        記録.未婚の人=this.周り.未婚;
        (記録.恋人のない人,記録.アプリの経験)=(this.周り.恋人なし,this.周り.経験);
        State.World.書く(市.最後の記録,記録);
    }

    private readonly void 会う(in 市 市,int 月,int 巡,int 会えない割合,始めの交際? 始め,int 目標,ref State State){
        foreach(var (鍵,並び) in this.池!.OrderBy(static 一つ=>一つ.Key)){
            if(並び.Count<2){ continue; }
            var 場=(場)(鍵>>32);
            foreach(var 甲 in 並び){
                if(this.今月!.Count>=目標){ return; }
                if(this.今月.Contains(甲.印)){ continue; }
                // 始めの月の 2 回目より後は、前の月の番号のくじを使う（ほかの月のくじと重ならない）。
                var 乱数=決まり.くじ(this.種,用途.出会い+(ulong)場,甲.番号,月-巡);
                var 会えない=new 乱数();
                if(会えない割合>0&&場<場.アプリ){ 会えない=決まり.くじ(this.種,用途.感染症+((ulong)場<<8),甲.番号,月-巡); }
                var 会う数=結婚の決まり.会う数;
                if(場==場.アプリ){ 会う数=this.効き!.会う数; }
                for(var 回=0;回<会う数;回++){
                    if(会えない割合>0&&場<場.アプリ&&会えない.整数(1000)<会えない割合){ continue; }
                    var 乙=並び[乱数.整数(並び.Count)];
                    // アプリでは、自分の許せる年齢の異性だけに絞って探す［仮定］。
                    for(var 見た=1;場==場.アプリ&&見た<アプリの決まり.見る数&&!年齢が合う(甲,乙);見た++){ 乙=並び[乱数.整数(並び.Count)]; }
                    if(乙.性==甲.性||this.今月.Contains(乙.印)||乙.印==甲.印){ continue; }
                    if(!良いと思う(甲,乙,場,ref 乱数)||!良いと思う(乙,甲,場,ref 乱数)){ continue; }
                    var 始めた月=月;
                    var 満足=決め方.一;
                    if(月==0&&始め is not null){
                        var 男=甲;
                        if(甲.性!=0){ 男=乙; }
                        (var 長さ,満足)=始め.引く(男.年齢,ref 乱数);
                        始めた月-=長さ;
                    }else if(月==0){
                        while(始めた月>-120&&乱数.整数(1_000_000_000)<結婚の決まり.前からの交際が続く){ 始めた月--; }
                    }
                    var 関係=State.World.CreateDeferred(new 関係{ 甲=甲.印,乙=乙.印,始めた月=始めた月,満足=満足,場=(byte)場 });
                    State.World.書く(甲.印,new 交際{ 関係=関係 });
                    State.World.書く(乙.印,new 交際{ 関係=関係 });
                    this.今月.Add(甲.印);
                    this.今月.Add(乙.印);
                    var 記録=State.World.月の記録を読む(市.最後の記録);
                    記録.交際++;
                    if(場==場.アプリ){ 記録.アプリで交際++; }
                    State.World.書く(市.最後の記録,記録);
                    break;
                }
            }
        }
    }

    private static bool 年齢が合う(in 見える人 自分,in 見える人 相手)=>自分.性!=相手.性&&Math.Abs(相手.年齢-自分.年齢-自分.好み.年齢差)<=自分.好み.年齢の幅*2;

    /// <summary>
    /// 見える値で相手を評価する。アプリは自己申告なので所得がぶれ、相談所は証明があるのでぶれない［仮定］。
    /// 年齢差、所得、学歴、見た目、そしてくじ（見えない相性）を足し、許せる幅に入れば良いと思う。
    /// </summary>
    private static bool 良いと思う(in 見える人 自分,in 見える人 相手,場 場,ref 乱数 乱数){
        var 差=相手.年齢-自分.年齢-自分.好み.年齢差;
        if(Math.Abs(差)>自分.好み.年齢の幅*2){ return false; }
        var 見込み=-Math.Abs(差)*結婚の決まり.年齢差の重さ;
        var 相手の収入=相手.収入;
        if(場==場.アプリ){ 相手の収入=相手の収入*(800+乱数.整数(500))/1000; }
        var 比=Math.Log((相手の収入+50_000.0)/(自分.収入+50_000.0));
        見込み+=(int)(自分.好み.所得の向き*比);
        見込み+=自分.好み.学歴の向き*(相手.学歴-自分.学歴);
        見込み+=相手.見た目/4;
        見込み+=乱数.整数(2*決め方.一)-決め方.一;
        return 見込み>=0;
    }

    /// <summary>交際中の 2 人が、それぞれ続けるか、結婚へ進むか、別れるかを決める。</summary>
    public void Update(Entity 印,ref 関係 関係,in EventWriter<結婚する> 結婚,ref State State){
        var 月=(int)State.FixedTick;
        if(!State.World.TryGetComponent(関係.甲,out 身元 甲)||!State.World.TryGetComponent(関係.乙,out 身元 乙)){
            // 片方が亡くなったか、市の外へ出た。
            this.終わる(印,関係,ref State);
            return;
        }
        var 乱数=決まり.くじ(this.種,用途.交際,甲.番号,月);
        // 満足は、毎月くじで少し動く。下がれば別れやすい［仮定］。
        関係.満足+=乱数.整数(201)-100;
        var 経った=月-関係.始めた月;
        Span<int>見込み=stackalloc int[3];
        Span<bool>できる=stackalloc bool[3];
        var 進む=true;
        var 別れる=false;
        var 割合=1.0;
        Span<int>組=stackalloc int[2];
        var 何人目=0;
        foreach(var (人,身元) in ((Entity,身元)[])[(関係.甲,甲),(関係.乙,乙)]){
            var 好み=State.World.好みを読む(人);
            var 家族=State.World.価値観を読む(人).家族;
            // 続ける、結婚へ進む、別れる。
            見込み[0]=関係.満足+暮らしの決まり.変えたがらなさ;
            var 年齢=Math.Min(身元.年齢(月),結婚の決まり.年齢の数-1);
            var 種=結婚の決まり.種類(身元.性,State.World.暮らしを読む(人).配偶);
            見込み[1]=関係.満足+好み.結婚願望-決め方.一/2+this.定数![種][年齢]+家族/3;
            見込み[2]=結婚の決まり.別れる見込み;
            できる[0]=true;
            できる[1]=経った>=結婚の決まり.結婚を考える月&&身元.年齢(月)>=結婚の決まり.最低;
            できる[2]=true;
            割合*=決め方.選ぶ割合(見込み,できる,1);
            組[何人目++]=種*結婚の決まり.年齢の数+年齢;
            var 選んだ=決め方.選ぶ(見込み,できる,ref 乱数,out _);
            進む&=選んだ==1;
            別れる|=選んだ==2;
        }
        foreach(var 一つ in 組){ this.結婚の見込み![一つ/結婚の決まり.年齢の数][一つ%結婚の決まり.年齢の数]+=割合; }
        if(別れる){
            this.終わる(印,関係,ref State);
            return;
        }
        if(進む){
            結婚.Send(new(関係.甲,関係.乙,関係.場));
            this.終わる(印,関係,ref State);
        }
    }

    private readonly void 終わる(Entity 印,in 関係 関係,ref State State){
        foreach(var 人 in (ReadOnlySpan<Entity>)[関係.甲,関係.乙]){
            if(!State.World.TryGetComponent(人,out 交際 _)){ continue; }
            State.World.書く(人,new 交際());
            State.World.書く(人,State.World.好みを読む(人) with{ 会えない始め=(int)State.FixedTick });
        }
        State.World.DestroyDeferred(印,ref State);
    }

    /// <summary>結婚している人が、ときどき関係を考え直し、2 人のどちらかが別れることを選べば離婚する。</summary>
    public void Update(Entity 人,in 身元 身元,in 暮らし 暮らし,in EventWriter<別れる> 離婚,in State State){
        if(!this.選ぶ||暮らし.相手==default){ return; }
        var 相手=State.World.身元を読む(暮らし.相手);
        // 夫婦のうち番号の小さい人の所で、2 人分を考える。
        if(身元.番号>相手.番号){ return; }
        var 月=(int)State.FixedTick;
        var 乱数=決まり.くじ(this.種,用途.離婚,身元.番号,月);
        var 割合=this.考え直す![結婚の決まり.年齢の組(身元.年齢(月),相手.年齢(月),this.考え直す.Length)];
        var 目=乱数.整数(1_000_000_000);
        var 伸び=動態の率.出生の伸び(this.離婚の傾き,月);
        if(目>=Math.Max(割合[0],割合[1])*伸び){ return; }
        // 子がいるかは、家の人をたどらないと分からないので、くじに当たりそうな夫婦だけを調べる。
        var 子=0;
        for(var 印=State.World.家を読む(暮らし.家).先頭の人;印!=default;){
            var 一人=State.World.暮らしを読む(印);
            子|=Convert.ToInt32(結婚の決まり.未成年の子((役)暮らし.役,(役)一人.役,State.World.身元を読む(印).年齢(月)));
            印=一人.次の人;
        }
        if(目>=割合[子]*伸び){ return; }
        Span<int>見込み=[暮らしの決まり.変えたがらなさ,0];
        Span<bool>できる=[true,true];
        if(決め方.選ぶ(見込み,できる,ref 乱数,out _)==1){
            離婚.Send(new(人));
        }else if(決め方.選ぶ(見込み,できる,ref 乱数,out _)==1){
            離婚.Send(new(暮らし.相手));
        }
    }
}
