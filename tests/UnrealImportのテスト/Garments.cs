using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.UnrealImport;
using Xunit;
namespace UnrealImportTests;
public sealed class Garments {
    /// <summary>UE の軸（cm）で、100 cm 四方の布。計算する形と見せる形は同じ 4 点。</summary>
    private static string Cloth(string Settings="",string Maps="",string Shapes="")=>$$$"""
        [{"Name":"見本","Bones":["root","arm"],"ReferenceBone":"root","Positions":[0,0,0,100,0,0,0,100,0,100,100,0],"Normals":[0,0,1,0,0,1,0,0,1,0,0,1],"Triangles":[0,1,2,1,3,2],
        "Joints":[[0],[0,1],[1],[1,0]],"Weights":[[1],[0.25,0.75],[1],[0.5,0.5]],"Fixed":[1,0,0,0],"Maps":{ {{{Maps}}} },"Settings":{"ChaosClothConfig":{ {{{Settings}}} }},"Shapes":[{{{Shapes}}}],"Convex":0,
        "Sections":[{"Material":1,"Positions":[0,0,0,100,0,0,0,100,0,100,100,0],"Normals":[0,0,1,0,0,1,0,0,1,0,0,1],"Tangents":[1,0,0,1,1,0,0,1,1,0,0,-1,1,0,0,1],"Uvs":[0,0,1,0,0,1,1,1],"Indices":[0,1,2,1,3,2]}]}]
        """;
    private static CSharpGameEngine.Rendering.ClothGarment Made_(string Text){
        using var Document=JsonDocument.Parse(Text);
        return AIGameEngine.UnrealImport.Garments.Convert(Document.RootElement[0],Document.RootElement[0].GetProperty("Sections")[0]);
    }
    [Fact,Trait("Category","Unit")]public void Convert(){
        {
            //場所・骨・重さが、エンジンの軸と単位になる
            var Made=Made_(Cloth("\"massMode\":\"Density\",\"density\":0.6"));
            Assert.Null(Made.Problem());
            Assert.Equal(["root","arm"],Made.Joints);
            Assert.Equal(new Vector3(1f,0f,-1f),Made.Points[3].Position);
            Assert.Equal(Vector3.UnitY,Made.Points[3].Normal);
            Assert.Equal((1,0),(Made.Points[1].Joints.A,Made.Points[1].Joints.B));
            Assert.Equal(new Vector4(0.75f,0.25f,0f,0f),Made.Points[1].Weights);
            //0.6 kg の 6 分の 1 が、三角形 1 枚ぶん。留めた点は 0
            Assert.Equal([0f,0.2f,0.2f,0.1f],Made.Points.Select(static Point=>MathF.Round(Point.Mass,4)));
        }
        {
            //見せる頂点は元の場所と向きに戻り、面は表を向く
            var Made=Made_(Cloth());
            var Cloth_=new CSharpGameEngine.Rendering.ClothGarment{ Joints=Made.Joints,Points=Made.Points,Triangles=Made.Triangles,Vertices=Made.Vertices,Indices=Made.Indices };
            for(var Index=0;Index<4;Index++){
                var Vertex=Cloth_.Vertices[Index];
                Vector3 At(Vector3 Place){
                    var Corner=Vertex.Triangle*3;
                    var (A,B,C)=(Cloth_.Points[Cloth_.Triangles[Corner]].Position,Cloth_.Points[Cloth_.Triangles[Corner+1]].Position,Cloth_.Points[Cloth_.Triangles[Corner+2]].Position);
                    return CSharpGameEngine.Rendering.ClothGarment.At(Place,A,B,C,Vector3.UnitY,Vector3.UnitY,Vector3.UnitY);
                }
                Assert.True(Vector3.Distance(Made.Points[Index].Position,At(Vertex.Place))<1e-5f);
                Assert.True(Vector3.Distance(Vector3.UnitY*0.01f,At(Vertex.NormalTip)-At(Vertex.Place))<1e-5f);
                Assert.True(Vector3.Distance(Vector3.UnitX*0.01f,At(Vertex.TangentTip)-At(Vertex.Place))<1e-5f);
            }
            Assert.Equal([-1f,-1f,1f,-1f],Made.Vertices.Select(static Vertex=>Vertex.Side));
            for(var Corner=0;Corner<6;Corner+=3){
                var (A,B,C)=(Made.Points[Made.Indices[Corner]].Position,Made.Points[Made.Indices[Corner+1]].Position,Made.Points[Made.Indices[Corner+2]].Position);
                Assert.True(Vector3.Cross(B-A,C-A).Y>0f);
            }
        }
        {
            //塗った値があれば、留める点はその値で決まる。押し返す球の古い決まりも読む
            var Made=Made_(Cloth("\"bUseLegacyBackstop\":true","\"1\":[50,0.05,20,100],\"2\":[12,12,12,12],\"3\":[10,10,10,10]"));
            Assert.Equal([false,true,false,false],Made.Points.Select(static Point=>Point.Mass==0f));
            Assert.Equal(0.5f,Made.Points[0].Reach,5);
            Assert.Equal(0.02f,Made.Points[0].BackDistance,5);
            Assert.Equal(0.1f,Made.Points[0].BackRadius,5);
        }
        {
            //設定の値
            var Made=Made_(Cloth("\"edgeStiffnessWeighted\":{\"low\":0.5,\"high\":1},\"bUseSelfCollisions\":true,\"selfCollisionThickness\":3,\"bUseGravityOverride\":true,\"gravity\":{\"x\":0,\"y\":0,\"z\":-490.3325},\"linearVelocityScale\":{\"x\":0.5,\"y\":0.5,\"z\":0.5}"));
            Assert.Equal(0.5f,Made.Settings.Edge);
            Assert.Equal(0.03f,Made.Settings.SelfThickness,5);
            Assert.Equal(0.5f,Made.Settings.PullScale,5);
            Assert.Equal(0.5f,Made.Settings.LinearLag,5);
        }
        {
            //丸い棒は上下（UE の Z）に伸び、箱は大きさの軸が入れ替わる。布に使わない骨も足す
            var Made=Made_(Cloth(Shapes:"{\"Bone\":\"leg\",\"Kind\":\"Rod\",\"Place\":[0,100,0],\"Turn\":[0,0,0,1],\"Top\":10,\"Bottom\":5,\"Length\":40},{\"Bone\":\"arm\",\"Kind\":\"Box\",\"Place\":[0,0,0],\"Turn\":[0,0,0,1],\"Half\":[1,2,3]}"));
            Assert.Equal("leg",Made.Joints[Made.Colliders[0].Joint]);
            Assert.True(Vector3.Distance(new(0f,0.2f,-1f),Made.Colliders[0].Start)<1e-5f);
            Assert.Equal(0.1f,Made.Colliders[0].StartRadius,5);
            Assert.Equal(0.05f,Made.Colliders[0].EndRadius,5);
            Assert.True(Vector3.Distance(new(0.01f,0.03f,0.02f),Made.Colliders[1].Half)<1e-5f);
        }
    }
    [Fact,Trait("Category","Unit")]public void Strip(){
        static byte[] Model(params (float X,float Z)[] More){
            // glTF の軸（m）。はじめの 4 点が布。
            Vector3[] Places=[new(0f,0f,0f),new(1f,0f,0f),new(0f,0f,1f),new(1f,0f,1f),.. More.Select(static Point=>new Vector3(Point.X,5f,Point.Z))];
            ushort[] Indices=[0,2,1,1,2,3];
            if(More.Length>0){ Indices=[0,2,1,4,5,6,1,2,3]; }
            return Glb.Write("体",Places,[.. Places.Select(static _=>Vector3.UnitY)],[.. Places.Select(static _=>new Vector4(1f,0f,0f,1f))],new Vector2[Places.Length],new byte[Places.Length*4],Indices);
        }
        static (int Count,Vector3[] Corners) Read(byte[] Bytes){
            var Length=BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(12));
            var Root=JsonNode.Parse(Bytes.AsSpan(20,Length))!;
            var Primitive=Root["meshes"]![0]!["primitives"]![0]!;
            int Start(JsonNode Accessor)=>28+Length+((int?)Root["bufferViews"]![(int)Accessor["bufferView"]!]!["byteOffset"]??0)+((int?)Accessor["byteOffset"]??0);
            var (Index,Place)=(Root["accessors"]![(int)Primitive["indices"]!]!,Root["accessors"]![(int)Primitive["attributes"]!["POSITION"]!]!);
            var Result=new Vector3[(int)Index["count"]!];
            for(var Corner=0;Corner<Result.Length;Corner++){
                var At=Start(Place)+BinaryPrimitives.ReadUInt16LittleEndian(Bytes.AsSpan(Start(Index)+Corner*2))*12;
                Result[Corner]=new(BinaryPrimitives.ReadSingleLittleEndian(Bytes.AsSpan(At)),BinaryPrimitives.ReadSingleLittleEndian(Bytes.AsSpan(At+4)),BinaryPrimitives.ReadSingleLittleEndian(Bytes.AsSpan(At+8)));
            }
            Assert.Equal(Bytes.Length,BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(8)));
            return (Result.Length,Result);
        }
        var Text=Encoding.UTF8.GetBytes(Cloth());
        {
            //布の三角形だけが無くなり、ほかは残る
            var (Count,Corners)=Read(AIGameEngine.UnrealImport.Garments.Strip(Model((0f,0f),(1f,0f),(0f,1f)),Text));
            Assert.Equal(3,Count);
            Assert.All(Corners,static Corner=>Assert.Equal(5f,Corner.Y));
        }
        {
            //全部が布なら、見えないほど小さな三角形が 1 枚残る
            var (Count,Corners)=Read(AIGameEngine.UnrealImport.Garments.Strip(Model(),Text));
            Assert.Equal(3,Count);
            Assert.All(Corners,Corner=>Assert.True(Vector3.Distance(Corner,Corners[0])<0.001f));
            Assert.NotEqual(Corners[0],Corners[1]);
        }
        {
            //布の三角形が形に無いときは、黙って進まない
            var Other=Glb.Write("別",[new(9f,0f,0f),new(8f,0f,0f),new(9f,0f,1f)],[Vector3.UnitY,Vector3.UnitY,Vector3.UnitY],[Vector4.One,Vector4.One,Vector4.One],new Vector2[3],new byte[12],(ushort[])[0,1,2]);
            Assert.Throws<InvalidDataException>(()=>AIGameEngine.UnrealImport.Garments.Strip(Other,Text));
        }
    }
}
