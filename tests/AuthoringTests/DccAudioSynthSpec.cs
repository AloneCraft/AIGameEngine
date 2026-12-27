using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccAudioSynthSpec {
    [Fact,Trait("Category","Unit")]public void Render_IsSampleExactDeterministicAndPassesAiEarLoopChecks(){
        var Patch=new DccAudioPatch(
            Wave:DccWaveKind.Triangle,
            FrequencyHz:220f,
            AttackSeconds:0.01f,
            DecaySeconds:0.05f,
            SustainLevel:0.7f,
            ReleaseSeconds:0.08f,
            LowPassHz:4000f,
            Loop:true,
            Seed:77u);
        var First=DccAudioSynthEngine.Render(Patch,Seconds:0.5f);
        var Second=DccAudioSynthEngine.Render(Patch,Seconds:0.5f);
        Assert.Equal(24000,First.Length);
        Assert.Equal(First,Second);
        var Ear=DccAiEarInspector.Inspect(First,DccAudioSynthEngine.DefaultSampleRate,ExpectLoop:true);
        Assert.True(Ear.Passed,$"Peak={Ear.PeakAmplitude}, Clip={Ear.HasClipping}, Seam={Ear.LoopSeamDelta}, Silence={Ear.LeadingSilenceMs}");
        Assert.False(Ear.HasClipping);
        Assert.True(Ear.LoopSeamDelta<0.05f);
        Assert.True(Ear.LeadingSilenceMs<20.0);
    }

    [Fact,Trait("Category","Unit")]public void RenderImpact_RespondsToPhysicsMaterialAndImpactSpeed(){
        var WoodSoft=DccAudioSynthEngine.RenderImpact("Wood",ImpactSpeedMetersPerSec:1.0f,Seed:5u);
        var WoodHard=DccAudioSynthEngine.RenderImpact("Wood",ImpactSpeedMetersPerSec:8.0f,Seed:5u);
        var MetalHard=DccAudioSynthEngine.RenderImpact("Metal",ImpactSpeedMetersPerSec:8.0f,Seed:5u);
        var SoftPeak=DccAiEarInspector.Inspect(WoodSoft,DccAudioSynthEngine.DefaultSampleRate,ExpectLoop:false).PeakAmplitude;
        var HardPeak=DccAiEarInspector.Inspect(WoodHard,DccAudioSynthEngine.DefaultSampleRate,ExpectLoop:false).PeakAmplitude;
        Assert.True(HardPeak>SoftPeak*1.5f);
        //WoodとMetalで明確に異なる波形特性になる
        Assert.False(WoodHard.AsSpan().SequenceEqual(MetalHard));
    }

    [Fact,Trait("Category","Unit")]public void AiEarInspector_DetectsClippingAndLoopSeamClick(){
        var Broken=new float[4800];
        Broken[0]=-0.8f;
        Broken[^1]=0.9f;
        Broken[100]=1.4f;
        var Report=DccAiEarInspector.Inspect(Broken,48000,ExpectLoop:true);
        Assert.False(Report.Passed);
        Assert.True(Report.HasClipping);
        Assert.True(Report.LoopSeamDelta>1.0f);
    }
}
