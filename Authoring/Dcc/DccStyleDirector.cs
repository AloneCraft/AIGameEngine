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
    double MaxReverbWet);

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

public static class DccStyleDirector {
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
            Violations.Add(new DccStyleViolation(Metric,Actual,Min,Max,$"{Metric} ({Actual:0.###}) is outside style guide range [{Min:0.###}, {Max:0.###}]."));
        }
    }

    private static double? ClampOptional(double? Value,double Min,double Max){
        if(!Value.HasValue){
            return null;
        }
        return Math.Clamp(Value.Value,Min,Max);
    }
}
