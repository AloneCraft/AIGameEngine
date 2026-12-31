using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

public sealed class DccVfxTests{
    [Fact]
    public void VfxRecipeJsonRoundTripAndSimulationAreDeterministic(){
        var Fire=DccVfxRecipe.CreatePreset(DccVfxPreset.FireExplosion,"fire_burst");
        var Restored=DccVfxRecipe.ReadJson(Fire.ToJson());
        Assert.Equal(Fire.Name,Restored.Name);
        Assert.Equal(Fire.Kind,Restored.Kind);
        Assert.Equal(Fire.AudioMaterialTag,Restored.AudioMaterialTag);

        // 1. 60Hz パーティクル決定論シミュレーション
        var P1=DccVfxSimulation.SimulateParticles(Fire,FrameCount:45);
        var P2=DccVfxSimulation.SimulateParticles(Restored,FrameCount:45);
        Assert.Equal(45,P1.Count);
        Assert.True(P1[15].Particles.Count>0);
        Assert.Equal(P1[15].Particles.Count,P2[15].Particles.Count);
        Assert.Equal(P1[15].Particles[0].Position,P2[15].Particles[0].Position);
        Assert.All(P1[30].Particles,static P=>Assert.True(P.Position.Y>=0f));

        // 2. 破壊物理（ボンド破断＋破片飛散）
        var Stone=DccVfxRecipe.CreatePreset(DccVfxPreset.StoneShatter,"wall_break");
        var D1=DccVfxSimulation.SimulateDestruction(Stone,FrameCount:45);
        Assert.Equal(45,D1.Count);
        Assert.True(D1[^1].BrokenBondCount>0);
        Assert.All(D1[^1].Shards,static S=>Assert.True(S.Position.Y>=0f));

        // 3. 流体（Q32.32 固定小数点浅水）の決定論・非負水深・論理座標原点の検証
        var Water=DccVfxRecipe.CreatePreset(DccVfxPreset.WaterSplash,"river_splash");
        var F1=DccVfxSimulation.SimulateFluid(Water,Columns:16,FrameCount:45);
        var F2=DccVfxSimulation.SimulateFluid(Water,Columns:16,FrameCount:45);
        Assert.Equal(45,F1.Count);
        Assert.True(F1[10].MaxDepthMeters>0.0);
        Assert.Equal(F1[20].DepthQ32,F2[20].DepthQ32);
        Assert.Equal(F1[20].VelocityQ32,F2[20].VelocityQ32);
        Assert.All(F1[20].DepthQ32,static Depth=>Assert.True(Depth>=0L));
        Assert.True(F1[0].CellSizeMm>0);
    }

    [Theory]
    [InlineData(DccVfxPreset.BlueMagicFlame)]
    [InlineData(DccVfxPreset.WaterSplash)]
    [InlineData(DccVfxPreset.StoneShatter)]
    [InlineData(DccVfxPreset.MetalCrash)]
    public void VfxImpactAudioSynthesisPassesAiEarForAllMaterials(DccVfxPreset Preset){
        var Recipe=DccVfxRecipe.CreatePreset(Preset);
        var Audio=DccVfxSimulation.SynthesizeImpactAudio(Recipe);
        Assert.True(Audio.MonoPcm.Length>1000);
        Assert.Equal(DccAudioSynthEngine.DefaultSampleRate,Audio.SampleRate);
        Assert.True(Audio.AiEarReport.Passed,$"AI耳検査に失敗: {Preset} ({Audio.AiEarReport})");
    }

    [Fact]
    public void SaveVfxAssetGeneratesValidEffectCSharpAndSidecars(){
        var TempDir=Path.Combine(Path.GetTempPath(),"aige_dcc_vfx_"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(TempDir);
        try{
            var Recipe=DccVfxRecipe.CreatePreset(DccVfxPreset.BlueMagicFlame,"arcane_spark");
            var Audio=DccVfxSimulation.SynthesizeImpactAudio(Recipe);
            var Saved=DccAssetBridge.SaveVfxAsset(TempDir,Recipe,Audio.MonoPcm,Audio.SampleRate);

            Assert.Equal("Assets/Effects/arcane_spark.vfx.json",Saved.RelativePath);
            Assert.True(File.Exists(Path.Combine(TempDir,Saved.RelativePath)));
            Assert.Equal(2,Saved.SidecarRelativePaths.Count);
            var WavRel=Saved.SidecarRelativePaths[0];
            var CsRel=Saved.SidecarRelativePaths[1];
            Assert.EndsWith(".wav",WavRel,StringComparison.OrdinalIgnoreCase);
            Assert.EndsWith("Effect.cs",CsRel,StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(TempDir,WavRel)));
            Assert.True(File.Exists(Path.Combine(TempDir,CsRel)));

            // エンジンの [Effect] パーサーでエラーゼロで読めることを検証
            var Source=File.ReadAllText(Path.Combine(TempDir,CsRel));
            var Docs=EffectDocument.Read(Source);
            Assert.Single(Docs);
            Assert.False(Docs[0].HasMistakes,$"生成された [Effect] C# に構文誤りがあります:\n{Source}");
        }finally{
            if(Directory.Exists(TempDir)){Directory.Delete(TempDir,recursive:true);}
        }
    }

    [Fact]
    public void AiCommandServiceGeneratesVfxAndParsesNaturalAndBatchPrompts(){
        var TempRoot=Path.Combine(Path.GetTempPath(),"aige_dcc_vfx_ai_"+Guid.NewGuid().ToString("N"));
        var GamesRoot=Path.Combine(TempRoot,"Games");
        Directory.CreateDirectory(GamesRoot);
        var EngineRoot=FindEngineRoot();
        var Workspace=new GameWorkspace(EngineRoot,GamesRoot,null);
        try{
            var GameName="VfxAiGame";
            Workspace.Create(GameName,"ThirdPerson");
            var GameDir=Workspace.GameDirectory(GameName);

            // 1. 直接生成（魔法炎・破壊・流体）
            var Magic=DccAiCommandService.GenerateVfx(Workspace,GameName,"blue_flare","blue_magic","#3399FF",2.8f);
            Assert.Equal("Assets/Effects/blue_flare.vfx.json",Magic.RelativePath);
            Assert.True(Magic.AiEarPassed);
            Assert.True(File.Exists(Path.Combine(GameDir,Magic.RelativePath)));
            Assert.True(File.Exists(Path.Combine(GameDir,Magic.AudioWavRelativePath)));
            Assert.True(File.Exists(Path.Combine(GameDir,Magic.EffectCSharpRelativePath)));

            var Fluid=DccAiCommandService.GenerateVfx(Workspace,GameName,"pond_wave","water_splash");
            Assert.Equal("FluidSplash",Fluid.Kind);
            Assert.True(Fluid.AiEarPassed);

            // 2. スラッシュコマンド解析
            var SlashCmd=DccAiCommandService.TryParseNaturalCommand("/dcc vfx gate_break stone_shatter");
            Assert.NotNull(SlashCmd);
            Assert.Equal(DccAiCommandKind.Vfx,SlashCmd!.Kind);
            Assert.Equal("gate_break",SlashCmd.AssetName);
            Assert.Equal("stone_shatter",SlashCmd.Variant);

            // 3. 自然文単発＆バッチ解析
            var SingleBatch=DccAiCommandService.TryParseNaturalCommands("青い魔法の炎エフェクトを作って");
            Assert.Single(SingleBatch);
            Assert.Equal(DccAiCommandKind.Vfx,SingleBatch[0].Kind);
            Assert.Equal("blue_magic",SingleBatch[0].Variant);

            var MultiBatch=DccAiCommandService.TryParseNaturalCommands("「gate」の石柱と破壊エフェクトとBGMをセットで作って");
            Assert.Equal(3,MultiBatch.Count);
            Assert.Contains(MultiBatch,static C=>C.Kind==DccAiCommandKind.Geometry);
            Assert.Contains(MultiBatch,static C=>C.Kind==DccAiCommandKind.Vfx);
            Assert.Contains(MultiBatch,static C=>C.Kind==DccAiCommandKind.Music);

            // 4. 通常の C# 修正依頼を誤認識しない
            Assert.Empty(DccAiCommandService.TryParseNaturalCommands("Player.cs の移動速度を上げて"));
        }finally{
            if(Directory.Exists(TempRoot)){Directory.Delete(TempRoot,recursive:true);}
        }
    }

    private static string FindEngineRoot(){
        var Dir=new DirectoryInfo(AppContext.BaseDirectory);
        while(Dir!=null){
            if(File.Exists(Path.Combine(Dir.FullName,"AIGameEngine.slnx"))){return Dir.FullName;}
            Dir=Dir.Parent;
        }
        throw new DirectoryNotFoundException("AIGameEngine.slnx not found.");
    }
}
