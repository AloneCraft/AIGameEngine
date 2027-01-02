using System.Globalization;
using System.Numerics;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public enum DccTimeOfDayPreset{
    Morning,
    Noon,
    Sunset,
    RainyNight
}

/// <summary>
/// #5 ルックデブ・時間帯＆天候ディレクター（線形 HDR 光・霧・雲・ブルーム・露出）の非破壊設定。
/// </summary>
public sealed class DccLookdevSettings{
    public required string Name{get;set;}
    public DccTimeOfDayPreset Preset{get;set;}=DccTimeOfDayPreset.Noon;
    public float HourOfDay{get;set;}=13.0f;
    public float SunAzimuthDegrees{get;set;}=150f;
    public float FogDensity{get;set;}=0.12f;
    public float CloudCoverage{get;set;}=0.35f;
    public float BloomIntensity{get;set;}=0.35f;
    public float ExposureEv{get;set;}=0.0f;
    public float RainIntensity{get;set;}=0.0f;

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccLookdevSettings);

    public static DccLookdevSettings ReadJson(string Json){
        var Settings=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccLookdevSettings);
        if(Settings is null||string.IsNullOrWhiteSpace(Settings.Name)){
            throw new InvalidDataException(T("天候の設定ではありません。","These are not weather settings.","No son ajustes de clima.","不是天气设置。","날씨 설정이 아닙니다."));
        }
        return Settings;
    }

    public static DccLookdevSettings CreatePreset(DccTimeOfDayPreset Preset,string? CustomName=null)=>Preset switch{
        DccTimeOfDayPreset.Morning=>new DccLookdevSettings{
            Name=CustomName??"MorningMist",
            Preset=Preset,
            HourOfDay=7.5f,
            SunAzimuthDegrees=95f,
            FogDensity=0.32f,
            CloudCoverage=0.40f,
            BloomIntensity=0.45f,
            ExposureEv=0.15f,
            RainIntensity=0.0f
        },
        DccTimeOfDayPreset.Sunset=>new DccLookdevSettings{
            Name=CustomName??"GoldenSunset",
            Preset=Preset,
            HourOfDay=17.8f,
            SunAzimuthDegrees=258f,
            FogDensity=0.28f,
            CloudCoverage=0.55f,
            BloomIntensity=0.72f,
            ExposureEv=-0.1f,
            RainIntensity=0.0f
        },
        DccTimeOfDayPreset.RainyNight=>new DccLookdevSettings{
            Name=CustomName??"RainyNight",
            Preset=Preset,
            HourOfDay=22.5f,
            SunAzimuthDegrees=310f,
            FogDensity=0.58f,
            CloudCoverage=0.88f,
            BloomIntensity=0.85f,
            ExposureEv=-0.65f,
            RainIntensity=0.85f
        },
        _=>new DccLookdevSettings{
            Name=CustomName??"ClearNoon",
            Preset=DccTimeOfDayPreset.Noon,
            HourOfDay=12.8f,
            SunAzimuthDegrees=165f,
            FogDensity=0.10f,
            CloudCoverage=0.28f,
            BloomIntensity=0.30f,
            ExposureEv=0.0f,
            RainIntensity=0.0f
        }
    };
}

public sealed record DccAtmosphereEvaluation(
    float SunElevationDegrees,
    float SunIntensity,
    Vector3 SunLinearRgb,
    Vector3 SkyZenithLinearRgb,
    Vector3 SkyHorizonLinearRgb,
    DccRgba8 SunSrgb,
    DccRgba8 SkyZenithSrgb,
    DccRgba8 SkyHorizonSrgb);

public static class DccLookdevDirector{
    /// <summary>
    /// 時刻・天候パラメータから線形 HDR 光源・空色を計算し、表示境界でのみ ACES 近似フィルムトーンマップ＋sRGB 変換を行う。
    /// </summary>
    public static DccAtmosphereEvaluation EvaluateAtmosphere(DccLookdevSettings Settings){
        ArgumentNullException.ThrowIfNull(Settings);
        var Hour=Math.Clamp(Settings.HourOfDay,0f,24f);
        var DayAngle=(Hour-6f)/12f*MathF.PI;
        var ElevationDeg=MathF.Sin(DayAngle)*72f;
        var DayFactor=Math.Clamp((ElevationDeg+6f)/56f,0f,1f);
        var TwilightFactor=MathF.Exp(-MathF.Pow((ElevationDeg-4f)/10f,2f));
        var RainAtten=1f-Math.Clamp(Settings.RainIntensity,0f,1f)*0.55f;

        var SunIntensity=(0.18f+DayFactor*2.4f)*RainAtten;
        var SunLinear=Vector3.Lerp(
            new Vector3(0.35f,0.48f,0.95f),
            new Vector3(1.15f,1.05f,0.92f),
            DayFactor);
        SunLinear=Vector3.Lerp(SunLinear,new Vector3(2.4f,0.78f,0.28f),TwilightFactor*0.85f)*SunIntensity;

        var ZenithLinear=Vector3.Lerp(new Vector3(0.02f,0.03f,0.08f),new Vector3(0.14f,0.34f,0.85f),DayFactor)*RainAtten;
        var HorizonLinear=Vector3.Lerp(new Vector3(0.05f,0.07f,0.14f),new Vector3(0.62f,0.76f,0.96f),DayFactor)*RainAtten;
        HorizonLinear=Vector3.Lerp(HorizonLinear,new Vector3(1.45f,0.52f,0.24f),TwilightFactor*0.8f);

        var FogTint=new Vector3(0.45f,0.50f,0.58f)*(0.25f+DayFactor*0.75f);
        HorizonLinear=Vector3.Lerp(HorizonLinear,FogTint,Math.Clamp(Settings.FogDensity,0f,1f)*0.65f);

        var ExposureScale=MathF.Pow(2f,Math.Clamp(Settings.ExposureEv,-3f,3f));
        return new DccAtmosphereEvaluation(
            ElevationDeg,
            SunIntensity,
            SunLinear,
            ZenithLinear,
            HorizonLinear,
            LinearHdrToSrgb(SunLinear*ExposureScale),
            LinearHdrToSrgb(ZenithLinear*ExposureScale),
            LinearHdrToSrgb(HorizonLinear*ExposureScale));
    }

    public static DccRgba8 LinearHdrToSrgb(Vector3 LinearHdr){
        static byte ToChannel(float X){
            var V=MathF.Max(0f,X);
            // ACES 近似フィルムトーンマップ
            var Mapped=(V*(2.51f*V+0.03f))/(V*(2.43f*V+0.59f)+0.14f);
            var Srgb=MathF.Pow(Math.Clamp(Mapped,0f,1f),1f/2.2f);
            return (byte)Math.Clamp((int)MathF.Round(Srgb*255f),0,255);
        }
        return new DccRgba8(ToChannel(LinearHdr.X),ToChannel(LinearHdr.Y),ToChannel(LinearHdr.Z),255);
    }

    public static Dictionary<string,string> ToHistoryParameters(DccLookdevSettings Settings)=>new(StringComparer.Ordinal){
        ["SettingsJson"]=Settings.ToJson(),
        ["Preset"]=Settings.Preset.ToString(),
        ["Hour"]=Settings.HourOfDay.ToString("0.0",CultureInfo.InvariantCulture),
        ["Fog"]=Settings.FogDensity.ToString("0.00",CultureInfo.InvariantCulture),
        ["Clouds"]=Settings.CloudCoverage.ToString("0.00",CultureInfo.InvariantCulture),
        ["Bloom"]=Settings.BloomIntensity.ToString("0.00",CultureInfo.InvariantCulture),
        ["ExposureEv"]=Settings.ExposureEv.ToString("0.00",CultureInfo.InvariantCulture),
        ["Rain"]=Settings.RainIntensity.ToString("0.00",CultureInfo.InvariantCulture)
    };
}
