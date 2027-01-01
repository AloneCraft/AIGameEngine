namespace AIGameEngine.Authoring.Dcc;

/// <summary>クエストの図を直す操作。できない操作は、理由を付けて断る。</summary>
public static class DccQuestEdits{
    public static DccQuestNode AddNode(DccQuestGraphRecipe Recipe,DccQuestNodeKind Kind,float X,float Y){
        ArgumentNullException.ThrowIfNull(Recipe);
        if(Kind==DccQuestNodeKind.Start&&Recipe.Nodes.Any(static Node=>Node.Kind==DccQuestNodeKind.Start)){throw new InvalidOperationException("始まりの節は 1 つだけです。");}
        var Number=Recipe.Nodes.Count+1;
        while(Recipe.Nodes.Any(Node=>Node.Id=="node"+Number)){Number++;}
        var Made=new DccQuestNode{Id="node"+Number,Title=NameOf(Kind),Kind=Kind,X=X,Y=Y};
        Recipe.Nodes.Add(Made);
        return Made;
    }

    /// <summary>節と、その節につながる道を消す。</summary>
    public static void RemoveNode(DccQuestGraphRecipe Recipe,string Id){
        ArgumentNullException.ThrowIfNull(Recipe);
        if(Recipe.Nodes.RemoveAll(Node=>Node.Id==Id)==0){throw new InvalidOperationException("消す節を選んでください。");}
        Recipe.Edges.RemoveAll(Edge=>Edge.FromNodeId==Id||Edge.ToNodeId==Id);
    }

    public static DccQuestEdge Connect(DccQuestGraphRecipe Recipe,string From,string To,string Label="次へ"){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Source=Recipe.Nodes.FirstOrDefault(Node=>Node.Id==From)??throw new InvalidOperationException("道の元の節がありません。");
        var Goal=Recipe.Nodes.FirstOrDefault(Node=>Node.Id==To)??throw new InvalidOperationException("道の先の節がありません。");
        if(From==To){throw new InvalidOperationException("同じ節へは、道をつなげません。");}
        if(Source.Kind==DccQuestNodeKind.Ending){throw new InvalidOperationException("終わりの節からは、道を出せません。");}
        if(Goal.Kind==DccQuestNodeKind.Start){throw new InvalidOperationException("始まりの節へは、道をつなげません。");}
        if(Recipe.Edges.Any(Edge=>Edge.FromNodeId==From&&Edge.ToNodeId==To)){throw new InvalidOperationException($"「{Source.Title}」から「{Goal.Title}」への道は、もうあります。");}
        var Made=new DccQuestEdge(From,To,Label);
        Recipe.Edges.Add(Made);
        return Made;
    }

    public static DccQuestEdge Relabel(DccQuestGraphRecipe Recipe,DccQuestEdge Edge,string Label){
        ArgumentNullException.ThrowIfNull(Recipe);
        var At=IndexOf(Recipe,Edge);
        return Recipe.Edges[At]=Edge with{ChoiceLabel=Label};
    }

    public static void Disconnect(DccQuestGraphRecipe Recipe,DccQuestEdge Edge)=>Recipe.Edges.RemoveAt(IndexOf(Recipe,Edge));

    /// <summary>同じ節から出る道の順を、1 つ上げる。条件の節は上から見るので、順で行き先が変わる。</summary>
    public static void MoveUp(DccQuestGraphRecipe Recipe,DccQuestEdge Edge){
        var At=IndexOf(Recipe,Edge);
        var Above=Recipe.Edges.FindLastIndex(At,At+1,Other=>Other.FromNodeId==Edge.FromNodeId&&Other!=Edge);
        if(Above<0){return;}
        (Recipe.Edges[Above],Recipe.Edges[At])=(Recipe.Edges[At],Recipe.Edges[Above]);
    }

    public static string NameOf(DccQuestNodeKind Kind)=>Kind switch{
        DccQuestNodeKind.Start=>"始まり",
        DccQuestNodeKind.Dialogue=>"会話",
        DccQuestNodeKind.Choice=>"選ぶ",
        DccQuestNodeKind.Condition=>"条件で分かれる",
        DccQuestNodeKind.QuestReward=>"報酬",
        _=>"終わり"
    };

    private static int IndexOf(DccQuestGraphRecipe Recipe,DccQuestEdge Edge){
        ArgumentNullException.ThrowIfNull(Recipe);
        var At=Recipe.Edges.IndexOf(Edge);
        if(At<0){throw new InvalidOperationException("その道は、もうありません。");}
        return At;
    }
}
