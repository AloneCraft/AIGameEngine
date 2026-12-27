using System.Numerics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Animation;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
using EcsWorld=CSharpGameEngine.Entities.World;
namespace CSharpGameEngine.Runtime.Character;
/// <summary>
/// キャラクターの足を地面へ合わせる（CR_Mannequin_FootIK、ADR-0078/M0107、<see cref="FootIk"/>を参照）。
/// 移動姿勢の作成後、パレットをレンダラーへ渡す前に実行する。物理ワールドで両足下の地面をトレースし、オフセットを平滑化して姿勢を編集し、
/// スキニングパレットを再計算する。プレゼンテーションデータであり、シミュレーションへは反映しない。
/// </summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(LocomotionAnimation))]
internal struct FootIkUpdate:ISystem {
    private const float MaximumDeltaSeconds=0.1f;
    private List<PhysicsRayHit>?Hits;
    public void Update(Entity Entity,ref SkeletalMeshRuntime Mesh,ref LocomotionRuntime Motion,ref Locomotion Animator,ref FootIk Settings,ref FootIkRuntime Runtime,IPhysicsHost Host,ref State State){
        if(Runtime.Error is not null||Mesh.Skeleton is not{ }Skeleton||Mesh.Model is null||Mesh.Palette is null||Motion.Pose is not{ }Pose){
            return;
        }
        if(Runtime.Pose is null){
            try {
                Runtime.Pose=new FootIkPose(Skeleton,Settings);
                Runtime.Scratch=new Matrix4x4[Skeleton.JointCount];
            }
            catch(ArgumentException Ex){
                // 指定されたジョイントを持たないスケルトンでは、アニメーション姿勢を維持する。理由はコンポーネントに記録する。
                Runtime.Error=Ex.Message;
                return;
            }
        }
        var Ik=Runtime.Pose;
        var Tracing=!Animator.Falling;
        float?Left=null;
        float?Right=null;
        if(Tracing&&RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out var Frame)==FixedTransformResolveStatus.Success&&Frame==Host.Physics.Frame){
            var Scratch=this.Hits??=[];
            var Tilt=TiltAbove(Entity,State.World);
            Left=GroundHeight(Scratch,Host.Physics.Active.MutableWorld,World,Ik.TraceOrigin(Mesh.Model,FootIkPose.Left),Settings.TraceTop,Settings.TraceBottom,Tilt);
            Right=GroundHeight(Scratch,Host.Physics.Active.MutableWorld,World,Ik.TraceOrigin(Mesh.Model,FootIkPose.Right),Settings.TraceTop,Settings.TraceBottom,Tilt);
        }
        Ik.Update(Math.Min(State.FrameDeltaSeconds,MaximumDeltaSeconds),Tracing,Left,Right);
        if(Ik.IsNeutral){
            return;
        }
        // 動きを重ねたときは、描く姿勢が移動の姿勢と別の並びになる。
        var Shown=Mesh.Pose??Pose;
        Ik.Apply(Shown,Runtime.Scratch!);
        Skeleton.ComputePalette(Shown,Mesh.Model,Mesh.Palette);
    }
    /// <summary><paramref name="Entity"/> か、その親のキャラクターの「上」。どれもキャラクターでなければ、まっすぐ。</summary>
    internal static LogicalQuaternion TiltAbove(Entity Entity,EcsWorld World){
        for(var Current=Entity;;){
            if(World.TryGetComponent(Current,out CharacterMotionState Motion)){return CharacterTilt.Of(Motion.Tilt);}
            if(!World.TryGetComponent(Current,out Parent Parent)){return LogicalQuaternion.Identity;}
            Current=Parent.Value;
        }
    }
    /// <summary>
    /// モデル空間のレイ開始位置より下にある地面の高さを、メッシュ原点（ノード原点。UEのコンポーネント原点）基準で、<paramref name="Tilt"/> の「上」に沿って表す。
    /// レイの長さ以内に何も検出しない場合、または値を表現できない場合はnull。
    /// </summary>
    internal static float?GroundHeight(List<PhysicsRayHit>Results,DeterministicPhysicsWorld Physics,in FixedAffineTransform World,Vector3 Origin,float TraceTop,float TraceBottom,in LogicalQuaternion Tilt=default){
        if(!LogicalScalar.TryFromSingle(Origin.X,out var R)||!LogicalScalar.TryFromSingle(Origin.Y,out var U)||!LogicalScalar.TryFromSingle(Origin.Z,out var F)
            ||!World.Logical.TryTransformPoint(new Logical.Vector3(R,U,F),out var Start)){
            return null;
        }
        var Length=TraceTop+TraceBottom;
        if(!(Length>0f)||!LogicalScalar.TryFromSingle(Length,out var Distance)){
            return null;
        }
        Results.Clear();
        PhysicsQueryResult Result;
        Logical.Vector3 Up;
        try {
            Up=CharacterTilt.ToWorld(Tilt,Logical.Vector3.UnitU);
            Result=Physics.Raycast(new PhysicsRay(Start,-Up,Distance),PhysicsLayerMask.All,Results);
        }
        catch(OverflowException){
            return null;
        }
        if(Result.Status!=PhysicsQueryStatus.Success||Results.Count==0){
            return null;
        }
        var Nearest=Results[0];
        foreach(var Candidate in Results){
            if(Candidate.Distance<Nearest.Distance){
                Nearest=Candidate;
            }
        }
        return Logical.Vector3.Dot(Nearest.Point-World.Logical.Translation,Up).TryToSingle(out var Height)?Height:null;
    }
}
/// <summary>
/// 一人称視点の腕をボディに追従させる（ABP_FP_CopyおよびCtrlRig_FPWarp、ADR-0078/M0107、<see cref="FirstPersonPose"/>を参照）。
/// <see cref="FirstPersonPose"/>を持つメッシュはボディのメッシュの子となる。ボディの最終姿勢（足IK後）を取り込み、
/// <see cref="FirstPersonRig"/>で変形して、独自のスキニングパレットを計算する。
/// </summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(FootIkUpdate))]
internal struct FirstPersonPoseUpdate:ISystem {
    public void Update(ref SkeletalMeshRuntime Mesh,ref FirstPersonPose Settings,ref FirstPersonPoseRuntime Runtime,in Parent<LocomotionRuntime> Body){
        if(Runtime.Error is not null||Mesh.Skeleton is not{ }Skeleton||Mesh.Model is null||Mesh.Palette is null||Body.Value.Pose is not{ }Source){
            return;
        }
        if(Runtime.Rig is null){
            try {
                Runtime.Rig=new FirstPersonRig(Skeleton,Settings);
                Runtime.Pose=new JointPose[Skeleton.JointCount];
                Runtime.Scratch=new Matrix4x4[Skeleton.JointCount];
            }
            catch(ArgumentException Ex){
                // 指定されたジョイントを持たないスケルトンでは、バインド姿勢を維持する。理由はコンポーネントに記録する。
                Runtime.Error=Ex.Message;
                return;
            }
        }
        if(Source.Length<Skeleton.JointCount){
            return;
        }
        var Pose=Runtime.Pose!;
        Source.AsSpan(0,Skeleton.JointCount).CopyTo(Pose);
        Runtime.Rig.Apply(Pose,Runtime.Scratch!);
        Skeleton.ComputePalette(Pose,Mesh.Model,Mesh.Palette);
    }
}
