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

    public static string TitleOf(DccShaderNodeKind Kind)=>Kind switch{
        DccShaderNodeKind.ColorConstant=>"色",
        DccShaderNodeKind.Fresnel=>"縁の光",
        DccShaderNodeKind.SimplexNoise=>"ノイズ",
        DccShaderNodeKind.TimeScroll=>"流れる位置",
        DccShaderNodeKind.GradientRamp=>"2 色の間",
        DccShaderNodeKind.Multiply=>"掛ける",
        DccShaderNodeKind.Add=>"足す",
        DccShaderNodeKind.Lerp=>"混ぜる",
        _=>"出力"
    };

    /// <summary>まだどこにもつながないノードを足す。</summary>
    public DccShaderNode AddNode(DccShaderNodeKind Kind){
        if(Kind==DccShaderNodeKind.MasterOutput){throw new InvalidOperationException("出力のノードは 1 つだけです。");}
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
        if(Node.Kind==DccShaderNodeKind.MasterOutput){throw new InvalidOperationException("出力のノードは消せません。");}
        this.Nodes.Remove(Node);
        this.Connections.RemoveAll(Line=>Line.FromNodeId==Id||Line.ToNodeId==Id);
        this.Arrange();
    }

    /// <summary>入力の 1 つにつなぐ。前のつなぎ先は外れる。<paramref name="FromId"/> が null なら外すだけ。</summary>
    public void Connect(string ToId,string Input,string? FromId){
        if(!InputsOf(this.Require(ToId).Kind).Contains(Input)){throw new InvalidOperationException($"入力「{Input}」はありません。");}
        if(FromId!=null&&(FromId==ToId||this.Reaches(ToId,FromId))){throw new InvalidOperationException("つなぐと輪になるので、つなげません。");}
        if(FromId!=null&&this.Require(FromId).Kind==DccShaderNodeKind.MasterOutput){throw new InvalidOperationException("出力のノードからは、つなげません。");}
        this.Connections.RemoveAll(Line=>Line.ToNodeId==ToId&&IsInput(Line,Input));
        if(FromId!=null){this.Connections.Add(new(FromId,ToId,Input));}
        this.Arrange();
    }

    /// <summary>つないである元のノードの番号。つないでいなければ null。</summary>
    public string? SourceOf(string NodeId,string Input)=>this.Connections.FirstOrDefault(Line=>Line.ToNodeId==NodeId&&IsInput(Line,Input))?.FromNodeId;

    /// <summary>出力に届くノードを、計算する順に並べる。最後が出力。つながりが壊れていれば、理由を付けて断る。</summary>
    internal List<DccShaderNode> Order(){
        if(this.Nodes.Select(static Node=>Node.Id).Distinct(StringComparer.Ordinal).Count()!=this.Nodes.Count){throw new InvalidOperationException("同じ番号のノードが 2 つあります。");}
        if(this.Nodes.Count(static Node=>Node.Kind==DccShaderNodeKind.MasterOutput)!=1){throw new InvalidOperationException("出力のノードが、ちょうど 1 つ必要です。");}
        foreach(var Line in this.Connections){
            this.Require(Line.FromNodeId);
            var To=this.Require(Line.ToNodeId);
            if(!InputsOf(To.Kind).Any(Input=>IsInput(Line,Input))){throw new InvalidOperationException($"「{To.Title}」に、入力「{Line.ToInput}」はありません。");}
        }
        var Sorted=new List<DccShaderNode>();
        var Open=new HashSet<string>(StringComparer.Ordinal);
        void Visit(DccShaderNode Node){
            if(Sorted.Contains(Node)){return;}
            if(!Open.Add(Node.Id)){throw new InvalidOperationException("ノードのつながりが輪になっています。");}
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

    private DccShaderNode Require(string Id)=>this.Nodes.FirstOrDefault(Node=>Node.Id==Id)??throw new InvalidOperationException($"ノード「{Id}」がありません。");

    private static bool IsInput(DccShaderConnection Line,string Input)=>string.Equals(Line.ToInput,Input,StringComparison.OrdinalIgnoreCase);
}
