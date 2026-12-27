using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Simulation;

namespace 人工人間.社会;

/// <summary>家を出て、施設（老人ホームや、長く入る病院）で暮らし始める。</summary>
public readonly record struct 施設に入る(Entity 人):IEvent;

/// <summary>
/// 施設に入る決まり。65 歳から 5 歳ごとの組に分け、最後の組は 90 歳から。
/// 入るのは、家に相手のいない人だけとする［仮定。夫婦そろって入る形や、片方だけが入る形は、まだ表せない］。
/// 目標は、始めの日の、年齢の組ごとの「施設に住む人 ÷（施設に住む人＋家に住む相手のいない人）」が続くこと［推奨］。
/// 続けるのに要る入る速さは、下見の世界で測る。健康の状態はまだないので、本人の選択ではなく、年齢ごとの割合で起きる［仮定］。
/// </summary>
internal static class 施設の決まり {
    internal const int 組の数=6;
    private const int 最低=65;

    /// <summary>年齢の組。65 歳より若ければ −1。</summary>
    internal static int 組(int 年齢){
        if(年齢<最低){ return -1; }
        return Math.Min(年齢/5-最低/5,組の数-1);
    }

    /// <summary>始めの日の住民から、施設に住む人の割合を数える。だれもいない組は 0。</summary>
    internal static double[]目標(人口 人口){
        var 施設=new double[組の数];
        var 家=new double[組の数];
        foreach(ref readonly var 人 in 人口.人.AsSpan()){
            var 組=施設の決まり.組(人.年齢);
            if(組<0){ continue; }
            if(人.役==役.施設){
                施設[組]++;
            }else if(人.相手<0){
                家[組]++;
            }
        }
        return [..施設.Zip(家,static (甲,乙)=>甲/Math.Max(1,甲+乙))];
    }
}

/// <summary>家に相手のいない高齢の人が、毎月、施設に入るかを決める。</summary>
[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(親の家を出るか決める))]
internal struct 施設に入る人を決める:ISystem {
    private ulong 種;
    private 版? 版;
    /// <summary>毎月 0 から数え直すので、月をまたいで残る状態ではない。</summary>
    private int[]? 施設;
    private int[]? 家;
    private double[]? 割合;

    public void Update(in 市 市){
        this.種=市.種;
        this.版=決まり.版(市.版);
        this.施設??=new int[施設の決まり.組の数];
        this.家??=new int[施設の決まり.組の数];
        Array.Clear(this.施設);
        Array.Clear(this.家);
        this.割合=this.版.施設の割合;
    }

    public void Update(in 身元 身元,in 暮らし 暮らし,in State State){
        var 組=施設の決まり.組(身元.年齢((int)State.FixedTick));
        if(組<0){ return; }
        if(暮らし.役==(byte)役.施設){
            this.施設![組]++;
        }else if(暮らし.相手==default){
            this.家![組]++;
        }
    }

    public void Update(in 市 市,in State State){
        if(this.版!.施設を数える is not { } 数え){ return; }
        // 1 回目の下見では、割合を保つのに足りない分だけを入れて、その速さを測る。
        this.割合=new double[施設の決まり.組の数];
        for(var 組=0;組<this.割合.Length;組++){
            this.割合[組]=独立の決まり.足りない割合(this.版.施設の目標[組],this.施設![組],this.家![組]);
            数え.いた[組]+=this.家[組];
        }
    }

    public void Update(Entity 人,in 身元 身元,in 暮らし 暮らし,in EventWriter<施設に入る> 知らせ,in State State){
        var 月=(int)State.FixedTick;
        var 組=施設の決まり.組(身元.年齢(月));
        if(!this.版!.選ぶ||組<0||暮らし.役==(byte)役.施設||暮らし.相手!=default){ return; }
        if(決まり.くじ(this.種,用途.施設,身元.番号,月).整数(動態の率.目盛)>=(int)(this.割合![組]*動態の率.目盛)){ return; }
        if(this.版.施設を数える is { } 数え){ 数え.出た[組]++; }
        知らせ.Send(new(人));
    }
}
