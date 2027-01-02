using System.Numerics;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// ポストプロセスのトーンマップ方式。
/// </summary>
public enum DccPostTonemapMode{
    AcesFilmic,
    Neutral,
    RetroPosterize
}

/// <summary>
/// ポストプロセス視覚エディタのレシピ（線形 HDR → トーンマップ → 表示 sRGB）。
/// </summary>
public sealed class DccPostProcessRecipe{
    public const string Folder="Assets/Materials";
    public const string Suffix=".postprocess.json";

    public required string Name{get;set;}
    public string Preset{get;set;}="CinematicHdr";
    public float ExposureEv{get;set;}=0.15f;
    public float BloomIntensity{get;set;}=0.35f;
    public float VignetteIntensity{get;set;}=0.28f;
    public float ChromaticAberration{get;set;}=0.08f;
    public float ScanlineIntensity{get;set;}=0.0f;
    public float ColorTemp{get;set;}=0.0f; // -1 cool .. +1 warm
    public float Saturation{get;set;}=1.08f;
    public float Contrast{get;set;}=1.04f;
    public DccPostTonemapMode TonemapMode{get;set;}=DccPostTonemapMode.AcesFilmic;

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccPostProcessRecipe);

    public static DccPostProcessRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        return JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccPostProcessRecipe)
            ??throw new InvalidDataException(T("画面の仕上げの編集データではありません。","This is not screen finishing edit data.","No son datos de edición del acabado de pantalla.","不是画面修饰的编辑数据。","화면 마무리 편집 데이터가 아닙니다."));
    }

    public static DccPostProcessRecipe CreatePreset(string PresetName,string? AssetName=null){
        var Key=(PresetName??"").Trim().ToLowerInvariant();
        return Key switch{
            "cyber" or "neon" or "cyberneon" or "サイバー" or "cibernético" or "赛博" or "사이버"=>new DccPostProcessRecipe{
                Name=string.IsNullOrWhiteSpace(AssetName)?"CyberNeonPost":AssetName,
                Preset="CyberNeon",
                ExposureEv=0.25f,
                BloomIntensity=0.65f,
                VignetteIntensity=0.38f,
                ChromaticAberration=0.45f,
                ScanlineIntensity=0.12f,
                ColorTemp=-0.35f,
                Saturation=1.28f,
                Contrast=1.14f,
                TonemapMode=DccPostTonemapMode.AcesFilmic
            },
            "retro" or "crt" or "retrocrt" or "レトロ" or "复古" or "레트로"=>new DccPostProcessRecipe{
                Name=string.IsNullOrWhiteSpace(AssetName)?"RetroCrtPost":AssetName,
                Preset="RetroCrt",
                ExposureEv=0.05f,
                BloomIntensity=0.22f,
                VignetteIntensity=0.48f,
                ChromaticAberration=0.30f,
                ScanlineIntensity=0.52f,
                ColorTemp=0.15f,
                Saturation=1.18f,
                Contrast=1.10f,
                TonemapMode=DccPostTonemapMode.RetroPosterize
            },
            "warm" or "fantasy" or "warmfantasy" or "ファンタジー" or "fantasía" or "奇幻" or "판타지"=>new DccPostProcessRecipe{
                Name=string.IsNullOrWhiteSpace(AssetName)?"WarmFantasyPost":AssetName,
                Preset="WarmFantasy",
                ExposureEv=0.20f,
                BloomIntensity=0.42f,
                VignetteIntensity=0.20f,
                ChromaticAberration=0.04f,
                ScanlineIntensity=0.0f,
                ColorTemp=0.32f,
                Saturation=1.15f,
                Contrast=1.02f,
                TonemapMode=DccPostTonemapMode.AcesFilmic
            },
            "" or "cinematic" or "cinema" or "cinematichdr" or "シネマ" or "cine" or "电影" or "시네마"=>new DccPostProcessRecipe{
                Name=string.IsNullOrWhiteSpace(AssetName)?"CinematicHdrPost":AssetName,
                Preset="CinematicHdr",
                ExposureEv=0.15f,
                BloomIntensity=0.35f,
                VignetteIntensity=0.28f,
                ChromaticAberration=0.08f,
                ScanlineIntensity=0.0f,
                ColorTemp=0.05f,
                Saturation=1.08f,
                Contrast=1.05f,
                TonemapMode=DccPostTonemapMode.AcesFilmic
            },
            _=>throw new ArgumentException(T($"画面の仕上げの見本「{PresetName}」はありません。使える見本: cinematic, cyber, retro, warm",$"There is no screen finishing sample “{PresetName}”. Available: cinematic, cyber, retro, warm",$"No existe la muestra de acabado “{PresetName}”. Disponibles: cinematic, cyber, retro, warm",$"没有画面修饰示例“{PresetName}”。可用示例: cinematic, cyber, retro, warm",$"화면 마무리 견본 '{PresetName}'은(는) 없습니다. 사용 가능: cinematic, cyber, retro, warm"))
        };
    }
}

/// <summary>
/// 画面の仕上げ。見本の絵は、ゲームの仕上げと同じ順の式で作る。にじみの広がりと、色のずれは、1 画素だけでは分からないので近い見た目にする。
/// </summary>
public static class DccPostProcessCompiler{
    /// <summary>走査線の数。画面の大きさが変わっても、線の太さの割合は同じになる。</summary>
    public const int ScanlineRows=360;
    private const int PosterizeSteps=8;

    /// <param name="PixelRow">上から数えた走査線の番号。奇数の線を暗くする。</param>
    public static Vector3 ApplyCpuPixel(DccPostProcessRecipe Recipe,Vector3 LinearHdr,float UvX,float UvY,int PixelRow=0,float Aspect=16f/9f){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Color=Vector3.Max(Vector3.Zero,LinearHdr)*MathF.Pow(2f,Recipe.ExposureEv);
        var Centred=new Vector2(UvX*2f-1f,UvY*2f-1f);
        if(Recipe.TonemapMode==DccPostTonemapMode.RetroPosterize){Color=Posterize(Color);}
        if((PixelRow&1)==1){Color*=1f-Math.Clamp(Recipe.ScanlineIntensity,0f,1f)*0.55f;}
        Color*=TintOf(Recipe);
        // ずれた先の色は 1 画素では分からないので、端ほど赤と青が離れる様子だけを出す。
        var Shift=Recipe.ChromaticAberration*Centred.Length()*0.12f;
        Color*=new Vector3(1f+Shift,1f,1f-Shift);
        // にじみは、明るい所だけが自分の明るさを足す形で近づける。
        var Bright=Math.Max(0f,Luminance(Color)-1f);
        Color*=1f+Recipe.BloomIntensity*Bright/(1f+Bright);
        var Round=new Vector2(Centred.X*Aspect,Centred.Y)/MathF.Sqrt(1f+Aspect*Aspect);
        var Fall=1f/(1f+Round.LengthSquared()*Recipe.VignetteIntensity*Recipe.VignetteIntensity*2f);
        Color*=Fall*Fall;
        Color=Vector3.Max(Vector3.Lerp(new(Luminance(Color)),Color,Recipe.Saturation),Vector3.Zero);
        Color=new(Contrast(Color.X,Recipe.Contrast),Contrast(Color.Y,Recipe.Contrast),Contrast(Color.Z,Recipe.Contrast));
        return new(Shown(Color.X),Shown(Color.Y),Shown(Color.Z));
    }

    /// <summary>画面全体に掛ける材質。標準の仕上げだけで足りるなら null。</summary>
    public static DccSurfaceProgram? BuildScreen(DccPostProcessRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Posterizes=Recipe.TonemapMode==DccPostTonemapMode.RetroPosterize;
        if(!Posterizes&&!(Recipe.ScanlineIntensity>0f)){return null;}
        var Steps=0;
        if(Posterizes){Steps=PosterizeSteps;}
        var Writer=new DccSurfaceWriter("//@blend Screen\n//@lighting Unlit\n");
        var Lines=Writer.Value("ScanStrength",Math.Clamp(Recipe.ScanlineIntensity,0f,1f));
        var Levels=Writer.Value("ColorSteps",Steps);
        Writer.Line("float3 color=max(DecodeSceneColor(BlendSceneCopy[uint2(m.Pixel)].rgb),0.0);");
        Writer.Line($"if({Levels}.x>0.5){{");
        Writer.Line($"    float3 shown=min(floor(pow(color/(1.0+color),1.0/2.2)*{Levels}.x+0.5)/{Levels}.x,0.98);");
        Writer.Line("    float3 back=pow(max(shown,1e-5),2.2);");
        Writer.Line("    color=back/(1.0-back);");
        Writer.Line("}");
        Writer.Line($"if(fmod(floor(m.ScreenUv.y*{ScanlineRows}.0),2.0)>0.5){{color*=1.0-{Lines}.x*0.55;}}");
        Writer.Line("o.Emissive=color/SceneExposure();");
        return Writer.Build("");
    }

    /// <summary>色温度を、画面に掛ける色にする。</summary>
    internal static Vector3 TintOf(DccPostProcessRecipe Recipe)=>new(1f+Recipe.ColorTemp*0.18f,1f+Recipe.ColorTemp*0.03f,1f-Recipe.ColorTemp*0.18f);

    private static float Luminance(Vector3 Color)=>Vector3.Dot(Color,new Vector3(0.2126f,0.7152f,0.0722f));

    private static float Contrast(float Value,float Strength)=>0.18f*MathF.Pow(Math.Max(Value,1e-6f)/0.18f,Strength);

    private static float Shown(float Value){
        var Mapped=Math.Clamp(Value*(2.51f*Value+0.03f)/(Value*(2.43f*Value+0.59f)+0.14f),0f,1f);
        return MathF.Pow(Mapped,1f/2.2f);
    }

    private static Vector3 Posterize(Vector3 Color){
        static float Step(float Value){
            var Level=MathF.Min(MathF.Floor(MathF.Pow(Value/(1f+Value),1f/2.2f)*PosterizeSteps+0.5f)/PosterizeSteps,0.98f);
            var Back=MathF.Pow(Level,2.2f);
            return Back/(1f-Back);
        }
        return new(Step(Color.X),Step(Color.Y),Step(Color.Z));
    }
}
