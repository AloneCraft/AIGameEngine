using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

/// <summary>
/// タスク #4（ドッグフーディング通し検証）:
/// 実テンプレート（ThirdPerson）のゲームに対し、DCC 機能だけで
/// 3D モデル・材質・ドット絵・BGM/SE・カットシーンを一式生成→シーン配置→履歴記録・復元・世界観監査まで一気通貫で検証する。
/// </summary>
public sealed class DccDogfoodTests{
    [Fact]
    public void FullDccProductionPipelineBuildsCompleteGameAssetSet(){
        var TempRoot=Path.Combine(Path.GetTempPath(),"aige_dcc_dogfood_"+Guid.NewGuid().ToString("N"));
        var GamesRoot=Path.Combine(TempRoot,"Games");
        Directory.CreateDirectory(GamesRoot);
        var EngineRoot=FindEngineRoot();
        var Workspace=new GameWorkspace(EngineRoot,GamesRoot,null);
        try{
            const string GameName="DccDogfoodGame";
            Workspace.Create(GameName,"ThirdPerson");
            var GameDir=Workspace.GameDirectory(GameName);
            var ScenePath=Workspace.Inspect(GameName).Files
                .First(static F=>F.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)&&F.EndsWith(".json",StringComparison.OrdinalIgnoreCase));

            var History=new DccHistoryTree(new DccProjectState(),"初期 ThirdPerson ゲーム");

            // 1. 3D モデル 2 種（アーチ門・石柱）を生成＋自動最適化＋シーン配置
            var Arch=DccAiCommandService.GenerateGeometry(Workspace,GameName,"dcc_gate_arch","arch",Scale:1.2f,Blend:0.18f,PlaceInScene:true,ScenePath:ScenePath);
            Assert.True(Arch.VertexCount>0&&Arch.TriangleCount>0&&Arch.ClusterCount>0&&Arch.ColliderCount>0);
            Assert.NotNull(Arch.PlacedNodeId);
            AssertValidGlbFile(Path.Combine(GameDir,Arch.RelativePath));
            var ArchNode=History.Commit("3D モデル配置: dcc_gate_arch","Author",S=>{
                S.Sections["Geometry"]=new(StringComparer.Ordinal){["Arch"]=Arch.RelativePath,["ArchNodeId"]=Arch.PlacedNodeId!};
            });

            var Pillar=DccAiCommandService.GenerateGeometry(Workspace,GameName,"dcc_pillar_left","pillar",Scale:1.0f,Blend:0.12f,PlaceInScene:true,ScenePath:ScenePath);
            Assert.True(Pillar.VertexCount>0&&Pillar.TriangleCount>0);
            Assert.NotNull(Pillar.PlacedNodeId);
            AssertValidGlbFile(Path.Combine(GameDir,Pillar.RelativePath));

            // 2. シーン階層に 2 ノードが安定 ID で追加されていることを確認
            var SceneDoc=Workspace.Read(GameName,ScenePath);
            var Outline=SceneEditing.Outline(SceneDoc);
            Assert.Contains(Outline,N=>N.Id==Arch.PlacedNodeId&&N.Name=="dcc_gate_arch");
            Assert.Contains(Outline,N=>N.Id==Pillar.PlacedNodeId&&N.Name=="dcc_pillar_left");

            // 3. 材質レシピ＋3 バックエンドシェーダー（WGSL/HLSL/GLSL）
            var Material=DccAiCommandService.GenerateMaterial(
                Workspace,GameName,"moss_gate_stone",
                Red:0.42f,Green:0.46f,Blue:0.40f,Roughness:0.72f,Metallic:0.05f,
                PhysicsTag:"Stone",AudioTag:"Stone",ToonSteps:3,AddWeatheringLayer:true);
            Assert.Equal(3,Material.ShaderRelativePaths.Count);
            Assert.True(File.Exists(Path.Combine(GameDir,Material.RelativePath)));
            foreach(var ShaderRel in Material.ShaderRelativePaths){
                var ShaderFull=Path.Combine(GameDir,ShaderRel);
                Assert.True(File.Exists(ShaderFull));
                Assert.True(new FileInfo(ShaderFull).Length>0);
            }

            // 4. ドット絵アイコン PNG
            var Sprite=DccAiCommandService.GenerateSprite(Workspace,GameName,"quest_gem","gem","#7A5CFF",Size:16);
            var SpriteFull=Path.Combine(GameDir,Sprite.RelativePath);
            Assert.True(File.Exists(SpriteFull));
            var SpriteBytes=File.ReadAllBytes(SpriteFull);
            Assert.True(SpriteBytes.Length>8&&SpriteBytes[0]==0x89&&SpriteBytes[1]=='P'&&SpriteBytes[2]=='N'&&SpriteBytes[3]=='G');

            // 5. BGM（JSON＋WAV）＋AI 耳検査合格
            var Music=DccAiCommandService.GenerateMusic(Workspace,GameName,"village_theme",Bpm:118,Mood:"calm",Seconds:1.5f);
            Assert.True(Music.AiEarPassed);
            Assert.True(File.Exists(Path.Combine(GameDir,Music.RelativePath)));
            Assert.True(File.Exists(Path.Combine(GameDir,Music.WavRelativePath)));

            // 6. カットシーン書き出し（シーケンス JSON＋連番 PNG＋ステレオマルチトラック WAV＋マニフェスト）
            var Cutscene=DccAiCommandService.ExportTimelineSequence(
                Workspace,GameName,"opening_cutscene",LengthTicks:30,Fps:10,RenderMode:"PathTracingHighQuality");
            Assert.True(File.Exists(Path.Combine(GameDir,Cutscene.SequenceRelativePath)));
            Assert.True(Cutscene.FrameCount>=5);
            Assert.Equal(3,Cutscene.AudioTrackCount);
            Assert.True(Cutscene.DuckingApplied);
            Assert.True(Cutscene.AiEarPassed);
            Assert.True(File.Exists(Cutscene.ManifestPath));
            Assert.True(File.Exists(Cutscene.AudioWavPath));

            var WavBytes=File.ReadAllBytes(Cutscene.AudioWavPath);
            Assert.Equal((short)2,BinaryPrimitives.ReadInt16LittleEndian(WavBytes.AsSpan(22,2)));

            using(var Manifest=JsonDocument.Parse(File.ReadAllText(Cutscene.ManifestPath,Encoding.UTF8))){
                Assert.Equal("PathTracingHighQuality",Manifest.RootElement.GetProperty("renderMode").GetString());
                Assert.Equal(2,Manifest.RootElement.GetProperty("audioChannels").GetInt32());
                Assert.Equal(3,Manifest.RootElement.GetProperty("audioTrackCount").GetInt32());
                Assert.True(Manifest.RootElement.GetProperty("duckingApplied").GetBoolean());
            }

            // 7. 世界観監査・最適化レポート・履歴分岐＆AI 変更取消
            var StyleAudit=DccAiCommandService.AuditStyle("dcc_gate_arch","ToonFantasy",Saturation:0.42,Luminance:0.48,OutlineWidthMm:2.2,LoudnessLufs:Music.LoudnessLufs);
            Assert.NotNull(StyleAudit.Harmonized);
            var OptReport=DccAiCommandService.OptimizeGeometryReport("arch",Scale:1.2f);
            Assert.True(OptReport.TriangleCount>0&&OptReport.ClusterCount>0);

            var AiNode=History.Commit("AI: カットシーン書き出し","AI",S=>{
                S.Sections["Timeline"]=new(StringComparer.Ordinal){
                    ["Sequence"]=Cutscene.SequenceRelativePath,
                    ["Hash"]=Cutscene.DeterministicHash
                };
            },AiPromptId:"dogfood-ai-1");
            Assert.Equal(AiNode,History.CurrentNodeId);
            Assert.NotEmpty(History.CompareBranches([ArchNode,AiNode]));
            Assert.True(History.UndoAiPrompt("dogfood-ai-1"));
            Assert.Equal(ArchNode,History.CurrentNodeId);

            // 8. JSON 永続化往復
            var RoundTrip=DccHistoryTree.ReadJson(History.ToJson());
            Assert.Equal(History.Nodes.Count,RoundTrip.Nodes.Count);
        }finally{
            try{Directory.Delete(TempRoot,recursive:true);}catch{}
        }
    }

    private static void AssertValidGlbFile(string PathName){
        Assert.True(File.Exists(PathName),$"GLB が存在しません: {PathName}");
        var Bytes=File.ReadAllBytes(PathName);
        Assert.True(Bytes.Length>=20,"GLB が短すぎます。");
        Assert.Equal("glTF",Encoding.ASCII.GetString(Bytes,0,4));
        Assert.Equal(2u,BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(4,4)));
        Assert.Equal((uint)Bytes.Length,BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(8,4)));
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
