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
}

/// <summary>単一のテクスチャを使って描画する三角形の連続範囲。頂点は完全な三角形を構成する。バッチは配列順に描画するため、後のバッチが前のバッチを覆う。</summary>
/// <remarks><see cref="PixelScale"/> と <see cref="PixelOrigin"/> は、<see cref="RenderScreenShading.PixelDistanceField"/> が使う、ドット絵の画面の 1 点の大きさと左上の場所（描画面のピクセル）。<see cref="RenderScreenShading.Behind"/> では、<see cref="PixelScale"/> が元の色の濃さになる。</remarks>
public readonly record struct RenderScreenBatch(RenderTextureResource Texture,RenderScreenShading Shading,int FirstVertex,int VertexCount,float PixelScale=1f,Vector2 PixelOrigin=default);

/// <summary>スクリーンレイヤーの上限と検査条件。レンダラーとレイヤー構築コードで共有する。</summary>
public static class RenderScreenLayer {
    /// <summary>1フレームあたりの頂点数（4096個の四角形、各2三角形）。</summary>
    public const int MaximumVertices=24_576;
    /// <summary>1フレームあたりのバッチ数。フレームで使用できるテクスチャ数も決まる。</summary>
    public const int MaximumBatches=256;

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
        }
    }
}
