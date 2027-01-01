using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring.Dcc;

public sealed record DccSavedAssetResult(string RelativePath,string FullPath,IReadOnlyList<string> SidecarRelativePaths);

/// <summary>
/// DCC ワークスペースで編集した 3D メッシュ・材質・ドット絵・音楽・シーケンスを
/// ゲームの <c>Assets/</c> 配下へ標準形式（GLB / PNG / WAV / JSON / WGSL）で保存するブリッジ。
/// </summary>
public static partial class DccAssetBridge{
    private static readonly JsonSerializerOptions JsonOptions=new(){
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        WriteIndented=true,
        Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string SanitizeFileStem(string Raw,string Fallback="dcc_asset"){
        if(string.IsNullOrWhiteSpace(Raw)){return Fallback;}
        var Invalid=Path.GetInvalidFileNameChars();
        var Sb=new StringBuilder(Raw.Length);
        foreach(var Ch in Raw.Trim()){
            if(Ch==' '||Ch=='/'||Ch=='\\'||Array.IndexOf(Invalid,Ch)>=0){
                Sb.Append('_');
            }else{
                Sb.Append(Ch);
            }
        }
        var Result=Sb.ToString().Trim('_','.');
        return Result.Length==0?Fallback:Result;
    }

    /// <summary>
    /// 外部依存なしの最小 glTF 2.0 バイナリ（.glb）書き出し。
    /// POSITION / NORMAL / TEXCOORD_0 / SCALAR uint32 indices を格納する。
    /// </summary>
    public static void WriteGlb(DccMeshData Mesh,string FilePath){
        ArgumentNullException.ThrowIfNull(Mesh);
        WriteGlb([(Mesh,null)],FilePath);
    }

    /// <summary>色の違う部分を、1 つの GLB にまとめて書く。</summary>
    public static void WriteGlbParts(IReadOnlyList<DccMeshPart> Parts,string FilePath){
        ArgumentNullException.ThrowIfNull(Parts);
        WriteGlb([..Parts.Select(static Part=>(Part.Mesh,(DccMeshPart?)Part))],FilePath);
    }

    private static void WriteGlb((DccMeshData Mesh,DccMeshPart? Look)[] Parts,string FilePath){
        if(Parts.Length==0||Parts.Any(static Part=>Part.Mesh.Positions.Length==0||Part.Mesh.Indices.Length==0)){
            throw new ArgumentException("Empty mesh cannot be exported to GLB.",nameof(Parts));
        }
        var Dir=Path.GetDirectoryName(FilePath);
        if(!string.IsNullOrEmpty(Dir)){Directory.CreateDirectory(Dir);}

        var Bin=new byte[Parts.Sum(static Part=>Part.Mesh.Positions.Length*32+Part.Mesh.Indices.Length*4)];
        var BinLength=Bin.Length;
        var Primitives=new JsonArray();
        var Views=new JsonArray();
        var Accessors=new JsonArray();
        var Materials=new JsonArray();
        var At=0;
        foreach(var (Mesh,Look) in Parts){
            var First=Accessors.Count;
            var Min=new Vector3(float.PositiveInfinity);
            var Max=new Vector3(float.NegativeInfinity);
            void Float(float Value){
                BinaryPrimitives.WriteSingleLittleEndian(Bin.AsSpan(At,4),Value);
                At+=4;
            }
            void View(int Start,int Target,int ComponentType,int Count,string Type){
                Views.Add((JsonNode)new JsonObject{["buffer"]=0,["byteOffset"]=Start,["byteLength"]=At-Start,["target"]=Target});
                Accessors.Add((JsonNode)new JsonObject{["bufferView"]=Views.Count-1,["componentType"]=ComponentType,["count"]=Count,["type"]=Type});
            }
            var Start=At;
            foreach(var P in Mesh.Positions){
                Float(P.X);Float(P.Y);Float(P.Z);
                Min=Vector3.Min(Min,P);
                Max=Vector3.Max(Max,P);
            }
            View(Start,34962,5126,Mesh.Positions.Length,"VEC3");
            Accessors[First]!["min"]=new JsonArray(Min.X,Min.Y,Min.Z);
            Accessors[First]!["max"]=new JsonArray(Max.X,Max.Y,Max.Z);
            Start=At;
            foreach(var N in Mesh.Normals){Float(N.X);Float(N.Y);Float(N.Z);}
            View(Start,34962,5126,Mesh.Normals.Length,"VEC3");
            Start=At;
            foreach(var U in Mesh.Uvs){Float(U.X);Float(U.Y);}
            View(Start,34962,5126,Mesh.Uvs.Length,"VEC2");
            Start=At;
            foreach(var Index in Mesh.Indices){
                BinaryPrimitives.WriteUInt32LittleEndian(Bin.AsSpan(At,4),(uint)Index);
                At+=4;
            }
            View(Start,34963,5125,Mesh.Indices.Length,"SCALAR");
            var Primitive=new JsonObject{
                ["attributes"]=new JsonObject{["POSITION"]=First,["NORMAL"]=First+1,["TEXCOORD_0"]=First+2},
                ["indices"]=First+3
            };
            if(Look!=null){
                Primitive["material"]=Materials.Count;
                Materials.Add((JsonNode)new JsonObject{
                    ["name"]=Look.Name,
                    ["pbrMetallicRoughness"]=new JsonObject{
                        ["baseColorFactor"]=new JsonArray(Look.LinearColor.X,Look.LinearColor.Y,Look.LinearColor.Z,1f),
                        ["metallicFactor"]=0f,
                        ["roughnessFactor"]=Look.Roughness
                    }
                });
            }
            Primitives.Add((JsonNode)Primitive);
        }
        var Gltf=new JsonObject{
            ["asset"]=new JsonObject{["version"]="2.0",["generator"]="AIGameEngine DCC"},
            ["scene"]=0,
            ["scenes"]=new JsonArray(new JsonObject{["nodes"]=new JsonArray(0)}),
            ["nodes"]=new JsonArray(new JsonObject{["mesh"]=0,["name"]="DccMesh"}),
            ["meshes"]=new JsonArray(new JsonObject{["name"]="DccMesh",["primitives"]=Primitives}),
            ["buffers"]=new JsonArray(new JsonObject{["byteLength"]=BinLength}),
            ["bufferViews"]=Views,
            ["accessors"]=Accessors
        };
        if(Materials.Count>0){Gltf["materials"]=Materials;}

        var JsonRaw=Encoding.UTF8.GetBytes(Gltf.ToJsonString());
        var JsonPad=(4-(JsonRaw.Length&3))&3;
        var JsonLength=JsonRaw.Length+JsonPad;

        var TotalLength=12+8+JsonLength+8+BinLength;
        using var Stream=File.Create(FilePath);
        using var Writer=new BinaryWriter(Stream);
        // GLB Header
        Writer.Write(0x46546C67u); // "glTF"
        Writer.Write(2u);          // version 2
        Writer.Write((uint)TotalLength);
        // JSON Chunk
        Writer.Write((uint)JsonLength);
        Writer.Write(0x4E4F534Au); // "JSON"
        Writer.Write(JsonRaw);
        for(var I=0;I<JsonPad;I++){Writer.Write((byte)0x20);} // space padding
        // BIN Chunk
        Writer.Write((uint)BinLength);
        Writer.Write(0x004E4942u); // "BIN\0"
        Writer.Write(Bin);
    }
}
