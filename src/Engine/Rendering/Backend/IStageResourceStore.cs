using System.Numerics;
using AIGameEngine.Rendering.Pipeline;

namespace AIGameEngine.Rendering.Backend;

/// <summary>
/// Stage 描画バックエンドのメッシュ・マテリアル・テクスチャ・オブジェクト資源管理インターフェース。
/// </summary>
public interface IStageResourceStore {
    int AddMesh(StageMeshCreateInfo Mesh);
    /// <summary>メッシュの頂点と索引を差し替える（M0134、地形のマス）。GPU を待たない。</summary>
    void ReplaceMesh(int MeshIndex,StageMeshCreateInfo Mesh);
    /// <summary>書き換えられる画像の一部を、次のフレームの最初に送る（M0135）。画像がまだ描画器に無ければ何もしない。</summary>
    void UpdateTextureRegion(RenderTextureResource Texture,int X,int Y,int Width,int Height,ReadOnlySpan<byte>Rgba8);
    int AddMaterial(StageMaterialCreateInfo Material);
    /// <summary>材質の値と画像を差し替える。次のフレームから、この材質のすべての物体が変わる。</summary>
    void SetMaterial(int MaterialIndex,StageMaterialCreateInfo Material);
    /// <summary>物体の材質を取り替える。</summary>
    void SetObjectMaterial(int ObjectIndex,int MaterialIndex);
    int AddObject(int MeshIndex,int MaterialIndex);
    void RemoveObject(int ObjectIndex);
    void SetObjectTransform(int ObjectIndex,Matrix4x4 World);
    void SetSkinPalette(int MeshIndex,ReadOnlySpan<Matrix4x4>Palette);
    /// <summary>メッシュの頂点。変更するまで値を保持する。<paramref name="Extras"/> は材質の計算だけが読む追加の値で、空なら作ったときの値のままにする。</summary>
    void SetMeshVertices(int MeshIndex,ReadOnlySpan<StageDynamicVertex>Vertices,ReadOnlySpan<StageVertexExtra>Extras=default);
    /// <summary>まとめて描くメッシュの置き方。変更するまで値を保持する。</summary>
    void SetMeshInstances(int MeshIndex,ReadOnlySpan<StageMeshInstance>Instances);
    void SetObjectVisibility(int ObjectIndex,bool VisibleInView,bool CastsShadow);
    void SetObjectEmissiveScale(int ObjectIndex,float Scale);
    void SetObjectSelectionWeight(int ObjectIndex,float Weight);
}
