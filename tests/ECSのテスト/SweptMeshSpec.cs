using System.Numerics;
using CSharpGameEngine.Rendering;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>道に沿って押し出した形。</summary>
public sealed class SweptMeshSpec {
    /// <summary>面がすべて外を向いた閉じた形なら、体積が断面×道のりになる。</summary>
    private static float Volume(StageMeshCreateInfo Mesh){
        var Sum=0f;
        for(var Index=0;Index<Mesh.Indices.Count;Index+=3){
            var A=Mesh.Positions[(int)Mesh.Indices[Index]];
            var B=Mesh.Positions[(int)Mesh.Indices[Index+1]];
            var C=Mesh.Positions[(int)Mesh.Indices[Index+2]];
            Assert.True(Vector3.Dot(Vector3.Cross(B-A,C-A),Mesh.Normals[(int)Mesh.Indices[Index]])<=1e-6f);
            Sum-=Vector3.Dot(A,Vector3.Cross(B,C))/6f;
        }
        return Sum;
    }
    [Fact]public void AStraightBoxIsClosed(){
        SweepFrame[]Frames=[new(new(5f,1f,0f),Vector3.UnitZ),new(new(5f,1f,4f),Vector3.UnitZ),new(new(5f,1f,10f),Vector3.UnitZ)];
        Assert.InRange(Volume(SweptMesh.Build(Frames,false,2f,0.5f,0)),9.99f,10.01f);
        Assert.InRange(Volume(SweptMesh.Build(Frames,false,1f,1f,32)),MathF.PI*2.5f*0.98f,MathF.PI*2.5f);
    }
    [Fact]public void AVerticalPipeIsClosed(){
        SweepFrame[]Frames=[new(Vector3.Zero,Vector3.UnitY),new(new(0f,3f,0f),Vector3.UnitY)];
        Assert.InRange(Volume(SweptMesh.Build(Frames,false,1f,1f,0)),2.99f,3.01f);
    }
    [Fact]public void ARingHasNoEnds(){
        var Frames=new SweepFrame[64];
        for(var Index=0;Index<64;Index++){
            var Angle=MathF.Tau*Index/64f;
            Frames[Index]=new(new(10f*MathF.Sin(Angle),0f,10f*MathF.Cos(Angle)),new(MathF.Cos(Angle),0f,-MathF.Sin(Angle)));
        }
        var Mesh=SweptMesh.Build(Frames,true,2f,1f,0);
        Assert.InRange(Volume(Mesh),MathF.Tau*20f*0.99f,MathF.Tau*20f*1.01f);
        Assert.Equal(64*2*4*3,Mesh.Indices.Count);
    }
}
