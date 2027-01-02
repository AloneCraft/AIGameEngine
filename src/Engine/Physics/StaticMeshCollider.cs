using AIGameEngine.Entities;

namespace AIGameEngine.Runtime.Physics;

/// <summary>
/// StaticMesh、PrimitiveMesh、PlacedMeshes ノードの三角形メッシュを使って衝突させる（ADR-0067）。並べた形では、並べた 1 つずつに当たる。<see cref="CollisionMeshPath"/> を指定すると、衝突用に書き出した別のメッシュを使う。
/// 三角形はアセットとワールド配置ごとに一度調理し、ノードのワールド変換全体（スケールを含む）を反映して、静的三角形メッシュのボディとして登録する。同じ Entity に
/// <see cref="Collider"/> を併用しないこと。
/// </summary>
/// <name ja="静的メッシュの当たり判定" en="Static mesh collider" es="Colisionador de malla estática" zh="静态网格体碰撞体" ko="스태틱 메시 콜라이더"/>
[SceneComponentOrder(SceneComponentCategory.Spatial,22)]
public struct StaticMeshCollider(){
    /// <summary>
    /// 衝突とレイ照会に使うモデルのアセットパス。空なら同じノードの描画モデルを使う。凸の形を書いた JSON（<see cref="ConvexCollisionCooker"/> が読む形）も使える。
    /// </summary>
    /// <summary xml:lang="en">Asset path of the model used for collision and ray queries. Empty uses the render model of the same node. A JSON describing a convex shape (the format read by <see cref="ConvexCollisionCooker"/>) can also be used.</summary>
    /// <summary xml:lang="es">Ruta del recurso del modelo usado para colisiones y consultas de rayos. Vacío usa el modelo dibujado del mismo nodo. También admite un JSON con una forma convexa (formato que lee <see cref="ConvexCollisionCooker"/>).</summary>
    /// <summary xml:lang="zh">用于碰撞和射线查询的模型资产路径。为空则使用同一节点的渲染模型。也可使用描述凸形状的 JSON（<see cref="ConvexCollisionCooker"/> 读取的格式）。</summary>
    /// <summary xml:lang="ko">충돌과 레이 질의에 쓰는 모델의 애셋 경로. 비우면 같은 노드의 렌더 모델을 씁니다. 볼록 형태를 적은 JSON(<see cref="ConvexCollisionCooker"/>가 읽는 형식)도 쓸 수 있습니다.</summary>
    /// <name ja="衝突用メッシュ" en="Collision mesh" es="Malla de colisión" zh="碰撞网格体" ko="콜리전 메시"/>
    public string CollisionMeshPath=string.Empty;
    /// <name ja="層" en="Layer" es="Capa" zh="层" ko="레이어"/>
    public PhysicsLayer Layer;
    /// <summary>表面の摩擦と反発（UE のメッシュ物理マテリアル、ADR-0078/M0109）。車両のタイヤは走行中の面の摩擦を読む。</summary>
    /// <summary xml:lang="en">Surface friction and restitution (UE mesh physical material, ADR-0078/M0109). Vehicle tires read the friction of the surface they are driving on.</summary>
    /// <summary xml:lang="es">Fricción y restitución de la superficie (material físico de malla de UE, ADR-0078/M0109). Los neumáticos leen la fricción de la superficie por la que ruedan.</summary>
    /// <summary xml:lang="zh">表面的摩擦与弹性（UE 网格体物理材质，ADR-0078/M0109）。车辆轮胎读取行驶面的摩擦。</summary>
    /// <summary xml:lang="ko">표면의 마찰과 반발(UE의 메시 피지컬 머티리얼, ADR-0078/M0109). 차량 타이어는 주행 중인 면의 마찰을 읽습니다.</summary>
    /// <name ja="物理マテリアル" en="Physical material" es="Material físico" zh="物理材质" ko="피지컬 머티리얼"/>
    public PhysicsMaterial Material=new();
}
