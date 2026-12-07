using System.Numerics;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Portable;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed class PortableIndirectLighting{
    [Fact,Trait("Category","Unit")]public void FloorReceiverClearanceUsesTheVerticalProbeSpacing(){
        var Volume=new GlobalIlluminationSettings(new(0,2.15f,0),new(20,1.85f,20),2.5f,8,0,1);
        var Lighting=new Runtime.Portable.PortableIndirectLighting();
        var EyeToWorld=Matrix4x4.CreateRotationX(.53f);
        Lighting.Begin(Volume,EyeToWorld,1,0);
        Assert.Equal(new Vector3(EyeToWorld.M21,EyeToWorld.M22,EyeToWorld.M23),
            new Vector3(Lighting.Packet[6].X,Lighting.Packet[6].Y,Lighting.Packet[6].Z));
        Assert.Equal(.3f/3.7f,Lighting.Packet[6].W,precision:6);
        Assert.Equal(578*4+8,Lighting.Packet.Length);
    }
    [Fact,Trait("Category","Unit")]public void ShadowingTheBounceSourceRemovesTheColoredIndirectLightAtTheProbe(){
        var Volume=new GlobalIlluminationSettings(new(0,1.5f,0),new(1,.5f,1),2,8,0,1);
        var Lighting=new Runtime.Portable.PortableIndirectLighting();
        var Floor=new Runtime.Portable.PortableReceiverMesh([-4,0,-4,0,1,0,4,0,-4,0,1,0,4,0,4,0,1,0,-4,0,4,0,1,0],
            null,[0,1,2,0,2,3]);
        var Roof=Matrix4x4.CreateTranslation(0,3,0);
        Lighting.Begin(Volume,Matrix4x4.Identity,1,2);
        Lighting.SetSurface(0,new(Floor,Matrix4x4.Identity,new(1,.25f,0),true));
        Lighting.SetSurface(1,new(Floor,Roof,Vector3.Zero,true));
        Lighting.Update(Volume,Vector3.UnitY,Vector3.One,Shadows:false);
        var First=Lighting.Packet[8];
        Assert.True(First.X>0);
        Assert.Equal(First.X*.25f,First.Y);
        Assert.Equal(0,First.Z);
        Assert.True(First.W>1);
        Assert.True(Lighting.Packet[10].X<0);
        Lighting.Update(Volume,Vector3.UnitY,Vector3.One,Shadows:true);
        Assert.Equal(new Vector4(0,0,0,First.W),Lighting.Packet[8]);
        Lighting.SetSurface(1,new(Floor,Roof,Vector3.Zero,false));
        Lighting.Update(Volume,Vector3.UnitY,Vector3.One,Shadows:true);
        Assert.Equal(First,Lighting.Packet[8]);
    }
    [Fact,Trait("Category","Unit")]public void AStableVolumeCanStopRefreshingAfterEveryProbeSettles(){
        var Volume=new GlobalIlluminationSettings(new(0,1.5f,0),new(1,.5f,1),2,2,.5f,1);
        var Lighting=new Runtime.Portable.PortableIndirectLighting();
        var Floor=new Runtime.Portable.PortableReceiverMesh([-4,0,-4,0,1,0,4,0,-4,0,1,0,4,0,4,0,1,0,-4,0,4,0,1,0],
            null,[0,1,2,0,2,3]);
        Lighting.Begin(Volume,Matrix4x4.Identity,1,1);
        Lighting.SetSurface(0,new(Floor,Matrix4x4.Identity,Vector3.One,true));
        for(int Index=0;Index<Volume.ProbeCount/Volume.ProbesPerFrame;Index++){
            Assert.True(Lighting.RefreshPending);
            Assert.False(Lighting.GridReady);
            Lighting.Update(Volume,Vector3.UnitY,Vector3.One,Shadows:false);
        }
        Assert.False(Lighting.RefreshPending);
        Assert.True(Lighting.GridReady);
        float Before=Lighting.Packet[8].X;
        Lighting.InvalidateConvergence();
        Lighting.Update(Volume,Vector3.UnitY,Vector3.Zero,Shadows:false);
        Assert.True(Lighting.RefreshPending);
        Assert.True(Lighting.GridReady);
        Assert.InRange(Lighting.Packet[8].X,Before*.49f,Before*.51f);
        for(int Index=0;Index<100&&Lighting.RefreshPending;Index++){
            Lighting.Update(Volume,Vector3.UnitY,Vector3.Zero,Shadows:false);
        }
        Assert.False(Lighting.RefreshPending);
        Assert.All(Enumerable.Range(0,Volume.ProbeCount),Index=>
            Assert.Equal(Vector3.Zero,new Vector3(Lighting.Packet[8+4*Index].X,Lighting.Packet[8+4*Index].Y,Lighting.Packet[8+4*Index].Z)));
    }
    [Fact,Trait("Category","Unit")]public void ConvergedProbesReuseSamplesUntilGeometryOrLightChanges(){
        var Volume=new GlobalIlluminationSettings(new(0,1.5f,0),new(1,.5f,1),2,8,0,1);
        var Lighting=new Runtime.Portable.PortableIndirectLighting();
        var Floor=new Runtime.Portable.PortableReceiverMesh([-4,0,-4,0,1,0,4,0,-4,0,1,0,4,0,4,0,1,0,-4,0,4,0,1,0],
            null,[0,1,2,0,2,3]);
        var Surface=new Runtime.Portable.PortableIndirectLighting.Surface(Floor,Matrix4x4.Identity,Vector3.One,true);
        Lighting.Begin(Volume,Matrix4x4.Identity,1,1);
        Lighting.SetSurface(0,Surface);
        Lighting.Update(Volume,Vector3.UnitY,Vector3.One,Shadows:false);
        Assert.False(Lighting.RefreshPending);
        var Lit=Lighting.Packet[8];
        Assert.True(Lit.X>0);
        int Revision=Lighting.PacketRevision;
        Lighting.Begin(Volume,Matrix4x4.Identity,1,1);
        Lighting.SetSurface(0,Surface);
        Lighting.Update(Volume,Vector3.UnitY,Vector3.One,Shadows:false);
        Assert.Equal(Revision,Lighting.PacketRevision);
        Lighting.Begin(Volume,Matrix4x4.CreateRotationX(.5f),2,1);
        Lighting.SetSurface(0,Surface);
        Assert.False(Lighting.RefreshPending);
        Lighting.Update(Volume,Vector3.UnitY,Vector3.One,Shadows:false);
        Assert.Equal(2,Lighting.Packet[4].W);
        Assert.Equal(Lit,Lighting.Packet[8]);
        Assert.NotEqual(Revision,Lighting.PacketRevision);
        Revision=Lighting.PacketRevision;
        Lighting.SetSurface(0,Surface with{Albedo=Vector3.Zero});
        Assert.True(Lighting.RefreshPending);
        Lighting.Update(Volume,Vector3.UnitY,Vector3.One,Shadows:false);
        Assert.Equal(0,Lighting.Packet[8].X);
        Assert.False(Lighting.RefreshPending);
        Assert.NotEqual(Revision,Lighting.PacketRevision);
        Lighting.SetSurface(0,Surface);
        Lighting.Update(Volume,Vector3.UnitY,Vector3.One,Shadows:false);
        Assert.Equal(Lit,Lighting.Packet[8]);
        Lighting.Update(Volume,Vector3.UnitY,Vector3.Zero,Shadows:false);
        Assert.Equal(0,Lighting.Packet[8].X);
        Lighting.Begin(Volume,Matrix4x4.Identity,1,0);
        Assert.True(Lighting.RefreshPending);
        Lighting.Update(Volume,Vector3.UnitY,Vector3.Zero,Shadows:false);
        Assert.Equal(new Vector4(0,0,0,1),Lighting.Packet[8]);
    }
    [Fact,Trait("Category","Unit")]public void VolumeShorterThanRayNearStaysDisabledOnConsecutiveFrames(){
        var Volume=new GlobalIlluminationSettings(Vector3.Zero,new(.0001f),1,8,0,1);
        var Lighting=new Runtime.Portable.PortableIndirectLighting();
        Lighting.Begin(Volume,Matrix4x4.Identity,1,0);
        Lighting.Update(Volume,Vector3.UnitY,Vector3.One,Shadows:false);
        int Revision=Lighting.PacketRevision;
        Lighting.Begin(Volume,Matrix4x4.Identity,1,0);
        Lighting.Update(Volume,Vector3.UnitY,Vector3.One,Shadows:false);
        Assert.Equal(0,Lighting.Packet[4].W);
        Assert.Equal(Revision,Lighting.PacketRevision);
    }
    [Fact,Trait("Category","Unit")]public void ReplacingThePoseRefreshesCachedRayTransforms(){
        var Volume=new GlobalIlluminationSettings(new(0,1.5f,0),new(1,.5f,1),2,8,0,1);
        var Mesh=new Runtime.Portable.PortableReceiverMesh([-4,0,-4,0,1,0,4,0,-4,0,1,0,4,0,4,0,1,0,-4,0,4,0,1,0],
            null,[0,1,2,0,2,3]);
        var Floor=new Runtime.Portable.PortableIndirectLighting.Surface(Mesh,Matrix4x4.Identity,Vector3.One,true);
        var Wall=Floor with{Pose=Matrix4x4.CreateRotationZ(MathF.PI/2)};
        var Updated=new Runtime.Portable.PortableIndirectLighting();
        Updated.Begin(Volume,Matrix4x4.Identity,1,1);
        Updated.SetSurface(0,Floor);
        Updated.Update(Volume,Vector3.UnitY,Vector3.One,Shadows:true);
        Assert.True(Updated.Packet[8].X>0);
        Updated.SetSurface(0,Wall);
        Updated.Update(Volume,Vector3.UnitY,Vector3.One,Shadows:true);
        var Fresh=new Runtime.Portable.PortableIndirectLighting();
        Fresh.Begin(Volume,Matrix4x4.Identity,1,1);
        Fresh.SetSurface(0,Wall);
        Fresh.Update(Volume,Vector3.UnitY,Vector3.One,Shadows:true);
        Assert.Equal(Fresh.Packet.ToArray(),Updated.Packet.ToArray());
    }
    [Fact,Trait("Category","Unit")]public void InstanceHierarchyRefitsBoundsAndPreservesCandidateOrder(){
        var Mesh=new Runtime.Portable.PortableReceiverMesh([-1,-1,3,0,0,1,1,-1,3,0,0,1,0,1,3,0,0,1]);
        var Tree=new PortableProbeInstanceTree();
        Tree.Resize(20);
        for(int Index=0;Index<19;Index++){
            Tree.Set(Index,Mesh,Matrix4x4.CreateTranslation(-4*Index,0,0),true);
        }
        Tree.Set(19,Mesh,default,false);
        Tree.Prepare();
        var Origin=new Vector3(20,0,0);
        Assert.Equal(new[]{5,19},Tree.Candidates(Origin,Vector3.UnitZ,.002f,10).ToArray());
        Tree.Set(10,Mesh,Matrix4x4.CreateTranslation(-20,0,0),true);
        Tree.Prepare();
        Assert.Equal(new[]{5,10,19},Tree.Candidates(Origin,Vector3.UnitZ,.002f,10).ToArray());
        Assert.Equal(Enumerable.Range(0,20).ToArray(),Tree.Candidates(new(1e5f,0,0),Vector3.UnitZ,.002f,10).ToArray());
        Tree.Resize(16);
        Tree.Prepare();
        Assert.Equal(new[]{5,10},Tree.Candidates(Origin,Vector3.UnitZ,.002f,10).ToArray());
    }
    [Fact,Trait("Category","Unit")]public void InstanceHierarchyRetainsIntersectionsWithRotatedAndMirroredMeshes(){
        var Mesh=new Runtime.Portable.PortableReceiverMesh([-1,-1,3,0,0,1,1,-1,3,0,0,1,0,1,3,0,0,1]);
        var Tree=new PortableProbeInstanceTree();
        Tree.Resize(40);
        var Poses=new Matrix4x4[40];
        for(int Index=0;Index<Poses.Length;Index++){
            float 選んだ値;
            if(Index%2==0){
                選んだ値=-2;
            }else{
                選んだ値=2;
            }
            var Pose=Matrix4x4.CreateScale(選んだ値,.8f,1.5f)*Matrix4x4.CreateRotationY(Index*.3f)
                *Matrix4x4.CreateTranslation(30*(Index%5)-60,4*(Index%3),40*(Index/5)-160);
            Assert.True(Matrix4x4.Invert(Pose,out var Inverse));
            Poses[Index]=Pose;
            Tree.Set(Index,Mesh,Inverse,true);
        }
        Tree.Prepare();
        for(int Index=0;Index<Poses.Length;Index++){
            var Pose=Poses[Index];
            Assert.True(Matrix4x4.Invert(Pose,out var Inverse));
            var Origin=Vector3.Transform(new(0,.9f,0),Pose);
            var Direction=Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ,Pose));
            Assert.True(Mesh.IntersectsAny(Vector3.Transform(Origin,Inverse),Vector3.TransformNormal(Direction,Inverse),.002f,10,null));
            Assert.Contains(Index,Tree.Candidates(Origin,Direction,.002f,10).ToArray());
        }
    }
}
