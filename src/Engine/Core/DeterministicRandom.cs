namespace CSharpGameEngine.Core;
/// <summary>
/// 状態が値として持てる乱数（splitmix64）。ECS のコンポーネントや保存データに <see cref="State"/> を入れると、読み直しても同じ続きになる。
/// </summary>
/// <remarks>システムを並列にしてよいかの判定（GameSystemParallelAnalyzer）は、<see cref="Next"/> が自分の <see cref="State"/> だけを書き換えると決めて扱う。静的な値などを足すときは、判定も直す。</remarks>
public struct DeterministicRandom(ulong State) {
    public ulong State=State;
    /// <summary>0 以上 <paramref name="Limit"/> 未満。<paramref name="Limit"/> が 1 以下なら 0。</summary>
    public int Next(int Limit){
        var Value=this.State+=0x9E3779B97F4A7C15UL;
        Value=(Value^(Value>>30))*0xBF58476D1CE4E5B9UL;
        Value=(Value^(Value>>27))*0x94D049BB133111EBUL;
        Value^=Value>>31;
        return Limit<=1?0:(int)(Value%(ulong)Limit);
    }
}
