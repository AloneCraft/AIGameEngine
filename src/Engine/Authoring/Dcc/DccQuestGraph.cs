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

public sealed record DccQuestEdge(string FromNodeId,string ToNodeId,string ChoiceLabel=null!){
    /// <summary>道の見出し。指定しなければ、作るときの表示言語の「次へ」。</summary>
    public string ChoiceLabel{get;init;}=ChoiceLabel??T("次へ","Next","Siguiente","下一步","다음");
}

/// <summary>クエストの図。節（出来事）と、節から節への道を持つ。</summary>
public sealed class DccQuestGraphRecipe{
    public const string Folder="Assets/Quests";
    public const string Suffix=".quest.json";

    public required string Name{get;set;}
    public string QuestTitle{get;set;}=T("古代神殿の封印","Seal of the Ancient Temple","El sello del templo antiguo","古代神殿的封印","고대 신전의 봉인");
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
        if(Key is "branch_mystery" or "mystery" or "推理" or "misterio" or "추리"){
            return new DccQuestGraphRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"MysteryBranchQuest":Name,
                QuestTitle=T("消えた聖遺物の謎","The Mystery of the Missing Relic","El misterio de la reliquia desaparecida","消失圣物之谜","사라진 성유물의 수수께끼"),
                Nodes=[
                    new DccQuestNode{Id="start",Title=T("依頼受注","Take the request","Aceptar el encargo","接受委托","의뢰 받기"),Kind=DccQuestNodeKind.Start,X=30,Y=110,Speaker=T("村長","Village chief","Jefe de la aldea","村长","촌장"),TextJa=T("神殿の聖遺物が消えたのだ。調査を頼む。","The temple's relic has vanished. Please investigate.","La reliquia del templo ha desaparecido. Investígalo, por favor.","神殿的圣物不见了。拜托你去调查。","신전의 성유물이 사라졌네. 조사해 주게.")},
                    new DccQuestNode{Id="choice",Title=T("調査方針","How to investigate","Plan de investigación","调查方向","조사 방향"),Kind=DccQuestNodeKind.Choice,X=250,Y=110,TextJa=T("どこから調べる？","Where do you start looking?","¿Por dónde empiezas a investigar?","从哪里开始调查？","어디부터 조사할까?")},
                    new DccQuestNode{Id="clue",Title=T("足跡を発見","Footprints found","Huellas halladas","发现脚印","발자국 발견"),Kind=DccQuestNodeKind.Dialogue,X=480,Y=40,SetFlag="found_clue",Speaker=T("主人公","Protagonist","Protagonista","主角","주인공"),TextJa=T("怪しい泥の足跡を見つけた！","I found suspicious muddy footprints!","¡He encontrado huellas de barro sospechosas!","发现了可疑的泥脚印！","수상한 진흙 발자국을 찾았어!")},
                    new DccQuestNode{Id="guard",Title=T("衛兵に尋問","Question the guard","Interrogar al guardia","盘问卫兵","경비병 심문"),Kind=DccQuestNodeKind.Dialogue,X=480,Y=190,Speaker=T("衛兵","Guard","Guardia","卫兵","경비병"),TextJa=T("昨夜、黒い影が森へ逃げたのを見た。","Last night I saw a dark shadow flee into the forest.","Anoche vi una sombra negra huir al bosque.","昨晚我看见一个黑影逃进了森林。","어젯밤 검은 그림자가 숲으로 달아나는 걸 봤소.")},
                    new DccQuestNode{Id="true_end",Title=T("真実解明エンド","Truth revealed ending","Final: la verdad revelada","真相大白结局","진실 규명 엔딩"),Kind=DccQuestNodeKind.Ending,X=710,Y=40,RequiredFlag="found_clue",RewardItem=T("聖遺物の鍵","Relic key","Llave de la reliquia","圣物之钥","성유물의 열쇠"),RewardExp=500},
                    new DccQuestNode{Id="normal_end",Title=T("通常解決エンド","Ordinary ending","Final normal","普通解决结局","일반 해결 엔딩"),Kind=DccQuestNodeKind.Ending,X=710,Y=190,RewardItem=T("銀貨袋","Pouch of silver","Bolsa de plata","银币袋","은화 주머니"),RewardExp=200}
                ],
                Edges=[
                    new("start","choice",T("受注する","Accept","Aceptar","接受","수락한다")),
                    new("choice","clue",T("神殿の裏手を調べる","Search behind the temple","Registrar la parte trasera del templo","调查神殿后方","신전 뒤편을 조사한다")),
                    new("choice","guard",T("衛兵に話を聞く","Talk to the guard","Hablar con el guardia","向卫兵打听","경비병에게 묻는다")),
                    new("clue","true_end",T("証拠を突きつける","Present the evidence","Presentar las pruebas","出示证据","증거를 들이민다")),
                    new("guard","normal_end",T("森へ追う","Chase into the forest","Perseguir hacia el bosque","追进森林","숲으로 쫓아간다"))
                ]
            };
        }
        if(Key is not("main_quest" or "main" or "")){
            throw new ArgumentException(T($"クエストの見本「{Preset}」はありません。main_quest か branch_mystery を指定してください。",$"There is no quest sample “{Preset}”. Specify main_quest or branch_mystery.",$"No existe la muestra de misión “{Preset}”. Indica main_quest o branch_mystery.",$"没有任务示例“{Preset}”。请指定 main_quest 或 branch_mystery。",$"퀘스트 견본 '{Preset}'은(는) 없습니다. main_quest 또는 branch_mystery를 지정하세요."),nameof(Preset));
        }
        return new DccQuestGraphRecipe{
            Name=string.IsNullOrWhiteSpace(Name)?"AncientTempleQuest":Name,
            QuestTitle=T("古代神殿の封印","Seal of the Ancient Temple","El sello del templo antiguo","古代神殿的封印","고대 신전의 봉인"),
            Nodes=[
                new DccQuestNode{Id="start",Title=T("賢者の導き","The sage's guidance","La guía del sabio","贤者的指引","현자의 인도"),Kind=DccQuestNodeKind.Start,X=30,Y=110,Speaker=T("賢者","Sage","Sabio","贤者","현자"),TextJa=T("森の奥にある封印の祭壇へ向かうのだ。","Go to the sealing altar deep in the forest.","Ve al altar del sello, en lo profundo del bosque.","前往森林深处的封印祭坛吧。","숲 깊은 곳의 봉인 제단으로 가거라."),SetFlag="quest_started"},
                new DccQuestNode{Id="choice",Title=T("封印の選択","The sealing choice","La elección del sello","封印的抉择","봉인의 선택"),Kind=DccQuestNodeKind.Choice,X=250,Y=110,TextJa=T("祭壇のクリスタルをどうする？","What will you do with the crystal on the altar?","¿Qué harás con el cristal del altar?","祭坛上的水晶要怎么办？","제단의 크리스털을 어떻게 할까?")},
                new DccQuestNode{Id="purify",Title=T("光の浄化","Purification of light","Purificación de luz","光之净化","빛의 정화"),Kind=DccQuestNodeKind.QuestReward,X=480,Y=40,RequiredFlag="quest_started",SetFlag="temple_purified",RewardItem=T("光の剣","Sword of light","Espada de luz","光之剑","빛의 검"),RewardExp=420},
                new DccQuestNode{Id="seal",Title=T("再封印","Reseal","Volver a sellar","重新封印","재봉인"),Kind=DccQuestNodeKind.QuestReward,X=480,Y=190,RequiredFlag="quest_started",SetFlag="temple_sealed",RewardItem=T("守護の盾","Guardian shield","Escudo guardián","守护之盾","수호의 방패"),RewardExp=350},
                new DccQuestNode{Id="end_light",Title=T("光輝エンディング","Radiant ending","Final radiante","光辉结局","광휘 엔딩"),Kind=DccQuestNodeKind.Ending,X=710,Y=40,RequiredFlag="temple_purified"},
                new DccQuestNode{Id="end_guard",Title=T("守護エンディング","Guardian ending","Final del guardián","守护结局","수호 엔딩"),Kind=DccQuestNodeKind.Ending,X=710,Y=190,RequiredFlag="temple_sealed"}
            ],
            Edges=[
                new("start","choice",T("祭壇へ到達","Reach the altar","Llegar al altar","到达祭坛","제단에 도착")),
                new("choice","purify",T("光を注ぐ","Pour in light","Verter luz","注入光芒","빛을 붓는다")),
                new("choice","seal",T("魔力を封じる","Seal the magic","Sellar la magia","封住魔力","마력을 봉한다")),
                new("purify","end_light",T("完了","Done","Hecho","完成","완료")),
                new("seal","end_guard",T("完了","Done","Hecho","完成","완료"))
            ]
        };
    }

    /// <summary>始まりと終わりだけの、新しい図。</summary>
    public static DccQuestGraphRecipe CreateEmpty(string Name)=>new(){
        Name=Name,
        QuestTitle=Name,
        Nodes=[
            new DccQuestNode{Id="node1",Title=T("始まり","Start","Inicio","开始","시작"),Kind=DccQuestNodeKind.Start,X=30,Y=110},
            new DccQuestNode{Id="node2",Title=T("終わり","End","Final","结束","끝"),Kind=DccQuestNodeKind.Ending,X=230,Y=110}
        ],
        Edges=[new("node1","node2")]
    };
}
