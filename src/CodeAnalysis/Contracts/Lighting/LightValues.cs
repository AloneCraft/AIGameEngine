using System;
using AIGameEngine.Contracts;
namespace AIGameEngine.Lighting;
/// <summary>レンダリングとアセット作成に依存しない、物理ライト量の共通検証。</summary>
public static class LightValueValidation{
    public static bool Finite(float Value)=>!float.IsNaN(Value)&&!float.IsInfinity(Value);
    public static bool NonNegative(float Value)=>Finite(Value)&&Value>=0f;
    public static bool Positive(float Value)=>Finite(Value)&&Value>0f;
    public static void Require(bool Valid,string Parameter){
        if(!Valid){throw new ArgumentOutOfRangeException(Parameter,"The physical light value is outside its finite valid range.");}
    }
}
/// <summary>ルーメン単位で検証済みのLuminousFlux。</summary>
/// <name ja="光束" en="Luminous flux" es="Flujo luminoso" zh="光通量" ko="광속"/>
public readonly struct LuminousFlux:IEquatable<LuminousFlux>{
    public LuminousFlux(float Lumens){
        LightValueValidation.Require(LightValueValidation.NonNegative(Lumens),nameof(Lumens));
        this.Lumens=Lumens;
    }
    /// <name ja="ルーメン" en="Lumens" es="Lúmenes" zh="流明" ko="루멘"/>
    public float Lumens{get;}
    public bool IsValid=>LightValueValidation.NonNegative(this.Lumens);
    public bool Equals(LuminousFlux Other)=>this.Lumens.Equals(Other.Lumens);
    public override bool Equals(object? Other)=>Other is LuminousFlux Value&&this.Equals(Value);
    public override int GetHashCode()=>this.Lumens.GetHashCode();
    public static bool operator ==(LuminousFlux Left,LuminousFlux Right)=>Left.Equals(Right);
    public static bool operator !=(LuminousFlux Left,LuminousFlux Right)=>!Left.Equals(Right);
}
/// <summary>ルクス単位で検証済みのIlluminance。</summary>
/// <name ja="照度" en="Illuminance" es="Iluminancia" zh="照度" ko="조도"/>
public readonly struct Illuminance:IEquatable<Illuminance>{
    public Illuminance(float Lux){
        LightValueValidation.Require(LightValueValidation.NonNegative(Lux),nameof(Lux));
        this.Lux=Lux;
    }
    /// <name ja="ルクス" en="Lux" es="Lux" zh="勒克斯" ko="럭스"/>
    public float Lux{get;}
    public bool IsValid=>LightValueValidation.NonNegative(this.Lux);
    public bool Equals(Illuminance Other)=>this.Lux.Equals(Other.Lux);
    public override bool Equals(object? Other)=>Other is Illuminance Value&&this.Equals(Value);
    public override int GetHashCode()=>this.Lux.GetHashCode();
    public static bool operator ==(Illuminance Left,Illuminance Right)=>Left.Equals(Right);
    public static bool operator !=(Illuminance Left,Illuminance Right)=>!Left.Equals(Right);
}
/// <summary>ニト単位で検証済みのLuminance。</summary>
/// <name ja="輝度" en="Luminance" es="Luminancia" zh="亮度" ko="휘도"/>
public readonly struct Luminance:IEquatable<Luminance>{
    public Luminance(float Nits){
        LightValueValidation.Require(LightValueValidation.NonNegative(Nits),nameof(Nits));
        this.Nits=Nits;
    }
    /// <name ja="ニト" en="Nits" es="Nits" zh="尼特" ko="니트"/>
    public float Nits{get;}
    public bool IsValid=>LightValueValidation.NonNegative(this.Nits);
    public bool Equals(Luminance Other)=>this.Nits.Equals(Other.Nits);
    public override bool Equals(object? Other)=>Other is Luminance Value&&this.Equals(Value);
    public override int GetHashCode()=>this.Nits.GetHashCode();
    public static bool operator ==(Luminance Left,Luminance Right)=>Left.Equals(Right);
    public static bool operator !=(Luminance Left,Luminance Right)=>!Left.Equals(Right);
}
/// <summary>カンデラ単位で検証済みのLuminousIntensity。</summary>
public readonly struct LuminousIntensity:IEquatable<LuminousIntensity>{
    public LuminousIntensity(float Candela){
        LightValueValidation.Require(LightValueValidation.NonNegative(Candela),nameof(Candela));
        this.Candela=Candela;
    }
    public float Candela{get;}
    public bool IsValid=>LightValueValidation.NonNegative(this.Candela);
    public bool Equals(LuminousIntensity Other)=>this.Candela.Equals(Other.Candela);
    public override bool Equals(object? Other)=>Other is LuminousIntensity Value&&this.Equals(Value);
    public override int GetHashCode()=>this.Candela.GetHashCode();
    public static bool operator ==(LuminousIntensity Left,LuminousIntensity Right)=>Left.Equals(Right);
    public static bool operator !=(LuminousIntensity Left,LuminousIntensity Right)=>!Left.Equals(Right);
}
/// <summary>メートル単位で検証済みのLightRange。</summary>
/// <name ja="光の届く距離" en="Light range" es="Alcance de la luz" zh="光照范围" ko="라이트 범위"/>
public readonly struct LightRange:IEquatable<LightRange>{
    public LightRange(float Meters){
        LightValueValidation.Require(LightValueValidation.Positive(Meters),nameof(Meters));
        this.Meters=Meters;
    }
    /// <name ja="メートル" en="Meters" es="Metros" zh="米" ko="미터"/>
    public float Meters{get;}
    public bool IsValid=>LightValueValidation.Positive(this.Meters);
    public bool Equals(LightRange Other)=>this.Meters.Equals(Other.Meters);
    public override bool Equals(object? Other)=>Other is LightRange Value&&this.Equals(Value);
    public override int GetHashCode()=>this.Meters.GetHashCode();
    public static bool operator ==(LightRange Left,LightRange Right)=>Left.Equals(Right);
    public static bool operator !=(LightRange Left,LightRange Right)=>!Left.Equals(Right);
}
/// <summary>メートル単位で検証済みのShadowBias。</summary>
/// <name ja="影のバイアス" en="Shadow bias" es="Sesgo de sombra" zh="阴影偏移" ko="섀도 바이어스"/>
public readonly struct ShadowBias:IEquatable<ShadowBias>{
    public ShadowBias(float Meters){
        LightValueValidation.Require(LightValueValidation.NonNegative(Meters),nameof(Meters));
        this.Meters=Meters;
    }
    /// <name ja="メートル" en="Meters" es="Metros" zh="米" ko="미터"/>
    public float Meters{get;}
    public bool IsValid=>LightValueValidation.NonNegative(this.Meters);
    public bool Equals(ShadowBias Other)=>this.Meters.Equals(Other.Meters);
    public override bool Equals(object? Other)=>Other is ShadowBias Value&&this.Equals(Value);
    public override int GetHashCode()=>this.Meters.GetHashCode();
    public static bool operator ==(ShadowBias Left,ShadowBias Right)=>Left.Equals(Right);
    public static bool operator !=(ShadowBias Left,ShadowBias Right)=>!Left.Equals(Right);
}
/// <name ja="光の色" en="Light color" es="Color de luz" zh="光照颜色" ko="라이트 색"/>
public readonly struct LinearLightColor{
    public LinearLightColor(float R,float G,float B){
        LightValueValidation.Require(LightValueValidation.NonNegative(R),nameof(R));
        LightValueValidation.Require(LightValueValidation.NonNegative(G),nameof(G));
        LightValueValidation.Require(LightValueValidation.NonNegative(B),nameof(B));
        this.R=R;this.G=G;this.B=B;
    }
    /// <name ja="R" en="R" es="R" zh="R" ko="R"/>
    public float R{get;}
    /// <name ja="G" en="G" es="G" zh="G" ko="G"/>
    public float G{get;}
    /// <name ja="B" en="B" es="B" zh="B" ko="B"/>
    public float B{get;}
    public bool IsValid=>LightValueValidation.NonNegative(this.R)&&LightValueValidation.NonNegative(this.G)&&LightValueValidation.NonNegative(this.B);
}
/// <name ja="矩形の大きさ" en="Rectangle size" es="Tamaño del rectángulo" zh="矩形尺寸" ko="사각형 크기"/>
public readonly struct RectangleSize{
    public RectangleSize(float WidthMeters,float HeightMeters){
        LightValueValidation.Require(LightValueValidation.Positive(WidthMeters),nameof(WidthMeters));
        LightValueValidation.Require(LightValueValidation.Positive(HeightMeters),nameof(HeightMeters));
        this.WidthMeters=WidthMeters;this.HeightMeters=HeightMeters;
    }
    /// <name ja="幅" en="Width" es="Anchura" zh="宽度" ko="너비"/>
    public float WidthMeters{get;}
    /// <name ja="高さ" en="Height" es="Altura" zh="高度" ko="높이"/>
    public float HeightMeters{get;}
    public bool IsValid=>LightValueValidation.Positive(this.WidthMeters)&&LightValueValidation.Positive(this.HeightMeters);
}
/// <summary>点とスポットの光源そのものの大きさ。光の量は変えず、つやの映り込み、影の向きの境、近くの面への広がりだけを変える。既定は大きさの無い点。</summary>
/// <name ja="光源の大きさ" en="Source size" es="Tamaño de la fuente" zh="光源尺寸" ko="광원 크기"/>
public readonly struct LightSourceSize{
    /// <param name="RadiusMeters">光る球の半径。</param>
    /// <param name="SoftRadiusMeters">映り込みの縁をぼかす半径。</param>
    /// <param name="LengthMeters">光る球を、物体の上の向きに沿って引き伸ばす長さ。0 より大きいと棒の形になる。</param>
    public LightSourceSize(float RadiusMeters,float SoftRadiusMeters=0f,float LengthMeters=0f){
        LightValueValidation.Require(LightValueValidation.NonNegative(RadiusMeters),nameof(RadiusMeters));
        LightValueValidation.Require(LightValueValidation.NonNegative(SoftRadiusMeters),nameof(SoftRadiusMeters));
        LightValueValidation.Require(LightValueValidation.NonNegative(LengthMeters),nameof(LengthMeters));
        this.RadiusMeters=RadiusMeters;this.SoftRadiusMeters=SoftRadiusMeters;this.LengthMeters=LengthMeters;
    }
    /// <name ja="光源の半径" en="Source radius" es="Radio de la fuente" zh="光源半径" ko="소스 반경"/>
    public float RadiusMeters{get;}
    /// <name ja="柔らかい半径" en="Soft source radius" es="Radio suave de la fuente" zh="柔化光源半径" ko="소프트 소스 반경"/>
    public float SoftRadiusMeters{get;}
    /// <name ja="光源の長さ" en="Source length" es="Longitud de la fuente" zh="光源长度" ko="소스 길이"/>
    public float LengthMeters{get;}
    public bool IsValid=>LightValueValidation.NonNegative(this.RadiusMeters)&&LightValueValidation.NonNegative(this.SoftRadiusMeters)&&LightValueValidation.NonNegative(this.LengthMeters);
}
/// <summary>点とスポットの光が、距離で弱まる形。既定（0）は、本物の光と同じ、距離の 2 乗に反比例する弱まり方。</summary>
/// <name ja="光の減衰" en="Light falloff" es="Caída de la luz" zh="光照衰减" ko="라이트 감쇠"/>
public readonly struct LightFalloff{
    /// <param name="Power">
    /// 0 より大きいと、範囲の端まで (1−(距離÷範囲)²) のこの値乗で弱まる。光源の近くでも明るくなり過ぎない。
    /// このとき、光源のすぐ近くの照度（lx）は、光度（cd）と同じ数になる。
    /// </param>
    public LightFalloff(float Power){
        LightValueValidation.Require(LightValueValidation.NonNegative(Power),nameof(Power));
        this.Power=Power;
    }
    /// <name ja="減衰の指数" en="Falloff exponent" es="Exponente de caída" zh="衰减指数" ko="감쇠 지수"/>
    public float Power{get;}
    public bool IsValid=>LightValueValidation.NonNegative(this.Power);
}
/// <name ja="スポットの角度" en="Spot cone angles" es="Ángulos de cono" zh="聚光锥角" ko="스포트 원뿔 각도"/>
public readonly struct SpotConeAngles{
    public SpotConeAngles([Angle(AngleUnit.Degrees)]float InnerFullAngleDegrees,[Angle(AngleUnit.Degrees)]float OuterFullAngleDegrees){
        LightValueValidation.Require(LightValueValidation.Positive(OuterFullAngleDegrees)&&OuterFullAngleDegrees<=180f,nameof(OuterFullAngleDegrees));
        LightValueValidation.Require(LightValueValidation.Positive(InnerFullAngleDegrees)&&InnerFullAngleDegrees<=OuterFullAngleDegrees,nameof(InnerFullAngleDegrees));
        this.InnerFullAngleDegrees=InnerFullAngleDegrees;this.OuterFullAngleDegrees=OuterFullAngleDegrees;
    }
    /// <name ja="内側の角度" en="Inner cone angle" es="Ángulo de cono interior" zh="内锥角度" ko="내부 원뿔 각도"/>
    public float InnerFullAngleDegrees{get;}
    /// <name ja="外側の角度" en="Outer cone angle" es="Ángulo de cono exterior" zh="外锥角度" ko="외부 원뿔 각도"/>
    public float OuterFullAngleDegrees{get;}
    public bool IsValid=>LightValueValidation.Positive(this.InnerFullAngleDegrees)&&LightValueValidation.Positive(this.OuterFullAngleDegrees)&&this.InnerFullAngleDegrees<=this.OuterFullAngleDegrees&&this.OuterFullAngleDegrees<=180f;
}
public readonly struct LightShadowSettings{
    public LightShadowSettings(int Priority,ShadowBias Bias){
        LightValueValidation.Require(Bias.IsValid,nameof(Bias));
        this.Priority=Priority;this.Bias=Bias;
    }
    public int Priority{get;}
    public ShadowBias Bias{get;}
    public bool IsValid=>this.Bias.IsValid;
}
