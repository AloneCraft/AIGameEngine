namespace CSharpGameEngine.Effects;

/// <summary>
/// 粒の計算 1 回に渡す見出し。<c>Params</c> の先頭に、この順で並ぶ。<c>…At</c> は、どれも置き場の中の語の番号。
/// CPU、エンジンの共通の計算、効果ごとの計算が、この並びを共有する。
/// </summary>
public struct EffectPlan {
    /// <summary>直接の呼び出しで計算する数。間接の呼び出しでは使わない。</summary>
    public uint Count;
    public uint Capacity;
    /// <summary>粒を読む側と書く側の先頭。粒 I の W 番目の語は <c>Data[At+W*Capacity+I]</c> にある。</summary>
    public uint FromAt;
    public uint ToAt;
    /// <summary>生きている粒の番号を詰めた一覧。</summary>
    public uint FromListAt;
    public uint ToListAt;
    /// <summary>一覧の長さ。</summary>
    public uint FromAliveAt;
    public uint ToAliveAt;
    /// <summary>この刻みで計算する粒の数（生き残り + 生まれた物）。</summary>
    public uint TotalAt;
    /// <summary>置き場が足りずに生まれなかった粒の合計。</summary>
    public uint DroppedAt;
    /// <summary>前から足す計算の作業場所。</summary>
    public uint SumsAt;
    public uint AgeWord;
    public uint LifeWord;
    public uint OwnerWord;
    /// <summary>生まれる数と、<c>Given</c> の中の生まれる記録の先頭と数。</summary>
    public uint Born;
    public uint BirthsAt;
    public uint Births;
    /// <summary>置いた物 1 つの行の語の数と、行の数。</summary>
    public uint RowWords;
    public uint Rows;
    public uint Tick;
    /// <summary>1 なら、残っている粒を捨てて始める。</summary>
    public uint Fresh;
    public float Step;
    /// <summary>描くとき、前の刻みと今の刻みの間のどこか（0～1）。</summary>
    public float Alpha;
    public float CameraX;
    public float CameraY;
    public float CameraZ;
    /// <summary>並べ替えの鍵。読む側と書く側に、鍵の列と粒の番号の列が続く。</summary>
    public uint KeysAt;
    public uint SortedAt;
    public uint Shift;
    /// <summary><c>Given</c> の中の、曲線の表の先頭。</summary>
    public uint TablesAt;
    /// <summary>1 なら、置いた物で分けずに、全部の粒を奥から並べる。ほかに透ける物を描かない環境で使う。</summary>
    public uint Merged;
    /// <summary>1 なら、状態を持たない粒。描く数は <c>Born</c>、置いた物ごとの始まりは <c>Given</c> の記録にある。</summary>
    public uint Still;
    /// <summary>立体の格子の計算で使う、置いた物の行。</summary>
    public uint BoxRow;
    /// <summary><c>Data</c> の中の、箱の置き場の先頭。</summary>
    public uint BoxesAt;
    /// <summary>くり返す段の、何度目か。</summary>
    public uint Turn;
    /// <summary>1 刻みに奇数回入れ替わる値が、どちらの置き場にあるか。刻みごとに 0 と 1 が入れ替わる。</summary>
    public uint Side;
}
