using System.Numerics;
using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public enum DccColorBlindMode{
    Normal,
    Protanopia,   // P型 (赤覚異常)
    Deuteranopia, // D型 (緑覚異常)
    Tritanopia    // T型 (青覚異常)
}

/// <summary>
/// #6 アクセシビリティ・色覚多様性・WCAG コントラスト＆光過敏リスク監査レシピ。
/// </summary>
public sealed class DccAccessibilityRecipe{
    public required string Name{get;set;}
    public string BackgroundHex{get;set;}="#181524";
    public string ForegroundTextHex{get;set;}="#F2EEFF";
    public string AllyIndicatorHex{get;set;}="#38C976";
    public string EnemyIndicatorHex{get;set;}="#E5484D";
    public float MaxFlashFrequencyHz{get;set;}=2.0f; // 3Hz 超は光過敏警告
    public float MinFontSizePx{get;set;}=16f;
    public bool OneHandedControlSupported{get;set;}=true;
    public bool SubtitleBackgroundEnabled{get;set;}=true;

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccAccessibilityRecipe);

    public static DccAccessibilityRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        return JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccAccessibilityRecipe)
            ??throw new InvalidOperationException("アクセシビリティレシピの読み込みに失敗しました。");
    }

    public static DccAccessibilityRecipe CreateDefault(string Name="GameAccessibilityAudit"){
        return new DccAccessibilityRecipe{
            Name=string.IsNullOrWhiteSpace(Name)?"GameAccessibilityAudit":Name.Trim()
        };
    }
}

public sealed record DccAccessibilityFinding(string Category,string Severity,string Message);

public sealed record DccAccessibilityReport(
    float TextContrastRatio,
    bool WcagAaPassed,
    bool WcagAaaPassed,
    float ProtanopiaIndicatorDistance,
    float DeuteranopiaIndicatorDistance,
    float TritanopiaIndicatorDistance,
    bool PhotosensitivitySafe,
    IReadOnlyList<DccAccessibilityFinding> Findings,
    bool OverallPassed,
    string Summary);

/// <summary>
/// WCAG コントラスト比・色覚多様性（P/D/T型）シミュレーション・光過敏点滅頻度監査＆自動補正エンジン。
/// </summary>
public static class DccAccessibilityAuditor{
    public static Vector3 SimulateColorBlind(Vector3 Srgb01,DccColorBlindMode Mode){
        var R=Math.Clamp(Srgb01.X,0f,1f);
        var G=Math.Clamp(Srgb01.Y,0f,1f);
        var B=Math.Clamp(Srgb01.Z,0f,1f);
        return Mode switch{
            DccColorBlindMode.Protanopia=>new Vector3(0.567f*R+0.433f*G,0.558f*R+0.442f*G,0.242f*G+0.758f*B),
            DccColorBlindMode.Deuteranopia=>new Vector3(0.625f*R+0.375f*G,0.700f*R+0.300f*G,0.300f*G+0.700f*B),
            DccColorBlindMode.Tritanopia=>new Vector3(0.950f*R+0.050f*G,0.433f*G+0.567f*B,0.475f*G+0.525f*B),
            _=>new Vector3(R,G,B)
        };
    }

    public static float ComputeContrastRatio(string HexA,string HexB){
        var La=RelativeLuminance(HexA);
        var Lb=RelativeLuminance(HexB);
        var Light=Math.Max(La,Lb);
        var Dark=Math.Min(La,Lb);
        return (Light+0.05f)/(Dark+0.05f);
    }

    public static DccAccessibilityReport Audit(DccAccessibilityRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Findings=new List<DccAccessibilityFinding>();
        var Contrast=ComputeContrastRatio(Recipe.BackgroundHex,Recipe.ForegroundTextHex);
        var WcagAa=Contrast>=4.5f;
        var WcagAaa=Contrast>=7.0f;
        Findings.Add(new("WCAG文字コントラスト",WcagAa?"Ok":"Warn",$"コントラスト比 {Contrast:0.00}:1 ({(WcagAaa?"AAA 合格":WcagAa?"AA 合格":"AA 未達 < 4.5:1")})"));

        var Ally=HexToVec(Recipe.AllyIndicatorHex);
        var Enemy=HexToVec(Recipe.EnemyIndicatorHex);
        var DistP=Vector3.Distance(SimulateColorBlind(Ally,DccColorBlindMode.Protanopia),SimulateColorBlind(Enemy,DccColorBlindMode.Protanopia));
        var DistD=Vector3.Distance(SimulateColorBlind(Ally,DccColorBlindMode.Deuteranopia),SimulateColorBlind(Enemy,DccColorBlindMode.Deuteranopia));
        var DistT=Vector3.Distance(SimulateColorBlind(Ally,DccColorBlindMode.Tritanopia),SimulateColorBlind(Enemy,DccColorBlindMode.Tritanopia));
        var ColorBlindOk=DistP>=0.28f&&DistD>=0.28f&&DistT>=0.28f;
        Findings.Add(new("色覚多様性(P/D/T型)",ColorBlindOk?"Ok":"Warn",$"敵味方識別距離 P:{DistP:0.00} / D:{DistD:0.00} / T:{DistT:0.00} ({(ColorBlindOk?"識別良好":"赤緑系で混同リスク")})"));

        var PhotoSafe=Recipe.MaxFlashFrequencyHz<=3.0f;
        Findings.Add(new("光過敏(点滅頻度)",PhotoSafe?"Ok":"Error",$"最大点滅 {Recipe.MaxFlashFrequencyHz:0.0}Hz ({(PhotoSafe?"安全 ≤ 3.0Hz":"危険 > 3.0Hz")})"));

        var FontOk=Recipe.MinFontSizePx>=14f;
        Findings.Add(new("字幕可読性",FontOk&&Recipe.SubtitleBackgroundEnabled?"Ok":"Warn",$"最小フォント {Recipe.MinFontSizePx:0}px / 字幕座布団 {(Recipe.SubtitleBackgroundEnabled?"ON":"OFF")}"));

        Findings.Add(new("操作アクセシビリティ",Recipe.OneHandedControlSupported?"Ok":"Warn",Recipe.OneHandedControlSupported?"片手・キーボード操作対応":"片手操作未設定"));

        var Passed=WcagAa&&ColorBlindOk&&PhotoSafe&&FontOk;
        var Summary=$"アクセシビリティ監査: コントラスト {Contrast:0.0}:1 / 色覚識別 {(ColorBlindOk?"OK":"要改善")} / 光過敏 {(PhotoSafe?"安全":"警告")} → {(Passed?"合格":"要改善")}";
        return new DccAccessibilityReport(Contrast,WcagAa,WcagAaa,DistP,DistD,DistT,PhotoSafe,Findings,Passed,Summary);
    }

    public static void AutoRemediate(DccAccessibilityRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        if(ComputeContrastRatio(Recipe.BackgroundHex,Recipe.ForegroundTextHex)<7.0f){
            Recipe.BackgroundHex="#141220";
            Recipe.ForegroundTextHex="#F7F5FF";
        }
        // P/D/T すべての色覚で高識別な Okabe-Ito 準拠（青 vs 橙）へ自動補正
        Recipe.AllyIndicatorHex="#2B9AF3";
        Recipe.EnemyIndicatorHex="#F28500";
        if(Recipe.MaxFlashFrequencyHz>2.5f){Recipe.MaxFlashFrequencyHz=2.0f;}
        if(Recipe.MinFontSizePx<16f){Recipe.MinFontSizePx=16f;}
        Recipe.SubtitleBackgroundEnabled=true;
        Recipe.OneHandedControlSupported=true;
    }

    private static Vector3 HexToVec(string Hex){
        var (R,G,B)=DccAiCommandService.ParseHexColor(Hex);
        return new Vector3(R/255f,G/255f,B/255f);
    }

    private static float RelativeLuminance(string Hex){
        var V=HexToVec(Hex);
        static float Lin(float C)=>C<=0.03928f?C/12.92f:MathF.Pow((C+0.055f)/1.055f,2.4f);
        return 0.2126f*Lin(V.X)+0.7152f*Lin(V.Y)+0.0722f*Lin(V.Z);
    }
}
