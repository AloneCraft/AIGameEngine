using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AIGameEngine.Entities;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 読み込んだ形の、部分ごとの材質。材質は、<see cref="SurfaceMaterial"/> と同じ項目を書いた JSON の素材（<c>名前.material.json</c>）で、
/// 同じ素材を使う物は 1 つの材質を共有する。素材ファイルに書かない項目は、部品の既定値になる。
/// 同じ Entity に <see cref="SurfaceMaterial"/> があれば、そちらを全部の部分に使う。
/// 素材に <c>"Parent":"別の素材のパス"</c> を書くと、その素材の値を受け継ぎ、書いた値だけを変える。親は何段でもたどる。
/// <see cref="SurfaceMaterial.ProgramValues"/> は、親の値の後ろに足すので、同じ名前は子が勝つ。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,3)]
public struct MeshMaterials{
    /// <summary>
    /// 素材のパスを、形の部分（glTF の primitives）の順に <c>|</c> で区切って並べる。空にした部分と、並びより後ろの部分は、形が持つ材質のまま。
    /// 値はいつ変えてもよい。
    /// <c>素材のパス?名前=1,0,0;名前=2</c> と書くと、この物のこの部分だけが、材質の計算へ渡す値（<see cref="SurfaceMaterial.ProgramValues"/>）を変えた材質になる。
    /// </summary>
    public string?Paths;
    internal const char Separator='|';
    internal const char Override='?';
    /// <summary>1 つの部分の書き方に、材質の計算へ渡す値を足す。後に書いた値が優先される。</summary>
    internal static string With(string Slot,string Values)=>Slot+(Slot.Contains(Override)?';':Override)+Values;
    /// <summary>素材を、親（<c>"Parent"</c>）の値まで含めて読む。</summary>
    internal static JsonObject Flatten(string Path,Func<string,byte[]?>ReadBytes){
        List<JsonObject>Chain=[];
        HashSet<string>Seen=new(StringComparer.Ordinal);
        var Current=Path;
        while(Current is not null){
            if(!Seen.Add(Current)){throw new InvalidDataException($"The material '{Path}' has a loop of parents at '{Current}'.");}
            var Bytes=ReadBytes(Current)??throw new InvalidDataException($"The material '{Current}' was not found.");
            if(JsonNode.Parse(Bytes,null,new(){CommentHandling=JsonCommentHandling.Skip,AllowTrailingCommas=true}) is not JsonObject Node){
                throw new InvalidDataException($"The material '{Current}' is not a JSON object.");
            }
            Chain.Add(Node);
            string?Next=null;
            if(Node.TryGetPropertyValue("Parent",out var Parent)){
                if(Parent is not JsonValue Value||!Value.TryGetValue(out Next)||string.IsNullOrEmpty(Next)){
                    throw new InvalidDataException($"'Parent' of the material '{Current}' must be a path of a material.");
                }
                Node.Remove("Parent");
            }
            Current=Next;
        }
        var Result=Chain[^1];
        for(var Index=Chain.Count-2;Index>=0;Index--){
            foreach(var (Name,Value) in Chain[Index]){
                var Copy=Value?.DeepClone();
                if(Name==nameof(SurfaceMaterial.ProgramValues)&&Result[Name] is JsonValue Old&&Old.TryGetValue(out string?Before)&&Value is JsonValue New&&New.TryGetValue(out string?After)){
                    Copy=Before+";"+After;
                }
                Result[Name]=Copy;
            }
        }
        return Result;
    }
    /// <summary>素材を、親の値まで含めて部品の値にする。</summary>
    internal static SurfaceMaterial Read(string Path,Func<string,byte[]?>ReadBytes)=>Flatten(Path,ReadBytes).Deserialize(SurfaceMaterialJson.Default.SurfaceMaterial);
    internal static SurfaceMaterial Read(ReadOnlySpan<byte>Json)=>JsonSerializer.Deserialize(Json,SurfaceMaterialJson.Default.SurfaceMaterial);
}
[JsonSourceGenerationOptions(IncludeFields=true,UseStringEnumConverter=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
    ReadCommentHandling=JsonCommentHandling.Skip,AllowTrailingCommas=true)]
[JsonSerializable(typeof(SurfaceMaterial))]
[JsonSerializable(typeof(string[]))]
internal sealed partial class SurfaceMaterialJson:JsonSerializerContext;
/// <summary>描画物は Entity が出てくるたびに作り直されるので、部分ごとの材質の番号は毎フレーム確かめる。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(TransformSync))]
[RunsBefore(typeof(Present))]
public struct MeshMaterialsSync:ISystem{
    public void Update(Entity Entity,in MeshMaterials Materials,SurfaceTextures Textures,EngineHost Host,ref State State){
        if(string.IsNullOrEmpty(Materials.Paths)||Host.Roster is not{}Roster||Host.Renderer is not{}Renderer||!Host.HasRenderObjects(Entity)
            ||State.World.TryGetComponent(Entity,out SurfaceMaterial _)){return;}
        Roster.ApplySurfaces(Entity,Materials.Paths,Textures,Renderer,Host);
    }
}
