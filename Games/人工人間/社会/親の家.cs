namespace 人工人間.社会;

/// <summary>
/// 親の家へ戻る決まり。離婚して家を出る人の一部と、転入して来る独身の大人の一部が、市の中の親の家に子として入る。
/// 離婚した人は、始めの日の住民の、離婚した人のうち親の家に住む人の割合で戻る［推奨］。転入して来る人は、写す元の人が親の家に住んでいれば戻る［推奨］。
/// </summary>
internal static class 親の家の決まり {
    internal const int 組の数=5;
    /// <summary>親が分からない人の親を、市の中から選ぶ時の、年の差（年）［仮定］。</summary>
    internal const int 年の差の最低=22,年の差の幅=14;

    /// <summary>年代の組。29 歳まで、30 代、40 代、50 代、60 歳から。</summary>
    internal static int 組(int 年齢)=>Math.Clamp(年齢/10-2,0,組の数-1);

    /// <summary>始めの日の、離婚した人の、親の家に住む人 ÷（1 人で暮らす人＋親の家に住む人）。だれもいない組は 0。</summary>
    internal static double[]割合(人口 人口){
        var ひとり=new double[組の数];
        var 親の家=new double[組の数];
        foreach(ref readonly var 人 in 人口.人.AsSpan()){
            if(人.配偶!=配偶.離別){ continue; }
            if(人.役==役.ひとり){ ひとり[組(人.年齢)]++; }
            if(独立の決まり.出られる(人.役,人.配偶,人.世帯主)){ 親の家[組(人.年齢)]++; }
        }
        return [..ひとり.Zip(親の家,static (甲,乙)=>乙/Math.Max(1,甲+乙))];
    }

    /// <summary>子を迎えられる立場。家の中心の夫婦か、1 人で暮らす人か、ひとり親。きょうだいの家族と住む親の家には、まだ戻れない［仮定］。</summary>
    internal static bool 迎えられる(役 役)=>役 is 役.夫 or 役.妻 or 役.ひとり or 役.ひとり親;
}
