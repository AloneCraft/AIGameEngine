using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Nodes;
namespace AIGameEngine.TemplateCharacter;

internal sealed record Paint(string Name,Vector3 Color,float Metallic,float Roughness,Vector3 Glow);

internal static class GlbWriter{
    public static void Write(string Path,Skeleton Skeleton,IReadOnlyList<(Paint Paint,Mesh Mesh)> Groups){
        var Binary=new MemoryStream();
        var Writer=new BinaryWriter(Binary);
        var Views=new JsonArray();
        var Accessors=new JsonArray();
        var Primitives=new JsonArray();
        var Materials=new JsonArray();
        foreach(var (Paint,Mesh) in Groups){
            var Vertices=Mesh.Vertices;
            var Minimum=new Vector3(float.MaxValue);
            var Maximum=new Vector3(float.MinValue);
            foreach(var Vertex in Vertices){
                Minimum=Vector3.Min(Minimum,Vertex.Position);
                Maximum=Vector3.Max(Maximum,Vertex.Position);
            }
            var Position=Add(34962,5126,"VEC3",Vertices.Count,()=>Vertices.ForEach(V=>Put(V.Position)));
            Accessors[Position]!["min"]=Numbers(Minimum);
            Accessors[Position]!["max"]=Numbers(Maximum);
            Primitives.Add(new JsonObject{
                ["attributes"]=new JsonObject{
                    ["POSITION"]=Position,
                    ["NORMAL"]=Add(34962,5126,"VEC3",Vertices.Count,()=>Vertices.ForEach(V=>Put(V.Normal))),
                    ["TEXCOORD_0"]=Add(34962,5126,"VEC2",Vertices.Count,()=>Vertices.ForEach(V=>{
                        Writer.Write(V.Uv.X);
                        Writer.Write(V.Uv.Y);
                    })),
                    ["JOINTS_0"]=Add(34962,5121,"VEC4",Vertices.Count,()=>Vertices.ForEach(V=>{
                        Writer.Write((byte)V.Joint0);
                        Writer.Write((byte)V.Joint1);
                        Writer.Write((byte)V.Joint2);
                        Writer.Write((byte)V.Joint3);
                    })),
                    ["WEIGHTS_0"]=Add(34962,5126,"VEC4",Vertices.Count,()=>Vertices.ForEach(V=>{
                        Writer.Write(V.Weights.X);
                        Writer.Write(V.Weights.Y);
                        Writer.Write(V.Weights.Z);
                        Writer.Write(V.Weights.W);
                    })),
                },
                ["indices"]=Add(34963,5125,"SCALAR",Mesh.Indices.Count,()=>Mesh.Indices.ForEach(Writer.Write)),
                ["material"]=Materials.Count,
            });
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
            Materials.Add(Material);
        }
        var Inverse=Add(0,5126,"MAT4",Skeleton.Inverse.Length,()=>{
            foreach(var Matrix in Skeleton.Inverse){
                for(var Row=0;Row<4;Row++){
                    for(var Column=0;Column<4;Column++){
                        Writer.Write(Matrix[Row,Column]);
                    }
                }
            }
        });
        var Skin=new JsonObject{["name"]="Hinagata",["joints"]=Skeleton.Joints.DeepClone(),["inverseBindMatrices"]=Inverse};
        if(Skeleton.Root is {} Root){
            Skin["skeleton"]=Root;
        }
        var Document=new JsonObject{
            ["asset"]=new JsonObject{["version"]="2.0",["generator"]="AIGameEngine TemplateCharacter"},
            ["scene"]=0,
            ["scenes"]=new JsonArray(new JsonObject{["nodes"]=Skeleton.Scene.DeepClone()}),
            ["nodes"]=Skeleton.Nodes.DeepClone(),
            ["meshes"]=new JsonArray(new JsonObject{["name"]="Hinagata",["primitives"]=Primitives}),
            ["skins"]=new JsonArray(Skin),
            ["materials"]=Materials,
            ["accessors"]=Accessors,
            ["bufferViews"]=Views,
            ["buffers"]=new JsonArray(new JsonObject{["byteLength"]=(int)Binary.Length}),
        };
        var Text=System.Text.Encoding.UTF8.GetBytes(Document.ToJsonString());
        var Padded=(Text.Length+3)/4*4;
        var Output=new byte[28+Padded+Binary.Length];
        Head(0,0x46546C67,2,Output.Length);
        BinaryPrimitives.WriteInt32LittleEndian(Output.AsSpan(12),Padded);
        BinaryPrimitives.WriteInt32LittleEndian(Output.AsSpan(16),0x4E4F534A);
        Output.AsSpan(20,Padded).Fill((byte)' ');
        Text.CopyTo(Output,20);
        BinaryPrimitives.WriteInt32LittleEndian(Output.AsSpan(20+Padded),(int)Binary.Length);
        BinaryPrimitives.WriteInt32LittleEndian(Output.AsSpan(24+Padded),0x004E4942);
        Binary.ToArray().CopyTo(Output,28+Padded);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        File.WriteAllBytes(Path,Output);

        void Head(int Offset,int A,int B,int C){
            BinaryPrimitives.WriteInt32LittleEndian(Output.AsSpan(Offset),A);
            BinaryPrimitives.WriteInt32LittleEndian(Output.AsSpan(Offset+4),B);
            BinaryPrimitives.WriteInt32LittleEndian(Output.AsSpan(Offset+8),C);
        }
        void Put(Vector3 Value){
            Writer.Write(Value.X);
            Writer.Write(Value.Y);
            Writer.Write(Value.Z);
        }
        int Add(int Target,int Type,string Kind,int Count,Action Fill){
            var Start=(int)Binary.Length;
            Fill();
            Writer.Flush();
            var View=new JsonObject{["buffer"]=0,["byteOffset"]=Start,["byteLength"]=(int)Binary.Length-Start};
            if(Target!=0){
                View["target"]=Target;
            }
            Accessors.Add(new JsonObject{["bufferView"]=Views.Count,["componentType"]=Type,["count"]=Count,["type"]=Kind});
            Views.Add(View);
            return Accessors.Count-1;
        }
    }

    private static JsonArray Numbers(Vector3 Value)=>new(Value.X,Value.Y,Value.Z);
}
