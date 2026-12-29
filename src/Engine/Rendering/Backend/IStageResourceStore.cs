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
    /// <summary>メッシュの頂点と、その追加の値。追加の値は、空なら変えない。変更するまで値を保持する。</summary>
    void SetMeshVertices(int MeshIndex,ReadOnlySpan<StageDynamicVertex>Vertices,ReadOnlySpan<Pipeline.StageVertexExtra>Extras=default,ReadOnlySpan<Vector3>Earlier=default,bool KeepsOrder=false);
    /// <summary>まとめて描くメッシュの置き方。変更するまで値を保持する。</summary>
    void SetMeshInstances(int MeshIndex,ReadOnlySpan<StageMeshInstance>Instances,ReadOnlySpan<StageMeshPiece>Pieces);
    void SetObjectVisibility(int ObjectIndex,bool VisibleInView,bool CastsShadow,bool AffectsIndirectLight);
    void SetObjectEmissiveScale(int ObjectIndex,float Scale);
    void SetObjectSelectionWeight(int ObjectIndex,float Weight);
}
