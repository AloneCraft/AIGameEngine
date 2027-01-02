using AIGameEngine.Contracts;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public sealed partial class DccShaderGraphRecipe{
    /// <summary>その種類のノードが受け取れる入力。</summary>
    public static IReadOnlyList<string> InputsOf(DccShaderNodeKind Kind)=>Kind switch{
        DccShaderNodeKind.SimplexNoise=>["UV"],
        DccShaderNodeKind.GradientRamp=>["Factor"],
        DccShaderNodeKind.Multiply=>["A","B"],
        DccShaderNodeKind.Add=>["A","B"],
        DccShaderNodeKind.Lerp=>["A","B","Factor"],
        DccShaderNodeKind.MasterOutput=>["BaseColor","Emissive","Roughness","Metallic"],
        _=>[]
    };

    public static string TitleOf(DccShaderNodeKind Kind)=>TitlesOf(Kind)[(int)Contracts.UiText.Current];

    /// <summary>節の初めの題。並びは <see cref="Contracts.UiLanguage"/> の順。</summary>
    private static string[] TitlesOf(DccShaderNodeKind Kind)=>Kind switch{
        DccShaderNodeKind.ColorConstant=>["色","Color","Color","颜色","색"],
        DccShaderNodeKind.Fresnel=>["縁の光","Rim light","Luz de borde","边缘光","테두리 빛"],
        DccShaderNodeKind.SimplexNoise=>["ノイズ","Noise","Ruido","噪声","노이즈"],
        DccShaderNodeKind.TimeScroll=>["流れる位置","Flowing position","Posición en flujo","流动位置","흐르는 위치"],
        DccShaderNodeKind.GradientRamp=>["2 色の間","Between 2 colors","Entre 2 colores","双色渐变","두 색 사이"],
        DccShaderNodeKind.Multiply=>["掛ける","Multiply","Multiplicar","相乘","곱하기"],
        DccShaderNodeKind.Add=>["足す","Add","Sumar","相加","더하기"],
        DccShaderNodeKind.Lerp=>["混ぜる","Mix","Mezclar","混合","섞기"],
        _=>["出力","Output","Salida","输出","출력"]
    };

    /// <summary>画面に出すノードの種類の名前。</summary>
    public static string NameOf(DccShaderNodeKind Kind){
        if(UiText.ApiNames){return Kind.ToString();}
        switch(Kind){
            case DccShaderNodeKind.ColorConstant:return T("色","Color","Color","颜色","색");
            case DccShaderNodeKind.Fresnel:return T("縁の光","Rim light","Luz de borde","边缘光","가장자리 빛");
            case DccShaderNodeKind.SimplexNoise:return T("ノイズ","Noise","Ruido","噪声","노이즈");
            case DccShaderNodeKind.TimeScroll:return T("流れる位置","Scrolling UV","UV en movimiento","流动坐标","흐르는 좌표");
            case DccShaderNodeKind.GradientRamp:return T("2 色の間","Two-color ramp","Rampa de dos colores","双色渐变","두 색 사이");
            case DccShaderNodeKind.Multiply:return T("掛ける","Multiply","Multiplicar","相乘","곱하기");
            case DccShaderNodeKind.Add:return T("足す","Add","Sumar","相加","더하기");
            case DccShaderNodeKind.Lerp:return T("混ぜる","Mix","Mezclar","混合","섞기");
            default:return T("出力","Output","Salida","输出","출력");
        }
    }

    /// <summary>画面に出すノードの名前。初めの名前のままなら今の言語にし、付け直した名前はそのまま出す。</summary>
    public static string DisplayTitle(DccShaderNode Node){
        var Default=TitlesOf(Node.Kind).Contains(Node.Title)||Node.Kind==DccShaderNodeKind.MasterOutput&&Node.Title is "マスター出力" or "Master output" or "Salida principal" or "主输出" or "마스터 출력";
        return Default?NameOf(Node.Kind):Node.Title;
    }

    /// <summary>まだどこにもつながないノードを足す。</summary>
    public DccShaderNode AddNode(DccShaderNodeKind Kind){
        if(Kind==DccShaderNodeKind.MasterOutput){throw new InvalidOperationException(T("出力のノードは 1 つだけです。","There can be only one output node.","Solo puede haber un nodo de salida.","输出节点只能有 1 个。","출력 노드는 1개만 가능합니다."));}
        var Number=1;
        while(this.Nodes.Any(Node=>Node.Id=="node"+Number)){Number++;}
        var Node=new DccShaderNode{Id="node"+Number,Title=TitleOf(Kind),Kind=Kind};
        this.Nodes.Add(Node);
        this.Arrange();
        return Node;
    }

    /// <summary>ノードと、そこへ出入りするつながりを消す。</summary>
    public void RemoveNode(string Id){
        var Node=this.Require(Id);
        if(Node.Kind==DccShaderNodeKind.MasterOutput){throw new InvalidOperationException(T("出力のノードは消せません。","The output node cannot be deleted.","No se puede borrar el nodo de salida.","输出节点无法删除。","출력 노드는 삭제할 수 없습니다."));}
        this.Nodes.Remove(Node);
        this.Connections.RemoveAll(Line=>Line.FromNodeId==Id||Line.ToNodeId==Id);
        this.Arrange();
    }

    /// <summary>入力の 1 つにつなぐ。前のつなぎ先は外れる。<paramref name="FromId"/> が null なら外すだけ。</summary>
    public void Connect(string ToId,string Input,string? FromId){
        if(!InputsOf(this.Require(ToId).Kind).Contains(Input)){throw new InvalidOperationException(T($"入力「{Input}」はありません。",$"There is no input “{Input}”.",$"No existe la entrada “{Input}”.",$"没有输入“{Input}”。",$"입력 '{Input}'은(는) 없습니다."));}
        if(FromId!=null&&(FromId==ToId||this.Reaches(ToId,FromId))){throw new InvalidOperationException(T("つなぐと輪になるので、つなげません。","Connecting would create a loop, so it cannot be connected.","Al conectar se formaría un bucle, así que no se puede.","连接后会形成环，因此无法连接。","연결하면 고리가 되므로 연결할 수 없습니다."));}
        if(FromId!=null&&this.Require(FromId).Kind==DccShaderNodeKind.MasterOutput){throw new InvalidOperationException(T("出力のノードからは、つなげません。","Nothing can be connected from the output node.","No se puede conectar nada desde el nodo de salida.","不能从输出节点引出连接。","출력 노드에서는 연결할 수 없습니다."));}
        this.Connections.RemoveAll(Line=>Line.ToNodeId==ToId&&IsInput(Line,Input));
        if(FromId!=null){this.Connections.Add(new(FromId,ToId,Input));}
        this.Arrange();
    }

    /// <summary>つないである元のノードの番号。つないでいなければ null。</summary>
    public string? SourceOf(string NodeId,string Input)=>this.Connections.FirstOrDefault(Line=>Line.ToNodeId==NodeId&&IsInput(Line,Input))?.FromNodeId;

    /// <summary>出力に届くノードを、計算する順に並べる。最後が出力。つながりが壊れていれば、理由を付けて断る。</summary>
    internal List<DccShaderNode> Order(){
        if(this.Nodes.Select(static Node=>Node.Id).Distinct(StringComparer.Ordinal).Count()!=this.Nodes.Count){throw new InvalidOperationException(T("同じ番号のノードが 2 つあります。","Two nodes have the same ID.","Hay dos nodos con el mismo número.","有 2 个编号相同的节点。","같은 번호의 노드가 2개 있습니다."));}
        if(this.Nodes.Count(static Node=>Node.Kind==DccShaderNodeKind.MasterOutput)!=1){throw new InvalidOperationException(T("出力のノードが、ちょうど 1 つ必要です。","Exactly one output node is required.","Se necesita exactamente un nodo de salida.","需要恰好 1 个输出节点。","출력 노드가 정확히 1개 필요합니다."));}
        foreach(var Line in this.Connections){
            this.Require(Line.FromNodeId);
            var To=this.Require(Line.ToNodeId);
            if(!InputsOf(To.Kind).Any(Input=>IsInput(Line,Input))){throw new InvalidOperationException(T($"「{To.Title}」に、入力「{Line.ToInput}」はありません。",$"“{To.Title}” has no input “{Line.ToInput}”.",$"“{To.Title}” no tiene la entrada “{Line.ToInput}”.",$"“{To.Title}”没有输入“{Line.ToInput}”。",$"'{To.Title}'에 입력 '{Line.ToInput}'은(는) 없습니다."));}
        }
        var Sorted=new List<DccShaderNode>();
        var Open=new HashSet<string>(StringComparer.Ordinal);
        void Visit(DccShaderNode Node){
            if(Sorted.Contains(Node)){return;}
            if(!Open.Add(Node.Id)){throw new InvalidOperationException(T("ノードのつながりが輪になっています。","The node connections form a loop.","Las conexiones de nodos forman un bucle.","节点连接形成了环。","노드 연결이 고리를 이룹니다."));}
            foreach(var Input in InputsOf(Node.Kind)){
                if(this.SourceOf(Node.Id,Input) is {} From){Visit(this.Require(From));}
            }
            Open.Remove(Node.Id);
            Sorted.Add(Node);
        }
        Visit(this.Nodes.Single(static Node=>Node.Kind==DccShaderNodeKind.MasterOutput));
        var Used=Sorted.ToList();
        //まだ出力に届かないノードも、輪になっていないことだけは確かめる
        foreach(var Node in this.Nodes){Visit(Node);}
        return Used;
    }

    /// <summary>左から右へ計算が進むように、図の中の場所を決め直す。</summary>
    private void Arrange(){
        var Steps=this.Nodes.ToDictionary(static Node=>Node.Id,Node=>this.StepsToEnd(Node.Id),StringComparer.Ordinal);
        var Widest=Steps.Values.Max();
        foreach(var Column in this.Nodes.GroupBy(Node=>Steps[Node.Id])){
            var Row=0;
            foreach(var Node in Column){
                Node.X=40+(Widest-Column.Key)*190;
                Node.Y=50+Row*100;
                Row++;
            }
        }
    }

    private int StepsToEnd(string Id){
        var Next=this.Connections.Where(Line=>Line.FromNodeId==Id).Select(Line=>this.StepsToEnd(Line.ToNodeId)+1).ToArray();
        if(Next.Length>0){return Next.Max();}
        if(this.Require(Id).Kind==DccShaderNodeKind.MasterOutput){return 0;}
        return 1;
    }

    private bool Reaches(string From,string To)=>this.Connections.Any(Line=>Line.FromNodeId==From&&(Line.ToNodeId==To||this.Reaches(Line.ToNodeId,To)));

    private DccShaderNode Require(string Id)=>this.Nodes.FirstOrDefault(Node=>Node.Id==Id)??throw new InvalidOperationException(T($"ノード「{Id}」がありません。",$"There is no node “{Id}”.",$"No existe el nodo “{Id}”.",$"没有节点“{Id}”。",$"노드 '{Id}'이(가) 없습니다."));

    private static bool IsInput(DccShaderConnection Line,string Input)=>string.Equals(Line.ToInput,Input,StringComparison.OrdinalIgnoreCase);
}
