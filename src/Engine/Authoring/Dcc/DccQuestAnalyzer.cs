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
            if(!ById.TryAdd(Node.Id,Node)){Problems.Add(new(Node.Id,$"「{Node.Title}」と同じ番号（{Node.Id}）の節が、ほかにもあります"));}
        }
        foreach(var Edge in Recipe.Edges){
            if(!ById.ContainsKey(Edge.FromNodeId)||!ById.ContainsKey(Edge.ToNodeId)){Problems.Add(new("",$"道「{Edge.ChoiceLabel}」の先か元の節がありません"));}
        }
        var Outside=Recipe.OutsideFlags.Where(static Flag=>!string.IsNullOrWhiteSpace(Flag)).ToHashSet(StringComparer.Ordinal);
        var Starts=Recipe.Nodes.Where(static Node=>Node.Kind==DccQuestNodeKind.Start).ToArray();
        if(Starts.Length==0){Problems.Add(new("","始まりの節がありません"));}
        if(Starts.Length>1){Problems.Add(new(Starts[1].Id,$"始まりの節が {Starts.Length} 個あります。1 つにしてください"));}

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
            if(Checked){Problems.Add(new(Id,$"「{TitleOf(Id)}」には、始まりからどう進んでも着けません"));}
        }
        foreach(var Id in Stuck){
            var Missing=Recipe.Edges.Where(Edge=>Edge.FromNodeId==Id&&ById.ContainsKey(Edge.ToNodeId)).Select(Edge=>ById[Edge.ToNodeId].RequiredFlag).Distinct(StringComparer.Ordinal).ToArray();
            if(Missing.Length==0){Problems.Add(new(Id,$"「{TitleOf(Id)}」から先へ進む道がありません"));}
            else{Problems.Add(new(Id,$"「{TitleOf(Id)}」で止まることがあります。先の節に要る旗（{string.Join("、",Missing)}）が立っていません"));}
        }
        foreach(var Id in Endless){Problems.Add(new(Id,$"「{TitleOf(Id)}」から先は、同じ所を回り続けて、終わりに着けません"));}
        var Undefined=Recipe.Nodes.Select(static Node=>Node.RequiredFlag).Where(Flag=>!string.IsNullOrWhiteSpace(Flag)&&!Raised.Contains(Flag)&&!Outside.Contains(Flag)).Distinct(StringComparer.Ordinal).ToArray();
        foreach(var Flag in Undefined){Problems.Add(new(Recipe.Nodes.First(Node=>Node.RequiredFlag==Flag).Id,$"旗「{Flag}」を立てる所がありません"));}
        var Endings=Recipe.Nodes.Count(static Node=>Node.Kind==DccQuestNodeKind.Ending);
        if(Endings==0){Problems.Add(new("","終わりの節がありません"));}
        var Reached=Recipe.Nodes.Count(Node=>Node.Kind==DccQuestNodeKind.Ending&&Visited.Contains(Node.Id));
        var Passed=Checked&&Problems.Count==0;
        var Result="問題は見つかりません";
        if(!Checked){Result="進み方が多すぎて、調べ切れていません";}
        if(Problems.Count>0){Result=$"直す所 {Problems.Count} 件";}
        return new(Recipe.Nodes.Count,Recipe.Edges.Count,Endings,Reached,Unreachable,Stuck,Endless,Undefined,Problems,Checked,Passed,
            $"クエスト「{Recipe.QuestTitle}」: 節 {Recipe.Nodes.Count} / 道 {Recipe.Edges.Count} / 着ける終わり {Reached}/{Endings} → {Result}");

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
        var Start=Recipe.Nodes.FirstOrDefault(static Node=>Node.Kind==DccQuestNodeKind.Start)??throw new InvalidOperationException("始まりの節がありません。");
        return ExportToDialogueScript(Recipe,Start.Id);
    }

    /// <summary>
    /// 選んだ節から、次の分かれ道か終わりまでのせりふを、順に会話の台本にする。分かれた先は別の会話になるので、混ぜない。
    /// </summary>
    public static DccDialogueScript ExportToDialogueScript(DccQuestGraphRecipe Recipe,string FromNodeId){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Node=Recipe.Nodes.FirstOrDefault(Entry=>Entry.Id==FromNodeId)??throw new InvalidOperationException("会話にする節を選んでください。");
        var Title=Node.Title;
        var Lines=new List<DccDialogueLine>();
        var Met=new HashSet<string>(StringComparer.Ordinal);
        while(Node!=null&&Met.Add(Node.Id)){
            if(!string.IsNullOrWhiteSpace(Node.TextJa)){
                var Speaker=Node.Speaker;
                if(string.IsNullOrWhiteSpace(Speaker)){Speaker="ナレーター";}
                Lines.Add(new(){Speaker=Speaker,TextJa=Node.TextJa});
            }
            var Ways=Recipe.Edges.Where(Edge=>Edge.FromNodeId==Node.Id).ToArray();
            if(Ways.Length!=1||Node.Kind==DccQuestNodeKind.Choice){break;}
            Node=Recipe.Nodes.FirstOrDefault(Entry=>Entry.Id==Ways[0].ToNodeId);
        }
        if(Lines.Count==0){throw new InvalidOperationException($"「{Title}」から次の分かれ道までに、せりふがありません。");}
        return new DccDialogueScript{Title=Recipe.Name+"_"+Title,Lines=Lines};
    }
}
