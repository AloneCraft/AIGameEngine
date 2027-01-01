using System.Text;
using System.Text.Json;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

/// <summary>
/// #5 シームレス背景テクスチャ・法線マップ＆9-Slice UI 枠、
/// #6 アセット依存グラフ・参照切れ自動修復＆未使用素材クリーナー、
/// #4 ゲームバランス・難易度カーブ＆100戦模擬バトルの統合テスト。
/// </summary>
public sealed class DccLocTexDepBalanceTests{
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
                    // ゲームの読み手が、間違いなしで読める
                    var Problems=new AIGameEngine.Ui.UiProblems();
                    Assert.NotNull(AIGameEngine.Ui.UiLook.Read(File.ReadAllBytes(Path.Combine(TempDir,ThemeRel)),ThemeRel,static _=>null,Problems));
                    Assert.Empty(Problems.Items);
                }
            }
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

        // 1 回も勝てないほど硬い敵は、やわらかくする。弱すぎる敵は、強くする。プレイヤーの値は変えない
        var Wall=new DccBalanceRecipe{Name="試し",EnemyBaseHp=9000f,EnemyBaseAttack=19.5f};
        var (Hp,Attack)=(Wall.PlayerBaseHp,Wall.PlayerBaseAttack);
        Assert.Equal(0,DccBalanceSimulator.SimulateBattles(Wall).Wins);
        var Softened=DccBalanceSimulator.AutoTune(Wall);
        Assert.True(Softened.IsBalanced,Softened.Summary);
        Assert.True(Wall.EnemyBaseHp<9000f);
        Assert.Equal((Hp,Attack),(Wall.PlayerBaseHp,Wall.PlayerBaseAttack));
        var Weak=new DccBalanceRecipe{Name="試し",EnemyBaseHp=5f,EnemyHpPerLevel=1f,EnemyBaseAttack=6f,EnemyAttackPerLevel=0.5f};
        var Hardened=DccBalanceSimulator.AutoTune(Weak);
        Assert.True(Hardened.IsBalanced,Hardened.Summary);
        Assert.True(Weak.EnemyBaseHp>5f&&Weak.EnemyBaseAttack>6f);
        // 敵が攻撃する前に終わる戦いは、攻撃をいくら上げても目安に入らない。途方もない値を案にしない
        var Slow=new DccBalanceRecipe{Name="遅い敵",EnemyAttackIntervalSec=60f};
        Assert.False(DccBalanceSimulator.AutoTune(Slow).IsBalanced);
        Assert.Equal(new DccBalanceRecipe{Name="遅い敵"}.EnemyBaseAttack,Slow.EnemyBaseAttack);

        var RoundTrip=DccBalanceRecipe.ReadJson(Hard.ToJson());
        Assert.Equal(Hard.Name,RoundTrip.Name);

        var Batch=DccAiCommandService.TryParseNaturalCommands("多言語ローカライズと9-Sliceテクスチャと依存グラフ検査とゲームバランスをまとめて作って");
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.Localization);
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.SeamlessTexture&&C.Variant=="nineslice");
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.AssetDependencies);
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.GameBalance);
    }
}
