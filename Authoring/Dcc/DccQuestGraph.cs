using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public enum DccQuestNodeKind{
    Start,
    Dialogue,
    Choice,
    Condition,
    QuestReward,
    Ending
}

public sealed class DccQuestNode{
    public required string Id{get;set;}
    public required string Title{get;set;}
    public DccQuestNodeKind Kind{get;set;}
    public float X{get;set;}
    public float Y{get;set;}
    public string Speaker{get;set;}="";
    public string TextJa{get;set;}="";
    public string RequiredFlag{get;set;}="";
    public string SetFlag{get;set;}="";
    public string RewardItem{get;set;}="";
    public int RewardExp{get;set;}
}

public sealed record DccQuestEdge(string FromNodeId,string ToNodeId,string ChoiceLabel="次へ");

/// <summary>
/// #1 クエスト・分岐シナリオ＆フラグ整合性エディタのレシピ。
/// 到達不能エンディング・デッドロック（詰み）・未定義フラグを自動検査できる。
/// </summary>
public sealed class DccQuestGraphRecipe{
    public required string Name{get;set;}
    public string QuestTitle{get;set;}="古代神殿の封印";
    public List<DccQuestNode> Nodes{get;set;}=[];
    public List<DccQuestEdge> Edges{get;set;}=[];

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccQuestGraphRecipe);

    public static DccQuestGraphRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        return JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccQuestGraphRecipe)
            ??throw new InvalidOperationException("クエストグラフレシピの読み込みに失敗しました。");
    }

    public static DccQuestGraphRecipe CreatePreset(string Preset="main_quest",string? Name=null){
        var Key=(Preset??"").Trim().ToLowerInvariant();
        if(Key is "branch_mystery" or "mystery" or "推理"){
            return new DccQuestGraphRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"MysteryBranchQuest":Name,
                QuestTitle="消えた聖遺物の謎",
                Nodes=[
                    new DccQuestNode{Id="start",Title="依頼受注",Kind=DccQuestNodeKind.Start,X=30,Y=110,Speaker="村長",TextJa="神殿の聖遺物が消えたのだ。調査を頼む。"},
                    new DccQuestNode{Id="choice",Title="調査方針",Kind=DccQuestNodeKind.Choice,X=200,Y=110,TextJa="どこから調べる？"},
                    new DccQuestNode{Id="clue",Title="足跡を発見",Kind=DccQuestNodeKind.Dialogue,X=380,Y=40,SetFlag="found_clue",Speaker="主人公",TextJa="怪しい泥の足跡を見つけた！"},
                    new DccQuestNode{Id="guard",Title="衛兵に尋問",Kind=DccQuestNodeKind.Dialogue,X=380,Y=190,Speaker="衛兵",TextJa="昨夜、黒い影が森へ逃げたのを見た。"},
                    new DccQuestNode{Id="true_end",Title="真実解明エンド",Kind=DccQuestNodeKind.Ending,X=580,Y=40,RequiredFlag="found_clue",RewardItem="聖遺物の鍵",RewardExp=500},
                    new DccQuestNode{Id="normal_end",Title="通常解決エンド",Kind=DccQuestNodeKind.Ending,X=580,Y=190,RewardItem="銀貨袋",RewardExp=200}
                ],
                Edges=[
                    new("start","choice","受注する"),
                    new("choice","clue","神殿の裏手を調べる"),
                    new("choice","guard","衛兵に話を聞く"),
                    new("clue","true_end","証拠を突きつける"),
                    new("guard","normal_end","森へ追う")
                ]
            };
        }
        return new DccQuestGraphRecipe{
            Name=string.IsNullOrWhiteSpace(Name)?"AncientTempleQuest":Name,
            QuestTitle="古代神殿の封印",
            Nodes=[
                new DccQuestNode{Id="start",Title="賢者の導き",Kind=DccQuestNodeKind.Start,X=30,Y=110,Speaker="賢者",TextJa="森の奥にある封印の祭壇へ向かうのだ。",SetFlag="quest_started"},
                new DccQuestNode{Id="choice",Title="封印の選択",Kind=DccQuestNodeKind.Choice,X=200,Y=110,TextJa="祭壇のクリスタルをどうする？"},
                new DccQuestNode{Id="purify",Title="光の浄化",Kind=DccQuestNodeKind.QuestReward,X=390,Y=40,RequiredFlag="quest_started",SetFlag="temple_purified",RewardItem="光の剣",RewardExp=420},
                new DccQuestNode{Id="seal",Title="再封印",Kind=DccQuestNodeKind.QuestReward,X=390,Y=190,RequiredFlag="quest_started",SetFlag="temple_sealed",RewardItem="守護の盾",RewardExp=350},
                new DccQuestNode{Id="end_light",Title="光輝エンディング",Kind=DccQuestNodeKind.Ending,X=590,Y=40,RequiredFlag="temple_purified"},
                new DccQuestNode{Id="end_guard",Title="守護エンディング",Kind=DccQuestNodeKind.Ending,X=590,Y=190,RequiredFlag="temple_sealed"}
            ],
            Edges=[
                new("start","choice","祭壇へ到達"),
                new("choice","purify","光を注ぐ"),
                new("choice","seal","魔力を封じる"),
                new("purify","end_light","完了"),
                new("seal","end_guard","完了")
            ]
        };
    }
}

public sealed record DccQuestAuditReport(
    int NodeCount,
    int EdgeCount,
    int EndingCount,
    int ReachableEndingCount,
    IReadOnlyList<string> UnreachableNodeIds,
    IReadOnlyList<string> DeadlockNodeIds,
    IReadOnlyList<string> UndefinedFlags,
    bool Passed,
    string Summary);

/// <summary>
/// クエスト・分岐シナリオの到達性・デッドロック・フラグ整合性検査エンジン。
/// </summary>
public static class DccQuestGraphAnalyzer{
    public static DccQuestAuditReport Audit(DccQuestGraphRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var ById=Recipe.Nodes.ToDictionary(static N=>N.Id,StringComparer.Ordinal);
        var Outgoing=Recipe.Edges.ToLookup(static E=>E.FromNodeId,StringComparer.Ordinal);
        var Start=Recipe.Nodes.FirstOrDefault(static N=>N.Kind==DccQuestNodeKind.Start)??Recipe.Nodes.FirstOrDefault();

        var Visited=new HashSet<string>(StringComparer.Ordinal);
        var DefinedFlags=new HashSet<string>(StringComparer.Ordinal);
        if(Start!=null){
            var Queue=new Queue<string>();
            Queue.Enqueue(Start.Id);
            Visited.Add(Start.Id);
            while(Queue.Count>0){
                var Cur=Queue.Dequeue();
                if(ById.TryGetValue(Cur,out var Node)&&!string.IsNullOrWhiteSpace(Node.SetFlag)){
                    DefinedFlags.Add(Node.SetFlag);
                }
                foreach(var E in Outgoing[Cur]){
                    if(ById.ContainsKey(E.ToNodeId)&&Visited.Add(E.ToNodeId)){
                        Queue.Enqueue(E.ToNodeId);
                    }
                }
            }
        }

        var Unreachable=Recipe.Nodes.Where(N=>!Visited.Contains(N.Id)).Select(static N=>N.Id).ToArray();
        var Deadlocks=Recipe.Nodes
            .Where(N=>Visited.Contains(N.Id)&&N.Kind!=DccQuestNodeKind.Ending&&!Outgoing[N.Id].Any())
            .Select(static N=>N.Id)
            .ToArray();
        var UndefinedFlags=Recipe.Nodes
            .Where(N=>!string.IsNullOrWhiteSpace(N.RequiredFlag)&&!DefinedFlags.Contains(N.RequiredFlag))
            .Select(static N=>N.RequiredFlag)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var Endings=Recipe.Nodes.Where(static N=>N.Kind==DccQuestNodeKind.Ending).ToArray();
        var ReachableEndings=Endings.Count(E=>Visited.Contains(E.Id));
        var Passed=Endings.Length>0&&ReachableEndings==Endings.Length&&Unreachable.Length==0&&Deadlocks.Length==0&&UndefinedFlags.Length==0;
        var Summary=$"シナリオ監査「{Recipe.QuestTitle}」: {Recipe.Nodes.Count}ノード / 到達エンディング {ReachableEndings}/{Endings.Length} / 詰み {Deadlocks.Length}件 / 未定義フラグ {UndefinedFlags.Length}件 → {(Passed?"合格":"要修正")}";
        return new DccQuestAuditReport(Recipe.Nodes.Count,Recipe.Edges.Count,Endings.Length,ReachableEndings,Unreachable,Deadlocks,UndefinedFlags,Passed,Summary);
    }

    public static DccDialogueScript ExportToDialogueScript(DccQuestGraphRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Lines=Recipe.Nodes
            .Where(static N=>!string.IsNullOrWhiteSpace(N.TextJa))
            .Select(N=>new DccDialogueLine{
                Speaker=string.IsNullOrWhiteSpace(N.Speaker)?"ナレーター":N.Speaker,
                TextJa=N.TextJa,
                TextEn=$"[EN] {N.Title}",
                Emotion=N.Kind==DccQuestNodeKind.Choice?DccDialogueEmotion.Surprise:DccDialogueEmotion.Neutral
            })
            .ToList();
        if(Lines.Count==0){
            Lines.Add(new DccDialogueLine{Speaker="賢者",TextJa=Recipe.QuestTitle,TextEn="Quest Start",Emotion=DccDialogueEmotion.Neutral});
        }
        return new DccDialogueScript{Title=Recipe.Name,Lines=Lines};
    }
}
