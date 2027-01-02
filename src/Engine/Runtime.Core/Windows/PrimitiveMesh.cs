using AIGameEngine.Entities;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 単位サイズのプロシージャルプリミティブ（Scene DSLコンポーネント、ADR-0040 Phase 6）。サイズ用のフィールドは持たず、
/// サイズは所有NodeのTransform.Scaleだけで決める。形状ごとの寸法フィールド（BoxのVector3サイズ、Sphereの単一半径、Cylinderの半径と高さなど）を
/// まとめた共用体ではなく、UnityのGameObject.CreatePrimitive(PrimitiveType)規約に合わせる。
/// 各PrimitiveTypeに対応する具体的な単位寸法はPrimitiveRosterを参照。色と質感は、同じEntityに付ける<see cref="PrimitiveMaterial"/>で決める。
/// </summary>
/// <name ja="基本形状" en="Primitive mesh" es="Malla primitiva" zh="基本体网格" ko="프리미티브 메시"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,0)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/PrimitiveMesh.svg")]
public struct PrimitiveMesh{
    /// <name ja="形" en="Type" es="Tipo" zh="类型" ko="유형"/>
    public PrimitiveType Type;
}
