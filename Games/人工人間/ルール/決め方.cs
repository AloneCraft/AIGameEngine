namespace 人工人間;

/// <summary>どの決定かの種類。理由の記録に残す。</summary>
internal enum 決定:byte { なし,中学の後,高校の後,大学の後,仕事が終わる,探し続けるか,働き始めるか,定年,どこに応募するか }

/// <summary>
/// すべての行動に共通の決め方。気づく、思いつく、できない物を外す、見込む、選ぶ、行う、覚える、の 7 段のうち、
/// 「外す」「見込む」「選ぶ」をここで行う。気づくと思いつくは、決定ごとの処理が候補を並べて渡す。
/// 見込みは、足りなさの変化と重みの和を、1,000 を 1 とする整数で持つ。小数を使わないので、機械によって結果が変わらない。
/// </summary>
internal static class 決め方 {
    internal const int 一=1000;
    /// <summary>候補の数の上限。</summary>
    internal const int 最多=12;
    /// <summary>
    /// 見込みの差が、この値だけ大きい候補は、2 倍選ばれやすい。小さいほど、良い物ばかりを選ぶ。
    /// 良い物ほど当たりやすいくじにして、見えない事情を表す［推奨、Behavior の 5 段目］。
    /// </summary>
    internal const int 倍になる差=一/2;
    private const int 目盛=1<<30;
    /// <summary>2 の、-k/16 乗。</summary>
    private static readonly int[]端数=[..Enumerable.Range(0,16).Select(static 番=>(int)Math.Round(Math.Pow(2,-番/16.0)*目盛))];

    /// <summary>選んだ候補の番号。できる候補がなければ -1。</summary>
    internal static int 選ぶ(ReadOnlySpan<int>見込み,ReadOnlySpan<bool>できる,ref 乱数 乱数,out 理由 理由){
        if(見込み.Length>最多||見込み.Length!=できる.Length){ throw new ArgumentException("候補の数がおかしい"); }
        理由=default;
        var 最高=int.MinValue;
        for(var 番=0;番<見込み.Length;番++){
            if(できる[番]&&見込み[番]>最高){ 最高=見込み[番]; }
        }
        if(最高==int.MinValue){ return -1; }
        Span<long>重み=stackalloc long[見込み.Length];
        long 合計=0;
        for(var 番=0;番<見込み.Length;番++){
            if(!できる[番]){ continue; }
            重み[番]=重さ(最高-見込み[番]);
            合計+=重み[番];
        }
        var 値=(long)乱数.整数(目盛)*合計/目盛;
        var 選んだ=-1;
        for(var 番=0;番<見込み.Length;番++){
            if(!できる[番]){ continue; }
            選んだ=番;
            if(値<重み[番]){ break; }
            値-=重み[番];
        }
        理由=new(){ 候補=(byte)見込み.Length,選んだ=(byte)選んだ,見込み=見込み[選んだ],最高=最高 };
        return 選んだ;
    }

    /// <summary>くじを引かずに、1 つの候補が選ばれる割合（10 億分の 1）を計算する。</summary>
    internal static int 割合(ReadOnlySpan<int>見込み,ReadOnlySpan<bool>できる,int 選ぶ番){
        if(!できる[選ぶ番]){ return 0; }
        var 最高=int.MinValue;
        for(var 番=0;番<見込み.Length;番++){
            if(できる[番]){ 最高=Math.Max(最高,見込み[番]); }
        }
        long 合計=0;
        for(var 番=0;番<見込み.Length;番++){
            if(できる[番]){ 合計+=重さ(最高-見込み[番]); }
        }
        return (int)(重さ(最高-見込み[選ぶ番])*1_000_000_000L/合計);
    }

    /// <summary>最高との差から、くじの重さ。差が「倍になる差」だけ増えるごとに半分になる。</summary>
    internal static long 重さ(int 差){
        var 段=(long)差*16/倍になる差;
        if(段>=16*30){ return 1; }
        return Math.Max(1,端数[(int)(段%16)]>>(int)(段/16));
    }

    /// <summary>2 つの候補のうち、1 つ目を選ぶ割合が、決めた割合になる見込みの差。校正に使う。</summary>
    internal static int 割合になる差(double 割合){
        割合=Math.Clamp(割合,1e-6,1-1e-6);
        return (int)Math.Round(Math.Log2(割合/(1-割合))*倍になる差);
    }
}

/// <summary>1 つの決定の理由。同じ見込みとくじから、同じ選択を計算し直せる。</summary>
public struct 理由 {
    public int 月;
    public int 見込み;
    public int 最高;
    public byte 何;
    public byte 候補;
    public byte 選んだ;
}
