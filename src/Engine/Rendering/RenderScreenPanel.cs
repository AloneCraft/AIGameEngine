namespace CSharpGameEngine.Rendering;
/// <summary>
/// 画面 UI の絵を、材質の画像へ描く 1 枚。<see cref="Target"/> は <see cref="RenderTextureResource.CreateRenderTarget"/> で作る。
/// 座標は画像の画素で、原点は左上。描く前に透明にする。画像の色には、濃さ（アルファ）を掛けた値が入る。
/// 中身は後から変えない。同じ物を続けて渡す間は、描き直さない。
/// </summary>
public sealed class RenderScreenPanel {
    /// <summary>1 フレームに描き直せる頂点とバッチの上限。超えた分は、次のフレームに描く。</summary>
    public const int MaximumVerticesPerFrame=RenderScreenLayer.MaximumVertices*2;
    public const int MaximumBatchesPerFrame=1024;
    public RenderTextureResource Target { get; }
    public RenderScreenVertex[]Vertices { get; }
    public RenderScreenBatch[]Batches { get; }
    public RenderScreenPanel(RenderTextureResource Target,ReadOnlySpan<RenderScreenVertex>Vertices,ReadOnlySpan<RenderScreenBatch>Batches){
        ArgumentNullException.ThrowIfNull(Target);
        if(!Target.IsRenderTarget){ throw new ArgumentException("A screen panel needs a render target texture.",nameof(Target)); }
        RenderScreenLayer.Validate(Vertices,Batches);
        (this.Target,this.Vertices,this.Batches)=(Target,Vertices.ToArray(),Batches.ToArray());
    }
}
