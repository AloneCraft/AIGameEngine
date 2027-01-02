namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// <see cref="PrimitiveMesh"/>が生成する、<see cref="AIGameEngine.Geometry.ProceduralMeshFactory"/>の形状。
/// ファクトリーの各<c>Create*</c>メソッドに1つずつ対応する。
/// </summary>
public enum PrimitiveType{
    /// <name ja="平面" en="Plane" es="Plano" zh="平面" ko="평면"/>
    Plane,
    /// <name ja="ボックス" en="Box" es="Caja" zh="盒体" ko="박스"/>
    Box,
    /// <name ja="球" en="Sphere" es="Esfera" zh="球体" ko="스피어"/>
    Sphere,
    /// <name ja="円柱" en="Cylinder" es="Cilindro" zh="圆柱体" ko="원기둥"/>
    Cylinder,
    /// <name ja="円錐" en="Cone" es="Cono" zh="圆锥体" ko="원뿔"/>
    Cone,
    /// <name ja="トーラス" en="Torus" es="Toroide" zh="圆环体" ko="토러스"/>
    Torus,
    /// <name ja="円盤" en="Disk" es="Disco" zh="圆盘" ko="원판"/>
    Disk,
    /// <name ja="カプセル" en="Capsule" es="Cápsula" zh="胶囊体" ko="캡슐"/>
    Capsule,
}
