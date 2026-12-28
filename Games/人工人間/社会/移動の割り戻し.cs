namespace 人工人間.社会;

/// <summary>
/// 人は家族ごと移るので、1 人ずつの率をそのまま使うと、子の分の動きが親にも広がり、年齢ごとの出入りが率からずれる。
/// 始めの日の家族の形で、年齢の組ごとの出入りが元の率の合計に合うように、だれを選ぶかの率を割り戻す［推奨］。全員の合計は変わらない。
/// </summary>
internal static class 移動の割り戻し {
    private const int 組の数=18,齢の数=動態の率.死亡の最高+1;
    /// <summary>くり返しの数。夫と妻のように、いつも一緒に動く組は分けきれないので、無理に合わせず途中で止める［仮定］。</summary>
    private const int くり返し=20;

    private static int 欄(in 人 人)=>(人.性*齢の数+Math.Min((int)人.年齢,齢の数-1))*2+Convert.ToInt32(人.配偶!=配偶.未婚);
    private static int 組(in 人 人)=>人.性*組の数+Math.Min(人.年齢/5,組の数-1);
    private static int 欄の組(int 欄)=>欄/2/齢の数*組の数+Math.Min(欄/2%齢の数/5,組の数-1);

    /// <summary>［性］［年齢］。割り戻した 1 か月の純移動の率（10 億分の 1）。</summary>
    internal static int[][]率(人口 人口,int[][]純移動,double[][]差){
        var (人数,入る,出る)=広がり(人口);
        double[]足す=new double[2*組の数];
        var 目標=動き(人数,人数の広がり(人数),人数の広がり(人数),純移動,差,足す);
        for(var 回=0;回<くり返し;回++){
            var 今=動き(人数,入る,出る,純移動,差,足す);
            for(var 番=0;番<足す.Length;番++){
                // 率を 0 と置いた 85 歳からは、動かさない。
                if(番%組の数==組の数-1){ continue; }
                var 人=0.0;
                for(var 欄=0;欄<人数.Length;欄++){
                    if(欄の組(欄)==番){ 人+=人数[欄]; }
                }
                足す[番]+=(目標[番]-今[番])/Math.Max(1,人);
            }
        }
        return [..純移動.Select((性の率,性)=>(int[])[..性の率.Select((値,齢)=>値+(int)Math.Round(足す[性*組の数+Math.Min(齢/5,組の数-1)]*動態の率.目盛))])];
    }

    /// <summary>1 か月の、年齢の組ごとの純移動の見込み。広がりは［選ばれた人の欄］［移る人の組］の延べの人数。</summary>
    internal static double[]動き(double[]人数,double[][]入る,double[][]出る,int[][]純移動,double[][]差,double[]足す){
        var 結果=new double[2*組の数];
        for(var 欄=0;欄<人数.Length;欄+=2){
            var (性,齢)=(欄/2/齢の数,欄/2%齢の数);
            var (独身,結婚した)=動態の率.移動の率((double)純移動[性][齢]/動態の率.目盛+足す[欄の組(欄)],差[性][齢],(int)人数[欄],(int)人数[欄+1]);
            foreach(var (所,率) in ((int,double)[])[(欄,独身),(欄+1,結婚した)]){
                var 広がり=入る[所];
                if(率<0){ 広がり=出る[所]; }
                for(var 番=0;番<結果.Length;番++){ 結果[番]+=率*広がり[番]; }
            }
        }
        return 結果;
    }

    /// <summary>1 人ずつ動く時の広がり。本人だけが動く。</summary>
    internal static double[][]人数の広がり(double[]人数)=>[..人数.Select(static (数,欄)=>{
        var 行=new double[2*組の数];
        行[欄の組(欄)]=数;
        return 行;
    })];

    /// <summary>欄ごとの人数と、その欄の人が選ばれた時に、一緒に移る人の組。家族ごとの時は、人数分の 1 の重みにする。</summary>
    internal static (double[]人数,double[][]入る,double[][]出る)広がり(人口 人口){
        var 人数=new double[4*齢の数];
        double[][]入る=[..人数.Select(static _=>new double[2*組の数])];
        double[][]出る=[..人数.Select(static _=>new double[2*組の数])];
        List<int>家族=[];
        foreach(var 世帯 in 人口.世帯){
            for(var 番=世帯.始め;番<世帯.始め+世帯.人数;番++){
                ref readonly var 人=ref 人口.人[番];
                人数[欄(人)]++;
                入る家族(人口,世帯,番,家族);
                foreach(var 一緒 in 家族){ 入る[欄(人)][組(人口.人[一緒])]+=1.0/家族.Count; }
                出る家族(世帯,番,人,家族);
                foreach(var 一緒 in 家族){ 出る[欄(人)][組(人口.人[一緒])]+=1.0/家族.Count; }
            }
        }
        return (人数,入る,出る);
    }

    /// <summary>移る家族.集める と同じ決まり。大人と、その相手と、18 歳未満の子。親のいない子は入れない。</summary>
    private static void 入る家族(人口 人口,世帯 世帯,int 番,List<int>結果){
        結果.Clear();
        var 終わり=世帯.始め+世帯.人数;
        if(人口.人[番] is { 年齢:<18,相手:<0 } 子){
            番=-1;
            for(var 印=世帯.始め;印<終わり&&!世帯.施設;印++){
                if((印==子.父||印==子.母)&&人口.人[印].年齢>=18){ 番=印; }
            }
            if(番<0){ return; }
        }
        結果.Add(番);
        if(世帯.施設){ return; }
        var 相手=人口.人[番].相手;
        if(相手>=0){ 結果.Add(相手); }
        for(var 印=世帯.始め;印<終わり;印++){
            ref readonly var 一人=ref 人口.人[印];
            if(一人 is { 年齢:<18,相手:<0 }&&(一人.父==番||一人.母==番||(相手>=0&&(一人.父==相手||一人.母==相手)))){ 結果.Add(印); }
        }
    }

    /// <summary>出ていく人の決まりと同じ。世帯主、夫婦の片方、1 人の家の人、18 歳未満は家ごと、ほかの人は 1 人で出る。施設の人は出ない。</summary>
    private static void 出る家族(世帯 世帯,int 番,in 人 人,List<int>結果){
        結果.Clear();
        if(世帯.施設){ return; }
        if(人.世帯主||人.相手>=0||世帯.人数==1||人.年齢<18){
            結果.AddRange(Enumerable.Range(世帯.始め,世帯.人数));
        }else{
            結果.Add(番);
        }
    }
}
