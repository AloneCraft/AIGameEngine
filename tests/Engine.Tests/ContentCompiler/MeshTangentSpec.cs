using System.Numerics;
using System.Text;
using AIGameEngine.Contracts;
using AIGameEngine.Import.Fbx;
using AIGameEngine.Import.Gltf;
using Xunit;
namespace AIGameEngine.ContentCompiler.Tests;
/// <summary>取り込んだ形の接線が、法線の画像の決まり（赤は U の増える向き、緑は絵の上、つまり V の減る向き）に合うことを確かめる。</summary>
public sealed class MeshTangentSpec:IDisposable{
    private readonly string Folder=Directory.CreateTempSubdirectory("cge-tangent-").FullName;
    public void Dispose()=>Directory.Delete(this.Folder,true);
    /// <summary>シェーダーと同じ式で求めた緑の向きを、三角形の絵の座標から求めた向きと比べる。</summary>
    internal static void AssertFrame(IReadOnlyList<Vector3>Positions,IReadOnlyList<Vector3>Normals,IReadOnlyList<Vector4>Tangents,IReadOnlyList<Vector2>Uvs,IReadOnlyList<uint>Indices){
        Assert.NotEmpty(Indices);
        for(var Index=0;Index<Indices.Count;Index+=3){
            var (A,B,C)=((int)Indices[Index],(int)Indices[Index+1],(int)Indices[Index+2]);
            var (First,Second)=(Positions[B]-Positions[A],Positions[C]-Positions[A]);
            var (FirstUv,SecondUv)=(Uvs[B]-Uvs[A],Uvs[C]-Uvs[A]);
            var Area=FirstUv.X*SecondUv.Y-FirstUv.Y*SecondUv.X;
            var Right=Vector3.Normalize((First*SecondUv.Y-Second*FirstUv.Y)/Area);
            var Down=Vector3.Normalize((Second*FirstUv.X-First*SecondUv.X)/Area);
            foreach(var Vertex in (int[])[A,B,C]){
                var Tangent=new Vector3(Tangents[Vertex].X,Tangents[Vertex].Y,Tangents[Vertex].Z);
                Assert.InRange(Vector3.Dot(Tangent,Right),0.99f,1.01f);
                Assert.InRange(Vector3.Dot(Vector3.Cross(Normals[Vertex],Tangent)*Tangents[Vertex].W,-Down),0.99f,1.01f);
            }
        }
    }
    /// <summary>手前を向いた 1 m 四方の板の glTF。絵は正しい向き。<paramref name="Mirrored"/> なら左右を裏返す。</summary>
    internal static string Gltf(bool Mirrored,bool HasTangents){
        var Side=Mirrored?-1f:1f;
        float U(float X)=>Mirrored?1f-X:X;
        float[]Values=[0,0,0,1,0,0,1,1,0,0,1,0, 0,0,1,0,0,1,0,0,1,0,0,1, U(0),1,U(1),1,U(1),0,U(0),0, Side,0,0,Side,Side,0,0,Side,Side,0,0,Side,Side,0,0,Side];
        byte[]Bytes=[..Values.SelectMany(BitConverter.GetBytes),..((ushort[])[0,1,2,0,2,3]).SelectMany(BitConverter.GetBytes)];
        return """
        {"asset":{"version":"2.0"},"scene":0,"scenes":[{"nodes":[0]}],"nodes":[{"name":"板","mesh":0}],
         "buffers":[{"byteLength":204,"uri":"data:application/octet-stream;base64,@DATA@"}],
         "bufferViews":[{"buffer":0,"byteOffset":0,"byteLength":48},{"buffer":0,"byteOffset":48,"byteLength":48},{"buffer":0,"byteOffset":96,"byteLength":32},{"buffer":0,"byteOffset":128,"byteLength":64},{"buffer":0,"byteOffset":192,"byteLength":12}],
         "accessors":[{"bufferView":0,"componentType":5126,"count":4,"type":"VEC3","min":[0,0,0],"max":[1,1,0]},{"bufferView":1,"componentType":5126,"count":4,"type":"VEC3"},{"bufferView":2,"componentType":5126,"count":4,"type":"VEC2"},{"bufferView":3,"componentType":5126,"count":4,"type":"VEC4"},{"bufferView":4,"componentType":5123,"count":6,"type":"SCALAR"}],
         "meshes":[{"name":"板","primitives":[{"attributes":{"POSITION":0,"NORMAL":1,"TEXCOORD_0":2@TANGENT@},"indices":4}]}]}
        """.Replace("@DATA@",Convert.ToBase64String(Bytes)).Replace("@TANGENT@",HasTangents?",\"TANGENT\":3":"");
    }
    [Theory,Trait("Category","Unit"),InlineData(false,false),InlineData(true,false),InlineData(false,true),InlineData(true,true)]
    public void GltfScene(bool Mirrored,bool HasTangents){
        var Source=Path.Combine(this.Folder,"板.gltf");
        File.WriteAllText(Source,Gltf(Mirrored,HasTangents),new UTF8Encoding(false));
        var Mesh=Assert.Single(GltfImporter.ImportScene(Source).Scene!.Meshes);
        AssertFrame(Mesh.Positions,Mesh.Normals,Mesh.Tangents,Mesh.Uvs,[..Mesh.Indices]);
    }
    /// <summary>FBX の絵の座標は下が 0。取り込みで上を 0 に直した後も、向きが合う。</summary>
    [Theory,Trait("Category","Unit"),InlineData(false),InlineData(true)]
    public void Fbx(bool Mirrored){
        var Uv="0,0,1,0,1,1,0,1";
        if(Mirrored){Uv="1,0,0,0,0,1,1,1";}
        var Source=Path.Combine(this.Folder,"plane.fbx");
        File.WriteAllText(Source,"""
        ; FBX 7.3.0 project file
        FBXHeaderExtension:  {
            FBXHeaderVersion: 1003
            FBXVersion: 7300
        }
        Objects:  {
            Geometry: 1000, "Geometry::plane", "Mesh" {
                Vertices: *12 {
                    a: 0,0,0,1,0,0,1,1,0,0,1,0
                }
                PolygonVertexIndex: *4 {
                    a: 0,1,2,-4
                }
                GeometryVersion: 124
                LayerElementNormal: 0 {
                    Version: 101
                    Name: ""
                    MappingInformationType: "ByPolygonVertex"
                    ReferenceInformationType: "Direct"
                    Normals: *12 {
                        a: 0,0,1,0,0,1,0,0,1,0,0,1
                    }
                }
                LayerElementUV: 0 {
                    Version: 101
                    Name: "UVMap"
                    MappingInformationType: "ByPolygonVertex"
                    ReferenceInformationType: "IndexToDirect"
                    UV: *8 {
                        a: @UV@
                    }
                    UVIndex: *4 {
                        a: 0,1,2,3
                    }
                }
                Layer: 0 {
                    Version: 100
                    LayerElement:  {
                        Type: "LayerElementNormal"
                        TypedIndex: 0
                    }
                    LayerElement:  {
                        Type: "LayerElementUV"
                        TypedIndex: 0
                    }
                }
            }
            Model: 2000, "Model::plane", "Mesh" {
                Version: 232
            }
        }
        Connections:  {
            C: "OO",2000,0
            C: "OO",1000,2000
        }
        """.Replace("@UV@",Uv),new UTF8Encoding(false));
        var Mesh=Assert.Single(FbxCompositeImporter.Import(Source,new ModelImportSettings()).Meshes);
        AssertFrame(Mesh.Positions,Mesh.Normals,Mesh.Tangents,Mesh.TextureCoordinates[0],Mesh.Indices);
    }
}
