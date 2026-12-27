using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccHistoryMultiverseSpec {
    private static DccProjectState CreateBaseState(){
        return new DccProjectState{
            Sections=new Dictionary<string,Dictionary<string,string>>(StringComparer.Ordinal){
                ["Lighting"]=new(StringComparer.Ordinal){["Mood"]="Day",["Exposure"]="1.0"},
                ["Character"]=new(StringComparer.Ordinal){["Style"]="Toon",["Height"]="1.70"},
                ["Audio"]=new(StringComparer.Ordinal){["Bgm"]="ForestCalm",["Bpm"]="110"}
            }
        };
    }

    [Fact,Trait("Category","Unit")]public void UndoAndAutoBranch_PreservesBothPathsAndRestoresViaJson(){
        var Tree=new DccHistoryTree(CreateBaseState(),"Start");
        var StartId=Tree.CurrentNodeId;
        var BranchA=Tree.Commit("Sunset look","Human",static State=>{
            State.Sections["Lighting"]["Mood"]="Sunset";
        });
        Assert.Equal("Sunset",Tree.CurrentState.Sections["Lighting"]["Mood"]);
        Assert.True(Tree.Undo());
        Assert.Equal(StartId,Tree.CurrentNodeId);
        {
            //Undoした位置から別編集を確定すると自動分岐が作られ、元の経路も残る
            var BranchB=Tree.Commit("Night rain look","AI",static State=>{
                State.Sections["Lighting"]["Mood"]="RainyNight";
            },AiPromptId:"prompt-1");
            Assert.NotEqual(BranchA,BranchB);
            Assert.Equal(2,Tree.Nodes[StartId].Children.Count);
            Assert.True(Tree.SwitchTo(BranchA));
            Assert.Equal("Sunset",Tree.CurrentState.Sections["Lighting"]["Mood"]);
            Assert.True(Tree.Undo());
            //分岐点でRedoすると最後に通った経路（BranchA）へ戻る
            Assert.True(Tree.Redo());
            Assert.Equal(BranchA,Tree.CurrentNodeId);
        }
        {
            //JSON保存と復元後も全ブランチと現在位置・最終経路が再現する
            var Json=Tree.ToJson();
            var Restored=DccHistoryTree.ReadJson(Json);
            Assert.Equal(Tree.CurrentNodeId,Restored.CurrentNodeId);
            Assert.Equal(Tree.Nodes.Count,Restored.Nodes.Count);
            Assert.True(Restored.Undo());
            Assert.True(Restored.Redo());
            Assert.Equal(BranchA,Restored.CurrentNodeId);
        }
    }

    [Fact,Trait("Category","Unit")]public void UndoAiPrompt_RevertsEntireMultiDomainBatch(){
        var Tree=new DccHistoryTree(CreateBaseState(),"Start");
        var BeforeAi=Tree.CurrentNodeId;
        Tree.Commit("AI: update door shape","AI",static State=>{
            State.Sections["Character"]["Height"]="1.85";
        },AiPromptId:"ai-door-01");
        Tree.Commit("AI: update door audio","AI",static State=>{
            State.Sections["Audio"]["Bgm"]="HeavyCastle";
        },AiPromptId:"ai-door-01");
        Assert.Equal("1.85",Tree.CurrentState.Sections["Character"]["Height"]);
        Assert.Equal("HeavyCastle",Tree.CurrentState.Sections["Audio"]["Bgm"]);
        {
            //1回のAI指示IDで複数分野の変更を一括取消できる
            Assert.True(Tree.UndoAiPrompt("ai-door-01"));
            Assert.Equal(BeforeAi,Tree.CurrentNodeId);
            Assert.Equal("1.70",Tree.CurrentState.Sections["Character"]["Height"]);
            Assert.Equal("ForestCalm",Tree.CurrentState.Sections["Audio"]["Bgm"]);
        }
    }

    [Fact,Trait("Category","Unit")]public void Multiverse_CompareAndCherryPickMergeCombinesSelectedSectionsOnly(){
        var Tree=new DccHistoryTree(CreateBaseState(),"Base");
        var BaseId=Tree.CurrentNodeId;
        var BranchA=Tree.Commit("Branch A: Sunset + Tall","AI",static State=>{
            State.Sections["Lighting"]["Mood"]="Sunset";
            State.Sections["Character"]["Height"]="1.95";
        });
        Tree.SwitchTo(BaseId);
        var BranchB=Tree.Commit("Branch B: Cyber Character","AI",static State=>{
            State.Sections["Character"]["Style"]="Cyber";
            State.Sections["Character"]["Height"]="1.80";
        });
        Tree.SwitchTo(BaseId);
        var BranchC=Tree.Commit("Branch C: Battle BGM","AI",static State=>{
            State.Sections["Audio"]["Bgm"]="EpicBattle";
            State.Sections["Audio"]["Bpm"]="140";
        });
        {
            //並列比較で差分項目が検出される
            var Diffs=Tree.CompareBranches([BranchA,BranchB,BranchC]);
            Assert.Contains(Diffs,static Entry=>Entry.Section=="Lighting"&&Entry.Key=="Mood");
            Assert.Contains(Diffs,static Entry=>Entry.Section=="Character"&&Entry.Key=="Style");
            Assert.Contains(Diffs,static Entry=>Entry.Section=="Audio"&&Entry.Key=="Bgm");
        }
        {
            //照明はA、キャラはB、音はCでいいとこ取り合成できる
            var MergedId=Tree.MergeCherryPick(
                BaseId,
                new Dictionary<string,string>(StringComparer.Ordinal){
                    ["Lighting"]=BranchA,
                    ["Character"]=BranchB,
                    ["Audio"]=BranchC
                },
                "Merged Best");
            Assert.Equal(MergedId,Tree.CurrentNodeId);
            Assert.Equal("Sunset",Tree.CurrentState.Sections["Lighting"]["Mood"]);
            Assert.Equal("1.0",Tree.CurrentState.Sections["Lighting"]["Exposure"]);
            Assert.Equal("Cyber",Tree.CurrentState.Sections["Character"]["Style"]);
            Assert.Equal("1.80",Tree.CurrentState.Sections["Character"]["Height"]);
            Assert.Equal("EpicBattle",Tree.CurrentState.Sections["Audio"]["Bgm"]);
            Assert.Equal("140",Tree.CurrentState.Sections["Audio"]["Bpm"]);
        }
    }
}
