using System.Text;
using System.Text.Json;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

/// <summary>
/// #3 多言語ローカライズ＆UI 文字あふれ自動検査、
/// #5 シームレス背景テクスチャ・法線マップ＆9-Slice UI 枠、
/// #6 アセット依存グラフ・参照切れ自動修復＆未使用素材クリーナー、
/// #4 ゲームバランス・難易度カーブ＆100戦模擬バトルの統合テスト。
/// </summary>
public sealed class DccLocTexDepBalanceTests{
    [Fact]
    public void LocalizationAuditsOverflowsFixesAndExportsCsv(){
        var Recipe=DccLocalizationRecipe.CreateDefault("MainStrings");
        var Before=DccLocalizationEngine.Audit(Recipe);
        Assert.True(Before.OverflowIssues.Count>0,"初期英語長文でモバイル文字あふれが検出されるはずです。");
        Assert.True(Before.SubtitleTimings.Count>=4);

        var Fixed=DccLocalizationEngine.AutoFixOverflows(Recipe);
        Assert.True(Fixed>0);
        var After=DccLocalizationEngine.Audit(Recipe);
        Assert.True(After.Passed);
        Assert.Empty(After.OverflowIssues);

        var Csv=DccLocalizationEngine.ExportCsv(Recipe);
        Assert.Contains("key,context,maxDesktopPx,maxMobilePx,ja,en,zh,ko",Csv);
        Assert.Contains("ui.title.start",Csv);

        var RoundTrip=DccLocalizationRecipe.ReadJson(Recipe.ToJson());
        Assert.Equal(Recipe.Entries.Count,RoundTrip.Entries.Count);
    }

    [Fact]
    public void SeamlessTextureGeneratesNormalRoughnessAndNineSliceTheme(){
        var TempDir=Path.Combine(Path.GetTempPath(),"aige_texstudio_"+Guid.NewGuid().ToString("N"));
        try{
            foreach(var Preset in new[]{"stone","wood","grass","nineslice"}){
                var Recipe=DccTextureStudioRecipe.CreatePreset(Preset);
                var Set=DccTextureStudioEngine.Generate(Recipe);
                Assert.Equal(Recipe.Resolution*Recipe.Resolution*4,Set.AlbedoRgba.Length);
                Assert.Equal(Recipe.Resolution*Recipe.Resolution*4,Set.NormalRgba.Length);
                Assert.Equal(Recipe.Resolution*Recipe.Resolution*4,Set.RoughnessRgba.Length);
                Assert.True(Set.IsSeamless,$"シームレス検証失敗: {Preset} (seamError={Set.SeamError})");

                var Saved=DccAssetBridge.SaveTextureStudioAsset(TempDir,Recipe,Set);
                Assert.True(File.Exists(Saved.FullPath));
                foreach(var Rel in Saved.SidecarRelativePaths){
                    Assert.True(File.Exists(Path.Combine(TempDir,Rel)));
                }
                if(Preset=="nineslice"){
                    var ThemeRel=Saved.SidecarRelativePaths.Single(static P=>P.EndsWith(".cgeuitheme",StringComparison.OrdinalIgnoreCase));
                    using var Doc=JsonDocument.Parse(File.ReadAllText(Path.Combine(TempDir,ThemeRel),Encoding.UTF8));
                    Assert.Equal("cge-ui-theme/2",Doc.RootElement.GetProperty("schema").GetString());
                    Assert.Equal(14,Doc.RootElement.GetProperty("slice").GetProperty("left").GetInt32());
                }
            }
        }finally{
            try{Directory.Delete(TempDir,recursive:true);}catch{}
        }
    }

    [Fact]
    public void DependencyGraphDetectsRepairsBrokenRefsAndQuarantinesUnused(){
        var TempDir=Path.Combine(Path.GetTempPath(),"aige_deps_"+Guid.NewGuid().ToString("N"));
        try{
            Directory.CreateDirectory(Path.Combine(TempDir,"Scenes"));
            Directory.CreateDirectory(Path.Combine(TempDir,"Assets","Models","Moved"));
            Directory.CreateDirectory(Path.Combine(TempDir,"Assets","Sprites"));

            File.WriteAllText(Path.Combine(TempDir,"Assets","Models","Moved","hero.glb"),"glTF");
            File.WriteAllText(Path.Combine(TempDir,"Assets","Sprites","orphan_old.png"),"PNG");
            // シーンが旧パス Assets/Models/hero.glb を参照している（参照切れ）
            File.WriteAllText(Path.Combine(TempDir,"Scenes","Main.json"),"""{"mesh":"Assets/Models/hero.glb"}""");

            var Report=DccAssetDependencyAnalyzer.Scan(TempDir);
            Assert.Single(Report.BrokenReferences);
            Assert.Equal("Assets/Models/Moved/hero.glb",Report.BrokenReferences[0].SuggestedRepairPath);
            Assert.Contains("Assets/Sprites/orphan_old.png",Report.UnusedAssets);

            var History=new DccHistoryTree(new DccProjectState(),"初期状態");
            var Cleaned=DccAssetDependencyAnalyzer.RepairAndClean(TempDir,Report,RepairBroken:true,QuarantineUnused:true,History);
            Assert.Equal(1,Cleaned.RepairedReferenceCount);
            Assert.True(Cleaned.QuarantinedUnusedCount>=1);
            Assert.NotNull(Cleaned.HistoryCommitId);
            Assert.False(File.Exists(Path.Combine(TempDir,"Assets","Sprites","orphan_old.png")));
            Assert.True(File.Exists(Path.Combine(TempDir,".aige-trash","Assets","Sprites","orphan_old.png")));

            var Rescanned=DccAssetDependencyAnalyzer.Scan(TempDir);
            Assert.Empty(Rescanned.BrokenReferences);
        }finally{
            try{Directory.Delete(TempDir,recursive:true);}catch{}
        }
    }

    [Fact]
    public void BalanceSimulatorRuns100BattlesAutoTunesAndParsesNaturalCommands(){
        var Hard=DccBalanceRecipe.CreatePreset("hardcore");
        var Raw=DccBalanceSimulator.SimulateBattles(Hard,TestLevel:5,BattleCount:100,Seed:42);
        Assert.Equal(100,Raw.BattleCount);
        Assert.Equal(20,Raw.Curves.Count);

        var Tuned=DccBalanceSimulator.AutoTune(Hard,TestLevel:5);
        Assert.True(Tuned.IsBalanced,$"自動バランス調整後に適正帯へ収束しませんでした: {Tuned.Summary}");
        Assert.InRange(Tuned.WinRate,0.60f,0.95f);

        var RoundTrip=DccBalanceRecipe.ReadJson(Hard.ToJson());
        Assert.Equal(Hard.Name,RoundTrip.Name);

        var Batch=DccAiCommandService.TryParseNaturalCommands("多言語ローカライズと9-Sliceテクスチャと依存グラフ検査とゲームバランスをまとめて作って");
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.Localization);
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.SeamlessTexture&&C.Variant=="nineslice");
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.AssetDependencies);
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.GameBalance);
    }
}
