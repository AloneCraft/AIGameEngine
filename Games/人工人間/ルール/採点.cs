namespace 人工人間;

internal delegate void 数え方(人口 人口,int[]数);

/// <summary>統計の 1 つの表と、作った住民から同じ表を数える方法。</summary>
internal sealed record 目標の表(string 名,bool 取っておいた,string[]欄の名,double[]目標,数え方 数え方) {
    internal int[]数える(人口 人口){
        var 数=new int[this.目標.Length];
        this.数え方(人口,数);
        return 数;
    }
}

/// <summary>1 つの表の結果。取っておいた表では、どの欄が外れたかを知らせない。</summary>
internal sealed record 表の結果(string 名,bool 取っておいた,int 大きい欄,int 大きい欄の外れ,int 小さい欄,int 小さい欄の外れ,double 大きい欄の中央値,double 大きい欄の最大,string 最も外れた欄) {
    internal const double 使った表の線=0.01,取っておいた表の線=0.10;
    internal const int 大きい欄の下限=1000,小さい欄の線=10;

    /// <summary>単純な作り方より小さいかは、ここでは見ない。二つの作り方を並べる側で見る。</summary>
    internal bool 合格{
        get{
            if(this.取っておいた){ return this.大きい欄>0&&this.大きい欄の中央値<=取っておいた表の線; }
            return this.大きい欄の外れ==0&&this.小さい欄の外れ==0;
        }
    }
}

internal sealed record 採点の結果(IReadOnlyList<表の結果>表,SortedDictionary<string,int>あり得ない,double 写しの割合) {
    internal bool 使った表は合格=>this.表.Where(static 表=>!表.取っておいた).All(static 表=>表.合格);
    internal bool 取っておいた表は合格=>this.表.Where(static 表=>表.取っておいた).All(static 表=>表.合格);
    internal bool 合格=>this.あり得ない.Count==0&&this.使った表は合格&&this.取っておいた表は合格;
}

internal static class 採点 {
    internal static 採点の結果 する(人口 人口,IReadOnlyList<目標の表>表,int 町の数){
        var 結果=new 表の結果[表.Count];
        Parallel.For(0,表.Count,番=>結果[番]=比べる(表[番],表[番].数える(人口)));
        return new(結果,あり得ない物.数える(人口,町の数),写しの割合(人口));
    }

    internal static 表の結果 比べる(目標の表 表,ReadOnlySpan<int>数){
        List<double>大きい=[];
        var (小さい,小外れ,大外れ,最大,最も)=(0,0,0,0.0,"");
        for(var 番=0;番<数.Length;番++){
            var 差=Math.Abs(数[番]-表.目標[番]);
            // 線に対する外れの大きさ。1 を超えたら外れ。
            double 比;
            if(表.目標[番]>=表の結果.大きい欄の下限){
                大きい.Add(差/表.目標[番]);
                比=大きい[^1]/表の結果.使った表の線;
                if(比>1){ 大外れ++; }
            }else{
                小さい++;
                比=差/表の結果.小さい欄の線;
                if(比>1){ 小外れ++; }
            }
            if(比>最大){
                最大=比;
                最も=$"{表.欄の名[番]}（統計 {表.目標[番]:F0}、作った {数[番]}）";
            }
        }
        大きい.Sort();
        if(表.取っておいた){ 最も=""; }
        return new(表.名,表.取っておいた,大きい.Count,大外れ,小さい,小外れ,中央値(大きい),大きい.LastOrDefault(),最も);
    }

    internal const int 見本の回数=200;

    /// <summary>
    /// 見本の調査の表の合格の線。正しい人口でも 20 回に 19 回は収まる揺れの範囲に入り、かつ単純な作り方の最も小さい外れより小さい。
    /// </summary>
    /// <param name="揺れ">小さい順に並べた、見本の揺れだけの外れ。</param>
    internal static bool 見本の合格(表の結果 結果,double[]揺れ,double 単純の最小)=>結果.大きい欄>0&&結果.大きい欄の中央値<=揺れの上限(揺れ)&&結果.大きい欄の中央値<単純の最小;

    internal static double 揺れの上限(double[]揺れ)=>揺れ[(揺れ.Length*19+19)/20-1];

    /// <summary>就業構造基本調査の 1 世帯が、市の何世帯分にあたるか。表の細かい欄の値と、愛知県で調べた戸数から見積もった［推定］。</summary>
    internal const int 見本の重み=200;

    /// <summary>
    /// 住宅・土地統計調査の 1 世帯が、市の何世帯分にあたるか。愛知県の人口 30 万以上の市の、公式の標準誤差（5,000 世帯の欄で、2023 年が 9.83%、2018 年が 9.85%）から求めた。
    /// 地区ごとに選ぶことで増える誤差も、この中に入っている。
    /// </summary>
    internal const int 住宅の調査の重み=49;

    /// <summary>
    /// 住民から同じ大きさの見本を取り、その見本の表と住民全員の表を比べる。住民が完全に正しくても出る外れの大きさが分かる。
    /// 小さい順に返す。見本の世帯は、どれも同じ確率で選ぶ。本物の調査は地区ごとに選ぶので、揺れはこれより大きいと思われる。
    /// </summary>
    internal static double[]見本の揺れ(目標の表 表,人口 人口,int 重み,int 回数,乱数 乱数,int 単位=100){
        var 普通=Enumerable.Range(0,人口.世帯.Length).Where(番=>!人口.世帯[番].施設).ToArray();
        var 全員=表.数える(人口);
        var 結果=new double[回数];
        for(var 回=0;回<回数;回++){
            List<世帯>世帯=[];
            List<人>人=[];
            for(var 番=0;番<普通.Length/重み;番++){
                // 選んだ世帯を先頭へ寄せ、同じ世帯を 2 度選ばないようにする。
                var 先=番+乱数.整数(普通.Length-番);
                (普通[番],普通[先])=(普通[先],普通[番]);
                世帯.Add(new(){ 始め=人.Count,人数=人口.世帯[普通[番]].人数 });
                人.AddRange(人口.家族(普通[番]));
            }
            // 調査の表と同じ単位に丸める。
            double[]見本=[..表.数える(new([..人],[..世帯])).Select(数=>Math.Round(数*重み/(double)単位)*単位)];
            結果[回]=比べる(表 with{ 目標=見本 },全員).大きい欄の中央値;
        }
        Array.Sort(結果);
        return 結果;
    }

    internal static double 中央値(List<double>並び){
        if(並び.Count==0){ return 0; }
        return (並び[(並び.Count-1)/2]+並び[並び.Count/2])/2;
    }

    /// <summary>3 人以上の世帯のうち、全員の性別、年齢、配偶関係、学歴、仕事、所得の区切りまで同じ世帯がほかにもある割合。</summary>
    internal static double 写しの割合(人口 人口){
        Dictionary<UInt128,int>回数=[];
        List<UInt128>印=[];
        for(var 番号=0;番号<人口.世帯.Length;番号++){
            if(人口.世帯[番号].人数<3){ continue; }
            UInt128 値=(ulong)人口.世帯[番号].人数;
            foreach(ref readonly var 人 in 人口.家族(番号)){
                var 欄=(ulong)人.役|(ulong)人.性<<8|(ulong)人.年齢<<16|(ulong)人.配偶<<24|(ulong)人.学歴<<32|(ulong)人.働き<<40|(ulong)人.産業<<48|(ulong)所得の区切り(人.年収)<<56;
                値=(値^欄)*new UInt128(0x0000000001000000,0x000000000000013B);
                値^=値>>61;
            }
            印.Add(値);
            回数[値]=回数.GetValueOrDefault(値)+1;
        }
        if(印.Count==0){ return 0; }
        return 印.Count(値=>回数[値]>1)/(double)印.Count;
    }

    internal static int 所得の区切り(int 万円){
        var 区=0;
        while(区+1<人口の統計.所得の数&&万円>=人口の統計.所得の下限[区+1]){ 区++; }
        return 区;
    }
}
