namespace 人工人間.試験の道具;

/// <summary>統計を 1 回だけ読む。</summary>
internal static class 共有 {
    internal static readonly string 根=見つける();
    internal static readonly 人口の統計 統計=new(根);
    internal static readonly 単純な作り方 作り方=new(統計);
    internal static readonly List<目標の表>使った表=目標.使った表(統計);
    private static readonly Lazy<List<目標の表>>取っておいた物=new(static ()=>目標.取っておいた表(根,統計));
    /// <summary>使う試験だけが開く。保管場所へ移した後も、ほかの試験は保管場所なしで動く。</summary>
    internal static List<目標の表>取っておいた表=>取っておいた物.Value;

    private static string 見つける(){
        for(var 所=new DirectoryInfo(AppContext.BaseDirectory);所 is not null;所=所.Parent){
            var 候補=Path.Combine(所.FullName,"統計");
            if(Directory.Exists(Path.Combine(候補,"一宮市"))){ return 候補; }
        }
        throw new DirectoryNotFoundException("統計の置き場が見つからない");
    }
}

internal sealed class 人を比べる:IEqualityComparer<人> {
    internal static readonly 人を比べる これ=new();
    public bool Equals(人 甲,人 乙)=>甲.Equals(乙);
    public int GetHashCode(人 人)=>人.GetHashCode();
}
