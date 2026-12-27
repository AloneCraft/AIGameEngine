namespace CSharpGameEngine.Rendering;
/// <summary>画面の UI の出し先。Windows では <c>RenderServer</c>、ほかの環境では <see cref="ScreenLayerRecorder"/>。</summary>
public interface IScreenSurface {
    int SurfaceWidth { get; }
    int SurfaceHeight { get; }
    /// <summary>true の間は、3D の絵を 1 枚取っておいて敷き、描き直さない。</summary>
    bool HoldsScene { set; }
    /// <summary>書き換えられる絵の一部を書き換える。</summary>
    void UpdateTextureRegion(RenderTextureResource Texture,int X,int Y,int Width,int Height,ReadOnlySpan<byte>Rgba8);
    /// <summary>できあがった絵の上に重ねる三角形。毎フレーム渡す。渡さないフレームには、何も重ねない。</summary>
    void SetScreenLayer(ReadOnlySpan<RenderScreenVertex>Vertices,ReadOnlySpan<RenderScreenBatch>Batches);
}
