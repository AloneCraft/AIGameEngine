using System.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>1 刻み分の、GPU に渡す値。<see cref="Given"/> には、置いた物の行、生まれる記録、出来事の値、曲線の表が続く。</summary>
public sealed class EffectTick {
    /// <summary>1 から増える番号。間が空いたことを、GPU の側が見つけるために使う。</summary>
    public required ulong Number { get; init; }
    public required float Step { get; init; }
    public required int Rows { get; init; }
    public required int BirthsAt { get; init; }
    public required int Births { get; init; }
    /// <summary>生まれる粒の合計。</summary>
    public required int Born { get; init; }
    /// <summary>曲線の表の先頭。</summary>
    public int TablesAt { get; init; }
    public required uint[]Given { get; init; }
}

/// <summary>効果 1 種類の、1 フレーム分の仕事。</summary>
public sealed class EffectWork {
    public required EffectProgram Program { get; init; }
    /// <summary>前の <see cref="EffectWork"/> より後の刻み。古い順。</summary>
    public required EffectTick[]Ticks { get; init; }
    /// <summary>描くときの、置いた物の行。すぐ後ろに、曲線の表が続く。</summary>
    public required uint[]Rows { get; init; }
    public required int RowCount { get; init; }
    /// <summary>最後の 2 刻みの間のどこを描くか（0～1）。</summary>
    public required float Alpha { get; init; }
    /// <summary>描く順を決めるための、置いた物の場所（描画空間）。奥を隠す粒だけで使う。</summary>
    public required Vector3[]Centers { get; init; }
}
