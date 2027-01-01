using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

public sealed class DccUiLookFeelTests{
    [Fact]
    public void CharacterLookSimulatesSpringChainsAndMapsDialogueEmotion(){
        var Look=DccCharacterLookRecipe.CreateDefault("HeroineLook");
        var Restored=DccCharacterLookRecipe.ReadJson(Look.ToJson());
        Assert.Equal(3,Restored.SpringChains.Count);

        var Expr=DccCharacterLookSimulator.MapDialogueEmotionToExpression(DccDialogueEmotion.Joy,0.75f);
        Assert.True(Expr.Joy>0.8f&&MathF.Abs(Expr.MouthOpen-0.75f)<1e-4f);

        var Frames=DccCharacterLookSimulator.SimulateSpringChains(Restored,new Vector3(0f,0f,4.0f),FrameCount:30);
        Assert.Equal(3*30,Frames.Count);
        Assert.All(Frames,static F=>Assert.True(F.Points.Count>=4));
    }

    [Fact]
    public void GameFeelSimulatesHitstopShakeSlowMotionAndPassesAiEar(){
        var Feel=DccGameFeelRecipe.CreatePreset(DccGameFeelPreset.BossImpact,"boss_slam");
        var Restored=DccGameFeelRecipe.ReadJson(Feel.ToJson());
        var Frames=DccGameFeelSimulator.Simulate(Restored,FrameCount:60);

        Assert.Equal(60,Frames.Count);
        Assert.True(Frames[0].InHitstop&&Frames[0].TimeScale==0f);
        Assert.True(Frames[Restored.HitstopFrames+1].TimeScale<1f);
        Assert.Equal(1.0f,Frames[^1].TimeScale);

        var Audio=DccGameFeelSimulator.SynthesizeHitAudio(Restored);
        Assert.True(Audio.AiEarReport.Passed);
    }
}
