namespace AIGameEngine.UnrealImport.Code;
/// <summary>図の線や変数の型。</summary>
internal sealed record GraphType(string Category,string Object="",string Container="None",GraphType? Value=null){
    internal bool IsExec=>this.Category.Equals("exec",StringComparison.OrdinalIgnoreCase);
    /// <summary><c>/Script/CoreUObject.Vector</c> の最後の名前。</summary>
    internal string ObjectName=>this.Object[(this.Object.LastIndexOfAny(['.','/',':'])+1)..];
    internal static GraphType Read(IReadOnlyDictionary<string,string> Values,string Prefix){
        string Get(string Name){
            if(!Values.TryGetValue(Prefix+Name,out var Found)){ return ""; }
            return UnrealText.Unquote(Found);
        }
        GraphType? Value=null;
        var Container=Get("ContainerType");
        if(Container.Length==0){ Container="None"; }
        if(Container=="Map"&&UnrealText.Struct(Get("PinValueType")) is { Count:>0 } Second){
            Value=new(UnrealText.Unquote(Second.GetValueOrDefault("TerminalCategory","")),UnrealText.Reference(Second.GetValueOrDefault("TerminalSubCategoryObject"))??"");
        }
        return new(Get("PinCategory"),UnrealText.Reference(Get("PinSubCategoryObject"))??"",Container,Value);
    }
    internal GraphType Element=>this with { Container="None",Value=null };
}
internal sealed class GraphPin{
    internal required GraphNode Node { get; init; }
    internal required string Id { get; init; }
    internal required string Name { get; init; }
    internal required bool Output { get; init; }
    internal required GraphType Type { get; set; }
    internal string Default { get; set; }="";
    internal string DefaultObject { get; set; }="";
    internal bool Hidden { get; init; }
    internal string ParentId { get; init; }="";
    /// <summary>まだつないでいない相手（節の名前と線の番号）。</summary>
    internal List<(string Node,string Pin)> Targets { get; }=[];
    internal List<GraphPin> Links { get; }=[];
    /// <summary>構造体の線を項目ごとに分けたときの、元の線と、項目の線。</summary>
    internal GraphPin? Parent { get; set; }
    internal List<GraphPin> Parts { get; }=[];
    internal string PartName=>this.Name[(this.Parent!.Name.Length+1)..];
    internal void Connect(GraphPin Other){
        if(!this.Links.Contains(Other)){ this.Links.Add(Other); }
        if(!Other.Links.Contains(this)){ Other.Links.Add(this); }
    }
    internal void Disconnect(){
        foreach(var Other in this.Links){ Other.Links.Remove(this); }
        this.Links.Clear();
    }
}
internal sealed class GraphNode{
    internal required string Name { get; init; }
    /// <summary><c>K2Node_CallFunction</c> など。</summary>
    internal required string Kind { get; init; }
    internal required UnrealObject Values { get; init; }
    internal List<GraphPin> Pins { get; }=[];
    internal int Number { get; set; }
    /// <summary>節の中にある図（状態機械、状態、移り方の条件）。</summary>
    internal Graph? Inner { get; set; }
    /// <summary>混ぜる図（BlendSpaceGraph）の、点ごとの図。</summary>
    internal List<Graph> Samples { get; }=[];
    internal GraphPin? Pin(string Name)=>this.Pins.Find(Item=>Item.Name.Equals(Name,StringComparison.OrdinalIgnoreCase));
    internal GraphPin? In(string Name)=>this.Pins.Find(Item=>!Item.Output&&Item.Name.Equals(Name,StringComparison.OrdinalIgnoreCase));
    internal GraphPin? Out(string Name)=>this.Pins.Find(Item=>Item.Output&&Item.Name.Equals(Name,StringComparison.OrdinalIgnoreCase));
    internal IEnumerable<GraphPin> DataIn=>this.Pins.Where(static Item=>!Item.Output&&!Item.Type.IsExec&&Item.Parent is null);
    internal IEnumerable<GraphPin> DataOut=>this.Pins.Where(static Item=>Item.Output&&!Item.Type.IsExec&&Item.Parent is null);
    internal IEnumerable<GraphPin> ExecIn=>this.Pins.Where(static Item=>!Item.Output&&Item.Type.IsExec);
    internal IEnumerable<GraphPin> ExecOut=>this.Pins.Where(static Item=>Item.Output&&Item.Type.IsExec);
    /// <summary>実行の線が無い節。値が要るたびに計算する。</summary>
    internal bool Pure=>!this.Pins.Exists(static Item=>Item.Type.IsExec);
    /// <summary><c>FunctionReference</c> などの、親と名前。</summary>
    internal (string Parent,string Name) Member(string Property){
        var Values=UnrealText.Struct(this.Values.Get(Property));
        return (UnrealText.Reference(Values.GetValueOrDefault("MemberParent"))??"",UnrealText.Unquote(Values.GetValueOrDefault("MemberName","")));
    }
    internal string Text(string Property)=>UnrealText.Unquote(this.Values.Get(Property)??"");
}
/// <summary>Blueprint の図 1 枚。まとめた節（Composite）と、自作のマクロは、読むときに中身へ展開する。</summary>
internal sealed class Graph{
    internal required string Name { get; init; }
    internal List<GraphNode> Nodes { get; }=[];
    /// <summary>中の図も含めた、すべての節。</summary>
    internal IEnumerable<GraphNode> All()=>this.Nodes.SelectMany(static Node=>(IEnumerable<GraphNode>)[Node,.. Node.Inner?.All()??[],.. Node.Samples.SelectMany(static Item=>Item.All())]);
    /// <summary>標準マクロは、C# の書き方に直に直すので展開しない。</summary>
    internal static readonly HashSet<string> Standard=new(StringComparer.Ordinal){
        "ForEachLoop","ForEachLoopWithBreak","ReverseForEachLoop","ForLoop","ForLoopWithBreak","WhileLoop","IsValid","DoOnce","FlipFlop","Gate","Do N","Switch Has Authority","IncrementInt","DecrementInt","IncrementFloat",
    };
    /// <param name="Macro">マクロの場所（<c>…:名前</c>）から、その図を返す。</param>
    internal static Graph Read(UnrealObject Source,Func<string,UnrealObject?> Macro,Action<string> Miss,int Depth=0){
        var Result=new Graph{ Name=Source.Name };
        var ByName=new Dictionary<string,GraphNode>(StringComparer.Ordinal);
        foreach(var Item in Source.Children){
            var Kind=Item.Class[(Item.Class.LastIndexOf('.')+1)..];
            if(!Kind.Contains("Node_",StringComparison.Ordinal)&&!Kind.StartsWith("AnimState",StringComparison.Ordinal)||Kind=="EdGraphNode_Comment"||UnrealText.Bool(Item.Get("bIsIntermediateNode"),false)){ continue; }
            var Node=new GraphNode{ Name=Item.Name,Kind=Kind,Values=Item };
            foreach(var Line in Item.Lines){
                if(!Line.StartsWith("CustomProperties Pin (",StringComparison.Ordinal)){ continue; }
                var Values=UnrealText.Struct(Line["CustomProperties Pin ".Length..].Replace(",)",")",StringComparison.Ordinal));
                var Pin=new GraphPin{
                    Node=Node,Id=Values.GetValueOrDefault("PinId",""),Name=UnrealText.Unquote(Values.GetValueOrDefault("PinName","")),
                    Output=Values.GetValueOrDefault("Direction")=="\"EGPD_Output\"",Type=GraphType.Read(Values,"PinType."),
                    Default=UnrealText.Unquote(Values.GetValueOrDefault("DefaultValue","")),DefaultObject=UnrealText.Reference(UnrealText.Unquote(Values.GetValueOrDefault("DefaultObject","")))??"",
                    Hidden=UnrealText.Bool(Values.GetValueOrDefault("bHidden"),false),
                    ParentId=Values.GetValueOrDefault("ParentPin","").Split(' ')[^1],
                };
                if(Values.TryGetValue("DefaultTextValue",out var Text)){ Pin.Default=LocalizedText(Text); }
                foreach(var Link in UnrealText.Split(Values.GetValueOrDefault("LinkedTo","()").Trim('(',')'))){
                    var Space=Link.LastIndexOf(' ');
                    if(Space>0){ Pin.Targets.Add((Link[..Space],Link[(Space+1)..])); }
                }
                Node.Pins.Add(Pin);
            }
            Result.Nodes.Add(Node);
            ByName[Node.Name]=Node;
        }
        foreach(var Pin in Result.Nodes.SelectMany(static Node=>Node.Pins)){
            foreach(var (NodeName,Id) in Pin.Targets){
                if(ByName.TryGetValue(NodeName,out var Other)&&Other.Pins.Find(Item=>Item.Id==Id) is { } Target&&Target.Output!=Pin.Output){ Pin.Connect(Target); }
            }
        }
        foreach(var Node in Result.Nodes){
            foreach(var Pin in Node.Pins.Where(static Item=>Item.ParentId.Length>0)){
                Pin.Parent=Node.Pins.Find(Item=>Item.Id==Pin.ParentId);
                Pin.Parent?.Parts.Add(Pin);
            }
        }
        foreach(var Node in Result.Nodes.Where(static Item=>Item.Kind=="AnimGraphNode_BlendSpaceGraph")){
            if(Node.Values.Children.Find(static Item=>Item.Class.EndsWith(".BlendSpaceGraph",StringComparison.Ordinal)) is not { } Whole){ continue; }
            // 並び順は、点の番号と同じ。
            for(var Index=0;UnrealText.Reference(Whole.Get($"SubGraphs({Index})")) is { } Title;Index++){
                Title=Title[(Title.LastIndexOfAny(['.',':'])+1)..];
                if(Whole.Children.Find(Item=>Item.Name==Title) is { } Found){ Node.Samples.Add(Read(Found,Macro,Miss)); }
            }
        }
        foreach(var Node in Result.Nodes){
            var Inside=Node.Values.Get(Node.Kind switch{ "AnimGraphNode_StateMachine"=>"EditorStateMachineGraph","AnimStateNode" or "AnimStateTransitionNode"=>"BoundGraph",_=>"" });
            if(UnrealText.Reference(Inside) is not { } Title){ continue; }
            Title=Title[(Title.LastIndexOfAny(['.',':'])+1)..];
            if(Node.Values.Children.Find(Item=>Item.Name==Title) is { } Found){ Node.Inner=Read(Found,Macro,Miss); }
        }
        if(Depth>8){ return Result; }
        foreach(var Node in Result.Nodes.ToArray()){
            if(Node.Kind=="K2Node_Composite"){
                if(Node.Values.Children.Find(static Child=>Child.Class.EndsWith("EdGraph",StringComparison.Ordinal)) is { } Inside){ Result.Expand(Node,Read(Inside,Macro,Miss,Depth+1)); }
            } else if(Node.Kind=="K2Node_MacroInstance"){
                var Path=MacroOf(Node);
                if(Standard.Contains(Path[(Path.LastIndexOf(':')+1)..])&&Path.Contains("StandardMacros",StringComparison.Ordinal)||Path.EndsWith(":Switch Has Authority",StringComparison.Ordinal)){ continue; }
                if(Macro(Path) is { } Inside){ Result.Expand(Node,Read(Inside,Macro,Miss,Depth+1)); } else { Miss("マクロ："+Path); }
            }
        }
        if(Depth==0){
            var Number=1;
            foreach(var Node in Result.Nodes){ Node.Number=Number++; }
        }
        return Result;
    }
    internal static string MacroOf(GraphNode Node)=>UnrealText.Reference(UnrealText.Struct(Node.Values.Get("MacroGraphReference")).GetValueOrDefault("MacroGraph"))??"";
    /// <summary><c>NSLOCTEXT("空間","鍵","文字")</c> などから、文字だけを取り出す。</summary>
    internal static string LocalizedText(string Text){
        var Open=Text.IndexOf('(');
        if(Open<0||!Text.EndsWith(')')||Text.StartsWith('"')){ return UnrealText.Unquote(Text); }
        var Parts=UnrealText.Split(Text[(Open+1)..^1]);
        if(Text.StartsWith("LOCGEN_FORMAT_NAMED",StringComparison.Ordinal)&&Parts.Count>0){
            var Result=LocalizedText(Parts[0]);
            for(var Index=1;Index+1<Parts.Count;Index+=2){ Result=Result.Replace("{"+UnrealText.Unquote(Parts[Index])+"}",LocalizedText(Parts[Index+1]),StringComparison.Ordinal); }
            return Result;
        }
        if(Parts.Count==0){ return ""; }
        return UnrealText.Unquote(Parts[^1]);
    }
    /// <summary>節 1 つを、別の図の中身に置き換える。</summary>
    private void Expand(GraphNode Node,Graph Inside){
        this.Nodes.Remove(Node);
        this.Nodes.AddRange(Inside.Nodes);
        var Entry=Inside.Nodes.Find(static Item=>Item.Kind=="K2Node_Tunnel"&&UnrealText.Bool(Item.Values.Get("bCanHaveOutputs"),false)&&!UnrealText.Bool(Item.Values.Get("bCanHaveInputs"),false));
        var Exit=Inside.Nodes.Find(Item=>Item.Kind=="K2Node_Tunnel"&&Item!=Entry);
        foreach(var Pin in Node.Pins.ToArray()){
            var Inner=Entry?.Out(Pin.Name);
            if(Pin.Output){ Inner=Exit?.In(Pin.Name); }
            // 外の線と中の線の間に、値を通すだけの節を置く。線が無いときの既定値も、ここが持つ。
            var Knot=new GraphNode{ Name=Node.Name+"_"+Pin.Name,Kind="K2Node_Knot",Values=new(){ Kind="Object" } };
            var Outside=new GraphPin{ Node=Knot,Id="",Name="InputPin",Output=false,Type=Pin.Type,Default=Pin.Default,DefaultObject=Pin.DefaultObject };
            var Through=new GraphPin{ Node=Knot,Id="",Name="OutputPin",Output=true,Type=Pin.Type };
            if(Pin.Output&&Inner is not null){ (Outside.Default,Outside.DefaultObject)=(Inner.Default,Inner.DefaultObject); }
            Knot.Pins.Add(Outside);
            Knot.Pins.Add(Through);
            this.Nodes.Add(Knot);
            var (Before,After)=(Pin.Links.ToArray(),Inner?.Links.ToArray()??[]);
            if(Pin.Output){ (Before,After)=(After,Before); }
            Pin.Disconnect();
            Inner?.Disconnect();
            foreach(var Other in Before){ Other.Connect(Outside); }
            foreach(var Other in After){ Through.Connect(Other); }
        }
        if(Entry is not null){ this.Nodes.Remove(Entry); }
        if(Exit is not null){ this.Nodes.Remove(Exit); }
    }
}
