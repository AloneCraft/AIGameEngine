using System.Numerics;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Android;
using AIGameEngine.Runtime.Portable;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed class AndroidSkinMesh{
    [Fact,Trait("Category","Unit")]public void PublishedPoseOwnsPaletteAndDeformsIndexedVertices(){
        var Base=AndroidIndexedMesh.Create([Vector3.Zero,Vector3.UnitX,Vector3.UnitY],
            [Vector3.UnitY,Vector3.UnitY,Vector3.UnitY],[0u,1u,2u]);
        ushort[]Joints=new ushort[24];
        float[]Weights=new float[24];
        Weights[0]=.25f;
        Joints[1]=1;
        Weights[1]=.25f;
        Weights[8]=1;
        StageSkinCreateInfo Skin=new(){JointCount=2,JointIndices=Joints,Weights=Weights};
        var Instance=new Runtime.Android.AndroidSkinMesh(Base,Skin);
        var Palette=new[]{Matrix4x4.Identity,new Matrix4x4(1,0,0,0,0,0,1,0,0,-1,0,0,4,0,0,1)};
        var Pose=Instance.Capture(Palette,1);
        Palette[1]=Matrix4x4.Identity;
        var Next=Instance.Capture(Palette,2);
        var Deformed=Pose.Geometry;
        Assert.Same(Base.Indices16,Deformed.Indices16);
        Assert.Equal(2,Deformed.Vertices[0]);
        Assert.InRange(Deformed.Vertices[4],.707f,.708f);
        Assert.InRange(Deformed.Vertices[5],.707f,.708f);
        Assert.Equal(1,Deformed.Vertices[13]);
        Assert.Equal(new Vector3(1,.5f,0),Deformed.Bounds.Center);
        Assert.Equal(new Vector3(1,.5f,0),Deformed.Bounds.Extent);
        Assert.Equal(0,Next.Geometry.Vertices[0]);
        Assert.Equal(0,Base.Vertices[0]);
        Assert.Same(Pose.Geometry,Pose.Geometry);
        Assert.Same(Next,Instance.Capture(Palette,3));
    }
    [Fact,Trait("Category","Unit")]public void ShadowReceiverRefitUsesDeformedSurfaceAndKeepsOldSnapshot(){
        var Base=AndroidIndexedMesh.Create([Vector3.Zero,Vector3.UnitX,Vector3.UnitY],
            [Vector3.UnitZ,Vector3.UnitZ,Vector3.UnitZ],[0u,1u,2u]);
        float[]Weights=new float[24];
        Weights[0]=Weights[8]=Weights[16]=1;
        var Instance=new Runtime.Android.AndroidSkinMesh(Base,new StageSkinCreateInfo{JointCount=1,JointIndices=new ushort[24],Weights=Weights});
        var Geometry=Instance.Capture([Matrix4x4.CreateTranslation(0,0,2)],1).Geometry;
        var BindReceiver=new Runtime.Portable.PortableReceiverMesh(Base.Vertices,Base.Indices16);
        var Active=BindReceiver.Refit(Geometry.Vertices);
        var Origin=new Vector3(.25f,.25f,-1);
        Assert.True(Active.TryIntersect(Origin,Vector3.UnitZ,0,100,null,out var DeformedHit));
        Assert.True(BindReceiver.TryIntersect(Origin,Vector3.UnitZ,0,100,null,out var BindHit));
        Assert.Equal(3,DeformedHit);
        Assert.Equal(1,BindHit);
    }
}
