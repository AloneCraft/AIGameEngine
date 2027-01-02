using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// ビジュアル・シェーダーグラフのノード種別。
/// つながりに沿って線形の色で計算し、ゲームの材質の計算（<c>.cgesurface</c>）として書き出す。
/// </summary>
public enum DccShaderNodeKind{
    ColorConstant,
    Fresnel,
    SimplexNoise,
    TimeScroll,
    GradientRamp,
    Multiply,
    Add,
    Lerp,
    MasterOutput
}

/// <summary>
/// シェーダーグラフ上の 1 ノード（位置・種別・パラメータ）。
/// </summary>
public sealed class DccShaderNode{
    public required string Id{get;set;}
    public required string Title{get;set;}
    public DccShaderNodeKind Kind{get;set;}
    public float X{get;set;}
    public float Y{get;set;}
    public float R{get;set;}=1f;
    public float G{get;set;}=1f;
    public float B{get;set;}=1f;
    public float SecondaryR{get;set;}=0.1f;
    public float SecondaryG{get;set;}=0.1f;
    public float SecondaryB{get;set;}=0.15f;
    public float ParamA{get;set;}=2.0f;
    public float ParamB{get;set;}=1.0f;
}

/// <summary>
/// ノード間の接続（出力ノード → 入力ノードのソケット）。
/// </summary>
public sealed record DccShaderConnection(string FromNodeId,string ToNodeId,string ToInput);

/// <summary>
/// ビジュアル・シェーダーノードグラフのレシピ（JSON 永続化・AOT 対応）。
/// </summary>
public sealed partial class DccShaderGraphRecipe{
    public const string Folder="Assets/Materials";
    public const string Suffix=".shadergraph.json";

    public required string Name{get;set;}
    public string Preset{get;set;}="HologramEnergy";
    public string PhysicsMaterialTag{get;set;}="Default";
    public string AudioMaterialTag{get;set;}="Default";
    public float BaseRoughness{get;set;}=0.35f;
    public float BaseMetallic{get;set;}=0.15f;
    public float EmissiveBoost{get;set;}=1.4f;
    public List<DccShaderNode> Nodes{get;set;}=[];
    public List<DccShaderConnection> Connections{get;set;}=[];

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccShaderGraphRecipe);

    public static DccShaderGraphRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        var Recipe=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccShaderGraphRecipe)
            ??throw new InvalidDataException(T("ノードの編集データではありません。","This is not node edit data.","No son datos de edición de nodos.","不是节点编辑数据。","노드 편집 데이터가 아닙니다."));
        try{
            Recipe.Order();
        }catch(InvalidOperationException Error){
            throw new InvalidDataException(Error.Message,Error);
        }
        return Recipe;
    }

    public static DccShaderGraphRecipe CreatePreset(string PresetName,string? AssetName=null){
        var Key=(PresetName??"").Trim().ToLowerInvariant();
        return Key switch{
            "lava" or "magma" or "lavamagma" or "溶岩"=>new DccShaderGraphRecipe{
                Name=string.IsNullOrWhiteSpace(AssetName)?"LavaMagma":AssetName,
                Preset="LavaMagma",
                PhysicsMaterialTag="Stone",
                AudioMaterialTag="Stone",
                BaseRoughness=0.68f,
                BaseMetallic=0.05f,
                EmissiveBoost=2.2f,
                Nodes=[
                    new DccShaderNode{Id="time",Title="時間スクロール",Kind=DccShaderNodeKind.TimeScroll,X=40,Y=50,ParamA=0.22f,ParamB=-0.14f},
                    new DccShaderNode{Id="noise",Title="マグマノイズ",Kind=DccShaderNodeKind.SimplexNoise,X=230,Y=50,ParamA=5.5f,ParamB=3.0f},
                    new DccShaderNode{Id="grad",Title="黒曜石→溶岩",Kind=DccShaderNodeKind.GradientRamp,X=420,Y=50,R=0.08f,G=0.06f,B=0.07f,SecondaryR=1.85f,SecondaryG=0.42f,SecondaryB=0.06f},
                    new DccShaderNode{Id="fresnel",Title="熱縁フレネル",Kind=DccShaderNodeKind.Fresnel,X=230,Y=190,R=1.6f,G=0.55f,B=0.12f,ParamA=2.8f,ParamB=0.85f},
                    new DccShaderNode{Id="master",Title="マスター出力",Kind=DccShaderNodeKind.MasterOutput,X=620,Y=110}
                ],
                Connections=[
                    new("time","noise","UV"),
                    new("noise","grad","Factor"),
                    new("grad","master","BaseColor"),
                    new("fresnel","master","Emissive")
                ]
            },
            "water" or "ripple" or "waterripple" or "水面"=>new DccShaderGraphRecipe{
                Name=string.IsNullOrWhiteSpace(AssetName)?"WaterRipple":AssetName,
                Preset="WaterRipple",
                PhysicsMaterialTag="Water",
                AudioMaterialTag="Water",
                BaseRoughness=0.08f,
                BaseMetallic=0.02f,
                EmissiveBoost=0.5f,
                Nodes=[
                    new DccShaderNode{Id="time",Title="波紋スクロール",Kind=DccShaderNodeKind.TimeScroll,X=40,Y=50,ParamA=0.45f,ParamB=0.30f},
                    new DccShaderNode{Id="noise",Title="さざ波ノイズ",Kind=DccShaderNodeKind.SimplexNoise,X=230,Y=50,ParamA=7.0f,ParamB=2.0f},
                    new DccShaderNode{Id="grad",Title="深水→浅瀬",Kind=DccShaderNodeKind.GradientRamp,X=420,Y=50,R=0.05f,G=0.22f,B=0.48f,SecondaryR=0.28f,SecondaryG=0.76f,SecondaryB=0.88f},
                    new DccShaderNode{Id="fresnel",Title="水面反射フレネル",Kind=DccShaderNodeKind.Fresnel,X=230,Y=190,R=0.72f,G=0.92f,B=1.0f,ParamA=3.5f,ParamB=0.9f},
                    new DccShaderNode{Id="master",Title="マスター出力",Kind=DccShaderNodeKind.MasterOutput,X=620,Y=110}
                ],
                Connections=[
                    new("time","noise","UV"),
                    new("noise","grad","Factor"),
                    new("grad","master","BaseColor"),
                    new("fresnel","master","Emissive")
                ]
            },
            "toon" or "stone" or "toonrimstone" or "トゥーン石"=>new DccShaderGraphRecipe{
                Name=string.IsNullOrWhiteSpace(AssetName)?"ToonRimStone":AssetName,
                Preset="ToonRimStone",
                PhysicsMaterialTag="Stone",
                AudioMaterialTag="Stone",
                BaseRoughness=0.78f,
                BaseMetallic=0.04f,
                EmissiveBoost=0.35f,
                Nodes=[
                    new DccShaderNode{Id="noise",Title="石肌ノイズ",Kind=DccShaderNodeKind.SimplexNoise,X=180,Y=50,ParamA=4.2f,ParamB=2.0f},
                    new DccShaderNode{Id="grad",Title="影石→明石",Kind=DccShaderNodeKind.GradientRamp,X=390,Y=50,R=0.22f,G=0.24f,B=0.28f,SecondaryR=0.62f,SecondaryG=0.64f,SecondaryB=0.58f},
                    new DccShaderNode{Id="fresnel",Title="トゥーンリム",Kind=DccShaderNodeKind.Fresnel,X=230,Y=190,R=0.85f,G=0.88f,B=1.0f,ParamA=4.0f,ParamB=0.55f},
                    new DccShaderNode{Id="master",Title="マスター出力",Kind=DccShaderNodeKind.MasterOutput,X=620,Y=110}
                ],
                Connections=[
                    new("noise","grad","Factor"),
                    new("grad","master","BaseColor"),
                    new("fresnel","master","Emissive")
                ]
            },
            "" or "hologram" or "energy" or "hologramenergy" or "ホログラム"=>new DccShaderGraphRecipe{
                Name=string.IsNullOrWhiteSpace(AssetName)?"HologramEnergy":AssetName,
                Preset="HologramEnergy",
                PhysicsMaterialTag="Energy",
                AudioMaterialTag="Glass",
                BaseRoughness=0.18f,
                BaseMetallic=0.35f,
                EmissiveBoost=1.85f,
                Nodes=[
                    new DccShaderNode{Id="time",Title="時間スクロール",Kind=DccShaderNodeKind.TimeScroll,X=40,Y=50,ParamA=0.0f,ParamB=0.65f},
                    new DccShaderNode{Id="noise",Title="エネルギーノイズ",Kind=DccShaderNodeKind.SimplexNoise,X=230,Y=50,ParamA=6.0f,ParamB=2.0f},
                    new DccShaderNode{Id="grad",Title="シアン→バイオレット",Kind=DccShaderNodeKind.GradientRamp,X=420,Y=50,R=0.10f,G=0.72f,B=1.0f,SecondaryR=0.68f,SecondaryG=0.32f,SecondaryB=1.25f},
                    new DccShaderNode{Id="fresnel",Title="境界フレネル",Kind=DccShaderNodeKind.Fresnel,X=230,Y=190,R=0.35f,G=0.95f,B=1.50f,ParamA=2.6f,ParamB=1.15f},
                    new DccShaderNode{Id="master",Title="マスター出力",Kind=DccShaderNodeKind.MasterOutput,X=620,Y=110}
                ],
                Connections=[
                    new("time","noise","UV"),
                    new("noise","grad","Factor"),
                    new("grad","master","BaseColor"),
                    new("fresnel","master","Emissive")
                ]
            },
            _=>throw new ArgumentException(T($"ノードの見本「{PresetName}」はありません。使える見本: hologram, lava, water, toon",$"There is no node sample “{PresetName}”. Available: hologram, lava, water, toon",$"No existe la muestra de nodos “{PresetName}”. Disponibles: hologram, lava, water, toon",$"没有节点示例“{PresetName}”。可用示例: hologram, lava, water, toon",$"노드 견본 '{PresetName}'은(는) 없습니다. 사용 가능: hologram, lava, water, toon"))
        };
    }
}
