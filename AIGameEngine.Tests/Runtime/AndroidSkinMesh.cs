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
    [Fact,Trait("Category","Unit")]public void PublishedPoseDeformsTangentsWithTheSameWeights(){
        var Base=AndroidIndexedMesh.Create([Vector3.Zero,Vector3.UnitX,Vector3.UnitY],
            [Vector3.UnitZ,Vector3.UnitZ,Vector3.UnitZ],[0u,1u,2u]);
        ushort[]Joints=new ushort[24];
        float[]Weights=new float[24];
        //頂点0は関節1だけ、頂点1は関節0と1を半分ずつ、頂点2は重みなし
        Joints[0]=1;
        Weights[0]=1;
        Joints[9]=1;
        Weights[8]=Weights[9]=.5f;
        StageSkinCreateInfo Skin=new(){JointCount=2,JointIndices=Joints,Weights=Weights};
        var Palette=new[]{Matrix4x4.Identity,new Matrix4x4(1,0,0,0,0,0,1,0,0,-1,0,0,4,0,0,1)};
        {
            //接線は平行移動を受けずに回り、w の従法線の符号はそのまま残る
            var Tangents=new Runtime.Android.AndroidSkinMesh(Base,Skin,[new(0,1,0,-1),new(0,1,0,1),new(1,0,0,-1)]).Capture(Palette,1).Tangents;
            Assert.NotNull(Tangents);
            Assert.Equal(new Vector4(0,0,1,-1),Tangents[0]);
            Assert.InRange(Tangents[1].Y,.707f,.708f);
            Assert.InRange(Tangents[1].Z,.707f,.708f);
            Assert.Equal(1,Tangents[1].W);
            //重みのない頂点は変形前の接線を保つ
            Assert.Equal(new Vector4(1,0,0,-1),Tangents[2]);
        }
        {
            //変形前の接線を渡さなかったスキンは接線を持たない
            Assert.Null(new Runtime.Android.AndroidSkinMesh(Base,Skin).Capture(Palette,1).Tangents);
        }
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
