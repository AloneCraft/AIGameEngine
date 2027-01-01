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

            // 2. ゲームが読む材質と、層を重ねる計算
            var Mat=DccAiCommandService.GenerateMaterial(Workspace,GameName,"moss_stone",0.4f,0.45f,0.42f,0.7f,0.05f,"Stone","Stone",ToonSteps:3);
            Assert.Equal("Assets/Materials/moss_stone.material.json",Mat.RelativePath);
            Assert.Equal(["Assets/Materials/moss_stone.cgesurface"],Mat.ShaderRelativePaths);
            Assert.Throws<ArgumentException>(()=>DccAiCommandService.GenerateMaterial(Workspace,GameName,"toon",ToonSteps:5));
            Assert.True(File.Exists(Path.Combine(GameDir,Mat.RelativePath)));

            // 3. ドット絵 PNG 生成
            var Sprite=DccAiCommandService.GenerateSprite(Workspace,GameName,"ruby_gem","gem","#FF4488",Size:16);
            Assert.Equal("Assets/Sprites/ruby_gem.png",Sprite.RelativePath);
            Assert.True(File.Exists(Path.Combine(GameDir,Sprite.RelativePath)));

            // 3b. 同じ名前で 2 回作っても、前の物を上書きしない。知らない値は、別の物で代用せずに断る
            var First=File.ReadAllBytes(Path.Combine(GameDir,Sprite.RelativePath));
            var Second=DccAiCommandService.GenerateSprite(Workspace,GameName,"ruby_gem","sword","#00FF88",Size:16);
            Assert.NotEqual(Sprite.RelativePath,Second.RelativePath);
            Assert.Equal(First,File.ReadAllBytes(Path.Combine(GameDir,Sprite.RelativePath)));
            Assert.NotEqual(Mat.RelativePath,DccAiCommandService.GenerateMaterial(Workspace,GameName,"moss_stone").RelativePath);
            Assert.Throws<ArgumentException>(()=>DccAiCommandService.GenerateSprite(Workspace,GameName,"x","ない柄"));
            Assert.Throws<ArgumentException>(()=>DccAiCommandService.GenerateSprite(Workspace,GameName,"x","gem",Size:4));
            Assert.Throws<ArgumentException>(()=>DccAiCommandService.GenerateShaderGraph(Workspace,GameName,"x","ない見本"));
            Assert.Throws<ArgumentException>(()=>DccAiCommandService.GeneratePostProcess(Workspace,GameName,"x","ない見本"));
            Assert.Throws<ArgumentException>(()=>DccAiCommandService.GenerateSeamlessTexture(Workspace,GameName,"x","ない見本"));

            // 3c. 画面で開いているシーンがあれば、そちらに置き、ファイルには触らない
            var OnDisk=Workspace.Read(GameName,ScenePath);
            var Opened=OnDisk with{Text=OnDisk.Text};
            var InScreen=DccAiCommandService.GenerateSprite(Workspace,GameName,"screen_gem",OpenScene:Place=>{
                Opened=Opened with{Text=Place(Opened).Text};
                return "開いているシーン";
            });
            Assert.Contains("screen_gem",Opened.Text);
            Assert.Equal(OnDisk.Text,Workspace.Read(GameName,ScenePath).Text);
            Assert.Contains("開いているシーン に置きました",InScreen.Summary);

            // 4. 音楽 JSON＋WAV 生成＋AI 耳検査
            var Music=DccAiCommandService.GenerateMusic(Workspace,GameName,"hero_theme",Bpm:132,Mood:"bright",Seconds:1.5f);
            Assert.Equal("Assets/Audio/hero_theme.music.json",Music.RelativePath);
            Assert.True(Music.AiEarPassed);
            Assert.True(File.Exists(Path.Combine(GameDir,Music.WavRelativePath)));

            // 5. 保存した演出の書き出し直し。保存した物がなければ、見本を作らずに断る
            Assert.Throws<InvalidOperationException>(()=>DccAiCommandService.ExportTimelineSequence(Workspace,GameName,"intro_cut"));
            DccAiCommandService.GenerateDialogueCutscene(Workspace,GameName,"intro_cut","hero_sage");
            var Export=DccAiCommandService.ExportTimelineSequence(Workspace,GameName,"intro_cut");
            Assert.Equal("Assets/Sequences/intro_cut.sequence.json",Export.SequenceRelativePath);
            Assert.Equal(3,Export.AudioTrackCount);
            Assert.Equal(3,Export.SubtitleCount);
            Assert.True(File.Exists(Path.Combine(GameDir,Export.AudioRelativePath)));

            // 6. 世界観の検査と軽量化は、ゲームにある物を測る
            Assert.True(DccAiCommandService.AuditStyle(Workspace,GameName).Measured>0);
            Assert.Empty(DccAiCommandService.OptimizeModel(Workspace,GameName).ModelPath);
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
