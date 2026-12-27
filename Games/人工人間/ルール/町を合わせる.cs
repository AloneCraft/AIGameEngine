namespace 人工人間;

/// <summary>本命の作り方の 2 段目。家族の種類ごとに町へ置き、同じ種類の世帯を町の間で入れ替えて、町ごとの年齢の表に合わせる。</summary>
internal sealed class 町を合わせる {
    private const int 種類の数=6;
    private readonly double[]年齢の目標;
    private readonly double[]家族の目標;
    private readonly 年齢の区切り 区切り;
    private readonly double[]町の人;
    private readonly long[]受け入れ;

    internal 町を合わせる(人口の統計 統計){
        var 表=目標.使った表(統計).ToDictionary(static 表=>表.名,static 表=>表.目標);
        this.年齢の目標=表["町ごとの性別と年齢"];
        this.家族の目標=表["町ごとの家族の種類"];
        this.区切り=new(統計.町と年齢の表.値の列);
        this.町の人=統計.町の人;
        this.受け入れ=[..Enumerable.Range(0,4096).Select(static 番=>(long)Math.Round(-Math.Log((番+0.5)/4096)*1024))];
    }

    internal static int 町の種類(int 家族の番号)=>家族の番号 switch{ 家族の種類.夫婦のみ=>0,家族の種類.夫婦と子=>1,<=家族の種類.女親と子=>2,<=家族の種類.ほかの親族のみ=>3,家族の種類.非親族を含む=>4,_=>5 };

    internal void する(人口 人口,ulong 種,int 回数){
        乱数 乱数=new(種,11,0);
        var 町の数=this.町の人.Length;
        var 組=new List<int>[種類の数+1];
        for(var 番=0;番<組.Length;番++){ 組[番]=[]; }
        for(var 番号=0;番号<人口.世帯.Length;番号++){
            var 種類=家族の種類.調べる(人口.家族(番号));
            if(種類<0){
                組[種類の数].Add(番号);
            }else{
                組[町の種類(種類)].Add(番号);
            }
        }
        var 町の世帯の人=new double[町の数];
        for(var 番=0;番<種類の数;番++){
            混ぜる(組[番],ref 乱数);
            this.置く(人口,組[番],[..Enumerable.Range(0,町の数).Select(町=>this.家族の目標[町*種類の数+番])]);
            foreach(var 番号 in 組[番]){ 町の世帯の人[人口.世帯[番号].町]+=人口.世帯[番号].人数; }
        }
        // 施設の人は、町の人数に対して足りない分に比例して置く。
        this.置く(人口,組[種類の数],[..Enumerable.Range(0,町の数).Select(町=>Math.Max(0,this.町の人[町]-町の世帯の人[町]))]);

        外れ 外れ=new(this.年齢の目標);
        foreach(ref readonly var 人 in 人口.人.AsSpan()){ 外れ.足す(this.欄(人口.世帯[人.世帯].町,人)); }
        const int 段=20;
        for(var 段番=0;段番<段;段番++){
            外れ.強さ(8*Math.Pow(1.3,段番));
            for(var 回=0;回<回数/段;回++){
                var 甲=乱数.整数(人口.世帯.Length);
                long 変化;
                if(人口.世帯[甲].施設){
                    // 施設の人は、1 人だけでほかの町へ移れる。
                    var 前=人口.世帯[甲].町;
                    変化=this.移す(人口,甲,乱数.整数(町の数),外れ);
                    if(変化>this.受け入れ[乱数.整数(4096)]){ this.移す(人口,甲,前,外れ); }
                    continue;
                }
                var 同じ組=組[町の種類(家族の種類.調べる(人口.家族(甲)))];
                var 乙=同じ組[乱数.整数(同じ組.Count)];
                var (甲の町,乙の町)=(人口.世帯[甲].町,人口.世帯[乙].町);
                if(甲の町==乙の町){ continue; }
                変化=this.移す(人口,甲,乙の町,外れ)+this.移す(人口,乙,甲の町,外れ);
                if(変化<=this.受け入れ[乱数.整数(4096)]){ continue; }
                this.移す(人口,甲,甲の町,外れ);
                this.移す(人口,乙,乙の町,外れ);
            }
        }
    }

    private static void 混ぜる(List<int>並び,ref 乱数 乱数){
        for(var 番=並び.Count-1;番>0;番--){
            var 先=乱数.整数(番+1);
            (並び[番],並び[先])=(並び[先],並び[番]);
        }
    }

    private void 置く(人口 人口,List<int>並び,double[]重み){
        var 数=世帯を合わせる.割り振る(重み,並び.Count);
        var 次=0;
        for(var 町=0;町<数.Length;町++){
            for(var 番=0;番<数[町];番++){ 人口.世帯[並び[次++]].町=(short)町; }
        }
    }

    private int 欄(int 町,in 人 人)=>(町*2+人.性)*this.区切り.数+this.区切り.位置(人.年齢);

    private long 移す(人口 人口,int 番号,int 先,外れ 外れ){
        var 元=人口.世帯[番号].町;
        long 変化=0;
        foreach(ref readonly var 人 in 人口.家族(番号)){ 変化+=外れ.引く(this.欄(元,人))+外れ.足す(this.欄(先,人)); }
        人口.世帯[番号].町=(short)先;
        return 変化;
    }
}
