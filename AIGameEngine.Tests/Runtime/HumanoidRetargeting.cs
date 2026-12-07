using System.Numerics;
using AIGameEngine.Engine.Content.Models;
using AIGameEngine.Contracts;
using AIGameEngine.Runtime.Animation;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed class HumanoidRetargeting{
    [Fact,Trait("Category","Unit")]public void MovesTheTargetEvenWhenNamesAndIntermediateJointsDiffer(){
        var Turn=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,MathF.PI/2);
        var Source=MakeRig("source",1f,Quaternion.Identity,Quaternion.CreateFromAxisAngle(Vector3.UnitX,.63f));
        var Target=MakeRig("target",2f,Quaternion.CreateFromAxisAngle(Vector3.UnitY,.92f),Quaternion.Identity);
        var Motion=new ModelAnimationClipData("wave",0,1,30,0,[
            new("sourceHips",0,new ModelKeys<Vector3>([0f,1f],[Vector3.UnitY,new(.5f,1,0)],ModelInterpolation.Linear,[],[]),null,null),
            new("sourceAux",1,null,new ModelKeys<Quaternion>([0f,1f],[Quaternion.Identity,Turn],ModelInterpolation.Linear,[],[]),null)
        ],[],[],[],null);
        Assert.Equal(0,AnimationClip.Bind(Motion,Target).BoundTrackCount);
        var Bound=AnimationClip.BindHumanoid(Motion,Source,Target);
        var Pose=new JointPose[Target.JointCount];
        var Rest=new Matrix4x4[Target.JointCount];
        var Moved=new Matrix4x4[Target.JointCount];
        Target.ComputeModel(Target.Rest,Rest);
        Bound.Sample(Target,0,false,Pose);
        Target.ComputeModel(Pose,Moved);
        Near(Rest[2].Translation,Moved[2].Translation);
        Near(Vector3.TransformNormal(Vector3.UnitX,Rest[2]),Vector3.TransformNormal(Vector3.UnitX,Moved[2]));
        Bound.Sample(Target,1,false,Pose);
        Target.ComputeModel(Pose,Moved);
        Near(new(1,2,0),Moved[0].Translation);
        Near(Vector3.TransformNormal(Vector3.UnitX,Rest[2]*Matrix4x4.CreateFromQuaternion(Turn)),
            Vector3.TransformNormal(Vector3.UnitX,Moved[2]));
        Near(Target.Rest[1].Translation,Pose[1].Translation);
        Assert.InRange(MathF.Abs(Quaternion.Dot(Target.Rest[1].Rotation,Pose[1].Rotation)),.99999f,1.00001f);
    }
    private static Runtime.Animation.Skeleton MakeRig(string Name,float Height,Quaternion Auxiliary,Quaternion Arm){
        var Data=new ModelSkeletonData(Name,[Name+"Hips",Name+"Aux",Name+"Arm",Name+"FootL",Name+"FootR"],[-1,0,1,0,0],[
            new(new(0,Height,0),Quaternion.Identity,Vector3.One),
            new(Vector3.UnitX,Auxiliary,Vector3.One),
            new(Vector3.UnitX,Arm,Vector3.One),
            new(new(-.25f,-Height,0),Quaternion.Identity,Vector3.One),
            new(new(.25f,-Height,0),Quaternion.Identity,Vector3.One)
        ],[0,0,0,0,0],Matrix4x4.Identity);
        var Skin=new ModelSkinData(Name,0,[],[],Matrix4x4.Identity);
        return Runtime.Animation.Skeleton.FromModel(Data,Skin,new ModelAvatarData(0,0,[
            new(HumanoidBone.Hips,0),new(HumanoidBone.LeftUpperArm,2),
            new(HumanoidBone.LeftFoot,3),new(HumanoidBone.RightFoot,4)
        ],[],Height,Name));
    }
    private static void Near(Vector3 Expected,Vector3 Actual)=>Assert.InRange(Vector3.Distance(Expected,Actual),0f,1e-5f);
}
