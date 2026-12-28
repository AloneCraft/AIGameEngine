using CSharpGameEngine.Entities;

namespace CSharpGameEngine.Runtime.Physics;

/// <summary>
/// StaticMesh、PrimitiveMesh、PlacedMeshes ノードの三角形メッシュを使って衝突させる（ADR-0067）。並べた形では、並べた 1 つずつに当たる。<see cref="CollisionMeshPath"/> を指定すると、衝突用に書き出した別のメッシュを使う。
/// 三角形はアセットとワールド配置ごとに一度調理し、ノードのワールド変換全体（スケールを含む）を反映して、静的三角形メッシュのボディとして登録する。同じ Entity に
/// <see cref="Collider"/> を併用しないこと。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Spatial,22)]
public struct StaticMeshCollider() {
    /// <summary>
    /// 衝突とレイ照会に使うモデルのアセットパス。空なら同じノードの描画モデルを使う。凸の形を書いた JSON（<see cref="ConvexCollisionCooker"/> が読む形）も使える。
    /// </summary>
    public string CollisionMeshPath=string.Empty;
    public PhysicsLayer Layer;
    /// <summary>表面の摩擦と反発（UE のメッシュ物理マテリアル、ADR-0078/M0109）。車両のタイヤは走行中の面の摩擦を読む。</summary>
    public PhysicsMaterial Material=new();
}
