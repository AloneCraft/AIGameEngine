using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Simulation;

namespace 人工人間.社会;

/// <summary>結婚しないで親の家を出て、1 人で暮らし始める。</summary>
public readonly record struct 独立する(Entity 人):IEvent;

/// <summary>
/// 親の家を出る決まり。18〜39 歳を 5 つの年齢の組に分ける。40 歳からは、親が亡くなって 1 人になる動きのほうが大きいので、扱わない［仮定］。
/// 目標は、始めの日の、年齢の組ごとの「1 人で暮らす人 ÷（1 人で暮らす人＋親の家に住む相手のいない子）」がが、始めの日の前の 5 年と同じ速さで動くこと［推奨］。
/// そのように動かすのに要る出る速さは、下見の世界で測る。始めの日より後の値は使わない。
/// </summary>
internal static class 独立の決まり {
    internal const int 組の数=5;
    private const int 最低=18,最高=39;

    /// <summary>年齢の組。18〜19 歳、20〜24 歳、…、35〜39 歳。ほかは −1。</summary>
    internal static int 組(int 年齢){
        if(年齢 is <最低 or >最高){ return -1; }
        return 年齢/5-3;
    }

    /// <summary>始めの日の住民から、1 人で暮らす人の割合を数える。だれもいない組は 0。</summary>
    internal static double[]目標(人口 人口){
        var ひとり=new double[組の数];
        var 親の家=new double[組の数];
        foreach(ref readonly var 人 in 人口.人.AsSpan()){
            var 組=独立の決まり.組(人.年齢);
            if(組<0){ continue; }
            if(人.役==役.ひとり){ ひとり[組]++; }
            if(出られる(人.役,人.配偶,人.世帯主)){ 親の家[組]++; }
        }
        return [..ひとり.Zip(親の家,static (甲,乙)=>甲/Math.Max(1,甲+乙))];
    }

    /// <summary>親の家に子の立場で住む、夫か妻のいない人。世帯主は、出ると家の主がいなくなるので含めない［仮定］。</summary>
    internal static bool 出られる(役 役,配偶 配偶,bool 世帯主)=>役==役.子&&配偶!=配偶.有配偶&&!世帯主;

    /// <summary>足りない人数を、親の家に住む人の割合に直す。余っていれば 0。</summary>
    internal static double 足りない割合(double 目標,int ひとり,int 親の家){
        if(親の家==0){ return 0; }
        return Math.Clamp((目標*(ひとり+親の家)-ひとり)/親の家,0,1);
    }

    /// <summary>始めの日の割合が、1 年に流れ（対数オッズ）の分だけ動いた時の、月の割合。だれもいない組は 0 のまま。</summary>
    internal static double 動いた目標(double 始め,double 流れ,int 月){
        if(始め is <=0 or >=1){ return 始め; }
        return 1/(1+(1-始め)/始め*Math.Exp(-流れ*月/12));
    }

    /// <summary>1 回目の下見で、だれが出るかの重み。本番で選ぶ時の、出る見込みの違いと同じ比にする。収入のない人は出られないので 0。</summary>
    internal static double 重み(int 月の収入,int 家族){
        if(月の収入<=0){ return 0; }
        return Math.Pow(2,見込み(0,月の収入,家族)/(double)決め方.倍になる差);
    }

    /// <summary>
    /// 出る人数の目標と、見込みの和を比べて動かした定数。見込みが 2 倍違えば、「倍になる差」の 3 割だけ動かす（揺れを抑える）［仮定］。
    /// 目標が 0 の組は、だれも出ないように、いちばん小さい値にする。出る人のいない月（見込みが 0）は動かさない。
    /// </summary>
    internal static int 動かした定数(int 定数,double 目標,double 見込みの和){
        if(目標<=0){ return -産む人を決める.定数の最高; }
        if(見込みの和<=0){ return 定数; }
        return Math.Clamp(定数+(int)Math.Round(0.3*決め方.倍になる差*Math.Log2(目標/見込みの和)),-産む人を決める.定数の最高,産む人を決める.定数の最高);
    }

    /// <summary>
    /// 出る見込み（1,000 を 1）。残る見込みは 0。月の収入が 2 倍になると 1 つ分上がり、家族を重く見る人ほど下がる［仮定］。
    /// 収入のない人は、1 人の暮らしを払えないので出られない［仮定。親の仕送りで暮らす学生は、まだ表せない］。
    /// </summary>
    internal static int 見込み(int 定数,int 月の収入,int 家族)=>定数+(int)Math.Round(決め方.一*Math.Log2(月の収入/(double)中くらいの収入))-家族/2;
    private const int 中くらいの収入=200_000;
}

/// <summary>1 回目の下見の世界で、家を出た人と、出られる人の延べの月数を、年齢の組ごとに数える。独立と施設の両方が使う。</summary>
internal sealed class 出る速さの数え(int 組の数) {
    internal readonly double[]出た=new double[組の数];
    internal readonly double[]いた=new double[組の数];
    /// <summary>1 か月に出る割合。</summary>
    internal double[]割合=>[..this.出た.Zip(this.いた,static (甲,乙)=>甲/Math.Max(1,乙))];
}

/// <summary>親の家に住む人が、毎月、出るか残るかを決める。</summary>
[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(移る人を決める))]
internal struct 親の家を出るか決める:ISystem {
    private ulong 種;
    private 版? 版;
    /// <summary>毎月 0 から数え直すので、月をまたいで残る状態ではない。</summary>
    private int[]? ひとり;
    private int[]? 親の家;
    /// <summary>下見の世界で使う。先月の、くじを引く前の見込みの和。</summary>
    private double[]? 期待;
    /// <summary>1 回目の下見で使う。親の家に住む人の重みの和と、重み 1 あたりの出る割合。</summary>
    private double[]? 重みの和;
    private double[]? 足りない;

    public void Update(in 市 市){
        this.種=市.種;
        this.版=決まり.版(市.版);
        this.期待??=new double[独立の決まり.組の数];
        this.足りない??=new double[独立の決まり.組の数];
        this.重みの和??=new double[独立の決まり.組の数];
        this.ひとり??=new int[独立の決まり.組の数];
        this.親の家??=new int[独立の決まり.組の数];
        // 2 回目の下見では、測った速さに合うように、先月の和を比べて定数を動かす。
        if(this.版.合わせる&&this.版.独立を数える is null){
            for(var 組=0;組<this.期待.Length;組++){
                this.版.独立[組]=独立の決まり.動かした定数(this.版.独立[組],this.版.独立の割合[組]*this.親の家[組],this.期待[組]);
            }
        }
        Array.Clear(this.期待);
        Array.Clear(this.重みの和);
        Array.Clear(this.ひとり);
        Array.Clear(this.親の家);
    }

    public void Update(in 身元 身元,in 暮らし 暮らし,in 仕事 仕事,in 価値観 価値観,in State State){
        var 組=独立の決まり.組(身元.年齢((int)State.FixedTick));
        if(組<0){ return; }
        if(暮らし.役==(byte)役.ひとり){ this.ひとり![組]++; }
        if(独立の決まり.出られる((役)暮らし.役,(配偶)暮らし.配偶,暮らし.世帯主)){
            this.親の家![組]++;
            if(this.版!.独立を数える is not null){ this.重みの和![組]+=独立の決まり.重み(仕事.月の収入,価値観.家族); }
        }
    }

    public void Update(in 市 市,in State State){
        if(this.版!.独立を数える is not { } 数え){ return; }
        for(var 組=0;組<this.足りない!.Length;組++){
            var 目標=独立の決まり.動いた目標(this.版.独立の目標[組],this.版.率.独立の流れ[組],(int)State.FixedTick);
            this.足りない[組]=独立の決まり.足りない割合(目標,this.ひとり![組],this.親の家![組])*this.親の家[組]/Math.Max(1e-9,this.重みの和![組]);
            数え.いた[組]+=this.親の家[組];
        }
    }

    public void Update(Entity 人,in 身元 身元,in 暮らし 暮らし,in 仕事 仕事,in 価値観 価値観,in EventWriter<独立する> 知らせ,in State State){
        var 月=(int)State.FixedTick;
        var 組=独立の決まり.組(身元.年齢(月));
        if(!this.版!.選ぶ||組<0||!独立の決まり.出られる((役)暮らし.役,(配偶)暮らし.配偶,暮らし.世帯主)){ return; }
        var 乱数=決まり.くじ(this.種,用途.独立,身元.番号,月);
        if(this.版.独立を数える is { } 数え){
            // 1 回目の下見では、目標に足りない分だけ、くじで出す。出やすさの違いは、本番の選び方と同じにする。
            if(乱数.整数(動態の率.目盛)<(int)(Math.Min(1,this.足りない![組]*独立の決まり.重み(仕事.月の収入,価値観.家族))*動態の率.目盛)){
                数え.出た[組]++;
                知らせ.Send(new(人));
            }
            return;
        }
        if(仕事.月の収入<=0){ return; }
        Span<int>見込み=[独立の決まり.見込み(this.版.独立[組],仕事.月の収入,価値観.家族),0];
        Span<bool>できる=[true,true];
        if(this.版.合わせる){ this.期待![組]+=決め方.選ぶ割合(見込み,できる,0); }
        if(決め方.選ぶ(見込み,できる,ref 乱数,out _)==0){ 知らせ.Send(new(人)); }
    }
}
