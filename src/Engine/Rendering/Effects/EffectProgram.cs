namespace CSharpGameEngine.Effects;

/// <summary>GPU の計算 1 つ。中身は、環境ごとに 1 つの言語だけを持つ。</summary>
/// <param name="Name">診断に出す名前。</param>
/// <param name="Key">中身から決まる名前。同じ中身の計算は、別の効果でも同じになる。Windows では翻訳したファイルの名前になる。</param>
/// <param name="Text">ブラウザーと Android で、GPU にそのまま渡す文字列。Windows では空。</param>
public sealed class EffectKernel(string Name,string Key,string Text="") {
    public string Name { get; }=Name;
    public string Key { get; }=Key;
    public string Text { get; }=Text;
}

/// <summary>粒ごとに置く形。3 頂点ずつの三角形が並ぶ。</summary>
/// <param name="Points">頂点の場所と法線。囲む箱の中心が原点で、一番長い辺が 1 になるように直してある。</param>
public sealed class EffectShape(string Name,float[]Points) {
    /// <summary>頂点 1 つの float の数。</summary>
    public const int PointFloats=6;
    public string Name { get; }=Name;
    public float[]Points { get; }=Points;
    public int Corners=>this.Points.Length/PointFloats;
}

/// <summary>描く段 1 つ。</summary>
/// <param name="SortKey">奥から順、または帯の線ごとに並べるときの、鍵を書く計算。並べないなら null。</param>
/// <param name="VertexText">状態を持たない粒の、同じ計算を頂点の計算として書いた文字列。GPU の計算機能がない Android で使う。それ以外では空。</param>
public sealed record EffectDrawing(EffectLook Look,EffectKernel Draw,EffectKernel?SortKey,string VertexText="") {
    /// <summary>描く形の名前。形を置く描き方だけが持つ。</summary>
    public string?Mesh { get; init; }
    /// <summary>立体の格子を描くか。</summary>
    public bool IsVolume=>this.Look is EffectLook.Fog or EffectLook.Liquid;
}

/// <summary>どの効果でも同じ計算の組。</summary>
public sealed record EffectSharedKernels(EffectKernel Begin,EffectKernel ClearCells,EffectKernel CountAlive,EffectKernel ListAlive,EffectKernel GroupSums,EffectKernel SpreadSums,EffectKernel Measure,EffectKernel CountDigits,EffectKernel MoveDigits,EffectKernel FindRows,EffectKernel MeasureMesh,EffectKernel JoinRibbons,EffectKernel ClearBox);

/// <summary>効果が持つ立体の格子の、置き場の形。</summary>
/// <param name="Words">目 1 つの、刻みをまたいで残す語の数。</param>
/// <param name="Sums">目 1 つの、刻みごとに 0 に戻す語の数。</param>
/// <param name="Cells">箱 1 つの目の数の上限。</param>
/// <param name="Boxes">同時に動く箱の数。</param>
public sealed record EffectBoxes(int Words,int Sums,int Cells,int Boxes);

/// <summary>翻訳した効果 1 種類。生成器が C# の宣言から作る。</summary>
public sealed class EffectProgram {
    public required string Name { get; init; }
    /// <summary>同時に生きていられる粒の数。同じ種類の効果の全部で分け合う。</summary>
    public required int Capacity { get; init; }
    /// <summary>粒 1 つの語の数。</summary>
    public required int Stride { get; init; }
    public required int AgeWord { get; init; }
    public required int LifeWord { get; init; }
    public required int OwnerWord { get; init; }
    /// <summary>置いた物 1 つの行の語の数。</summary>
    public required int RowWords { get; init; }
    /// <summary>置いた物 1 つの格子の語の数。</summary>
    public required int CellWords { get; init; }
    /// <summary>状態を持たない粒か。番号と時刻から、描くたびに作る。</summary>
    public bool IsStill { get; init; }
    /// <summary>1 刻みの計算。先頭が、置き場の移し替えと誕生を受け持つ。</summary>
    public required EffectKernel[]Updates { get; init; }
    /// <summary><see cref="Updates"/> の 1 つずつを、箱ごとに何回動かすか。0 なら、粒の計算。空なら、全部が粒の計算。</summary>
    public int[]Turns { get; init; }=[];
    /// <summary>立体の格子。なければ null。</summary>
    public EffectBoxes?Boxes { get; init; }
    public required EffectDrawing[]Drawings { get; init; }
    public required EffectSharedKernels Shared { get; init; }
    /// <summary>奥から順に並べられる数の上限。</summary>
    public const int MaximumSorted=1<<16;
    public const int MaximumCapacity=1<<20;
}
