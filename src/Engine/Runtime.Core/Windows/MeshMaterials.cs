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
/// <name ja="部分ごとの材質" en="Mesh materials" es="Materiales de malla" zh="网格体材质" ko="메시 머티리얼"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,3)]
public struct MeshMaterials{
    /// <summary>
    /// 素材のパスを、形の部分（glTF の primitives）の順に <c>|</c> で区切って並べる。空にした部分と、並びより後ろの部分は、形が持つ材質のまま。
    /// 値はいつ変えてもよい。
    /// <c>素材のパス?名前=1,0,0;名前=2</c> と書くと、この物のこの部分だけが、材質の計算へ渡す値（<see cref="SurfaceMaterial.ProgramValues"/>）を変えた材質になる。
    /// </summary>
    /// <summary xml:lang="en">Material paths listed in the order of the mesh parts (glTF primitives), separated by <c>|</c>. Empty entries and parts beyond the list keep the material the mesh has. The value can be changed at any time. Writing <c>material path?name=1,0,0;name=2</c> makes only this part of this object a material with different values passed to its computation (<see cref="SurfaceMaterial.ProgramValues"/>).</summary>
    /// <summary xml:lang="es">Rutas de materiales en el orden de las partes de la forma (primitives de glTF), separadas por <c>|</c>. Las partes vacías y las que sobran conservan el material de la forma. El valor se puede cambiar en cualquier momento. Con <c>ruta del material?nombre=1,0,0;nombre=2</c>, solo esta parte de este objeto usa un material con otros valores pasados a su cálculo (<see cref="SurfaceMaterial.ProgramValues"/>).</summary>
    /// <summary xml:lang="zh">按形状各部分（glTF 的 primitives）顺序用 <c>|</c> 分隔排列素材路径。留空的部分和超出列表的部分保持形状自带的材质。该值可随时更改。写成 <c>素材路径?名称=1,0,0;名称=2</c> 时，仅此物体的此部分会成为传给材质计算的值（<see cref="SurfaceMaterial.ProgramValues"/>）不同的材质。</summary>
    /// <summary xml:lang="ko">형태의 부분(glTF의 primitives) 순서대로 머티리얼 경로를 <c>|</c>로 구분해 나열합니다. 비운 부분과 목록보다 뒤의 부분은 형태가 가진 머티리얼 그대로입니다. 값은 언제 바꿔도 됩니다. <c>머티리얼 경로?이름=1,0,0;이름=2</c>로 쓰면 이 물체의 이 부분만 머티리얼 계산에 넘기는 값(<see cref="SurfaceMaterial.ProgramValues"/>)을 바꾼 머티리얼이 됩니다.</summary>
    /// <name ja="素材のパス" en="Material paths" es="Rutas de materiales" zh="材质路径" ko="머티리얼 경로"/>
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
