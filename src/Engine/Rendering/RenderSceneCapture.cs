namespace CSharpGameEngine.Rendering;
/// <summary>
/// 別の場所のカメラから見た絵を、材質の画像へ描く 1 件（描画先テクスチャ）。<see cref="Target"/> は
/// <see cref="RenderTextureResource.CreateRenderTarget"/> で作る。絵は 1 フレーム遅れで材質に出る。
/// 画像には、露出を掛けた線形の色を 0～1 に切って sRGB で入れる。間接光と画面の効果は掛からない。
/// </summary>
public readonly record struct RenderSceneCapture(RenderTextureResource Target,RenderView View){
    /// <summary>1 フレームに描く数の上限。これより多ければ、順番に描く。</summary>
    public const int MaximumPerFrame=4;
}
