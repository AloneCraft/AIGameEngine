using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

/// <summary>
/// ビジュアル・シェーダーノード＆ポストプロセス視覚エディタの検証、および
/// 全 21 系統の統合 DCC 機能を使って実テンプレートゲーム 1 本を通し制作し、
/// 参照切れゼロ・全ネイティブ形式準拠・AI 耳合格・履歴永続化を検証する実戦ドッグフーディングテスト。
/// </summary>
public sealed class DccFullGamePlayableTests{
    [Fact]
    public void ShaderGraphAndPostProcessCompileEvaluateAndParseCorrectly(){
        // 1. シェーダーノードグラフ 全 4 プリセットの評価・3 バックエンドコンパイル・JSON 往復
        foreach(var Preset in new[]{"hologram","lava","water","toon"}){
            var Recipe=DccShaderGraphRecipe.CreatePreset(Preset);
            Assert.NotEmpty(Recipe.Nodes);
            Assert.NotEmpty(Recipe.Connections);

            var SampleT0=DccShaderGraphCompiler.EvaluateCpu(Recipe,new DccShaderSample(new Vector2(0.3f,0.4f),Vector3.UnitZ,Vector3.UnitZ,0.0f));
            var SampleT1=DccShaderGraphCompiler.EvaluateCpu(Recipe,new DccShaderSample(new Vector2(0.3f,0.4f),Vector3.UnitZ,Vector3.UnitZ,2.5f));
            var SampleEdge=DccShaderGraphCompiler.EvaluateCpu(Recipe,new DccShaderSample(new Vector2(0.3f,0.4f),Vector3.UnitX,Vector3.UnitZ,0.0f));

            Assert.True(SampleT0.LinearColor.X>=0f&&SampleT0.LinearColor.Y>=0f&&SampleT0.LinearColor.Z>=0f);
            // 端（法線と視線が直交）はフレネル発光が中心より強い
            Assert.True(SampleEdge.EmissiveLinear.Length()>SampleT0.EmissiveLinear.Length());
            if(Preset!="toon"){
                // 時間スクロールがあるプリセットは時刻経過で色が変化する
                Assert.NotEqual(SampleT0.LinearColor,SampleT1.LinearColor);
            }

            var Compiled=DccShaderGraphCompiler.Compile(Recipe);
            Assert.Equal(64,Compiled.StructureHash.Length);
            Assert.Contains("evaluate_shader_graph",Compiled.Wgsl);
            Assert.Contains("EvaluateShaderGraph",Compiled.Hlsl);
            Assert.Contains("evaluate_shader_graph",Compiled.Glsl);

            var RoundTrip=DccShaderGraphRecipe.ReadJson(Recipe.ToJson());
            Assert.Equal(Recipe.Name,RoundTrip.Name);
            Assert.Equal(Recipe.Nodes.Count,RoundTrip.Nodes.Count);
        }

        // 2. ポストプロセス 全 4 プリセットの線形 HDR→トーンマップ→sRGB 評価・3 バックエンドコンパイル
        foreach(var Preset in new[]{"cinematic","cyber","retro","warm"}){
            var Post=DccPostProcessRecipe.CreatePreset(Preset);
            var Center=DccPostProcessCompiler.ApplyCpuPixel(Post,new Vector3(1.5f,1.2f,0.9f),0.5f,0.5f,PixelRow:0);
            var Corner=DccPostProcessCompiler.ApplyCpuPixel(Post,new Vector3(1.5f,1.2f,0.9f),0.02f,0.02f,PixelRow:0);
            Assert.InRange(Center.X,0f,1f);
            Assert.InRange(Center.Y,0f,1f);
            Assert.InRange(Center.Z,0f,1f);
            // ビネットが有効なので隅は中心より暗い
            Assert.True(Corner.Length()<Center.Length());

            if(Preset=="retro"){
                var EvenRow=DccPostProcessCompiler.ApplyCpuPixel(Post,new Vector3(1.0f,1.0f,1.0f),0.5f,0.5f,PixelRow:0);
                var OddRow=DccPostProcessCompiler.ApplyCpuPixel(Post,new Vector3(1.0f,1.0f,1.0f),0.5f,0.5f,PixelRow:1);
                Assert.True(OddRow.Length()<EvenRow.Length());
            }

            var Compiled=DccPostProcessCompiler.Compile(Post);
            Assert.Contains("apply_post_process",Compiled.Wgsl);
            Assert.Contains("ApplyPostProcess",Compiled.Hlsl);
            Assert.Contains("apply_post_process",Compiled.Glsl);

            var RoundTrip=DccPostProcessRecipe.ReadJson(Post.ToJson());
            Assert.Equal(Post.Preset,RoundTrip.Preset);
        }

        // 3. 自然言語パーサー（一括生成＋/dcc コマンド）
        var Batch=DccAiCommandService.TryParseNaturalCommands("ホログラムのシェーダーノードとレトロCRTのポストプロセスを作って");
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.ShaderGraph&&C.Variant=="hologram");
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.PostProcess&&C.Variant=="retro");

        var SlashGraph=DccAiCommandService.TryParseNaturalCommand("/dcc shadergraph lava_core lava");
        Assert.NotNull(SlashGraph);
        Assert.Equal(DccAiCommandKind.ShaderGraph,SlashGraph.Kind);
        Assert.Equal("lava",SlashGraph.Variant);

        var SlashPost=DccAiCommandService.TryParseNaturalCommand("/dcc postprocess cyber_cam cyber");
        Assert.NotNull(SlashPost);
        Assert.Equal(DccAiCommandKind.PostProcess,SlashPost.Kind);
        Assert.Equal("cyber",SlashPost.Variant);
    }

    [Fact]
    public void FullPlayableGameAllDccSystemsEndToEndZeroBrokenReferences(){
        var TempRoot=Path.Combine(Path.GetTempPath(),"aige_dcc_fullgame_"+Guid.NewGuid().ToString("N"));
        var GamesRoot=Path.Combine(TempRoot,"Games");
        Directory.CreateDirectory(GamesRoot);
        var EngineRoot=FindEngineRoot();
        var Workspace=new GameWorkspace(EngineRoot,GamesRoot,null);

        try{
            const string GameName="AigeGrandAdventure";
            Workspace.Create(GameName,"ThirdPerson");
            var GameDir=Workspace.GameDirectory(GameName);
            var ScenePath=Workspace.Inspect(GameName).Files
                .First(static F=>F.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)&&F.EndsWith(".json",StringComparison.OrdinalIgnoreCase));

            var History=new DccHistoryTree(new DccProjectState(),"初期テンプレート作成");
            var PlacedGlbPaths=new List<string>();
            var GeneratedWavPaths=new List<string>();

            // 1. インスピレーション抽出（世界観ガイド・材質・BGM ムード）
            var Inspire=DccAiCommandService.ExtractInspirationStyle(Workspace,GameName,"FantasyForest");
            Assert.Equal(5,Inspire.PaletteHexes.Count);
            AssertFileExists(GameDir,Inspire.StyleRelativePath);
            AssertFileExists(GameDir,Inspire.MaterialRelativePath);

            // 2. ワールド・スカルプト（地形＋道＋川＋散布＋シーン配置）
            var World=DccAiCommandService.GenerateWorldTerrain(Workspace,GameName,"EmeraldOverworld",GridSize:16,PlaceInScene:true,ScenePath:ScenePath);
            Assert.True(World.ScatterCount>0);
            AssertFileExists(GameDir,World.RelativePath);
            AssertValidGlb(Path.Combine(GameDir,World.GlbRelativePath));
            PlacedGlbPaths.Add(World.GlbRelativePath);

            // 3. プロシージャル建築・ダンジョン（部屋＋扉ヒンジ＋BFS 到達性＋シーン配置）
            var Dungeon=DccAiCommandService.GenerateDungeonLayout(Workspace,GameName,"AncientCatacomb","stone_dungeon",RoomCount:4,PlaceInScene:true,ScenePath:ScenePath);
            Assert.True(Dungeon.PathReachable);
            Assert.True(Dungeon.RoomCount>=3&&Dungeon.ColliderCount>0);
            AssertFileExists(GameDir,Dungeon.RelativePath);
            AssertValidGlb(Path.Combine(GameDir,Dungeon.GlbRelativePath));
            PlacedGlbPaths.Add(Dungeon.GlbRelativePath);

            // 4. 3D 造形（石柱・アーチ門＋シーン配置）
            var Arch=DccAiCommandService.GenerateGeometry(Workspace,GameName,"SanctuaryArch","arch",Scale:1.25f,Blend:0.15f,PlaceInScene:true,ScenePath:ScenePath);
            var Pillar=DccAiCommandService.GenerateGeometry(Workspace,GameName,"SanctuaryPillar","pillar",Scale:1.0f,Blend:0.10f,PlaceInScene:true,ScenePath:ScenePath);
            AssertValidGlb(Path.Combine(GameDir,Arch.RelativePath));
            AssertValidGlb(Path.Combine(GameDir,Pillar.RelativePath));
            PlacedGlbPaths.Add(Arch.RelativePath);
            PlacedGlbPaths.Add(Pillar.RelativePath);

            // 5. 材質レイヤー＋ビジュアル・シェーダーノード＋ポストプロセス（各 WGSL/HLSL/GLSL）
            var Mat=DccAiCommandService.GenerateMaterial(Workspace,GameName,"AncientMossStone",0.40f,0.45f,0.38f,0.75f,0.05f,"Stone","Stone",ToonSteps:3,AddWeatheringLayer:true);
            var SGraph=DccAiCommandService.GenerateShaderGraph(Workspace,GameName,"PortalHologram","hologram");
            var Post=DccAiCommandService.GeneratePostProcess(Workspace,GameName,"AdventureCinema","cinematic");
            Assert.Equal(3,Mat.ShaderRelativePaths.Count);
            Assert.Equal(3,SGraph.ShaderRelativePaths.Count);
            Assert.Equal(3,Post.ShaderRelativePaths.Count);
            foreach(var P in Mat.ShaderRelativePaths.Concat(SGraph.ShaderRelativePaths).Concat(Post.ShaderRelativePaths)){
                AssertFileExists(GameDir,P);
            }

            // 6. 2D ドット絵（剣アイコン PNG）
            var Sprite=DccAiCommandService.GenerateSprite(Workspace,GameName,"HeroBladeIcon","sword","#7A5CFF",Size:16);
            AssertValidPng(Path.Combine(GameDir,Sprite.RelativePath));

            // 7. キャラクター表情・着せ替え・揺れ物物理
            var CharLook=DccAiCommandService.GenerateCharacterLook(Workspace,GameName,"HeroKnightLook","Knight");
            Assert.True(CharLook.SpringChainCount>=2);
            AssertFileExists(GameDir,CharLook.RelativePath);

            // 8. モーション遷移＆足音 SE
            var Loco=DccAiCommandService.GenerateLocomotionGraph(Workspace,GameName,"HeroLocomotion","Stone");
            Assert.True(Loco.FootstepAiEarPassed&&Loco.TransitionCount>0);
            AssertFileExists(GameDir,Loco.RelativePath);

            // 9. VFX・破壊・流体（3種すべて生成＋[Effect] C# 構文検証）
            foreach(var (VfxName,Preset) in new[]{("FireSlash","fire"),("WallShatter","stone_shatter"),("RiverSplash","water_splash")}){
                var Vfx=DccAiCommandService.GenerateVfx(Workspace,GameName,VfxName,Preset);
                Assert.True(Vfx.AiEarPassed);
                AssertFileExists(GameDir,Vfx.RelativePath);
                GeneratedWavPaths.Add(Path.Combine(GameDir,Vfx.AudioWavRelativePath));
                var CsFull=Path.Combine(GameDir,Vfx.EffectCSharpRelativePath);
                Assert.True(File.Exists(CsFull));
                var EffectDocs=EffectDocument.Read(File.ReadAllText(CsFull,Encoding.UTF8));
                Assert.NotEmpty(EffectDocs);
                Assert.False(EffectDocs[0].HasMistakes,$"Effect C# has mistakes: {Vfx.EffectCSharpRelativePath}");
            }

            // 10. ゲームフィール（ヒットストップ・画面シェイク・SE）
            var Feel=DccAiCommandService.GenerateGameFeel(Workspace,GameName,"HeavySlashFeel","heavy_slash");
            Assert.True(Feel.AudioAiEarPassed&&Feel.HitstopFrames>0);
            AssertFileExists(GameDir,Feel.RelativePath);
            GeneratedWavPaths.Add(Path.Combine(GameDir,Feel.AudioWavRelativePath));

            // 11. 会話カットシーン＋タイムライン書き出し
            var Dialogue=DccAiCommandService.GenerateDialogueCutscene(Workspace,GameName,"IntroDialogue","hero_sage");
            Assert.True(Dialogue.LineCount>0&&Dialogue.CameraCutCount>0&&Dialogue.AudioTrackCount>0);
            AssertFileExists(GameDir,Dialogue.SequenceRelativePath);
            var Cutscene=DccAiCommandService.ExportTimelineSequence(Workspace,GameName,"OpeningMovie",LengthTicks:30,Fps:10,RenderMode:"PathTracingHighQuality");
            Assert.True(Cutscene.AiEarPassed&&Cutscene.DuckingApplied);
            GeneratedWavPaths.Add(Cutscene.AudioWavPath);

            // 12. 動的 BGM＆空間音響＋通常 BGM
            var Adaptive=DccAiCommandService.GenerateAdaptiveAudio(Workspace,GameName,"CatacombDynamicBgm","combat","cave");
            Assert.True(Adaptive.AiEarPassed&&Adaptive.ActiveLayerCount>=2);
            GeneratedWavPaths.Add(Path.Combine(GameDir,Adaptive.AudioWavRelativePath));
            var Music=DccAiCommandService.GenerateMusic(Workspace,GameName,"TownTheme",Bpm:116,Mood:Inspire.SuggestedBgmMood,Seconds:1.5f);
            Assert.True(Music.AiEarPassed);
            GeneratedWavPaths.Add(Path.Combine(GameDir,Music.WavRelativePath));

            // 13. ルックデブ（夕景 HDR プリセット）
            var Lookdev=DccAiCommandService.GenerateLookdevPreset(Workspace,GameName,"GoldenSunset","sunset");
            AssertFileExists(GameDir,Lookdev.RelativePath);

            // 14. UI / HUD（タイトル画面＋アクション HUD のネイティブ .cgeui / .cgeuitheme 検証）
            foreach(var (UiName,UiPreset) in new[]{("TitleScreen","title"),("ActionHud","action_hud")}){
                var Ui=DccAiCommandService.GenerateUiHud(Workspace,GameName,UiName,UiPreset);
                Assert.True(Ui.SafeAreaPassed&&Ui.AudioAiEarPassed);
                using var UiJson=JsonDocument.Parse(File.ReadAllText(Path.Combine(GameDir,Ui.UiRelativePath),Encoding.UTF8));
                Assert.Equal("cge-ui/1",UiJson.RootElement.GetProperty("schema").GetString());
                using var ThemeJson=JsonDocument.Parse(File.ReadAllText(Path.Combine(GameDir,Ui.ThemeRelativePath),Encoding.UTF8));
                Assert.Equal("cge-ui-theme/2",ThemeJson.RootElement.GetProperty("schema").GetString());
            }

            // 15. リリース＆広報パッケージ（総合監査合格）
            var Release=DccAiCommandService.GenerateReleasePackage(Workspace,GameName,GameName,"FantasyForest");
            Assert.True(Release.OverallReady);
            AssertValidPng(Release.KeyVisualPngPath);
            Assert.True(File.Exists(Release.TrailerManifestPath));
            Assert.True(File.Exists(Release.AuditReportJsonPath));

            // 16. 参照切れゼロ検証：シーン内の全 GLB 参照が実在し、全 WAV が有効であること
            var SceneDoc=Workspace.Read(GameName,ScenePath);
            foreach(var GlbRel in PlacedGlbPaths){
                Assert.Contains(GlbRel,SceneDoc.Text,StringComparison.Ordinal);
                AssertValidGlb(Path.Combine(GameDir,GlbRel));
            }
            var Outline=SceneEditing.Outline(SceneDoc);
            Assert.True(Outline.Count()>=4);

            foreach(var WavFull in GeneratedWavPaths){
                AssertValidWav(WavFull);
            }

            // 17. ワークスペース検査（ソースドキュメント）と Assets 配下（素材一式）の認識確認
            var InspectedFiles=Workspace.Inspect(GameName).Files;
            Assert.Contains(InspectedFiles,F=>F.EndsWith("FireSlashEffect.cs",StringComparison.OrdinalIgnoreCase));
            Assert.Contains(InspectedFiles,F=>F.EndsWith("WallShatterEffect.cs",StringComparison.OrdinalIgnoreCase));
            Assert.Contains(InspectedFiles,F=>F.EndsWith("RiverSplashEffect.cs",StringComparison.OrdinalIgnoreCase));
            var AssetFiles=Directory.EnumerateFiles(Path.Combine(GameDir,"Assets"),"*",SearchOption.AllDirectories)
                .Select(F=>Path.GetRelativePath(GameDir,F).Replace('\\','/'))
                .ToArray();
            Assert.Contains(AssetFiles,F=>F.EndsWith(".shadergraph.json",StringComparison.OrdinalIgnoreCase));
            Assert.Contains(AssetFiles,F=>F.EndsWith(".postprocess.json",StringComparison.OrdinalIgnoreCase));
            Assert.Contains(AssetFiles,F=>F.EndsWith(".cgeui",StringComparison.OrdinalIgnoreCase));
            Assert.Contains(AssetFiles,F=>F.EndsWith(".cgeuitheme",StringComparison.OrdinalIgnoreCase));
            Assert.Contains(AssetFiles,F=>F.EndsWith(".glb",StringComparison.OrdinalIgnoreCase));

            // 18. マルチバース履歴ディスク永続化＋再読込検証
            var CommitId=History.Commit("全 DCC アセット統合完了","AI",S=>{
                S.Sections["Game"]=new(StringComparer.Ordinal){
                    ["World"]=World.RelativePath,
                    ["Dungeon"]=Dungeon.RelativePath,
                    ["ShaderGraph"]=SGraph.RelativePath,
                    ["PostProcess"]=Post.RelativePath,
                    ["Release"]=Release.AuditReportJsonPath
                };
            },AiPromptId:"fullgame-prod-1");
            var HistoryPath=Path.Combine(GameDir,".aige","dcc-history.json");
            Directory.CreateDirectory(Path.GetDirectoryName(HistoryPath)!);
            File.WriteAllText(HistoryPath,History.ToJson(),new UTF8Encoding(false));
            var Restored=DccHistoryTree.ReadJson(File.ReadAllText(HistoryPath,Encoding.UTF8));
            Assert.Equal(CommitId,Restored.CurrentNodeId);
            Assert.True(Restored.UndoAiPrompt("fullgame-prod-1"));
        }finally{
            try{Directory.Delete(TempRoot,recursive:true);}catch{}
        }
    }

    private static void AssertFileExists(string GameDir,string RelPath){
        var Full=Path.Combine(GameDir,RelPath);
        Assert.True(File.Exists(Full),$"ファイルが見つかりません: {RelPath}");
        Assert.True(new FileInfo(Full).Length>0,$"ファイルが空です: {RelPath}");
    }

    private static void AssertValidGlb(string FullPath){
        Assert.True(File.Exists(FullPath),$"GLB が存在しません: {FullPath}");
        var Bytes=File.ReadAllBytes(FullPath);
        Assert.True(Bytes.Length>=20);
        Assert.Equal("glTF",Encoding.ASCII.GetString(Bytes,0,4));
        Assert.Equal(2u,BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(4,4)));
    }

    private static void AssertValidPng(string FullPath){
        Assert.True(File.Exists(FullPath),$"PNG が存在しません: {FullPath}");
        var Bytes=File.ReadAllBytes(FullPath);
        Assert.True(Bytes.Length>=24&&Bytes[0]==0x89&&Bytes[1]=='P'&&Bytes[2]=='N'&&Bytes[3]=='G');
    }

    private static void AssertValidWav(string FullPath){
        Assert.True(File.Exists(FullPath),$"WAV が存在しません: {FullPath}");
        var Bytes=File.ReadAllBytes(FullPath);
        Assert.True(Bytes.Length>44);
        Assert.Equal("RIFF",Encoding.ASCII.GetString(Bytes,0,4));
        Assert.Equal("WAVE",Encoding.ASCII.GetString(Bytes,8,4));
    }

    private static string FindEngineRoot(){
        var Dir=new DirectoryInfo(AppContext.BaseDirectory);
        while(Dir!=null){
            if(File.Exists(Path.Combine(Dir.FullName,"AIGameEngine.slnx"))){return Dir.FullName;}
            Dir=Dir.Parent;
        }
        return Directory.GetCurrentDirectory();
    }
}
