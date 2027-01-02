using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <param name="NodeId">直す節。図の全体の話なら空。</param>
public sealed record DccQuestProblem(string NodeId,string Text);

/// <param name="Problems">直す必要のある所。</param>
/// <param name="EndlessNodeIds">進み続けられるが、どう選んでも終わりに着けない節。</param>
/// <param name="Checked">全部の進み方を調べ終えたか。</param>
public sealed record DccQuestAuditReport(
    int NodeCount,
    int EdgeCount,
    int EndingCount,
    int ReachableEndingCount,
    IReadOnlyList<string> UnreachableNodeIds,
    IReadOnlyList<string> DeadlockNodeIds,
    IReadOnlyList<string> EndlessNodeIds,
    IReadOnlyList<string> UndefinedFlags,
    IReadOnlyList<DccQuestProblem> Problems,
    bool Checked,
    bool Passed,
    string Summary);

/// <summary>
/// クエストの図を、始まりから全部の選び方でたどって調べる。進み方の規則は、ゲームに書き出す <see cref="DccQuestSource"/> と同じにする。
/// </summary>
public static class DccQuestGraphAnalyzer{
    /// <summary>節と立っている旗の組を、これより多くは調べない。</summary>
    private const int MostSteps=20000;

    private readonly record struct Spot(string Node,string Flags);

    public static DccQuestAuditReport Audit(DccQuestGraphRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Problems=new List<DccQuestProblem>();
        var ById=new Dictionary<string,DccQuestNode>(StringComparer.Ordinal);
        foreach(var Node in Recipe.Nodes){
            if(!ById.TryAdd(Node.Id,Node)){Problems.Add(new(Node.Id,T($"「{Node.Title}」と同じ番号（{Node.Id}）の節が、ほかにもあります",$"Another node has the same ID ({Node.Id}) as “{Node.Title}”",$"Hay otro nodo con el mismo número ({Node.Id}) que “{Node.Title}”",$"还有其他节点与“{Node.Title}”编号（{Node.Id}）相同",$"'{Node.Title}'과(와) 같은 번호({Node.Id})의 노드가 또 있습니다")));}
        }
        foreach(var Edge in Recipe.Edges){
            if(!ById.ContainsKey(Edge.FromNodeId)||!ById.ContainsKey(Edge.ToNodeId)){Problems.Add(new("",T($"道「{Edge.ChoiceLabel}」の先か元の節がありません",$"The path “{Edge.ChoiceLabel}” is missing its start or end node",$"El camino “{Edge.ChoiceLabel}” no tiene nodo de origen o destino",$"路线“{Edge.ChoiceLabel}”缺少起点或终点节点",$"길 '{Edge.ChoiceLabel}'의 앞이나 뒤 노드가 없습니다")));}
        }
        var Outside=Recipe.OutsideFlags.Where(static Flag=>!string.IsNullOrWhiteSpace(Flag)).ToHashSet(StringComparer.Ordinal);
        var Starts=Recipe.Nodes.Where(static Node=>Node.Kind==DccQuestNodeKind.Start).ToArray();
        if(Starts.Length==0){Problems.Add(new("",T("始まりの節がありません","There is no start node","No hay nodo inicial","没有起始节点","시작 노드가 없습니다")));}
        if(Starts.Length>1){Problems.Add(new(Starts[1].Id,T($"始まりの節が {Starts.Length} 個あります。1 つにしてください",$"There are {Starts.Length} start nodes. Keep only one",$"Hay {Starts.Length} nodos iniciales. Deja solo uno",$"起始节点有 {Starts.Length} 个。请只保留 1 个",$"시작 노드가 {Starts.Length}개 있습니다. 1개로 하세요")));}

        var Visited=new HashSet<string>(StringComparer.Ordinal);
        var Raised=new HashSet<string>(StringComparer.Ordinal);
        var Before=new Dictionary<Spot,List<Spot>>();
        var Seen=new HashSet<Spot>();
        var Goals=new Queue<Spot>();
        var Stuck=new List<string>();
        var Checked=true;
        if(Starts.Length>0){
            var Waiting=new Queue<Spot>();
            Enter(default,Starts[0],"|");
            while(Waiting.TryDequeue(out var Now)){
                var Node=ById[Now.Node];
                if(Node.Kind==DccQuestNodeKind.Ending){
                    Goals.Enqueue(Now);
                    continue;
                }
                var Any=false;
                foreach(var Edge in Recipe.Edges){
                    if(Edge.FromNodeId!=Now.Node||!ById.TryGetValue(Edge.ToNodeId,out var Next)){continue;}
                    var Needs=Next.RequiredFlag;
                    var IsUp=string.IsNullOrWhiteSpace(Needs)||Has(Now.Flags,Needs);
                    if(!IsUp&&!Outside.Contains(Needs)){continue;}
                    Any=true;
                    Enter(Now,Next,Now.Flags);
                    // 条件の節は、上から見て最初に通れる道へ進む。外の旗は、立っていないこともある。
                    if(Node.Kind==DccQuestNodeKind.Condition&&IsUp){break;}
                }
                if(!Any&&!Stuck.Contains(Now.Node)){Stuck.Add(Now.Node);}
            }
            void Enter(Spot From,DccQuestNode Next,string Flags){
                Visited.Add(Next.Id);
                if(!string.IsNullOrWhiteSpace(Next.SetFlag)){
                    Raised.Add(Next.SetFlag);
                    if(!Has(Flags,Next.SetFlag)){Flags="|"+string.Join('|',Flags.Split('|',StringSplitOptions.RemoveEmptyEntries).Append(Next.SetFlag).Order(StringComparer.Ordinal))+"|";}
                }
                var To=new Spot(Next.Id,Flags);
                if(!Before.TryGetValue(To,out var Ways)){Before.Add(To,Ways=[]);}
                if(From.Node!=null){Ways.Add(From);}
                if(Seen.Contains(To)){return;}
                if(Seen.Count>=MostSteps){
                    Checked=false;
                    return;
                }
                Seen.Add(To);
                Waiting.Enqueue(To);
            }
        }

        // 終わりから逆にたどり、着けない所を見つける。調べ切れていなければ、決めつけない。
        var Ends=new HashSet<Spot>();
        while(Goals.TryDequeue(out var Goal)){
            if(!Ends.Add(Goal)){continue;}
            foreach(var From in Before[Goal]){Goals.Enqueue(From);}
        }
        var Endless=new List<string>();
        if(Checked){
            Endless=[..Seen.Where(Step=>!Ends.Contains(Step)&&!Stuck.Contains(Step.Node)&&!LeadsToStuck(Step)).Select(static Step=>Step.Node).Distinct(StringComparer.Ordinal)];
        }

        string TitleOf(string Id)=>ById[Id].Title;
        var Unreachable=Recipe.Nodes.Where(Node=>!Visited.Contains(Node.Id)).Select(static Node=>Node.Id).ToArray();
        foreach(var Id in Unreachable){
            if(Checked){Problems.Add(new(Id,T($"「{TitleOf(Id)}」には、始まりからどう進んでも着けません",$"“{TitleOf(Id)}” cannot be reached from the start by any route",$"No hay forma de llegar a “{TitleOf(Id)}” desde el inicio",$"从起点无论怎么走都到不了“{TitleOf(Id)}”",$"'{TitleOf(Id)}'에는 시작에서 어떻게 진행해도 도달할 수 없습니다")));}
        }
        foreach(var Id in Stuck){
            var Missing=Recipe.Edges.Where(Edge=>Edge.FromNodeId==Id&&ById.ContainsKey(Edge.ToNodeId)).Select(Edge=>ById[Edge.ToNodeId].RequiredFlag).Distinct(StringComparer.Ordinal).ToArray();
            if(Missing.Length==0){Problems.Add(new(Id,T($"「{TitleOf(Id)}」から先へ進む道がありません",$"There is no path onward from “{TitleOf(Id)}”",$"No hay ningún camino a partir de “{TitleOf(Id)}”",$"“{TitleOf(Id)}”没有通往下一步的路线",$"'{TitleOf(Id)}'에서 앞으로 가는 길이 없습니다")));}
            else{Problems.Add(new(Id,T($"「{TitleOf(Id)}」で止まることがあります。先の節に要る旗（{string.Join(T("、",", ",", ","、",", "),Missing)}）が立っていません",$"Progress can stop at “{TitleOf(Id)}”. A flag needed by the next node ({string.Join(T("、",", ",", ","、",", "),Missing)}) is not set",$"Se puede quedar atascado en “{TitleOf(Id)}”. No está activa una marca que requiere el siguiente nodo ({string.Join(T("、",", ",", ","、",", "),Missing)})",$"可能停在“{TitleOf(Id)}”。后续节点所需的标记（{string.Join(T("、",", ",", ","、",", "),Missing)}）未设置",$"'{TitleOf(Id)}'에서 멈출 수 있습니다. 다음 노드에 필요한 플래그({string.Join(T("、",", ",", ","、",", "),Missing)})가 켜져 있지 않습니다")));}
        }
        foreach(var Id in Endless){Problems.Add(new(Id,T($"「{TitleOf(Id)}」から先は、同じ所を回り続けて、終わりに着けません",$"From “{TitleOf(Id)}” on, the path loops and never reaches an ending",$"A partir de “{TitleOf(Id)}” se da vueltas sin llegar a un final",$"从“{TitleOf(Id)}”往后一直原地打转，无法到达结局",$"'{TitleOf(Id)}' 이후로는 같은 곳을 맴돌아 끝에 도달할 수 없습니다")));}
        var Undefined=Recipe.Nodes.Select(static Node=>Node.RequiredFlag).Where(Flag=>!string.IsNullOrWhiteSpace(Flag)&&!Raised.Contains(Flag)&&!Outside.Contains(Flag)).Distinct(StringComparer.Ordinal).ToArray();
        foreach(var Flag in Undefined){Problems.Add(new(Recipe.Nodes.First(Node=>Node.RequiredFlag==Flag).Id,T($"旗「{Flag}」を立てる所がありません",$"Nothing sets the flag “{Flag}”",$"Nada activa la marca “{Flag}”",$"没有设置标记“{Flag}”的地方",$"플래그 '{Flag}'을(를) 켜는 곳이 없습니다")));}
        var Endings=Recipe.Nodes.Count(static Node=>Node.Kind==DccQuestNodeKind.Ending);
        if(Endings==0){Problems.Add(new("",T("終わりの節がありません","There is no ending node","No hay nodo final","没有结束节点","종료 노드가 없습니다")));}
        var Reached=Recipe.Nodes.Count(Node=>Node.Kind==DccQuestNodeKind.Ending&&Visited.Contains(Node.Id));
        var Passed=Checked&&Problems.Count==0;
        var Result=T("問題は見つかりません","no problems found","no se encontraron problemas","未发现问题","문제가 없습니다");
        if(!Checked){Result=T("進み方が多すぎて、調べ切れていません","too many routes to check completely","hay demasiadas rutas para revisarlas todas","路线过多，未能全部检查","진행 경로가 너무 많아 다 조사하지 못했습니다");}
        if(Problems.Count>0){Result=T($"直す所 {Problems.Count} 件",$"{Problems.Count} items to fix",$"{Problems.Count} puntos que corregir",$"需修改 {Problems.Count} 处",$"수정할 곳 {Problems.Count}건");}
        return new(Recipe.Nodes.Count,Recipe.Edges.Count,Endings,Reached,Unreachable,Stuck,Endless,Undefined,Problems,Checked,Passed,
            T($"クエスト「{Recipe.QuestTitle}」: 節 {Recipe.Nodes.Count} / 道 {Recipe.Edges.Count} / 着ける終わり {Reached}/{Endings} → {Result}",$"Quest “{Recipe.QuestTitle}”: nodes {Recipe.Nodes.Count} / paths {Recipe.Edges.Count} / reachable endings {Reached}/{Endings} → {Result}",$"Misión “{Recipe.QuestTitle}”: nodos {Recipe.Nodes.Count} / caminos {Recipe.Edges.Count} / finales alcanzables {Reached}/{Endings} → {Result}",$"任务“{Recipe.QuestTitle}”：节点 {Recipe.Nodes.Count} / 路线 {Recipe.Edges.Count} / 可达结局 {Reached}/{Endings} → {Result}",$"퀘스트 '{Recipe.QuestTitle}': 노드 {Recipe.Nodes.Count} / 길 {Recipe.Edges.Count} / 도달 가능한 결말 {Reached}/{Endings} → {Result}"));

        // 止まる節へ続くだけの所は、止まる節の方で知らせる。
        bool LeadsToStuck(Spot From){
            var Ahead=new Stack<Spot>([From]);
            var Met=new HashSet<Spot>();
            while(Ahead.TryPop(out var Step)){
                if(Stuck.Contains(Step.Node)){return true;}
                if(!Met.Add(Step)){continue;}
                foreach(var (To,Ways) in Before){if(Ways.Contains(Step)){Ahead.Push(To);}}
            }
            return false;
        }
    }

    private static bool Has(string Flags,string Flag)=>Flags.Contains("|"+Flag+"|",StringComparison.Ordinal);

    /// <summary>始まりから、最初の分かれ道までの会話。</summary>
    public static DccDialogueScript ExportToDialogueScript(DccQuestGraphRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Start=Recipe.Nodes.FirstOrDefault(static Node=>Node.Kind==DccQuestNodeKind.Start)??throw new InvalidOperationException(T("始まりの節がありません。","There is no start node.","No hay nodo inicial.","没有起始节点。","시작 노드가 없습니다."));
        return ExportToDialogueScript(Recipe,Start.Id);
    }

    /// <summary>
    /// 選んだ節から、次の分かれ道か終わりまでのせりふを、順に会話の台本にする。分かれた先は別の会話になるので、混ぜない。
    /// </summary>
    public static DccDialogueScript ExportToDialogueScript(DccQuestGraphRecipe Recipe,string FromNodeId){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Node=Recipe.Nodes.FirstOrDefault(Entry=>Entry.Id==FromNodeId)??throw new InvalidOperationException(T("会話にする節を選んでください。","Select the node to turn into a conversation.","Selecciona el nodo que quieres convertir en conversación.","请选择要做成对话的节点。","대화로 만들 노드를 선택하세요."));
        var Title=Node.Title;
        var Lines=new List<DccDialogueLine>();
        var Met=new HashSet<string>(StringComparer.Ordinal);
        while(Node!=null&&Met.Add(Node.Id)){
            if(!string.IsNullOrWhiteSpace(Node.TextJa)){
                var Speaker=Node.Speaker;
                if(string.IsNullOrWhiteSpace(Speaker)){Speaker=T("ナレーター","Narrator","Narrador","旁白","내레이터");}
                Lines.Add(new(){Speaker=Speaker,TextJa=Node.TextJa});
            }
            var Ways=Recipe.Edges.Where(Edge=>Edge.FromNodeId==Node.Id).ToArray();
            if(Ways.Length!=1||Node.Kind==DccQuestNodeKind.Choice){break;}
            Node=Recipe.Nodes.FirstOrDefault(Entry=>Entry.Id==Ways[0].ToNodeId);
        }
        if(Lines.Count==0){throw new InvalidOperationException(T($"「{Title}」から次の分かれ道までに、せりふがありません。",$"There is no dialogue from “{Title}” to the next branch.",$"No hay frases desde “{Title}” hasta la siguiente bifurcación.",$"从“{Title}”到下一个分支之间没有台词。",$"'{Title}'부터 다음 분기까지 대사가 없습니다."));}
        return new DccDialogueScript{Title=Recipe.Name+"_"+Title,Lines=Lines};
    }
}
