using System.Numerics;
using CSharpGameEngine.Authoring;
using CSharpGameEngine.Content.Models;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
namespace CSharpGameEngine.Runtime.Animation;
/// <summary>
/// モデルに入っている揺れもの（VRM の髪、服の端など）を揺らす。<see cref="SkeletalMesh"/> と同じノードに置く。
/// どの骨がどう揺れ、何に当たるかは、モデルのファイルの設定を使う。見た目だけで、ゲームの状態には影響しない。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,38)]
public struct SpringBones() {
    /// <summary>元の向きへ戻る力の倍率。大きくすると揺れが小さくなる。</summary>
    public float Stiffness=1f;
}
public struct SpringBonesRuntime:IRuntimeComponent<SpringBones> {
    internal SpringBoneSolver?Solver;
    internal FixedAffineTransform Previous;
    internal bool HasPrevious;
    public string?Error;
}
/// <summary>動きと、骨の姿勢を直す処理がすべて終わった後で、揺れる骨を回してスキニングの行列を作り直す。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SkeletalMeshSetup))]
[RunsAfter(typeof(LocomotionAnimation))]
[RunsAfter(typeof(AnimationPlayerUpdate))]
[RunsAfter(typeof(Character.FootIkUpdate))]
[RunsAfter(typeof(RigGoalApply))]
[RunsAfter(typeof(RagdollPose))]
[RunsBefore(typeof(JointAttachmentUpdate))]
[RunsBefore(typeof(SkinnedMeshSync))]
internal struct SpringBonesUpdate:ISystem {
    private const float MaximumDeltaSeconds=0.1f;
    public void Update(Entity Entity,in SkeletalMesh Mesh,ref SkeletalMeshRuntime Runtime,in SpringBones Settings,ref SpringBonesRuntime Springs,ref State State){
        if(Springs.Error is not null||Runtime.Skeleton is not { } Skeleton||Runtime.Pose is not { } Pose||Runtime.Model is not { } Model||Runtime.Palette is not { } Palette){ return; }
        if(Springs.Solver is null){
            try {
                var Source=SkeletalAssetCache.Asset(Mesh.AssetPath??string.Empty).Model;
                if(ModelSpringBones.Read(Source) is not { } Data){
                    Springs.Error="The model has no spring bone settings.";
                    return;
                }
                Springs.Solver=new(Skeleton,Data,[..Source.Nodes.Select(static Node=>Node.Name)]);
            }
            catch(Exception Failure) when(Failure is InvalidDataException or IOException or ArgumentException or UnauthorizedAccessException){
                Springs.Error=Failure.Message;
                return;
            }
        }
        if(RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success
            ||World.TryToCameraRelativeMatrix(World,out var Upright)!=FixedTransformStatus.Success||!Matrix4x4.Invert(Upright,out var ToModel)){ return; }
        var Moved=Matrix4x4.Identity;
        // 1 フレームで大きく移った時は、揺れにせず、始めからやり直す。
        if(Springs.HasPrevious&&!Springs.Previous.Equals(World)&&(!AnimationMath.TryRelative(in Springs.Previous,in World,out Moved)||Moved.Translation.LengthSquared()>16f)){
            Moved=Matrix4x4.Identity;
            Springs.Solver.Reset();
        }
        Springs.Previous=World;
        Springs.HasPrevious=true;
        Springs.Solver.Advance(Pose,in Moved,in ToModel,GravityQuery.Visual,Math.Clamp(State.FrameDeltaSeconds,0f,MaximumDeltaSeconds),Math.Max(0f,Settings.Stiffness),Model,Palette);
    }
}
