using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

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

/// <summary>クエストの図。節（出来事）と、節から節への道を持つ。</summary>
public sealed class DccQuestGraphRecipe{
    public const string Folder="Assets/Quests";
    public const string Suffix=".quest.json";

    public required string Name{get;set;}
    public string QuestTitle{get;set;}="古代神殿の封印";
    public List<DccQuestNode> Nodes{get;set;}=[];
    public List<DccQuestEdge> Edges{get;set;}=[];
    /// <summary>図の中の節ではなく、ゲームのコードやシーンの物が立てる旗。</summary>
    public List<string> OutsideFlags{get;set;}=[];

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccQuestGraphRecipe);

    public static DccQuestGraphRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        var Recipe=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccQuestGraphRecipe);
        if(Recipe?.Nodes==null||Recipe.Edges==null){throw new InvalidDataException(T("クエストの編集データではありません。","This is not quest edit data.","No son datos de edición de una misión.","不是任务编辑数据。","퀘스트 편집 데이터가 아닙니다."));}
        return Recipe;
    }

    public static DccQuestGraphRecipe CreatePreset(string Preset="main_quest",string? Name=null){
        var Key=(Preset??"").Trim().ToLowerInvariant();
        if(Key is "branch_mystery" or "mystery" or "推理"){
            return new DccQuestGraphRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"MysteryBranchQuest":Name,
                QuestTitle="消えた聖遺物の謎",
                Nodes=[
                    new DccQuestNode{Id="start",Title="依頼受注",Kind=DccQuestNodeKind.Start,X=30,Y=110,Speaker="村長",TextJa="神殿の聖遺物が消えたのだ。調査を頼む。"},
                    new DccQuestNode{Id="choice",Title="調査方針",Kind=DccQuestNodeKind.Choice,X=250,Y=110,TextJa="どこから調べる？"},
                    new DccQuestNode{Id="clue",Title="足跡を発見",Kind=DccQuestNodeKind.Dialogue,X=480,Y=40,SetFlag="found_clue",Speaker="主人公",TextJa="怪しい泥の足跡を見つけた！"},
                    new DccQuestNode{Id="guard",Title="衛兵に尋問",Kind=DccQuestNodeKind.Dialogue,X=480,Y=190,Speaker="衛兵",TextJa="昨夜、黒い影が森へ逃げたのを見た。"},
                    new DccQuestNode{Id="true_end",Title="真実解明エンド",Kind=DccQuestNodeKind.Ending,X=710,Y=40,RequiredFlag="found_clue",RewardItem="聖遺物の鍵",RewardExp=500},
                    new DccQuestNode{Id="normal_end",Title="通常解決エンド",Kind=DccQuestNodeKind.Ending,X=710,Y=190,RewardItem="銀貨袋",RewardExp=200}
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
        if(Key is not("main_quest" or "main" or "")){
            throw new ArgumentException(T($"クエストの見本「{Preset}」はありません。main_quest か branch_mystery を指定してください。",$"There is no quest sample “{Preset}”. Specify main_quest or branch_mystery.",$"No existe la muestra de misión “{Preset}”. Indica main_quest o branch_mystery.",$"没有任务示例“{Preset}”。请指定 main_quest 或 branch_mystery。",$"퀘스트 견본 '{Preset}'은(는) 없습니다. main_quest 또는 branch_mystery를 지정하세요."),nameof(Preset));
        }
        return new DccQuestGraphRecipe{
            Name=string.IsNullOrWhiteSpace(Name)?"AncientTempleQuest":Name,
            QuestTitle="古代神殿の封印",
            Nodes=[
                new DccQuestNode{Id="start",Title="賢者の導き",Kind=DccQuestNodeKind.Start,X=30,Y=110,Speaker="賢者",TextJa="森の奥にある封印の祭壇へ向かうのだ。",SetFlag="quest_started"},
                new DccQuestNode{Id="choice",Title="封印の選択",Kind=DccQuestNodeKind.Choice,X=250,Y=110,TextJa="祭壇のクリスタルをどうする？"},
                new DccQuestNode{Id="purify",Title="光の浄化",Kind=DccQuestNodeKind.QuestReward,X=480,Y=40,RequiredFlag="quest_started",SetFlag="temple_purified",RewardItem="光の剣",RewardExp=420},
                new DccQuestNode{Id="seal",Title="再封印",Kind=DccQuestNodeKind.QuestReward,X=480,Y=190,RequiredFlag="quest_started",SetFlag="temple_sealed",RewardItem="守護の盾",RewardExp=350},
                new DccQuestNode{Id="end_light",Title="光輝エンディング",Kind=DccQuestNodeKind.Ending,X=710,Y=40,RequiredFlag="temple_purified"},
                new DccQuestNode{Id="end_guard",Title="守護エンディング",Kind=DccQuestNodeKind.Ending,X=710,Y=190,RequiredFlag="temple_sealed"}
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

    /// <summary>始まりと終わりだけの、新しい図。</summary>
    public static DccQuestGraphRecipe CreateEmpty(string Name)=>new(){
        Name=Name,
        QuestTitle=Name,
        Nodes=[
            new DccQuestNode{Id="node1",Title="始まり",Kind=DccQuestNodeKind.Start,X=30,Y=110},
            new DccQuestNode{Id="node2",Title="終わり",Kind=DccQuestNodeKind.Ending,X=230,Y=110}
        ],
        Edges=[new("node1","node2")]
    };
}
