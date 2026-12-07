using System.Numerics;
using AIGameEngine.Engine.Content.Models;
using AIGameEngine.Runtime.Animation;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed class LocomotionStateMachine{
    [Fact,Trait("Category","Unit")]public void PlaybackRateAndIdleLoopControlTheSampledPose(){
        var Skeleton=MakeSkeleton();
        var Motion=Clip(Skeleton,0,1);
        var Clips=LocomotionClips.ForwardOnly(Motion,Motion,Motion,Motion,Motion,Motion);
        var Looping=new Runtime.Animation.LocomotionStateMachine(Skeleton,Clips,3,6);
        var Once=new Runtime.Animation.LocomotionStateMachine(Skeleton,Clips,3,6,5,new(2,false,.2f,.3f));
        var Pose=new JointPose[1];
        Looping.Update(.25f,default,Pose);
        Assert.Equal(.25f,Pose[0].Translation.X,4);
        Once.Update(.25f,default,Pose);
        Assert.Equal(.5f,Pose[0].Translation.X,4);
        Once.Update(.5f,default,Pose);
        Assert.Equal(1f,Pose[0].Translation.X,4);
        Looping.Update(1f,default,Pose);
        Assert.Equal(.25f,Pose[0].Translation.X,4);
    }
    [Fact,Trait("Category","Unit")]public void GroundTransitionUsesWallTimeAtDoublePlaybackRate(){
        var Skeleton=MakeSkeleton();
        var Idle=Clip(Skeleton,0,0);
        var Walk=Clip(Skeleton,10,10);
        var Clips=LocomotionClips.ForwardOnly(Idle,Walk,Walk,Idle,Idle,Idle);
        var Machine=new Runtime.Animation.LocomotionStateMachine(Skeleton,Clips,3,6,5,new(2,true,.4f,0));
        var Pose=new JointPose[1];
        Machine.Update(.1f,default,Pose);
        var Moving=new LocomotionInput(3,0,true,false,0);
        Machine.Update(.2f,Moving,Pose);
        Assert.Equal(5f,Pose[0].Translation.X,4);
        Machine.Update(.2f,Moving,Pose);
        Assert.Equal(10f,Pose[0].Translation.X,4);
        Machine.Update(.01f,default,Pose);
        Assert.Equal(0f,Pose[0].Translation.X,4);
    }
    private static Runtime.Animation.Skeleton MakeSkeleton()=>Runtime.Animation.Skeleton.FromModel(new ModelSkeletonData("Rig",["Root"],[-1],
        [new(Vector3.Zero,Quaternion.Identity,Vector3.One)],[0],Matrix4x4.Identity),
        new ModelSkinData("Rig",0,[],[],Matrix4x4.Identity));
    private static AnimationClip Clip(Runtime.Animation.Skeleton Skeleton,float Start,float End)=>AnimationClip.Bind(
        new ModelAnimationClipData("Motion",0,1,30,0,[new("Root",0,
            new ModelKeys<Vector3>([0f,1f],[new(Start,0,0),new(End,0,0)],ModelInterpolation.Linear,[],[]),null,null)],[],[],[],null),Skeleton);
}
