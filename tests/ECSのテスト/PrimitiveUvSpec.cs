using System.Numerics;
using CSharpGameEngine.Geometry;
using CSharpGameEngine.Rendering;
using Xunit;
public sealed class PrimitiveUvSpec {
    public static TheoryData<string>Shapes=>["Plane","Box","Sphere","Cylinder","Cone","Torus","Disk","Capsule"];
    private static ProceduralMeshData Create(string Shape)=>Shape switch{
        "Plane"=>ProceduralMeshFactory.CreatePlane(1f,1f),
        "Box"=>ProceduralMeshFactory.CreateBox(Vector3.One),
        "Sphere"=>ProceduralMeshFactory.CreateSphere(0.5f),
        "Cylinder"=>ProceduralMeshFactory.CreateCylinder(0.5f,2f),
        "Cone"=>ProceduralMeshFactory.CreateCone(0.5f,2f),
        "Torus"=>ProceduralMeshFactory.CreateTorus(0.35f,0.15f),
        "Disk"=>ProceduralMeshFactory.CreateDisk(0.5f),
        _=>ProceduralMeshFactory.CreateCapsule(0.5f,2f),
    };
    /// <summary>どの三角形にも絵が貼られ、外から見て左右が裏返らず、法線の画像の向きも絵と合う。</summary>
    [Theory,MemberData(nameof(Shapes))]
    public void PicturesAreNotMirrored(string Shape){
        var Mesh=Create(Shape);
        Assert.Equal(Mesh.Positions.Length,Mesh.Uvs.Length);
        Assert.Equal(Mesh.Positions.Length,Mesh.Normals.Length);
        Assert.All(Mesh.Uvs,Uv=>Assert.True(Uv is{ X:>=-1e-5f and <=1.00001f,Y:>=-1e-5f and <=1.00001f }));
        var Tangents=StageMeshGeometry.TangentsFor(Mesh.Positions,Mesh.Normals,Mesh.Uvs,Mesh.Indices);
        for(var Index=0;Index<Mesh.Indices.Length;Index+=3){
            var (A,B,C)=(Mesh.Indices[Index],Mesh.Indices[Index+1],Mesh.Indices[Index+2]);
            var (First,Second)=(Mesh.Positions[B]-Mesh.Positions[A],Mesh.Positions[C]-Mesh.Positions[A]);
            var (FirstUv,SecondUv)=(Mesh.Uvs[B]-Mesh.Uvs[A],Mesh.Uvs[C]-Mesh.Uvs[A]);
            var Area=FirstUv.X*SecondUv.Y-FirstUv.Y*SecondUv.X;
            Assert.True(MathF.Abs(Area)>1e-7f,$"{Shape} の三角形 {Index/3} に絵が貼られない");
            var Right=(First*SecondUv.Y-Second*FirstUv.Y)/Area;
            var Down=(Second*FirstUv.X-First*SecondUv.X)/Area;
            var Outward=Mesh.Normals[A]+Mesh.Normals[B]+Mesh.Normals[C];
            // 画面の右は +R、上は +U、奥は +F。外から見る人の奥は、外向きの反対。
            Assert.True(Vector3.Dot(Vector3.Cross(Right,-Down),Outward)<0f,$"{Shape} の三角形 {Index/3} で絵が裏返る");
            foreach(var Vertex in new[]{ A,B,C }){
                var Tangent=new Vector3(Tangents[Vertex].X,Tangents[Vertex].Y,Tangents[Vertex].Z);
                Assert.True(Vector3.Dot(Tangent,Right)>0f);
                Assert.True(Vector3.Dot(Vector3.Cross(Mesh.Normals[Vertex],Tangent)*Tangents[Vertex].W,-Down)>0f);
            }
        }
    }
}
