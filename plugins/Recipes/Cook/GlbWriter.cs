using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using CSharpGameEngine.Rendering;

namespace CSharpGameEngine.Recipes.Cook;

/// <summary>形 1 つを <c>.glb</c> に書く。同じ形からは、同じバイト列になる。</summary>
internal static class GlbWriter {
    private const int VertexBuffer=34962,IndexBuffer=34963,FloatType=5126,UintType=5125;
    internal static void Write(Stream Output,StageMeshCreateInfo Mesh,string Name){
        // glTF は右手系なので、奥行きを逆にして、三角形の回り方と、貼り絵の縦の向きの符号も直す。
        static Vector3 Mirror(Vector3 Value)=>new(Value.X,Value.Y,-Value.Z);
        Vector3[]Positions=[..Mesh.Positions.Select(Mirror)];
        Vector3[]Normals=[..Mesh.Normals.Select(Mirror)];
        Vector4[]Tangents=[..Mesh.Tangents.Select(static Value=>new Vector4(Mirror(new(Value.X,Value.Y,Value.Z)),-Value.W))];
        uint[]Indices=[..Mesh.Indices];
        for(var Index=0;Index+2<Indices.Length;Index+=3){ (Indices[Index+1],Indices[Index+2])=(Indices[Index+2],Indices[Index+1]); }
        var Low=Positions.Aggregate(Vector3.Min);
        var High=Positions.Aggregate(Vector3.Max);

        using var Data=new MemoryStream();
        List<object>Views=[];
        List<object>Accessors=[];
        int Add<T>(T[]Values,string Kind,int Component,int Target,float[]?Least=null,float[]?Most=null) where T:unmanaged {
            var Bytes=MemoryMarshal.AsBytes<T>(Values);
            Views.Add(new{ buffer=0,byteOffset=Data.Length,byteLength=Bytes.Length,target=Target });
            Data.Write(Bytes);
            if(Least is null){
                Accessors.Add(new{ bufferView=Views.Count-1,componentType=Component,count=Values.Length,type=Kind });
            }else{
                Accessors.Add(new{ bufferView=Views.Count-1,componentType=Component,count=Values.Length,type=Kind,min=Least,max=Most });
            }
            return Accessors.Count-1;
        }
        var Attributes=new Dictionary<string,int>{
            ["POSITION"]=Add(Positions,"VEC3",FloatType,VertexBuffer,[Low.X,Low.Y,Low.Z],[High.X,High.Y,High.Z]),
            ["NORMAL"]=Add(Normals,"VEC3",FloatType,VertexBuffer),
            ["TANGENT"]=Add(Tangents,"VEC4",FloatType,VertexBuffer),
            ["TEXCOORD_0"]=Add(Mesh.Uvs.ToArray(),"VEC2",FloatType,VertexBuffer)
        };
        var Corners=Add(Indices,"SCALAR",UintType,IndexBuffer);
        var Json=JsonSerializer.SerializeToUtf8Bytes(new{
            asset=new{ version="2.0",generator="AIGameEngine Recipes" },
            scene=0,scenes=new[]{ new{ nodes=new[]{ 0 } } },nodes=new[]{ new{ mesh=0,name=Name } },
            materials=new[]{ new{ name=Name,pbrMetallicRoughness=new{ baseColorFactor=new[]{ 0.6f,0.6f,0.6f,1f },metallicFactor=0f,roughnessFactor=0.8f } } },
            meshes=new[]{ new{ name=Name,primitives=new[]{ new{ attributes=Attributes,indices=Corners,material=0 } } } },
            accessors=Accessors,bufferViews=Views,buffers=new[]{ new{ byteLength=Data.Length } }
        });
        var Padding=(4-Json.Length%4)%4;
        using var Writer=new BinaryWriter(Output,System.Text.Encoding.UTF8,leaveOpen:true);
        Writer.Write("glTF"u8);
        Writer.Write(2u);
        Writer.Write((uint)(12+8+Json.Length+Padding+8+Data.Length));
        Writer.Write((uint)(Json.Length+Padding));
        Writer.Write("JSON"u8);
        Writer.Write(Json);
        for(var Index=0;Index<Padding;Index++){ Writer.Write((byte)' '); }
        Writer.Write((uint)Data.Length);
        Writer.Write("BIN\0"u8);
        Writer.Write(Data.GetBuffer().AsSpan(0,(int)Data.Length));
    }
}
