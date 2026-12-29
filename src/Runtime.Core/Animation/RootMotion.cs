using System.Numerics;
namespace CSharpGameEngine.Runtime.Animation;
/// <summary>根の関節の水平の移動と、縦の軸まわりの向き。</summary>
public readonly record struct RootPlace(Vector3 Position,float Yaw) {
    /// <summary><paramref name="From"/> から見た <paramref name="To"/>。</summary>
    public static RootPlace Between(in RootPlace From,in RootPlace To)=>new(Vector3.Transform(To.Position-From.Position,Quaternion.CreateFromAxisAngle(Vector3.UnitY,-From.Yaw)),MathF.IEEERemainder(To.Yaw-From.Yaw,MathF.Tau));
    /// <summary>この場所から、さらに <paramref name="Step"/> だけ動いた場所。</summary>
    public RootPlace Then(in RootPlace Step)=>new(this.Position+Vector3.Transform(Step.Position,Quaternion.CreateFromAxisAngle(Vector3.UnitY,this.Yaw)),this.Yaw+Step.Yaw);
}
public static class RootMotion {
    private static int RootOf(Skeleton Skeleton)=>Skeleton.ParentsFirstOrder[0];
    public static RootPlace Of(Skeleton Skeleton,ReadOnlySpan<JointPose>Pose){
        var Joint=RootOf(Skeleton);
        var Model=Pose[Joint].ToMatrix()*Skeleton.RootTransform;
        var Rest=Skeleton.Rest[Joint].ToMatrix()*Skeleton.RootTransform;
        var Forward=Vector3.TransformNormal(Vector3.TransformNormal(Vector3.UnitZ,Matrix4x4.Transpose(TwoBoneIk.RotationOf(Rest))),TwoBoneIk.RotationOf(Model));
        var Place=Model.Translation-Rest.Translation;
        return new(new(Place.X,0f,Place.Z),MathF.Atan2(Forward.X,Forward.Z));
    }
    /// <summary>動きの <paramref name="From"/> 秒から <paramref name="Seconds"/> 秒進む間に、根が動いた分。繰り返す動きの継ぎ目も数える。</summary>
    public static RootPlace Advance(AnimationClip Clip,Skeleton Skeleton,float From,float Seconds,bool Loop,Span<JointPose>Scratch){
        RootPlace At(float Time,Span<JointPose>Pose){ Clip.Sample(Skeleton,Time,false,Pose);return Of(Skeleton,Pose); }
        var Start=At(From,Scratch);
        var End=From+Seconds;
        if(!Loop||Clip.DurationSeconds<=0f){ return RootPlace.Between(Start,At(Math.Clamp(End,0f,Clip.DurationSeconds),Scratch)); }
        var Total=default(RootPlace);
        while(End>Clip.DurationSeconds){
            Total=Total.Then(RootPlace.Between(Start,At(Clip.DurationSeconds,Scratch)));
            Start=At(0f,Scratch);
            End-=Clip.DurationSeconds;
        }
        while(End<0f){
            Total=Total.Then(RootPlace.Between(Start,At(0f,Scratch)));
            Start=At(Clip.DurationSeconds,Scratch);
            End+=Clip.DurationSeconds;
        }
        return Total.Then(RootPlace.Between(Start,At(End,Scratch)));
    }
    /// <summary>根の水平の移動と向きを、静止した姿勢へ戻す。上下と傾きは残す。</summary>
    public static void Pin(Skeleton Skeleton,Span<JointPose>Pose){
        var Joint=RootOf(Skeleton);
        var Place=Of(Skeleton,Pose);
        var Model=Pose[Joint].ToMatrix()*Skeleton.RootTransform;
        var Rest=(Skeleton.Rest[Joint].ToMatrix()*Skeleton.RootTransform).Translation;
        Model.Translation-=Place.Position+new Vector3(Rest.X,0f,Rest.Z);
        Model*=Matrix4x4.CreateRotationY(-Place.Yaw);
        Model.Translation+=new Vector3(Rest.X,0f,Rest.Z);
        if(!Matrix4x4.Invert(Skeleton.RootTransform,out var Inverse)){ return; }
        var Local=Model*Inverse;
        Pose[Joint].Translation=Local.Translation;
        Pose[Joint].Rotation=TwoBoneIk.ToQuaternion(TwoBoneIk.RotationOf(Local));
    }
}
