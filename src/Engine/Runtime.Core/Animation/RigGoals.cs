using System.Numerics;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Windows;
namespace AIGameEngine.Runtime.Animation;
public enum RigGoalKind:byte{
    /// <summary>手足の先をこの場所へ届かせる。先の関節と、その親、さらに親の 3 つを使う。</summary>
    /// <name ja="手足" en="Limb" es="Extremidad" zh="肢体" ko="팔다리"/>
    Limb,
    /// <summary>関節の <see cref="RigGoal.Axis"/> をこの場所へ向ける。頭や目に使う。</summary>
    /// <name ja="向ける" en="Aim" es="Apuntar" zh="瞄准" ko="조준"/>
    Aim,
    /// <summary>たくさんの関節の鎖を、先がこの場所へ届くまで少しずつ曲げる。しっぽ・背骨・ロボットの腕に使う。</summary>
    /// <name ja="チェーン" en="Chain" es="Cadena" zh="链" ko="체인"/>
    Chain,
}
/// <summary>
/// 動きの後で、体の一部を目標に合わせる（制御リグ）。<see cref="SkeletalMesh"/> の直接の子に付けると、この Entity の場所が目標になる。
/// 小さい <see cref="Order"/> から順に働く。
/// </summary>
/// <name ja="制御リグの目標" en="Rig goal" es="Objetivo del rig" zh="控制绑定目标" ko="리그 목표"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,6)]
public struct RigGoal(){
    /// <name ja="種類" en="Kind" es="Tipo" zh="类型" ko="종류"/>
    public RigGoalKind Kind=RigGoalKind.Limb;
    /// <summary>目標に合わせる関節。</summary>
    /// <name ja="関節" en="Joint" es="Articulación" zh="关节" ko="관절"/>
    /// <summary xml:lang="en">Joint to bring to the target.</summary>
    /// <summary xml:lang="es">Articulación que se ajusta al objetivo.</summary>
    /// <summary xml:lang="zh">要对准目标的关节。</summary>
    /// <summary xml:lang="ko">목표에 맞출 관절.</summary>
    public string Joint="";
    /// <summary>効きの強さ（0～1）。</summary>
    /// <name ja="ウェイト" en="Weight" es="Peso" zh="权重" ko="가중치"/>
    /// <summary xml:lang="en">Strength of the effect (0 to 1).</summary>
    /// <summary xml:lang="es">Intensidad del efecto (de 0 a 1).</summary>
    /// <summary xml:lang="zh">作用强度（0～1）。</summary>
    /// <summary xml:lang="ko">효과의 세기(0~1).</summary>
    public float Weight=1f;
    /// <summary><see cref="RigGoalKind.Aim"/> と <see cref="RigGoalKind.Chain"/> で、いっしょに曲げる親の数。</summary>
    /// <name ja="曲げる親の数" en="Parent count" es="Número de padres" zh="父关节数量" ko="부모 수"/>
    /// <summary xml:lang="en">For <see cref="RigGoalKind.Aim"/> and <see cref="RigGoalKind.Chain"/>, the number of parents bent together.</summary>
    /// <summary xml:lang="es">En <see cref="RigGoalKind.Aim"/> y <see cref="RigGoalKind.Chain"/>, número de padres que se doblan a la vez.</summary>
    /// <summary xml:lang="zh">在 <see cref="RigGoalKind.Aim"/> 和 <see cref="RigGoalKind.Chain"/> 中一起弯曲的父关节数量。</summary>
    /// <summary xml:lang="ko"><see cref="RigGoalKind.Aim"/>와 <see cref="RigGoalKind.Chain"/>에서 함께 굽히는 부모의 수.</summary>
    public int Parents=0;
    /// <summary><see cref="RigGoalKind.Aim"/> で、元の姿勢から向きを変えられる角度の上限。</summary>
    /// <name ja="最大角度" en="Max angle" es="Ángulo máximo" zh="最大角度" ko="최대 각도"/>
    /// <summary xml:lang="en">For <see cref="RigGoalKind.Aim"/>, the maximum angle the direction may change from the original pose.</summary>
    /// <summary xml:lang="es">En <see cref="RigGoalKind.Aim"/>, ángulo máximo que puede girar respecto a la pose original.</summary>
    /// <summary xml:lang="zh"><see cref="RigGoalKind.Aim"/> 中相对原姿势可改变朝向的角度上限。</summary>
    /// <summary xml:lang="ko"><see cref="RigGoalKind.Aim"/>에서 원래 포즈로부터 방향을 바꿀 수 있는 각도의 상한.</summary>
    [Angle(AngleUnit.Radians)]public float MaximumAngle=1.2f;
    /// <summary><see cref="RigGoalKind.Limb"/> で、先の関節の向きもこの Entity に合わせる。</summary>
    /// <name ja="回転も合わせる" en="Match rotation" es="Igualar rotación" zh="匹配旋转" ko="회전 맞춤"/>
    /// <summary xml:lang="en">For <see cref="RigGoalKind.Limb"/>, also match the direction of the end joint to this Entity.</summary>
    /// <summary xml:lang="es">En <see cref="RigGoalKind.Limb"/>, la orientación de la articulación final también se ajusta a esta Entity.</summary>
    /// <summary xml:lang="zh">在 <see cref="RigGoalKind.Limb"/> 中，末端关节的朝向也对齐到此 Entity。</summary>
    /// <summary xml:lang="ko"><see cref="RigGoalKind.Limb"/>에서 끝 관절의 방향도 이 Entity에 맞춥니다.</summary>
    public bool MatchRotation=false;
    /// <summary>
    /// <see cref="RigGoalKind.Aim"/> では、目標へ向ける関節の軸。<see cref="RigGoalKind.Limb"/> では、まっすぐ伸びた手足を曲げ始める向き（モデルの座標）。
    /// モデルの前がどちらかは素材で決まる。glTF の素材では、ふつう -F が前になる。
    /// </summary>
    /// <name ja="軸" en="Axis" es="Eje" zh="轴" ko="축"/>
    /// <summary xml:lang="en">For <see cref="RigGoalKind.Aim"/>, the joint axis pointed at the target. For <see cref="RigGoalKind.Limb"/>, the direction in which a straight limb starts to bend (model coordinates). Which way is the front of the model depends on the asset; in glTF assets the front is usually -F.</summary>
    /// <summary xml:lang="es">En <see cref="RigGoalKind.Aim"/>, el eje de la articulación que apunta al objetivo. En <see cref="RigGoalKind.Limb"/>, la dirección en la que empieza a doblarse un miembro estirado (coordenadas del modelo). Cuál es el frente del modelo depende del recurso; en los recursos glTF suele ser -F.</summary>
    /// <summary xml:lang="zh">在 <see cref="RigGoalKind.Aim"/> 中是朝向目标的关节轴。在 <see cref="RigGoalKind.Limb"/> 中是伸直的肢体开始弯曲的方向（模型坐标）。模型的前方因素材而异，glTF 素材通常以 -F 为前。</summary>
    /// <summary xml:lang="ko"><see cref="RigGoalKind.Aim"/>에서는 목표를 향하는 관절의 축. <see cref="RigGoalKind.Limb"/>에서는 곧게 뻗은 팔다리가 굽기 시작하는 방향(모델 좌표). 모델의 앞이 어느 쪽인지는 소재에 따라 다르며, glTF 소재는 보통 -F가 앞입니다.</summary>
    public Logical.Vector3 Axis=Logical.Vector3.UnitF;
    /// <name ja="実行順" en="Order" es="Orden" zh="执行顺序" ko="실행 순서"/>
    public int Order=0;
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(Character.FootIkUpdate))]
[RunsAfter(typeof(AnimationPlayerUpdate))]
public struct RigGoalCollect:ISystem{
    public void Update(in RigGoal Goal,in Transform Transform,in Parent<SkeletalMeshRuntime> Owner){
        if(Owner.Value.Goals is not {} Goals||!Transform.Position.TryToSingle(out Vector3 Place)||!Transform.Rotation.TryToSingle(out var Turn)){return;}
        Goals.Add((Goal,Place,Turn));
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(RigGoalCollect))]
public struct RigGoalApply:ISystem{
    public void Update(ref SkeletalMeshRuntime Mesh){
        if(Mesh.Goals is not {Count:>0} Goals||Mesh.Skeleton is not {} Skeleton||Mesh.Pose is not {} Pose||Mesh.Model is not {} Model||Mesh.Palette is null){return;}
        if(ReferenceEquals(Pose,Mesh.RestPose)){Skeleton.Rest.CopyTo(Pose);}
        Goals.Sort(static (A,B)=>A.Goal.Order.CompareTo(B.Goal.Order));
        foreach(var (Goal,Place,Turn) in Goals){
            var Joint=Skeleton.IndexOf(Goal.Joint??string.Empty);
            var Weight=Math.Clamp(Goal.Weight,0f,1f);
            if(Joint<0||!(Weight>0f)||!Goal.Axis.TryToSingle(out Vector3 Axis)){continue;}
            switch(Goal.Kind){
                case RigGoalKind.Aim:
                    RigSolver.Aim(Skeleton,Pose,Model,Joint,Goal.Parents,Place,Axis,Goal.MaximumAngle,Weight);
                    break;
                case RigGoalKind.Chain:
                    RigSolver.Chain(Skeleton,Pose,Model,Joint,Goal.Parents,Place,Weight);
                    break;
                default:
                    var Middle=Skeleton.ParentOf(Joint);
                    if(Middle<0||Skeleton.ParentOf(Middle) is not (>=0 and var Upper)){continue;}
                    Skeleton.ComputeModel(Pose,Model);
                    TwoBoneIk.Solve(Skeleton,Pose,Model,Upper,Middle,Joint,Vector3.Lerp(Model[Joint].Translation,Place,Weight),Axis);
                    if(Goal.MatchRotation){
                        Skeleton.ComputeModel(Pose,Model);
                        var Parent=TwoBoneIk.ToQuaternion(TwoBoneIk.RotationOf(Model[Middle]));
                        Pose[Joint].Rotation=Quaternion.Slerp(Pose[Joint].Rotation,Quaternion.Concatenate(Turn,Quaternion.Inverse(Parent)),Weight);
                    }
                    break;
            }
        }
        Goals.Clear();
        Skeleton.ComputePalette(Pose,Model,Mesh.Palette);
    }
}
/// <summary>
/// 関節に付いて動く。<see cref="SkeletalMesh"/> の直接の子に付けると、毎フレーム <see cref="Transform"/> が関節の場所と向きになる。
/// 持ち物・帽子・髪などは、この Entity の子に置く。
/// </summary>
/// <name ja="関節への取り付け" en="Joint attachment" es="Acoplamiento a articulación" zh="关节挂接" ko="관절 부착"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,7)]
public struct JointAttachment(){
    /// <name ja="関節" en="Joint" es="Articulación" zh="关节" ko="관절"/>
    public string Joint="";
    /// <summary>
    /// true なら、関節の場所そのものではなく、形を作ったときの姿からの動きだけを写す。体の形と同じ座標で作った髪や飾りが、肌と同じように動く。
    /// </summary>
    /// <name ja="元の位置を保つ" en="Keep bind placement" es="Mantener posición de enlace" zh="保持绑定位置" ko="바인드 위치 유지"/>
    /// <summary xml:lang="en">If true, copies only the movement from the pose the shape was made in, not the joint position itself. Hair and decorations made in the same coordinates as the body move like the skin.</summary>
    /// <summary xml:lang="es">Si es true, copia solo el movimiento respecto a la pose en que se creó la forma, no la posición de la articulación. El pelo y los adornos creados en las mismas coordenadas que el cuerpo se mueven como la piel.</summary>
    /// <summary xml:lang="zh">为 true 时，不复制关节位置本身，只复制相对于建模姿势的运动。与身体形状在同一坐标中制作的头发和饰品会像皮肤一样运动。</summary>
    /// <summary xml:lang="ko">true이면 관절의 위치 자체가 아니라, 모양을 만들 때의 자세로부터의 움직임만 옮깁니다. 몸의 모양과 같은 좌표로 만든 머리카락과 장식이 피부처럼 움직입니다.</summary>
    public bool KeepBindPlace=false;
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(RigGoalApply))]
[RunsBefore(typeof(TransformSync))]
public struct JointAttachmentUpdate:ISystem{
    public void Update(ref Transform Transform,in JointAttachment Attachment,in Parent<SkeletalMeshRuntime> Owner){
        if(Owner.Value.Skeleton is not {} Skeleton||Owner.Value.Model is not {} Model){return;}
        var Joint=Skeleton.IndexOf(Attachment.Joint??string.Empty);
        if(Joint<0||Model[Joint].M44==0f){return;}
        var Moved=Model[Joint];
        if(Attachment.KeepBindPlace&&Owner.Value.Palette is {} Palette){Moved=Palette[Joint];}
        var Place=Moved.Translation;
        var Turn=TwoBoneIk.ToQuaternion(TwoBoneIk.RotationOf(Moved));
        if(LogicalScalar.TryFromSingle(Place.X,out var R)&&LogicalScalar.TryFromSingle(Place.Y,out var U)&&LogicalScalar.TryFromSingle(Place.Z,out var F)){
            Transform.Position=new(R,U,F);
            Transform.Rotation=AnimationMath.ToLogical(Turn);
        }
    }
}
internal static class AnimationMath{
    internal static LogicalQuaternion ToLogical(Quaternion Value){
        var Result=new LogicalQuaternion(LogicalScalar.FromSingle(Value.X),LogicalScalar.FromSingle(Value.Y),LogicalScalar.FromSingle(Value.Z),LogicalScalar.FromSingle(Value.W));
        return Result.TryNormalize(out var Normalized)?Normalized:LogicalQuaternion.Identity;
    }
    internal static Logical.Vector3 ToLogical(Vector3 Value)=>new(LogicalScalar.FromSingle(Value.X),LogicalScalar.FromSingle(Value.Y),LogicalScalar.FromSingle(Value.Z));
    /// <summary><paramref name="Child"/> を <paramref name="Base"/> から見た行列。固定小数点で差を取ってから float にするので、遠くでも崩れない。</summary>
    internal static bool TryRelative(in FixedAffineTransform Child,in FixedAffineTransform Base,out Matrix4x4 Result){
        Result=Matrix4x4.Identity;
        if(Child.TryToCameraRelativeMatrix(Base,out var Moved)!=FixedTransformStatus.Success||Base.TryToCameraRelativeMatrix(Base,out var Origin)!=FixedTransformStatus.Success
            ||!Matrix4x4.Invert(Origin,out var Inverse)){return false;}
        Result=Moved*Inverse;
        return true;
    }
}
