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
            var Saved=DccAssetBridge.SaveWorldTerrainAsset(TempDir,Recipe,Out1);
            Assert.Equal("Assets/Worlds/TestValley.terrain.json",Saved.RelativePath);
            Assert.True(File.Exists(Path.Combine(TempDir,Saved.RelativePath)));
            Assert.Equal("Assets/Models/TestValley_terrain.glb",Saved.SidecarRelativePaths[0]);
            Assert.All(Saved.SidecarRelativePaths,Sidecar=>Assert.True(File.Exists(Path.Combine(TempDir,Sidecar))));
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
        foreach(var Speaker in Script.Lines.Select(static Line=>Line.Speaker).Distinct()){
            Assert.Contains(Cutscene.Sequence.ScalarTracks,T=>T.TargetPath==Speaker+".MouthOpen"&&T.Keys.Count>=6);
        }
        Assert.Contains(Cutscene.Sequence.Notifies,static N=>N.Name.StartsWith("Sub:",StringComparison.Ordinal));

        // 曲を選ばなければ、声だけになる。
        Assert.Equal(3,Cutscene.AudioTracks.Count);
        Assert.DoesNotContain(Cutscene.AudioTracks,static Track=>Track.Kind==DccAudioTrackKind.Bgm);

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
            Assert.All(Saved.SidecarRelativePaths,Sidecar=>Assert.True(File.Exists(Path.Combine(TempDir,Sidecar))));
        }finally{
            if(Directory.Exists(TempDir)){Directory.Delete(TempDir,recursive:true);}
        }
    }
}
