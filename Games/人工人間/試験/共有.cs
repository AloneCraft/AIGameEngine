namespace 人工人間.試験の道具;

/// <summary>統計を 1 回だけ読む。</summary>
internal static class 共有 {
    internal static readonly string 根=見つける();
    internal static readonly 人口の統計 統計=new(根);
    internal static readonly 単純な作り方 作り方=new(統計);
    internal static readonly List<目標の表>使った表=目標.使った表(統計);
    private static readonly Lazy<List<目標の表>>取っておいた物=new(static ()=>目標.取っておいた表(根,統計));
    internal static readonly bool 取っておいた表がある=目標.取っておく置き場(根) is not null;
    /// <summary>使う試験だけが開く。「取っておいた表の試験」だけが、これを使ってよい。</summary>
    internal static List<目標の表>取っておいた表=>取っておいた物.Value;
    /// <summary>作り物の町で採点の道具を試す時の表。保管場所がなければ、使った表だけになる。</summary>
    internal static IEnumerable<目標の表>試す表(){
        if(取っておいた表がある){ return 使った表.Concat(取っておいた表); }
        return 使った表;
    }

    private static string 見つける(){
        for(var 所=new DirectoryInfo(AppContext.BaseDirectory);所 is not null;所=所.Parent){
            var 候補=Path.Combine(所.FullName,"統計");
            if(Directory.Exists(Path.Combine(候補,"一宮市"))){ return 候補; }
        }
        throw new DirectoryNotFoundException("統計の置き場が見つからない");
    }
}

/// <summary>取っておく表の中を足し合わせる試験。保管場所がない時は、動かさなかったことを理由と一緒に表示する。</summary>
internal sealed class 取っておいた表の試験Attribute:FactAttribute {
    public 取っておいた表の試験Attribute(){
        if(!共有.取っておいた表がある){ this.Skip="取っておく表がない。環境変数 STATISTICS_VAULT に保管場所を書いた時だけ動かす"; }
    }
}

internal sealed class 人を比べる:IEqualityComparer<人> {
    internal static readonly 人を比べる これ=new();
    public bool Equals(人 甲,人 乙)=>甲.Equals(乙);
    public int GetHashCode(人 人)=>人.GetHashCode();
}
