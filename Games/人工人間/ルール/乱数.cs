using CSharpGameEngine.Core;

namespace 人工人間;

/// <summary>種と番号から決まる乱数の列。どの順番で、何本の作業で作っても同じ値になる。</summary>
internal struct 乱数(ulong 種,ulong 用途,ulong 番号) {
    private DeterministicRandom 元=new(混ぜる(混ぜる(混ぜる(種)+用途)+番号));

    private static ulong 混ぜる(ulong 値){
        値+=0x9E3779B97F4A7C15UL;
        値=(値^(値>>30))*0xBF58476D1CE4E5B9UL;
        値=(値^(値>>27))*0x94D049BB133111EBUL;
        return 値^(値>>31);
    }

    /// <summary>0 以上、上限未満。</summary>
    internal int 整数(int 上限)=>this.元.Next(上限);
}

/// <summary>重みに比例して番号を引く。重みは整数に直して持つので、機械によって結果が変わらない。</summary>
internal sealed class くじ {
    private const int 目盛=1_000_000_000;
    private readonly int[]累計;

    internal くじ(ReadOnlySpan<double>重み){
        var 合計=0.0;
        foreach(var 値 in 重み){ 合計+=値; }
        this.空=合計<=0;
        this.累計=new int[重み.Length];
        var 今=0.0;
        for(var 番=0;番<重み.Length;番++){
            今+=重み[番];
            if(!this.空){ this.累計[番]=(int)Math.Round(今/合計*目盛); }
        }
    }

    internal bool 空{ get; }

    internal int 引く(ref 乱数 乱数){
        if(this.空){ throw new InvalidOperationException("重みがすべて 0 のくじは引けない"); }
        var 値=乱数.整数(目盛);
        var (低,高)=(0,this.累計.Length-1);
        while(低<高){
            var 中=(低+高)>>1;
            if(this.累計[中]>値){
                高=中;
            }else{
                低=中+1;
            }
        }
        return 低;
    }
}

/// <summary>くじの用途。用途が違えば、同じ人と月でも別のくじになる。10〜12 は、人口の作り方が使っている。</summary>
internal static class 用途 {
    internal const ulong 始めの遺伝=20,いない親=21,いない相手=22,子の遺伝=23,生まれ月=24,出産=30,死亡=31,子の性別=32,学ぶ=40,働く=41,応募=42,雇う=43,収入=44,始めの仕事=45,移る=46,移る単位=47,転入の遺伝=48,好み=49,場を使う=50,交際=51,離婚=52,子を持つ=53,価値観=54,始めの価値観=55,始めの望み=56,通いながら働く=57,出産の後の仕事=58,雇われ方=59,結婚の後の仕事=61,始めの結婚=62,独立=63,施設=64,親の家=65,ためらい=66,始めのアプリ=67,感染症=68,使うかの答え=69,始めの学校=71,出会い=70,属性=1000,犯罪=1001,前科の不採用=1002;
}
