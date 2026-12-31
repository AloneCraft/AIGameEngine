using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

public sealed class DccDungeonAudioReleaseTests{
    [Theory]
    [InlineData(DccArchitectureTheme.StoneDungeon)]
    [InlineData(DccArchitectureTheme.CastleHall)]
    [InlineData(DccArchitectureTheme.VillageHouse)]
    [InlineData(DccArchitectureTheme.RuinedTemple)]
    public void DungeonBuilderGeneratesReachableLayoutCollidersHingesAndMesh(DccArchitectureTheme Theme){
        var Recipe=DccDungeonRecipe.CreatePreset(Theme);
        var Restored=DccDungeonRecipe.ReadJson(Recipe.ToJson());
        var Built=DccDungeonGenerator.Build(Restored);

        Assert.True(Built.RoomCount>=2);
        Assert.True(Built.IsPathReachable,$"BFS 到達失敗: {Theme}");
        Assert.True(Built.Colliders.Count>0);
        Assert.True(Built.Mesh.Positions.Length>0&&Built.Mesh.TriangleCount>0);
    }

    [Theory]
    [InlineData(DccMusicCombatState.Explore,DccReverbSpaceKind.OpenField,1)]
    [InlineData(DccMusicCombatState.Combat,DccReverbSpaceKind.Cave,2)]
    [InlineData(DccMusicCombatState.BossPinch,DccReverbSpaceKind.Cathedral,3)]
    public void AdaptiveAudioRendersVerticalLayersAndSpatialReverbPassingAiEar(
        DccMusicCombatState State,DccReverbSpaceKind Space,int ExpectedLayers){
        var Recipe=DccAdaptiveAudioRecipe.CreateDefault("BattleAdaptive");
        Recipe.State=State;
        Recipe.ReverbSpace=Space;
        var Restored=DccAdaptiveAudioRecipe.ReadJson(Recipe.ToJson());
        var Rendered=DccAdaptiveAudioEngine.RenderAdaptiveMix(Restored,Seconds:1.2f);

        Assert.Equal(ExpectedLayers,Rendered.ActiveLayerCount);
        Assert.True(Rendered.AiEarReport.Passed);
    }

    [Fact]
    public void ReleasePackagerAndAiCommandsCoverAllSixNextFeatures(){
        var TempRoot=Path.Combine(Path.GetTempPath(),"aige_dcc_next6_"+Guid.NewGuid().ToString("N"));
        var GamesRoot=Path.Combine(TempRoot,"Games");
        Directory.CreateDirectory(GamesRoot);
        var Dir=new DirectoryInfo(AppContext.BaseDirectory);
        while(Dir!=null&&!File.Exists(Path.Combine(Dir.FullName,"AIGameEngine.slnx"))){Dir=Dir.Parent;}
        var Workspace=new GameWorkspace(Dir!.FullName,GamesRoot,null);
        try{
            var GameName="DccNext6Test";
            Workspace.Create(GameName,"ThirdPerson");
            var GameDir=Workspace.GameDirectory(GameName);

            var Ui=DccAiCommandService.GenerateUiHud(Workspace,GameName,"main_hud","action_hud");
            Assert.True(Ui.SafeAreaPassed&&Ui.AudioAiEarPassed&&File.Exists(Path.Combine(GameDir,Ui.UiRelativePath)));

            var Look=DccAiCommandService.GenerateCharacterLook(Workspace,GameName,"hero_look","Mage");
            Assert.Equal("Mage",Look.ActiveOutfit);
            Assert.True(File.Exists(Path.Combine(GameDir,Look.RelativePath)));

            var Feel=DccAiCommandService.GenerateGameFeel(Workspace,GameName,"heavy_hit","heavy_slash");
            Assert.True(Feel.HitstopFrames>0&&Feel.AudioAiEarPassed&&File.Exists(Path.Combine(GameDir,Feel.RelativePath)));

            var Dungeon=DccAiCommandService.GenerateDungeonLayout(Workspace,GameName,"crypt_01","stone_dungeon",4,PlaceInScene:true);
            Assert.True(Dungeon.PathReachable&&File.Exists(Path.Combine(GameDir,Dungeon.GlbRelativePath)));

            var Audio=DccAiCommandService.GenerateAdaptiveAudio(Workspace,GameName,"cave_battle","pinch","cave");
            Assert.Equal(3,Audio.ActiveLayerCount);
            Assert.True(Audio.AiEarPassed&&File.Exists(Path.Combine(GameDir,Audio.AudioWavRelativePath)));

            var Release=DccAiCommandService.GenerateReleasePackage(Workspace,GameName,"EpicQuest","FantasyForest");
            Assert.True(Release.OverallReady);
            Assert.True(File.Exists(Release.TrailerManifestPath));
            Assert.True(File.Exists(Release.KeyVisualPngPath));
            Assert.True(File.Exists(Release.AuditReportJsonPath));

            // 自然言語パーサー検証
            Assert.Contains(DccAiCommandService.TryParseNaturalCommands("アクションHUDを作って"),static C=>C.Kind==DccAiCommandKind.UiHud);
            Assert.Contains(DccAiCommandService.TryParseNaturalCommands("魔法使いの着せ替えと揺れ物を作って"),static C=>C.Kind==DccAiCommandKind.CharacterLook&&C.Variant=="Mage");
            Assert.Contains(DccAiCommandService.TryParseNaturalCommands("ボス用のヒットストップと画面シェイクを作って"),static C=>C.Kind==DccAiCommandKind.GameFeel&&C.Variant=="boss_impact");
            Assert.Contains(DccAiCommandService.TryParseNaturalCommands("城の大広間のダンジョンを作って"),static C=>C.Kind==DccAiCommandKind.DungeonLayout&&C.Variant=="castle");
            Assert.Contains(DccAiCommandService.TryParseNaturalCommands("洞窟リバーブの動的BGMを作って"),static C=>C.Kind==DccAiCommandKind.AdaptiveAudio);
            Assert.Contains(DccAiCommandService.TryParseNaturalCommands("トレイラーと広報パッケージを出力して"),static C=>C.Kind==DccAiCommandKind.ReleasePackage);
        }finally{
            if(Directory.Exists(TempRoot)){Directory.Delete(TempRoot,recursive:true);}
        }
    }
}
