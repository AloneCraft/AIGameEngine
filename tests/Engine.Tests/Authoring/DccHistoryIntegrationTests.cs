using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

public sealed class DccHistoryIntegrationTests{
    [Fact]
    public void SharedHistoryTreeTracksDccEditsBranchesAndRestoresTimelineState(){
        var InitialSeq=new DccSequenceAsset{
            SequenceId="seq-main",
            LengthTicks=120,
            ScalarTracks=[
                new DccScalarTrack{TargetPath="Camera.Fov",Keys=[new(0,55.0),new(120,55.0)]}
            ]
        };
        var InitialState=new DccProjectState();
        InitialState.Sections["Timeline"]=new(StringComparer.Ordinal){
            ["SequenceJson"]=InitialSeq.ToJson(),
            ["TrackCount"]="1"
        };

        var Tree=new DccHistoryTree(InitialState,"初期シーン");

        // 1. 造形・材質の保存履歴を記録
        var GeoNode=Tree.Commit("3D モデル保存: stone_pillar","Author",S=>{
            S.Sections["Geometry"]=new(StringComparer.Ordinal){["LastAsset"]="Assets/Models/stone_pillar.glb"};
        });

        // 2. タイムラインへトラック追加したスナップショットを記録
        var EditedSeq=new DccSequenceAsset{
            SequenceId="seq-main",
            LengthTicks=180,
            ScalarTracks=[
                new DccScalarTrack{TargetPath="Camera.Fov",Keys=[new(0,55.0),new(90,42.0),new(180,55.0)]},
                new DccScalarTrack{TargetPath="Performance.MouthOpen",Keys=[new(0,0.0),new(60,0.8)]}
            ]
        };
        var TimelineNode=Tree.Commit("実写／音声演技を反映","Author",S=>{
            S.Sections["Timeline"]=new(StringComparer.Ordinal){
                ["SequenceJson"]=EditedSeq.ToJson(),
                ["TrackCount"]="2"
            };
        });

        // 3. AI 変更を記録して一括取消
        var AiNode=Tree.Commit("AI: Material (moss_stone)","AI",S=>{
            S.Sections["Material"]=new(StringComparer.Ordinal){["LastAsset"]="Assets/Materials/moss_stone.material.json"};
        },AiPromptId:"ai-1");

        Assert.Equal(AiNode,Tree.CurrentNodeId);
        Assert.True(Tree.UndoAiPrompt("ai-1"));
        Assert.Equal(TimelineNode,Tree.CurrentNodeId);
        Assert.Equal("2",Tree.CurrentState.Sections["Timeline"]["TrackCount"]);

        // 4. 分岐切替で初期状態へ戻り、タイムライン JSON から復元できることを確認
        Assert.True(Tree.SwitchTo(GeoNode));
        var RestoredSeq=DccSequenceAsset.ReadJson(Tree.CurrentState.Sections["Timeline"]["SequenceJson"]);
        Assert.Equal(120,RestoredSeq.LengthTicks);
        Assert.Single(RestoredSeq.ScalarTracks);

        // 5. 差分比較＆チェリーピック統合
        var Diffs=Tree.CompareBranches([GeoNode,TimelineNode]);
        Assert.Contains(Diffs,static D=>D.Section=="Timeline"&&D.Key=="TrackCount");

        var MergedId=Tree.MergeCherryPick(GeoNode,new Dictionary<string,string>{["Timeline"]=TimelineNode},"統合: Timeline");
        Assert.Equal(MergedId,Tree.CurrentNodeId);
        Assert.Equal("2",Tree.CurrentState.Sections["Timeline"]["TrackCount"]);
        Assert.Equal("Assets/Models/stone_pillar.glb",Tree.CurrentState.Sections["Geometry"]["LastAsset"]);

        // 6. JSON 往復永続化およびディスク自動保存・復元
        var Reloaded=DccHistoryTree.ReadJson(Tree.ToJson());
        Assert.Equal(Tree.Nodes.Count,Reloaded.Nodes.Count);
        Assert.Equal(MergedId,Reloaded.CurrentNodeId);

        var TempDir=Path.Combine(Path.GetTempPath(),"aige_hist_"+Guid.NewGuid().ToString("N"));
        try{
            var HistFile=Path.Combine(TempDir,".cge","dcc-history.json");
            Tree.SaveToFile(HistFile);
            Assert.True(File.Exists(HistFile));
            var DiskLoaded=DccHistoryTree.TryLoadFromFile(HistFile);
            Assert.NotNull(DiskLoaded);
            Assert.Equal(Tree.Nodes.Count,DiskLoaded!.Nodes.Count);
            Assert.Equal(MergedId,DiskLoaded.CurrentNodeId);

            // 破損 JSON でも例外を投げず null を返す
            var BrokenFile=Path.Combine(TempDir,".cge","broken.json");
            File.WriteAllText(BrokenFile,"{not-valid-json");
            Assert.Null(DccHistoryTree.TryLoadFromFile(BrokenFile));
        }finally{
            try{Directory.Delete(TempDir,recursive:true);}catch{}
        }
    }
}
