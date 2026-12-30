using System.Buffers.Binary;
using System.Text;
using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

/// <summary>
/// 次世代 6 大 DCC 機能（1:クエスト分岐 / 2:ボスAI弾幕 / 3:動線NavMesh / 4:シネマカメラ / 5:植生＆風揺れ / 6:アクセシビリティ監査）の
/// コア計算・自動監査・自動補正・GLB/JSON保存・AI自然言語認識テスト。
/// </summary>
public sealed class DccNextGen6Tests{
    [Fact]
    public void QuestGraphAuditsReachabilityDeadlocksAndUndefinedFlags(){
        var Good=DccQuestGraphRecipe.CreatePreset("main_quest");
        var GoodRep=DccQuestGraphAnalyzer.Audit(Good);
        Assert.True(GoodRep.Passed);
        Assert.Equal(2,GoodRep.ReachableEndingCount);
        Assert.Empty(GoodRep.DeadlockNodeIds);
        Assert.Empty(GoodRep.UndefinedFlags);

        var Script=DccQuestGraphAnalyzer.ExportToDialogueScript(Good);
        Assert.NotEmpty(Script.Lines);

        // 意図的に詰みノードと未定義フラグを入れて検出を検証
        var Broken=DccQuestGraphRecipe.ReadJson(Good.ToJson());
        Broken.Nodes.Add(new DccQuestNode{Id="orphan",Title="孤立",Kind=DccQuestNodeKind.Dialogue,RequiredFlag="missing_flag"});
        var BadRep=DccQuestGraphAnalyzer.Audit(Broken);
        Assert.False(BadRep.Passed);
        Assert.Contains("orphan",BadRep.UnreachableNodeIds);
        Assert.Contains("missing_flag",BadRep.UndefinedFlags);
    }

    [Fact]
    public void BossPatternAuditsFairnessAutoFixesAndSamplesBarrage(){
        var Boss=DccBossPatternRecipe.CreatePreset("bullet_witch");
        var FairRep=DccBossPatternEngine.AuditFairness(Boss);
        Assert.True(FairRep.IsFair);

        // 理不尽攻撃を混入（予兆 0.08s・硬直 0.10s・50発過密）→検出→自動補正
        Boss.Phases[0].Actions[0].TelegraphSeconds=0.08f;
        Boss.Phases[0].Actions[0].RecoverySeconds=0.10f;
        Boss.Phases[0].Actions[0].ProjectileCount=50;
        var UnfairRep=DccBossPatternEngine.AuditFairness(Boss);
        Assert.False(UnfairRep.IsFair);
        Assert.True(UnfairRep.Issues.Count>=3);

        var Fixed=DccBossPatternEngine.AutoMakeFair(Boss);
        Assert.True(Fixed>=3);
        Assert.True(DccBossPatternEngine.AuditFairness(Boss).IsFair);

        var Samples=DccBossPatternEngine.SampleProjectiles(Boss.Phases[1].Actions[0],0.5f);
        Assert.NotEmpty(Samples);
    }

    [Fact]
    public void LevelFlowAnalyzesNavMeshHeatmapAndFixedPointWaypoints(){
        var Flow=DccLevelFlowRecipe.CreateDefault("Stage01");
        var Rep=DccLevelFlowAnalyzer.Analyze(Flow);
        Assert.True(Rep.GoalReachable);
        Assert.True(Rep.ShortestPath.Count>=10);
        Assert.NotEmpty(Rep.WaypointsMm);
        Assert.NotEmpty(Rep.RespawnPointsMm);
        Assert.InRange(Rep.WalkableRatio,0.5f,1.0f);
    }

    [Fact]
    public void CinematicCameraEvaluatesRailFovBokehAndRuleOfThirds(){
        foreach(var Preset in new[]{"orbit","crane","dialogue","dolly"}){
            var Cam=DccCinematicCameraRecipe.CreatePreset(Preset);
            var Eval=DccCinematicCameraEngine.Evaluate(Cam,12);
            Assert.Equal(12,Eval.RailPoints.Count);
            Assert.InRange(Eval.VerticalFovDegrees,10f,90f);
            Assert.InRange(Eval.BokehBlurStrength,0.05f,1.0f);
            Assert.All(Eval.RailPoints,P=>Assert.True(P.Position.Y>=Cam.CollisionGuardRadiusMeters));
        }
    }

    [Fact]
    public void FoliageStudioGeneratesMeshGlbAndSeasonalColors(){
        var TempDir=Path.Combine(Path.GetTempPath(),"aige_foliage_"+Guid.NewGuid().ToString("N"));
        try{
            foreach(var Preset in new[]{"oak","pine","sakura","bush"}){
                var Recipe=DccFoliageRecipe.CreatePreset(Preset);
                var Built=DccFoliageGenerator.Generate(Recipe);
                Assert.True(Built.Mesh.TriangleCount>=24);
                Assert.True(Built.MaxWindSwayMeters>0f);
                var Saved=DccAssetBridge.SaveFoliageAsset(TempDir,Recipe,Built);
                var GlbFull=Path.Combine(TempDir,Saved.SidecarRelativePaths[0]);
                var Bytes=File.ReadAllBytes(GlbFull);
                Assert.Equal("glTF",Encoding.ASCII.GetString(Bytes,0,4));
                Assert.Equal(2u,BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(4,4)));
            }
        }finally{
            try{Directory.Delete(TempDir,recursive:true);}catch{}
        }
    }

    [Fact]
    public void AccessibilityAuditorDetectsRisksAutoRemediatesAndParsesAll6NaturalCommands(){
        var A11y=DccAccessibilityRecipe.CreateDefault();
        A11y.BackgroundHex="#222222";
        A11y.ForegroundTextHex="#444444"; // コントラスト不足
        A11y.MaxFlashFrequencyHz=6.5f;    // 光過敏危険
        var Bad=DccAccessibilityAuditor.Audit(A11y);
        Assert.False(Bad.OverallPassed);
        Assert.False(Bad.WcagAaPassed);
        Assert.False(Bad.PhotosensitivitySafe);

        DccAccessibilityAuditor.AutoRemediate(A11y);
        var Fixed=DccAccessibilityAuditor.Audit(A11y);
        Assert.True(Fixed.OverallPassed);
        Assert.True(Fixed.WcagAaaPassed);
        Assert.True(Fixed.PhotosensitivitySafe);

        var Batch=DccAiCommandService.TryParseNaturalCommands(
            "クエスト分岐とボスAI弾幕と動線解析とシネマティックカメラワークと桜の木植生とアクセシビリティ監査をまとめて作って");
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.QuestGraph);
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.BossPattern);
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.LevelFlow);
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.CinematicCamera);
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.FoliageStudio&&C.Variant=="sakura");
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.AccessibilityAudit);
    }
}
