using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

public sealed class DccMotionLookdevInspireTests{
    [Fact]
    public void LocomotionPreviewBlendsStatesGroundsFeetAndTriggersMaterialFootsteps(){
        var Graph=DccLocomotionGraph.CreateDefault("KnightMotion");
        var Restored=DccLocomotionGraph.ReadJson(Graph.ToJson());
        Assert.Equal("KnightMotion",Restored.Name);

        var Session=new DccLocomotionPreviewSession(Restored);
        Session.RequestState(DccMotionStateKind.Walk);

        var SawBlend=false;
        var SawFootstep=false;
        for(var I=0;I<90;I++){
            var Step=Session.StepTick(SynthesizeAudio:true);
            Assert.True(Step.Pose.LeftFoot.Y>=0f&&Step.Pose.RightFoot.Y>=0f);
            if(Step.BlendAlpha<1f){SawBlend=true;}
            if(Step.TriggeredEvents.Any(static E=>E.StartsWith("Footstep_",StringComparison.Ordinal))){
                SawFootstep=true;
                Assert.NotNull(Step.TriggeredAudioPcm);
                Assert.True(Step.AudioReport!.Passed);
            }
        }
        Assert.True(SawBlend);
        Assert.True(SawFootstep);

        // 攻撃遷移 → Hit 通知＆自動 Idle 復帰
        Session.RequestState(DccMotionStateKind.Attack);
        var SawAttackHit=false;
        for(var I=0;I<45;I++){
            var Step=Session.StepTick(SynthesizeAudio:true);
            if(Step.TriggeredEvents.Contains("AttackHit:Metal")){SawAttackHit=true;}
        }
        Assert.True(SawAttackHit);
        Assert.Equal(DccMotionStateKind.Idle,Session.ActiveState);

        // 草・金属・石の足音合成がすべて AI 耳検査に合格すること
        foreach(var Mat in new[]{"Stone","Metal","Grass"}){
            var Pcm=DccLocomotionPreviewSession.SynthesizeFootstep(Mat,6.5f);
            var Ear=DccAiEarInspector.Inspect(Pcm,DccAudioSynthEngine.DefaultSampleRate,ExpectLoop:false);
            Assert.True(Ear.Passed,$"足音 AI 耳検査に失敗 ({Mat})");
        }
    }

    [Fact]
    public void LookdevDirectorEvaluatesHdrAtmosphereAcrossTimeOfDayAndExportsHistoryParams(){
        var Noon=DccLookdevSettings.CreatePreset(DccTimeOfDayPreset.Noon);
        var Sunset=DccLookdevSettings.CreatePreset(DccTimeOfDayPreset.Sunset);
        var Night=DccLookdevSettings.CreatePreset(DccTimeOfDayPreset.RainyNight);

        var Restored=DccLookdevSettings.ReadJson(Sunset.ToJson());
        Assert.Equal(DccTimeOfDayPreset.Sunset,Restored.Preset);

        var EvalNoon=DccLookdevDirector.EvaluateAtmosphere(Noon);
        var EvalSunset=DccLookdevDirector.EvaluateAtmosphere(Sunset);
        var EvalNight=DccLookdevDirector.EvaluateAtmosphere(Night);

        // 昼は雨夜より太陽強度が高く、夕景は赤成分が青成分より強いこと
        Assert.True(EvalNoon.SunIntensity>EvalNight.SunIntensity);
        Assert.True(EvalSunset.SunLinearRgb.X>EvalSunset.SunLinearRgb.Z);

        var Params=DccLookdevDirector.ToHistoryParameters(Sunset);
        Assert.Equal("Sunset",Params["Preset"]);
        Assert.True(Params.ContainsKey("ExposureEv"));
    }

    [Fact]
    public void InspirationBridgeExtractsPaletteStyleGuideAndCoherentAssetsFromArtwork(){
        var (Rgba,W,H)=DccInspirationExtractor.CreateSampleArtworkRgba8("FantasyForest");
        var Extracted=DccInspirationExtractor.ExtractFromRgba8("forest_concept",Rgba,W,H);

        Assert.Equal(5,Extracted.Palette.Count);
        Assert.True(Extracted.GeneratedStyleGuide.MaxSaturation>Extracted.GeneratedStyleGuide.MinSaturation);
        Assert.True(Extracted.GeneratedStyleGuide.MaxLuminance>Extracted.GeneratedStyleGuide.MinLuminance);
        Assert.Equal(3,Extracted.SuggestedMaterial.Layers.Count);
        Assert.Equal(5,Extracted.SuggestedPixelPalette.Colors.Count);
        Assert.True(Extracted.SuggestedBgmBpm is >=80 and <=160);

        // 抽出ガイドで提案材質のスタイルが調和することを確認
        var Audit=DccStyleDirector.Audit(Extracted.GeneratedStyleGuide,new DccAssetStyleMetrics(
            Extracted.SuggestedMaterial.Name,
            DccDomain.Material,
            Saturation:Extracted.AverageSaturation,
            Luminance:Extracted.AverageLuminance));
        Assert.True(Audit.Passed);

        var TempDir=Path.Combine(Path.GetTempPath(),"aige_dcc_inspire_"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(TempDir);
        try{
            var Saved=DccAssetBridge.SaveInspirationSet(TempDir,Extracted);
            Assert.Equal("Assets/Styles/forest_concept.style.json",Saved.RelativePath);
            Assert.True(File.Exists(Path.Combine(TempDir,Saved.RelativePath)));
            Assert.True(Saved.SidecarRelativePaths.Count>=4); // material.json + wgsl/hlsl/glsl
        }finally{
            if(Directory.Exists(TempDir)){Directory.Delete(TempDir,recursive:true);}
        }
    }

    [Fact]
    public void AiCommandServiceCoversFeatures2To6AndParsesNaturalPrompts(){
        var TempRoot=Path.Combine(Path.GetTempPath(),"aige_dcc_2to6_"+Guid.NewGuid().ToString("N"));
        var GamesRoot=Path.Combine(TempRoot,"Games");
        Directory.CreateDirectory(GamesRoot);
        var Dir=new DirectoryInfo(AppContext.BaseDirectory);
        while(Dir!=null&&!File.Exists(Path.Combine(Dir.FullName,"AIGameEngine.slnx"))){Dir=Dir.Parent;}
        var Workspace=new GameWorkspace(Dir!.FullName,GamesRoot,null);
        try{
            var GameName="Dcc2To6Test";
            Workspace.Create(GameName,"ThirdPerson");
            var GameDir=Workspace.GameDirectory(GameName);

            var World=DccAiCommandService.GenerateWorldTerrain(Workspace,GameName,"emerald_valley",16,PlaceInScene:true);
            Assert.True(World.ScatterCount>0&&File.Exists(Path.Combine(GameDir,World.GlbRelativePath)));

            var Dialogue=DccAiCommandService.GenerateDialogueCutscene(Workspace,GameName,"opening_talk","hero_sage");
            Assert.Equal(3,Dialogue.CameraCutCount);
            Assert.True(File.Exists(Path.Combine(GameDir,Dialogue.SequenceRelativePath)));

            var Motion=DccAiCommandService.GenerateLocomotionGraph(Workspace,GameName,"hero_motion","Grass");
            Assert.True(Motion.FootstepAiEarPassed&&File.Exists(Path.Combine(GameDir,Motion.RelativePath)));

            var Lookdev=DccAiCommandService.GenerateLookdevPreset(Workspace,GameName,"evening_sky","sunset");
            Assert.Equal("Sunset",Lookdev.Preset);
            Assert.True(File.Exists(Path.Combine(GameDir,Lookdev.RelativePath)));

            var Inspire=DccAiCommandService.ExtractInspirationStyle(Workspace,GameName,"CyberNeon");
            Assert.Equal(5,Inspire.PaletteHexes.Count);
            Assert.True(File.Exists(Path.Combine(GameDir,Inspire.StyleRelativePath)));

            // 自然言語パーサー検証
            Assert.Contains(DccAiCommandService.TryParseNaturalCommands("道と川のある草原ステージを作って"),static C=>C.Kind==DccAiCommandKind.WorldTerrain);
            Assert.Contains(DccAiCommandService.TryParseNaturalCommands("勇者と賢者の会話カットシーンを作って"),static C=>C.Kind==DccAiCommandKind.DialogueCutscene);
            Assert.Contains(DccAiCommandService.TryParseNaturalCommands("金属の足音設定でモーション遷移を作って"),static C=>C.Kind==DccAiCommandKind.LocomotionGraph&&C.Variant=="Metal");
            Assert.Contains(DccAiCommandService.TryParseNaturalCommands("雨夜のルックデブ設定を作って"),static C=>C.Kind==DccAiCommandKind.LookdevPreset&&C.Variant=="rainy");
            Assert.Contains(DccAiCommandService.TryParseNaturalCommands("サイバーコンセプト画像から世界観を抽出して"),static C=>C.Kind==DccAiCommandKind.InspirationStyle&&C.Variant=="CyberNeon");
        }finally{
            if(Directory.Exists(TempRoot)){Directory.Delete(TempRoot,recursive:true);}
        }
    }
}
