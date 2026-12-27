using System.Globalization;

namespace 人工人間.社会;

/// <summary>
/// 「続く関係を求める強さ」を決める道具。始めの年（2010 年か 2020 年）の住民を 60 か月動かし、始めの日に同じ年齢だった未婚の人が 5 年でどれだけ結婚したかを、
/// 始めの年までの 5 年の一宮市の同じ割合と比べて、強さを少しずつ動かす。始めの年より後の値は使わない。
/// </summary>
internal static class 結婚を合わせる {
    private const int 月数=60;
    /// <summary>
    /// 国勢調査の差では、40 代の後半から上は 0 か、少し負になる。出入りの影響と見分けられないので、最も小さい割合をこの値と置く［仮定］。
    /// </summary>
    private const double 最も小さい割合=0.003;
    /// <summary>1 回に動かす大きさの上限と、強さの下限と上限。</summary>
    private const int 一度に=400,下限=-1500,上限=1000;
    /// <summary>始めの年の一宮市の婚姻の件数（人口動態調査）。離婚か死別をした人の強さを、これに合わせる。</summary>
    private static readonly Dictionary<int,double>始めの年の結婚=new(){ [2010]=2016,[2020]=1477 };

    /// <summary>［性］［始めの年齢 15 歳から 5 歳ごと］。未婚の人が 1 年に結婚する割合。</summary>
    internal static double[][]目標(int 始めの年){
        var 所=Path.Combine(決まり.統計の根,"一宮市","未婚の変化_2015-2020.csv");
        if(始めの年==2010){ 所=Path.Combine(決まり.統計の根,"2010年","一宮市","未婚の変化_2005-2010.csv"); }
        double[][]出=[new double[結婚の決まり.節の数],new double[結婚の決まり.節の数]];
        foreach(var 行 in File.ReadLines(所).Skip(1).Select(static 行=>行.Split(','))){
            var 番=(int.Parse(行[1],CultureInfo.InvariantCulture)-結婚の決まり.節の始め)/結婚の決まり.節の幅;
            if(番>=結婚の決まり.節の数){ continue; }
            double[]数=[..行[2..].Select(static 値=>double.Parse(値,CultureInfo.InvariantCulture))];
            出[Array.IndexOf<string>(["男","女"],行[0])][番]=Math.Max(最も小さい割合,一年に(数[2]/数[3]/(数[0]/数[1])));
        }
        return 出;
    }

    /// <summary>5 年後も未婚のままの割合から、1 年に結婚する割合を出す。</summary>
    internal static double 一年に(double 残り)=>1-Math.Pow(残り,1/5.0);

    /// <param name="回数">強さを動かす回数。0 なら、今の強さの結果だけを出す。</param>
    internal static int する(int 回数,int 始めの年){
        if(!結婚の決まり.始めの年の強さ.TryGetValue(始めの年,out var 強さ)){
            Console.Error.WriteLine("始めの年は、2010 か 2020");
            return 2;
        }
        var 目標=結婚を合わせる.目標(始めの年);
        var 目標の件数=始めの年の結婚[始めの年];
        var (住民,率)=(Array.Empty<人口>(),決まり.率);
        if(始めの年==2010){
            (住民,率,_,_)=振り返り.始まり(2);
        }else{
            本命の作り方 作り方=new(決まり.統計,new(決まり.統計の根));
            住民=[作り方.作る(1),作り方.作る(2)];
        }
        for(var 回=0;;回++){
            var 未婚=new int[4][,];
            var 残り=new int[4][,];
            var 件数=new double[6];
            var 進める度合い=回<6?0.4:0.2;
            Parallel.For(0,4,new ParallelOptions{ MaxDegreeOfParallelism=4 },番=>{
                var 始め=住民[番/2];
                using 世界 世界=new(始め,(ulong)番+1,始めの年,率,true);
                世界.進める(月数);
                (未婚[番],残り[番])=(new int[2,結婚の決まり.節の数],new int[2,結婚の決まり.節の数]);
                foreach(var (_,人) in 世界.家族()){
                    foreach(var 一人 in 人){
                        if(一人.身元.番号>=始め.人.Length){ continue; }
                        ref readonly var 元=ref 始め.人[一人.身元.番号];
                        var 節=(元.年齢-15)/5;
                        if(元.配偶!=配偶.未婚||元.年齢<15||節>=結婚の決まり.節の数){ continue; }
                        未婚[番][元.性,節]++;
                        if(一人.暮らし.配偶==(byte)配偶.未婚){ 残り[番][元.性,節]++; }
                    }
                }
                foreach(var 月 in 世界.記録()){
                    lock(件数){ 件数[(月.月+9)/12]+=月.結婚/4.0; }
                }
            });
            var 一年の件数=件数.Sum()*12/月数;
            Console.WriteLine($"{回} 回目。結婚の件数: 1 年の平均 {一年の件数:N0}（目標 {目標の件数:N0}）、2〜5 年目 {string.Join("、",件数[1..5].Select(static 数=>数.ToString("N0",CultureInfo.InvariantCulture)))}。再婚の強さ {強さ.再婚}");
            var 外れ=0.0;
            for(var 性=0;性<2;性++){
                var 結果=new double[結婚の決まり.節の数];
                for(var 節=0;節<結果.Length;節++){ 結果[節]=一年に(残り.Sum(表=>表[性,節])/(double)未婚.Sum(表=>表[性,節])); }
                for(var 節=0;節<結果.Length;節++){ 外れ+=Math.Abs(結果[節]-目標[性][節])*未婚.Sum(表=>表[性,節])/4; }
                Console.WriteLine($"  {"男女"[性]} 目標 {string.Join(' ',目標[性].Select(static 値=>$"{値,6:P1}"))}");
                Console.WriteLine($"     結果 {string.Join(' ',結果.Select(static 値=>$"{値,6:P1}"))}");
                Console.WriteLine($"     強さ {string.Join(',',強さ.未婚[性])}");
                if(回==回数){ continue; }
                for(var 節=0;節<結果.Length;節++){
                    // 強さが「倍になる差」だけ大きいと、別れる割合が半分になる。2 人の強さが両方効くので、見込みの差の 4 割だけ動かして、揺れを抑える［仮定］。
                    var 差=進める度合い*決め方.倍になる差*Math.Log2(目標[性][節]/Math.Max(0.001,結果[節]));
                    動かす(ref 強さ.未婚[性][節],差);
                }
            }
            Console.WriteLine($"     1 年に結婚する人の数の外れの和 {外れ:N0} 人");
            if(回==回数){ return 0; }
            // 再婚は結婚の一部なので、件数の全体の比より大きく動かす［仮定］。
            動かす(ref 強さ.再婚,4*進める度合い*決め方.倍になる差*Math.Log2(目標の件数/一年の件数));
        }
    }

    private static void 動かす(ref int 強さ,double 差){
        強さ=Math.Clamp(強さ+(int)Math.Round(Math.Clamp(差,-一度に,一度に)),下限,上限);
    }
}
