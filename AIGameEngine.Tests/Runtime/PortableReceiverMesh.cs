using System.Numerics;
using AIGameEngine.Runtime.Portable;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed class PortableReceiverMesh{
    [Theory,Trait("Category","Unit")][InlineData(0)][InlineData(16)][InlineData(32)]public void InterleavedIslandsKeepHolesAndChooseNearestVisibleTriangle(int IndexBits){
        List<Vector3>Points=[];
        // 複数の葉になるよう奥・手前の面を交互に、空間順とは異なる順で登録する。
        for(int I=0;I<64;I++){
            float 選んだ値3;
            if(I<32){
                選んだ値3=7;
            }else{
                選んだ値3=2;
            }
            float X=4*((I*13)%32-16),Z=選んだ値3;
            Points.Add(new(X-1,-1,Z));Points.Add(new(X,1,Z));Points.Add(new(X+1,-1,Z));
        }
        // R16 は 32767 を越える頂点番号も参照できる。
        int Offset;
        if(IndexBits==16){
            Offset=32768;
        }else{
            Offset=0;
        }
        var Vertices=new float[(Offset+Points.Count)*6];
        for(int I=0;I<Points.Count;I++){
            int J=(Offset+I)*6;var P=Points[I];
            Vertices[J]=P.X;Vertices[J+1]=P.Y;Vertices[J+2]=P.Z;
        }
        var Indices=Enumerable.Range(Offset,Points.Count).ToArray();
        short[]?選んだ値;
        if(IndexBits==16){
            選んだ値=Indices.Select(I=>unchecked((short)I)).ToArray();
        }else{
            選んだ値=null;
        }
        int[]?選んだ値2;
        if(IndexBits==32){
            選んだ値2=Indices;
        }else{
            選んだ値2=null;
        }
        var Mesh=new Runtime.Portable.PortableReceiverMesh(Vertices,選んだ値,選んだ値2);
        Assert.True(Mesh.TryIntersect(Vector3.Zero,Vector3.UnitZ,.01f,100,null,out var First));
        Assert.Equal(2,First);
        Assert.True(Mesh.TryIntersect(Vector3.Zero,Vector3.UnitZ,3,7,null,out var Second));
        Assert.Equal(7,Second);
        Assert.False(Mesh.TryIntersect(new(2,0,0),Vector3.UnitZ,0,100,null,out _));
        Assert.False(Mesh.TryIntersect(Vector3.Zero,Vector3.UnitZ,2.01f,6.99f,null,out _));
        Assert.True(Mesh.IntersectsAny(Vector3.Zero,Vector3.UnitZ,.01f,100,null));
        Assert.True(Mesh.IntersectsAny(Vector3.Zero,Vector3.UnitZ,3,7,null));
        Assert.False(Mesh.IntersectsAny(new(2,0,0),Vector3.UnitZ,0,100,null));
        Assert.False(Mesh.IntersectsAny(Vector3.Zero,Vector3.UnitZ,2.01f,6.99f,null));
    }
    [Fact,Trait("Category","Unit")]public void AFlattenedMirroredMeshStillReceivesLightOnBothFaces(){
        float[]Vertices=[-1,-1,3,0,0,1,1,-1,3,0,0,1,0,1,3,0,0,1];
        var Mesh=new Runtime.Portable.PortableReceiverMesh(Vertices);
        var Pose=Matrix4x4.CreateScale(-2,1,0)*Matrix4x4.CreateTranslation(0,0,5);
        Assert.True(Mesh.TryIntersect(Vector3.Zero,Vector3.UnitZ,5,5,Pose,out var Front));
        Assert.True(Mesh.TryIntersect(new(0,0,10),-Vector3.UnitZ,5,5,Pose,out var Back));
        Assert.Equal(5,Front);
        Assert.Equal(Front,Back);
        Assert.True(Mesh.IntersectsAny(Vector3.Zero,Vector3.UnitZ,5,5,Pose));
        Assert.True(Mesh.IntersectsAny(new(0,0,10),-Vector3.UnitZ,5,5,Pose));
        Assert.False(Mesh.IntersectsAny(Vector3.Zero,Vector3.UnitZ,0,100,Matrix4x4.CreateScale(0)));
        Assert.False(Mesh.TryIntersect(Vector3.Zero,Vector3.UnitZ,0,100,Matrix4x4.CreateScale(0),out _));
        Assert.False(new Runtime.Portable.PortableReceiverMesh([]).TryIntersect(Vector3.Zero,Vector3.UnitZ,0,100,null,out _));
    }
    [Theory,Trait("Category","Unit")][InlineData(-90)][InlineData(90)]public void SharedEdgesAndThinTrianglesKeepTheirDepthAtDifferentMeshScales(int Exponent){
        float Width=MathF.ScaleB(1f,Exponent),Height=MathF.ScaleB(1f,Exponent-15);
        // XYの代わりにYZに面を置き、X主軸の斜めレイが対角線上を正確に通るようにする。
        float[]Vertices=[2,-Width,-Height,0,0,0,2,Width,-Height,0,0,0,2,Width,Height,0,0,0,2,-Width,Height,0,0,0];
        var Mesh=new Runtime.Portable.PortableReceiverMesh(Vertices,null,[0,1,2,0,2,3]);
        var D=new Vector3(1,MathF.ScaleB(Width,-96),0);
        Assert.True(Mesh.TryIntersect(new(0,-2*D.Y,0),D,2,2,null,out float Hit));
        Assert.Equal(2,Hit);
        Assert.False(Mesh.TryIntersect(new(0,-2*D.Y,2*Height),D,0,3,null,out _));
    }
}
