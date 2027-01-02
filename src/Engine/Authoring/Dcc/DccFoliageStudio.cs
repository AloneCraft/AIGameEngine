using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public enum DccFoliageKind{
    OakTree,
    PineTree,
    SakuraTree,
    MeadowBush
}

public enum DccSeasonKind{
    Spring,
    Summer,
    Autumn,
    Winter
}

/// <summary>木や草の形、季節、風、並べ方。</summary>
public sealed class DccFoliageRecipe{
    public const string Folder="Assets/Foliage";
    public const string Suffix=".foliage.json";

    public required string Name{get;set;}
    public DccFoliageKind Kind{get;set;}=DccFoliageKind.OakTree;
    public DccSeasonKind Season{get;set;}=DccSeasonKind.Spring;
    public float HeightMeters{get;set;}=4.2f;
    public float CanopyRadiusMeters{get;set;}=1.8f;
    public int BranchCount{get;set;}=5;
    public float WindSpeedMps{get;set;}=3.5f;
    /// <summary>風のむら。0 なら同じ強さで吹き、1 なら大きく揺れる。</summary>
    public float WindTurbulence{get;set;}=0.45f;
    /// <summary>風が吹いていく向き。奥（+F）を 0 とした、右回りの角度。</summary>
    public float WindDegrees{get;set;}=60f;
    /// <summary>並べる広さの、1 辺。0 なら 1 本だけ置く。</summary>
    public float AreaMeters{get;set;}=20f;
    /// <summary>隣との、およその間。</summary>
    public float SpacingMeters{get;set;}=4.5f;
    /// <summary>植える所の割合。1 なら、間をあけずに全部の場所へ植える。</summary>
    public float Density{get;set;}=0.8f;
    /// <summary>大きさのばらつき。0.2 なら、8 割から 12 割の大きさになる。</summary>
    public float SizeVariation{get;set;}=0.2f;
    /// <summary>これより急な坂には植えない。</summary>
    public float MaxSlopeDegrees{get;set;}=35f;
    /// <summary>幹に当たりを付けて、通り抜けられないようにする。</summary>
    public bool TrunkCollision{get;set;}=true;
    /// <summary>形と並びの元になる数。変えると、別の並びになる。</summary>
    public uint Seed{get;set;}=1;

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccFoliageRecipe);

    public static DccFoliageRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        return JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccFoliageRecipe)
            ??throw new InvalidDataException(T("植物の編集データではありません。","This is not plant edit data.","No son datos de edición de una planta.","不是植物的编辑数据。","식물 편집 데이터가 아닙니다."));
    }

    /// <summary>見本から作る。散らし方の番号は名前から決め、別の名前の植物が同じ場所に重ならないようにする。</summary>
    public static DccFoliageRecipe CreatePreset(string Preset="oak",string? Name=null){
        var Recipe=PresetOf(Preset,Name);
        Recipe.Seed=1;
        foreach(var Letter in Recipe.Name){Recipe.Seed=(Recipe.Seed*31+Letter)%10000;}
        return Recipe;
    }

    private static DccFoliageRecipe PresetOf(string? Preset,string? Name){
        var Key=(Preset??"").Trim().ToLowerInvariant();
        return Key switch{
            "pine" or "松" or "針葉樹" or "pino" or "conífera" or "松树" or "针叶树" or "소나무" or "침엽수"=>new DccFoliageRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"AlpinePine":Name,
                Kind=DccFoliageKind.PineTree,Season=DccSeasonKind.Winter,
                HeightMeters=5.5f,CanopyRadiusMeters=1.4f,BranchCount=6,WindSpeedMps=4.5f,SpacingMeters=3.5f
            },
            "sakura" or "cherry" or "桜" or "cerezo" or "樱花" or "樱树" or "벚꽃" or "벚나무"=>new DccFoliageRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"SpringSakura":Name,
                Kind=DccFoliageKind.SakuraTree,Season=DccSeasonKind.Spring,
                HeightMeters=4.0f,CanopyRadiusMeters=2.2f,BranchCount=7,WindSpeedMps=2.8f,SpacingMeters=5f
            },
            "bush" or "草" or "低木" or "arbusto" or "hierba" or "灌木" or "덤불" or "관목"=>new DccFoliageRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"MeadowBush":Name,
                Kind=DccFoliageKind.MeadowBush,Season=DccSeasonKind.Summer,
                HeightMeters=1.1f,CanopyRadiusMeters=0.9f,BranchCount=5,WindSpeedMps=3.0f,AreaMeters=10f,SpacingMeters=1.6f,TrunkCollision=false
            },
            "oak" or ""=>new DccFoliageRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"AncientOak":Name,
                Kind=DccFoliageKind.OakTree,Season=DccSeasonKind.Autumn,
                HeightMeters=4.6f,CanopyRadiusMeters=2.0f,BranchCount=5,WindSpeedMps=3.5f
            },
            _=>throw new ArgumentException(T($"植物の見本「{Preset}」はありません。oak、pine、sakura、bush のどれかを指定してください。",$"There is no plant sample “{Preset}”. Specify oak, pine, sakura, or bush.",$"No existe la muestra de planta “{Preset}”. Indica oak, pine, sakura o bush.",$"没有植物示例“{Preset}”。请指定 oak、pine、sakura、bush 之一。",$"식물 견본 '{Preset}'은(는) 없습니다. oak, pine, sakura, bush 중 하나를 지정하세요."),nameof(Preset))
        };
    }
}
