using System.Globalization;
using System.Text;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Code;
/// <summary>図の節の差し込み口。構造体の項目と、並びの中身は、子の口になる。</summary>
internal sealed class RigPin(string Name){
    internal string Name{get;}=Name;
    internal string Type="",Default="",Direction="";
    internal List<RigPin> Children{get;}=[];
    internal RigPin? Child(string Name)=>this.Children.Find(Item=>Item.Name==Name);
}
/// <summary>図の節 1 つ。まとめた節は、中の図を持つ。</summary>
internal sealed class RigNode{
    internal required string Name;
    internal required string Kind;
    internal required UnrealObject Raw;
    internal required RigGraph Graph;
    internal List<RigPin> Pins{get;}=[];
    internal RigGraph? Inside;
    /// <summary>働きの名前。前に付く決まり文句は除く。</summary>
    internal string Work="";
    internal RigPin? Pin(string Name)=>this.Pins.Find(Item=>Item.Name==Name);
}
internal sealed class RigGraph{
    internal Dictionary<string,RigNode> Nodes{get;}=new(StringComparer.Ordinal);
    /// <summary>入る口から出る口へと、その逆。</summary>
    internal Dictionary<string,string> Sources{get;}=new(StringComparer.Ordinal);
    internal Dictionary<string,List<string>> Targets{get;}=new(StringComparer.Ordinal);
    internal List<(string Name,string Type,string Default)> Locals{get;}=[];
    /// <summary>この図を中に持つ節。</summary>
    internal RigNode? Owner;
}
/// <summary>操る図（Control Rig）を C# に直す。図 1 個がクラス 1 個、節 1 つが関数の呼び出し 1 つになる。</summary>
internal sealed class ControlRigs(Source Source,Library Library,Action<string> Miss){
    internal const string Works="操る節";
    private readonly SortedDictionary<string,(string Name,string File)> All=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Dictionary<string,string>> Kinds=new(StringComparer.Ordinal);
    internal void Add(string Package,string File_,string Name)=>this.All[Package]=(Name,File_);
    internal bool Has(string Package)=>this.All.ContainsKey(Package);
    internal string Class(string Package)=>this.All[Package].Name+"の操り";
    /// <summary>外に出した変数の C# の型。変数でなければ null（つまみ）。</summary>
    internal string? Variable(string Package,string Name){
        if(!this.Kinds.TryGetValue(Package,out var Known)){
            this.Kinds.Add(Package,Known=new(StringComparer.OrdinalIgnoreCase));
            foreach(var (Key,Type,_) in Variables(UnrealText.Parse(UnrealText.ReadFile(this.All[Package].File)).Children[0])){Known[Key]=Type;}
        }
        return Known.GetValueOrDefault(Name);
    }
    internal static string Field(string Name)=>"値_"+Source.Identifier(Name);
    internal IEnumerable<(string Name,string Text)> Write(string Header){
        foreach(var (Package,(Name,File_)) in this.All){yield return (this.Class(Package),Header+new RigWriter(Source,Library,Miss).Write(this.Class(Package),Package,UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0]));}
    }
    /// <summary>時間割が、場所の文字から操る図を作るための表。</summary>
    internal void WriteTable(StringBuilder Text){
        Text.Append("internal static class 操りの表{\n    internal static readonly Dictionary<string,Func<世界,物,AIGameEngine.Runtime.Animation.Skeleton,操り>> 全部=new(){\n");
        foreach(var Package in this.All.Keys){Text.Append("        [").Append(Names.Quote(Package)).Append("]=static (世,体,骨)=>new ").Append(this.Class(Package)).Append("(){ 世=世,体=体,骨=骨 },\n");}
        Text.Append("    };\n}\n");
    }
    internal static List<(string Name,string Type,string Default)> Variables(UnrealObject Root){
        var Result=new List<(string,string,string)>();
        foreach(var (Key,Value) in Root.Properties){
            if(!Key.StartsWith("NewVariables(",StringComparison.Ordinal)){continue;}
            var Row=UnrealText.Struct(Value);
            var Type=UnrealText.Struct(Row.GetValueOrDefault("VarType"));
            string Word(string Name)=>UnrealText.Unquote(Type.GetValueOrDefault(Name,""));
            var Kind=Word("PinCategory");
            switch(Kind){
                case "bool":break;
                case "real":Kind="double";break;
                case "int":Kind="int32";break;
                case "name":
                case "string":Kind="FName";break;
                case "byte":
                case "enum":Kind="E";break;
                default:{
                    var Object=UnrealText.Reference(Word("PinSubCategoryObject"))??Word("PinSubCategoryObject");
                    Kind="F"+Object[(Object.LastIndexOfAny(['.','/'])+1)..];
                    break;
                }
            }
            if(Word("ContainerType")=="Array"){Kind="TArray<"+Kind+">";}
            Result.Add((UnrealText.Unquote(Row.GetValueOrDefault("VarName","")),RigTypes.Of(Kind)??"object",UnrealText.Unquote(Row.GetValueOrDefault("DefaultValue",""))));
        }
        return Result;
    }
}
/// <summary>図の型と値の書き方。</summary>
internal static class RigTypes{
    internal const string Flow="FRigVMExecuteContext";
    /// <summary>C# の型。使わない型は null。</summary>
    internal static string? Of(string Type){
        if(Type.StartsWith("TArray<",StringComparison.Ordinal)){
            if(Of(Type[7..^1]) is {} Inside){return "List<"+Inside+">";}
            return null;
        }
        switch(Type){
            case "bool":return "bool";
            case "int32":
            case "uint32":
            case "uint16":
            case "uint8":return "int";
            case "float":
            case "double":return "float";
            case "FName":
            case "FString":
            case "FText":return "string";
            case "FVector":return "Vector3";
            case "FVector2D":return "Vector2";
            case "FQuat":return "Quaternion";
            case "FRotator":return "回り";
            case "FTransform":
            case "FEulerTransform":return "置き";
            case "FRigElementKey":return "鍵";
            case "FRigElementKeyCollection":return "List<鍵>";
            case "FControlRigSpline":return "操る曲線?";
            case "FRuntimeFloatCurve":return "折れ線";
            case Flow:return null;
        }
        if(Type.StartsWith('E')){return "string";}
        if(Type.StartsWith("FRigUnit_",StringComparison.Ordinal)){return Type[9..];}
        if(Type.StartsWith('F')){return Type[1..];}
        return null;
    }
    internal static string Real(string? Text){
        var Value=(float)UnrealText.Number(Text,0);
        if(!float.IsFinite(Value)){return "0f";}
        return Value.ToString("R",CultureInfo.InvariantCulture)+"f";
    }
    /// <summary>組み込みの型の、項目の名前。並べた順に渡す。</summary>
    internal static readonly Dictionary<string,(string Name,string Type)[]> Parts=new(StringComparer.Ordinal){
        ["Vector3"]=[("X","float"),("Y","float"),("Z","float")],
        ["Vector2"]=[("X","float"),("Y","float")],
        ["Quaternion"]=[("X","float"),("Y","float"),("Z","float"),("W","float")],
        ["回り"]=[("Pitch","float"),("Yaw","float"),("Roll","float")],
        ["置き"]=[("Translation","Vector3"),("Rotation","Quaternion"),("Scale3D","Vector3")],
        ["鍵"]=[("Type","string"),("Name","string")],
        ["LinearColor"]=[("R","float"),("G","float"),("B","float"),("A","float")],
    };
    internal static string Empty(string Type){
        if(Type.StartsWith("List<",StringComparison.Ordinal)){return "new "+Type+"()";}
        return Type switch{"bool"=>"false","int"=>"0","float"=>"0f","string"=>"\"\"","置き"=>"置き.無","Quaternion"=>"Quaternion.Identity","折れ線"=>"new 折れ線([])","Vector3" or "Vector2" or "回り" or "鍵"=>"default("+Type+")","操る曲線?"=>"(操る曲線?)null",_=>"new "+Type+"()"};
    }
}
/// <summary>図 1 個を書く。</summary>
internal sealed class RigWriter(Source Source,Library Library,Action<string> Miss){
    private readonly Dictionary<string,(string Name,string Type)> Members=new(StringComparer.OrdinalIgnoreCase);
    /// <summary>関数の名前から、書いた名前と、出る口。</summary>
    private readonly Dictionary<string,(string Method,RigNode Node)> Functions=new(StringComparer.Ordinal);
    private int Number;
    /// <summary>書いている関数の中だけの名前。</summary>
    private Dictionary<string,(string Name,string Type)> Inner=new(StringComparer.OrdinalIgnoreCase);
    private RigGraph? Function;
    private List<string> Hoisted=[];
    private StringBuilder Body=new();
    private int Depth;
    /// <summary>もう計算した節と、その値の名前。区切りごとに積む。</summary>
    private List<Dictionary<RigNode,string>> Done=[];
    /// <summary>働きを写さない節。目印の線や、画面に見せるだけの物、書き方の分からない変形。</summary>
    private static bool Shown(string Work)=>Work.Contains("Debug",StringComparison.Ordinal)||Work is "DrawControlRigSpline" or "HierarchySetShapeSettings" or "SendEvent" or "SetControlColor";
    // 読む。
    private static RigPin ReadPin(UnrealObject Raw){
        var Pin=new RigPin(Raw.Name){Type=UnrealText.Unquote(Raw.Get("CPPType")??""),Default=UnrealText.Unquote(Raw.Get("DefaultValue")??""),Direction=Raw.Get("Direction")??""};
        foreach(var Child in Raw.Children){
            if(Child.Class.EndsWith(".RigVMPin",StringComparison.Ordinal)){Pin.Children.Add(ReadPin(Child));}
        }
        return Pin;
    }
    private static RigGraph ReadGraph(UnrealObject Raw,RigNode? Owner){
        var Graph=new RigGraph(){Owner=Owner};
        foreach(var (Key,Value) in Raw.Properties){
            if(!Key.StartsWith("LocalVariables(",StringComparison.Ordinal)){continue;}
            var Row=UnrealText.Struct(Value);
            Graph.Locals.Add((UnrealText.Unquote(Row.GetValueOrDefault("Name","")),RigTypes.Of(UnrealText.Unquote(Row.GetValueOrDefault("CPPType","")))??"object",UnrealText.Unquote(Row.GetValueOrDefault("DefaultValue",""))));
        }
        foreach(var Item in Raw.Children){
            var Kind=Item.Class[(Item.Class.LastIndexOf('.')+1)..];
            if(Kind=="RigVMLink"){
                var (From,To)=(UnrealText.Unquote(Item.Get("SourcePinPath")??""),UnrealText.Unquote(Item.Get("TargetPinPath")??""));
                Graph.Sources[To]=From;
                if(!Graph.Targets.TryGetValue(From,out var List_)){Graph.Targets.Add(From,List_=[]);}
                List_.Add(To);
                continue;
            }
            if(Kind.EndsWith("Node",StringComparison.Ordinal)&&Kind!="RigVMCommentNode"){Graph.Nodes[Item.Name]=ReadNode(Item,Kind,Graph);}
        }
        return Graph;
    }
    /// <summary>口の中に差し込まれた節。線は、ほかの節と同じく名前で指す。</summary>
    private static void ReadInjected(UnrealObject Raw,RigGraph Graph){
        foreach(var Child in Raw.Children){
            var Kind=Child.Class[(Child.Class.LastIndexOf('.')+1)..];
            if(Kind is "RigVMPin" or "RigVMInjectionInfo"){ReadInjected(Child,Graph);}else if(Kind.EndsWith("Node",StringComparison.Ordinal)){Graph.Nodes[Child.Name]=ReadNode(Child,Kind,Graph);}
        }
    }
    private static RigNode ReadNode(UnrealObject Raw,string Kind,RigGraph Graph){
        var Node=new RigNode(){Name=Raw.Name,Kind=Kind,Raw=Raw,Graph=Graph};
        foreach(var Child in Raw.Children){
            if(Child.Class.EndsWith(".RigVMPin",StringComparison.Ordinal)){
                Node.Pins.Add(ReadPin(Child));
                ReadInjected(Child,Graph);
            }
            if(Child.Class.EndsWith("RigVMGraph",StringComparison.Ordinal)){Node.Inside=ReadGraph(Child,Node);}
        }
        var Work=UnrealText.Unquote(Raw.Get("ResolvedFunctionName")??"");
        if(Work.Length==0){Work=UnrealText.Unquote(Raw.Get("TemplateNotation")??"");}
        var End=Work.IndexOfAny([':','(']);
        if(End>=0){Work=Work[..End];}
        foreach(var Start in (ReadOnlySpan<string>)["FRigUnit_","FRigVMFunction_","DISPATCH_RigVMDispatch_","DISPATCH_RigDispatch_"]){
            if(Work.StartsWith(Start,StringComparison.Ordinal)){Work=Work[Start.Length..];}
        }
        Node.Work=Work.Replace("MathDouble","MathFloat",StringComparison.Ordinal);
        return Node;
    }
    // 書く。
    private void Line(string Text)=>this.Body.Append(' ',(this.Depth+2)*4).Append(Text).Append('\n');
    private void Open(string Text){
        this.Line(Text);
        this.Depth++;
        this.Done.Add([]);
    }
    private void Close(string Text="}"){
        this.Depth--;
        this.Done.RemoveAt(this.Done.Count-1);
        this.Line(Text);
    }
    private string Lack(string What,string Type){
        Miss(T("操る図：","Control Rig: ","Control Rig: ","控制绑定图：","컨트롤 릭: ")+What);
        return RigTypes.Empty(Type);
    }
    internal string Write(string Class,string Package,UnrealObject Root){
        var Text=new StringBuilder("using System.Numerics;\ninternal sealed class ").Append(Class).Append(":操り{\n");
        foreach(var (Name,Type,Default) in ControlRigs.Variables(Root)){
            var Field=ControlRigs.Field(Name);
            this.Members[Name]=(Field,Type);
            Text.Append("    internal ").Append(Type).Append(' ').Append(Field).Append('=').Append(this.Literal(Type,Default)).Append(";\n");
        }
        if(Root.Children.Find(static Item=>Item.Class.EndsWith(".RigVMFunctionLibrary",StringComparison.Ordinal)) is {} Shelf){
            foreach(var Node in ReadGraph(Shelf,null).Nodes.Values){this.Functions[Node.Name]=("関数"+this.Functions.Count+"_"+Source.Identifier(Node.Name),Node);}
        }
        var Works=new SortedDictionary<string,StringBuilder>(StringComparer.Ordinal);
        foreach(var Model in Root.Children.Where(static Item=>Item.Class.EndsWith(".RigVMGraph",StringComparison.Ordinal))){
            var Graph=ReadGraph(Model,null);
            foreach(var Node in Graph.Nodes.Values){
                var Method=Node.Work switch{"BeginExecution"=>"前向き","PrepareForExecution"=>"組み立て","InverseExecution"=>"逆向き",_=>""};
                if(Method.Length==0){continue;}
                this.Begin(null);
                this.Follow(Node,"ExecutePin");
                if(!Works.TryGetValue(Method,out var Written)){Works.Add(Method,Written=new());}
                Written.Append(this.Finish());
            }
        }
        Works.TryAdd("前向き",new());
        foreach(var (Method,Written) in Works){Text.Append("    protected override void ").Append(Method).Append("(){\n").Append(Written).Append("    }\n");}
        foreach(var (Method,Node) in this.Functions.Values){this.WriteFunction(Text,Method,Node);}
        Text.Append("    internal override string 場所=>").Append(Names.Quote(Package)).Append(";\n");
        Text.Append("    protected override string 骨組みの表()=>\"\"\"\n").Append(this.Rows(Package)).Append("        \"\"\";\n}\n");
        return Text.ToString();
    }
    private void Begin(RigGraph? Function){
        (this.Function,this.Inner,this.Hoisted,this.Body,this.Depth,this.Done)=(Function,new(StringComparer.OrdinalIgnoreCase),[],new(),0,[[]]);
    }
    private string Finish(){
        var Text=new StringBuilder();
        foreach(var Item in this.Hoisted){Text.Append("        ").Append(Item).Append('\n');}
        return Text.Append(this.Body).ToString();
    }
    /// <summary>値を運ぶ口。実行の順番の線は除く。</summary>
    private static IEnumerable<RigPin> Values(RigNode Node,string Direction)=>Node.Pins.Where(Item=>Item.Type!=RigTypes.Flow&&(Item.Direction==Direction||Item.Direction=="IO")&&RigTypes.Of(Item.Type) is not null);
    private static string Returns(IReadOnlyList<RigPin> Outs)=>Outs.Count switch{0=>"void",1=>RigTypes.Of(Outs[0].Type)!,_=>"("+string.Join(",",Outs.Select(static (Item,Index)=>RigTypes.Of(Item.Type)+" 出"+Index))+")"};
    private void WriteFunction(StringBuilder Text,string Method,RigNode Node){
        if(Node.Inside is not {} Inside){return;}
        this.Begin(Inside);
        var Entry=Inside.Nodes.Values.First(static Item=>Item.Kind=="RigVMFunctionEntryNode");
        var Return=Inside.Nodes.Values.FirstOrDefault(static Item=>Item.Kind=="RigVMFunctionReturnNode");
        var Ins=new List<string>();
        foreach(var Pin in Values(Node,"Input")){
            var Name="入"+Ins.Count;
            this.Inner[Pin.Name]=(Name,RigTypes.Of(Pin.Type)!);
            Ins.Add(RigTypes.Of(Pin.Type)+" "+Name);
        }
        foreach(var (Name,Type,Default) in Inside.Locals){
            var Local="中"+this.Number++;
            this.Inner[Name]=(Local,Type);
            this.Hoisted.Add(Type+" "+Local+"="+this.Literal(Type,Default)+";");
        }
        foreach(var Pin in Entry.Pins.Where(static Item=>Item.Type==RigTypes.Flow)){this.Follow(Entry,Pin.Name);}
        var Outs=Values(Node,"Output").Where(static Item=>Item.Direction=="Output").ToArray();
        var Results=Outs.Select(Pin=>{
            if(Return?.Pin(Pin.Name) is {} Source_){return this.Read(Return,Source_,Pin.Name);}
            return RigTypes.Empty(RigTypes.Of(Pin.Type)!);
        }).ToArray();
        if(Results.Length==1){this.Line("return "+Results[0]+";");}
        if(Results.Length>1){this.Line("return ("+string.Join(",",Results)+");");}
        Text.Append("    private ").Append(Returns(Outs)).Append(' ').Append(Method).Append('(').Append(string.Join(",",Ins)).Append("){\n").Append(this.Finish()).Append("    }\n");
    }
    /// <summary>実行の線をたどって、文を並べる。</summary>
    private void Follow(RigNode Node,string Path){
        if(!Node.Graph.Targets.TryGetValue(Node.Name+"."+Path,out var Targets)){return;}
        foreach(var To in Targets){
            var Dot=To.IndexOf('.');
            if(Node.Graph.Nodes.TryGetValue(To[..Dot],out var Next)){this.Run(Next,To[(Dot+1)..]);}
        }
    }
    private void Block(string Head,Action Inside){
        this.Open(Head);
        Inside();
        this.Close();
    }
    private void Run(RigNode Node,string Path){
        switch(Node.Kind){
            case "RigVMFunctionReturnNode":
                // まとめた節の外へ続く。関数の終わりなら、呼んだ側が続ける。
                if(Node.Graph.Owner is {} Owner&&Node.Graph!=this.Function){this.Follow(Owner,Path);}
                return;
            case "RigVMRerouteNode":this.Follow(Node,Path);return;
            case "RigVMCollapseNode":
            case "RigVMAggregateNode":
                if(Node.Inside?.Nodes.Values.FirstOrDefault(static Item=>Item.Kind=="RigVMFunctionEntryNode") is {} Entry){this.Follow(Entry,Path);}
                return;
            case "RigVMFunctionReferenceNode":
                this.Call(Node);
                this.Follow(Node,Path);
                return;
            case "RigVMVariableNode":
                if(this.Find(VariableName(Node)) is {} Variable&&Node.Pin("Value") is {} Value){
                    var Written=this.Read(Node,Value,"Value");
                    if(Variable.Type.StartsWith("List<",StringComparison.Ordinal)){Written="変える.写す("+Written+")";}
                    this.Line(Variable.Name+"="+Written+";");
                }else{this.Lack(T("変数 ","Variable ","Variable ","变量 ","변수 ")+VariableName(Node),"int");}
                this.Follow(Node,Path);
                return;
        }
        string In(string Name,string Type)=>this.In(Node,Name,Type);
        switch(Node.Work){
            case "Sequence":
            case "SequenceExecution":
                foreach(var Pin in Node.Pins.Where(static Item=>Item.Type==RigTypes.Flow&&Item.Direction=="Output")){this.Follow(Node,Pin.Name);}
                return;
            case "ControlFlowBranch":
                this.Open("if("+In("Condition","bool")+"){");
                this.Follow(Node,"True");
                this.Close("} else {");
                this.Depth++;
                this.Done.Add([]);
                this.Follow(Node,"False");
                this.Close();
                this.Follow(Node,"Completed");
                return;
            case "SwitchInt32":{
                var Cases=Node.Pin("Cases")?.Children??[];
                this.Line("switch("+In("Index","int")+"){");
                this.Depth++;
                foreach(var Item in Cases){
                    this.Block("case "+Item.Name+":{",()=>this.Follow(Node,"Cases."+Item.Name));
                    this.Line("break;");
                }
                this.Depth--;
                this.Line("}");
                this.Follow(Node,"Completed");
                return;
            }
            case "ArrayIterator":
            case "CollectionLoop":this.Loop(Node,Path);return;
            case "ArraySetAtIndex":this.Line("変える.入れる("+In("Array","")+","+In("Index","int")+","+In("Element","")+");");break;
            case "ArraySetNum":{
                var Type=RigTypes.Of(Node.Pin("Array")!.Type)!;
                this.Line("操る節.長さを変える("+In("Array","")+","+In("Num","int")+","+RigTypes.Empty(Type[5..^1])+");");
                break;
            }
            case "ArrayAdd":this.Keep(Node,"int","操る節.末に足す("+In("Array","")+","+In("Element","")+")");break;
            case "ArrayReset":this.Line(In("Array","")+".Clear();");break;
            case "ArrayReverse":this.Line(In("Array","")+".Reverse();");break;
            case "ArrayRemove":this.Line("操る節.除く("+In("Array","")+","+In("Index","int")+");");break;
            default:
                if(Shown(Node.Work)){break;}
                if(Library.Exact(ControlRigs.Works,Node.Work) is {} Method){
                    var Call=this.Written(Node,Method);
                    if(Method.Returns=="void"){this.Line(Call+";");}else if(Method.Returns.Contains('T',StringComparison.Ordinal)&&Node.Work=="GetMetadata"){this.Lack(T("流れの中の ","In the execution flow: ","En el flujo de ejecución: ","执行流中的 ","실행 흐름의 ")+Node.Work,"int");}else{this.Keep(Node,Method.Returns,Call);}
                }else{this.Lack(T("節 ","Node ","Nodo ","节点 ","노드 ")+Node.Work,"int");}
                break;
        }
        this.Follow(Node,Path);
    }
    /// <summary>流れの中の節の結果は、どの区切りからも読めるように、関数の始めで場所を取る。</summary>
    private void Keep(RigNode Node,string Type,string Value){
        var Name="値"+this.Number++;
        this.Hoisted.Add(Type+" "+Name+"=default!;");
        this.Line(Name+"="+Value+";");
        this.Done[0][Node]=Name;
    }
    private void Loop(RigNode Node,string Path){
        var Id=this.Number++;
        var From="Array";
        var Element="Element";
        if(Node.Work=="CollectionLoop"){(From,Element)=("Collection","Item");}
        var Type=RigTypes.Of(Node.Pin(Element)!.Type)??"object";
        this.Line("var 列"+Id+"=変える.写す("+this.In(Node,From,"")+");");
        this.Hoisted.Add("var 値"+Id+"=("+Element+":default("+Type+")!,Index:0,Count:0,Ratio:0f);");
        this.Done[0][Node]="値"+Id;
        this.Line("var 道"+Id+"=this.道;");
        this.Open("for(var 番"+Id+"=0;番"+Id+"<列"+Id+".Count;番"+Id+"++){");
        this.Line("値"+Id+"=(列"+Id+"[番"+Id+"],番"+Id+",列"+Id+".Count,番"+Id+"/(float)Math.Max(列"+Id+".Count-1,1));");
        this.Line("this.道=継ぐ(継ぐ(道"+Id+","+Id+"),番"+Id+");");
        this.Follow(Node,Path);
        this.Close();
        this.Line("this.道=道"+Id+";");
        this.Follow(Node,"Completed");
    }
    private void Call(RigNode Node){
        var Path=UnrealText.Unquote(UnrealText.Struct(UnrealText.Struct(Node.Raw.Get("ReferencedFunctionHeader")).GetValueOrDefault("LibraryPointer")).GetValueOrDefault("LibraryNodePath",""));
        if(!this.Functions.TryGetValue(Path[(Path.LastIndexOf('.')+1)..],out var Function)){
            this.Lack(T("ほかの図の関数 ","Function from another graph ","Función de otro grafo ","其他图的函数 ","다른 그래프의 함수 ")+Path,"int");
            return;
        }
        var Outs=Values(Function.Node,"Output").Where(static Item=>Item.Direction=="Output").ToArray();
        var Given=Values(Function.Node,"Input").Select(Pin=>{
            if(Node.Pin(Pin.Name) is {} Own){return this.Read(Node,Own,Own.Name);}
            return this.Value(Pin);
        }).ToArray();
        var Id=this.Number++;
        this.Line("var 道"+Id+"=this.道;");
        this.Line("this.道=継ぐ(道"+Id+","+Id+");");
        var Call="this."+Function.Method+"("+string.Join(",",Given)+")";
        if(Outs.Length==0){this.Line(Call+";");}else{this.Keep(Node,Returns(Outs),Call);}
        this.Line("this.道=道"+Id+";");
    }
    // 値。
    private static string VariableName(RigNode Node)=>Node.Pin("Variable")?.Default??"";
    private (string Name,string Type)? Find(string Name){
        if(this.Inner.TryGetValue(Name,out var Local)){return Local;}
        if(this.Members.TryGetValue(Name,out var Member)){return ("this."+Member.Name,Member.Type);}
        return null;
    }
    private string In(RigNode Node,string Name,string Type){
        if(Node.Pin(Name) is {} Pin){return this.Read(Node,Pin,Name);}
        return RigTypes.Empty(Type);
    }
    /// <summary>入る口の値。線があればその先、子の口があれば組み立て、無ければ書いてある値。</summary>
    private string Read(RigNode Node,RigPin Pin,string Path){
        if(Node.Graph.Sources.TryGetValue(Node.Name+"."+Path,out var From)){return this.Output(Node.Graph,From);}
        var Type=RigTypes.Of(Pin.Type)??"object";
        if(Pin.Children.Count==0||Type=="折れ線"){return this.Value(Pin);}
        if(Type.StartsWith("List<",StringComparison.Ordinal)){return "new "+Type+"{"+string.Join(",",Pin.Children.Select(Item=>this.Read(Node,Item,Path+"."+Item.Name)))+"}";}
        return this.Compose(Type,Name=>{
            if(Pin.Child(Name) is {} Item){return this.Read(Node,Item,Path+"."+Item.Name);}
            return null;
        });
    }
    private string Value(RigPin Pin)=>this.Literal(RigTypes.Of(Pin.Type)??"object",Pin.Default);
    /// <summary>項目ごとの値から、構造体を書く。</summary>
    private string Compose(string Type,Func<string,string?> Part){
        if(RigTypes.Parts.TryGetValue(Type,out var Known)){
            var Found=Known.Select(Item=>Part(Item.Name)).ToArray();
            if(Type=="置き"){
                Found[0]??=Part("Location");
                Found[2]??=Part("Scale");
            }
            for(var Index=0;Index<Found.Length;Index++){
                if(Found[Index] is not null){continue;}
                Found[Index]=RigTypes.Empty(Known[Index].Type);
                if(Type=="置き"&&Index==2){Found[Index]="Vector3.One";}
                if(Type=="Quaternion"&&Index==3){Found[Index]="1f";}
            }
            if(Type=="置き"&&Found[1]!.StartsWith("new 回り(",StringComparison.Ordinal)){Found[1]="操る節.MathQuaternionFromRotatorV2("+Found[1]+")";}
            return "new "+Type+"("+string.Join(",",Found)+")";
        }
        if(!Library.Structs.TryGetValue(Type,out var Fields)){return this.Lack(T("型 ","Type ","Tipo ","类型 ","타입 ")+Type,"object");}
        var Written=new List<string>();
        foreach(var Name in Fields.Keys){
            if(Part(Name) is {} Value){Written.Add(Name+"="+Value);}
        }
        if(Written.Count==0){return "new "+Type+"()";}
        return "new "+Type+"(){ "+string.Join(",",Written)+" }";
    }
    private string Literal(string Type,string Text){
        if(Type.StartsWith("List<",StringComparison.Ordinal)){
            var Items=UnrealText.Struct(Text).Values;
            return "new "+Type+"{"+string.Join(",",Items.Select(Item=>this.Literal(Type[5..^1],UnrealText.Unquote(Item))))+"}";
        }
        switch(Type){
            case "bool":
                if(UnrealText.Bool(Text,false)){return "true";}
                return "false";
            case "int":return ((int)UnrealText.Number(Text,0)).ToString(CultureInfo.InvariantCulture);
            case "float":return RigTypes.Real(Text);
            case "string":
                if(Text=="None"){return "\"\"";}
                return Names.Quote(Names.Enum(Text));
            case "折れ線":return Curve(Text);
            case "操る曲線?":
            case "object":return RigTypes.Empty(Type);
        }
        if(!Text.StartsWith('(')||Text is "()" or "(())"){return RigTypes.Empty(Type);}
        var Values=UnrealText.Struct(Text);
        return this.Compose(Type,Name=>{
            if(!Values.TryGetValue(Name,out var Value)){return null;}
            var Kind="string";
            if(RigTypes.Parts.TryGetValue(Type,out var Known)){
                Kind=Known.FirstOrDefault(Item=>Item.Name==Name).Type??"Vector3";
                if(Name=="Rotation"&&Value.Contains("Pitch",StringComparison.Ordinal)){Kind="回り";}
            }else if(Library.Structs.TryGetValue(Type,out var Fields)){Kind=Fields[Name];}
            return this.Literal(Kind,UnrealText.Unquote(Value));
        });
    }
    private static string Curve(string Text){
        var Data=UnrealText.Struct(Text);
        var Keys=UnrealText.Struct(UnrealText.Struct(Data.GetValueOrDefault("EditorCurveData")).GetValueOrDefault("Keys")).Values.Select(static Item=>{
            var Key=UnrealText.Struct(Item);
            var Shape=Key.GetValueOrDefault("InterpMode") switch{"RCIM_Constant"=>"Constant","RCIM_Cubic"=>"Cubic",_=>"Linear"};
            return "("+RigTypes.Real(Key.GetValueOrDefault("Time"))+","+RigTypes.Real(Key.GetValueOrDefault("Value"))+","+RigTypes.Real(Key.GetValueOrDefault("ArriveTangent"))+","+RigTypes.Real(Key.GetValueOrDefault("LeaveTangent"))+","+Names.Quote(Shape)+")";
        });
        return "new 折れ線(["+string.Join(",",Keys)+"])";
    }
    /// <summary>「節.口.項目」の値。</summary>
    private string Output(RigGraph Graph,string Path){
        var Parts=Path.Split('.');
        if(Parts.Length<2||!Graph.Nodes.TryGetValue(Parts[0],out var Node)||Node.Pin(Parts[1]) is not {} Pin){return this.Lack(T("線の先 ","Link destination ","Destino del enlace ","连线目标 ","연결선의 대상 ")+Path,"object");}
        var Type=RigTypes.Of(Pin.Type)??"object";
        var Whole=this.Whole(Node,Pin,Path[(Parts[0].Length+1)..],out var Taken);
        if(Taken){return Whole;}
        foreach(var Part in Parts.AsSpan(2)){
            if(int.TryParse(Part,NumberStyles.None,CultureInfo.InvariantCulture,out var Index)){
                Whole="操る節.要素("+Whole+","+Index+")";
                Type=Type[5..^1];
                continue;
            }
            var Name=Part;
            if(Type=="置き"){Name=Part switch{"Location"=>"Translation","Scale"=>"Scale3D",_=>Part};}
            Whole+="."+Name;
            if(RigTypes.Parts.TryGetValue(Type,out var Known)){Type=Known.FirstOrDefault(Item=>Item.Name==Name).Type??"object";}else{Type=Library.Structs.GetValueOrDefault(Type)?.GetValueOrDefault(Name)??"object";}
        }
        return Whole;
    }
    /// <param name="Taken">項目まで含めた値を返したか。</param>
    private string Whole(RigNode Node,RigPin Pin,string Path,out bool Taken){
        Taken=false;
        var Type=RigTypes.Of(Pin.Type)??"object";
        switch(Node.Kind){
            case "RigVMVariableNode":
                if(this.Find(VariableName(Node)) is {} Variable){return Variable.Name;}
                // まとめた節の中では、その節に入る値も、変数として読める。
                for(var Graph=Node.Graph;Graph!=this.Function&&Graph.Owner is {} Around;Graph=Around.Graph){
                    if(Around.Pin(VariableName(Node)) is {Direction:"Input"} Given_){
                        Taken=true;
                        var Rest=Path.IndexOf('.');
                        if(Rest<0){return this.Path(Around,Given_.Name);}
                        return this.Path(Around,Given_.Name+Path[Rest..]);
                    }
                }
                return this.Lack(T("変数 ","Variable ","Variable ","变量 ","변수 ")+VariableName(Node),Type);
            case "RigVMFunctionEntryNode":
                if(Node.Graph==this.Function){
                    if(this.Find(Pin.Name) is {} Given){return Given.Name;}
                    return this.Lack(T("入る値 ","Input value ","Valor de entrada ","输入值 ","입력 값 ")+Pin.Name,Type);
                }
                // まとめた節の、外から入る値。
                if(Node.Graph.Owner is {} Owner){
                    Taken=true;
                    return this.Path(Owner,Path);
                }
                return this.Lack(T("入る値 ","Input value ","Valor de entrada ","输入值 ","입력 값 ")+Pin.Name,Type);
            case "RigVMCollapseNode":
            case "RigVMAggregateNode":
                Taken=true;
                if(Node.Inside?.Nodes.Values.FirstOrDefault(static Item=>Item.Kind=="RigVMFunctionReturnNode") is {} Return){return this.Path(Return,Path);}
                return this.Lack(T("まとめた節 ","Collapsed node ","Nodo agrupado ","折叠节点 ","접은 노드 ")+Node.Name,Type);
            case "RigVMRerouteNode":
                Taken=true;
                return this.Path(Node,Path);
        }
        // 出る口ではない口からの線は、その口自身の値。
        if(Pin.Direction is "Input" or "Visible"||Node.Work=="Constant"){
            Taken=true;
            return this.Path(Node,Path);
        }
        // 並びをその場で変える節は、並びをそのまま流す。
        if(Pin.Direction=="IO"){return this.Read(Node,Pin,Pin.Name);}
        for(var Index=this.Done.Count-1;Index>=0;Index--){
            if(this.Done[Index].TryGetValue(Node,out var Ready)){return this.Pick(Node,Pin,Ready);}
        }
        if(Node.Kind=="RigVMFunctionReferenceNode"){
            if(Node.Pins.Exists(static Item=>Item.Type==RigTypes.Flow)){return this.Lack(T("まだ動いていない関数 ","Function not yet supported ","Función aún no compatible ","尚未支持的函数 ","아직 동작하지 않는 함수 ")+Node.Name,Type);}
            this.Call(Node);
            if(this.Done[0].Remove(Node,out var Made)){
                this.Done[^1][Node]=Made;
                return this.Pick(Node,Pin,Made);
            }
            return RigTypes.Empty(Type);
        }
        if(Node.Pins.Exists(static Item=>Item.Type==RigTypes.Flow)){return this.Lack(T("まだ動いていない節 ","Node not yet supported ","Nodo aún no compatible ","尚未支持的节点 ","아직 동작하지 않는 노드 ")+Node.Work,Type);}
        var Value=this.Pure(Node,Type);
        var Name="値"+this.Number++;
        this.Line("var "+Name+"="+Value+";");
        this.Done[^1][Node]=Name;
        return this.Pick(Node,Pin,Name);
    }
    /// <summary>まとめた節などの口の、項目まで含めた値。線は、口全体にも、途中の項目にも付く。</summary>
    private string Path(RigNode Node,string Path){
        var Parts=Path.Split('.');
        for(var Length=Parts.Length;Length>0;Length--){
            if(Node.Graph.Sources.TryGetValue(Node.Name+"."+string.Join('.',Parts[..Length]),out var From)){
                var Rest="";
                if(Length<Parts.Length){Rest="."+string.Join('.',Parts[Length..]);}
                return this.Output(Node.Graph,From+Rest);
            }
        }
        var Pin=Node.Pin(Parts[0]);
        foreach(var Part in Parts.AsSpan(1)){Pin=Pin?.Child(Part);}
        if(Pin is null){return this.Lack(T("口 ","Pin ","Pin ","引脚 ","핀 ")+Node.Name+"."+Path,"object");}
        return this.Read(Node,Pin,Path);
    }
    /// <summary>節の結果から、口に当たる値を取る。</summary>
    private string Pick(RigNode Node,RigPin Pin,string Name){
        if(Node.Kind=="RigVMFunctionReferenceNode"){
            var Outs=Node.Pins.Where(static Item=>Item.Direction=="Output"&&Item.Type!=RigTypes.Flow&&RigTypes.Of(Item.Type) is not null).ToList();
            // 呼ぶ側と関数で、口の並びは同じ。名前で合わせる。
            if(Outs.Count<2){return Name;}
            var Path=UnrealText.Unquote(UnrealText.Struct(UnrealText.Struct(Node.Raw.Get("ReferencedFunctionHeader")).GetValueOrDefault("LibraryPointer")).GetValueOrDefault("LibraryNodePath",""));
            if(!this.Functions.TryGetValue(Path[(Path.LastIndexOf('.')+1)..],out var Function)){return RigTypes.Empty(RigTypes.Of(Pin.Type)??"object");}
            return Name+".出"+Values(Function.Node,"Output").Where(static Item=>Item.Direction=="Output").ToList().FindIndex(Item=>Item.Name==Pin.Name);
        }
        if(Node.Work is "ArrayIterator" or "CollectionLoop"){return Name+"."+Pin.Name;}
        if(Node.Work=="ArrayFind"){return Name+"."+Pin.Name;}
        if(Library.Exact(ControlRigs.Works,Node.Work) is {Parts.Count:>0} Method){
            if(Method.Parts.Contains(Pin.Name)){return Name+"."+Pin.Name;}
            return this.Lack(T("出る口 ","Output pin ","Pin de salida ","输出引脚 ","출력 핀 ")+Node.Work+"."+Pin.Name,RigTypes.Of(Pin.Type)??"object");
        }
        return Name;
    }
    private string Written(RigNode Node,LibraryMethod Method){
        var Given=new List<string>();
        foreach(var Parameter in Method.Parameters){
            switch(Parameter.Name){
                case "操":Given.Add("this");continue;
                case "節":Given.Add((this.Number++).ToString(CultureInfo.InvariantCulture));continue;
            }
            if(Node.Pin(Parameter.Name) is {} Pin){Given.Add(this.Read(Node,Pin,Pin.Name));}else{Given.Add(this.Lack(T("入る口 ","Input pin ","Pin de entrada ","输入引脚 ","입력 핀 ")+Node.Work+"."+Parameter.Name,Parameter.Type));}
        }
        return ControlRigs.Works+"."+Method.Name+"("+string.Join(",",Given)+")";
    }
    /// <summary>流れに乗らない節の値。</summary>
    private string Pure(RigNode Node,string Type){
        string In(string Name,string Kind="")=>this.In(Node,Name,Kind);
        switch(Node.Work){
            case "If":return "変える.選ぶ("+In("Condition","bool")+","+In("True")+","+In("False")+")";
            case "ArrayMake":return In("Values");
            case "ArrayClone":return "変える.写す("+In("Array")+")";
            case "ArrayGetNum":return In("Array")+".Count";
            case "ArrayGetAtIndex":return "操る節.要素("+In("Array")+","+In("Index","int")+")";
            case "ArrayFind":{
                var Found="番"+this.Number++;
                this.Line("var "+Found+"="+In("Array")+".IndexOf("+In("Element")+");");
                return "(Index:"+Found+",Success:"+Found+">=0)";
            }
            case "CoreEquals":return "("+In("A")+")==("+In("B")+")";
            case "CoreNotEquals":return "("+In("A")+")!=("+In("B")+")";
            case "MakeStruct":return In("Elements");
        }
        if(Library.Exact(ControlRigs.Works,Node.Work) is {} Method){return this.Written(Node,Method);}
        return this.Lack(T("節 ","Node ","Nodo ","节点 ","노드 ")+Node.Work,Type);
    }
    // 骨組み。
    private string Rows(string Package){
        var File_=Source.File(Package,".rig.json");
        if(!File.Exists(File_)){
            Miss(T("操る図の骨組みの書き出しが無い：","No export for the Control Rig skeleton: ","Falta la exportación del esqueleto del Control Rig: ","缺少控制绑定图骨架的导出：","컨트롤 릭 뼈대의 내보내기가 없음: ")+Package);
            return "\n";
        }
        var Text=new StringBuilder();
        using var Json=JsonDocument.Parse(File.ReadAllBytes(File_));
        var Places=new Dictionary<string,float[]?>(StringComparer.Ordinal);
        foreach(var Row in Json.RootElement.EnumerateArray()){Places[Row.GetProperty("type").GetString()+":"+Row.GetProperty("name").GetString()]=Ten(Row,"global");}
        foreach(var Row in Json.RootElement.EnumerateArray()){
            if(Row.GetProperty("type").GetString()==ControlShapes.LibraryRow){continue;}
            string Word(string Name){
                if(Row.TryGetProperty(Name,out var Value)&&Value.ValueKind==JsonValueKind.String){return Value.GetString()!;}
                return "";
            }
            string Numbers(float[]? Value){
                if(Value is null){return "";}
                var All=Value.Select(static Item=>Item.ToString("0.######",CultureInfo.InvariantCulture)).ToArray();
                if(string.Join(',',All)=="0,0,0,0,0,0,1,1,1,1"){return "";}
                return string.Join(',',All);
            }
            var Parents=new List<string>();
            float[]? Around=null;
            var Most=0.0;
            if(Row.TryGetProperty("parents",out var Above)&&Above.ValueKind==JsonValueKind.Array){
                var Weights=Array.Empty<double>();
                if(Row.TryGetProperty("weights",out var Given)&&Given.ValueKind==JsonValueKind.Array){Weights=[.. Given.EnumerateArray().Select(static Item=>UnrealText.Number(UnrealText.Struct(Item.GetString()).GetValueOrDefault("Location"),0))];}
                var Index=0;
                foreach(var Item in Above.EnumerateArray()){
                    var Weight=0.0;
                    if(Index<Weights.Length){Weight=Weights[Index];}else if(Index==0){Weight=1;}
                    Parents.Add(Kind(Item.GetProperty("type").GetString()!)+":"+Item.GetProperty("name").GetString()+"="+Weight.ToString("0.####",CultureInfo.InvariantCulture));
                    if(Weight>Most){(Most,Around)=(Weight,Places.GetValueOrDefault(Item.GetProperty("type").GetString()+":"+Item.GetProperty("name").GetString()));}
                    Index++;
                }
            }
            // ずれは全体の置き方で書き出してある。親から見た置き方に直す。
            var Offset=Ten(Row,"offset");
            if(Offset is not null&&Around is not null){Offset=Inside(Offset,Around);}
            var Settings=UnrealText.Struct(Word("settings"));
            string Setting(string Name)=>Names.Enum(UnrealText.Unquote(Settings.GetValueOrDefault(Name,"")));
            var ControlType=Setting("ControlType");
            var Value_=StartOf(ControlType,Setting("PrimaryAxis"),Word("value"),Ten(Row,"local"));
            Text.Append("        ").Append(string.Join('\t',Kind(Word("type")),Word("name"),string.Join('|',Parents),Numbers(Ten(Row,"local")),Numbers(Offset),ControlType,Setting("PrimaryAxis"),Value_,UnrealText.Unquote(Settings.GetValueOrDefault("DisplayName","")))).Append('\n');
        }
        // 空の行だけでも、生の文字の書き方には 1 行が要る。
        if(Text.Length==0){Text.Append('\n');}
        return Text.ToString();
    }
    /// <summary>場所 3 つ、向きの四元数、大きさ 3 つ。</summary>
    private static float[]? Ten(JsonElement Row,string Name){
        if(!Row.TryGetProperty(Name,out var Value)||Value.ValueKind!=JsonValueKind.Object){return null;}
        return [.. new[]{"location","rotation","scale"}.SelectMany(Part=>Value.GetProperty(Part).EnumerateArray()).Select(static Item=>(float)Item.GetDouble())];
    }
    private static float[] Inside(float[] Whole,float[] Around){
        var Back=System.Numerics.Quaternion.Conjugate(new(Around[3],Around[4],Around[5],Around[6]));
        var Place=System.Numerics.Vector3.Transform(new(Whole[0]-Around[0],Whole[1]-Around[1],Whole[2]-Around[2]),Back);
        var Turn=System.Numerics.Quaternion.Normalize(Back*new System.Numerics.Quaternion(Whole[3],Whole[4],Whole[5],Whole[6]));
        float Over(float Value,int Index){
            if(Around[Index]==0){return Value;}
            return Value/Around[Index];
        }
        return [Over(Place.X,7),Over(Place.Y,8),Over(Place.Z,9),Turn.X,Turn.Y,Turn.Z,Turn.W,Over(Whole[7],7),Over(Whole[8],8),Over(Whole[9],9)];
    }
    private static string Kind(string Type)=>Type.ToUpperInvariant() switch{"BONE"=>"Bone","CONTROL"=>"Control","NULL" or "SPACE"=>"Null","CURVE"=>"Curve",_=>Type};
    /// <summary>数のつまみの始めの値。数でないつまみと、0 のつまみは空。</summary>
    /// <param name="Local">親から見た置き方。数のつまみでは、値の分だけ軸の方へ動いている。</param>
    internal static string StartOf(string ControlType,string Axis,string Value,float[]? Local){
        if(ControlType is "Float" or "ScaleFloat" or "Vector2D"){return Small(Value,ControlType);}
        if(ControlType is not("Bool" or "Integer")||Local is null){return "";}
        // 入り切りと整数は、小数の枠に別の形で詰めてあり、枠の数からは読めない。置き方の方に、同じ値がある。
        var Index=0;
        if(ControlType=="Integer"){Index=Math.Max("XYZ".IndexOf(Axis,StringComparison.Ordinal),0);}
        if(Local[Index]==0){return "";}
        return string.Create(CultureInfo.InvariantCulture,$"{Local[Index]:0},0,0");
    }
    /// <summary>UE は小数を 4×4 の枠に詰めて書くので、始めの 2 つを取る。</summary>
    private static string Small(string Text,string Type){
        var Found=System.Text.RegularExpressions.Regex.Matches(Text,@"Float\d\d=(-?[\d.]+(?:e[-+]?\d+)?)");
        double At(int Index){
            if(Index<Found.Count){return double.Parse(Found[Index].Groups[1].Value,CultureInfo.InvariantCulture);}
            return 0;
        }
        var (X,Y)=(At(0),At(1));
        if(Type!="Vector2D"){Y=0;}
        if(X==0&&Y==0){return "";}
        return string.Create(CultureInfo.InvariantCulture,$"{X:0.######},{Y:0.######},0");
    }
}
