using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
namespace AIGameEngine.TemplateCharacter;

/// <summary>動きの素材と同じ骨。形は読まず、骨の名前・親子・位置だけを GLB から取る。</summary>
internal sealed class Skeleton{
    private static readonly string[] KeptProperties=["name","translation","rotation","scale","matrix","children"];
    private readonly JsonArray nodes;
    private readonly Dictionary<string,int> jointByName=[];

    private Skeleton(JsonNode Document,ReadOnlySpan<byte> Binary){
        var Skin=Document["skins"]![0]!;
        this.nodes=Document["nodes"]!.AsArray();
        this.Scene=Document["scenes"]![0]!["nodes"]!.AsArray();
        this.Joints=Skin["joints"]!.AsArray();
        this.Root=(int?)Skin["skeleton"];
        this.Inverse=new Matrix4x4[this.Joints.Count];
        var Accessor=Document["accessors"]![(int)Skin["inverseBindMatrices"]!]!;
        var View=Document["bufferViews"]![(int)Accessor["bufferView"]!]!;
        var Offset=((int?)View["byteOffset"]??0)+((int?)Accessor["byteOffset"]??0);
        // glTF の列優先の並びは、System.Numerics の行優先の並びとメモリの上で同じになる。
        MemoryMarshal.Cast<byte,Matrix4x4>(Binary[Offset..])[..this.Inverse.Length].CopyTo(this.Inverse);
        for(var Index=0;Index<this.Joints.Count;Index++){
            this.jointByName[(string)this.nodes[(int)this.Joints[Index]!]!["name"]!]=Index;
        }
    }

    public JsonArray Scene{get;}
    public JsonArray Joints{get;}
    public int? Root{get;}
    public Matrix4x4[] Inverse{get;}

    public static Skeleton Read(string Path){
        var Bytes=File.ReadAllBytes(Path);
        var Length=BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(12));
        return new(JsonNode.Parse(Bytes.AsSpan(20,Length))!,Bytes.AsSpan(28+Length));
    }

    public int Index(string Name)=>this.jointByName[Name];

    public Vector3 At(string Name){
        Matrix4x4.Invert(this.Inverse[this.Index(Name)],out var Bind);
        return Bind.Translation;
    }

    /// <summary>元の形を、指定した名前の形に着せ替えた骨の並び。</summary>
    public JsonArray NodesWearing(string MeshName){
        var Result=new JsonArray();
        foreach(var Source in this.nodes){
            var Node=new JsonObject();
            foreach(var Name in KeptProperties){
                if(Source![Name] is {} Value){
                    Node[Name]=Value.DeepClone();
                }
            }
            if(Source!["mesh"]!=null){
                Node["name"]=MeshName;
                Node["mesh"]=0;
                Node["skin"]=0;
            }
            Result.Add(Node);
        }
        return Result;
    }
}
