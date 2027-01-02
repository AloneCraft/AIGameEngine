using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>クエストの図を直す操作。できない操作は、理由を付けて断る。</summary>
public static class DccQuestEdits{
    public static DccQuestNode AddNode(DccQuestGraphRecipe Recipe,DccQuestNodeKind Kind,float X,float Y){
        ArgumentNullException.ThrowIfNull(Recipe);
        if(Kind==DccQuestNodeKind.Start&&Recipe.Nodes.Any(static Node=>Node.Kind==DccQuestNodeKind.Start)){throw new InvalidOperationException(T("始まりの節は 1 つだけです。","There can be only one start node.","Solo puede haber un nodo inicial.","起始节点只能有 1 个。","시작 노드는 1개만 가능합니다."));}
        var Number=Recipe.Nodes.Count+1;
        while(Recipe.Nodes.Any(Node=>Node.Id=="node"+Number)){Number++;}
        var Made=new DccQuestNode{Id="node"+Number,Title=NameOf(Kind),Kind=Kind,X=X,Y=Y};
        Recipe.Nodes.Add(Made);
        return Made;
    }

    /// <summary>節と、その節につながる道を消す。</summary>
    public static void RemoveNode(DccQuestGraphRecipe Recipe,string Id){
        ArgumentNullException.ThrowIfNull(Recipe);
        if(Recipe.Nodes.RemoveAll(Node=>Node.Id==Id)==0){throw new InvalidOperationException(T("消す節を選んでください。","Select the node to delete.","Selecciona el nodo que quieres borrar.","请选择要删除的节点。","삭제할 노드를 선택하세요."));}
        Recipe.Edges.RemoveAll(Edge=>Edge.FromNodeId==Id||Edge.ToNodeId==Id);
    }

    public static DccQuestEdge Connect(DccQuestGraphRecipe Recipe,string From,string To,string? Label=null){
        Label??=T("次へ","Next","Siguiente","下一步","다음");
        ArgumentNullException.ThrowIfNull(Recipe);
        var Source=Recipe.Nodes.FirstOrDefault(Node=>Node.Id==From)??throw new InvalidOperationException(T("道の元の節がありません。","The path’s source node does not exist.","No existe el nodo de origen del camino.","路线的起点节点不存在。","길의 출발 노드가 없습니다."));
        var Goal=Recipe.Nodes.FirstOrDefault(Node=>Node.Id==To)??throw new InvalidOperationException(T("道の先の節がありません。","The path’s destination node does not exist.","No existe el nodo de destino del camino.","路线的终点节点不存在。","길의 도착 노드가 없습니다."));
        if(From==To){throw new InvalidOperationException(T("同じ節へは、道をつなげません。","A path cannot connect a node to itself.","No se puede conectar un nodo consigo mismo.","不能将节点连接到自身。","같은 노드로는 길을 이을 수 없습니다."));}
        if(Source.Kind==DccQuestNodeKind.Ending){throw new InvalidOperationException(T("終わりの節からは、道を出せません。","No path can leave an ending node.","De un nodo final no pueden salir caminos.","结束节点不能引出路线。","종료 노드에서는 길을 낼 수 없습니다."));}
        if(Goal.Kind==DccQuestNodeKind.Start){throw new InvalidOperationException(T("始まりの節へは、道をつなげません。","No path can lead to a start node.","No se puede conectar un camino a un nodo inicial.","不能连接到起始节点。","시작 노드로는 길을 이을 수 없습니다."));}
        if(Recipe.Edges.Any(Edge=>Edge.FromNodeId==From&&Edge.ToNodeId==To)){throw new InvalidOperationException(T($"「{Source.Title}」から「{Goal.Title}」への道は、もうあります。",$"A path from “{Source.Title}” to “{Goal.Title}” already exists.",$"Ya existe un camino de “{Source.Title}” a “{Goal.Title}”.",$"从“{Source.Title}”到“{Goal.Title}”的路线已存在。",$"'{Source.Title}'에서 '{Goal.Title}'(으)로 가는 길이 이미 있습니다."));}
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
        DccQuestNodeKind.Start=>T("始まり","Start","Inicio","开始","시작"),
        DccQuestNodeKind.Dialogue=>T("会話","Dialogue","Diálogo","对话","대화"),
        DccQuestNodeKind.Choice=>T("選ぶ","Choice","Elección","选择","선택"),
        DccQuestNodeKind.Condition=>T("条件で分かれる","Condition branch","Bifurcación por condición","条件分支","조건 분기"),
        DccQuestNodeKind.QuestReward=>T("報酬","Reward","Recompensa","奖励","보상"),
        _=>T("終わり","End","Final","结束","끝")
    };

    private static int IndexOf(DccQuestGraphRecipe Recipe,DccQuestEdge Edge){
        ArgumentNullException.ThrowIfNull(Recipe);
        var At=Recipe.Edges.IndexOf(Edge);
        if(At<0){throw new InvalidOperationException(T("その道は、もうありません。","That path no longer exists.","Ese camino ya no existe.","该路线已不存在。","그 길은 이제 없습니다."));}
        return At;
    }
}
