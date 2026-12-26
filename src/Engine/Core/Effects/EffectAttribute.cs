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

/// <summary>
/// 状態を持たない粒。番号と経過時間から粒を 1 つ返す段に付ける。決まった数の粒が、生まれては消えるのをくり返す。
/// 値を保存しないので、好きな時刻の絵をその場で出せる。GPU の計算機能がない機材でも動く。粒は、置いた物に付いて動く。
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class EffectLoopAttribute:Attribute {
    /// <summary>同時に出ている粒の数を持つ、効果の値の名前。</summary>
    public string?Count { get; set; }
    /// <summary>粒 1 つの寿命（秒）を持つ、効果の値の名前。1 刻みから 4,095 刻みに丸める。</summary>
    public string?Life { get; set; }
}

/// <summary>描き方。</summary>
public enum EffectLook {
    /// <summary>光を足す（火花、炎、魔法）。重なる順番によらない。</summary>
    Glow,
    /// <summary>光を受けて、後ろを隠す（煙、ほこり、雪）。奥から順に描く。</summary>
    Smoke,
    /// <summary>粒を順につないだ帯。<c>EffectRibbon</c> を返す段は、いつもこれになる。</summary>
    Ribbon,
    /// <summary>粒ごとに置く立体。<c>EffectMesh</c> を返す段は、いつもこれになる。</summary>
    Mesh,
    /// <summary>立体の格子に詰まった煙と炎。<c>EffectFog</c> を返す段は、いつもこれになる。</summary>
    Fog,
    /// <summary>立体の格子に入った水。<c>EffectLiquid</c> を返す段は、いつもこれになる。</summary>
    Liquid
}

/// <summary>描く段の設定。省くと、光を足す。</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class EffectDrawAttribute:Attribute {
    public EffectLook Look { get; set; }
    /// <summary><c>EffectMesh</c> を返す段で使う形。<c>Cube</c> か <c>Sphere</c>、またはモデルのアセットの場所。</summary>
    public string?Mesh { get; set; }
    /// <summary><c>EffectFog</c> と <c>EffectLiquid</c> を返す段で使う、煙や水の濁りの反射率を持つ効果の値の名前（<c>Vector3</c>）。省くと白。</summary>
    public string?Color { get; set; }
    /// <summary><c>EffectFog</c> を返す段で使う、いちばん熱い所の明るさ（nit）を持つ効果の値の名前（<c>float</c>）。省くと光らない。</summary>
    public string?Fire { get; set; }
    /// <summary><c>EffectLiquid</c> を返す段で使う、1 m 進む間に光をさえぎる濁りの濃さを持つ効果の値の名前（<c>float</c>）。省くと、濁りのない水になる。</summary>
    public string?Murk { get; set; }
}

/// <summary>
/// 効果の中で宣言した struct を、立体の格子の目 1 つにする。置いた物ごとに、世界の軸にそろった箱を 1 つ持つ。
/// 小数の値は、次の刻みまで残る。<c>int</c> と <c>uint</c> の値は、刻みの初めに 0 になり、粒が足した合計を入れる。
/// </summary>
[AttributeUsage(AttributeTargets.Struct)]
public sealed class EffectVolumeAttribute:Attribute {
    /// <summary>箱の大きさ（m）を持つ、効果の値の名前（<c>Vector3</c>）。箱の中心は、置いた物の場所。</summary>
    public string?Size { get; set; }
    /// <summary>いちばん長い辺の目の数を持つ、効果の値の名前（<c>int</c>）。</summary>
    public string?Resolution { get; set; }
    /// <summary>箱 1 つの目の数の上限。超える箱は、全体を粗くする。</summary>
    public int Cells { get; set; }=500_000;
    /// <summary>同時に動く箱の数。これより多く置いた物には、箱ができない。</summary>
    public int Boxes { get; set; }=1;
}

/// <summary>格子の段を、1 刻みに何度も続けて動かす。何度目かは <c>EffectCell.Turn</c> で分かる。</summary>
/// <param name="Count">動かす回数。</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class EffectRepeatAttribute(int Count):Attribute {
    public int Count { get; }=Count;
    /// <summary>
    /// 市松模様の片方ずつを、交互に動かす。1 度に動くのは <c>(R+U+F+Turn)%2==0</c> の目だけで、書いた値を、すぐ次の回で隣が読む。
    /// 段の中で読んでよいのは、すぐ隣の 6 つの目だけである。
    /// </summary>
    public bool Checkerboard { get; set; }
}
