using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

public sealed class DccUiLookFeelTests{
    [Theory]
    [InlineData(DccUiPreset.TitleScreen)]
    [InlineData(DccUiPreset.ActionHud)]
    [InlineData(DccUiPreset.DialogueWindow)]
    [InlineData(DccUiPreset.InventoryMenu)]
    public void UiHudExportsValidCgeUiSchemasPassesSafeAreaAndAiEar(DccUiPreset Preset){
        var Recipe=DccUiHudRecipe.CreatePreset(Preset);
        var Restored=DccUiHudRecipe.ReadJson(Recipe.ToJson());
        Assert.Equal(Recipe.Name,Restored.Name);

        var UiJson=DccUiHudEngine.ExportCgeUiJson(Restored);
        var ThemeJson=DccUiHudEngine.ExportCgeUiThemeJson(Restored);
        Assert.Contains("\"schema\": \"cge-ui/1\"",UiJson);
        Assert.Contains("\"schema\": \"cge-ui-theme/2\"",ThemeJson);

        Assert.True(DccUiHudEngine.AuditSafeArea(Restored,IsPortrait:false).Passed);
        var Sounds=DccUiHudEngine.SynthesizeUiSounds(Restored);
        Assert.True(Sounds.ConfirmEar.Passed);
        Assert.True(Sounds.CancelEar.Passed);

        var TempDir=Path.Combine(Path.GetTempPath(),"aige_dcc_ui_"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(TempDir);
        try{
            var Saved=DccAssetBridge.SaveUiHudAsset(TempDir,Restored,Sounds);
            Assert.EndsWith(".cgeui",Saved.RelativePath,StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(TempDir,Saved.RelativePath)));
            Assert.Equal(3,Saved.SidecarRelativePaths.Count);
        }finally{
            if(Directory.Exists(TempDir)){Directory.Delete(TempDir,recursive:true);}
        }
    }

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
