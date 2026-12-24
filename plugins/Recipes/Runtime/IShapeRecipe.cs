using System.Numerics;
using CSharpGameEngine.Effects;
using CSharpGameEngine.Runtime.Windows;

namespace CSharpGameEngine.Recipes;

/// <summary>
/// 形を作る計算。ゲームの <c>Recipes</c> フォルダーに C# で書き、<c>Assets</c> の <c>.cgerecipe</c> で、種と設定を決める。
/// ゲームのビルドの前に 1 回だけ計算し、結果を <c>Assets/Baked</c> に <c>.glb</c> で残す。遊ぶ人の PC では計算しない。
/// <c>public</c> なフィールドが設定になる。乱数は渡された物だけを使う。時刻や、共有した値を混ぜると、同じ種から同じ形にならない。
/// </summary>
public interface IShapeRecipe {
    void Make(ProceduralShape Shape,ref EffectRandom Random);
}

/// <summary>
/// 形の点を動かす計算。布や、崩れる物など、重くて遊びの中で計算したくない動きに使う。
/// 結果は <c>.cgemotion</c> に残り、<see cref="ShapeMotion"/> が再生する。遊ぶ人の操作では、動きが変わらない。
/// </summary>
public interface IMotionRecipe {
    /// <summary>始めの形を作る。</summary>
    void Start(ProceduralShape Shape,ref EffectRandom Random);
    /// <summary>点を 1 刻み進める。</summary>
    /// <param name="Points">始めの形の点。足した順に並ぶ。</param>
    /// <param name="Time">始めからの秒。</param>
    void Step(Span<Vector3>Points,float Time,float Step,ref EffectRandom Random);
}

/// <summary>絵の 1 点。</summary>
/// <param name="Color">表面の色（リニア RGB、0～1）。</param>
/// <param name="Opacity">濃さ（0～1）。</param>
/// <param name="Glow">光る強さ（リニア RGB、0～1）。何 nit で光るかは、<c>SurfaceMaterial</c> の <c>Emissive</c> で決める。</param>
public readonly record struct RecipePixel(Vector3 Color,float Opacity,Vector3 Glow=default);

/// <summary>
/// 動く絵を描く計算。煙や爆発など、重い計算の見た目だけを残したいときに使う。
/// 結果は、コマを並べた <c>.png</c> になり、<c>Sprite</c> と <c>SurfaceMaterial</c> で再生する。
/// </summary>
public interface IPictureRecipe {
    void Start(ref EffectRandom Random);
    /// <summary>1 刻み進める。</summary>
    void Step(float Time,float Step,ref EffectRandom Random);
    /// <summary>絵の 1 点。いくつものスレッドから同時に呼ぶので、値を書き換えない。</summary>
    /// <param name="Place">左上が (0, 0)、右下が (1, 1)。</param>
    RecipePixel At(Vector2 Place);
}
