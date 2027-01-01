using System.Numerics;
using System.Text.Json.Nodes;
using AIGameEngine.Rendering;
using AIGameEngine.Studio;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>ルックデブの設定を、シーンの標準の部品（太陽・空・霧・雲・露出）と雨に直す。</summary>
public static class DccLookdevScene{
    public const string RainNode="LookdevRain";
    /// <summary>雨の強さ 1 のときの、雨粒の数。</summary>
    private const int MostDrops=9000;
    /// <summary>この強さより弱い雨は、降っていないとみなす。</summary>
    internal const float LeastRain=0.02f;

    public static (string Text,string Id) Place(Document Doc,DccLookdevSettings Settings){
        ArgumentNullException.ThrowIfNull(Settings);
        var (Text,Id)=SceneEditing.SetEnvironment(Doc,Environment(Settings));
        var Changed=Doc with{Text=Text};
        if(Settings.RainIntensity<LeastRain){return (SceneEditing.RemovePlaced(Changed,RainNode,DccLookdevRain.Type),Id);}
        var Rain=SceneEditing.GeneratedComponent(DccLookdevRain.Type,new JsonObject{["Count"]=(int)(MostDrops*Math.Clamp(Settings.RainIntensity,0f,1f))});
        return (SceneEditing.PlaceNode(Changed,new(RainNode,[SceneEditing.TransformComponent(0,0,0),Rain],[])).Text,Id);
    }

    public static SceneEnvironment Environment(DccLookdevSettings Settings)=>new(){
        Sun=Sun(Settings),
        FogDensity=Fog(Settings.FogDensity),
        CloudCoverage=Cloud(Settings.CloudCoverage),
        BloomIntensity=Math.Max(0,Settings.BloomIntensity),
        ExposureEv=Settings.ExposureEv
    };

    /// <summary>タイムラインの時刻・霧・露出のキーを、シーンの変更に直す。キーがない所は null で、シーンの値を残す。1 つもなければ null。</summary>
    public static SceneEnvironment? Timeline(IReadOnlyDictionary<string,double> Values){
        ArgumentNullException.ThrowIfNull(Values);
        float? Read(string Name)=>Values.TryGetValue(Name,out var Found)?(float)Found:null;
        var (Hour,Density,Ev)=(Read("Sky.Hour"),Read("Fog.Density"),Read("Exposure.Ev"));
        if(Hour==null&&Density==null&&Ev==null){return null;}
        SceneSun? Light=null;
        if(Hour is {} At){
            // 方角のキーがなければ、6 時に東（R）、12 時に南、18 時に西から照らす。
            Light=Sun(new DccLookdevSettings{Name="Timeline",HourOfDay=At,SunAzimuthDegrees=Read("Sun.Azimuth")??At*15f});
            if(Read("Sun.Intensity") is {} Strength){Light=Light with{Illuminance=Math.Max(0,Strength)*LuxPerIntensity};}
        }
        return new(){Sun=Light,FogDensity=Density is {} Thick?Fog(Thick):null,ExposureEv=Ev};
    }

    /// <summary>時刻のキーから求めた、見本の絵の空。キーがなければ null。</summary>
    internal static (Vector3 TowardSun,Vector3 SunTint,float SunIntensity,Vector3 Horizon,Vector3 Zenith)? Sky(IReadOnlyDictionary<string,double> Values){
        if(Timeline(Values)?.Sun is not {} Light){return null;}
        var Look=DccLookdevDirector.EvaluateAtmosphere(new(){Name="Timeline",HourOfDay=(float)Values["Sky.Hour"],FogDensity=0});
        var (Turn,Rise)=(Light.AzimuthDegrees*MathF.PI/180,Light.ElevationDegrees*MathF.PI/180);
        return (new(MathF.Sin(Turn)*MathF.Cos(Rise),MathF.Sin(Rise),MathF.Cos(Turn)*MathF.Cos(Rise)),
            Look.SunLinearRgb/MathF.Max(Look.SunIntensity,1e-3f),Look.SunIntensity,Look.SkyHorizonLinearRgb,Look.SkyZenithLinearRgb);
    }

    /// <summary>編集画面の軽い表示に使う光だけを、シーンの文から読む。モデルは読まない。</summary>
    /// <param name="SunChanged">太陽を替えた。軽い表示の空はいつも昼の明るさで出るので、太陽に合わせて明るさと色を直す。</param>
    internal static ScenePreviewGeometry Lights(string Text,bool SunChanged,CancellationToken Token){
        var Read=ScenePreviewGeometry.Read(Text,static _=>null,Token);
        if(!SunChanged||Read.AtmosphereRadiance is not {} Sky){return Read;}
        var Sun=Read.SunRadiance*AtmosphereTransmittance.Evaluate(SkyAtmosphereSettings.Earth,0,Read.TowardLight);
        var Bright=Math.Max(0.01f,Vector3.Dot(Sun,new(0.2126f,0.7152f,0.0722f))/DaySun)*DayExposure/Read.Exposure;
        return Read with{SunRadiance=Sun,SkyRadiance=Read.SkyRadiance*Bright,AtmosphereRadiance=Sky*Bright};
    }
    /// <summary>よく晴れた昼の、軽い表示での太陽の光と、標準の露出（補正 1）の倍率。</summary>
    private const float DaySun=1.9f;
    private const float DayExposure=2f;

    /// <summary>太陽の強さ 1 の照度（lux）。露出 EV 0 の白が 1.2 なので、この値で強さ 1 がほぼ白になる。</summary>
    private const float LuxPerIntensity=1.2f;

    /// <summary>月の光の色と、夜の明るさの下限（太陽の強さ）。画面で形が見える暗さにする。</summary>
    private static readonly Vector3 MoonColor=new(0.45f,0.6f,1f);
    private const float LeastMoon=0.7f;

    private static SceneSun Sun(DccLookdevSettings Settings){
        var Look=DccLookdevDirector.EvaluateAtmosphere(Settings);
        var Elevation=Look.SunElevationDegrees;
        if(Elevation<-6f){
            // 太陽が沈んだ後は、反対側の高さに月がある。空の明るさは光の高さで決まるので、月は低くしすぎない。
            return new(Settings.SunAzimuthDegrees,Math.Max(-Elevation,20f),MoonColor,Math.Max(Look.SunIntensity,LeastMoon)*LuxPerIntensity);
        }
        Elevation=Math.Max(Elevation,2f);
        // 低い太陽の光は、標準の空が赤く弱める。色は空に任せ、弱まる分だけ先に強くしておく。
        var Radians=Elevation*MathF.PI/180;
        var Left=AtmosphereTransmittance.Evaluate(SkyAtmosphereSettings.Earth,0,new(0,MathF.Sin(Radians),MathF.Cos(Radians)));
        var Boost=1/Math.Max(0.1f,Vector3.Dot(Left,new(0.2126f,0.7152f,0.0722f)))*(1+2.5f*MathF.Exp(-Elevation/10));
        return new(Settings.SunAzimuthDegrees,Elevation,new(1f,0.97f,0.92f),Look.SunIntensity*LuxPerIntensity*Boost);
    }
    /// <summary>つまみの 0〜1 を、標準の霧の濃さ（標準は 0.02）に直す。薄い所を細かく選べるように、2 乗で増やす。</summary>
    internal static float Fog(float Amount)=>0.25f*Math.Clamp(Amount,0f,1f)*Math.Clamp(Amount,0f,1f);
    /// <summary>つまみの 0〜1 を、標準の雲の覆い方（0 で約半分）に直す。0 では雲を出さない。</summary>
    private static float Cloud(float Amount)=>Amount<0.02f?-1f:-0.6f+Math.Clamp(Amount,0f,1f);
}
