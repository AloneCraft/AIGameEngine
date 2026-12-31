using System.Globalization;

namespace 人工人間;

/// <summary>
/// 年齢ごとに、亡くなる率と産む率。比べる基準の版に使う。どれも 2020 年より前の統計から作る。
/// </summary>
internal sealed class 動態の率 {
    internal const int 死亡の最高=125,産む最低=15,産む最高=49,産む幅=産む最高-産む最低+1;
    /// <summary>出産の後、次に産めるまでの月。</summary>
    internal const int 産む間=12;
    /// <summary>1 人の人が 1 年に産む率の上限。10 代の有配偶の女性は少なく、割り算の値が大きくなりすぎるため。</summary>
    private const double 有配偶の上限=0.6;
    /// <summary>有配偶でない母から生まれる割合。母の年齢 5 歳ごとに、おおよその値を置いた［仮定］。</summary>
    private static readonly double[]有配偶でない割合=[0.25,0.06,0.02,0.013,0.02,0.03,0.03];

    /// <summary>［性］［年齢］。生命表の年の、1 か月に亡くなる見込み。10 億分の 1 を単位とする。年を追った値は 死亡見込み で求める。</summary>
    internal readonly int[][]死亡=[new int[死亡の最高+1],new int[死亡の最高+1]];
    /// <summary>［性］［年齢］。1 年の死力。</summary>
    internal readonly double[][]死力;
    /// <summary>元の統計の、市の人口。</summary>
    internal readonly int 総人口;
    /// <summary>［性］［年齢］。死力が 1 年に下がる割合（自然対数）。全国の、生命表の年と 5 年前の完全生命表を比べる。5 年前の表がなければ 0。</summary>
    internal readonly double[][]死力の改善;
    /// <summary>［種類］［年齢］。全国の、相手のいない人が 1 年に結婚する率。種類は、未婚の男、未婚の女、死別か離別した男、同じく女。</summary>
    internal readonly double[][]結婚=[new double[60],new double[60],new double[60],new double[60]];
    /// <summary>［性］。全国の結婚のうち、18〜59 歳の人の割合。</summary>
    internal readonly double[]結婚の年齢の中=new double[2];
    private readonly double[][]全国;
    /// <summary>配偶関係ごとの死亡を分ける、いちばん下の年齢。それより若い人は、亡くなる数も有配偶の人も少ないので分けない［仮定］。</summary>
    internal const int 配偶で分ける最低=20;
    /// <summary>［性］［年齢 ÷ 5］［配偶関係］。生命表と同じ年の全国で、その配偶関係の人の死亡率が、その性と年齢の全員の死亡率の何倍か。配偶関係の分からない人は除く。</summary>
    internal readonly double[][][]配偶の死亡比;
    /// <summary>生命表の年の真ん中。市区町村の生命表は、前後を合わせた 3 年の死亡から作られる。</summary>
    private readonly double 生命表の時;
    /// <summary>始めの日から、この年数までは死力が下がり続け、その後は止まる［仮定］。長く動かした時に、寿命が限りなく延びるのを防ぐ。</summary>
    internal const int 改善が続く年=20;
    /// <summary>改善の割合をならす、前後の年齢の幅［仮定］。</summary>
    private const int 改善の幅=5;
    /// <summary>
    /// ［性］［年齢の段］。働くか家にいるかの見込みの差が、1 年に動く大きさ。全国の労働力人口比率の、始めの日の 5 年前から始めの年までの変化から決める。
    /// 理由は分けず、外から来る流れとして扱う。24 歳までは、学校に通う人の数の変化が混ざるので 0 とする［推奨］。
    /// </summary>
    internal readonly double[][]働く流れ;
    /// <summary>［産業］。働く人のうち、その産業で働く人の割合が、1 年に動く大きさ（自然対数）。全国の、始めの日の 5 年前から始めの年までの変化から決める［推奨］。</summary>
    internal readonly double[]産業の流れ;
    /// <summary>［年齢-15］。女性 1 人が 1 年に産む数。</summary>
    internal readonly double[]出生;
    /// <summary>［年齢-15］。有配偶の女性 1 人が 1 年に産む数。</summary>
    internal readonly double[]有配偶の出生;
    /// <summary>結婚した年齢の区切り（24 歳まで、25〜29、30〜34、35〜39、40 歳から）と、結婚からの年数の区切り（最後は 9 年目から先の全部）。</summary>
    internal const int 結婚の年齢の数=5,結婚の年数の数=9;
    /// <summary>［結婚した年齢 × 結婚からの年数］。全国の、子のない妻 1 人が 1 か月に第 1 子を産む割合。始めの日より前に分かっていた表を使う。</summary>
    internal readonly double[]第一子;
    /// <summary>［年齢］。全国の、1 年に初めて結婚した女性の数。始めの日の夫婦が、いつ結婚したかを引くのに使う。</summary>
    private readonly double[]初婚=new double[60];
    /// <summary>始めの日の 5 年前の、妻 1 人が 1 年に産む率を、始めの日の妻に掛けた、1 年の出生。</summary>
    private readonly int 前の年;
    /// <summary>始めの日より前の年の、全国の離婚の件数。夫婦の若い方の年齢の、5 歳ごとの組（番号は、年齢 ÷ 5）。</summary>
    internal readonly double[]離婚の年齢;
    /// <summary>同じ年の、全国の離婚の件数。20 歳未満の子がいない夫婦、いる夫婦の順。</summary>
    internal readonly double[]離婚の子の有無;
    /// <summary>［性］［年齢］。1 か月の純移動の見込み（10 億分の 1）。正なら入る人、負なら出る人。表がなければ 0。</summary>
    internal readonly int[][]純移動=[new int[死亡の最高+1],new int[死亡の最高+1]];

    /// <summary>
    /// ［未婚の男、未婚の女、再婚の男、再婚の女］［年齢］。結婚の起きやすさが 1 年に動く大きさ（自然対数）。始めの日より前の、全国の 2 つの年の表を比べる。
    /// 年齢の形だけを取り、全体の水準の動き（結婚の件数で重みを付けた平均）は引いてある［推奨］。水準は、始めの年の届け出で決める。
    /// </summary>
    internal readonly double[][]結婚の流れ=[new double[60],new double[60],new double[60],new double[60]];
    /// <summary>［性］［年齢］。1 か月の純移動の率の、結婚したことのある人から独身の人を引いた差。20 歳より若い組と、60 歳からの組は 0。</summary>
    internal readonly double[][]移動の差=[new double[死亡の最高+1],new double[死亡の最高+1]];

    /// <summary>［18〜19 歳、20〜24 歳、…、35〜39 歳］。夫か妻のいない人のうち 1 人で暮らす割合の、1 年の動き（対数オッズ）。始めの日と、その 5 年前の国勢調査を比べる。</summary>
    internal readonly double[]独立の流れ;

    /// <summary>始めの日に学校にいる人の、学校の種類。</summary>
    internal readonly 在学の決まり 在学;

    /// <summary>始めの年より前の 5 年の件数から出した、始めの日の 1 年の件数と、1 人あたりの起きやすさが 1 年に動く大きさ（自然対数）。</summary>
    internal readonly record struct 傾向(double 件数,double 流れ);

    /// <summary>市の結婚の傾向。始めの日には始めの年の 1 年分の件数がまだそろわないので、結婚の水準はこれに合わせる。表がなければ null。</summary>
    internal 傾向? 結婚の傾向{ get; private set; }

    /// <summary>結婚の傾向と同じ 5 年の、市の出生の傾向。</summary>
    internal 傾向? 出生の傾向{ get; private set; }

    /// <summary>結婚の傾向と同じ 5 年の、市の離婚の傾向。</summary>
    internal 傾向? 離婚の傾向{ get; private set; }

    /// <summary>市の 1 年の刑法犯の認知件数の傾向。表がない市では null で、犯罪は起きない。</summary>
    internal 傾向? 犯罪の傾向{ get; private set; }

    /// <summary>刑法犯の認知 1 件あたりの検挙。</summary>
    internal double 検挙率{ get; private set; }

    /// <summary>死亡の年は生命表の年、出生の年は母の年齢ごとの率の期間、在学の年は就業構造基本調査の年。どれも、始めの日より前に分かっていた表を使う。</summary>
    internal 動態の率(string 根,人口の統計 統計,string 死亡の年="2015",string 出生の年="2013-2017",string 在学の年="2017"){
        this.在学=new(根,在学の年);
        this.総人口=統計.総人口;
        this.死力=[死力を作る(根,0,死亡の年),死力を作る(根,1,死亡の年)];
        this.全国=[全国の死力(根,0,死亡の年),全国の死力(根,1,死亡の年)];
        this.死力の改善=[改善を読む(根,0,死亡の年),改善を読む(根,1,死亡の年)];
        this.生命表の時=数(死亡の年)+0.5;
        this.前の年=int.Parse(死亡の年,CultureInfo.InvariantCulture);
        this.純移動を読む(根);
        this.犯罪を読む(根);
        this.結婚を読む(根,死亡の年);
        this.結婚の流れを読む(根,死亡の年);
        this.移動の差を読む(根,統計,死亡の年);
        this.独立の流れ=独立の流れを読む(根,死亡の年);
        this.第一子=[..File.ReadLines(Directory.GetFiles(Path.Combine(根,"全国"),"結婚からの年数と第一子_*.csv").Single()).Skip(1).SelectMany(static 行=>行.Split(',')[1..]).Select(static 値=>-Math.Log(1-数(値))/12)];
        if(this.第一子.Length!=結婚の年齢の数*結婚の年数の数){ throw new InvalidDataException("第一子の表の大きさが合わない"); }
        this.配偶の死亡比=配偶の死亡比を読む(根);
        string[][]全国の行(string 名)=>[..File.ReadLines(Directory.GetFiles(Path.Combine(根,"全国"),名).Single()).Skip(1).Select(static 行=>行.Split(','))];
        var 離婚=全国の行("離婚した夫婦の若い方の年齢_*.csv");
        this.離婚の年齢=new double[離婚.Max(static 行=>(int)数(行[0])/5)+1];
        foreach(var 行 in 離婚){ this.離婚の年齢[(int)数(行[0])/5]=数(行[1]); }
        this.離婚の子の有無=[..全国の行("離婚した夫婦の子の有無_*.csv").Select(static 行=>数(行[1]))];
        this.働く流れ=働く流れを読む(根);
        this.産業の流れ=産業の流れを読む(根,統計.産業の名);
        for(var 性=0;性<2;性++){
            for(var 齢=0;齢<=死亡の最高;齢++){ this.死亡[性][齢]=(int)Math.Round(目盛*(1-Math.Exp(-this.死力[性][齢]/12))); }
        }
        double[]元=[..File.ReadLines(統計の置き場.市の表(根,$"母の年齢と出生率_{出生の年}.csv")).Skip(1).Select(static 行=>数(行.Split(',')[1])/1000)];
        if(元.Length!=7){ throw new InvalidDataException("出生率の区切りが 7 つでない"); }
        this.出生=なめらかにする(元);
        for(var 区=0;区<元.Length;区++){
            var 組=this.出生.AsSpan(区*5,5);
            var 倍=元[区]*5/合計(組);
            foreach(ref var 値 in 組){ 値*=倍; }
        }
        // 始めの日の、女性のうち有配偶の割合。
        var 割合=なめらかにする([..Enumerable.Range(0,7).Select(区=>統計.配偶関係[1][区][(int)配偶.有配偶]/統計.配偶関係[1][区].Sum())]);
        this.有配偶の出生=[..Enumerable.Range(0,産む幅).Select(番=>Math.Min(有配偶の上限,this.出生[番]*(1-有配偶でない割合[番/5])/割合[番]))];
        var 前の女性=File.ReadLines(統計の置き場.市の表(根,$"年齢と配偶関係_{死亡の年}.csv")).Select(static 行=>行.Split(',')).Where(static 行=>行[0]=="2_女").ToArray();
        double[]前の人(string 名)=>[..前の女性.Single(行=>行[1]==名)[3..(3+元.Length)].Select(数)];
        var (前の女性の数,前の妻)=(前の人("0_総数"),前の人("2_有配偶"));
        double[]今の妻=[..統計.配偶関係[1].Select(static 組=>組[(int)配偶.有配偶])];
        this.出生の傾向=傾向を読む(根,"年ごとの出生と死亡.csv",1,重み=>前の率で生まれる数(元,前の女性の数,前の妻,[..元.Select((_,区)=>前の妻[区]*(1-重み)+今の妻[区]*重み)]));
    }

    /// <summary>妻 1 人あたりの率が、前の国勢調査の頃のままなら生まれる数。前の年に妻が 1 人もいない年齢は、妻 1 人の率が出ないので、女性全員の率のまま数える。</summary>
    internal static double 前の率で生まれる数(double[]率,double[]前の女性,double[]前の妻,double[]今の妻){
        var 和=0.0;
        for(var 区=0;区<率.Length;区++){
            var 妻の比=1.0;
            if(前の妻[区]>0){ 妻の比=今の妻[区]/前の妻[区]; }
            和+=率[区]*前の女性[区]*妻の比;
        }
        return 和;
    }

    /// <summary>
    /// 五年の結婚の表と同じ 5 年について、市の年ごとの件数を読み、傾向を出す。見込みは、前の国勢調査を 0、始めの日を 1 とした重みで、その時の
    /// 起こりうる人の数を返す。人の数そのものの増え減りはシミュレーションが自分で表すので、件数ではなく、1 人あたりの起きやすさの傾きを伸ばす［推奨］。
    /// </summary>
    private void 犯罪を読む(string 根){
        var (件数の所,検挙の所)=(統計の置き場.市の表(根,"年ごとの犯罪.csv"),Path.Combine(根,"全国","検挙率.csv"));
        if(!File.Exists(件数の所)||!File.Exists(検挙の所)){ return; }
        // 始めの日（前の年の 5 年後の 10 月）より前の年だけを使う。
        var 行たち=File.ReadLines(件数の所).Skip(1).Select(static 行=>行.Split(',')).Where(行=>int.Parse(行[0],CultureInfo.InvariantCulture)>=this.前の年&&int.Parse(行[0],CultureInfo.InvariantCulture)<this.前の年+5).ToArray();
        if(行たち.Length<2){ return; }
        this.犯罪の傾向=傾向を求める([..行たち.Select(static 行=>数(行[0])+0.5)],[..行たち.Select(static 行=>数(行[1]))],[..行たち.Select(static _=>1.0)],this.前の年+5+0.75,1);
        this.検挙率=数(File.ReadLines(検挙の所).Skip(1).Last().Split(',')[1])/100;
    }

    private 傾向? 傾向を読む(string 根,string 名,int 列,Func<double,double>見込み){
        var (結婚の所,所)=(統計の置き場.市の表(根,"五年の結婚.csv"),統計の置き場.市の表(根,名));
        if(!File.Exists(結婚の所)||!File.Exists(所)){ return null; }
        var 年たち=File.ReadLines(結婚の所).Skip(1).Select(static 行=>行.Split(',')[0]).ToHashSet();
        var 行たち=File.ReadLines(所).Skip(1).Select(static 行=>行.Split(',')).Where(行=>年たち.Contains(行[0])).ToArray();
        if(行たち.Length!=年たち.Count){ throw new InvalidDataException($"{所} に {string.Join("、",年たち)} 年の値がそろっていない"); }
        double[]年=[..行たち.Select(static 行=>数(行[0])+0.5)];
        // 国勢調査は 10 月 1 日で、前の調査は始めの年の 5 年前。
        return 傾向を求める(年,[..行たち.Select(行=>数(行[列]))],[..年.Select(時=>見込み((時-(this.前の年+0.75))/5))],this.前の年+5+0.75,見込み(1));
    }

    /// <summary>傾きの大きさの上限。人の少ない町では件数が偶然で大きく揺れ、傾きが極端になるため［仮定］。</summary>
    internal const double 最も大きい傾き=0.05;

    /// <summary>件数 ÷ 見込みの対数に直線を当て、始めの時の件数と、傾きを返す。</summary>
    internal static 傾向 傾向を求める(double[]年,double[]件数,double[]見込み,double 始めの時,double 始めの見込み){
        if(見込み.Any(static 値=>値<=0)){ return new(件数.Average(),0); }
        double[]値=[..件数.Zip(見込み,static (数,人)=>Math.Log(Math.Max(最も少ない件数,数)/人))];
        var (時の中,値の中)=(年.Average(),値.Average());
        var 傾き=年.Zip(値,(時,一つ)=>(時-時の中)*(一つ-値の中)).Sum()/Math.Max(1e-9,年.Sum(時=>(時-時の中)*(時-時の中)));
        傾き=Math.Clamp(傾き,-最も大きい傾き,最も大きい傾き);
        return new(Math.Exp(値の中+傾き*(始めの時-時の中))*始めの見込み,傾き);
    }

    /// <summary>1 件もなかった年の、傾きを求める時の数［仮定］。0 では対数を取れない。</summary>
    private const double 最も少ない件数=0.5;

    /// <summary>始めの日からの月に、妻 1 人あたりの出生が何倍になるか。流れは、死亡の改善と同じ 20 年で止まる［仮定］。</summary>
    internal static double 出生の伸び(double 流れ,int 月)=>Math.Exp(流れ*Math.Min(月/12.0,改善が続く年));

    /// <summary>第一子の表の欄。結婚した年齢と、結婚からの月数から決める。</summary>
    internal static int 第一子の欄(int 結婚した年齢,int 月数)=>Math.Clamp((結婚した年齢-20)/5,0,結婚の年齢の数-1)*結婚の年数の数+Math.Clamp((月数-1)/12,0,結婚の年数の数-1);

    /// <summary>
    /// 始めの日の、子のない妻が、結婚してから何か月たっているか。それぞれの年齢で結婚した人の数に、今まで子がないままでいる割合を掛けた重みで引く［推奨］。
    /// 住民の作り方には結婚した時がなく、一宮市の値も見つからないため、全国の表から決める。
    /// </summary>
    internal int 始めの結婚の月数(int 年齢,ref 乱数 乱数){
        const int 若い=18;
        var 長さ=Math.Clamp(年齢-若い+1,1,this.初婚.Length-若い);
        Span<double>重み=stackalloc double[長さ];
        var 和=0.0;
        for(var 年=0;年<長さ;年++){
            var 結婚した年齢=Math.Clamp(年齢-年,若い,this.初婚.Length-1);
            var 残る=0.0;
            for(var 前=0;前<年;前++){ 残る+=this.第一子[第一子の欄(結婚した年齢,前*12+1)]*12; }
            重み[年]=this.初婚[結婚した年齢]*Math.Exp(-残る);
            和+=重み[年];
        }
        var くじ=乱数.整数(目盛)/(double)目盛*和;
        var 選んだ=0;
        while(選んだ<長さ-1&&くじ>=重み[選んだ]){ くじ-=重み[選んだ++]; }
        return 選んだ*12+乱数.整数(12)+1;
    }

    internal const int 目盛=1_000_000_000;

    /// <summary>
    /// ［性］［年齢］。始めの年の 10 月から、ある月数だけたった時の、1 か月に亡くなる見込み。
    /// 生命表の年の死力を、その年からたった年数だけ、改善の割合で下げる［推奨］。始めの日より前に分かっていた表だけを使う。
    /// </summary>
    /// <param name="寿命">外から渡す筋書き。年ごとの、全国の男と女の平均寿命。その年があれば、全国の死亡率がこの平均寿命になるように、全部の年齢の死亡率に同じ倍率を掛ける。</param>
    internal int[][]死亡見込み(int 始めの年,int 月,IReadOnlyDictionary<int,double[]>? 寿命=null){
        var たった年=始めの年+0.75-this.生命表の時+Math.Min(月/12.0,改善が続く年);
        var 結果=new int[2][];
        double[]? 今年の寿命=null;
        寿命?.TryGetValue(始めの年+(月+9)/12,out 今年の寿命);
        for(var 性=0;性<2;性++){
            var 倍=1.0;
            if(今年の寿命 is not null){ 倍=this.寿命に合う倍率(性,今年の寿命[性],たった年); }
            結果[性]=new int[死亡の最高+1];
            for(var 齢=0;齢<=死亡の最高;齢++){ 結果[性][齢]=(int)Math.Round(目盛*(1-Math.Exp(-this.死力[性][齢]*倍*Math.Exp(-this.死力の改善[性][齢]*たった年)/12))); }
        }
        return 結果;
    }

    /// <summary>全国の死力を、たった年数だけ改善の割合で下げた物に、どれだけの倍率を掛けると、渡した平均寿命になるか。</summary>
    private double 寿命に合う倍率(int 性,double 寿命,double たった年){
        var 力=new double[死亡の最高+1];
        for(var 齢=0;齢<力.Length;齢++){ 力[齢]=this.全国[性][Math.Min(齢,this.全国[性].Length-1)]*Math.Exp(-this.死力の改善[性][齢]*たった年); }
        var (低,高)=(0.2,5.0);
        for(var 回=0;回<40;回++){
            var 中=(低+高)/2;
            if(平均余命(力,0,中)>寿命){
                低=中;
            }else{
                高=中;
            }
        }
        return 低;
    }

    /// <summary>
    /// ある年齢の女性の、1 か月に産む見込み。年齢ごとの出生の合計は、いつも「女性の数×率」に合う。
    /// 有配偶の人がその率で産む分を引き、残りを有配偶でない人の分とする。
    /// </summary>
    /// <param name="産める">今月産める人。産んだばかりの人を除く。［有配偶でない人、有配偶の人］</param>
    internal (int 有配偶でない,int 有配偶)産む見込み(int 番,int 女,int 有配偶,(int 有配偶でない,int 有配偶)産める){
        var 要る=this.出生[番]/12*女;
        var 夫婦の分=Math.Min(要る,this.有配偶の出生[番]/12*有配偶);
        if(産める.有配偶==0){ 夫婦の分=0; }
        return (見込み(要る-夫婦の分,産める.有配偶でない),見込み(夫婦の分,産める.有配偶));
    }

    private static int 見込み(double 数,int 人){
        if(人==0){ return 0; }
        return (int)Math.Round(目盛*Math.Min(1,数/人));
    }

    private static double 数(string 文)=>double.Parse(文,CultureInfo.InvariantCulture);

    private static double 合計(ReadOnlySpan<double>値){
        var 和=0.0;
        foreach(var 一つ in 値){ 和+=一つ; }
        return 和;
    }

    /// <summary>5 歳ごとの値を、真ん中の年齢どうしを結ぶ線で 1 歳ごとに直す。</summary>
    private static double[]なめらかにする(double[]元){
        var 結果=new double[産む幅];
        for(var 番=0;番<結果.Length;番++){
            var 位=(番-2)/5.0;
            var 左=(int)Math.Floor(位);
            var 寄り=位-左;
            // 両端の外では、値が 0 へ近づく。
            結果[番]=値(左)*(1-寄り)+値(左+1)*寄り;
        }
        return 結果;
        double 値(int 区){
            if(区<0||区>=元.Length){ return 0; }
            return 元[区];
        }
    }

    /// <summary>
    /// 性と 1 歳ごとの、結婚と初婚の数、相手のいない人と未婚の人の数から、初婚率と再婚率を作る。
    /// 若い人の再婚は数が少なく揺れるので、再婚率は前後 2 歳を合わせてならす。
    /// </summary>
    private void 結婚を読む(string 根,string 年){
        var 行=File.ReadLines(Path.Combine(根,"全国",$"年齢ごとの結婚_{年}.csv")).Skip(1).Select(static 行=>行.Split(',')).ToArray();
        for(var 性=0;性<2;性++){
            var 値=行.Where(行=>行[0]=="男女"[性..(性+1)]).ToDictionary(static 行=>(int)数(行[1]),static 行=>(結婚:数(行[2]),初婚:数(行[3]),無配偶:数(行[4]),未婚:数(行[5])));
            this.結婚の年齢の中[性]=値.Where(static 一つ=>一つ.Key is >=18 and <=59).Sum(static 一つ=>一つ.Value.結婚)/値.Values.Sum(static 一つ=>一つ.結婚);
            for(var 齢=18;齢<=59;齢++){
                if(性==1){ this.初婚[齢]=値[齢].初婚; }
                this.結婚[性][齢]=値[齢].初婚/値[齢].未婚;
                var 近い=値.Where(一つ=>Math.Abs(一つ.Key-齢)<=2).Select(static 一つ=>一つ.Value).ToArray();
                this.結婚[性+2][齢]=近い.Sum(static 一つ=>一つ.結婚-一つ.初婚)/近い.Sum(static 一つ=>一つ.無配偶-一つ.未婚);
            }
        }
    }

    /// <summary>
    /// 純移動率は、前の国勢調査からの 5 年の変化から、生き残りの分を引いて求めた値。
    /// 年齢の形はこの値から取る（若い人は住民票を動かさずに出ていくことがあるため）。
    /// 届け出の表があれば、全体の水準と 0〜4 歳の値はそちらに合わせる（国勢調査の差には、調べ漏れの変化も混じるため）。
    /// </summary>
    private void 純移動を読む(string 根){
        var 所=統計の置き場.市の表(根,"純移動率.csv");
        if(!File.Exists(所)){ return; }
        // 85 歳以上は、生き残りの見積もりの誤差が大きく、施設への出入りも混じるので、0 と置く［仮定］。
        double[][]五年=[new double[純移動の組+1],new double[純移動の組+1]];
        foreach(var 行 in File.ReadLines(所).Skip(1).Select(static 行=>行.Split(','))){
            var 組=(int)数(行[1])/5;
            if(組<純移動の組){ 五年[Array.IndexOf<string>(["男","女"],行[0])][組]=数(行[2]); }
        }
        届け出に合わせる(五年,統計の置き場.市の表(根,"届け出の純移動_2015-2019.csv"));
        for(var 性=0;性<2;性++){
            for(var 齢=0;齢<純移動の組*5;齢++){
                var 率=純移動の中(五年[性],齢+0.5);
                // 5 年の率を、月ごとの率に直す。負の時は出ていく確率、正の時は 1 人あたり入ってくる数。
                var 月=-(1-Math.Pow(1+Math.Min(0,率),1.0/60));
                if(率>0){ 月=Math.Pow(1+率,1.0/60)-1; }
                this.純移動[性][齢]=(int)Math.Round(月*目盛);
            }
        }
    }

    /// <summary>率を使う 5 歳ごとの組の数。0〜4 歳から 80〜84 歳まで。</summary>
    private const int 純移動の組=17;
    private const int 差の最初=4,差の最後=11;

    private void 結婚の流れを読む(string 根,string 年){
        var 前の表=Directory.GetFiles(Path.Combine(根,"全国"),"前の年齢ごとの結婚_*.csv").Single();
        var たった年=数(年)-数(Path.GetFileNameWithoutExtension(前の表).Split('_')[1]);
        double[][]読む(string 表,string 性)=>[..File.ReadLines(表).Skip(1).Select(static 行=>行.Split(',')).Where(行=>行[0]==性).Select(static 行=>(double[])[..行.Skip(1).Select(数)])];
        for(var 性=0;性<2;性++){
            var 流れ=結婚の流れを求める(読む(前の表,"男女"[性..(性+1)]),読む(Path.Combine(根,"全国",$"年齢ごとの結婚_{年}.csv"),"男女"[性..(性+1)]),たった年);
            for(var 回=0;回<2;回++){ 流れ[回].CopyTo(this.結婚の流れ[性+2*回],0); }
        }
    }

    /// <summary>
    /// 初婚と再婚の起きやすさが、1 年に動く大きさを、18〜59 歳の 1 歳ごとに求める。表の行は、年齢、結婚、初婚、無配偶、未婚。
    /// 1 歳ごとの揺れをならすため、前後 2 歳を合わせて比べる。
    /// </summary>
    internal static double[][]結婚の流れを求める(double[][]前,double[][]後,double たった年){
        double[][]流れ=[new double[60],new double[60]];
        var (和,重み)=(0.0,0.0);
        for(var 齢=18;齢<60;齢++){
            for(var 回=0;回<2;回++){
                var 比=率(後,齢,回)/率(前,齢,回);
                流れ[回][齢]=Math.Log(比)/たった年;
                var 件数=後.Where(行=>行[0]==齢).Sum(行=>結婚した(行,回));
                和+=件数*流れ[回][齢];
                重み+=件数;
            }
        }
        foreach(var 一つ in 流れ){
            for(var 齢=18;齢<60;齢++){ 一つ[齢]-=和/重み; }
        }
        return 流れ;
        static double 結婚した(double[]行,int 回)=>((double[])[行[2],行[1]-行[2]])[回];
        static double 相手のない(double[]行,int 回)=>((double[])[行[4],行[3]-行[4]])[回];
        static double 率(double[][]表,int 齢,int 回){
            var 近い=表.Where(行=>Math.Abs(行[0]-齢)<=2).ToArray();
            return 近い.Sum(行=>結婚した(行,回))/近い.Sum(行=>相手のない(行,回));
        }
    }

    private static double[]独立の流れを読む(string 根,string 前の年){
        string[][]表(string 名)=>[..File.ReadLines(統計の置き場.市の表(根,名)).Select(static 行=>行.Split(','))];
        var 前=表($"世帯主の年齢と1人の世帯_{前の年}.csv").Skip(1).Select(static 行=>数(行[2])).ToArray();
        var 今の表=表("世帯主と家族の種類.csv");
        var 列=Array.IndexOf(今の表[0],"3_単独世帯");
        double[]今=[..今の表.Where(static 行=>行[0]=="0_総数"&&!行[1].StartsWith('R')).Select(行=>数(行[列]))];
        double[]相手なし(string 名)=>[..Enumerable.Range(0,18).Select(組=>表(名).Where(static 行=>(行[0] is "1_男" or "2_女")&&(行[1][0] is '1' or '3' or '4')).Sum(行=>数(行[2+組])))];
        return 独立の流れを求める(前,相手なし($"年齢と配偶関係_{前の年}.csv"),今,相手なし("年齢と配偶関係.csv"),5);
    }

    /// <summary>
    /// 1 人の世帯の表は、総数、15 歳未満、15〜19 歳、…、85 歳以上、年齢不詳の順。相手のいない人の表は、総数、15〜19 歳、…の順。
    /// 年齢の分からない世帯は、分かる世帯と同じ年齢の割合で分ける［仮定］。15〜19 歳の動きを、18〜19 歳に使う［仮定］。
    /// </summary>
    internal static double[]独立の流れを求める(double[]前のひとり,double[]前の人,double[]今のひとり,double[]今の人,double たった年){
        return [..Enumerable.Range(0,5).Select(組=>(対数オッズ(今のひとり,今の人,組)-対数オッズ(前のひとり,前の人,組))/たった年)];
        static double 対数オッズ(double[]ひとり,double[]人,int 組){
            if(人[組+1]<=0){ return 0; }
            var 割合=ひとり[組+2]*ひとり[0]/Math.Max(1,ひとり[0]-ひとり[^1])/人[組+1];
            // 人の少ない町では、1 人もいないか、全員が 1 人暮らしのことがある。半人分だけ内側に寄せる［仮定］。
            var 端=0.5/Math.Max(1,人[組+1]);
            割合=Math.Clamp(割合,端,1-端);
            return Math.Log(割合/(1-割合));
        }
    }

    /// <summary>始めの日の、結婚の起きやすさの年齢の形。表の年から始めの日までにたった年数だけ、流れの分をずらす。</summary>
    internal double 始めの結婚(int 種類,int 齢,int 始めの年)=>this.結婚[種類][齢]*Math.Exp(this.結婚の流れ[種類][齢]*(始めの年+0.75-this.生命表の時));

    /// <summary>
    /// 5 年前と始めの日の国勢調査で、同じ世代の独身（未婚）の人がどれだけ減ったかを、その間の結婚と死亡だけで減る分と比べる。残りを、独身の人の純移動とみなす［推奨］。
    /// 結婚の数は、全国の年齢ごとの率に、その 5 年に一宮市で届け出のあった件数に合う倍率を男女それぞれに掛けて求める。
    /// </summary>
    private void 移動の差を読む(string 根,人口の統計 統計,string 前の年){
        var 前の所=統計の置き場.市の表(根,$"年齢と配偶関係_{前の年}.csv");
        var 結婚の所=統計の置き場.市の表(根,"五年の結婚.csv");
        if(!File.Exists(結婚の所)){ return; }
        var 件数=File.ReadLines(結婚の所).Skip(1).Average(static 行=>数(行.Split(',')[1]));
        var (結婚の前,結婚の後,夫婦の前,夫婦の後)=(0.0,0.0,0.0,0.0);
        var 行たち=File.ReadLines(前の所).Skip(1).Select(static 行=>行.Split(',')).ToArray();
        for(var 性=0;性<2;性++){
            // ［年齢の組、15〜19 歳から］［独身、結婚したことのある人］
            double[]前の(string 種)=>[..行たち.Single(行=>行[0]==((string[])["1_男","2_女"])[性]&&行[1].StartsWith(種,StringComparison.Ordinal))[3..12].Select(数)];
            var (未婚,有配偶,死別,離別)=(前の("1_"),前の("2_"),前の("3_"),前の("4_"));
            double[][]前=[..Enumerable.Range(0,未婚.Length).Select(組=>(double[])[未婚[組],有配偶[組]+死別[組]+離別[組]])];
            double[][]後=[..統計.配偶関係[性][..(未婚.Length+1)].Select(static 組=>(double[])[組[(int)配偶.未婚],組[(int)配偶.有配偶]+組[(int)配偶.死別]+組[(int)配偶.離別]])];
            var 相手のない=Enumerable.Range(0,未婚.Length).Select(組=>(未婚:(未婚[組]+統計.配偶関係[性][組][(int)配偶.未婚])/2,別れた:(死別[組]+離別[組]+統計.配偶関係[性][組][(int)配偶.死別]+統計.配偶関係[性][組][(int)配偶.離別])/2));
            var 一倍=相手のない.Select((数,組)=>数.未婚*平均(this.結婚[性],組)+数.別れた*平均(this.結婚[性+2],組)).Sum();
            var 差=移動の差を求める(前,後,this.結婚[性],this.死力[性],件数*this.結婚の年齢の中[性]/一倍);
            // 件数の傾きを見るための、結婚と離婚の起こりうる人の数。前の国勢調査と始めの日の 2 つを持つ。
            for(var 組=0;組<未婚.Length;組++){
                var 今=統計.配偶関係[性][組];
                結婚の前+=未婚[組]*平均(this.結婚[性],組)+(死別[組]+離別[組])*平均(this.結婚[性+2],組);
                結婚の後+=今[(int)配偶.未婚]*平均(this.結婚[性],組)+(今[(int)配偶.死別]+今[(int)配偶.離別])*平均(this.結婚[性+2],組);
                夫婦の前+=有配偶[組];
                夫婦の後+=今[(int)配偶.有配偶];
            }
            for(var 齢=0;齢<純移動の組*5;齢++){ this.移動の差[性][齢]=純移動の中(差,齢+0.5)/60; }
        }
        this.結婚の傾向=傾向を読む(根,"年ごとの結婚と離婚.csv",1,重み=>結婚の前*(1-重み)+結婚の後*重み);
        this.離婚の傾向=傾向を読む(根,"年ごとの結婚と離婚.csv",2,重み=>夫婦の前*(1-重み)+夫婦の後*重み);
        static double 平均(double[]率,int 組)=>合計(率.AsSpan(15+組*5,5))/5;
    }

    /// <summary>
    /// 5 年の終わりの年齢の組ごとに、5 年の純移動の率の、結婚したことのある人から独身の人を引いた差を求める。
    /// 前と後は、15〜19 歳からの 5 歳ごとの、独身の人と、結婚したことのある人の数。
    /// </summary>
    internal static double[]移動の差を求める(double[][]前,double[][]後,double[]初婚率,double[]死力,double 倍){
        var 差=new double[純移動の組+1];
        for(var 組=差の最初;組<=差の最後;組++){
            var 元=前[組-差の最初];
            // 組の中の年齢を一様とみなす。
            var (独身のまま,生きる)=(0.0,0.0);
            for(var 番=0;番<5;番++){
                var 始め=(組-1)*5+番;
                var 生=Math.Exp(-合計(死力.AsSpan(始め,5)))/5;
                生きる+=生;
                独身のまま+=生*Math.Exp(-倍*合計(初婚率.AsSpan(始め,5)));
            }
            double[]見込み=[元[0]*独身のまま,元[0]*(生きる-独身のまま)+元[1]*生きる];
            // 前の年にどちらかがいない組は、差が分からないので 0 とする。
            if(見込み[0]<=0||見込み[1]<=0){ continue; }
            差[組]=後[組-差の最初+1][1]/見込み[1]-後[組-差の最初+1][0]/見込み[0];
        }
        return 差;
    }

    /// <summary>独身の人と、結婚したことのある人の、1 か月の純移動の率。人数で平均すると、渡した全員の率になるように割り戻す［推奨］。</summary>
    internal static (double 独身,double 結婚した)移動の率(double 全員,double 差,int 独身の数,int 結婚した数){
        double 人=独身の数+結婚した数;
        if(人==0){ return (全員,全員); }
        return (全員-差*結婚した数/人,全員+差*独身の数/人);
    }

    /// <summary>5 歳からの全部の年齢に同じ値を足して、合計を届け出に合わせる。</summary>
    internal static void 届け出に合わせる(double[][]五年,string 所){
        if(!File.Exists(所)){ return; }
        var (人数,届け出,今)=(0.0,0.0,0.0);
        foreach(var 行 in File.ReadLines(所).Skip(1).Select(static 行=>行.Split(','))){
            var 性=Array.IndexOf<string>(["男","女"],行[0]);
            var 組=(int)数(行[1])/5;
            if(組==0){
                // 5 年の間に生まれた子は、平均で半分の 2 年半しか市にいないので、5 年あたりに直すと 2 倍になる。
                五年[性][0]=数(行[3])/数(行[2])*2;
                continue;
            }
            人数+=数(行[2]);
            届け出+=数(行[3]);
            今+=五年[性][組]*数(行[2]);
        }
        for(var 性=0;性<2;性++){
            for(var 組=1;組<純移動の組;組++){ 五年[性][組]+=(届け出-今)/人数; }
        }
    }

    /// <summary>
    /// その年齢の 5 年の率。5 年の終わりに 20〜24 歳の人は、その間に 15〜24 歳を通るので、値は 20 歳のまわりの物と見る。間は直線でつなぐ。
    /// 0〜4 歳の値だけは、2 歳のまわりの物と見る。
    /// </summary>
    internal static double 純移動の中(double[]五年,double 齢){
        if(齢<=2){ return 五年[0]; }
        if(齢<5){ return 五年[0]+(五年[1]-五年[0])*(齢-2)/3; }
        var 組=(int)(齢/5);
        return 五年[組]+(五年[組+1]-五年[組])*(齢/5-組);
    }

    /// <summary>市の生命表は 5 歳ごとなので、中の形は全国の 1 歳ごとの表から取り、市の値に合うように倍率を掛ける。</summary>
    private static double[]死力を作る(string 根,int 性,string 年){
        var 名="男女"[性..(性+1)];
        var 全国=全国の死力(根,性,年);
        var 力=new double[死亡の最高+1];
        for(var 齢=0;齢<力.Length;齢++){ 力[齢]=全国[Math.Min(齢,全国.Length-1)]; }
        var 市=File.ReadLines(統計の置き場.市の表(根,$"死亡率_{年}.csv")).Select(static 行=>行.Split(',')).Where(行=>行[0]==名).ToArray();
        for(var 番=0;番<市.Length;番++){
            var 始め=下限(市[番]);
            if(番+1==市.Length){
                // 最後の区切りには終わりがないので、平均余命に合わせる。
                var (低,高)=(0.2,5.0);
                for(var 回=0;回<60;回++){
                    var 中=(低+高)/2;
                    if(平均余命(力,始め,中)>数(市[番][3])){
                        低=中;
                    }else{
                        高=中;
                    }
                }
                掛ける(力.AsSpan(始め),低);
            }else{
                var 組=力.AsSpan(始め..下限(市[番+1]));
                掛ける(組,-Math.Log(1-数(市[番][2]))/合計(組));
            }
        }
        return 力;
        static int 下限(string[]行)=>int.Parse(行[1].Split('～')[0],CultureInfo.InvariantCulture);
    }

    private static double[][][]配偶の死亡比を読む(string 根){
        var 表=File.ReadLines(Directory.GetFiles(Path.Combine(根,"全国"),"配偶関係ごとの死亡_*.csv").Single()).Skip(1).Select(static 行=>行.Split(',')).ToDictionary(static 行=>(行[0],(int)数(行[1])/5),static 行=>(double[])[..行.Skip(2).Select(数)]);
        var 最後=表.Keys.Max(static 鍵=>鍵.Item2);
        return [..((string[])["男","女"]).Select(性=>(double[][])[..Enumerable.Range(0,死亡の最高/5+1).Select(組=>{
            if(組<配偶で分ける最低/5){ return (double[])[1,1,1,1]; }
            var 行=表[(性,Math.Min(組,最後))];
            var 全員=行[..4].Sum()/行[4..].Sum();
            return [..Enumerable.Range(0,4).Select(種=>行[種]/行[4+種]/全員)];
        })])];
    }

    /// <summary>
    /// 配偶関係ごとの、死亡の見込みに掛ける倍率。人数は、その性と年齢の組の、今の配偶関係ごとの人数。
    /// 人数で平均すると 1 になるように割り戻すので、配偶関係の構成が変わっても、その年齢の死亡の合計は生命表のまま動かない［推奨］。
    /// </summary>
    internal static double[]配偶の倍率(double[]死亡比,int[]人数){
        double 人=人数.Sum(),重み=人数.Zip(死亡比,static (数,比)=>数*比).Sum();
        if(人==0){ return [1,1,1,1]; }
        return [..死亡比.Select(比=>比*人/重み)];
    }

    private static string 全国の表(string 根,int 性,string 年)=>Path.Combine(根,"全国",$"1歳ごとの死亡率_{"男女"[性..(性+1)]}_{年}.csv");

    private static double[]全国の死力(string 根,int 性,string 年)=>[..File.ReadLines(全国の表(根,性,年)).Skip(1).Select(static 行=>-Math.Log(1-数(行.Split(',')[1])))];

    /// <summary>5 年前の全国の表と比べ、前後の年齢を合わせた死力が 1 年に下がる割合を求める。上がっている年齢は、続くとみなさず 0 とする［仮定］。</summary>
    private static double[]産業の流れを読む(string 根,string[]産業の名){
        var 行=File.ReadLines(Path.Combine(根,"全国","産業ごとの働く人.csv")).Select(static 行=>行.Split(',')).ToArray();
        var 間=数(行[0][2])-数(行[0][1]);
        // 産業の名は、表によって書き方が少し違うので、分類の記号で合わせる。
        double[][]人=[..産業の名.Select(名=>行.Single(一つ=>一つ[0].StartsWith(名[..2],StringComparison.Ordinal))[1..].Select(数).ToArray())];
        var 前=人.Sum(static 一つ=>一つ[0]);
        var 後=人.Sum(static 一つ=>一つ[1]);
        return [..人.Select(一つ=>Math.Log(一つ[1]/後/(一つ[0]/前))/間)];
    }

    private static double[][]働く流れを読む(string 根){
        var 結婚の分=結婚が減った分(根);
        // 性、年、15〜19 歳から 60〜64 歳まで 5 歳ごと、65 歳以上、65〜69 歳、70 歳以上。
        var 行=File.ReadLines(Path.Combine(根,"全国","年齢ごとの働く比率.csv")).Skip(1).Select(static 行=>行.Split(',')).ToArray();
        return [..((string[])["男","女"]).Select(性=>{
            var 前後=行.Where(一つ=>一つ[0]==性).OrderBy(static 一つ=>数(一つ[1])).ToArray();
            if(前後.Length!=2){ throw new InvalidDataException("働く比率は、2 つの年を並べる"); }
            var 流れ=new double[お金の決まり.年齢の区切り];
            for(var 段=2;段<流れ.Length;段++){
                var 列=2+段;
                // 65 歳以上をまとめた列を飛ばす。
                if(段>=10){ 列++; }
                流れ[段]=(働く側の強さ(数(前後[1][列]))-働く側の強さ(数(前後[0][列])))/(数(前後[1][1])-数(前後[0][1]));
                if(性=="女"){ 流れ[段]-=結婚の分[段]; }
            }
            return 流れ;
        })];
    }

    /// <summary>
    /// 女性の働く流れのうち、結婚している人が減った分（年齢の段ごと、1 年）。住民の結婚と子の数の動きとして別に表れるので、流れから引く。
    /// 前の年の、結婚しているかどうかごとの働く割合を、後の年の結婚の割合で重ね直して求める。65 歳からは、表が分かれていないので 0 とする。
    /// 男性の働き方は、住民の側で結婚によって変えていないので、引かない。
    /// </summary>
    private static double[]結婚が減った分(string 根){
        var 行=File.ReadLines(Path.Combine(根,"全国","配偶関係ごとの働く女性.csv")).Skip(1).Select(static 行=>行.Split(',').Select(数).ToArray()).ToArray();
        var 年=行.Select(static 一つ=>一つ[0]).Distinct().Order().ToArray();
        var 分=new double[お金の決まり.年齢の区切り];
        for(var 段=2;段<10;段++){
            var 前=行.Single(一つ=>一つ[0]==年[0]&&一つ[1]==15+5*段);
            var 後=行.Single(一つ=>一つ[0]==年[^1]&&一つ[1]==15+5*段);
            var 結婚=後[4]/後[2];
            var 重ね直す=結婚*前[5]/前[4]+(1-結婚)*(前[3]-前[5])/(前[2]-前[4]);
            分[段]=(働く側の強さ(100*重ね直す)-働く側の強さ(100*前[3]/前[2]))/(年[^1]-年[0]);
        }
        return 分;
    }

    /// <summary>その割合（%）の人が働く側を選ぶ時の、見込みの差。</summary>
    private static double 働く側の強さ(double 割合)=>Math.Log2(割合/(100-割合))*決め方.倍になる差;

    /// <summary>始めの日からの月に、性と年齢の段ごとに、働く側へ足す大きさ。流れは、死亡の改善と同じ 20 年で止まる［仮定］。</summary>
    internal int[][]働く見込みの動き(int 月)=>[..this.働く流れ.Select(段ごと=>段ごと.Select(一年=>(int)Math.Round(一年*Math.Min(月/12.0,改善が続く年))).ToArray())];

    private static double[]改善を読む(string 根,int 性,string 年){
        const int 間=5;
        var 改善=new double[死亡の最高+1];
        var 前の年=(int.Parse(年,CultureInfo.InvariantCulture)-間).ToString(CultureInfo.InvariantCulture);
        if(!File.Exists(全国の表(根,性,前の年))){ return 改善; }
        var 前=全国の死力(根,性,前の年);
        var 後=全国の死力(根,性,年);
        var 最後=Math.Min(前.Length,後.Length)-1;
        for(var 齢=0;齢<改善.Length;齢++){
            var 中=Math.Min(齢,最後-改善の幅);
            var 範囲=Math.Max(0,中-改善の幅)..(中+改善の幅+1);
            改善[齢]=Math.Max(0,Math.Log(合計(前.AsSpan(範囲))/合計(後.AsSpan(範囲)))/間);
        }
        return 改善;
    }

    private static void 掛ける(Span<double>値,double 倍){
        foreach(ref var 一つ in 値){ 一つ*=倍; }
    }

    internal static double 平均余命(ReadOnlySpan<double>死力,int 年齢,double 倍=1){
        var (生存,和)=(1.0,0.0);
        for(var 齢=年齢;齢<死力.Length;齢++){
            var 力=死力[齢]*倍;
            var 次=生存*Math.Exp(-力);
            和+=(生存-次)/力;
            生存=次;
        }
        return 和;
    }
}
