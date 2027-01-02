using AIGameEngine.Contracts;
using AIGameEngine.Numerics;

namespace AIGameEngine.Entities;

/// <summary>
/// フレーム内の正本となる姿勢。シミュレーションはLogical値を保持する。GPU、音声、UIに渡すのは、
/// 完了したティックスナップショットから導出した、ドメイン相対のfloat投影値だけ。
/// </summary>
/// <name ja="トランスフォーム" en="Transform" es="Transformación" zh="变换" ko="트랜스폼"/>
[SceneComponentOrder(SceneComponentCategory.Spatial,0)]
public struct Transform(){
    /// <name ja="基準座標系" en="Reference frame" es="Sistema de referencia" zh="参考坐标系" ko="기준 좌표계"/>
    public ReferenceFrameId Frame=ReferenceFrameId.Root;
    /// <name ja="位置" en="Location" es="Ubicación" zh="位置" ko="위치"/>
    public Logical.Vector3 Position=Logical.Vector3.Zero;
    /// <name ja="回転" en="Rotation" es="Rotación" zh="旋转" ko="회전"/>
    public LogicalQuaternion Rotation=LogicalQuaternion.Identity;
    /// <name ja="拡大率" en="Scale" es="Escala" zh="缩放" ko="스케일"/>
    public Logical.Vector3 Scale=Logical.Vector3.One;
}
