using System.Numerics;
using CSharpGameEngine.Entities;
namespace CSharpGameEngine.Runtime.Animation;
/// <summary>各 SkeletalMesh のスケルトンを読み込み、単位パレットのバインド姿勢で開始する。</summary>
[SystemPhase(SystemPhase.Presentation)]
internal struct SkeletalMeshSetup:ISystem {
    public void Update(ref SkeletalMesh Mesh,ref SkeletalMeshRuntime Runtime){
        if(Runtime.Skeleton is not null||Runtime.Error is not null){
            return;
        }
        try {
            var Skeleton=SkeletalAssetCache.Skeleton(Mesh.AssetPath??string.Empty);
            Runtime.Palette=[.. Enumerable.Repeat(Matrix4x4.Identity,Skeleton.JointCount)];
            Runtime.Model=new Matrix4x4[Skeleton.JointCount];
            Runtime.RestPose=[.. Skeleton.Rest];
            Runtime.Pose=Runtime.RestPose;
            Runtime.Goals=[];
            Skeleton.ComputePalette(Runtime.Pose,Runtime.Model,Runtime.Palette);
            Runtime.Skeleton=Skeleton;
        }
        catch(Exception Ex) when(Ex is InvalidDataException or IOException or ArgumentException or UnauthorizedAccessException){
            // アセットが破損していればコンポーネントに報告し、メッシュはバインド姿勢で描画し続ける。
            Runtime.Error=Ex.Message;
        }
    }
}
/// <summary>表示フレームごとに壁時計の時間で <see cref="Locomotion"/> を1回評価し、スキニングパレットを書き込む。プレゼンテーション用データであり、姿勢がシミュレーションへ反映されることはない。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SkeletalMeshSetup))]
internal struct LocomotionAnimation:ISystem {
    /// <summary>1フレームでアニメーションを進める最大ステップ幅。処理落ちしても状態全体を飛ばさないようにする。</summary>
    private const float MaximumDeltaSeconds=0.1f;
    public void Update(ref SkeletalMeshRuntime Mesh,ref Locomotion Animator,ref LocomotionRuntime Runtime,in State State){
        if(Mesh.Skeleton is not{ }Skeleton||Mesh.Palette is null||Mesh.Model is null||Runtime.Error is not null){
            return;
        }
        if(Runtime.Machine is null){
            try {
                var Walk=new AnimationClip[LocomotionDirection.Count];
                var Jog=new AnimationClip[LocomotionDirection.Count];
                for(var Direction=0;Direction<LocomotionDirection.Count;Direction++){
                    Walk[Direction]=SkeletalAssetCache.Clip(Animator.WalkClip(Direction),Skeleton);
                    Jog[Direction]=SkeletalAssetCache.Clip(Animator.JogClip(Direction),Skeleton);
                }
                var Clips=new LocomotionClips(SkeletalAssetCache.Clip(Animator.Idle,Skeleton),Walk,Jog,
                    SkeletalAssetCache.Clip(Animator.Jump,Skeleton),SkeletalAssetCache.Clip(Animator.Fall,Skeleton),SkeletalAssetCache.Clip(Animator.Land,Skeleton));
                Runtime.Machine=new LocomotionStateMachine(Skeleton,Clips,Animator.WalkSpeed,Animator.JogSpeed,Animator.BlendWeightSpeed);
                Runtime.Pose=new JointPose[Skeleton.JointCount];
            }
            catch(Exception Ex) when(Ex is InvalidDataException or IOException or ArgumentException or UnauthorizedAccessException){
                Runtime.Error=Ex.Message;
                return;
            }
        }
        if(Runtime.Machine is not{ }Machine||Runtime.Pose is not{ }Pose){
            return;
        }
        var DeltaSeconds=Math.Min(State.FrameDeltaSeconds,MaximumDeltaSeconds);
        Machine.Update(DeltaSeconds,new LocomotionInput(Animator.Speed,Animator.Direction,Animator.ShouldMove,Animator.Falling,Animator.VerticalSpeed),Pose);
        Mesh.Pose=Pose;
        Skeleton.ComputePalette(Pose,Mesh.Model,Mesh.Palette);
    }
}
