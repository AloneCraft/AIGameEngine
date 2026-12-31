using System.Numerics;
using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public enum DccCameraRailKind{
    HeroRevealOrbit,
    BossLowAngleCrane,
    DialogueOverShoulder,
    PanoramicDolly
}

/// <summary>
/// #4 シネマティック・カメラワーク＆構図ディレクターのレシピ。
/// 三分割構図・被写界深度（焦点距離・F値）・カメラレール・壁めり込み防止を統合管理する。
/// </summary>
public sealed class DccCinematicCameraRecipe{
    public required string Name{get;set;}
    public DccCameraRailKind RailKind{get;set;}=DccCameraRailKind.HeroRevealOrbit;
    public float FocalLengthMm{get;set;}=50f;
    public float ApertureFStop{get;set;}=2.8f;
    public float FocusDistanceMeters{get;set;}=4.2f;
    public float DurationSeconds{get;set;}=4.0f;
    public float CollisionGuardRadiusMeters{get;set;}=0.35f;
    public float SubjectScreenX{get;set;}=0.333f; // 三分割ライン
    public float SubjectScreenY{get;set;}=0.38f;
    public float HandheldShakeAmount{get;set;}=0.08f;

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccCinematicCameraRecipe);

    public static DccCinematicCameraRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        return JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccCinematicCameraRecipe)
            ??throw new InvalidOperationException("シネマティックカメラレシピの読み込みに失敗しました。");
    }

    public static DccCinematicCameraRecipe CreatePreset(string Preset="orbit",string? Name=null){
        var Key=(Preset??"").Trim().ToLowerInvariant();
        return Key switch{
            "crane" or "boss" or "仰角"=>new DccCinematicCameraRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"BossLowAngleCrane":Name,
                RailKind=DccCameraRailKind.BossLowAngleCrane,
                FocalLengthMm=28f,ApertureFStop=4.0f,FocusDistanceMeters=6.5f,DurationSeconds=3.5f,
                SubjectScreenX=0.50f,SubjectScreenY=0.333f,HandheldShakeAmount=0.14f
            },
            "dialogue" or "ots" or "肩越し"=>new DccCinematicCameraRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"DialogueOverShoulder":Name,
                RailKind=DccCameraRailKind.DialogueOverShoulder,
                FocalLengthMm=85f,ApertureFStop=1.8f,FocusDistanceMeters=2.4f,DurationSeconds=4.0f,
                SubjectScreenX=0.667f,SubjectScreenY=0.333f,HandheldShakeAmount=0.04f
            },
            "dolly" or "panoramic" or "ドリー"=>new DccCinematicCameraRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"PanoramicDolly":Name,
                RailKind=DccCameraRailKind.PanoramicDolly,
                FocalLengthMm=35f,ApertureFStop=5.6f,FocusDistanceMeters=12.0f,DurationSeconds=5.0f,
                SubjectScreenX=0.333f,SubjectScreenY=0.333f,HandheldShakeAmount=0.02f
            },
            _=>new DccCinematicCameraRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"HeroRevealOrbit":Name,
                RailKind=DccCameraRailKind.HeroRevealOrbit,
                FocalLengthMm=50f,ApertureFStop=2.8f,FocusDistanceMeters=4.2f,DurationSeconds=4.0f,
                SubjectScreenX=0.333f,SubjectScreenY=0.36f,HandheldShakeAmount=0.06f
            }
        };
    }
}

public sealed record DccCameraRailPoint(float TimeSeconds,Vector3 Position,Vector3 LookAt,float VerticalFovDegrees,float BokehBlurStrength);

public sealed record DccCinematicCameraEvaluation(
    IReadOnlyList<DccCameraRailPoint> RailPoints,
    float VerticalFovDegrees,
    float BokehBlurStrength,
    float RuleOfThirdsScore,
    bool FramingPassed,
    string Summary);

/// <summary>
/// カメラレール軌道補間・焦点距離→画角変換・被写界深度ボケ量・三分割構図スコア算出エンジン。
/// </summary>
public static class DccCinematicCameraEngine{
    public static DccCinematicCameraEvaluation Evaluate(DccCinematicCameraRecipe Recipe,int Samples=16){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Count=Math.Clamp(Samples,4,64);
        var Focal=Math.Clamp(Recipe.FocalLengthMm,16f,200f);
        var FStop=Math.Clamp(Recipe.ApertureFStop,1.2f,16f);
        // 35mm フルサイズセンサー縦 24mm 基準の垂直画角
        var FovDeg=2f*MathF.Atan(12f/Focal)*(180f/MathF.PI);
        var Bokeh=Math.Clamp((Focal/50f)*(2.8f/FStop)*(3.5f/Math.Max(0.8f,Recipe.FocusDistanceMeters)),0.05f,1.0f);

        var Points=new List<DccCameraRailPoint>(Count);
        for(var I=0;I<Count;I++){
            var T=Count==1?0f:I/(float)(Count-1);
            var Time=T*Recipe.DurationSeconds;
            Vector3 Pos;
            Vector3 Target;
            switch(Recipe.RailKind){
                case DccCameraRailKind.BossLowAngleCrane:
                    Pos=new Vector3(float.Lerp(-1.5f,1.5f,T),float.Lerp(0.65f,3.4f,T),float.Lerp(6.2f,4.8f,T));
                    Target=new Vector3(0f,2.2f,0f);
                    break;
                case DccCameraRailKind.DialogueOverShoulder:
                    Pos=new Vector3(float.Lerp(-1.1f,-0.8f,T),1.55f,float.Lerp(2.3f,1.95f,T));
                    Target=new Vector3(0.25f,1.50f,0f);
                    break;
                case DccCameraRailKind.PanoramicDolly:
                    Pos=new Vector3(float.Lerp(-6.0f,6.0f,T),2.8f,8.0f);
                    Target=new Vector3(float.Lerp(-2.0f,2.0f,T),1.2f,0f);
                    break;
                default: // HeroRevealOrbit
                    var Ang=float.Lerp(-0.9f,0.9f,T);
                    Pos=new Vector3(MathF.Sin(Ang)*4.2f,1.65f+MathF.Sin(T*MathF.PI)*0.35f,MathF.Cos(Ang)*4.2f);
                    Target=new Vector3(0f,1.25f,0f);
                    break;
            }
            // 壁・地面めり込み防止ガード
            if(Pos.Y<Recipe.CollisionGuardRadiusMeters){
                Pos=Pos with{Y=Recipe.CollisionGuardRadiusMeters};
            }
            Points.Add(new(Time,Pos,Target,FovDeg,Bokeh));
        }

        // 三分割構図（1/3 または 2/3 交点への近さ）スコア 0..1
        var DistX=Math.Min(MathF.Abs(Recipe.SubjectScreenX-1f/3f),MathF.Abs(Recipe.SubjectScreenX-2f/3f));
        var DistY=Math.Min(MathF.Abs(Recipe.SubjectScreenY-1f/3f),MathF.Abs(Recipe.SubjectScreenY-2f/3f));
        var Score=Math.Clamp(1f-(DistX+DistY)*2.2f,0f,1f);
        var Passed=Score>=0.65f;
        var Summary=$"シネマカメラ「{Recipe.Name}」({Recipe.RailKind}) · {Focal:0}mm (FOV {FovDeg:0.0}°) / F{FStop:0.0} (ボケ {Bokeh*100f:0}%) / 三分割スコア {Score*100f:0}% ({(Passed?"好構図":"構図調整推奨")})";
        return new DccCinematicCameraEvaluation(Points,FovDeg,Bokeh,Score,Passed,Summary);
    }
}
