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
    /// <summary>望む子の数。</summary>
    public byte 子の希望;
    /// <summary>今使っている出会いの場（ビットの組）。学校、職場、紹介、地域は、暮らしから決まるので持たない。</summary>
    public byte 使う場;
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

/// <summary>続く関係を求める強さ（1,000 を 1）。大きいほど別れにくく、結婚まで進みやすい。</summary>
internal sealed class 結婚の強さ(int[][]未婚,int 再婚){
    /// <summary>［性］［20 歳から 5 歳ごと］。未婚の人の強さ。</summary>
    internal readonly int[][]未婚=未婚;
    /// <summary>離婚か死別をした人の強さ。年齢ごとの再婚の表がないので、男女と年齢で分けない［仮定］。</summary>
    internal int 再婚=再婚;

    /// <summary>節の間は直線でつなぐ。20 歳より下は同じ線を延ばし、50 歳より上は 50 歳と同じとする。</summary>
    internal int 求める(byte 性,int 年齢,配偶 配偶){
        if(配偶!=配偶.未婚){ return this.再婚; }
        var 位=Math.Min(年齢-結婚の決まり.節の始め,(結婚の決まり.節の数-1)*結婚の決まり.節の幅);
        var 節=Math.Clamp(位/結婚の決まり.節の幅,0,結婚の決まり.節の数-2);
        var 値=this.未婚[性];
        return 値[節]+(値[節+1]-値[節])*(位-節*結婚の決まり.節の幅)/結婚の決まり.節の幅;
    }
}

/// <summary>出会い、交際、結婚、離婚の数字。根拠の資料がない物は［仮定］。</summary>
internal static class 結婚の決まり {
    internal const int 最低=18,最高=59;
    /// <summary>1 か月に、場ごとに会う人の数［Marriage の性能要件：場ごとに数人まで］。</summary>
    internal const int 会う数=3;
    /// <summary>交際から結婚を考え始めるまでの月［仮定］。</summary>
    internal const int 結婚を考える月=12;
    /// <summary>年齢差 1 年あたりの見込みの減り（1,000 を 1）［仮定］。</summary>
    internal const int 年齢差の重さ=250;
    /// <summary>結婚している人が、1 か月のうちに関係を考え直す割合（10 億分の 1）［仮定］。</summary>
    internal const int 考え直す=1_700_000;
    /// <summary>結婚へ進む見込みに足す定数［仮定］。</summary>
    internal const int 結婚の定数=900;
    /// <summary>「求める強さ」を置く年齢。20 歳から 5 歳ごとに 50 歳まで。</summary>
    internal const int 節の始め=20,節の幅=5,節の数=7;
    /// <summary>
    /// 始めの年ごとの強さ［推奨］。2010 年は 2005〜2010 年、2020 年は 2015〜2020 年の一宮市の国勢調査で、同じ人たちの未婚の割合が 5 年で減った速さと、
    /// 始めの年の結婚の件数に合うように、「社会 結婚を合わせる」で決めた。始めの年より後の値は使っていない。中身を書き換えるのは、その道具だけである。
    /// </summary>
    internal static readonly SortedList<int,結婚の強さ>始めの年の強さ=new(){
        [2010]=new([[-440,-120,-20,-70,-370,-800,-980],[-130,490,530,-10,-440,-1220,-620]],460),
        [2020]=new([[-530,-270,-200,-300,-550,-990,-740],[-210,760,910,60,-170,-940,-770]],70),
    };

    /// <summary>始めの年より前か同じで、最も新しい物を使う。</summary>
    internal static 結婚の強さ 強さ(int 始めの年)=>始めの年の強さ.Last(一つ=>一つ.Key<=始めの年||一つ.Key==始めの年の強さ.Keys[0]).Value;

    /// <summary>始めの日にもう続いている交際を作るために、さかのぼる月の数［仮定。これより長く、結婚しないで続く交際は少ない］。</summary>
    internal const int さかのぼる月=36;

    /// <summary>交際中の 1 人の、続ける、結婚へ進む、別れる、の見込み。</summary>
    internal static void 交際の見込み(int 満足,in 好み 好み,int 家族,int 強さ,bool 進める,Span<int>見込み,Span<bool>できる){
        見込み[0]=満足+暮らしの決まり.変えたがらなさ;
        見込み[1]=満足+好み.結婚願望-決め方.一/2+結婚の定数+家族/3;
        見込み[2]=決め方.一/2-強さ;
        できる[0]=true;
        できる[1]=進める;
        できる[2]=true;
    }

    /// <summary>始めの日より「月数」だけ前に始まった交際が、別れも結婚もしないで続いた月の数を、くじで決める［仮定］。「月数」と同じなら、始めの日も続いている。</summary>
    internal static int 続いた月(in 好み 甲,int 甲の家族,int 甲の強さ,in 好み 乙,int 乙の家族,int 乙の強さ,int 月数,ref 乱数 乱数){
        Span<int>見込み=stackalloc int[3];
        Span<bool>できる=stackalloc bool[3];
        for(var 経った=0;経った<月数;経った++){
            var 進める=経った>=結婚を考える月;
            交際の見込み(決め方.一,甲,甲の家族,甲の強さ,進める,見込み,できる);
            var 甲が選ぶ=決め方.選ぶ(見込み,できる,ref 乱数,out _);
            交際の見込み(決め方.一,乙,乙の家族,乙の強さ,進める,見込み,できる);
            var 乙が選ぶ=決め方.選ぶ(見込み,できる,ref 乱数,out _);
            if(甲が選ぶ==2||乙が選ぶ==2||甲が選ぶ==1&&乙が選ぶ==1){ return 経った; }
        }
        return 月数;
    }

    /// <summary>場が使えるようになった年。アプリと相談所は筋書きとして渡す［筋書き、Marriage の制約：使えるようになる前には置かない］。</summary>
    internal static int 使える年(場 場){
        return 場 switch{
            場.アプリ=>2012,
            _=>1900,
        };
    }

    /// <summary>その年に、アプリを使い始めることを考える割合の上限（10 億分の 1）。使えるようになった年から、年ごとに増える筋書き［仮定］。</summary>
    internal static int アプリを考える(int 年){
        var 経った=年-使える年(場.アプリ);
        if(経った<0){ return 0; }
        return Math.Min(10,経った+1)*1_500_000;
    }

    private static int 正規(ref 乱数 乱数,int 中心,int 幅){
        var 和=0;
        for(var 回=0;回<4;回++){ 和+=乱数.整数(1001); }
        return 中心+(和-2000)*幅/577;
    }

    /// <summary>望む子の数を引く。0〜4 で、真ん中は 2［仮定］。</summary>
    internal static byte 子の希望を引く(ref 乱数 乱数)=>(byte)Math.Clamp(正規(ref 乱数,2,1),0,4);

    /// <summary>
    /// 始めの日の夫婦の、望む子の数を引き直す［推奨］。2 人の少ない方が今いる子の数より少ない組は、選ばない。今いる子の数と同じ組は、望みを満たしている。
    /// 今いる子の数より多い組は、子を望みながら「待った」だけの間、授からなかったことになるので、そうなる割合だけ残す。
    /// </summary>
    /// <param name="待った">子を望んでいたなら、授かっていたはずの子の数の見込み。</param>
    internal static (byte 妻,byte 夫)望みを引き直す(int 子の数,double 待った,ref 乱数 乱数){
        var 残る割合=Math.Exp(-待った);
        for(var 回=0;回<100;回++){
            var (妻,夫)=(子の希望を引く(ref 乱数),子の希望を引く(ref 乱数));
            var 夫婦の望み=Math.Min(妻,夫);
            if(夫婦の望み<子の数){ continue; }
            if(夫婦の望み==子の数||乱数.整数(1_000_000)<残る割合*1_000_000){ return (妻,夫); }
        }
        return ((byte)子の数,(byte)子の数);
    }

    /// <summary>始めの日の好み。乱数から引く。</summary>
    internal static 好み 作る(byte 性,ref 乱数 乱数){
        好み 好み=new(){ 年齢の幅=(short)(3+乱数.整数(6)),結婚願望=(short)Math.Clamp(正規(ref 乱数,700,250),0,1000),子の希望=子の希望を引く(ref 乱数) };
        // 男性は年下、女性は年上を少し好む［仮定］。所得は、男性は低い相手、女性は高い相手の側に中心をずらす［要求］。
        if(性==0){
            好み.年齢差=(short)(-2+乱数.整数(3));
            好み.所得の向き=(short)正規(ref 乱数,-200,300);
        }else{
            好み.年齢差=(short)(1+乱数.整数(3));
            好み.所得の向き=(short)正規(ref 乱数,400,300);
        }
        好み.学歴の向き=(short)正規(ref 乱数,100,200);
        return 好み;
    }
}

/// <summary>
/// 出会い、交際、結婚、離婚を決める。場ごとに、会える人の池を毎月作り、池の中で数人と会う。
/// 2 人とも相手を良いと思えば交際が始まり、交際が続けば、2 人とも望んだ時に結婚する。別れるのは 1 人でできる［Marriage の状態遷移］。
/// </summary>
[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(暮らしを決める))]
internal struct 出会いと交際:ISystem {
    private readonly record struct 見える人(Entity 印,int 番号,byte 性,int 年齢,int 収入,int 学歴,int 見た目,好み 好み,int 強さ,int 町,byte 産業,byte 学校);

    private ulong 種;
    private int 始めの年;
    private Dictionary<long,List<見える人>>? 池;
    private HashSet<Entity>? 今月;

    private bool 選ぶ;
    private 結婚の強さ? 強さ;

    public void Update(in 市 市){
        this.種=市.種;
        this.始めの年=市.始めの年;
        this.選ぶ=決まり.版(市.版).選ぶ;
        this.強さ=結婚の決まり.強さ(市.始めの年);
        this.池??=[];
        foreach(var 一つ in this.池.Values){ 一つ.Clear(); }
        this.今月??=[];
        this.今月.Clear();
    }

    /// <summary>相手のいない人を、使える場の池に入れる。アプリを使うかは、本人が決める。</summary>
    public void Update(Entity 人,in 身元 身元,in 暮らし 暮らし,in 仕事 仕事,in 学び 学び,in 遺伝 遺伝,ref 好み 好み,in 交際 交際,in State State){
        var 月=(int)State.FixedTick;
        var 年齢=身元.年齢(月);
        if(!this.選ぶ||年齢<結婚の決まり.最低||年齢>結婚の決まり.最高||暮らし.配偶==(byte)配偶.有配偶||交際.関係!=default){ return; }
        var 年=this.始めの年+(月+9)/12;
        var 乱数=決まり.くじ(this.種,用途.場を使う,身元.番号,月);
        if((好み.使う場&1<<(int)場.アプリ)==0&&乱数.整数(1_000_000_000)<結婚の決まり.アプリを考える(年)*好み.結婚願望/1000){ 好み.使う場|=(byte)(1<<(int)場.アプリ); }
        if((好み.使う場&1<<(int)場.相談所)==0&&年齢>=28&&好み.結婚願望>800&&乱数.整数(1_000_000_000)<1_000_000){ 好み.使う場|=(byte)(1<<(int)場.相談所); }
        var 収入=仕事.月の収入;
        見える人 自分=new(人,身元.番号,身元.性,年齢,収入,お金の決まり.学歴の段((学歴)学び.学歴),遺伝.体の特徴/(遺伝.単位/1000),好み,this.強さ!.求める(身元.性,年齢,(配偶)暮らし.配偶),State.World.家を読む(暮らし.家).町,仕事.産業,学び.学校);
        if(仕事.状態==(byte)仕事の状態.学校&&学び.学校>=(byte)社会.学校.短大){ this.入れる(場.学校,学び.学校,自分); }
        if(仕事.状態==(byte)仕事の状態.働く){ this.入れる(場.職場,仕事.産業,自分); }
        this.入れる(場.紹介,年齢/5,自分);
        this.入れる(場.地域,自分.町,自分);
        if((好み.使う場&1<<(int)場.アプリ)!=0){ this.入れる(場.アプリ,0,自分); }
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

    /// <summary>池ごとに、1 人ずつが数人と会う。互いに良いと思えば、交際を始める。</summary>
    public void Update(in 市 市,ref State State){
        var 月=(int)State.FixedTick;
        if(月==0){
            // 始めの日にもう続いている交際は、古い月から順に出会わせて、始めの日まで続いた物だけを作る［仮定］。
            Dictionary<Entity,int>空く月=[];
            for(var 前=結婚の決まり.さかのぼる月;前>0;前--){ this.出会う(市,月-前,空く月,ref State); }
        }
        this.出会う(市,月,null,ref State);
    }

    /// <param name="月">出会う月。負なら、始めの日より前。</param>
    /// <param name="空く月">始めの日より前に別れた人が、また出会えるようになる月。始めの日からは使わない。</param>
    private void 出会う(in 市 市,int 月,Dictionary<Entity,int>? 空く月,ref State State){
        bool 出会えない(Entity 印)=>空く月 is not null&&空く月.TryGetValue(印,out var 空く)&&月<空く;
        foreach(var (鍵,並び) in this.池!.OrderBy(static 一つ=>一つ.Key)){
            if(並び.Count<2){ continue; }
            var 場=(場)(鍵>>32);
            並び.Sort(static (甲,乙)=>甲.番号.CompareTo(乙.番号));
            foreach(var 甲 in 並び){
                if(this.今月!.Contains(甲.印)||出会えない(甲.印)){ continue; }
                var 乱数=決まり.くじ(this.種,用途.出会い+(ulong)場,甲.番号,月);
                for(var 回=0;回<結婚の決まり.会う数;回++){
                    var 乙=並び[乱数.整数(並び.Count)];
                    if(乙.性==甲.性||this.今月.Contains(乙.印)||出会えない(乙.印)||乙.印==甲.印){ continue; }
                    if(!良いと思う(甲,乙,場,ref 乱数)||!良いと思う(乙,甲,場,ref 乱数)){ continue; }
                    if(空く月 is not null){
                        var 続いた=結婚の決まり.続いた月(甲.好み,State.World.価値観を読む(甲.印).家族,甲.強さ,乙.好み,State.World.価値観を読む(乙.印).家族,乙.強さ,-月,ref 乱数);
                        if(続いた<-月){
                            // 途中で終わった交際の間は、2 人ともほかの人と出会わない。
                            空く月[甲.印]=空く月[乙.印]=月+続いた+1;
                            break;
                        }
                    }
                    var 関係=State.World.CreateDeferred(new 関係{ 甲=甲.印,乙=乙.印,始めた月=月,満足=決め方.一,場=(byte)場 });
                    State.World.書く(甲.印,new 交際{ 関係=関係 });
                    State.World.書く(乙.印,new 交際{ 関係=関係 });
                    this.今月.Add(甲.印);
                    this.今月.Add(乙.印);
                    // 始めの日より前に始まった交際は、その月の数に入れない。
                    if(月<0){ break; }
                    var 記録=State.World.月の記録を読む(市.最後の記録);
                    記録.交際++;
                    if(場==場.アプリ){ 記録.アプリで交際++; }
                    State.World.書く(市.最後の記録,記録);
                    break;
                }
            }
        }
    }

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
        foreach(var (人,身元) in ((Entity,身元)[])[(関係.甲,甲),(関係.乙,乙)]){
            var 年齢=身元.年齢(月);
            var 強さ=this.強さ!.求める(身元.性,年齢,(配偶)State.World.暮らしを読む(人).配偶);
            結婚の決まり.交際の見込み(関係.満足,State.World.好みを読む(人),State.World.価値観を読む(人).家族,強さ,経った>=結婚の決まり.結婚を考える月&&年齢>=結婚の決まり.最低,見込み,できる);
            var 選んだ=決め方.選ぶ(見込み,できる,ref 乱数,out _);
            進む&=選んだ==1;
            別れる|=選んだ==2;
        }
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
        if(State.World.TryGetComponent(関係.甲,out 交際 _)){ State.World.書く(関係.甲,new 交際()); }
        if(State.World.TryGetComponent(関係.乙,out 交際 _)){ State.World.書く(関係.乙,new 交際()); }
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
        if(乱数.整数(1_000_000_000)>=結婚の決まり.考え直す){ return; }
        Span<int>見込み=[暮らしの決まり.変えたがらなさ,0];
        Span<bool>できる=[true,true];
        if(決め方.選ぶ(見込み,できる,ref 乱数,out _)==1){
            離婚.Send(new(人));
        }else if(決め方.選ぶ(見込み,できる,ref 乱数,out _)==1){
            離婚.Send(new(暮らし.相手));
        }
    }
}
