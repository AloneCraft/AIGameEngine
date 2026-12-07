using System.Numerics;
using AIGameEngine.Engine.Content.Models;
using AIGameEngine.Runtime.Animation;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed class Skeleton{
    [Fact,Trait("Category","Unit")]public void DifferentInverseBindsFollowTheSameAnimatedJoint(){
        var Rig=new ModelSkeletonData("model",["hips","hand"],[-1,0],
            [new(new(0,2,0),Quaternion.Identity,Vector3.One),new(Vector3.UnitX,Quaternion.Identity,Vector3.One)],
            [0,0],Matrix4x4.Identity);
        var Skin=new ModelSkinData("combined",0,[1,0,1],
            [Matrix4x4.CreateTranslation(-1,-2,0),Matrix4x4.CreateTranslation(0,-2,0),Matrix4x4.CreateTranslation(-2,-2,0)],
            Matrix4x4.Identity);
        var RuntimeSkeleton=Runtime.Animation.Skeleton.FromModel(Rig,Skin);
        var(Slots,Count)=Skin.PaletteLayout(RuntimeSkeleton.JointCount);
        Assert.Equal(new[]{1,0,2},Slots);
        Assert.Equal(Count,RuntimeSkeleton.PaletteCount);
        Assert.Equal(2,RuntimeSkeleton.JointCount);
        var Model=new Matrix4x4[RuntimeSkeleton.JointCount];
        var Palette=new Matrix4x4[Count];
        var Pose=RuntimeSkeleton.Rest.ToArray();
        RuntimeSkeleton.ComputePalette(Pose,Model,Palette);
        Assert.Equal(Vector3.Zero,Palette[Slots[0]].Translation);
        Assert.Equal(-Vector3.UnitX,Palette[Slots[2]].Translation);
        Pose[1].Translation+=new Vector3(0,0,3);
        RuntimeSkeleton.ComputePalette(Pose,Model,Palette);
        Assert.Equal(new Vector3(0,0,3),Palette[Slots[0]].Translation);
        Assert.Equal(new Vector3(-1,0,3),Palette[Slots[2]].Translation);
    }
}
