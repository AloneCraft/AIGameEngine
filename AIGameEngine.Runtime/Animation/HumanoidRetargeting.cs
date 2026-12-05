using System.Buffers;
using System.Numerics;
using AIGameEngine.Contracts;
namespace AIGameEngine.Runtime.Animation;
/// <summary>人型の役割を対応させ、参照姿勢からの回転と腰の移動を別の骨格へ移す。</summary>
internal sealed class HumanoidRetargeting{
    private readonly Skeleton Source,Target;
    private readonly AnimationClip Clip;
    private readonly int[]SourceOfTarget;
    private readonly Quaternion[]RotationOffset;
    private readonly Quaternion SourceRoot,TargetRoot;
    private readonly int SourceHips,TargetHips;
    private readonly Vector3 SourceHipsRest,TargetHipsRest;
    private readonly float HeightRatio;
    internal HumanoidRetargeting(Skeleton Source,Skeleton Target,AnimationClip Clip){
        this.Source=Source;
        this.Target=Target;
        this.Clip=Clip;
        var SourceRoles=Source.Humanoid??throw new InvalidDataException("The animation has no humanoid bone mapping.");
        var TargetRoles=Target.Humanoid??throw new InvalidDataException("The target has no humanoid bone mapping.");
        this.SourceOfTarget=Enumerable.Repeat(-1,Target.JointCount).ToArray();
        this.RotationOffset=new Quaternion[Target.JointCount];
        this.SourceRoot=RootRotation(Source);
        this.TargetRoot=RootRotation(Target);
        var SourceRest=new Quaternion[Source.JointCount];
        var TargetRest=new Quaternion[Target.JointCount];
        WorldRotations(Source,Source.Rest,this.SourceRoot,SourceRest);
        WorldRotations(Target,Target.Rest,this.TargetRoot,TargetRest);
        foreach(var(Role,TargetJoint)in TargetRoles){
            if(!SourceRoles.TryGetValue(Role,out var SourceJoint)){continue;}
            this.SourceOfTarget[TargetJoint]=SourceJoint;
            this.RotationOffset[TargetJoint]=Quaternion.Normalize(Quaternion.Inverse(SourceRest[SourceJoint])*TargetRest[TargetJoint]);
        }
        if(Clip.BoundTrackCount==0||!SourceRoles.TryGetValue(HumanoidBone.Hips,out this.SourceHips)||
            !TargetRoles.TryGetValue(HumanoidBone.Hips,out this.TargetHips)){
            throw new InvalidDataException("Humanoid retargeting requires a motion clip and a hips mapping on both models.");
        }
        this.SourceHipsRest=ModelPosition(Source,Source.Rest,this.SourceHips);
        this.TargetHipsRest=ModelPosition(Target,Target.Rest,this.TargetHips);
        float From=LegHeight(Source,SourceRoles,this.SourceHipsRest);
        float To=LegHeight(Target,TargetRoles,this.TargetHipsRest);
        if(From>1e-5f&&To>1e-5f){
            this.HeightRatio=To/From;
        }else{
            this.HeightRatio=1f;
        }
    }
    internal int BoundTrackCount=>this.Clip.BoundTrackCount;
    // クリップは複数 Entity で共有されるため、姿勢の作業領域は呼び出しごとに借りる。
    internal void Sample(Skeleton Target,float Time,bool Loop,Span<JointPose>Pose){
        if(!ReferenceEquals(Target,this.Target)){throw new ArgumentException("The clip was bound to another humanoid skeleton.",nameof(Target));}
        var SourceBuffer=ArrayPool<JointPose>.Shared.Rent(this.Source.JointCount);
        var RotationBuffer=ArrayPool<Quaternion>.Shared.Rent(this.Source.JointCount+Target.JointCount);
        try{
            var SourcePose=SourceBuffer.AsSpan(0,this.Source.JointCount);
            var SourceWorld=RotationBuffer.AsSpan(0,this.Source.JointCount);
            var TargetWorld=RotationBuffer.AsSpan(this.Source.JointCount,Target.JointCount);
            this.Clip.Sample(this.Source,Time,Loop,SourcePose);
            WorldRotations(this.Source,SourcePose,this.SourceRoot,SourceWorld);
            Target.Rest.CopyTo(Pose);
            foreach(int Joint in Target.ParentsFirstOrder){
                int Parent=Target.ParentOf(Joint);
                Quaternion ParentRotation;
                if(Parent<0){
                    ParentRotation=this.TargetRoot;
                }else{
                    ParentRotation=TargetWorld[Parent];
                }
                int SourceJoint=this.SourceOfTarget[Joint];
                if(SourceJoint>=0){
                    var Desired=SourceWorld[SourceJoint]*this.RotationOffset[Joint];
                    Pose[Joint].Rotation=Quaternion.Normalize(Quaternion.Inverse(ParentRotation)*Desired);
                }
                TargetWorld[Joint]=Quaternion.Normalize(ParentRotation*Pose[Joint].Rotation);
            }
            var Delta=(ModelPosition(this.Source,SourcePose,this.SourceHips)-this.SourceHipsRest)*this.HeightRatio;
            var ParentModel=ModelMatrix(Target,Pose,Target.ParentOf(this.TargetHips));
            if(Matrix4x4.Invert(ParentModel,out var InverseParent)){
                Pose[this.TargetHips].Translation=Vector3.Transform(this.TargetHipsRest+Delta,InverseParent);
            }
        }finally{
            ArrayPool<Quaternion>.Shared.Return(RotationBuffer);
            ArrayPool<JointPose>.Shared.Return(SourceBuffer);
        }
    }
    private static Quaternion RootRotation(Skeleton Skeleton){
        if(Matrix4x4.Decompose(Skeleton.RootTransform,out _,out var Rotation,out _)){
            return Quaternion.Normalize(Rotation);
        }else{
            throw new InvalidDataException("The humanoid model root has an invalid transform.");
        }
    }
    private static void WorldRotations(Skeleton Skeleton,ReadOnlySpan<JointPose>Pose,Quaternion Root,Span<Quaternion>World){
        foreach(int Joint in Skeleton.ParentsFirstOrder){
            int Parent=Skeleton.ParentOf(Joint);
            Quaternion 選んだ値;
            if(Parent<0){
                選んだ値=Root;
            }else{
                選んだ値=World[Parent];
            }
            World[Joint]=Quaternion.Normalize(選んだ値*Pose[Joint].Rotation);
        }
    }
    private static float LegHeight(Skeleton Skeleton,IReadOnlyDictionary<HumanoidBone,int>Roles,Vector3 Hips){
        if(!Roles.TryGetValue(HumanoidBone.LeftFoot,out int Left)||!Roles.TryGetValue(HumanoidBone.RightFoot,out int Right)){return 0f;}
        return Hips.Y-MathF.Min(ModelPosition(Skeleton,Skeleton.Rest,Left).Y,ModelPosition(Skeleton,Skeleton.Rest,Right).Y);
    }
    private static Vector3 ModelPosition(Skeleton Skeleton,ReadOnlySpan<JointPose>Pose,int Joint)=>ModelMatrix(Skeleton,Pose,Joint).Translation;
    private static Matrix4x4 ModelMatrix(Skeleton Skeleton,ReadOnlySpan<JointPose>Pose,int Joint){
        var Result=Matrix4x4.Identity;
        for(int Current=Joint;Current>=0;Current=Skeleton.ParentOf(Current)){Result*=Pose[Current].ToMatrix();}
        return Result*Skeleton.RootTransform;
    }
}
