namespace CSharpGameEngine.Effects;

/// <summary>視覚効果 1 つ。中に粒の値と、粒を動かす段（公開の静的メソッド）を書く。</summary>
[AttributeUsage(AttributeTargets.Struct)]
public sealed class EffectAttribute:Attribute {
    /// <summary>同時に生きていられる粒の数。</summary>
    public int Capacity { get; set; }=1024;
}
