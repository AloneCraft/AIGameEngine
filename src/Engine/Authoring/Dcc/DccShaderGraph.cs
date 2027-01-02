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
            "lava" or "magma" or "lavamagma" or "溶岩" or "熔岩" or "용암"=>new DccShaderGraphRecipe{
                Name=string.IsNullOrWhiteSpace(AssetName)?"LavaMagma":AssetName,
                Preset="LavaMagma",
                PhysicsMaterialTag="Stone",
                AudioMaterialTag="Stone",
                BaseRoughness=0.68f,
                BaseMetallic=0.05f,
                EmissiveBoost=2.2f,
                Nodes=[
                    new DccShaderNode{Id="time",Title=T("時間スクロール","Time scroll","Desplazamiento temporal","时间滚动","시간 스크롤"),Kind=DccShaderNodeKind.TimeScroll,X=40,Y=50,ParamA=0.22f,ParamB=-0.14f},
                    new DccShaderNode{Id="noise",Title=T("マグマノイズ","Magma noise","Ruido de magma","岩浆噪声","마그마 노이즈"),Kind=DccShaderNodeKind.SimplexNoise,X=230,Y=50,ParamA=5.5f,ParamB=3.0f},
                    new DccShaderNode{Id="grad",Title=T("黒曜石→溶岩","Obsidian → lava","Obsidiana → lava","黑曜石→熔岩","흑요석→용암"),Kind=DccShaderNodeKind.GradientRamp,X=420,Y=50,R=0.08f,G=0.06f,B=0.07f,SecondaryR=1.85f,SecondaryG=0.42f,SecondaryB=0.06f},
                    new DccShaderNode{Id="fresnel",Title=T("熱縁フレネル","Hot rim Fresnel","Fresnel de borde caliente","热边缘菲涅尔","뜨거운 테두리 프레넬"),Kind=DccShaderNodeKind.Fresnel,X=230,Y=190,R=1.6f,G=0.55f,B=0.12f,ParamA=2.8f,ParamB=0.85f},
                    new DccShaderNode{Id="master",Title=T("マスター出力","Master output","Salida principal","主输出","마스터 출력"),Kind=DccShaderNodeKind.MasterOutput,X=620,Y=110}
                ],
                Connections=[
                    new("time","noise","UV"),
                    new("noise","grad","Factor"),
                    new("grad","master","BaseColor"),
                    new("fresnel","master","Emissive")
                ]
            },
            "water" or "ripple" or "waterripple" or "水面" or "agua" or "수면"=>new DccShaderGraphRecipe{
                Name=string.IsNullOrWhiteSpace(AssetName)?"WaterRipple":AssetName,
                Preset="WaterRipple",
                PhysicsMaterialTag="Water",
                AudioMaterialTag="Water",
                BaseRoughness=0.08f,
                BaseMetallic=0.02f,
                EmissiveBoost=0.5f,
                Nodes=[
                    new DccShaderNode{Id="time",Title=T("波紋スクロール","Ripple scroll","Desplazamiento de ondas","波纹滚动","파문 스크롤"),Kind=DccShaderNodeKind.TimeScroll,X=40,Y=50,ParamA=0.45f,ParamB=0.30f},
                    new DccShaderNode{Id="noise",Title=T("さざ波ノイズ","Ripple noise","Ruido de ondas","涟漪噪声","잔물결 노이즈"),Kind=DccShaderNodeKind.SimplexNoise,X=230,Y=50,ParamA=7.0f,ParamB=2.0f},
                    new DccShaderNode{Id="grad",Title=T("深水→浅瀬","Deep → shallow","Profundo → somero","深水→浅滩","깊은 물→얕은 물"),Kind=DccShaderNodeKind.GradientRamp,X=420,Y=50,R=0.05f,G=0.22f,B=0.48f,SecondaryR=0.28f,SecondaryG=0.76f,SecondaryB=0.88f},
                    new DccShaderNode{Id="fresnel",Title=T("水面反射フレネル","Water reflection Fresnel","Fresnel de reflejo del agua","水面反射菲涅尔","수면 반사 프레넬"),Kind=DccShaderNodeKind.Fresnel,X=230,Y=190,R=0.72f,G=0.92f,B=1.0f,ParamA=3.5f,ParamB=0.9f},
                    new DccShaderNode{Id="master",Title=T("マスター出力","Master output","Salida principal","主输出","마스터 출력"),Kind=DccShaderNodeKind.MasterOutput,X=620,Y=110}
                ],
                Connections=[
                    new("time","noise","UV"),
                    new("noise","grad","Factor"),
                    new("grad","master","BaseColor"),
                    new("fresnel","master","Emissive")
                ]
            },
            "toon" or "stone" or "toonrimstone" or "トゥーン石" or "piedra toon" or "卡通石头" or "툰 스톤"=>new DccShaderGraphRecipe{
                Name=string.IsNullOrWhiteSpace(AssetName)?"ToonRimStone":AssetName,
                Preset="ToonRimStone",
                PhysicsMaterialTag="Stone",
                AudioMaterialTag="Stone",
                BaseRoughness=0.78f,
                BaseMetallic=0.04f,
                EmissiveBoost=0.35f,
                Nodes=[
                    new DccShaderNode{Id="noise",Title=T("石肌ノイズ","Stone surface noise","Ruido de piedra","石面噪声","돌 표면 노이즈"),Kind=DccShaderNodeKind.SimplexNoise,X=180,Y=50,ParamA=4.2f,ParamB=2.0f},
                    new DccShaderNode{Id="grad",Title=T("影石→明石","Shaded → lit stone","Piedra en sombra → iluminada","暗石→亮石","그늘진 돌→밝은 돌"),Kind=DccShaderNodeKind.GradientRamp,X=390,Y=50,R=0.22f,G=0.24f,B=0.28f,SecondaryR=0.62f,SecondaryG=0.64f,SecondaryB=0.58f},
                    new DccShaderNode{Id="fresnel",Title=T("トゥーンリム","Toon rim","Borde toon","卡通边缘光","툰 림"),Kind=DccShaderNodeKind.Fresnel,X=230,Y=190,R=0.85f,G=0.88f,B=1.0f,ParamA=4.0f,ParamB=0.55f},
                    new DccShaderNode{Id="master",Title=T("マスター出力","Master output","Salida principal","主输出","마스터 출력"),Kind=DccShaderNodeKind.MasterOutput,X=620,Y=110}
                ],
                Connections=[
                    new("noise","grad","Factor"),
                    new("grad","master","BaseColor"),
                    new("fresnel","master","Emissive")
                ]
            },
            "" or "hologram" or "energy" or "hologramenergy" or "ホログラム" or "holograma" or "全息" or "홀로그램"=>new DccShaderGraphRecipe{
                Name=string.IsNullOrWhiteSpace(AssetName)?"HologramEnergy":AssetName,
                Preset="HologramEnergy",
                PhysicsMaterialTag="Energy",
                AudioMaterialTag="Glass",
                BaseRoughness=0.18f,
                BaseMetallic=0.35f,
                EmissiveBoost=1.85f,
                Nodes=[
                    new DccShaderNode{Id="time",Title=T("時間スクロール","Time scroll","Desplazamiento temporal","时间滚动","시간 스크롤"),Kind=DccShaderNodeKind.TimeScroll,X=40,Y=50,ParamA=0.0f,ParamB=0.65f},
                    new DccShaderNode{Id="noise",Title=T("エネルギーノイズ","Energy noise","Ruido de energía","能量噪声","에너지 노이즈"),Kind=DccShaderNodeKind.SimplexNoise,X=230,Y=50,ParamA=6.0f,ParamB=2.0f},
                    new DccShaderNode{Id="grad",Title=T("シアン→バイオレット","Cyan → violet","Cian → violeta","青色→紫色","시안→바이올렛"),Kind=DccShaderNodeKind.GradientRamp,X=420,Y=50,R=0.10f,G=0.72f,B=1.0f,SecondaryR=0.68f,SecondaryG=0.32f,SecondaryB=1.25f},
                    new DccShaderNode{Id="fresnel",Title=T("境界フレネル","Edge Fresnel","Fresnel de contorno","边界菲涅尔","경계 프레넬"),Kind=DccShaderNodeKind.Fresnel,X=230,Y=190,R=0.35f,G=0.95f,B=1.50f,ParamA=2.6f,ParamB=1.15f},
                    new DccShaderNode{Id="master",Title=T("マスター出力","Master output","Salida principal","主输出","마스터 출력"),Kind=DccShaderNodeKind.MasterOutput,X=620,Y=110}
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
