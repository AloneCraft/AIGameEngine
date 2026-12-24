namespace CSharpGameEngine.Effects;

/// <summary>視覚効果 1 つ。中に粒の値と、粒を動かす段（公開の静的メソッド）を書く。</summary>
[AttributeUsage(AttributeTargets.Struct)]
public sealed class EffectAttribute:Attribute {
    /// <summary>同時に生きていられる粒の数。</summary>
    public int Capacity { get; set; }=1024;
}

/// <summary>粒が生まれる段の、数の決め方。どちらも、効果の値の名前を <c>nameof</c> で書く。出来事を受ける段では、省くと 1 件につき 1 個になる。</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class EffectBirthAttribute:Attribute {
    /// <summary>1 秒に生まれる数。</summary>
    public string?PerSecond { get; set; }
    /// <summary>置いたとき、または出来事 1 件につき、まとめて生まれる数。</summary>
    public string?Count { get; set; }
}

/// <summary>描き方。</summary>
public enum EffectLook {
    /// <summary>光を足す（火花、炎、魔法）。重なる順番によらない。</summary>
    Glow,
    /// <summary>光を受けて、後ろを隠す（煙、ほこり、雪）。奥から順に描く。</summary>
    Smoke
}

/// <summary>描く段の設定。省くと、光を足す。</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class EffectDrawAttribute:Attribute {
    public EffectLook Look { get; set; }
}
