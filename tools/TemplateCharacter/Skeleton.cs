using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Nodes;
namespace AIGameEngine.TemplateCharacter;

/// <summary>動きの素材と同じ骨。形は読まず、骨の名前・親子・位置だけを GLB から取る。</summary>
internal sealed class Skeleton{
    private readonly Dictionary<string,int> jointByName=[];

    private Skeleton(JsonArray Nodes,JsonArray Scene,JsonArray Joints,int? Root,Matrix4x4[] Inverse){
        this.Nodes=Nodes;
        this.Scene=Scene;
        this.Joints=Joints;
        this.Root=Root;
        this.Inverse=Inverse;
        for(var Index=0;Index<Joints.Count;Index++){
            this.jointByName[(string)Nodes[(int)Joints[Index]!]!["name"]!]=Index;
        }
    }

    public JsonArray Nodes{get;}
    public JsonArray Scene{get;}
    public JsonArray Joints{get;}
    public int? Root{get;}
    public Matrix4x4[] Inverse{get;}

    public int Index(string Name)=>this.jointByName[Name];

    public Vector3 At(string Name){
        Matrix4x4.Invert(this.Inverse[this.Index(Name)],out var Bind);
        return Bind.Translation;
    }

    public static Skeleton Read(string Path){
        var Bytes=File.ReadAllBytes(Path);
        var Length=BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(12));
        var Document=JsonNode.Parse(Bytes.AsSpan(20,Length))!;
        var Binary=Bytes.AsSpan(28+Length);
        var Skin=Document["skins"]![0]!;
        var Joints=Skin["joints"]!.AsArray();
        var Accessor=Document["accessors"]![(int)Skin["inverseBindMatrices"]!]!;
        var View=Document["bufferViews"]![(int)Accessor["bufferView"]!]!;
        var Offset=((int?)View["byteOffset"]??0)+((int?)Accessor["byteOffset"]??0);
        var Inverse=new Matrix4x4[Joints.Count];
        for(var Index=0;Index<Inverse.Length;Index++){
            // glTF の列優先の並びは、System.Numerics の行優先の並びとメモリの上で同じになる。
            Inverse[Index]=System.Runtime.InteropServices.MemoryMarshal.Read<Matrix4x4>(Binary[(Offset+Index*64)..]);
        }
        var Nodes=new JsonArray();
        foreach(var Source in Document["nodes"]!.AsArray()){
            var Node=new JsonObject();
            foreach(var Name in new[]{"name","translation","rotation","scale","matrix","children"}){
                if(Source![Name] is {} Value){
                    Node[Name]=Value.DeepClone();
                }
            }
            if(Source!["mesh"]!=null){
                Node["name"]="Hinagata";
                Node["mesh"]=0;
                Node["skin"]=0;
            }
            Nodes.Add(Node);
        }
        return new(Nodes,Document["scenes"]![0]!["nodes"]!.DeepClone().AsArray(),Joints.DeepClone().AsArray(),(int?)Skin["skeleton"],Inverse);
    }
}
