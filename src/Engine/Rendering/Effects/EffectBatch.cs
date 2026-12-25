namespace CSharpGameEngine.Effects;

/// <summary>
/// 1 フレーム分の、効果の全種類の仕事。描く側は、読み込みの間や、別のスレッドで動くときに、フレームを飛ばすことがある。
/// 進めなかった刻みは、次のフレームの仕事が引き継ぐ。
/// </summary>
public sealed class EffectBatch {
    /// <summary>1 フレームに進める刻みの上限。ゲームの固定ティックの上限と同じ。</summary>
    public const int MaximumTicks=8;
    private const int Waiting=0;
    private const int Taken=1;
    private const int Passed=2;
    private int Stage;
    public EffectWork[]Works { get; }

    /// <param name="Before">前に渡した仕事。描く側がまだ進めていなければ、その刻みを引き取る。</param>
    public EffectBatch(EffectWork[]Works,EffectBatch?Before){
        this.Works=Works;
        if(Before is null||Interlocked.CompareExchange(ref Before.Stage,Passed,Waiting)!=Waiting){ return; }
        this.Works=[..Works.Select(Work=>{
            if(Array.Find(Before.Works,Item=>ReferenceEquals(Item.Key,Work.Key)) is not { Ticks.Length:>0 } Old){ return Work; }
            List<EffectTick>Ticks=[..Old.Ticks,..Work.Ticks];
            // 時刻を外から決める効果では、写しを残す刻みを捨てると、後で戻れなくなる。
            if(Work.Owner is null){ Fit(Work.Program,Ticks); }
            return Work.With([..Ticks]);
        })];
    }
    /// <summary>この仕事の刻みを進めてよいか。よいと答えるのは 1 度だけで、同じ仕事を描き直しても 2 度は進まない。</summary>
    public bool Take()=>Interlocked.CompareExchange(ref this.Stage,Taken,Waiting)==Waiting;

    /// <summary>上限を超えた分を、古い順に捨てる。置いたときに 1 度だけ生まれる粒は、残る先頭の刻みへ回す。戻り値は捨てた数。</summary>
    public static int Fit(EffectProgram Program,List<EffectTick>Ticks){
        var Lost=Math.Max(Ticks.Count-MaximumTicks,0);
        if(Lost==0){ return 0; }
        var Bursts=Ticks.Take(Lost).SelectMany(static Tick=>Tick.Bursts).ToArray();
        Ticks.RemoveRange(0,Lost);
        if(Bursts.Length>0){ Ticks[0]=Ticks[0].With(Program,Bursts); }
        return Lost;
    }
}
