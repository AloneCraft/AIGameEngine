using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Code;
/// <summary>値の線を、C# の式に直す。</summary>
internal sealed partial class Emitter{
    /// <summary>どの型でも受け取る引数。</summary>
    [System.Text.RegularExpressions.GeneratedRegex("\\b(T|K|V)\\b")]private static partial System.Text.RegularExpressions.Regex Open();
    /// <summary>短い演算子で書ける関数。</summary>
    private static readonly Dictionary<string,string> Operators=new(StringComparer.Ordinal){
        ["Multiply_DoubleDouble"]="*",["Multiply_FloatFloat"]="*",["Multiply_IntInt"]="*",["Multiply_IntFloat"]="*",["Multiply_VectorFloat"]="*",["Multiply_VectorVector"]="*",["Multiply_VectorInt"]="*",["Multiply_LinearColorFloat"]="*",["Multiply_Vector2DFloat"]="*",["Multiply_Vector2DVector2D"]="*",
        ["Add_DoubleDouble"]="+",["Add_FloatFloat"]="+",["Add_IntInt"]="+",["Add_VectorVector"]="+",["Add_VectorFloat"]="+",["Add_Vector2DVector2D"]="+",
        ["Subtract_DoubleDouble"]="-",["Subtract_FloatFloat"]="-",["Subtract_IntInt"]="-",["Subtract_VectorVector"]="-",["Subtract_VectorFloat"]="-",["Subtract_Vector2DVector2D"]="-",
        ["Less_DoubleDouble"]="<",["Less_IntInt"]="<",["LessEqual_DoubleDouble"]="<=",["LessEqual_IntInt"]="<=",["Greater_DoubleDouble"]=">",["Greater_IntInt"]=">",["GreaterEqual_DoubleDouble"]=">=",["GreaterEqual_IntInt"]=">=",
        ["EqualEqual_DoubleDouble"]="==",["EqualEqual_IntInt"]="==",["EqualEqual_BoolBool"]="==",["EqualEqual_ByteByte"]="==",["EqualEqual_NameName"]="==",["EqualEqual_ObjectObject"]="==",["EqualEqual_ClassClass"]="==",["EqualEqual_StrStr"]="==",
        ["NotEqual_DoubleDouble"]="!=",["NotEqual_IntInt"]="!=",["NotEqual_BoolBool"]="!=",["NotEqual_ByteByte"]="!=",["NotEqual_NameName"]="!=",["NotEqual_ObjectObject"]="!=",["NotEqual_StrStr"]="!=",
        ["BooleanAND"]="&&",["BooleanOR"]="||",["BooleanXOR"]="!=",["Concat_StrStr"]="+",
    };
    private static readonly Dictionary<string,(string Pin,string Format)> Simple=new(StringComparer.Ordinal){
        ["Not_PreBool"]=("A","(!{0})"),["Conv_IntToDouble"]=("InInt","((LogicalScalar){0})"),["Conv_IntToFloat"]=("InInt","((LogicalScalar){0})"),["Conv_FloatToDouble"]=("InFloat","{0}"),["Conv_DoubleToFloat"]=("InDouble","{0}"),
        ["Conv_NameToString"]=("InName","{0}"),["Conv_StringToName"]=("InString","{0}"),["Conv_StringToText"]=("InString","{0}"),["Conv_TextToString"]=("InText","{0}"),["Conv_NameToText"]=("InName","{0}"),
        ["MakeLiteralInt"]=("Value","{0}"),["MakeLiteralBool"]=("Value","{0}"),["MakeLiteralName"]=("Value","{0}"),["MakeLiteralString"]=("Value","{0}"),["MakeLiteralText"]=("Value","{0}"),["MakeLiteralDouble"]=("Value","{0}"),["MakeLiteralFloat"]=("Value","{0}"),["MakeLiteralByte"]=("Value","{0}"),
        ["Array_Length"]=("TargetArray","{0}.Count"),
    };
    /// <summary>相手の並びを 1 つずつ呼ぶ間の、相手の名前。</summary>
    private readonly Dictionary<GraphPin,string> Loops=[];
    private string ResultName(GraphPin Pin)=>Names.Identifier(Pin.Name).TrimStart('@')+"_"+Pin.Node.Number;
    /// <summary>入る線の値。</summary>
    private string Value(GraphPin? Pin){
        if(Pin is null){return "default!";}
        if(this.Loops.TryGetValue(Pin,out var Loop)){return Loop;}
        if(Pin.Parts.Count>0){return this.Joined(Pin);}
        if(Pin.Links.Count>0){return this.Convert(this.Output(Pin.Links[0]),this.SourceType(Pin.Links[0]),Pin.Type);}
        if(Pin.Name=="self"){return "this.self";}
        if(Pin.Type.Category=="delegate"){return "default(通知先)";}
        return Names.Literal(Pin.Type,Pin.Default,Pin.DefaultObject);
    }
    /// <summary>項目ごとに分けた線を、1 つの構造体に戻す。</summary>
    private string Joined(GraphPin Pin){
        var Type=Names.Type(Pin.Type);
        if(Type==Names.Unknown){
            this.Lack(T("構造体：","Struct: ","Estructura: ","结构体：","구조체: ")+Pin.Type.ObjectName);
            return "default("+Type+")";
        }
        var Known=Names.Members(Pin.Type).Select(static Item=>Names.Identifier(Item.Name)).ToHashSet(StringComparer.Ordinal);
        return "new "+Type+"{"+string.Join(",",Pin.Parts.Where(Item=>Known.Contains(Names.Identifier(Item.PartName))).Select(Item=>Names.Identifier(Item.PartName)+"="+this.Value(Item)))+"}";
    }
    /// <summary>構造体の項目 1 つ。</summary>
    private string Member(string Text,GraphType Type,GraphPin Pin,string Raw){
        var Name=Names.Identifier(Raw);
        if(Names.Type(Type)==Names.Unknown){return "(default("+Names.Type(Pin.Type)+")!)";}
        if(Names.Members(Type).Exists(Item=>Names.Identifier(Item.Name)==Name)){return Text+"."+Name;}
        this.Lack(T("構造体の項目：","Struct field: ","Campo de la estructura: ","结构体的项目：","구조체의 항목: ")+Type.ObjectName+"."+Raw);
        return "(default("+Names.Type(Pin.Type)+")!)";
    }
    private GraphType SourceType(GraphPin Pin){
        if(Pin.Node.Kind=="K2Node_Knot"&&Pin.Node.Pins.Find(static Item=>!Item.Output) is {Links.Count:>0} In){return this.SourceType(In.Links[0]);}
        return Pin.Type;
    }
    private string Convert(string Text,GraphType From,GraphType To){
        var (Before,After)=(Names.Type(From),Names.Type(To));
        if(Before==After||After==Names.Unknown&&To.Category=="wildcard"){return Text;}
        if(After==Names.Real&&Before is "int" or "long"){return Text;}
        if(Before==Names.Unknown){return "(default("+After+")!)";}
        if(After==Names.Unknown){return "default("+Names.Unknown+")";}
        return "変える.へ_"+Safe(After)+"("+Text+")";
    }
    private static string Safe(string Type)=>Type.Replace("<","_",StringComparison.Ordinal).Replace(">","",StringComparison.Ordinal).Replace(",","_",StringComparison.Ordinal);
    /// <summary>出る線の値。実行の線が無い節は、その場で計算する式にする。</summary>
    private string Output(GraphPin Pin){
        var Node=Pin.Node;
        if(Pin.Parent is {} Whole){return this.Member(this.Output(Whole),Whole.Type,Pin,Pin.PartName);}
        if(Node.Kind=="K2Node_Knot"){
            var In=Node.Pins.Find(static Item=>!Item.Output);
            return this.Value(In);
        }
        if(Node.Kind=="K2Node_FunctionEntry"){return Names.Identifier(Pin.Name);}
        if(BlueprintCode.EventName(Node).Length>0){
            if(Pin.Name=="OutputDelegate"){return "new 通知先(this.self,"+Names.Quote(BlueprintCode.EventName(Node))+")";}
            return this.Refer(Pin,Names.Identifier(Pin.Name));
        }
        if(this.Temporaries.TryGetValue(Node,out var Known)){return this.Part(Node,Pin,Known);}
        if(Node.Kind is "K2Node_TemporaryVariable"){return this.Refer(Pin);}
        if(Node.Kind=="K2Node_Timeline"){return this.TimeLineValue(Node,Pin);}
        if(!this.IsPure(Node)){return this.Refer(Pin);}
        return this.Part(Node,Pin,this.PureValue(Node,Pin));
    }
    private bool IsPure(GraphNode Node)=>Node.Pure||Node.Kind=="K2Node_DynamicCast"&&Node.Text("PureState")=="Pure";
    /// <summary>実行した節の値。今のメソッドから見えなければ、置き場を変えて書き直す。</summary>
    private string Refer(GraphPin Pin,string? Parameter=null){
        var Name=this.ResultName(Pin);
        if(this.Fields.ContainsKey(Name)){return "this."+Name;}
        var Made=this.Producer.GetValueOrDefault(Name)==this.Method;
        if(Parameter is not null&&Made){return Parameter;}
        if(this.Visible(Name)){return Name;}
        var Type=Names.Type(Pin.Type);
        if(this.InFunction||Made){this.Hoist(Name,Type);}else{
            this.Fields[Name]=Type;
            this.Again=true;
        }
        return Name;
    }
    /// <summary>分けた節（ローカル関数）からは、メソッドの先頭で宣言した値だけが見える。</summary>
    private bool Visible(string Name){
        if(this.Hoisted.TryGetValue(this.Method,out var Rows)&&Rows.ContainsKey(Name)){return true;}
        for(var Index=this.LocalStart;Index<this.Blocks.Count;Index++){
            if(this.Blocks[Index].Contains(Name)){return true;}
        }
        return false;
    }
    private void Hoist(string Name,string Type){
        if(!this.Hoisted.TryGetValue(this.Method,out var Rows)){this.Hoisted.Add(this.Method,Rows=new(StringComparer.Ordinal));}
        if(Rows.TryAdd(Name,Type)){this.Again=true;}
    }
    private void Assign(GraphPin Pin,string Text,bool Always=false){
        if(!Used(Pin)&&!Always){return;}
        this.Store(this.ResultName(Pin),Names.Type(Pin.Type),Text);
    }
    private static bool Used(GraphPin Pin)=>Pin.Links.Count>0||Pin.Parts.Exists(Used);
    private void Store(string Name,string Type,string Text){
        this.Producer[Name]=this.Method;
        if(this.Fields.ContainsKey(Name)){
            this.Line("this."+Name+"="+Text+";");
        }else if(this.Visible(Name)){
            this.Line(Name+"="+Text+";");
        }else{
            this.Line(Type+" "+Name+"="+Text+";");
            this.Blocks[^1].Add(Name);
        }
    }
    /// <summary>何度も使う計算は、先に 1 回だけ計算して名前を付ける。</summary>
    private void Prepare(params IEnumerable<GraphPin> Pins){
        this.Temporaries=[];
        var Uses=new Dictionary<GraphNode,int>();
        var Order=new List<GraphNode>();
        void Visit(GraphPin Pin){
            foreach(var Part in Pin.Parts){Visit(Part);}
            foreach(var Link in Pin.Links){
                var Node=Link.Node;
                if(Node.Kind=="K2Node_Knot"){
                    foreach(var Inner in Node.Pins.Where(static Item=>!Item.Output)){Visit(Inner);}
                    continue;
                }
                if(!this.IsPure(Node)||Node.Kind is "K2Node_TemporaryVariable" or "K2Node_Self"){continue;}
                if(Uses.TryGetValue(Node,out var Count)){Uses[Node]=Count+1;continue;}
                Uses.Add(Node,1);
                foreach(var Input in Node.DataIn){Visit(Input);}
                Order.Add(Node);
            }
        }
        foreach(var Pin in Pins){Visit(Pin);}
        foreach(var Node in Order){
            if(Uses[Node]<2||Node.Kind is "K2Node_VariableGet" or "K2Node_Literal"||!Node.DataOut.Any()){continue;}
            var Shown=Node.DataOut.FirstOrDefault(Used)??Node.DataOut.First();
            var Text=this.PureValue(Node,Shown);
            var Name="値"+Node.Number+"_"+this.TemporaryNumber++;
            this.Line("var "+Name+"="+Text+";");
            this.Temporaries.Add(Node,Name);
        }
    }
    private string PureValue(GraphNode Node,GraphPin Pin){
        switch(Node.Kind){
            case "K2Node_VariableGet":return this.VariableValue(Node);
            case "K2Node_Self":return "this.self";
            case "K2Node_AnimNodeReference":return "this.世.図の節(this.self,"+Names.Quote(Node.Text("Tag"))+")";
            case "K2Node_AnimGetter":return this.Getter(Node,Pin);
            case "K2Node_Literal":return Names.Literal(new("object"),Node.Values.Get("ObjectRef")??"");
            case "K2Node_CallFunction":
            case "K2Node_CallArrayFunction":
            case "K2Node_PromotableOperator":
            case "K2Node_CommutativeAssociativeBinaryOperator":
            case "K2Node_CallFunctionOnMember":
            case "K2Node_CallMaterialParameterCollectionFunction":
            case "K2Node_GetInputAxisValue":
            case "K2Node_Message":return this.CallText(Node,out _);
            case "K2Node_EnumEquality":return "("+this.Value(Node.In("A"))+"=="+this.Value(Node.In("B"))+")";
            // 選択肢は、名前の文字のまま持っている。
            case "K2Node_GetEnumeratorNameAsString" or "K2Node_GetEnumeratorName" when Node.Pins.Find(static Item=>!Item.Output) is {} Chosen:return this.Value(Chosen);
            case "K2Node_EnumInequality":return "("+this.Value(Node.In("A"))+"!="+this.Value(Node.In("B"))+")";
            case "K2Node_MakeStruct":return this.MakeStruct(Node,Pin);
            case "K2Node_BreakStruct":return this.Value(Node.DataIn.First());
            case "K2Node_MakeArray":return "new "+Names.Type(Pin.Type)+"{"+string.Join(",",Node.DataIn.Select(this.Value))+"}";
            case "K2Node_MakeMap":{
                var Items=Node.DataIn.ToArray();
                return "new "+Names.Type(Pin.Type)+"{"+string.Join(",",Enumerable.Range(0,Items.Length/2).Select(Index=>"["+this.Value(Items[Index*2])+"]="+this.Value(Items[Index*2+1])))+"}";
            }
            case "K2Node_GetArrayItem":return "変える.取る("+this.Value(Node.Pins[0])+","+this.Value(Node.Pins[1])+")";
            case "K2Node_Select":return this.Select(Node);
            case "K2Node_FormatText":
                return "変える.書式("+this.Value(Node.In("Format"))+string.Concat(Node.DataIn.Where(static Item=>Item.Name!="Format").Select(Item=>",("+Names.Quote(Item.Name)+","+this.Value(Item)+")"))+")";
            case "K2Node_CreateDelegate":{
                var Target="this.self";
                if(Node.Pin("self") is {Links.Count:>0} Self){Target=this.Value(Self);}
                return "new 通知先("+Target+","+Names.Quote(Node.Text("SelectedFunctionName"))+")";
            }
            case "K2Node_DynamicCast":return "this.世.型を変える("+this.Value(Node.In("Object"))+","+Names.Quote(UnrealText.Reference(Node.Values.Get("TargetType"))??"")+")";
            case "K2Node_GetSubsystem":
            case "K2Node_GetSubsystemFromPC":
            case "K2Node_GetEngineSubsystem":return "物.素材("+Names.Quote(UnrealText.Reference(Node.Values.Get("CustomClass"))??"")+")";
            case "K2Node_ConvertAsset":return this.Value(Node.DataIn.First());
            case "K2Node_IncrementInt":return "0";
            case "K2Node_MacroInstance":
                if(Graph.MacroOf(Node).EndsWith(":Switch Has Authority",StringComparison.Ordinal)){return "true";}
                break;
        }
        this.Lack(T("節：","Node: ","Nodo: ","节点：","노드: ")+Node.Kind);
        return "(default("+Names.Type(Pin.Type)+")!)";
    }
    /// <summary>値がいくつもある節の、1 つを選ぶ。</summary>
    private string Part(GraphNode Node,GraphPin Pin,string Text){
        switch(Node.Kind){
            case "K2Node_BreakStruct":return this.Member(Text,Node.DataIn.First().Type,Pin,Pin.Name);
            case "K2Node_DynamicCast":
                if(Pin.Name=="bSuccess"){return "("+Text+").ある";}
                return Text;
            case "K2Node_CallFunction":
            case "K2Node_CallArrayFunction":
            case "K2Node_CallFunctionOnMember":
            case "K2Node_PromotableOperator":
            case "K2Node_Message":return this.CallPart(Node,Pin,Text);
            default:return Text;
        }
    }
    private string CallPart(GraphNode Node,GraphPin Pin,string Text){
        var Parts=this.PartsOf(Node);
        if(this.NativeName(Node).Name=="BreakVector"){return Text+"."+Pin.Name;}
        if(Parts.Count==0){
            // 用意していない関数は、値ごとに、その型の空の値を返す。
            if(Text.StartsWith("this.世.未対応<",StringComparison.Ordinal)){return "this.世.未対応<"+Names.Type(Pin.Type)+">("+Names.Quote(this.FunctionName(Node))+")";}
            return Text;
        }
        var Name=Names.Identifier(Pin.Name);
        if(Parts.Contains(Name)){return Text+"."+Name;}
        this.Lack(T("関数の値：","Function value: ","Valor de la función: ","函数的值：","함수의 값: ")+this.FunctionName(Node)+"."+Pin.Name);
        return "(default("+Names.Type(Pin.Type)+")!)";
    }
    private IReadOnlyList<string> PartsOf(GraphNode Node){
        if(this.Resolve(Node) is {} Own){
            if(Own.Signature.Outputs.Count<2){return [];}
            return [.. Own.Signature.Outputs.Select(static Item=>Names.Identifier(Item.Name))];
        }
        var (Class,Name)=this.NativeName(Node);
        return Library.Find(Class,Name)?.Parts??[];
    }
    private (string Class,string Name) NativeName(GraphNode Node){
        var (Parent,Name)=Node.Member("FunctionReference");
        return (Parent[(Parent.LastIndexOf('.')+1)..],Names.Identifier(Name));
    }
    private string FunctionName(GraphNode Node){
        var (Class,Name)=this.NativeName(Node);
        if(Class.Length==0){return Name;}
        return Class+"."+Name;
    }
    /// <summary>Blueprint が持つ関数なら、その持ち主と形。</summary>
    private (BlueprintCode Owner,Signature Signature)? Resolve(GraphNode Node){
        var (Parent,Name)=Node.Member("FunctionReference");
        var Owner=this.Code;
        if(Parent.StartsWith("/Script/",StringComparison.Ordinal)){return null;}
        if(Parent.Length>0&&!All.TryGetValue(Source.Package(Parent),out Owner!)){return null;}
        return Owner.FindFunction(Name);
    }
    /// <summary>関数を呼ぶ式。UE と同じ名前の関数が無ければ、記録して、空の値を返す式にする。</summary>
    private string CallText(GraphNode Node,out LibraryMethod? Method,string Continue=""){
        Method=null;
        var Target=Node.Pin("self");
        if(Target is {Links.Count:>0,Type.Container:"None"}&&this.SourceType(Target.Links[0]).Container=="Array"&&!this.Loops.ContainsKey(Target)){
            // 相手の並びをつなぐと、UE は 1 つずつ全部に呼ぶ。
            var Every=this.Output(Target.Links[0]);
            this.Loops.Add(Target,"一"+Node.Number);
            var Inside=this.CallText(Node,out Method,Continue);
            this.Loops.Remove(Target);
            return "foreach(var 一"+Node.Number+" in 変える.写す("+Every+"))"+Inside;
        }
        if(this.Resolve(Node) is {} Own){
            var Arguments=string.Join(",",this.SignatureFor(Own).Inputs.Select(Input=>{
                var Pin=Node.DataIn.FirstOrDefault(Item=>Names.Identifier(Item.Name)==Names.Identifier(Input.Name));
                if(Pin is null){return "default!";}
                return this.Value(Pin);
            }));
            var Call=Own.Signature.Method+"("+Arguments+")";
            if(Node.Kind=="K2Node_CallParentFunction"){return "base."+Call;}
            if(Target is null||Target.Links.Count==0){
                if(this.Code.Chain().Contains(Own.Owner)||Own.Owner.Interface){return "this."+Call;}
                // 関数だけの集まり。
                return "new "+Own.Owner.Name+"の動き(this.世,this.self)."+Call;
            }
            var Holder=Own.Owner.Name+"の動き.の(this.世,"+this.Value(Target)+")";
            if(Own.Owner.Interface){Holder="(this.世.動き("+this.Value(Target)+") as "+Own.Owner.Name+")";}
            if(Own.Signature.Outputs.Count==0){return Holder+"?."+Call;}
            return "("+Holder+"?."+Call+"??default!)";
        }
        var (Class,Name)=this.NativeName(Node);
        if(Operators.TryGetValue(Name,out var Operator)){
            var Items=Node.DataIn.Where(static Item=>Item.Name!="self"&&Item.Name!="ErrorTolerance").Select(Item=>{
                // UE では、真偽を数として計算できる。
                if(Operator is "+" or "-" or "*"&&Names.Type(Item.Type)=="bool"){return "変える.へ_"+Names.Real+"("+this.Value(Item)+")";}
                return this.Value(Item);
            });
            var Whole="("+string.Join(Operator,Items)+")";
            // 位置を受け取る所につなぐと、数どうしの計算でも、出る線の型は位置になる。
            if(Operator is "+" or "-" or "*" or "/"&&Node.DataOut.FirstOrDefault() is {} Result&&Names.Type(Result.Type)=="Vector"&&Node.DataIn.All(Item=>Item.Name is "self" or "ErrorTolerance"||Names.Type(Item.Type)!="Vector")){return "変える.へ_Vector"+Whole;}
            return Whole;
        }
        if(Simple.TryGetValue(Name,out var Short)&&Node.In(Short.Pin) is {} Single){return string.Format(System.Globalization.CultureInfo.InvariantCulture,Short.Format,this.Value(Single));}
        if(Name=="MakeVector"){return "new Vector("+this.Value(Node.In("X"))+","+this.Value(Node.In("Y"))+","+this.Value(Node.In("Z"))+")";}
        if(Name=="BreakVector"){return this.Value(Node.In("InVec"));}
        Method=Library.Find(Class,Name);
        if(Method is null){
            this.Lack(T("関数：","Function: ","Función: ","函数：","함수: ")+this.FunctionName(Node));
            this.Shapes.TryAdd(this.FunctionName(Node),"("+string.Join(",",Node.DataIn.Select(Item=>Names.Type(Item.Type)+" "+Item.Name+(Item.Default.Length>0?"="+Item.Default:"")))+") -> ("+string.Join(",",Node.DataOut.Select(Item=>Names.Type(Item.Type)+" "+Item.Name))+")"+(Node.Pure?"":T(" 実行"," exec"," ejecución"," 执行"," 실행")));
            var Pin=Node.DataOut.FirstOrDefault(Used)??Node.DataOut.FirstOrDefault();
            if(Pin is null){return "this.世.未対応("+Names.Quote(this.FunctionName(Node))+")";}
            return "this.世.未対応<"+Names.Type(Pin.Type)+">("+Names.Quote(this.FunctionName(Node))+")";
        }
        var Written=new List<string>();
        var Named=false;
        foreach(var Parameter in Method.Parameters){
            string Text;
            if(Parameter.Name=="世"){Text="this.世";}else if(Parameter.Name=="続き"){Text=Names.Quote(Continue);}else if(Parameter.Name=="self"){
                Text=this.Value(Target);
                if(Target is null){Text="this.self";}
                if(Node.Kind=="K2Node_CallFunctionOnMember"){Text="this.世.項目("+Text+","+Names.Quote(Node.Member("MemberVariableToCallOn").Name)+")";}
            }else{
                var Pin=Node.DataIn.FirstOrDefault(Item=>Names.Identifier(Item.Name).Equals(Parameter.Name,StringComparison.OrdinalIgnoreCase));
                if(Pin is null){
                    if(Parameter.Optional){Named=true;continue;}
                    Text="default!";
                }else{
                    Text=this.Value(Pin);
                    var Wanted=Names.Type(Names.Back(Parameter.Type));
                    if(Wanted!=Parameter.Type){Wanted=Parameter.Type;}
                    var Given=Names.Type(Pin.Type);
                    if(Given!=Wanted&&!Open().IsMatch(Wanted)&&!(Wanted==Names.Real&&Given is "int")&&Wanted!="object?"&&!Wanted.StartsWith("(",StringComparison.Ordinal)){Text="変える.へ_"+Safe(Wanted)+"("+Text+")";}
                }
            }
            if(Named){Text=Parameter.Name+":"+Text;}
            Written.Add(Text);
        }
        return "UE."+Method.Class+"."+Method.Name+"("+string.Join(",",Written)+")";
    }
    private Signature SignatureFor((BlueprintCode Owner,Signature Signature) Own){
        if(Library.Events.TryGetValue(Own.Signature.Method,out var Event)){return new(Own.Signature.Name,[.. Event.Parameters.Select(static Entry=>(Entry.Name,Names.Back(Entry.Type)))],Own.Signature.Outputs);}
        foreach(var Ancestor in Own.Owner.Chain().Reverse()){
            if(Ancestor.Signatures.TryGetValue(Own.Signature.Name,out var First)){return First;}
        }
        return Own.Signature;
    }
    private string VariableValue(GraphNode Node){
        var Reference=UnrealText.Struct(Node.Values.Get("VariableReference"));
        var Raw=UnrealText.Unquote(Reference.GetValueOrDefault("MemberName",""));
        var Name=Names.Identifier(Raw);
        if(Reference.ContainsKey("MemberScope")&&this.Locals.Contains(Name)){return "自_"+Name.TrimStart('@');}
        // 関数の引数は、読む節からも使える。
        if(Reference.ContainsKey("MemberScope")&&this.InFunction&&this.Function?.Inputs.Exists(Item=>Names.Identifier(Item.Name)==Name)==true){return Name;}
        var Target=Node.In("self");
        var Parent=UnrealText.Reference(Reference.GetValueOrDefault("MemberParent"))??"";
        if(Target is null||Target.Links.Count==0){
            if(this.Code.Declared(Raw) is {} Own){return "this."+Own;}
            if(this.Code.Chain().Any(Item=>Item.TimeLines.Exists(Line=>Line.Name.Equals(Raw,StringComparison.OrdinalIgnoreCase)))){return "this.部品("+Names.Quote("時間軸:"+Raw)+")";}
            return this.NativeVariable(Parent,Name,"this.self",Node.DataOut.FirstOrDefault()?.Type);
        }
        if(this.OwnerOf(Parent) is {} Owner){
            if(Owner.Declared(Raw) is {} Known){return "("+Owner.Name+"の動き.の(this.世,"+this.Value(Target)+")?."+Known+"??default!)";}
        }
        return this.NativeVariable(Parent,Name,this.Value(Target),Node.DataOut.FirstOrDefault()?.Type);
    }
    /// <summary>変数の持ち主のクラス。書いていなければ、同じクラスのほかの物を指している。</summary>
    private BlueprintCode? OwnerOf(string Parent){
        if(Parent.Length==0){return this.Code;}
        // 書き出しによっては、場所が無く名前だけのことがある。
        if(!Parent.Contains('/',StringComparison.Ordinal)){
            if(Parent.EndsWith("_C",StringComparison.Ordinal)){Parent=Parent[..^2];}
            if(this.Code.Name.Equals(Parent,StringComparison.OrdinalIgnoreCase)){return this.Code;}
            return null;
        }
        return All.GetValueOrDefault(Source.Package(Parent));
    }
    private string NativeVariable(string Parent,string Name,string Target,GraphType? Type){
        var Class=Parent[(Parent.LastIndexOf('.')+1)..];
        if(Library.Find(Class,"Get_"+Name.TrimStart('@')) is {} Method){return "UE."+Method.Class+"."+Method.Name+"(this.世,"+Target+")";}
        this.Lack(T("項目：","Field: ","Campo: ","项目：","항목: ")+Class+"."+Name);
        return "this.世.未対応<"+Names.Type(Type??new("wildcard"))+">("+Names.Quote(Class+"."+Name)+")";
    }
    private string MakeStruct(GraphNode Node,GraphPin Pin){
        var Type=Names.Type(Pin.Type);
        if(Type==Names.Unknown){
            this.Lack(T("構造体：","Struct: ","Estructura: ","结构体：","구조체: ")+Pin.Type.ObjectName);
            return "default("+Type+")";
        }
        var Known=Names.Members(Pin.Type).Select(static Item=>Names.Identifier(Item.Name)).ToHashSet(StringComparer.Ordinal);
        return "new "+Type+"{"+string.Join(",",Node.DataIn.Where(Item=>Known.Contains(Names.Identifier(Item.Name))).Select(Item=>Names.Identifier(Item.Name)+"="+this.Value(Item)))+"}";
    }
    private string Select(GraphNode Node){
        var Index=Node.In("Index");
        var Options=Node.DataIn.Where(Item=>Item!=Index&&!Item.Name.Contains("_X",StringComparison.Ordinal)&&!Item.Name.Contains("_Y",StringComparison.Ordinal)&&!Item.Name.Contains("_Z",StringComparison.Ordinal)).ToArray();
        if(Index is null||Options.Length==0){return "default!";}
        var Kind=Names.Type(Index.Type);
        if(Kind=="bool"&&Options.Length==2){return "変える.選ぶ("+this.Value(Index)+","+this.Value(Options[1])+","+this.Value(Options[0])+")";}
        var Rows=Options.Select((Option,Number)=>{
            var Key=Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if(Kind=="string"){Key=Names.Quote(Names.Enum(Option.Name));}
            return Key+"=>"+this.Value(Option);
        });
        return "("+this.Value(Index)+" switch{ "+string.Join(",",Rows)+",_=>default("+Names.Type(Node.DataOut.First().Type)+")! })";
    }
    private string TimeLineValue(GraphNode Node,GraphPin Pin){
        var Raw=Node.Text("TimelineName");
        var Name=Names.Identifier(Raw);
        if(Pin.Name=="Direction"){return "this."+Name+".向き";}
        var Line=this.Code.TimeLines.Find(Item=>Item.Name==Raw);
        if(Line is null||!Line.Tracks.Exists(Item=>Item.Name==Pin.Name)){
            this.Lack(T("時間軸の曲線：","Timeline curve: ","Curva de la línea de tiempo: ","时间轴曲线：","타임라인 커브: ")+this.Code.Name+"."+Raw);
            return "(default("+Names.Type(Pin.Type)+")!)";
        }
        return "曲線_"+Name+"_"+Names.Identifier(Pin.Name)+".値_"+Names.Type(Pin.Type)+"(this."+Name+".位置)";
    }
}
