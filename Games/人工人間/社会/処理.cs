using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Simulation;

namespace 人工人間.社会;

/// <summary>その月に産む人を決める。まず女性の数を年齢ごとに数え、次に見込みを計算し、最後に 1 人ずつくじを引く。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct 産む人を決める:ISystem {
    private struct 数 {
        internal int 女;
        internal int 有配偶;
        internal (int 有配偶でない,int 有配偶)産める;
        internal (int 有配偶でない,int 有配偶)見込み;
    }

    private ulong 種;
    private int 版;
    private bool 選ぶ;
    /// <summary>始めの日から今月までに、妻 1 人あたりの出生が何倍になったか。</summary>
    private double 伸び;
    /// <summary>毎月 0 から数え直すので、月をまたいで残る状態ではない。</summary>
    private 数[]?年齢ごと;
    /// <summary>下見の世界で使う。［母の年齢 5 歳ごと］今月の、一緒に住む夫婦の妻の、率の版の見込みの和と、選ぶ版の見込みの和（10 億分の 1）。</summary>
    private double[]? 率の和;
    private double[]? 選ぶ和;
    /// <summary>下見の世界で使う。［結婚した年齢 × 結婚からの年数］今月の、子のない妻の、全国の割合の和と、選ぶ版の見込みの和。</summary>
    private double[]? 第一子の目標;
    private double[]? 第一子の和;
    /// <summary>［母の年齢 5 歳ごと］第一子の目標の和。率の和から引いた残りを、2 人目からの目標にする。</summary>
    private double[]? 引く分;

    public void Update(in 市 市){
        this.種=市.種;
        this.版=市.版;
        var 版=決まり.版(市.版);
        this.選ぶ=版.選ぶ;
        this.年齢ごと??=new 数[動態の率.産む幅];
        Array.Clear(this.年齢ごと);
        this.率の和??=new double[版.子を持つ.Length];
        this.選ぶ和??=new double[版.子を持つ.Length];
        this.引く分??=new double[版.子を持つ.Length];
        this.第一子の目標??=new double[版.第一子.Length];
        this.第一子の和??=new double[版.第一子.Length];
        if(版.合わせる){
            // 先月の和を比べて、定数を動かす。見込みが 2 倍違えば、「倍になる差」の 3 割だけ動かす（揺れを抑える）［仮定］。
            for(var 組=0;組<版.子を持つ.Length;組++){
                if(this.率の和[組]<=0||this.選ぶ和[組]<=0){ continue; }
                var 要る=this.率の和[組]*版.出生の倍率;
                版.子を持つ[組]=動かす(版.子を持つ[組],二人目からの目標(要る,this.引く分[組]),this.選ぶ和[組]);
            }
            for(var 欄=0;欄<版.第一子.Length;欄++){
                if(this.第一子の目標[欄]<=0||this.第一子の和[欄]<=0){ continue; }
                版.第一子[欄]=動かす(版.第一子[欄],this.第一子の目標[欄],this.第一子の和[欄]);
            }
        }
        Array.Clear(this.率の和);
        Array.Clear(this.選ぶ和);
        Array.Clear(this.引く分);
        Array.Clear(this.第一子の目標);
        Array.Clear(this.第一子の和);

        static int 動かす(int 定数,double 目標,double 今)=>Math.Clamp(定数+(int)Math.Round(0.3*決め方.倍になる差*Math.Log2(目標/今)),-定数の最高,定数の最高);
    }

    /// <summary>子を持つかの定数の大きさの上限［仮定］。妊娠しやすさだけでは目標に届かない欄で、定数が上がり続けるのを防ぐ。</summary>
    internal const int 定数の最高=10*決め方.一;
    /// <summary>2 人目からの出生の目標が、出生全体の目標に対して下回らない割合［仮定］。</summary>
    private const double 残りの最低=0.2;
    internal static double 二人目からの目標(double 全体,double 第一子)=>Math.Max(全体*残りの最低,全体-第一子);

    public void Update(in 身元 身元,in 暮らし 暮らし,in 出産 出産,in State State){
        if(!産む年齢(身元,(int)State.FixedTick,out var 番)){ return; }
        ref var 組=ref this.年齢ごと![番];
        var 間=(int)State.FixedTick-出産.最後の月>=動態の率.産む間;
        組.女++;
        if(暮らし.配偶==(byte)配偶.有配偶){
            組.有配偶++;
            if(間){ 組.産める.有配偶++; }
        }else if(間){
            組.産める.有配偶でない++;
        }
    }

    public void Update(in 市 市,in State State){
        var 版=決まり.版(市.版);
        this.伸び=1;
        if(!版.合わせる){ this.伸び=動態の率.出生の伸び(版.出生の流れ,(int)State.FixedTick); }
        for(var 番=0;番<this.年齢ごと!.Length;番++){
            ref var 組=ref this.年齢ごと[番];
            組.見込み=版.率.産む見込み(番,組.女,組.有配偶,組.産める);
        }
    }

    public void Update(Entity 人,ref 出産 出産,in 身元 身元,in 暮らし 暮らし,in 好み 好み,in EventWriter<生まれる> 知らせ,in State State){
        var 月=(int)State.FixedTick;
        if(!産む年齢(身元,月,out var 番)||月-出産.最後の月<動態の率.産む間){ return; }
        var 見込み=this.年齢ごと![番].見込み.有配偶でない;
        if(暮らし.配偶==(byte)配偶.有配偶){ 見込み=this.年齢ごと[番].見込み.有配偶; }
        var 乱数=決まり.くじ(this.種,用途.出産,身元.番号,月);
        if(this.選ぶ){
            var 率の見込み=見込み;
            見込み=this.選んで産む(人,出産,身元,暮らし,好み,番,月,見込み,ref 乱数,out var 期待,in State);
            if(暮らし.相手!=default){
                this.率の和![番/5]+=率の見込み;
                if(出産.子の数==0){
                    var 欄=第一子の欄(出産,身元,月);
                    var 目標=決まり.版(this.版).率.第一子[欄]*動態の率.目盛;
                    this.引く分![番/5]+=目標;
                    this.第一子の目標![欄]+=目標;
                    this.第一子の和![欄]+=期待;
                }else{
                    this.選ぶ和![番/5]+=期待;
                }
            }
        }
        if(乱数.整数(動態の率.目盛)>=見込み){ return; }
        出産.最後の月=月;
        出産.子の数++;
        知らせ.Send(new(人));
    }

    /// <summary>
    /// 夫婦が子を持つと決めた時だけ、体の条件（妊娠しやすさ）で産む［段 4］。夫婦の望む子の数（結婚の決まり.夫婦の望み）が、今の子の数より多い時に考える。
    /// 夫婦でない人の出生は、率の 2% だけとする［仮定。2010 年頃の全国の嫡出でない子の割合に近い値］。
    /// 夫婦だが別々に住んでいる人は、相手の望みが見えないので、率の版の見込みを使う［仮定］。
    /// </summary>
    /// <param name="期待">くじを引く前の、産む見込み（選ぶ割合 × 妊娠しやすさ）。下見の世界で定数を合わせるのに使う。</param>
    private readonly int 選んで産む(Entity 人,in 出産 出産,in 身元 身元,in 暮らし 暮らし,in 好み 好み,int 番,int 月,int 率の見込み,ref 乱数 乱数,out double 期待,in State State){
        期待=0;
        if(暮らし.相手==default&&暮らし.配偶==(byte)配偶.有配偶){
            期待=率の見込み;
            return 率の見込み;
        }
        if(暮らし.相手==default){
            var 値=(int)(決まり.版(this.版).率.出生[番]/12*夫婦でない人の割合*動態の率.目盛);
            期待=値;
            return 値;
        }
        var 相手=State.World.好みを読む(暮らし.相手);
        var 望み=結婚の決まり.夫婦の望み(好み.子の希望,相手.子の希望)-出産.子の数;
        if(望み<=0){ return 0; }
        // 家族を重く見る夫婦ほど、子を持つ側へ寄る［Values：価値観は見込みの重みだけに効く］。
        var 家族=(State.World.価値観を読む(人).家族+State.World.価値観を読む(暮らし.相手).家族)/4;
        var 版=決まり.版(this.版);
        var 定数=版.子を持つ[番/5];
        if(出産.子の数==0){ 定数=版.第一子[第一子の欄(出産,身元,月)]; }
        Span<int>見込み=[望み*決め方.一+定数+家族,0];
        Span<bool>できる=[true,true];
        // 選ぶ割合が、流れの分だけ増えるか減るように、見込みを動かす。妊娠しやすさは体の条件なので動かさない。
        var 割合=1/(1+Math.Pow(2,-(double)見込み[0]/決め方.倍になる差));
        if(this.伸び!=1){
            割合=Math.Min(選ぶ最高,割合*this.伸び);
            見込み[0]=(int)Math.Round(Math.Log2(割合/(1-割合))*決め方.倍になる差);
        }
        期待=妊娠しやすさ[番/5]*割合;
        if(決め方.選ぶ(見込み,できる,ref 乱数,out _)!=0){ return 0; }
        return 妊娠しやすさ[番/5];
    }

    private static int 第一子の欄(in 出産 出産,in 身元 身元,int 月)=>動態の率.第一子の欄(身元.年齢(出産.結婚した月),月-出産.結婚した月);

    /// <summary>流れで動かした後の、子を持つ側を選ぶ割合の上限。</summary>
    private const double 選ぶ最高=0.99;
    /// <summary>夫婦でない人の出生の、率に対する割合［仮定］。</summary>
    internal const double 夫婦でない人の割合=0.02;

    /// <summary>子を望む夫婦が、1 か月に子を授かる割合（10 億分の 1）。母の年齢 5 歳ごと［仮定、体の制約］。</summary>
    internal static readonly int[]妊娠しやすさ=[100_000_000,120_000_000,110_000_000,90_000_000,60_000_000,25_000_000,4_000_000];

    private static bool 産む年齢(in 身元 身元,int 月,out int 番){
        番=身元.年齢(月)-動態の率.産む最低;
        return 身元.性==1&&番 is >=0 and <動態の率.産む幅;
    }
}

/// <summary>その月に亡くなる人を、年齢、性別、配偶関係の率で決める。</summary>
[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(産む人を決める))]
internal struct 亡くなる人を決める:ISystem {
    private ulong 種;
    private 動態の率? 率;
    /// <summary>［性］［年齢］。今月の見込み。毎月、始めの日からたった月数で計算し直す。</summary>
    private int[][]? 見込み;
    /// <summary>［性］［年齢 ÷ 5］［配偶関係］。今月の人数。毎月 0 から数え直す。</summary>
    private int[][][]? 人数;
    private double[][][]? 倍率;

    public void Update(in 市 市,in State State){
        this.種=市.種;
        var 版=決まり.版(市.版);
        this.率=版.率;
        this.見込み=版.率.死亡見込み(市.始めの年,(int)State.FixedTick,版.筋書き.寿命);
        this.人数??=[..this.率.配偶の死亡比.Select(static 性=>(int[][])[..性.Select(static _=>new int[4])])];
        foreach(var 組 in this.人数.SelectMany(static 性=>性)){ Array.Clear(組); }
    }

    public void Update(in 身元 身元,in 暮らし 暮らし,in State State){
        this.人数![身元.性][Math.Min(身元.年齢((int)State.FixedTick),動態の率.死亡の最高)/5][暮らし.配偶]++;
    }

    public void Update(in 市 市){
        this.倍率=[..this.率!.配偶の死亡比.Zip(this.人数!,static (比,数)=>(double[][])[..比.Zip(数,動態の率.配偶の倍率)])];
    }

    public void Update(Entity 人,in 身元 身元,in 暮らし 暮らし,in EventWriter<亡くなる> 知らせ,in State State){
        var 月=(int)State.FixedTick;
        var 齢=Math.Min(身元.年齢(月),動態の率.死亡の最高);
        var 見込み=(int)Math.Min(動態の率.目盛,this.見込み![身元.性][齢]*this.倍率![身元.性][齢/5][暮らし.配偶]);
        if(決まり.くじ(this.種,用途.死亡,身元.番号,月).整数(動態の率.目盛)<見込み){ 知らせ.Send(new(人)); }
    }
}

/// <summary>子を作り、母の家に入れる。転入は、写す家族をたどるので、まだ World に入っていない子が家につながる前に済ませる。</summary>
[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(転入の人を入れる))]
internal struct 生まれる人を家に入れる:ISystem {
    private Entity 市の印;
    private 市 市;

    public void Update(Entity 自分,in 市 市){
        this.市の印=自分;
        this.市=市;
    }

    public void Update(in 生まれる 知らせ,ref State State){
        var 月=(int)State.FixedTick;
        var 母=State.World.身元を読む(知らせ.母);
        var 母の暮らし=State.World.暮らしを読む(知らせ.母);
        var 家=State.World.家を読む(母の暮らし.家);
        身元 子=new(){ 番号=this.市.次の番号++,父=-1,母=母.番号,生まれた月=月 };
        // 生まれる子は、男の方が少し多い（女 100 人に男 105 人）。
        if(決まり.くじ(this.市.種,用途.子の性別,子.番号,月).整数(205)>=105){ 子.性=1; }
        遺伝 父の遺伝;
        if(母の暮らし.相手!=default){
            子.父=State.World.身元を読む(母の暮らし.相手).番号;
            父の遺伝=State.World.遺伝を読む(母の暮らし.相手);
        }else{
            父の遺伝=決まり.遺伝.いない親(this.市.種,母.番号);
        }
        暮らし 子の暮らし=new(){ 家=母の暮らし.家,次の人=家.先頭の人,配偶=(byte)配偶.未婚,役=(byte)子の役((役)母の暮らし.役) };
        var 遺伝=決まり.遺伝.子(父の遺伝,State.World.遺伝を読む(知らせ.母),new(this.市.種,用途.子の遺伝,(ulong)子.番号));
        乱数 好みのくじ=new(this.市.種,用途.好み,(ulong)子.番号);
        家.先頭の人=State.World.CreateDeferred(子,子の暮らし,new 出産{ 最後の月=出産.なし },遺伝,new 仕事{ 産業=人口.産業なし,始めた月=月 },new 学び{ 学歴=(byte)学歴.なし },default(理由),結婚の決まり.作る(子.性,ref 好みのくじ),default(交際),価値観の決まり.生まれた子(ref 好みのくじ));
        家.人数++;
        State.World.書く(母の暮らし.家,家);
        if(母の暮らし.役==(byte)役.ひとり){
            母の暮らし.役=(byte)役.ひとり親;
            State.World.書く(知らせ.母,母の暮らし);
        }
        if(!State.World.TryGetComponent(this.市.最後の記録,out 月の記録 記録)||記録.月!=月){ throw new InvalidOperationException("今月の記録がない"); }
        this.市.人口++;
        記録.出生++;
        記録.人口=this.市.人口;
        if(母の暮らし.配偶!=(byte)配偶.有配偶){ 記録.有配偶でない母の出生++; }
        if(子.父<0){ 記録.父の分からない出生++; }
        State.World.書く(this.市.最後の記録,記録);
        State.World.書く(this.市の印,this.市);
    }

    private static 役 子の役(役 母){
        return 母 switch{
            役.妻 or 役.ひとり親 or 役.ひとり=>役.子,
            役.非親族=>役.非親族,
            役.施設=>役.施設,
            _=>役.ほかの親族,
        };
    }
}

/// <summary>
/// 亡くなった人と、市の外へ出た人を家から外し、家系の記録を残す。入ってくる人の家も、ここで作る。
/// 生まれた子が World に入った後で動くように、次の区切りに置く。亡くなる人を先に扱うので、同じ月に亡くなる人は出ていかない。
/// </summary>
[SystemPhase(SystemPhase.PhysicsSimulation),RunsAfter(typeof(転入の夫婦を結ぶ))]
internal struct 亡くなった人を家から外す:ISystem {
    private readonly record struct 同居(Entity 印,身元 身元,暮らし 暮らし);

    private Entity 市の印;
    private 市 市;
    private List<同居>?残り;

    public void Update(Entity 自分,in 市 市){
        this.市の印=自分;
        this.市=市;
        this.残り??=[];
        this.去った??=[];
        this.去った.Clear();
        this.選ぶ=決まり.版(市.版).選ぶ;
        this.親の候補??=[..Enumerable.Range(0,動態の率.死亡の最高+1).Select(static _=>new List<(int,Entity)>())];
        foreach(var 一つ in this.親の候補){ 一つ.Clear(); }
    }

    private bool 選ぶ;
    /// <summary>［年齢］。子を迎えられる家の中心の人。夫婦は妻だけを入れる。毎月 0 から集め直す。</summary>
    private List<(int 番号,Entity 印)>[]?親の候補;

    public void Update(Entity 人,in 身元 身元,in 暮らし 暮らし,in State State){
        if(!this.選ぶ||暮らし.役==(byte)役.夫||!親の家の決まり.迎えられる((役)暮らし.役)){ return; }
        this.親の候補![Math.Clamp(身元.年齢((int)State.FixedTick),0,動態の率.死亡の最高)].Add((身元.番号,人));
    }

    /// <summary>
    /// この人が戻れる親を探す。親が分かっていれば、市の中の家の中心にいる時だけ、その親。
    /// 父も母も分からなければ（始めの日に結婚していた人や、転入して来る人）、年の差の合う人から選んで、親とする［仮定］。
    /// </summary>
    private readonly Entity 親を探す(in 身元 子,Entity 今の家,ref 乱数 乱数,ref State State){
        if(子.母>=0||子.父>=0){
            foreach(var 一つ in this.親の候補!){
                foreach(var (番号,印) in 一つ){
                    if((番号==子.母||番号==子.父)&&this.迎えられる(印,今の家,ref State)){ return 印; }
                }
            }
            return default;
        }
        var 年齢=子.年齢((int)State.FixedTick);
        for(var 回=0;回<20;回++){
            var 親の年齢=年齢+親の家の決まり.年の差の最低+乱数.整数(親の家の決まり.年の差の幅);
            if(親の年齢>動態の率.死亡の最高){ continue; }
            var 並び=this.親の候補![親の年齢];
            if(並び.Count==0){ continue; }
            var 印=並び[乱数.整数(並び.Count)].印;
            if(this.迎えられる(印,今の家,ref State)){ return 印; }
        }
        return default;
    }

    /// <summary>集めた後に、亡くなったり、出たり、結婚したりしていないかを、使う時にもう一度確かめる。</summary>
    private readonly bool 迎えられる(Entity 親,Entity 今の家,ref State State){
        if(this.去った!.Contains(親)){ return false; }
        var 暮らし=State.World.暮らしを読む(親);
        if(暮らし.家==今の家||!親の家の決まり.迎えられる((役)暮らし.役)||暮らし.相手!=default&&this.去った.Contains(暮らし.相手)){ return false; }
        return State.World.TryGetComponent(暮らし.家,out 家 家)&&!家.施設;
    }

    private HashSet<Entity>?去った;

    public void Update(in 亡くなる 知らせ,ref State State){
        this.去った!.Add(知らせ.人);
        this.外す(知らせ.人,false,ref State);
    }

    /// <summary>
    /// 出ていく人。世帯主、家にいる夫婦の片方、1 人だけの家の人、18 歳未満の子は、家ごと出る。ほかの人は 1 人で出る。
    /// 家ごと出る時は、人数分の 1 の割合でだけ出る。だれが選ばれても全員が出るので、こうすると出る人の合計が率に合う［推奨］。
    /// 同じ月に亡くなった人と、すでに家ごと出た人は、もう一度は扱わない。
    /// </summary>
    public void Update(in 出ていく 知らせ,ref State State){
        if(this.去った!.Contains(知らせ.人)){ return; }
        var 月=(int)State.FixedTick;
        var 暮らし=State.World.暮らしを読む(知らせ.人);
        var 家=State.World.家を読む(暮らし.家);
        if(暮らし.世帯主||暮らし.相手!=default||家.人数==1||家.施設||State.World.身元を読む(知らせ.人).年齢(月)<18){
            if(家.施設||!this.単位で移るか(知らせ.人,月,家.人数,ref State)){ return; }
            // 若い人から順に外す。途中で、子だけが残る形にならないようにする。
            List<(int 生まれ,Entity 印)>全員=[];
            for(var 印=家.先頭の人;印!=default;印=State.World.暮らしを読む(印).次の人){ 全員.Add((State.World.身元を読む(印).生まれた月,印)); }
            全員.Sort(static (甲,乙)=>乙.生まれ.CompareTo(甲.生まれ));
            foreach(var (_,印) in 全員){
                if(this.去った.Add(印)){ this.外す(印,true,ref State); }
            }
            return;
        }
        this.去った.Add(知らせ.人);
        this.外す(知らせ.人,true,ref State);
    }

    private readonly bool 単位で移るか(Entity 人,int 月,int 人数,ref State State)=>決まり.くじ(this.市.種,用途.移る単位,State.World.身元を読む(人).番号,月).整数(人数)==0;

    /// <summary>
    /// 選ばれた人の家族に似た家族が、市の外から入ってくる予定を作る。家族は、夫婦（またはひとり親か、ひとり）と、その 18 歳未満の子。
    /// 家族のだれが選ばれても全員が入るので、人数分の 1 の割合でだけ入れる。こうすると、入る人の合計が率に合う［推奨］。
    /// </summary>
    public void Update(in 入ってくる 知らせ,ref State State){
        var 月=(int)State.FixedTick;
        if(!State.World.TryGetComponent(this.市.最後の記録,out 月の記録 記録)||記録.月!=月){ throw new InvalidOperationException("今月の記録がない"); }
        if(this.去った!.Contains(知らせ.元の人)){ return; }
        this.家族??=[];
        if(!移る家族.集める(知らせ.元の人,月,this.家族,ref State)){
            記録.入れなかった転入++;
            State.World.書く(this.市.最後の記録,記録);
            return;
        }
        if(!this.単位で移るか(知らせ.元の人,月,this.家族.Count,ref State)){ return; }
        var 元の家=State.World.家を読む(State.World.暮らしを読む(知らせ.元の人).家);
        var 親=default(Entity);
        var 元の暮らし=State.World.暮らしを読む(this.家族[0]);
        if(this.選ぶ&&this.家族.Count==1&&独立の決まり.出られる((役)元の暮らし.役,(配偶)元の暮らし.配偶,元の暮らし.世帯主)){
            // 元の人の親ではなく、似た年の差の人を親にする。
            var 乱数=決まり.くじ(this.市.種,用途.親の家,State.World.身元を読む(this.家族[0]).番号,月);
            親=this.親を探す(State.World.身元を読む(this.家族[0]) with{ 父=-1,母=-1 },default,ref 乱数,ref State);
        }
        this.市.最後の新しい家=State.World.CreateDeferred(new 家{ 番号=-1,町=元の家.町,前の家=this.市.最後の新しい家 },new 財布(),new 転入の予定{ 元の人=this.家族[0],親=親 });
        State.World.書く(this.市の印,this.市);
    }

    private List<Entity>?家族;

    /// <summary>
    /// 結婚した 2 人が一緒に住む。片方が、夫婦のいない家の世帯主なら、もう片方がその家に入る。そうでなければ、2 人で新しい家を作る［仮定］。
    /// </summary>
    public void Update(in 結婚する 知らせ,ref State State){
        if(this.去った!.Contains(知らせ.甲)||this.去った.Contains(知らせ.乙)){ return; }
        var 月=(int)State.FixedTick;
        var 甲=State.World.暮らしを読む(知らせ.甲);
        var 乙=State.World.暮らしを読む(知らせ.乙);
        if(甲.相手!=default||乙.相手!=default||甲.配偶==(byte)配偶.有配偶||乙.配偶==(byte)配偶.有配偶){ return; }
        var 記録=State.World.月の記録を読む(this.市.最後の記録);
        // 今月、親の再婚で新しい家へ移った子の家は、まだ読めない。その時は結婚しない。
        if(!State.World.TryGetComponent(甲.家,out 家 甲の家)||!State.World.TryGetComponent(乙.家,out 家 乙の家)){
            記録.住めなかった結婚++;
            State.World.書く(this.市.最後の記録,記録);
            return;
        }
        if(甲の家.施設||乙の家.施設){ return; }
        var (残る,動く)=(default(Entity),default(Entity));
        if(甲.世帯主&&!夫婦がいる(甲.家,ref State)){
            (残る,動く)=(知らせ.甲,知らせ.乙);
        }else if(乙.世帯主&&!夫婦がいる(乙.家,ref State)){
            (残る,動く)=(知らせ.乙,知らせ.甲);
        }
        // 家を出る人は、同じ家の、夫か妻のいない自分の子を連れて移る。後におとなが残らない家は作らない。
        List<Entity>甲の子=[];
        List<Entity>乙の子=[];
        if(残る!=知らせ.甲){ 連れていく子(知らせ.甲,甲の子,ref State); }
        if(残る!=知らせ.乙){ 連れていく子(知らせ.乙,乙の子,ref State); }
        if(残る!=知らせ.甲&&おとなが残らない(知らせ.甲,甲の子,月,ref State)||残る!=知らせ.乙&&おとなが残らない(知らせ.乙,乙の子,月,ref State)){
            記録.住めなかった結婚++;
            State.World.書く(this.市.最後の記録,記録);
            return;
        }
        if(残る!=default){
            List<Entity>子=[..甲の子,..乙の子];
            foreach(var 一人 in 子){ this.家から出す(一人,配偶.死別,ref State); }
            var 財布=this.家から出す(動く,配偶.死別,ref State);
            var 残る人=State.World.暮らしを読む(残る);
            var 家=State.World.家を読む(残る人.家);
            // 残る人の家族の立場を、新しい夫婦から見た形に直す。
            var 残る身元=State.World.身元を読む(残る);
            for(var 印=家.先頭の人;印!=default;){
                var 一人=State.World.暮らしを読む(印);
                if(印!=残る){
                    var 身元=State.World.身元を読む(印);
                    var 立場=(役)一人.役;
                    if(立場==役.子&&身元.父!=残る身元.番号&&身元.母!=残る身元.番号){ 立場=役.ほかの親族; }
                    if(立場==役.ひとり親){ 立場=役.親; }
                    if(立場==役.きょうだい){ 立場=役.ほかの親族; }
                    一人.役=(byte)立場;
                    State.World.書く(印,一人);
                }
                印=一人.次の人;
            }
            残る人=State.World.暮らしを読む(残る);
            var 動く人=State.World.暮らしを読む(動く);
            var 動く身元=State.World.身元を読む(動く);
            動く人=動く人 with{ 家=残る人.家,次の人=家.先頭の人,相手=残る,配偶=(byte)配偶.有配偶,役=(byte)((int)役.夫+動く身元.性),世帯主=false,別居=false };
            残る人=残る人 with{ 相手=動く,配偶=(byte)配偶.有配偶,役=(byte)((int)役.夫+残る身元.性),別居=false };
            家.先頭の人=動く;
            家.人数++;
            子をつなぐ(子,残る人.家,ref 家,ref State);
            State.World.書く(残る,残る人);
            State.World.書く(動く,動く人);
            State.World.書く(残る人.家,家);
            var 家の財布=State.World.財布を読む(残る人.家);
            State.World.書く(残る人.家,new 財布{ 残高=家の財布.残高+財布.残高,借り入れ=家の財布.借り入れ+財布.借り入れ });
        }else{
            foreach(var 一人 in 甲の子){ this.家から出す(一人,配偶.死別,ref State); }
            foreach(var 一人 in 乙の子){ this.家から出す(一人,配偶.死別,ref State); }
            var 甲の財布=this.家から出す(知らせ.甲,配偶.死別,ref State);
            var 乙の財布=this.家から出す(知らせ.乙,配偶.死別,ref State);
            var 甲の身元=State.World.身元を読む(知らせ.甲);
            var 乙の身元=State.World.身元を読む(知らせ.乙);
            List<Entity>子=[..甲の子,..乙の子];
            var 新しい家=State.World.CreateDeferred(new 家{ 番号=-1,人数=2+子.Count,先頭の人=知らせ.甲,町=甲の家.町,前の家=this.市.最後の新しい家 },new 財布{ 残高=甲の財布.残高+乙の財布.残高,借り入れ=甲の財布.借り入れ+乙の財布.借り入れ });
            this.市.最後の新しい家=新しい家;
            // 世帯主は、収入の多い方とする［仮定］。
            var 甲が主=State.World.仕事を読む(知らせ.甲).月の収入>=State.World.仕事を読む(知らせ.乙).月の収入;
            State.World.書く(知らせ.甲,new 暮らし{ 家=新しい家,次の人=知らせ.乙,相手=知らせ.乙,配偶=(byte)配偶.有配偶,役=(byte)((int)役.夫+甲の身元.性),世帯主=甲が主 });
            var 続き=default(Entity);
            foreach(var 一人 in 子){
                State.World.書く(一人,State.World.暮らしを読む(一人) with{ 家=新しい家,次の人=続き,役=(byte)役.子,世帯主=false });
                続き=一人;
            }
            State.World.書く(知らせ.乙,new 暮らし{ 家=新しい家,次の人=続き,相手=知らせ.甲,配偶=(byte)配偶.有配偶,役=(byte)((int)役.夫+乙の身元.性),世帯主=!甲が主 });
        }
        foreach(var 一人 in (ReadOnlySpan<Entity>)[知らせ.甲,知らせ.乙]){ State.World.書く(一人,State.World.出産を読む(一人) with{ 結婚した月=月 }); }
        // 結婚したら、アプリと相談所をやめる。
        foreach(var 一人 in (ReadOnlySpan<Entity>)[知らせ.甲,知らせ.乙]){ State.World.書く(一人,State.World.好みを読む(一人) with{ 使う場=(byte)(State.World.好みを読む(一人).使う場&アプリの決まり.経験の印),出会った場=(byte)(知らせ.場+1) }); }
        this.仕事を離れるか(知らせ.甲,月,ref State,ref 記録);
        this.仕事を離れるか(知らせ.乙,月,ref State,ref 記録);
        記録.結婚++;
        if(知らせ.場==(byte)場.アプリ){ 記録.アプリで結婚++; }
        State.World.書く(this.市.最後の記録,記録);
        State.World.書く(this.市の印,this.市);
    }

    /// <summary>結婚した人が、仕事を離れて家にいる側へ移るか。割合は、始めの日の住民から決める（暮らしの決まり.結婚で離れる）。</summary>
    private readonly void 仕事を離れるか(Entity 人,int 月,ref State State,ref 月の記録 記録){
        var 仕事=State.World.仕事を読む(人);
        if(仕事.状態 is not((byte)仕事の状態.働く or (byte)仕事の状態.探す)){ return; }
        var 身元=State.World.身元を読む(人);
        var くじ=決まり.くじ(this.市.種,用途.結婚の後の仕事,身元.番号,月);
        if(!決まり.版(this.市.版).暮らし.結婚で離れる(身元.性,身元.年齢(月),ref くじ)){ return; }
        if(仕事.状態==(byte)仕事の状態.働く){
            仕事.最後の収入=仕事.月の収入;
            記録.辞めた++;
        }
        仕事.月の収入=0;
        仕事.状態=(byte)仕事の状態.家にいる;
        仕事.始めた月=月;
        State.World.書く(人,仕事);
    }

    private static void 連れていく子(Entity 親,List<Entity>結果,ref State State){
        var 番号=State.World.身元を読む(親).番号;
        for(var 印=State.World.家を読む(State.World.暮らしを読む(親).家).先頭の人;印!=default;){
            var 暮らし=State.World.暮らしを読む(印);
            var 身元=State.World.身元を読む(印);
            if((身元.父==番号||身元.母==番号)&&暮らし.相手==default&&(暮らし.役==(byte)役.子||身元.年齢((int)State.FixedTick)<18)){ 結果.Add(印); }
            印=暮らし.次の人;
        }
    }

    private static bool おとなが残らない(Entity 出る人,List<Entity>子,int 月,ref State State){
        var だれか残る=false;
        for(var 印=State.World.家を読む(State.World.暮らしを読む(出る人).家).先頭の人;印!=default;印=State.World.暮らしを読む(印).次の人){
            if(印==出る人||子.Contains(印)){ continue; }
            if(State.World.身元を読む(印).年齢(月)>=18){ return false; }
            だれか残る=true;
        }
        return だれか残る;
    }

    /// <summary>連れてきた子を、家の鎖の先頭に足す。</summary>
    private static void 子をつなぐ(List<Entity>子,Entity 家の印,ref 家 家,ref State State){
        foreach(var 印 in 子){
            State.World.書く(印,State.World.暮らしを読む(印) with{ 家=家の印,次の人=家.先頭の人,役=(byte)役.子,世帯主=false });
            家.先頭の人=印;
            家.人数++;
        }
    }

    /// <summary>離婚して、この人が 1 人の新しい家へ出る。子は、もう片方と残る。家のお金の半分を持って出る［仮定］。</summary>
    public void Update(in 別れる 知らせ,ref State State){
        if(this.去った!.Contains(知らせ.人)){ return; }
        var 出る=知らせ.人;
        var 暮らし=State.World.暮らしを読む(出る);
        if(暮らし.相手==default||this.去った.Contains(暮らし.相手)){ return; }
        // 出ると親のいない子が残るなら、相手が出る。どちらが出ても残るなら、まだ表せないので離婚しない［仮定］。
        if(親のいない子が残る(出る,ref State)){
            出る=暮らし.相手;
            if(親のいない子が残る(出る,ref State)){ return; }
            暮らし=State.World.暮らしを読む(出る);
        }
        var 家=State.World.家を読む(暮らし.家);
        if(家.施設){ return; }
        var 財布=State.World.財布を読む(暮らし.家);
        var 半分=財布.残高/2;
        State.World.書く(暮らし.家,財布 with{ 残高=財布.残高-半分 });
        var 身元=State.World.身元を読む(出る);
        var 乱数=決まり.くじ(this.市.種,用途.親の家,身元.番号,(int)State.FixedTick);
        var 親=default(Entity);
        if(乱数.整数(動態の率.目盛)<決まり.版(this.市.版).戻る割合[親の家の決まり.組(身元.年齢((int)State.FixedTick))]*動態の率.目盛){ 親=this.親を探す(身元,暮らし.家,ref 乱数,ref State); }
        this.家から出す(出る,配偶.離別,ref State);
        var 記録=State.World.月の記録を読む(this.市.最後の記録);
        記録.離婚++;
        if(親!=default){
            var 親の家=State.World.暮らしを読む(親).家;
            State.World.書く(出る,親の家へ.入れる(出る,身元,配偶.離別,親,ref State));
            var 親の財布=State.World.財布を読む(親の家);
            State.World.書く(親の家,親の財布 with{ 残高=親の財布.残高+半分 });
            記録.離婚して戻った++;
            State.World.書く(this.市.最後の記録,記録);
            return;
        }
        var 新しい家=State.World.CreateDeferred(new 家{ 番号=-1,人数=1,先頭の人=出る,町=家.町,前の家=this.市.最後の新しい家 },new 財布{ 残高=半分 });
        this.市.最後の新しい家=新しい家;
        State.World.書く(出る,new 暮らし{ 家=新しい家,配偶=(byte)配偶.離別,役=(byte)役.ひとり,世帯主=true });
        State.World.書く(this.市.最後の記録,記録);
        State.World.書く(this.市の印,this.市);
    }

    /// <summary>
    /// 親の家を出て、1 人の新しい家を作る。同じ月に結婚した人や、家にいる自分の子がいる人は出ない［仮定］。
    /// 家のお金から、1 人分までで、半年分の収入を持って出る［仮定］。
    /// </summary>
    public void Update(in 独立する 知らせ,ref State State){
        if(this.去った!.Contains(知らせ.人)){ return; }
        var 暮らし=State.World.暮らしを読む(知らせ.人);
        // 今月、本人か親の結婚でできた家は、まだ読めない。その時は出ない。
        if(!State.World.TryGetComponent(暮らし.家,out 家 家)){ return; }
        if(家.施設||暮らし.相手!=default||!独立の決まり.出られる((役)暮らし.役,(配偶)暮らし.配偶,暮らし.世帯主)){ return; }
        List<Entity>子=[];
        連れていく子(知らせ.人,子,ref State);
        if(子.Count>0){ return; }
        var 財布=State.World.財布を読む(暮らし.家);
        var 持つ=Math.Clamp(財布.残高/家.人数,0,State.World.仕事を読む(知らせ.人).月の収入*6L);
        State.World.書く(暮らし.家,財布 with{ 残高=財布.残高-持つ });
        this.家から出す(知らせ.人,配偶.死別,ref State);
        var 新しい家=State.World.CreateDeferred(new 家{ 番号=-1,人数=1,先頭の人=知らせ.人,町=家.町,前の家=this.市.最後の新しい家 },new 財布{ 残高=持つ });
        this.市.最後の新しい家=新しい家;
        State.World.書く(知らせ.人,new 暮らし{ 家=新しい家,配偶=暮らし.配偶,役=(byte)役.ひとり,世帯主=true });
        var 記録=State.World.月の記録を読む(this.市.最後の記録);
        記録.独立++;
        State.World.書く(this.市.最後の記録,記録);
        State.World.書く(this.市の印,this.市);
    }

    /// <summary>家を出て、施設に入る。後に 18 歳未満だけが残る時は入らない［仮定］。家のお金から、1 人分を持って出る［仮定］。</summary>
    public void Update(in 施設に入る 知らせ,ref State State){
        if(this.去った!.Contains(知らせ.人)){ return; }
        var 暮らし=State.World.暮らしを読む(知らせ.人);
        // 今月、だれかの結婚でできた家は、まだ読めない。その時は入らない。
        if(暮らし.相手!=default||!State.World.TryGetComponent(暮らし.家,out 家 家)||家.施設){ return; }
        if(おとなが残らない(知らせ.人,[],(int)State.FixedTick,ref State)){ return; }
        var 財布=State.World.財布を読む(暮らし.家);
        if(家.人数>1){
            var 持つ=Math.Max(0,財布.残高/家.人数);
            State.World.書く(暮らし.家,財布 with{ 残高=財布.残高-持つ });
            財布=new(){ 残高=持つ };
        }
        this.家から出す(知らせ.人,配偶.死別,ref State);
        var 新しい家=State.World.CreateDeferred(new 家{ 番号=-1,人数=1,先頭の人=知らせ.人,町=家.町,施設=true,前の家=this.市.最後の新しい家 },財布);
        this.市.最後の新しい家=新しい家;
        State.World.書く(知らせ.人,new 暮らし{ 家=新しい家,配偶=暮らし.配偶,役=(byte)役.施設,別居=暮らし.別居 });
        var 記録=State.World.月の記録を読む(this.市.最後の記録);
        記録.施設に入った人++;
        State.World.書く(this.市.最後の記録,記録);
        State.World.書く(this.市の印,this.市);
    }

    /// <summary>この人が家を出ると、家に「子」の立場で、親がだれも残らない人ができるか。</summary>
    private static bool 親のいない子が残る(Entity 出る人,ref State State){
        var 家=State.World.家を読む(State.World.暮らしを読む(出る人).家);
        Span<int>残る番号=stackalloc int[Math.Max(1,家.人数)];
        var 数=0;
        for(var 印=家.先頭の人;印!=default;){
            var 一人=State.World.暮らしを読む(印);
            if(印!=出る人&&数<残る番号.Length){ 残る番号[数++]=State.World.身元を読む(印).番号; }
            印=一人.次の人;
        }
        残る番号=残る番号[..数];
        for(var 印=家.先頭の人;印!=default;){
            var 一人=State.World.暮らしを読む(印);
            if(印!=出る人&&一人.役==(byte)役.子){
                var 身元=State.World.身元を読む(印);
                if(!残る番号.Contains(身元.父)&&!残る番号.Contains(身元.母)){ return true; }
            }
            印=一人.次の人;
        }
        return false;
    }

    private static bool 夫婦がいる(Entity 家の印,ref State State){
        for(var 印=State.World.家を読む(家の印).先頭の人;印!=default;){
            var 一人=State.World.暮らしを読む(印);
            if(一人.相手!=default){ return true; }
            印=一人.次の人;
        }
        return false;
    }

    private void 外す(Entity 人,bool 転出,ref State State){
        var 月=(int)State.FixedTick;
        var 身元=State.World.身元を読む(人);
        if(!State.World.TryGetComponent(this.市.最後の記録,out 月の記録 記録)||記録.月!=月){ throw new InvalidOperationException("今月の記録がない"); }
        // 家ごと出る時は、残高も持って出る。亡くなって引き継ぐ人が市の中に見つからない残高も、市の外へ出たとする［仮定］。
        var 財布=this.家から出す(人,配偶.死別,ref State);
        this.市.外+=財布.残高-財布.借り入れ;
        if(!転出){ 記録.相続先のない残高+=財布.残高-財布.借り入れ; }
        this.市.人口--;
        this.市.最後の故人=State.World.CreateDeferred(new 故人{ 身元=身元,亡くなった月=月,転出=転出,前=this.市.最後の故人 });
        if(転出){
            記録.転出++;
        }else{
            記録.死亡++;
        }
        記録.人口=this.市.人口;
        State.World.書く(this.市.最後の記録,記録);
        State.World.書く(this.市の印,this.市);
        State.World.DestroyDeferred(人,ref State);
    }

    /// <summary>
    /// 人を今の家から外し、残った人の立場を決め直す。家にいた相手の配偶関係は、渡した値にする（亡くなれば死別、離婚なら離別）。
    /// 家が空になれば、その家の財布を返す（家の財布は 0 にする）。空にならなければ、空の財布を返す。
    /// </summary>
    private 財布 家から出す(Entity 人,配偶 相手の配偶,ref State State){
        var 月=(int)State.FixedTick;
        var 身元=State.World.身元を読む(人);
        var 暮らし=State.World.暮らしを読む(人);
        var 家=State.World.家を読む(暮らし.家);
        this.残り!.Clear();
        for(var 印=家.先頭の人;印!=default;){
            var 一人=State.World.暮らしを読む(印);
            if(印!=人){ this.残り.Add(new(印,State.World.身元を読む(印),一人)); }
            印=一人.次の人;
        }
        家.人数--;
        if(this.残り.Count!=家.人数){ throw new InvalidOperationException($"家 {家.番号} の人数が合わない"); }
        if(家.人数>0){
            // 結婚で生まれた、親の片方とその相手の家で、実の親が出ると、残った子に親がいなくなる。その子は「ほかの親族」とする［仮定］。
            // 立場を決め直す前に変えるので、残った相手は「ひとり親」にならない。
            for(var 番=0;番<this.残り.Count;番++){
                var 一人=this.残り[番];
                if(一人.暮らし.役!=(byte)役.子){ continue; }
                var 親がいる=false;
                foreach(var 別 in this.残り){ 親がいる|=別.身元.番号==一人.身元.父||別.身元.番号==一人.身元.母; }
                if(!親がいる){ this.残り[番]=一人 with{ 暮らし=一人.暮らし with{ 役=(byte)役.ほかの親族 } }; }
            }
            this.家を整える(身元,暮らし,ref 家,月,相手の配偶);
            家.先頭の人=this.残り[0].印;
            for(var 番=0;番<this.残り.Count;番++){
                var 一人=this.残り[番].暮らし;
                一人.次の人=default;
                if(番+1<this.残り.Count){ 一人.次の人=this.残り[番+1].印; }
                State.World.書く(this.残り[番].印,一人);
            }
            State.World.書く(暮らし.家,家);
            return default;
        }
        var 財布=State.World.財布を読む(暮らし.家);
        if(家.番号>=0){
            State.World.DestroyDeferred(暮らし.家,ref State);
        }else{
            // 後からできた家は、つながりを切らないように、空のまま残す。
            家.先頭の人=default;
            State.World.書く(暮らし.家,家);
            State.World.書く(暮らし.家,new 財布());
        }
        return 財布;
    }

    /// <summary>残った人の、配偶関係、世帯主、立場を決め直す。</summary>
    private void 家を整える(in 身元 故人,in 暮らし 前,ref 家 家,int 月,配偶 相手の配偶){
        var 相手=-1;
        var 最年長=0;
        for(var 番=0;番<this.残り!.Count;番++){
            var 一人=this.残り[番];
            if(一人.印==前.相手){ 相手=番; }
            if(一人.身元.生まれた月<this.残り[最年長].身元.生まれた月){ 最年長=番; }
        }
        if(相手>=0){ this.変える(相手,値=>値 with{ 相手=default,配偶=(byte)相手の配偶 }); }
        if(!家.施設&&this.残り[最年長].身元.年齢(月)<18){
            // 引き取る親族は、まだ住民の中から探せない。
            家.施設=true;
            this.市.子だけになった家++;
            this.全員の役(役.施設);
            for(var 番=0;番<this.残り.Count;番++){ this.変える(番,static 値=>値 with{ 世帯主=false }); }
            return;
        }
        if(家.施設){ return; }
        if(前.世帯主){
            var 次=最年長;
            if(相手>=0){ 次=相手; }
            this.変える(次,static 値=>値 with{ 世帯主=true });
        }
        if(this.残り.Count==1){
            this.全員の役(役.ひとり);
            return;
        }
        var 立場=(役)前.役;
        if(立場 is 役.夫 or 役.妻){
            this.夫婦の片方がいなくなった(相手);
        }else if(立場==役.ひとり親){
            // 子だけが残った家は、きょうだいの家になる。
            for(var 番=0;番<this.残り.Count;番++){
                if(this.残り[番].暮らし.役==(byte)役.子){ this.変える(番,static 値=>値 with{ 役=(byte)役.きょうだい }); }
            }
        }else if(this.残り.Count(static 一人=>一人.暮らし.役==(byte)役.子)==0){
            // 子が先に亡くなり、ひとり親とほかの人が残った家。
            for(var 番=0;番<this.残り.Count;番++){
                if(this.残り[番].暮らし.役==(byte)役.ひとり親){ this.変える(番,static 値=>値 with{ 役=(byte)役.ほかの親族 }); }
            }
        }
    }

    private void 夫婦の片方がいなくなった(int 相手){
        if(相手<0){ throw new InvalidOperationException("夫か妻なのに、相手が家にいない"); }
        // 同居の親が夫婦でそろっていれば、親の夫婦が家の中心になる。
        var 親=this.残り!.FindIndex(static 一人=>一人.暮らし.役==(byte)役.親&&一人.暮らし.相手!=default);
        if(親>=0){
            var 親の印=this.残り[親].暮らし.相手;
            var 親の相手=this.残り.FindIndex(一人=>一人.印==親の印);
            var (甲,乙)=(this.残り[親].身元,this.残り[親の相手].身元);
            for(var 番=0;番<this.残り.Count;番++){
                var 一人=this.残り[番];
                var 次=(役)一人.暮らし.役;
                if(番==親||番==親の相手){
                    次=(役)((int)役.夫+一人.身元.性);
                }else if(次==役.非親族){
                    次=役.非親族;
                }else if(甲.番号==一人.身元.父||甲.番号==一人.身元.母||乙.番号==一人.身元.父||乙.番号==一人.身元.母){
                    次=役.子;
                }else{
                    次=役.ほかの親族;
                }
                this.変える(番,値=>値 with{ 役=(byte)次 });
            }
            return;
        }
        var 子がいる=this.残り.Exists(static 一人=>一人.暮らし.役==(byte)役.子);
        var ひとり親=this.残り.FindIndex(static 一人=>一人.暮らし.役==(byte)役.親);
        if(!子がいる&&ひとり親>=0&&(this.残り[相手].身元.父==this.残り[ひとり親].身元.番号||this.残り[相手].身元.母==this.残り[ひとり親].身元.番号)){
            // 残った人が、実の親と 2 人で暮らす形になる。
            this.変える(相手,static 値=>値 with{ 役=(byte)役.子 });
            this.変える(ひとり親,static 値=>値 with{ 役=(byte)役.ひとり親 });
            return;
        }
        var 残った人の役=役.ほかの親族;
        if(子がいる){ 残った人の役=役.ひとり親; }
        this.変える(相手,値=>値 with{ 役=(byte)残った人の役 });
    }

    private void 全員の役(役 役){
        for(var 番=0;番<this.残り!.Count;番++){ this.変える(番,値=>値 with{ 役=(byte)役 }); }
    }

    private void 変える(int 番,Func<暮らし,暮らし>直す)=>this.残り![番]=this.残り[番] with{ 暮らし=直す(this.残り[番].暮らし) };
}

/// <summary>
/// 市の外との出入りを、年齢と性別の純移動率で決める［比べる基準の版。理由から決める版は後の段］。
/// 出ていく人は家から外し、入ってくる人は 1 人の新しい家を作る。
/// </summary>
[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(亡くなる人を決める))]
internal struct 移る人を決める:ISystem {
    private ulong 種;
    private 版? 版;
    /// <summary>［性］［年齢］［0 が独身、1 が結婚したことのある人］。今月の人数。毎月 0 から数え直す。</summary>
    private int[][][]? 人数;
    /// <summary>同じ並びの、1 か月の純移動の率（10 億分の 1）。</summary>
    private int[][][]? 見込み;

    public void Update(in 市 市){
        this.種=市.種;
        this.版=決まり.版(市.版);
        this.人数??=[..Enumerable.Range(0,2).Select(static _=>(int[][])[..Enumerable.Range(0,動態の率.死亡の最高+1).Select(static _=>new int[2])])];
        foreach(var 組 in this.人数.SelectMany(static 性=>性)){ Array.Clear(組); }
    }

    public void Update(in 身元 身元,in 暮らし 暮らし,in State State){
        this.人数![身元.性][年齢((int)State.FixedTick,身元)][Convert.ToInt32(暮らし.配偶!=(byte)配偶.未婚)]++;
    }

    public void Update(in 市 市,in State State){
        var (率,純移動)=(this.版!.率,this.版.純移動);
        this.見込み=[..this.人数!.Select((性の数,性)=>(int[][])[..性の数.Select((数,齢)=>{
            var (独身,結婚した)=動態の率.移動の率((double)純移動[性][齢]/動態の率.目盛,率.移動の差[性][齢],数[0],数[1]);
            return (int[])[(int)Math.Round(独身*動態の率.目盛),(int)Math.Round(結婚した*動態の率.目盛)];
        })])];
    }

    public void Update(Entity 人,in 身元 身元,in 暮らし 暮らし,in EventWriter<出ていく> 出る,in EventWriter<入ってくる> 入る,in State State){
        var 月=(int)State.FixedTick;
        var 見込み=this.見込み![身元.性][年齢(月,身元)][Convert.ToInt32(暮らし.配偶!=(byte)配偶.未婚)];
        if(見込み==0){ return; }
        var 値=決まり.くじ(this.種,用途.移る,身元.番号,月).整数(動態の率.目盛);
        if(値>=Math.Abs(見込み)){ return; }
        if(見込み<0){
            出る.Send(new(人));
        }else{
            入る.Send(new(人));
        }
    }

    private static int 年齢(int 月,in 身元 身元)=>Math.Clamp(身元.年齢(月),0,動態の率.死亡の最高);
}

/// <summary>親の家に、子として入る。</summary>
internal static class 親の家へ {
    /// <summary>
    /// 人を親の家の鎖の先頭に足し、その人の新しい暮らしを返す。1 人で暮らしていた親は、ひとり親になる。
    /// 父も母も分からなければ、この親と、その相手を、父と母として書く。まだ実体のない人（転入）の身元は、呼ぶ側で書く。
    /// </summary>
    internal static 暮らし 入れる(Entity 人,in 身元 身元,配偶 配偶,Entity 親,ref State State){
        State.World.書く(人,親を書く(身元,親,ref State));
        return 席を作る(人,配偶,親,ref State);
    }

    internal static 身元 親を書く(身元 身元,Entity 親,ref State State){
        if(身元.父>=0||身元.母>=0){ return 身元; }
        foreach(var 印 in (ReadOnlySpan<Entity>)[親,State.World.暮らしを読む(親).相手]){
            if(印==default){ continue; }
            var 一人=State.World.身元を読む(印);
            // 再婚などで年の差の合わない相手は、親としない。
            if(印!=親&&!あり得ない物.親になれる(一人.性,(身元.生まれた月-一人.生まれた月)/12,0)){ continue; }
            if(一人.性==0){
                身元.父=一人.番号;
            }else{
                身元.母=一人.番号;
            }
        }
        return 身元;
    }

    internal static 暮らし 席を作る(Entity 人,配偶 配偶,Entity 親,ref State State){
        var 親の暮らし=State.World.暮らしを読む(親);
        var 家=State.World.家を読む(親の暮らし.家);
        if(親の暮らし.役==(byte)役.ひとり){ State.World.書く(親,親の暮らし with{ 役=(byte)役.ひとり親 }); }
        暮らし 暮らし=new(){ 家=親の暮らし.家,次の人=家.先頭の人,役=(byte)役.子,配偶=(byte)配偶 };
        家.先頭の人=人;
        家.人数++;
        State.World.書く(親の暮らし.家,家);
        return 暮らし;
    }
}

/// <summary>一緒に市へ入ってくる人のまとまり。</summary>
internal static class 移る家族 {
    /// <summary>
    /// この人と一緒に移る人を集める。先頭は大人で、家にいる相手がいれば 2 番目に来る。残りは、その 18 歳未満の子。
    /// 18 歳未満の人は、親の家族として集める。親が家にいなければ、集められない。
    /// </summary>
    internal static bool 集める(Entity 人,int 月,List<Entity>結果,ref State State){
        結果.Clear();
        var 身元=State.World.身元を読む(人);
        var 暮らし=State.World.暮らしを読む(人);
        var 家=State.World.家を読む(暮らし.家);
        if(身元.年齢(月)<18&&暮らし.相手==default){
            var 親=default(Entity);
            for(var 印=家.先頭の人;印!=default&&!家.施設;印=State.World.暮らしを読む(印).次の人){
                var 一人=State.World.身元を読む(印);
                if((一人.番号==身元.父||一人.番号==身元.母)&&一人.年齢(月)>=18){ 親=印; }
            }
            if(親==default){ return false; }
            人=親;
            身元=State.World.身元を読む(人);
            暮らし=State.World.暮らしを読む(人);
        }
        結果.Add(人);
        if(家.施設){ return true; }
        var 相手の番号=身元.番号;
        if(暮らし.相手!=default){
            結果.Add(暮らし.相手);
            相手の番号=State.World.身元を読む(暮らし.相手).番号;
        }
        for(var 印=家.先頭の人;印!=default;){
            var 一人=State.World.身元を読む(印);
            var 一人の暮らし=State.World.暮らしを読む(印);
            var 子=一人.父==身元.番号||一人.母==身元.番号||一人.父==相手の番号||一人.母==相手の番号;
            if(子&&一人.年齢(月)<18&&一人の暮らし.相手==default){ 結果.Add(印); }
            印=一人の暮らし.次の人;
        }
        return true;
    }
}

/// <summary>
/// 前の月に決まった転入の予定から、元の家族を写して人を作り、新しい家に入れる。年齢、性、配偶関係、学歴、産んだ子の数は同じにする。
/// 遺伝、好み、価値観は新しく引く。働く人は、これから仕事を探す［仮定］。
/// </summary>
[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(暮らしを決める))]
internal struct 転入の人を入れる:ISystem {
    private Entity 市の印;
    private 市 市;
    private List<Entity>?元の家族;

    public void Update(Entity 自分,in 市 市){
        this.市の印=自分;
        this.市=市;
    }

    public void Update(Entity 印,ref 家 家,ref 転入の予定 予定,ref State State){
        if(予定.済み){ return; }
        予定.済み=true;
        var 月=(int)State.FixedTick;
        var 記録=State.World.月の記録を読む(this.市.最後の記録);
        this.元の家族??=[];
        // 予定を作った後に、写す人が亡くなるか出ていったら、入れない。家は空のまま残す。
        if(!State.World.TryGetComponent(予定.元の人,out 身元 代表)||!移る家族.集める(予定.元の人,月,this.元の家族,ref State)){
            記録.入れなかった転入++;
            State.World.書く(this.市.最後の記録,記録);
            return;
        }
        var 夫婦=State.World.暮らしを読む(予定.元の人).相手!=default;
        if(夫婦||this.元の家族.Count>1){ 予定.親=default; }
        var 大人=1;
        if(夫婦){ 大人=2; }
        var 相手=代表;
        var 代表が主=true;
        if(夫婦){
            var 相手の暮らし=State.World.暮らしを読む(this.元の家族[1]);
            相手=State.World.身元を読む(this.元の家族[1]);
            代表が主=!相手の暮らし.世帯主&&(State.World.暮らしを読む(予定.元の人).世帯主||State.World.仕事を読む(予定.元の人).月の収入>=State.World.仕事を読む(this.元の家族[1]).月の収入);
        }
        var 始めの番号=this.市.次の番号;
        Span<遺伝>親の遺伝=stackalloc 遺伝[2];
        for(var 番=0;番<this.元の家族.Count;番++){
            var 元=this.元の家族[番];
            var 元の身元=State.World.身元を読む(元);
            身元 人=new(){ 番号=this.市.次の番号++,父=-1,母=-1,生まれた月=元の身元.生まれた月,性=元の身元.性 };
            暮らし 暮らし=new(){ 家=印,次の人=家.先頭の人,役=(byte)役.子,配偶=(byte)配偶.未婚 };
            遺伝 遺伝;
            価値観 価値観;
            乱数 好みのくじ=new(this.市.種,用途.好み,(ulong)人.番号);
            var 好み=結婚の決まり.作る(人.性,ref 好みのくじ);
            if(番<大人){
                // 出会いの場の使い方は、写す人と同じとする［仮定］。
                var 元の好み=State.World.好みを読む(元);
                好み=好み with{ 使う場=元の好み.使う場,出会った場=元の好み.出会った場,会えない始め=元の好み.会えない始め };
                遺伝=決まり.遺伝.始祖(new(this.市.種,用途.転入の遺伝,(ulong)人.番号));
                親の遺伝[番]=遺伝;
                var 元の暮らし=State.World.暮らしを読む(元);
                暮らし.配偶=元の暮らし.配偶;
                暮らし.別居=元の暮らし.別居;
                暮らし.世帯主=(番==0)==代表が主;
                if(夫婦){
                    暮らし.役=(byte)((int)役.夫+人.性);
                }else if(this.元の家族.Count>1){
                    暮らし.役=(byte)役.ひとり親;
                }else{
                    暮らし.役=(byte)役.ひとり;
                }
                価値観=価値観の決まり.始めの値(人.年齢(月),ref 好みのくじ);
            }else{
                if(元の身元.父==代表.番号||元の身元.母==代表.番号){ 親を書く(ref 人,代表.性,始めの番号); }
                if(夫婦&&(元の身元.父==相手.番号||元の身元.母==相手.番号)){ 親を書く(ref 人,相手.性,始めの番号+1); }
                遺伝 もう一方;
                if(夫婦){
                    もう一方=親の遺伝[1];
                }else{
                    もう一方=決まり.遺伝.いない親(this.市.種,始めの番号);
                }
                遺伝=決まり.遺伝.子(親の遺伝[0],もう一方,new(this.市.種,用途.子の遺伝,(ulong)人.番号));
                価値観=価値観の決まり.始めの値(人.年齢(月),ref 好みのくじ);
            }
            var 元の仕事=State.World.仕事を読む(元);
            var 状態=元の仕事.状態;
            if(状態==(byte)仕事の状態.働く){ 状態=(byte)仕事の状態.探す; }
            仕事 仕事=new(){ 産業=人口.産業なし,始めた月=月,月の年金=元の仕事.月の年金,状態=状態 };
            State.World.TryGetComponent(元,out 出産 出産);
            var できた=State.World.CreateDeferred(人,暮らし,出産,遺伝,仕事,State.World.学びを読む(元),default(理由),好み,default(交際),価値観);
            家.先頭の人=できた;
        }
        家.人数=this.元の家族.Count;
        予定.結ぶ=夫婦;
        this.市.人口+=家.人数;
        記録.転入+=家.人数;
        記録.人口=this.市.人口;
        State.World.書く(this.市.最後の記録,記録);
        State.World.書く(this.市の印,this.市);
    }

    private static void 親を書く(ref 身元 子,byte 親の性,int 親の番号){
        if(親の性==0){
            子.父=親の番号;
        }else{
            子.母=親の番号;
        }
    }
}

/// <summary>入ってきた夫婦が、互いを指すようにする。2 人が World に入った後で動くように、次の区切りに置く。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
internal struct 転入の夫婦を結ぶ:ISystem {
    private 市 市;

    public void Update(in 市 市){
        this.市=市;
    }

    public void Update(in 家 家,ref 転入の予定 予定,ref State State){
        if(予定.親!=default&&家.人数==1){ this.親の家へ移す(家.先頭の人,予定.親,ref State); }
        予定.親=default;
        if(!予定.結ぶ){ return; }
        予定.結ぶ=false;
        var (夫,妻)=(default(Entity),default(Entity));
        for(var 印=家.先頭の人;印!=default;){
            var 一人=State.World.暮らしを読む(印);
            if(一人.役==(byte)役.夫){ 夫=印; }
            if(一人.役==(byte)役.妻){ 妻=印; }
            印=一人.次の人;
        }
        State.World.書く(夫,State.World.暮らしを読む(夫) with{ 相手=妻 });
        State.World.書く(妻,State.World.暮らしを読む(妻) with{ 相手=夫 });
    }

    /// <summary>
    /// 先月選んだ親が、今も迎えられれば、入ってきた人を子として移す。入ってきた家は、つながりを切らないように空のまま残す。
    /// 人の実体ができた後の区切りで移すのは、できる前の人を、ほかの処理がたどる家につなげないため。
    /// </summary>
    private readonly void 親の家へ移す(Entity 人,Entity 親,ref State State){
        if(!State.World.TryGetComponent(親,out 暮らし 親の暮らし)||!親の家の決まり.迎えられる((役)親の暮らし.役)||!State.World.TryGetComponent(親の暮らし.家,out 家 親の家)||親の家.施設){ return; }
        var 元の暮らし=State.World.暮らしを読む(人);
        var 身元=親の家へ.親を書く(State.World.身元を読む(人),親,ref State);
        遺伝 もう一方;
        if(身元.父>=0&&身元.母>=0){
            もう一方=State.World.遺伝を読む(親の暮らし.相手);
        }else{
            もう一方=決まり.遺伝.いない親(this.市.種,身元.番号);
        }
        State.World.書く(人,決まり.遺伝.子(State.World.遺伝を読む(親),もう一方,new(this.市.種,用途.子の遺伝,(ulong)身元.番号)));
        State.World.書く(人,身元);
        State.World.書く(人,親の家へ.席を作る(人,(配偶)元の暮らし.配偶,親,ref State));
        var 空の家=State.World.家を読む(元の暮らし.家);
        空の家.先頭の人=default;
        空の家.人数=0;
        State.World.書く(元の暮らし.家,空の家);
        var 記録=State.World.月の記録を読む(this.市.最後の記録);
        記録.転入して戻った++;
        State.World.書く(this.市.最後の記録,記録);
    }
}

/// <summary>次の月の記録を先に作っておく。出生も死亡もない月も、記録に残る。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
internal struct 次の月の記録を作る:ISystem {
    public void Update(ref 市 市,ref State State){
        市.最後の記録=State.World.CreateDeferred(new 月の記録{ 月=(int)State.FixedTick+1,人口=市.人口,前=市.最後の記録 });
    }
}

/// <summary>使う部品の組を宣言する。</summary>
internal struct 住民の形:ISystem {
    public void Spawn(ref 身元 身元,ref 暮らし 暮らし,ref 出産 出産,ref 遺伝 遺伝,ref 仕事 仕事,ref 学び 学び,ref 理由 理由,ref 好み 好み,ref 交際 交際,ref 価値観 価値観){}
    public void Spawn(ref 関係 関係){}
    public void Spawn(ref 属性の値 値){}
    public void Spawn(ref 家 家,ref 財布 財布){}
    public void Spawn(ref 家 家,ref 財布 財布,ref 転入の予定 予定){}
    public void Spawn(ref 産業の席 席){}
    public void Spawn(ref 市 市){}
    public void Spawn(ref 故人 故人){}
    public void Spawn(ref 犯罪の記録 記録){}
    public void Spawn(ref 月の記録 記録){}
}
