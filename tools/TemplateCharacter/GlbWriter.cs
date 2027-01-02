using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
namespace AIGameEngine.TemplateCharacter;

internal sealed record Paint(string Name,Vector3 Color,float Metallic,float Roughness,Vector3 Glow);

/// <summary>骨の付いた網を、glTF 2.0 の1ファイルの形（GLB）で書き出す。</summary>
internal sealed class GlbWriter{
    private const uint FileMagic=0x46546C67;
    private const uint JsonChunk=0x4E4F534A;
    private const uint BinaryChunk=0x004E4942;
    /// <summary>ファイルの見出し12バイトと、2つの塊の見出し8バイトずつ。</summary>
    private const int HeaderBytes=28;
    private const int UnsignedByte=5121;
    private const int UnsignedInt=5125;
    private const int Float=5126;
    private const int VertexBuffer=34962;
    private const int IndexBuffer=34963;
    private readonly MemoryStream binary=new();
    private readonly BinaryWriter writer;
    private readonly JsonArray views=[];
    private readonly JsonArray accessors=[];

    private GlbWriter(){
        this.writer=new(this.binary);
    }

    public static void Write(string Path,string Name,Skeleton Skeleton,IReadOnlyList<(Paint Paint,Mesh Mesh)> Groups){
        var Glb=new GlbWriter();
        var Document=Glb.Describe(Name,Skeleton,Groups);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!);
        Glb.Save(Path,Document);
    }

    private JsonObject Describe(string Name,Skeleton Skeleton,IReadOnlyList<(Paint Paint,Mesh Mesh)> Groups){
        var Primitives=new JsonArray();
        var Materials=new JsonArray();
        foreach(var (Paint,Mesh) in Groups){
            Primitives.Add(this.Primitive(Mesh,Materials.Count));
            Materials.Add(Material(Paint));
        }
        var Skin=new JsonObject{["name"]=Name,["joints"]=Skeleton.Joints.DeepClone(),["inverseBindMatrices"]=this.Add(null,Float,"MAT4",Skeleton.Inverse,this.Put)};
        if(Skeleton.Root is {} Root){
            Skin["skeleton"]=Root;
        }
        return new(){
            ["asset"]=new JsonObject{["version"]="2.0",["generator"]="AIGameEngine TemplateCharacter"},
            ["scene"]=0,
            ["scenes"]=new JsonArray(new JsonObject{["nodes"]=Skeleton.Scene.DeepClone()}),
            ["nodes"]=Skeleton.NodesWearing(Name),
            ["meshes"]=new JsonArray(new JsonObject{["name"]=Name,["primitives"]=Primitives}),
            ["skins"]=new JsonArray(Skin),
            ["materials"]=Materials,
            ["accessors"]=this.accessors,
            ["bufferViews"]=this.views,
            ["buffers"]=new JsonArray(new JsonObject{["byteLength"]=(int)this.binary.Length}),
        };
    }

    private JsonObject Primitive(Mesh Mesh,int Material){
        var Vertices=Mesh.Vertices;
        var Position=this.Add(VertexBuffer,Float,"VEC3",Vertices,Vertex=>this.Put(Vertex.Position));
        var Bounds=this.accessors[Position]!;
        Bounds["min"]=Numbers(Vertices.Aggregate(new Vector3(float.MaxValue),(Low,Vertex)=>Vector3.Min(Low,Vertex.Position)));
        Bounds["max"]=Numbers(Vertices.Aggregate(new Vector3(float.MinValue),(High,Vertex)=>Vector3.Max(High,Vertex.Position)));
        return new(){
            ["attributes"]=new JsonObject{
                ["POSITION"]=Position,
                ["NORMAL"]=this.Add(VertexBuffer,Float,"VEC3",Vertices,Vertex=>this.Put(Vertex.Normal)),
                ["TEXCOORD_0"]=this.Add(VertexBuffer,Float,"VEC2",Vertices,Vertex=>{
                    this.writer.Write(Vertex.Uv.X);
                    this.writer.Write(Vertex.Uv.Y);
                }),
                ["JOINTS_0"]=this.Add(VertexBuffer,UnsignedByte,"VEC4",Vertices,Vertex=>{
                    this.writer.Write((byte)Vertex.Joint0);
                    this.writer.Write((byte)Vertex.Joint1);
                    this.writer.Write((byte)Vertex.Joint2);
                    this.writer.Write((byte)Vertex.Joint3);
                }),
                ["WEIGHTS_0"]=this.Add(VertexBuffer,Float,"VEC4",Vertices,Vertex=>{
                    for(var Slot=0;Slot<4;Slot++){
                        this.writer.Write(Vertex.Weights[Slot]);
                    }
                }),
            },
            ["indices"]=this.Add(IndexBuffer,UnsignedInt,"SCALAR",Mesh.Indices,this.writer.Write),
            ["material"]=Material,
        };
    }

    private static JsonObject Material(Paint Paint){
        var Material=new JsonObject{
            ["name"]=Paint.Name,
            ["pbrMetallicRoughness"]=new JsonObject{
                ["baseColorFactor"]=new JsonArray(Paint.Color.X,Paint.Color.Y,Paint.Color.Z,1f),
                ["metallicFactor"]=Paint.Metallic,
                ["roughnessFactor"]=Paint.Roughness,
            },
        };
        if(Paint.Glow!=Vector3.Zero){
            Material["emissiveFactor"]=Numbers(Paint.Glow);
        }
        return Material;
    }

    /// <summary>値の並びを書き足し、それを指す accessor の番号を返す。</summary>
    private int Add<T>(int? Target,int Type,string Kind,IReadOnlyCollection<T> Items,Action<T> Put){
        var Start=(int)this.binary.Length;
        foreach(var Item in Items){
            Put(Item);
        }
        this.writer.Flush();
        var View=new JsonObject{["buffer"]=0,["byteOffset"]=Start,["byteLength"]=(int)this.binary.Length-Start};
        if(Target!=null){
            View["target"]=Target;
        }
        this.accessors.Add(new JsonObject{["bufferView"]=this.views.Count,["componentType"]=Type,["count"]=Items.Count,["type"]=Kind});
        this.views.Add(View);
        return this.accessors.Count-1;
    }

    private void Put(Vector3 Value){
        this.writer.Write(Value.X);
        this.writer.Write(Value.Y);
        this.writer.Write(Value.Z);
    }

    private void Put(Matrix4x4 Value){
        for(var Row=0;Row<4;Row++){
            for(var Column=0;Column<4;Column++){
                this.writer.Write(Value[Row,Column]);
            }
        }
    }

    private void Save(string Path,JsonObject Document){
        var Text=Encoding.UTF8.GetBytes(Document.ToJsonString());
        // 塊の長さは4の倍数と決まっている。JSON は空白で埋める。
        var Padding=Enumerable.Repeat((byte)' ',-Text.Length&3).ToArray();
        using var Output=new BinaryWriter(File.Create(Path));
        Output.Write(FileMagic);
        Output.Write(2);
        Output.Write(HeaderBytes+Text.Length+Padding.Length+(int)this.binary.Length);
        Output.Write(Text.Length+Padding.Length);
        Output.Write(JsonChunk);
        Output.Write(Text);
        Output.Write(Padding);
        Output.Write((int)this.binary.Length);
        Output.Write(BinaryChunk);
        Output.Write(this.binary.ToArray());
    }

    private static JsonArray Numbers(Vector3 Value)=>new(Value.X,Value.Y,Value.Z);
}
