using System.Runtime.InteropServices;

namespace 人工人間;

/// <summary>
/// 遺伝の素。特性ごとに数を 1 つ持つ。元の集団の平均を 0、散らばり（標準偏差）を 65,536 とする。
/// 生まれた時に 1 回だけ作り、その後は変えない。身長などの表に出る値ではない。
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct 遺伝 {
    public int 身長;
    public int 体格;
    public int 代謝;
    public int 体の特徴;
    public int 健康リスク;
    public int 知能;
    public int 衝動性;
    public int 動機の強さ;

    internal static readonly string[]名=["身長","体格","代謝","体の特徴","健康リスク","知能","衝動性","動機の強さ"];
    internal const int 数=8,単位=1<<16;

    internal static Span<int>並び(ref 遺伝 元)=>MemoryMarshal.CreateSpan(ref 元.身長,数);
}

/// <summary>
/// 遺伝の渡し方。子は、両親の平均に、新しい散らばりを足した値になる。新しい散らばりの分散は、元の集団の半分とする。
/// 特性どうしの結びつきも、同じ割合で渡る。計算は整数だけで行う。
/// </summary>
internal sealed class 遺伝の決まり {
    /// <summary>1/√2 を 65,536 倍した値。</summary>
    private const long 半分の散らばり=46341;
    /// <summary>独立なくじを、結びつきのある組へ直す重み。下三角で、65,536 倍してある。</summary>
    private readonly long[,]重み=new long[遺伝.数,遺伝.数];

    /// <summary>特性どうしは無関係と置く［仮定］。結びつきの強さの根拠を、まだ集めていないためである。</summary>
    internal static 遺伝の決まり 無関係{ get; }=new(new double[遺伝.数,遺伝.数]);

    /// <param name="結びつき">特性どうしの相関。対角は見ない。左下だけを使う。</param>
    internal 遺伝の決まり(double[,]結びつき){
        var 下=new double[遺伝.数,遺伝.数];
        for(var 行=0;行<遺伝.数;行++){
            for(var 列=0;列<=行;列++){
                var 値=結びつき[行,列];
                if(行==列){ 値=1; }
                for(var 前=0;前<列;前++){ 値-=下[行,前]*下[列,前]; }
                if(行!=列){
                    下[行,列]=値/下[列,列];
                }else if(値<=0){
                    throw new ArgumentException("成り立たない結びつき");
                }else{
                    下[行,列]=Math.Sqrt(値);
                }
                this.重み[行,列]=(long)Math.Round(下[行,列]*遺伝.単位);
            }
        }
    }

    /// <summary>親の分からない人。元の集団から引く。</summary>
    internal 遺伝 始祖(乱数 乱数)=>this.散らばり(ref 乱数);

    internal 遺伝 子(遺伝 父,遺伝 母,乱数 乱数){
        var 結果=this.散らばり(ref 乱数);
        var 甲=遺伝.並び(ref 父);
        var 乙=遺伝.並び(ref 母);
        var 先=遺伝.並び(ref 結果);
        // 割り切れない半端は、くじで上か下へ寄せる。いつも同じ側へ寄せると、世代ごとに平均がずれる。
        var 半端=乱数.整数(1<<遺伝.数);
        for(var 番=0;番<先.Length;番++){
            先[番]=(int)((先[番]*半分の散らばり+(1<<15))>>16)+((甲[番]+乙[番]+((半端>>番)&1))>>1);
        }
        return 結果;
    }

    private 遺伝 散らばり(ref 乱数 乱数){
        Span<long>元=stackalloc long[遺伝.数];
        foreach(ref var 値 in 元){
            // 一様なくじ 12 本の和は、分散がちょうど 1 になり、正規分布に近い。
            var 和=12-12*遺伝.単位;
            for(var 本=0;本<12;本++){ 和+=2*乱数.整数(遺伝.単位); }
            値=和>>1;
        }
        遺伝 結果=default;
        var 先=遺伝.並び(ref 結果);
        for(var 行=0;行<先.Length;行++){
            var 和=1L<<15;
            for(var 列=0;列<=行;列++){ 和+=this.重み[行,列]*元[列]; }
            先[行]=(int)(和>>16);
        }
        return 結果;
    }

    /// <summary>
    /// 始めの住民の遺伝の素。上の世代から順に作るので、一緒に暮らす親子ときょうだいは、始めから似ている。
    /// 家にいない親は、残った親ごとに 1 人と置き、元の集団から引く。
    /// </summary>
    internal 遺伝[]始めの住民(人口 人口,ulong 種){
        var 全員=人口.人;
        var 結果=new 遺伝[全員.Length];
        var 順=Enumerable.Range(0,全員.Length).ToArray();
        // 親は必ず子より年上なので、年上から作れば、親が先にできている。
        Array.Sort(Array.ConvertAll(順,番=>(人口の統計.最高年齢-全員[番].年齢)*(long)全員.Length+番),順);
        foreach(var 番 in 順){
            ref readonly var 人=ref 全員[番];
            乱数 自分=new(種,用途.始めの遺伝,(ulong)番);
            if(人.役==役.きょうだい){
                // きょうだいだけの家では、2 人の親がどちらも家にいない。
                結果[番]=this.子(this.始祖(new(種,用途.いない親,(ulong)人.世帯*2)),this.始祖(new(種,用途.いない親,(ulong)人.世帯*2+1)),自分);
            }else if(人.父<0&&人.母<0){
                結果[番]=this.始祖(自分);
            }else{
                結果[番]=this.子(親(人.父,人.母),親(人.母,人.父),自分);
            }
        }
        return 結果;
        遺伝 親(int いる,int もう一方){
            if(いる>=0){ return 結果[いる]; }
            return this.いない親(種,もう一方);
        }
    }

    /// <summary>子の父が分からない時の、父の遺伝の素。同じ母のきょうだいでは、同じ人とする。</summary>
    internal 遺伝 いない親(ulong 種,long 残った親の番号)=>this.始祖(new(種,用途.いない相手,(ulong)残った親の番号));
}
