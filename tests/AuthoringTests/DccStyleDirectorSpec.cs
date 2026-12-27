using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccStyleDirectorSpec {
    private static DccStyleGuide CreateToonFantasyGuide()=>new(
        Name:"ToonFantasy",
        MinSaturation:0.25,
        MaxSaturation:0.75,
        MinLuminance:0.15,
        MaxLuminance:0.85,
        MinOutlineWidthMm:1.0,
        MaxOutlineWidthMm:3.0,
        MaxDetailDensityPerMeter:120.0,
        MinLoudnessLufs:-18.0,
        MaxLoudnessLufs:-12.0,
        MinReverbWet:0.10,
        MaxReverbWet:0.35);

    [Fact,Trait("Category","Unit")]public void Audit_PassesWithinGuideBounds(){
        var Guide=CreateToonFantasyGuide();
        var Matching=new DccAssetStyleMetrics(
            AssetId:"rock-toon-01",
            Domain:DccDomain.Material,
            Saturation:0.50,
            Luminance:0.45,
            OutlineWidthMm:2.0,
            DetailDensityPerMeter:80.0,
            LoudnessLufs:-14.0,
            ReverbWet:0.20);
        var Report=DccStyleDirector.Audit(Guide,Matching);
        Assert.True(Report.Passed);
        Assert.Empty(Report.Violations);
    }

    [Fact,Trait("Category","Unit")]public void Audit_DetectsOutOfBoundsVisualAndAudioMetrics(){
        var Guide=CreateToonFantasyGuide();
        var Clashing=new DccAssetStyleMetrics(
            AssetId:"photoreal-rock-99",
            Domain:DccDomain.Material,
            Saturation:0.95,
            Luminance:0.05,
            OutlineWidthMm:0.0,
            DetailDensityPerMeter:500.0,
            LoudnessLufs:-5.0,
            ReverbWet:0.80);
        var Report=DccStyleDirector.Audit(Guide,Clashing);
        Assert.False(Report.Passed);
        Assert.Equal(6,Report.Violations.Count);
        Assert.Contains(Report.Violations,static Item=>Item.Metric=="Saturation");
        Assert.Contains(Report.Violations,static Item=>Item.Metric=="DetailDensityPerMeter");
        Assert.Contains(Report.Violations,static Item=>Item.Metric=="LoudnessLufs");
    }

    [Fact,Trait("Category","Unit")]public void Harmonize_BringsClashingAssetIntoFullCompliance(){
        var Guide=CreateToonFantasyGuide();
        var Clashing=new DccAssetStyleMetrics(
            AssetId:"clashing-01",
            Domain:DccDomain.Geometry3D,
            Saturation:0.98,
            Luminance:0.95,
            OutlineWidthMm:5.5,
            DetailDensityPerMeter:420.0,
            LoudnessLufs:-24.0,
            ReverbWet:0.0);
        var Harmonized=DccStyleDirector.Harmonize(Guide,Clashing);
        var After=DccStyleDirector.Audit(Guide,Harmonized);
        Assert.True(After.Passed);
        Assert.Empty(After.Violations);
        Assert.Equal(Guide.MaxSaturation,Harmonized.Saturation!.Value,6);
        Assert.Equal(Guide.MaxDetailDensityPerMeter,Harmonized.DetailDensityPerMeter!.Value,6);
        Assert.Equal(Guide.MinLoudnessLufs,Harmonized.LoudnessLufs!.Value,6);
    }
}
