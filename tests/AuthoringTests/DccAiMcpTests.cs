using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

public sealed class DccAiMcpTests{
    [Fact]
    public void DccAiCommandServiceGeneratesAssetsPlacesSceneAndAudits(){
        var TempRoot=Path.Combine(Path.GetTempPath(),"aige_dcc_ai_"+Guid.NewGuid().ToString("N"));
        var GamesRoot=Path.Combine(TempRoot,"Games");
        Directory.CreateDirectory(GamesRoot);
        var EngineRoot=FindEngineRoot();
        var Workspace=new GameWorkspace(EngineRoot,GamesRoot,null);
        try{
            var GameName="DccAiTest";
            Workspace.Create(GameName,"ThirdPerson");
            var GameDir=Workspace.GameDirectory(GameName);
            var ScenePath=Workspace.Inspect(GameName).Files.First(static F=>F.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)&&F.EndsWith(".json",StringComparison.OrdinalIgnoreCase));

            // 1. 3D モデル GLB 生成＋自動最適化＋シーン配置
            var Geo=DccAiCommandService.GenerateGeometry(Workspace,GameName,"stone_pillar","pillar",Scale:1.0f,Blend:0.15f,PlaceInScene:true,ScenePath:ScenePath);
            Assert.Equal("Assets/Models/stone_pillar.glb",Geo.RelativePath);
            Assert.True(Geo.VertexCount>0&&Geo.TriangleCount>0);
            Assert.True(File.Exists(Path.Combine(GameDir,Geo.RelativePath)));
            Assert.NotNull(Geo.PlacedNodeId);
            Assert.Contains("stone_pillar",Workspace.Read(GameName,ScenePath).Text);

            // 2. 材質レシピ＋WGSL/HLSL/GLSL 出力
            var Mat=DccAiCommandService.GenerateMaterial(Workspace,GameName,"moss_stone",0.4f,0.45f,0.42f,0.7f,0.05f,"Stone","Stone",ToonSteps:3);
            Assert.Equal("Assets/Materials/moss_stone.material.json",Mat.RelativePath);
            Assert.Equal(3,Mat.ShaderRelativePaths.Count);
            Assert.True(File.Exists(Path.Combine(GameDir,Mat.RelativePath)));

            // 3. ドット絵 PNG 生成
            var Sprite=DccAiCommandService.GenerateSprite(Workspace,GameName,"ruby_gem","gem","#FF4488",Size:16);
            Assert.Equal("Assets/Sprites/ruby_gem.png",Sprite.RelativePath);
            Assert.True(File.Exists(Path.Combine(GameDir,Sprite.RelativePath)));

            // 4. 音楽 JSON＋WAV 生成＋AI 耳検査
            var Music=DccAiCommandService.GenerateMusic(Workspace,GameName,"hero_theme",Bpm:132,Mood:"bright",Seconds:1.5f);
            Assert.Equal("Assets/Audio/hero_theme.music.json",Music.RelativePath);
            Assert.True(Music.AiEarPassed);
            Assert.True(File.Exists(Path.Combine(GameDir,Music.WavRelativePath)));

            // 5. タイムライン書き出し（高品質 PT＋ステレオマルチトラック WAV）
            var Export=DccAiCommandService.ExportTimelineSequence(Workspace,GameName,"intro_cut",LengthTicks:30,Fps:10,RenderMode:"PathTracingHighQuality");
            Assert.Equal("Assets/Sequences/intro_cut.sequence.json",Export.SequenceRelativePath);
            Assert.Equal(3,Export.AudioTrackCount);
            Assert.True(Export.DuckingApplied);
            Assert.True(Export.AiEarPassed);
            Assert.True(File.Exists(Export.ManifestPath));
            Assert.True(File.Exists(Export.AudioWavPath));

            // 6. 世界観監査＆自動最適化レポート
            var StyleOk=DccAiCommandService.AuditStyle("hero_asset","ToonFantasy",Saturation:0.5,Luminance:0.5,OutlineWidthMm:2.0,LoudnessLufs:-16.0);
            Assert.True(StyleOk.Passed);
            var StyleWarn=DccAiCommandService.AuditStyle("bad_asset","ToonFantasy",Saturation:0.99,Luminance:0.5,OutlineWidthMm:2.0,LoudnessLufs:-16.0);
            Assert.False(StyleWarn.Passed);
            Assert.NotEmpty(StyleWarn.Violations);
            Assert.Equal(0.78,StyleWarn.Harmonized.Saturation!.Value,3);

            var Opt=DccAiCommandService.OptimizeGeometryReport("arch",Scale:1.0f);
            Assert.True(Opt.TriangleCount>0&&Opt.ClusterCount>0);
        }finally{
            try{Directory.Delete(TempRoot,recursive:true);}catch{}
        }
    }

    [Fact]
    public void NaturalLanguageParserMatchesDccCommandsAndIgnoresRegularCodePrompts(){
        var Geo=DccAiCommandService.TryParseNaturalCommand("「ancient_pillar」の石柱を作って");
        Assert.NotNull(Geo);
        Assert.Equal(DccAiCommandKind.Geometry,Geo!.Kind);
        Assert.Equal("ancient_pillar",Geo.AssetName);
        Assert.Equal("pillar",Geo.Variant);

        var Explicit=DccAiCommandService.TryParseNaturalCommand("/dcc sprite mana_gem gem #44AAFF");
        Assert.NotNull(Explicit);
        Assert.Equal(DccAiCommandKind.Sprite,Explicit!.Kind);
        Assert.Equal("mana_gem",Explicit.AssetName);
        Assert.Equal("#44AAFF",Explicit.ColorHex);

        var Style=DccAiCommandService.TryParseNaturalCommand("世界観チェックして");
        Assert.NotNull(Style);
        Assert.Equal(DccAiCommandKind.StyleAudit,Style!.Kind);

        // 複数アセット一括生成
        var Batch=DccAiCommandService.TryParseNaturalCommands("「ruin」の石柱と材質とBGMをセットで作って");
        Assert.Equal(3,Batch.Count);
        Assert.Equal(DccAiCommandKind.Geometry,Batch[0].Kind);
        Assert.Equal("ruin",Batch[0].AssetName);
        Assert.Equal(DccAiCommandKind.Material,Batch[1].Kind);
        Assert.Equal("ruin_mat",Batch[1].AssetName);
        Assert.Equal(DccAiCommandKind.Music,Batch[2].Kind);
        Assert.Equal("ruin_bgm",Batch[2].AssetName);

        // Undo / Redo / AI 案取消
        Assert.Equal(DccAiCommandKind.Undo,DccAiCommandService.TryParseNaturalCommand("元に戻して")!.Kind);
        Assert.Equal(DccAiCommandKind.Redo,DccAiCommandService.TryParseNaturalCommand("やり直して")!.Kind);
        Assert.Equal(DccAiCommandKind.UndoAi,DccAiCommandService.TryParseNaturalCommand("AI案を取り消して")!.Kind);
        Assert.Equal(DccAiCommandKind.Undo,DccAiCommandService.TryParseNaturalCommand("/dcc undo")!.Kind);
        Assert.Equal(DccAiCommandKind.Redo,DccAiCommandService.TryParseNaturalCommand("/dcc redo")!.Kind);
        Assert.Equal(DccAiCommandKind.UndoAi,DccAiCommandService.TryParseNaturalCommand("/dcc undo-ai")!.Kind);

        // 通常の C# 実装依頼には誤爆しない
        Assert.Null(DccAiCommandService.TryParseNaturalCommand("プレイヤーのジャンプ力を 2 倍にして"));
        Assert.Null(DccAiCommandService.TryParseNaturalCommand("敵が近づいたら攻撃するシステムを C# で書いて"));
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
