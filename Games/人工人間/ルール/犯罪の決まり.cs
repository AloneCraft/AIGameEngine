namespace 人工人間;

/// <summary>犯罪を決める時の、その人とまわりの値。特性は、集団の平均が 0、標準偏差が 1。</summary>
internal readonly record struct 犯罪の条件(double 収入,int 年齢,double 知能,double 衝動性,double 動機,bool 家族に犯罪をした人がいる,double 町の多さ,double 指示);

/// <summary>
/// 犯罪をするかどうかの決め方。どの地域でも同じ式を使い、認知件数と検挙率だけを地域の表から読む。
/// 捕まる時の得と捕まらない時の得を、捕まる確率で混ぜた値が、まじめに暮らす得より大きいほど、犯罪をしやすい（Becker の式）。
/// 金額は 1 年の万円。強さの値は、始めの日より前の市の統計からは決められないので、どれも仮定である。
/// </summary>
internal static class 犯罪の決まり {
    internal const int 責任を問われる年齢=14;
    /// <summary>これより若い人は、捕まっても前科がつかない（少年法）。</summary>
    internal const int 前科がつく年齢=20;
    /// <summary>検挙された大人が起訴される割合。千分率。ここから下の 4 つは仮定である。</summary>
    internal const int 起訴の割合=333;
    /// <summary>起訴された時に働いている人が、仕事を失う割合。千分率。</summary>
    internal const int 解雇の割合=500;
    /// <summary>前科のある人の応募が、断られる割合。千分率。</summary>
    internal const int 不採用の割合=500;
    private const int 前科のある人の収入=850;
    /// <summary>収入のない人も、家族や公の支えで暮らすとみなす、下の限り。</summary>
    internal const double 暮らしの下限=50;
    private const double 得る額=10,罰の固定分=10,罰の収入の割合=0.3,残る下限=10;
    private const double 知能の効き=0.2,衝動性の効き=0.2,動機の効き=0.2;
    private const double 損得の効き=10,家族の効き=0.5,町の効き=0.3,指示の効き=3;
    private const int 若さが消える年齢=40;

    internal static int 雇った時の収入(int 月の収入,bool 前科){
        if(!前科){ return 月の収入; }
        return (int)((long)月の収入*前科のある人の収入/1000);
    }

    /// <summary>犯罪をした時の得の見込みから、まじめに暮らす得を引いた値。お金の得は、対数で数える。</summary>
    internal static double 損得(in 犯罪の条件 条件,double 検挙率){
        var 収入=Math.Max(条件.収入,暮らしの下限);
        // 若いほど衝動的とする。
        var 衝動=条件.衝動性+Math.Max(0,(若さが消える年齢-条件.年齢)/(double)(若さが消える年齢-責任を問われる年齢));
        // 知能が高いほど先の罰を重く見て、衝動的なほど軽く見る。動機が強いほど、得る物を大きく感じる。
        var 罰=(罰の固定分+罰の収入の割合*収入)*Math.Max(0,1+知能の効き*条件.知能)*Math.Max(0,1-衝動性の効き*衝動);
        var 得=得る額*Math.Max(0,1+動機の効き*条件.動機);
        return 検挙率*Math.Log(Math.Max(収入+得-罰,残る下限))+(1-検挙率)*Math.Log(収入+得)-Math.Log(収入);
    }

    /// <summary>
    /// 犯罪のしやすさ。この値の比で、人の間に件数が分かれる。指示は、上の人や組織に命じられる強さ（0〜1）で、
    /// 強いほど、本人の損得や性質が効かなくなり、命じられたとおりに動く（ミルグラムの実験、悪の凡庸さ）。
    /// 今の社会には命じる組織がないので、いつも 0 である。
    /// </summary>
    internal static double しやすさ(in 犯罪の条件 条件,double 検挙率){
        if(条件.年齢<責任を問われる年齢){ return 0; }
        var 周り=条件.町の多さ*町の効き;
        if(条件.家族に犯罪をした人がいる){ 周り+=家族の効き; }
        var 指示=Math.Clamp(条件.指示,0,1);
        return Math.Exp((1-指示)*(損得の効き*損得(条件,検挙率)+周り)+指示*指示の効き);
    }
}
