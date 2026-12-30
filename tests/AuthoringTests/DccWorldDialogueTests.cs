using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

public sealed class DccWorldDialogueTests{
    [Fact]
    public void WorldSculptBrushCurvesScatterAndMeshWorkDeterministically(){
        var Recipe=DccWorldSculptRecipe.CreateDefault("TestValley",GridSize:20,CellSizeMeters:1.0f);
        var BeforeCenter=DccWorldSculptEngine.SampleHeight(Recipe,0f,0f);
        DccWorldSculptEngine.ApplyBrush(Recipe,0f,0f,RadiusMeters:3.5f,Strength:0.9f,DccTerrainBrushKind.Raise);
        var AfterCenter=DccWorldSculptEngine.SampleHeight(Recipe,0f,0f);
        Assert.True(AfterCenter>BeforeCenter+0.4f);

        var Out1=DccWorldSculptEngine.EvaluateAndScatter(Recipe);
        var Out2=DccWorldSculptEngine.EvaluateAndScatter(DccWorldSculptRecipe.ReadJson(Recipe.ToJson()));
        Assert.True(Out1.RoadCellCount>0);
        Assert.True(Out1.RiverCellCount>0);
        Assert.True(Out1.Instances.Count>0);
        Assert.Equal(Out1.Instances.Count,Out2.Instances.Count);
        Assert.Equal(Out1.Instances[0].PositionMm,Out2.Instances[0].PositionMm);
        Assert.True(Out1.StyleAudit.Passed);

        // すべての散布インスタンスに有効な固定小数点コライダーがあること
        Assert.All(Out1.Instances,static Inst=>{
            Assert.True(Inst.Collider.Max.X>Inst.Collider.Min.X);
            Assert.True(Inst.Collider.Max.Y>Inst.Collider.Min.Y);
            Assert.True(Inst.Collider.Max.Z>Inst.Collider.Min.Z);
        });

        var Mesh=DccWorldSculptEngine.BuildTerrainMesh(Recipe);
        Assert.Equal(20*20,Mesh.Positions.Length);
        Assert.Equal(19*19*2,Mesh.TriangleCount);

        var TempDir=Path.Combine(Path.GetTempPath(),"aige_dcc_world_"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(TempDir);
        try{
            var Saved=DccAssetBridge.SaveWorldTerrainAsset(TempDir,Recipe,Mesh);
            Assert.Equal("Assets/Worlds/TestValley.terrain.json",Saved.RelativePath);
            Assert.True(File.Exists(Path.Combine(TempDir,Saved.RelativePath)));
            Assert.Single(Saved.SidecarRelativePaths);
            Assert.True(File.Exists(Path.Combine(TempDir,Saved.SidecarRelativePaths[0])));
        }finally{
            if(Directory.Exists(TempDir)){Directory.Delete(TempDir,recursive:true);}
        }
    }

    [Fact]
    public void DialogueCutsceneBuilderGeneratesLipsyncShotReverseShotSubtitlesAndDucking(){
        var Script=DccDialogueScript.CreateSample("boss_confront");
        var Restored=DccDialogueScript.ReadJson(Script.ToJson());
        var Cutscene=DccDialogueCutsceneBuilder.Build(Restored);

        Assert.Equal(3,Cutscene.CameraCuts.Count);
        Assert.Equal(3,Cutscene.Subtitles.Count);
        Assert.Contains(Cutscene.CameraCuts,static C=>C.CameraName.StartsWith("Shot_L_",StringComparison.Ordinal));
        Assert.Contains(Cutscene.CameraCuts,static C=>C.CameraName.StartsWith("Shot_R_",StringComparison.Ordinal));
        Assert.Contains(Cutscene.Sequence.ScalarTracks,static T=>T.TargetPath=="Performance.MouthOpen"&&T.Keys.Count>=10);
        Assert.Contains(Cutscene.Sequence.ScalarTracks,static T=>T.TargetPath=="Camera.Fov");
        Assert.Contains(Cutscene.Sequence.Notifies,static N=>N.Name.StartsWith("Sub:",StringComparison.Ordinal));

        // BGM + Voice 3 本で DccMultiTrackAudioMixer の自動ダッキングが作動すること
        Assert.Equal(4,Cutscene.AudioTracks.Count);
        var Mixed=DccMultiTrackAudioMixer.Mix(Cutscene.AudioTracks,Cutscene.Sequence.LengthTicks/60.0,DccAudioSynthEngine.DefaultSampleRate);
        Assert.True(Mixed.DuckingApplied);
        Assert.True(Mixed.AiEarReport.Passed);

        // 簡易テキスト台本パーサーと Assets 保存
        var Parsed=DccDialogueCutsceneBuilder.ParseSimpleScript("Intro","勇者: 行こう！ | Let's go! [喜]\n賢者: 気をつけて。 | Be careful.");
        Assert.Equal(2,Parsed.Lines.Count);
        Assert.Equal(DccDialogueEmotion.Joy,Parsed.Lines[0].Emotion);

        var TempDir=Path.Combine(Path.GetTempPath(),"aige_dcc_dialogue_"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(TempDir);
        try{
            var Saved=DccAssetBridge.SaveDialogueCutsceneAsset(TempDir,Script,Cutscene);
            Assert.EndsWith(".dialogue.json",Saved.RelativePath,StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(TempDir,Saved.RelativePath)));
            Assert.Single(Saved.SidecarRelativePaths);
            Assert.True(File.Exists(Path.Combine(TempDir,Saved.SidecarRelativePaths[0])));
        }finally{
            if(Directory.Exists(TempDir)){Directory.Delete(TempDir,recursive:true);}
        }
    }
}
