using System.Numerics;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Windows;
namespace CSharpGameEngine.Runtime.Animation;
public enum RigGoalKind:byte {
    /// <summary>手足の先をこの場所へ届かせる。先の関節と、その親、さらに親の 3 つを使う。</summary>
    Limb,
    /// <summary>関節の <see cref="RigGoal.Axis"/> をこの場所へ向ける。頭や目に使う。</summary>
    Aim,
    /// <summary>たくさんの関節の鎖を、先がこの場所へ届くまで少しずつ曲げる。しっぽ・背骨・ロボットの腕に使う。</summary>
    Chain,
}
/// <summary>
/// 動きの後で、体の一部を目標に合わせる（制御リグ）。<see cref="SkeletalMesh"/> の直接の子に付けると、この Entity の場所が目標になる。
/// 小さい <see cref="Order"/> から順に働く。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,6)]
public struct RigGoal() {
    public RigGoalKind Kind=RigGoalKind.Limb;
    /// <summary>目標に合わせる関節。</summary>
    public string Joint="";
    /// <summary>効きの強さ（0～1）。</summary>
    public float Weight=1f;
    /// <summary><see cref="RigGoalKind.Aim"/> と <see cref="RigGoalKind.Chain"/> で、いっしょに曲げる親の数。</summary>
    public int Parents=0;
    /// <summary><see cref="RigGoalKind.Aim"/> で、元の姿勢から向きを変えられる角度の上限。</summary>
    [Angle(AngleUnit.Radians)]public float MaximumAngle=1.2f;
    /// <summary><see cref="RigGoalKind.Limb"/> で、先の関節の向きもこの Entity に合わせる。</summary>
    public bool MatchRotation=false;
    /// <summary>
    /// <see cref="RigGoalKind.Aim"/> では、目標へ向ける関節の軸。<see cref="RigGoalKind.Limb"/> では、まっすぐ伸びた手足を曲げ始める向き（モデルの座標）。
    /// モデルの前がどちらかは素材で決まる。glTF の素材では、ふつう -F が前になる。
    /// </summary>
    public Logical.Vector3 Axis=Logical.Vector3.UnitF;
    public int Order=0;
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(Character.FootIkUpdate))]
[RunsAfter(typeof(AnimationPlayerUpdate))]
internal struct RigGoalCollect:ISystem {
    public void Update(in RigGoal Goal,in Transform Transform,in Parent<SkeletalMeshRuntime> Owner){
        if(Owner.Value.Goals is not { } Goals||!Transform.Position.TryToSingle(out Vector3 Place)||!Transform.Rotation.TryToSingle(out var Turn)){ return; }
        Goals.Add((Goal,Place,Turn));
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(RigGoalCollect))]
internal struct RigGoalApply:ISystem {
    public void Update(ref SkeletalMeshRuntime Mesh){
        if(Mesh.Goals is not { Count:>0 } Goals||Mesh.Skeleton is not { } Skeleton||Mesh.Pose is not { } Pose||Mesh.Model is not { } Model||Mesh.Palette is null){ return; }
        if(ReferenceEquals(Pose,Mesh.RestPose)){ Skeleton.Rest.CopyTo(Pose); }
        Goals.Sort(static (A,B)=>A.Goal.Order.CompareTo(B.Goal.Order));
        foreach(var (Goal,Place,Turn) in Goals){
            var Joint=Skeleton.IndexOf(Goal.Joint??string.Empty);
            var Weight=Math.Clamp(Goal.Weight,0f,1f);
            if(Joint<0||!(Weight>0f)||!Goal.Axis.TryToSingle(out Vector3 Axis)){ continue; }
            switch(Goal.Kind){
                case RigGoalKind.Aim:
                    RigSolver.Aim(Skeleton,Pose,Model,Joint,Goal.Parents,Place,Axis,Goal.MaximumAngle,Weight);
                    break;
                case RigGoalKind.Chain:
                    RigSolver.Chain(Skeleton,Pose,Model,Joint,Goal.Parents,Place,Weight);
                    break;
                default:
                    var Middle=Skeleton.ParentOf(Joint);
                    if(Middle<0||Skeleton.ParentOf(Middle) is not (>=0 and var Upper)){ continue; }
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
[SceneComponentOrder(SceneComponentCategory.Rendering,7)]
public struct JointAttachment() {
    public string Joint="";
    /// <summary>
    /// true なら、関節の場所そのものではなく、形を作ったときの姿からの動きだけを写す。体の形と同じ座標で作った髪や飾りが、肌と同じように動く。
    /// </summary>
    public bool KeepBindPlace=false;
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(RigGoalApply))]
[RunsBefore(typeof(TransformSync))]
internal struct JointAttachmentUpdate:ISystem {
    public void Update(ref Transform Transform,in JointAttachment Attachment,in Parent<SkeletalMeshRuntime> Owner){
        if(Owner.Value.Skeleton is not { } Skeleton||Owner.Value.Model is not { } Model){ return; }
        var Joint=Skeleton.IndexOf(Attachment.Joint??string.Empty);
        if(Joint<0||Model[Joint].M44==0f){ return; }
        var Moved=Model[Joint];
        if(Attachment.KeepBindPlace&&Owner.Value.Palette is { } Palette){ Moved=Palette[Joint]; }
        var Place=Moved.Translation;
        var Turn=TwoBoneIk.ToQuaternion(TwoBoneIk.RotationOf(Moved));
        if(LogicalScalar.TryFromSingle(Place.X,out var R)&&LogicalScalar.TryFromSingle(Place.Y,out var U)&&LogicalScalar.TryFromSingle(Place.Z,out var F)){
            Transform.Position=new(R,U,F);
            Transform.Rotation=AnimationMath.ToLogical(Turn);
        }
    }
}
internal static class AnimationMath {
    internal static LogicalQuaternion ToLogical(Quaternion Value){
        var Result=new LogicalQuaternion(LogicalScalar.FromSingle(Value.X),LogicalScalar.FromSingle(Value.Y),LogicalScalar.FromSingle(Value.Z),LogicalScalar.FromSingle(Value.W));
        return Result.TryNormalize(out var Normalized)?Normalized:LogicalQuaternion.Identity;
    }
    internal static Logical.Vector3 ToLogical(Vector3 Value)=>new(LogicalScalar.FromSingle(Value.X),LogicalScalar.FromSingle(Value.Y),LogicalScalar.FromSingle(Value.Z));
    /// <summary><paramref name="Child"/> を <paramref name="Base"/> から見た行列。固定小数点で差を取ってから float にするので、遠くでも崩れない。</summary>
    internal static bool TryRelative(in FixedAffineTransform Child,in FixedAffineTransform Base,out Matrix4x4 Result){
        Result=Matrix4x4.Identity;
        if(Child.TryToCameraRelativeMatrix(Base,out var Moved)!=FixedTransformStatus.Success||Base.TryToCameraRelativeMatrix(Base,out var Origin)!=FixedTransformStatus.Success
            ||!Matrix4x4.Invert(Origin,out var Inverse)){ return false; }
        Result=Moved*Inverse;
        return true;
    }
}
