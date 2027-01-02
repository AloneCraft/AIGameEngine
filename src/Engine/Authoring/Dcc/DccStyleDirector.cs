using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring.Dcc;

public sealed record DccStyleGuide(
    string Name,
    double MinSaturation,
    double MaxSaturation,
    double MinLuminance,
    double MaxLuminance,
    double MinOutlineWidthMm,
    double MaxOutlineWidthMm,
    double MaxDetailDensityPerMeter,
    double MinLoudnessLufs,
    double MaxLoudnessLufs,
    double MinReverbWet,
    double MaxReverbWet){
    /// <summary>自分の基準を作る前に使う、よくある範囲。このゲームに合うとは限らない。</summary>
    public static DccStyleGuide Common=>new(T("よくある範囲","Typical range","Rango habitual","常见范围","일반적인 범위"),0.15,0.78,0.15,0.85,1.0,4.0,250.0,-24.0,-12.0,0.0,0.45);

    /// <summary>下限が上限を越えていれば断る。</summary>
    public void Validate(){
        if(this.MinSaturation>this.MaxSaturation||this.MinLuminance>this.MaxLuminance||this.MinOutlineWidthMm>this.MaxOutlineWidthMm||this.MinLoudnessLufs>this.MaxLoudnessLufs||this.MinReverbWet>this.MaxReverbWet){
            throw new InvalidOperationException(T("基準の下限が、上限より大きくなっています。","The lower limit of the guide is greater than the upper limit.","El límite inferior de la guía es mayor que el superior.","基准的下限大于上限。","기준의 하한이 상한보다 큽니다."));
        }
    }
}

public sealed record DccAssetStyleMetrics(
    string AssetId,
    DccDomain Domain,
    double? Saturation=null,
    double? Luminance=null,
    double? OutlineWidthMm=null,
    double? DetailDensityPerMeter=null,
    double? LoudnessLufs=null,
    double? ReverbWet=null);

public sealed record DccStyleViolation(string Metric,double Actual,double MinAllowed,double MaxAllowed,string Message);

public sealed record DccStyleAuditReport(string AssetId,bool Passed,IReadOnlyList<DccStyleViolation> Violations);

public static class DccStyleDirector{
    public static DccStyleAuditReport Audit(DccStyleGuide Guide,DccAssetStyleMetrics Metrics){
        ArgumentNullException.ThrowIfNull(Guide);
        ArgumentNullException.ThrowIfNull(Metrics);
        var Violations=new List<DccStyleViolation>();
        CheckRange(Violations,"Saturation",Metrics.Saturation,Guide.MinSaturation,Guide.MaxSaturation);
        CheckRange(Violations,"Luminance",Metrics.Luminance,Guide.MinLuminance,Guide.MaxLuminance);
        CheckRange(Violations,"OutlineWidthMm",Metrics.OutlineWidthMm,Guide.MinOutlineWidthMm,Guide.MaxOutlineWidthMm);
        CheckRange(Violations,"DetailDensityPerMeter",Metrics.DetailDensityPerMeter,0.0,Guide.MaxDetailDensityPerMeter);
        CheckRange(Violations,"LoudnessLufs",Metrics.LoudnessLufs,Guide.MinLoudnessLufs,Guide.MaxLoudnessLufs);
        CheckRange(Violations,"ReverbWet",Metrics.ReverbWet,Guide.MinReverbWet,Guide.MaxReverbWet);
        return new DccStyleAuditReport(Metrics.AssetId,Violations.Count==0,Violations);
    }

    public static DccAssetStyleMetrics Harmonize(DccStyleGuide Guide,DccAssetStyleMetrics Metrics){
        ArgumentNullException.ThrowIfNull(Guide);
        ArgumentNullException.ThrowIfNull(Metrics);
        return Metrics with{
            Saturation=ClampOptional(Metrics.Saturation,Guide.MinSaturation,Guide.MaxSaturation),
            Luminance=ClampOptional(Metrics.Luminance,Guide.MinLuminance,Guide.MaxLuminance),
            OutlineWidthMm=ClampOptional(Metrics.OutlineWidthMm,Guide.MinOutlineWidthMm,Guide.MaxOutlineWidthMm),
            DetailDensityPerMeter=ClampOptional(Metrics.DetailDensityPerMeter,0.0,Guide.MaxDetailDensityPerMeter),
            LoudnessLufs=ClampOptional(Metrics.LoudnessLufs,Guide.MinLoudnessLufs,Guide.MaxLoudnessLufs),
            ReverbWet=ClampOptional(Metrics.ReverbWet,Guide.MinReverbWet,Guide.MaxReverbWet)
        };
    }

    private static void CheckRange(List<DccStyleViolation> Violations,string Metric,double? Value,double Min,double Max){
        if(!Value.HasValue){
            return;
        }
        var Actual=Value.Value;
        if(Actual<Min||Actual>Max){
            Violations.Add(new DccStyleViolation(Metric,Actual,Min,Max,T($"{Describe(Metric)} {Actual:0.##} が、基準の {Min:0.##}～{Max:0.##} を{(Actual<Min?T("下回ります","is below","está por debajo de","低于","보다 낮습니다"):T("上回ります","is above","está por encima de","高于","보다 높습니다"))}。",$"{Describe(Metric)} {Actual:0.##} {(Actual<Min?T("下回ります","is below","está por debajo de","低于","보다 낮습니다"):T("上回ります","is above","está por encima de","高于","보다 높습니다"))} the guide range {Min:0.##}–{Max:0.##}.",$"{Describe(Metric)}: {Actual:0.##} {(Actual<Min?T("下回ります","is below","está por debajo de","低于","보다 낮습니다"):T("上回ります","is above","está por encima de","高于","보다 높습니다"))} el rango de la guía {Min:0.##}–{Max:0.##}.",$"{Describe(Metric)} 的{Actual:0.##}{(Actual<Min?T("下回ります","is below","está por debajo de","低于","보다 낮습니다"):T("上回ります","is above","está por encima de","高于","보다 높습니다"))}基准范围 {Min:0.##}～{Max:0.##}。",$"{Describe(Metric)}의 {Actual:0.##}이(가) 기준 {Min:0.##}～{Max:0.##}{(Actual<Min?T("下回ります","is below","está por debajo de","低于","보다 낮습니다"):T("上回ります","is above","está por encima de","高于","보다 높습니다"))}.")));
        }
    }

    private static string Describe(string Metric)=>Metric switch{
        "Saturation"=>T("鮮やかさ","Saturation","Saturación","鲜艳度","채도"),
        "Luminance"=>T("明るさ","Luminance","Luminosidad","亮度","밝기"),
        "OutlineWidthMm"=>T("輪郭線の太さ[mm]","Outline width [mm]","Grosor del contorno [mm]","轮廓线粗细[mm]","윤곽선 굵기[mm]"),
        "DetailDensityPerMeter"=>T("細かさ[個/m]","Detail density [per m]","Densidad de detalle [por m]","细节密度[个/m]","세밀함[개/m]"),
        "LoudnessLufs"=>T("音の大きさ[LUFS]","Loudness [LUFS]","Volumen [LUFS]","音量[LUFS]","음량[LUFS]"),
        _=>T("響きの量","Reverb amount","Cantidad de reverberación","混响量","잔향 양"),
    };

    private static double? ClampOptional(double? Value,double Min,double Max){
        if(!Value.HasValue){
            return null;
        }
        return Math.Clamp(Value.Value,Min,Max);
    }
}
