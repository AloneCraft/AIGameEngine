namespace 人工人間;

/// <summary>
/// 遺伝の決まりだけを、大勢で何世代も回す。住民の計算とは別に、個人差が消えも増えもしないことを確かめる。
/// 毎世代、男女が 1 組ずつになり、子はどの組からも同じ見込みで生まれる。人数はいつも同じ。
/// </summary>
internal static class 世代の試し {
    internal readonly record struct 結果(double 平均,double 分散,double 夫婦の相関);

    /// <summary>無作為の結婚で、分散の揺れの標準偏差。1 世代の揺れは 2.5/人数、前の世代の揺れは半分だけ残る。</summary>
    internal static double 分散の揺れ(int 人数)=>Math.Sqrt(2.5/人数/(1-0.25));

    /// <summary>平均の揺れの標準偏差。1 世代に 1/人数ずつ、散らばりが足されていく。</summary>
    internal static double 平均の揺れ(int 人数,int 世代)=>Math.Sqrt((世代+1.0)/人数);

    /// <param name="似た者">0 なら無作為。大きいほど、最初の特性が近い人どうしが組になる。1 で、相関は約 0.4 になる。</param>
    /// <returns>［特性］。最後の世代の値。相関だけは、その親の世代の夫婦の値。</returns>
    internal static 結果[]する(遺伝の決まり 決まり,int 人数,int 世代,ulong 種,double 似た者=0){
        var 半=人数/2;
        var 今=new 遺伝[半*2];
        for(var 番=0;番<今.Length;番++){ 今[番]=決まり.始祖(new(種,1000,(ulong)番)); }
        var 次=new 遺伝[今.Length];
        var 男=new int[半];
        var 女=new int[半];
        for(var 代=1;代<=世代;代++){
            乱数 組む=new(種,1001,(ulong)代);
            並べる(男,0);
            並べる(女,半);
            for(var 番=0;番<次.Length;番++){
                乱数 選ぶ=new(種,1002,(ulong)代<<32|(uint)番);
                var 組=選ぶ.整数(半);
                次[番]=決まり.子(今[男[組]],今[女[組]],new(種,1003,(ulong)代<<32|(uint)番));
            }
            if(代==世代){ break; }
            (今,次)=(次,今);

            // 同じ順位の男女を組にする。順位は、くじか、特性にくじを足した値で決める。
            void 並べる(int[]人,int 始め){
                var 鍵=new double[半];
                for(var 番=0;番<半;番++){
                    人[番]=始め+番;
                    鍵[番]=組む.整数(1<<30)/(double)(1<<30);
                    if(似た者>0){ 鍵[番]=今[人[番]].身長/(double)遺伝.単位*似た者+決まり.始祖(new(種,1004+(ulong)代,(ulong)人[番])).身長/(double)遺伝.単位*1.58; }
                }
                Array.Sort(鍵,人);
            }
        }
        return [..Enumerable.Range(0,遺伝.数).Select(特性=>{
            double[]子=[..次.Select(人=>値(人,特性))];
            double[]夫=[..男.Select(番=>値(今[番],特性))];
            double[]妻=[..女.Select(番=>値(今[番],特性))];
            var 平均=子.Average();
            return new 結果(平均,分散(子),相関(夫,妻));
        })];
    }

    internal static double 値(遺伝 人,int 特性)=>遺伝.並び(ref 人)[特性]/(double)遺伝.単位;

    internal static double 分散(double[]値){
        var 平均=値.Average();
        return 値.Sum(一つ=>(一つ-平均)*(一つ-平均))/値.Length;
    }

    internal static double 相関(double[]甲,double[]乙){
        var (甲平均,乙平均)=(甲.Average(),乙.Average());
        return 甲.Zip(乙).Sum(組=>(組.First-甲平均)*(組.Second-乙平均))/甲.Length/Math.Sqrt(分散(甲)*分散(乙));
    }
}
