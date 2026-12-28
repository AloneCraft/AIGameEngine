using System.Numerics;

namespace CSharpGameEngine.Rendering;

/// <summary>
/// スクリーンレイヤーの頂点1つ（ADR-0078/M0104）。トーンマッピング後に描画するゲーム UI を、描画面のピクセル座標で表す。<see cref="Position"/> の原点は左上で、+
/// Y は下向き。<see cref="Color"/> はアルファ乗算前の sRGB RGBA であり、面の値が sRGB 符号化済みなのでそのまま書き込む。
/// </summary>
public readonly record struct RenderScreenVertex(Vector2 Position,Vector2 Uv,Vector4 Color);

/// <summary>バッチのテクスチャを被覆率に変換する方法。</summary>
public enum RenderScreenShading:byte {
    /// <summary>テクセルがそのまま色になる。<c>texture × vertex color</c>（画像や、白テクスチャを使う単色四角形）。</summary>
    Image=0,
    /// <summary>テクスチャのアルファ値は符号付き距離を表す（輪郭で0.5、内側ほど大きい）。1つのアトラスから任意サイズのグリフを描画する。</summary>
    DistanceField=1,
    /// <summary><see cref="Image"/> と同じだが、テクスチャの点を混ぜずにそのまま読む。</summary>
    PixelImage=2,
    /// <summary><see cref="DistanceField"/> を、ドット絵の画面の点ごとに 1 回だけ読み、輪郭をぼかさない。</summary>
    PixelDistanceField=3,
    /// <summary>材質の計算（<c>//@canvas</c> を書いた物）の光る色と濃さを塗る。頂点は四角形 1 つで、その貼り位置を材質が読む。</summary>
    Material=4,
    /// <summary>そのバッチより前に描いた絵を、<see cref="RenderScreenBatch.Blur"/> だけぼかして塗る。頂点の貼り位置は使わない。</summary>
    Backdrop=5,
    /// <summary>そのバッチより前に描いた絵を、画面と同じ大きさの画像（<see cref="RenderTextureResource.CreateCanvas"/>）へ写す。頂点は持たない。値は表示用（sRGB）のまま入る。</summary>
    Snapshot=6,
    /// <summary>
    /// 字、白い点、小さな絵をまとめた 1 枚の絵。描き方は頂点の赤の成分に入れる。整数の所が番号、残りが <c>赤 × 0.5 ＋ 0.25</c>。
    /// 番号 0 は絵で、1 以上は字の距離。<c>番号 − 1</c> の下の 2 ビットが距離の入った成分、残りが輪郭とみなす値（256 分の 1 単位）になる。
    /// </summary>
    Sheet=7,
    /// <summary>
    /// それまでに描いた絵を読み、白黒に寄せてから、頂点の色を掛ける。元の色の濃さは <see cref="RenderScreenBatch.PixelScale"/>、
    /// 染めた絵へどれだけ近づけるかは、頂点の色のアルファ。<see cref="RenderScreenBatch.Texture"/> は使わない。
    /// </summary>
    Behind=8,
    /// <summary>
    /// <see cref="Sheet"/> を、ドット絵の画面の点ごとに、点の中央で 1 回だけ読む。絵は点を混ぜずに読み、字の輪郭はぼかさない。
    /// 256 より大きい絵も、番号 0 の頂点の色でこれを使う。
    /// </summary>
    PixelSheet=9,
}

/// <summary>単一のテクスチャを使って描画する三角形の連続範囲。頂点は完全な三角形を構成する。バッチは配列順に描画するため、後のバッチが前のバッチを覆う。</summary>
/// <remarks><see cref="PixelScale"/> と <see cref="PixelOrigin"/> は、<see cref="RenderScreenShading.PixelDistanceField"/> と <see cref="RenderScreenShading.PixelSheet"/> が使う、ドット絵の画面の 1 点の大きさと左上の場所（描画面のピクセル）。<see cref="RenderScreenShading.Behind"/> では、<see cref="PixelScale"/> が元の色の濃さになる。</remarks>
public readonly record struct RenderScreenBatch(RenderTextureResource Texture,RenderScreenShading Shading,int FirstVertex,int VertexCount,float PixelScale=1f,Vector2 PixelOrigin=default){
    /// <summary>ぼかしの標準偏差（描画面の画素）。0 ならぼかさない。</summary>
    public float Blur { get; init; }
    /// <summary><see cref="RenderScreenShading.Material"/> が塗る材質。</summary>
    public StageMaterialProgramInputs?Material { get; init; }
}

/// <summary>スクリーンレイヤーの上限と検査条件。レンダラーとレイヤー構築コードで共有する。</summary>
public static class RenderScreenLayer {
    /// <summary>画面の上でだけ描ける塗り方。それまでに描いた画面の絵を読むか、画面と同じ大きさの画像を使う。</summary>
    public static bool NeedsScreen(RenderScreenShading Shading)=>Shading is RenderScreenShading.Material or RenderScreenShading.Backdrop or RenderScreenShading.Snapshot or RenderScreenShading.Behind;
    /// <summary>1フレームあたりの頂点数（4096個の四角形、各2三角形）。</summary>
    public const int MaximumVertices=24_576;
    /// <summary>1フレームあたりのバッチ数。フレームで使用できるテクスチャ数も決まる。</summary>
    public const int MaximumBatches=256;
    /// <summary>ぼかしの標準偏差の上限（画素）。</summary>
    public const float MaximumBlur=200f;

    /// <summary>レイヤーが有効な形式（有限値、完全な三角形、範囲内のバッチ）でなければ <see cref="ArgumentException"/> をスローする。</summary>
    public static void Validate(ReadOnlySpan<RenderScreenVertex>Vertices,ReadOnlySpan<RenderScreenBatch>Batches){
        if(Vertices.Length>MaximumVertices){
            throw new ArgumentException($"The screen layer exceeds {MaximumVertices} vertices.",nameof(Vertices));
        }
        if(Batches.Length>MaximumBatches){
            throw new ArgumentException($"The screen layer exceeds {MaximumBatches} batches.",nameof(Batches));
        }
        foreach(var Vertex in Vertices){
            if(!float.IsFinite(Vertex.Position.X)||!float.IsFinite(Vertex.Position.Y)
                ||!float.IsFinite(Vertex.Uv.X)||!float.IsFinite(Vertex.Uv.Y)
                ||!float.IsFinite(Vertex.Color.X)||!float.IsFinite(Vertex.Color.Y)
                ||!float.IsFinite(Vertex.Color.Z)||!float.IsFinite(Vertex.Color.W)
                ||Vertex.Color.W<0f||Vertex.Color.W>1f){
                throw new ArgumentException("Screen vertices require finite values and alpha between zero and one.",nameof(Vertices));
            }
        }
        foreach(var Batch in Batches){
            if(Batch.Texture is null){
                throw new ArgumentException("A screen batch needs a texture.",nameof(Batches));
            }
            if(!Enum.IsDefined(Batch.Shading)){
                throw new ArgumentException("A screen batch has an unknown shading.",nameof(Batches));
            }
            if(Batch.FirstVertex<0||Batch.VertexCount<0||Batch.VertexCount%3!=0
                ||Batch.FirstVertex>Vertices.Length||Batch.VertexCount>Vertices.Length-Batch.FirstVertex){
                throw new ArgumentException("A screen batch must cover complete triangles inside the vertices.",nameof(Batches));
            }
            if(!(Batch.Blur>=0f&&Batch.Blur<=MaximumBlur)){
                throw new ArgumentException($"The blur of a screen batch must be between 0 and {MaximumBlur} pixels.",nameof(Batches));
            }
            if(Batch.Shading==RenderScreenShading.Material&&(Batch.Material is not{ Program.Document.DrawsToCanvas:true }||Batch.VertexCount!=6)){
                throw new ArgumentException("A material screen batch needs one rectangle and a material program with a '//@canvas' line.",nameof(Batches));
            }
            if(Batch.Shading==RenderScreenShading.Snapshot&&!(Batch.Texture.IsRenderTarget&&Batch.Texture.IsHalf)){
                throw new ArgumentException("A snapshot screen batch needs a canvas texture.",nameof(Batches));
            }
        }
    }
}
