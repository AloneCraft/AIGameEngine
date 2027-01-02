using System.Globalization;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Code;
/// <summary>実行の線を、C# の文に直す。</summary>
internal sealed partial class Emitter{
    /// <summary>出る実行の線の先を書く。線が無ければ何も書かない。</summary>
    private void Chain(GraphPin? Out){
        if(Out is null){return;}
        foreach(var Next in Out.Links.ToArray()){this.Enter(Next);}
    }
    private void Enter(GraphPin Entry){
        while(true){
            if(Entry.Links.Count>1){
                this.Jump(Entry);
                return;
            }
            if(Entry.Node.Kind!="K2Node_Knot"){break;}
            var Next=Entry.Node.Pins.Find(static Item=>Item.Output);
            if(Next is null||Next.Links.Count==0){return;}
            Entry=Next.Links[0];
        }
        this.Emit(Entry);
    }
    /// <summary>何か所からも来る節は、別のメソッドにして呼ぶ。</summary>
    private void Jump(GraphPin Entry){
        var Name="節_"+Entry.Node.Number;
        if(Entry.Node.ExecIn.Count()>1){Name+="_"+Names.Identifier(Entry.Name).TrimStart('@');}
        if(this.KnownHeads.Add(Name)){this.Heads.Add((Name,Entry));}
        if(!this.InFunction){
            this.Line("this."+Name+"();");
        }else if(this.InLocal){
            this.Line("if("+Name+"()){ return true; }");
        }else{
            this.Return("if("+Name+"()){ return 戻り; }","if("+Name+"()){ return; }");
        }
    }
    /// <summary>移した構造体に無い項目へ渡す線か。例は、状態木への合図に添える値で、見本の状態木はどれも読まない。</summary>
    private bool Unread(GraphPin Next){
        if(Next.Node.Kind!="K2Node_MakeStruct"||Next.Node.DataOut.FirstOrDefault() is not{}Made||Names.Type(Made.Type)==Names.Unknown){return false;}
        return !Names.Members(Made.Type).Any(Item=>Names.Identifier(Item.Name)==Names.Identifier(Next.Name));
    }
    private void Else(){
        this.Close("} else {");
        this.Depth++;
        this.Blocks.Add(new(StringComparer.Ordinal));
    }
    private static bool Linked(GraphPin? Pin)=>Pin is {Links.Count:>0};
    /// <summary>場面と一緒に残す値。無ければ、部品に置き場を作って書き直す。</summary>
    private string Kept(string Name,string Type){
        if(this.Fields.TryAdd(Name,Type)){this.Again=true;}
        return "this."+Name;
    }
    private void Branch(string Condition,GraphPin? True,GraphPin? False){
        if(!Linked(True)&&!Linked(False)){return;}
        if(!Linked(True)){
            this.Open("if(!("+Condition+"))");
            this.Chain(False);
            this.Close();
            return;
        }
        this.Open("if("+Condition+")");
        this.Chain(True);
        if(Linked(False)){
            this.Else();
            this.Chain(False);
        }
        this.Close();
    }
    private void Emit(GraphPin Entry){
        var Node=Entry.Node;
        switch(Node.Kind){
            case "K2Node_Knot":this.Chain(Node.Pins.Find(static Item=>Item.Output));return;
            case "K2Node_CallFunction":
            case "K2Node_CallArrayFunction":
            case "K2Node_CallFunctionOnMember":
            case "K2Node_PromotableOperator":
            case "K2Node_CommutativeAssociativeBinaryOperator":
            case "K2Node_CallMaterialParameterCollectionFunction":
            case "K2Node_CallParentFunction":
            case "K2Node_Message":this.Call(Node);return;
            case "K2Node_IfThenElse":
                this.Prepare(Node.DataIn);
                this.Branch(this.Value(Node.In("Condition")),Node.Out("then"),Node.Out("else"));
                return;
            case "K2Node_ExecutionSequence":
                foreach(var Next in Node.ExecOut){this.Chain(Next);}
                return;
            case "K2Node_VariableSet":this.SetVariable(Node);break;
            case "K2Node_VariableGet":{
                // 「有効な値」の形の節。値が使えるかどうかで、先が分かれる。
                this.Prepare(Node.DataIn);
                var Shown=Node.DataOut.First();
                this.Line("var 得"+Node.Number+"="+this.VariableValue(Node)+";");
                this.Assign(Shown,"得"+Node.Number);
                var Test="this.世.有効(得"+Node.Number+")";
                if(Names.Type(Shown.Type)=="bool"){Test="得"+Node.Number;}
                this.Branch(Test,Node.Out("then"),Node.Out("else"));
                return;
            }
            case "K2Node_VariableSetRef":
                this.Prepare(Node.DataIn);
                this.SetReference(Node.In("Target"),this.Value(Node.In("Value")));
                break;
            case "K2Node_AssignmentStatement":
                this.Prepare(Node.DataIn);
                this.SetReference(Node.In("Variable"),this.Value(Node.In("Value")));
                break;
            case "K2Node_DynamicCast":
            case "K2Node_ClassDynamicCast":this.Cast(Node);return;
            case "K2Node_MacroInstance":this.Macro(Node,Entry);return;
            case "K2Node_SwitchEnum":
            case "K2Node_SwitchInteger":
            case "K2Node_SwitchString":
            case "K2Node_SwitchName":this.Switch(Node);return;
            case "K2Node_SetFieldsInStruct":this.SetFields(Node);break;
            case "K2Node_AddDelegate":
            case "K2Node_AssignDelegate":this.Bind(Node,"つなぐ");break;
            case "K2Node_RemoveDelegate":this.Bind(Node,"外す");break;
            case "K2Node_ClearDelegate":this.Bind(Node,"全部外す");break;
            case "K2Node_CallDelegate":this.Notify(Node);break;
            case "K2Node_SpawnActorFromClass":this.Spawn(Node);break;
            case "K2Node_CreateWidget":
            case "K2Node_GenericCreateObject":this.Create(Node);break;
            case "K2Node_AddComponent":this.AddPart(Node);break;
            // 値を作るだけの節。使う節が、中身を読む。
            case "K2Node_InstancedStruct" when Node.Pins.TrueForAll(Item=>!Item.Output||Item.Type.IsExec||Item.Links.TrueForAll(this.Unread)):break;
            case "K2Node_WriteDataChannel":{
                this.Prepare(Node.DataIn);
                var Row=Node.DataIn.Where(static Item=>Item.Name is not("self" or "WorldContextObject" or "Channel" or "SearchParams" or "bVisibleToBlueprint" or "bVisibleToNiagaraCPU" or "bVisibleToNiagaraGPU"))
                    .Select(Item=>"["+Names.Quote(Item.Name)+"]="+this.Value(Item));
                this.Line("this.世.行を書く("+Names.Quote(Source.Package(UnrealText.Reference(Node.Values.Get("DataChannel"))??""))+",new(){ "+string.Join(",",Row)+" });");
                break;
            }
            case "K2Node_EvaluateChooser2":
            case "K2Node_EvaluateProxy2":this.Pick(Node);break;
            case "K2Node_AIMoveTo":
            case "K2Node_LatentGameplayTaskCall":this.Walk(Node);return;
            case "K2Node_Timeline":this.Play(Node,Entry);return;
            // 外の機器から姿勢を受け取る口（LiveLink）は無い。UE で機器をつないでいないときと同じ道へ進む。
            case "K2Node_EvaluateLiveLinkFrameWithSpecificRole":
                if(Node.Out("InvalidFrame") is {} Missing){this.Chain(Missing);}
                return;
            case "K2Node_FunctionResult":this.Result(Node);return;
            case "K2Node_GetDataTableRow":{
                this.Prepare(Node.DataIn);
                var Pin=Node.Out("ReturnValue")!;
                this.Line("var 行"+Node.Number+"=this.世.表の行<"+Names.Type(Pin.Type)+">("+this.Value(Node.In("DataTable"))+","+this.Value(Node.In("RowName"))+");");
                this.Assign(Pin,"行"+Node.Number+".値");
                this.Branch("行"+Node.Number+".ある",Node.Out("then"),Node.Out("RowNotFound"));
                return;
            }
            case "K2Node_MultiGate":this.Multi(Node,Entry);return;
            default:
                this.Lack(T("節：","Node: ","Nodo: ","节点：","노드: ")+Node.Kind);
                this.Line("this.世.未対応("+Names.Quote(Node.Kind)+");");
                break;
        }
        this.Chain(Node.Out("then")??Node.ExecOut.FirstOrDefault());
    }
    private void Call(GraphNode Node){
        this.Prepare(Node.DataIn);
        var Later="続き_"+Node.Number;
        var Text=this.CallText(Node,out var Method,this.Code.Name+"."+Later);
        var Waits=Method is {Latent:true};
        var Parts=this.PartsOf(Node);
        var Used=Node.DataOut.Where(Emitter.Used).ToArray();
        if(Parts.Count>0){
            this.Line("var 組"+Node.Number+"="+Text+";");
            foreach(var Pin in Used){this.Assign(Pin,this.CallPart(Node,Pin,"組"+Node.Number));}
        }else{
            var Empty=Method is not null&&Method.Returns=="void"||this.Resolve(Node) is {Signature.Outputs.Count:0};
            if(!Empty&&Used.Length>0){this.Assign(Used[0],Text);}else if(!Empty&&!Text.StartsWith("this.世.",StringComparison.Ordinal)&&!Text.StartsWith("UE.",StringComparison.Ordinal)){this.Line("_="+Text+";");}else{
                this.Line(Text+";");
                foreach(var Pin in Used){
                    this.Lack(T("関数の値：","Function value: ","Valor de la función: ","函数的值：","함수의 값: ")+this.FunctionName(Node)+"."+Pin.Name);
                    this.Assign(Pin,"default!");
                }
            }
        }
        var Next=Node.Out("then");
        if(!Waits){
            this.Chain(Next??Node.ExecOut.FirstOrDefault());
            return;
        }
        if(Linked(Next)){this.Later(Next!,Later);}
    }
    /// <summary>UE は並びを写して渡す。C# の List は写さないので、変数に入れるときに写す。</summary>
    private static string Copy(string Type,string Text){
        if(Type.StartsWith("List<",StringComparison.Ordinal)||Type.StartsWith("Dictionary<",StringComparison.Ordinal)){return "変える.写す("+Text+")";}
        return Text;
    }
    private void SetVariable(GraphNode Node){
        this.Prepare(Node.DataIn);
        var Pin=Node.DataIn.FirstOrDefault(static Item=>Item.Name!="self");
        if(Pin is null){return;}
        var Text=Copy(Names.Type(Pin.Type),this.Value(Pin));
        this.SetVariable(Node,Text);
        if(Node.Out("Output_Get") is {Links.Count:>0} Out){this.Assign(Out,this.VariableValue(Node));}
    }
    /// <summary>変数の節（読む節でも書く節でもよい）が指す変数に、値を入れる。</summary>
    private void SetVariable(GraphNode Node,string Text){
        var Reference=UnrealText.Struct(Node.Values.Get("VariableReference"));
        var Raw=UnrealText.Unquote(Reference.GetValueOrDefault("MemberName",""));
        var Name=Names.Identifier(Raw);
        if(Reference.ContainsKey("MemberScope")&&this.Locals.Contains(Name)){
            this.Line("自_"+Name.TrimStart('@')+"="+Text+";");
            return;
        }
        var Target=Node.In("self");
        var Parent=UnrealText.Reference(Reference.GetValueOrDefault("MemberParent"))??"";
        if(!Linked(Target)){
            if(this.Code.FindVariable(Raw) is {} Own){
                this.Line("this."+Own.Variable.Name+"="+Text+";");
                return;
            }
            this.SetNative(Parent,Name,"this.self",Text);
            return;
        }
        if(this.OwnerOf(Parent) is {} Owner&&Owner.FindVariable(Raw) is {} Known){
            this.Line("if("+Owner.Name+"の動き.の(this.世,"+this.Value(Target)+") is { } 相手"+Node.Number+"){ 相手"+Node.Number+"."+Known.Variable.Name+"="+Text+"; }");
            return;
        }
        this.SetNative(Parent,Name,this.Value(Target),Text);
    }
    private void SetNative(string Parent,string Name,string Target,string Text){
        var Class=Parent[(Parent.LastIndexOf('.')+1)..];
        if(Library.Find(Class,"Set_"+Name.TrimStart('@')) is {} Method){
            this.Line("UE."+Method.Class+"."+Method.Name+"(this.世,"+Target+","+Text+");");
            return;
        }
        this.Lack(T("書く項目：","Field to write: ","Campo a escribir: ","要写入的项目：","쓸 항목: ")+Class+"."+Name);
        this.Line("this.世.未対応("+Names.Quote(Class+"."+Name)+");");
    }
    /// <summary>参照の線の先にある変数へ書く。</summary>
    private void SetReference(GraphPin? Pin,string Text){
        var From=Pin?.Links.FirstOrDefault();
        while(From is {Node.Kind:"K2Node_Knot"}){From=From.Node.Pins.Find(static Item=>!Item.Output)?.Links.FirstOrDefault();}
        if(From is null){return;}
        switch(From.Node.Kind){
            case "K2Node_VariableGet":this.SetVariable(From.Node,Copy(Names.Type(From.Type),Text));return;
            case "K2Node_TemporaryVariable":this.Assign(From,Text,true);return;
            case "K2Node_GetArrayItem":
                this.Line("変える.入れる("+this.Value(From.Node.Pins[0])+","+this.Value(From.Node.Pins[1])+","+Text+");");
                return;
            case "K2Node_FunctionEntry":
                this.Line(Names.Identifier(From.Name)+"="+Text+";");
                return;
        }
        if(!this.IsPure(From.Node)){
            this.Assign(From,Text,true);
            return;
        }
        this.Lack(T("参照へ書く：","Write to reference: ","Escritura por referencia: ","写入引用：","참조에 쓰기: ")+From.Node.Kind);
    }
    private void Cast(GraphNode Node){
        this.Prepare(Node.DataIn);
        var Text="this.世.型を変える("+this.Value(Node.In("Object")??Node.In("Class"))+","+Names.Quote(UnrealText.Reference(Node.Values.Get("TargetType"))??"")+")";
        var Name="型"+Node.Number;
        this.Line("var "+Name+"="+Text+";");
        foreach(var Pin in Node.DataOut){
            if(Pin.Name=="bSuccess"){this.Assign(Pin,Name+".ある");}else{this.Assign(Pin,Name);}
        }
        this.Branch(Name+".ある",Node.Out("then"),Node.Out("CastFailed"));
    }
    private void Loop(GraphNode Node,string Header,Action Before){
        this.Open(Header);
        Before();
        this.Chain(Node.Out("LoopBody")??Node.Out("Loop Body"));
        this.Close();
        this.Chain(Node.Out("Completed"));
    }
    private void Macro(GraphNode Node,GraphPin Entry){
        var Path=Graph.MacroOf(Node);
        var Number=Node.Number.ToString(CultureInfo.InvariantCulture);
        var Counter="番"+Number;
        var Stop="";
        var Name=Path[(Path.LastIndexOf(':')+1)..];
        if(Name.EndsWith("WithBreak",StringComparison.Ordinal)){
            var Flag=this.Kept("止め_"+Number,"bool");
            if(Entry.Name=="Break"){
                this.Line(Flag+"=true;");
                return;
            }
            this.Line(Flag+"=false;");
            Stop="&&!"+Flag;
        }
        switch(Name){
            case "ForEachLoop":
            case "ForEachLoopWithBreak":
            case "ReverseForEachLoop":{
                this.Prepare(Node.DataIn);
                this.Line("var 列"+Number+"="+this.Value(Node.In("Array"))+";");
                var Header="for(var "+Counter+"=0;"+Counter+"<列"+Number+".Count"+Stop+";"+Counter+"++)";
                if(Name[0]=='R'){Header="for(var "+Counter+"=列"+Number+".Count-1;"+Counter+">=0;"+Counter+"--)";}
                this.Loop(Node,Header,()=>{
                    this.Assign(Node.Out("Array Element")!,"列"+Number+"["+Counter+"]");
                    this.Assign(Node.Out("Array Index")!,Counter);
                });
                return;
            }
            case "ForLoop":
            case "ForLoopWithBreak":
                this.Prepare(Node.DataIn);
                this.Line("var 終"+Number+"="+this.Value(Node.In("LastIndex")??Node.In("Last Index"))+";");
                this.Loop(Node,"for(var "+Counter+"="+this.Value(Node.In("FirstIndex")??Node.In("First Index"))+";"+Counter+"<=終"+Number+Stop+";"+Counter+"++)",()=>this.Assign(Node.Out("Index")!,Counter));
                return;
            case "WhileLoop":
                this.Loop(Node,"while(true)",()=>{
                    this.Prepare(Node.DataIn);
                    this.Line("if(!("+this.Value(Node.In("Condition"))+")){ break; }");
                });
                return;
            case "IsValid":
                this.Prepare(Node.DataIn);
                this.Branch("this.世.有効("+this.Value(Node.DataIn.FirstOrDefault())+")",Node.Out("Is Valid"),Node.Out("Is Not Valid"));
                return;
            case "DoOnce":{
                // 始めから閉じている物は、開いたことを覚える。
                var Closed=UnrealText.Bool(Node.In("Start Closed")?.Default,false);
                var Flag=this.Kept(Closed?"開けた_"+Number:"済んだ_"+Number,"bool");
                var (Ready,Reset,Used)=("!"+Flag,"false","true");
                if(Closed){(Ready,Reset,Used)=(Flag,"true","false");}
                if(Entry.Name=="Reset"){
                    this.Line(Flag+"="+Reset+";");
                    return;
                }
                this.Open("if("+Ready+")");
                this.Line(Flag+"="+Used+";");
                this.Chain(Node.Out("Completed"));
                this.Close();
                return;
            }
            case "Do N":{
                var Count=this.Kept("回数_"+Number,"int");
                if(Entry.Name=="Reset"){
                    this.Line(Count+"=0;");
                    return;
                }
                this.Prepare(Node.DataIn);
                this.Open("if("+Count+"<"+this.Value(Node.In("N"))+")");
                this.Line(Count+"="+Count+"+1;");
                if(Node.Out("Counter") is {} Pin){this.Assign(Pin,Count);}
                this.Chain(Node.Out("Exit"));
                this.Close();
                return;
            }
            case "FlipFlop":{
                var Flag=this.Kept("表_"+Number,"bool");
                this.Line(Flag+"=!"+Flag+";");
                if(Node.Out("IsA") is {} Pin){this.Assign(Pin,Flag);}
                this.Branch(Flag,Node.Out("A"),Node.Out("B"));
                return;
            }
            case "Gate":{
                var Closed=UnrealText.Bool(Node.In("bStartClosed")?.Default,false);
                var Flag=this.Kept(Closed?"開_"+Number:"閉_"+Number,"bool");
                switch(Entry.Name){
                    case "Open":this.Line(Flag+"="+Closed.ToString().ToLowerInvariant()+";");return;
                    case "Close":this.Line(Flag+"="+(!Closed).ToString().ToLowerInvariant()+";");return;
                    case "Toggle":this.Line(Flag+"=!"+Flag+";");return;
                }
                if(!Closed){Flag="!"+Flag;}
                this.Branch(Flag,Node.Out("Exit"),null);
                return;
            }
            case "Switch Has Authority":this.Chain(Node.Out("Authority"));return;
            case "IncrementInt":
            case "DecrementInt":
            case "IncrementFloat":{
                this.Prepare(Node.DataIn);
                var Target=Node.DataIn.First();
                var Sign="+";
                if(Name[0]=='D'){Sign="-";}
                this.SetReference(Target,"("+this.Value(Target)+Sign+"1)");
                foreach(var Pin in Node.DataOut){this.Assign(Pin,this.Value(Target));}
                break;
            }
            default:
                this.Lack(T("マクロ：","Macro: ","Macro: ","宏：","매크로: ")+Name);
                break;
        }
        this.Chain(Node.ExecOut.FirstOrDefault());
    }
    private void Switch(GraphNode Node){
        this.Prepare(Node.DataIn);
        this.Open("switch("+this.Value(Node.In("Selection"))+")");
        foreach(var Pin in Node.ExecOut.Where(Linked)){
            var Case="case "+Names.Quote(Names.Enum(Pin.Name))+":";
            if(Node.Kind=="K2Node_SwitchInteger"){Case="case "+Pin.Name+":";}
            if(Pin.Name=="Default"){Case="default:";}
            this.Open(Case);
            this.Chain(Pin);
            this.Line("break;");
            this.Close();
        }
        this.Close();
    }
    /// <summary>来るたびに、次の口へ進む節。</summary>
    private void Multi(GraphNode Node,GraphPin Entry){
        var State=this.Kept("門_"+Node.Number,"int");
        if(Entry.Name=="Reset"){
            this.Line(State+"=0;");
            return;
        }
        this.Prepare(Node.DataIn);
        var Ways=Node.ExecOut.ToArray();
        this.Line("var (門"+Node.Number+",口"+Node.Number+")=変える.次の口("+State+","+Ways.Length+","+this.Value(Node.In("IsRandom"))+","+this.Value(Node.In("Loop"))+","+this.Value(Node.In("StartIndex"))+");");
        this.Line(State+"=門"+Node.Number+";");
        this.Open("switch(口"+Node.Number+")");
        for(var Index=0;Index<Ways.Length;Index++){
            if(!Linked(Ways[Index])){continue;}
            this.Open("case "+Index+":");
            this.Chain(Ways[Index]);
            this.Line("break;");
            this.Close();
        }
        this.Close();
    }
    private void SetFields(GraphNode Node){
        this.Prepare(Node.DataIn);
        var Target=Node.In("StructRef");
        var Name="構"+Node.Number;
        this.Line("var "+Name+"="+this.Value(Target)+";");
        if(Target is not null&&Names.Type(Target.Type)!=Names.Unknown){
            var Known=Names.Members(Target.Type).Select(static Item=>Names.Identifier(Item.Name)).ToHashSet(StringComparer.Ordinal);
            foreach(var Pin in Node.DataIn.Where(Item=>Item!=Target)){
                if(Known.Contains(Names.Identifier(Pin.Name))){this.Line(Name+"."+Names.Identifier(Pin.Name)+"="+this.Value(Pin)+";");}else{this.Lack(T("構造体の項目：","Struct field: ","Campo de la estructura: ","结构体的项目：","구조체의 항목: ")+Target.Type.ObjectName+"."+Pin.Name);}
            }
        }
        this.SetReference(Target,Name);
        if(Node.Out("StructOut") is {} Out){this.Assign(Out,Name);}
    }
    private string DelegateTarget(GraphNode Node){
        if(Linked(Node.In("self"))){return this.Value(Node.In("self"));}
        return "this.self";
    }
    private void Bind(GraphNode Node,string Verb){
        this.Prepare(Node.DataIn);
        var Text="this.世."+Verb+"("+this.DelegateTarget(Node)+","+Names.Quote(Node.Member("DelegateReference").Name);
        if(Verb!="全部外す"){Text+=","+this.Value(Node.In("Delegate"));}
        this.Line(Text+");");
    }
    private void Notify(GraphNode Node){
        this.Prepare(Node.DataIn);
        this.Line("this.世.知らせる("+this.DelegateTarget(Node)+","+Names.Quote(Node.Member("DelegateReference").Name)+string.Concat(Node.DataIn.Where(static Item=>Item.Name!="self").Select(Item=>","+this.Value(Item)))+");");
    }
    private static readonly HashSet<string> SpawnPins=new(StringComparer.Ordinal){"self","Class","SpawnTransform","CollisionHandlingOverride","TransformScaleMethod","Owner","Instigator","WorldContextObject","OwningPlayer","Outer","TemplateName","bManualAttachment","RelativeTransform","ComponentTemplateContext","bDeferredFinish"};
    private void Fill(GraphNode Node,string Name){
        foreach(var Pin in Node.DataIn.Where(static Item=>!SpawnPins.Contains(Item.Name))){this.Line("this.世.入れる("+Name+","+Names.Quote(Names.Identifier(Pin.Name))+","+this.Value(Pin)+");");}
        if(Node.Out("ReturnValue") is {} Out){this.Assign(Out,Name);}
    }
    private void Spawn(GraphNode Node){
        this.Prepare(Node.DataIn);
        var Name="生"+Node.Number;
        var Owner="default";
        if(Linked(Node.In("Owner"))){Owner=this.Value(Node.In("Owner"));}
        this.Line("var "+Name+"=this.世.生み始める("+this.Value(Node.In("Class"))+","+this.Value(Node.In("SpawnTransform"))+","+Owner+");");
        this.Fill(Node,Name);
        this.Line("this.世.生み終える("+Name+");");
    }
    private void Create(GraphNode Node){
        this.Prepare(Node.DataIn);
        var Name="生"+Node.Number;
        this.Line("var "+Name+"=this.世.作る("+this.Value(Node.In("Class"))+",this.self);");
        this.Fill(Node,Name);
    }
    /// <summary>選び表か、代わりの表から、素材を 1 つ選ぶ節。物は入る線、書き込む構造体は出る線。</summary>
    private void Pick(GraphNode Node){
        this.Prepare(Node.DataIn);
        var Name="選び"+Node.Number;
        var Table=UnrealText.Reference(Node.Values.Get("Chooser"))??UnrealText.Reference(Node.Values.Get("Proxy"))??"";
        var Outputs=Node.DataOut.Where(static Item=>Item.Name!="Result").ToList();
        var Inputs=Node.DataIn.Where(static Item=>Item.Name!="ProxyTable").ToList();
        // 並びは表が決める。代わりの表には並びが無いので、物、構造体の順にする。
        var Order=this.Choosers.Contexts(Source.Package(Table));
        if(Order.Count==0){Order=[.. Inputs.Concat(Outputs).Select(static Item=>Item.Name)];}
        var Rows=Order.Select(Item=>{
            if(Inputs.Find(Pin=>Pin.Name==Item) is not {} Pin){return "null";}
            // つないでいない物は、この図の持ち主。
            if(Pin.Links.Count==0){return "this.self";}
            return this.Value(Pin);
        });
        this.Line("var "+Name+"=new 選ぶ場(this.世,["+string.Join(",",Rows)+"]);");
        var Result="this.世.選ぶ("+Name+","+Names.Quote(Source.Package(Table))+")";
        if(Node.Kind=="K2Node_EvaluateProxy2"){Result="this.世.代わりを選ぶ("+Name+","+this.Value(Node.In("ProxyTable"))+","+Names.Quote(Source.Package(Table))+")";}
        if(Node.Out("Result") is {} Chosen&&Used(Chosen)){this.Assign(Chosen,Result);}else{this.Line(Result+";");}
        foreach(var Pin in Outputs.Where(Used)){
            var Index=Order.IndexOf(Pin.Name);
            var Members=Names.Members(Pin.Type).Where(Item=>Names.Type(Item.Type)!=Names.Unknown).Select(Item=>{
                var Member=Names.Identifier(Item.Name);
                return Member+"="+Name+".値<"+Names.Type(Item.Type)+">("+Index+","+Names.Quote(Member.TrimStart('@'))+","+Names.Literal(Item.Type,Item.Default)+")";
            });
            this.Assign(Pin,"new "+Names.Type(Pin.Type)+"{"+string.Join(",",Members)+"}");
        }
    }
    /// <summary>歩かせて、着いたか着けなかったかで、続きが分かれる節。</summary>
    private void Walk(GraphNode Node){
        this.Prepare(Node.DataIn);
        if(Node.Kind=="K2Node_LatentGameplayTaskCall"&&Node.Text("ProxyFactoryFunctionName")!="AIMoveTo"){
            this.Lack(T("節：","Node: ","Nodo: ","节点：","노드: ")+Node.Kind+" "+Node.Text("ProxyFactoryFunctionName"));
            this.Line("this.世.未対応("+Names.Quote(Node.Text("ProxyFactoryFunctionName"))+");");
            this.Chain(Node.Out("then"));
            return;
        }
        var (Good,Bad)=("続き_"+Node.Number,"続き_"+Node.Number+"失敗");
        var (Arrived,Failed)=(Node.Out("OnSuccess")??Node.Out("OnMoveFinished"),Node.Out("OnFail")??Node.Out("OnRequestFailed"));
        foreach(var Pin in Node.DataOut.Where(Emitter.Used)){this.Lack(T("関数の値：AIMoveTo.","Function value: AIMoveTo.","Valor de la función: AIMoveTo.","函数的值：AIMoveTo.","함수의 값: AIMoveTo.")+Pin.Name);}
        this.Line("this.世.歩いて待つ(this.self,"+Names.Quote(this.Code.Name+"."+Good)+","+Names.Quote(this.Code.Name+"."+Bad)+","+this.Value(Node.In("Pawn")??Node.In("Controller"))+","+this.Value(Node.In("Destination")??Node.In("GoalLocation"))
            +","+this.Value(Node.In("TargetActor")??Node.In("GoalActor"))+","+this.Value(Node.In("AcceptanceRadius"))+");");
        if(Linked(Arrived)){this.Later(Arrived!,Good);}
        // UE の AITask は、着けなかったときも「歩き終わった」を呼ぶ。
        if(Node.Kind=="K2Node_LatentGameplayTaskCall"&&!Linked(Failed)){Failed=Arrived;}
        if(Linked(Failed)){this.Later(Failed!,Bad);}
        this.Chain(Node.Out("then"));
    }
    private void AddPart(GraphNode Node){
        this.Prepare(Node.DataIn);
        var Name="生"+Node.Number;
        if(Node.Out("ReturnValue")?.Type.Object.Contains("StateTree",StringComparison.Ordinal)==true){
            this.Line("var "+Name+"=this.世.状態木を足す(this.self);");
            this.Assign(Node.Out("ReturnValue")!,Name);
            return;
        }
        // 力の場の節は、置く物ではなく計算だけ。場所も形も持たない。
        if(Node.Out("ReturnValue")?.Type.Object.StartsWith("/Script/FieldSystemEngine.",StringComparison.Ordinal)==true){
            this.Line("var "+Name+"=this.世.場を作る();");
            this.Assign(Node.Out("ReturnValue")!,Name);
            return;
        }
        // 古い版で作った節は、ひな形の名前を線の既定値に持つ。
        var Template=Node.Text("TemplateName");
        if(Template.Length==0){Template=Node.In("TemplateName")?.Default??"";}
        this.Line("var "+Name+"=this.世.部品を足す(this.self,"+Names.Quote(this.Code.Package)+","+Names.Quote(Template)+","+this.Value(Node.In("RelativeTransform"))+","+this.Value(Node.In("bManualAttachment"))+");");
        this.Fill(Node,Name);
    }
    private void Play(GraphNode Node,GraphPin Entry){
        this.Prepare(Node.DataIn);
        var Name=Names.Identifier(Node.Text("TimelineName"));
        if(!this.Code.Chain().Any(Item=>Item.TimeLines.Exists(Line=>Names.Identifier(Line.Name)==Name))){
            this.Lack(T("時間軸：","Timeline: ","Línea de tiempo: ","时间轴：","타임라인: ")+Name);
            return;
        }
        this.Line("{");
        this.Line("var 軸"+Node.Number+"=this."+Name+";");
        var Time=Names.Number(0);
        if(Entry.Name=="SetNewTime"){Time=this.Value(Node.In("NewTime"));}
        this.Line("軸"+Node.Number+".操作("+Names.Quote(Entry.Name)+","+Time+","+this.LengthOf(Node)+");");
        this.Line("this."+Name+"=軸"+Node.Number+";");
        this.Line("}");
    }
    private string LengthOf(GraphNode Node)=>Names.Number(this.Code.TimeLines.Find(Item=>Item.Name==Node.Text("TimelineName"))?.Length??0);
    private void Result(GraphNode Node){
        this.Prepare(Node.DataIn);
        var Outputs=this.Function?.Outputs??[];
        var Values=Outputs.Select(Output=>{
            var Pin=Node.DataIn.FirstOrDefault(Item=>Names.Identifier(Item.Name)==Names.Identifier(Output.Name));
            if(Pin is null){return "default!";}
            return Copy(Names.Type(Pin.Type),this.Value(Pin));
        }).ToArray();
        if(Values.Length==1){this.Line("戻り="+Values[0]+";");}
        if(Values.Length>1){this.Line("戻り=("+string.Join(",",Values)+");");}
        if(this.InLocal){this.Line("return true;");}else{this.Return("return 戻り;","return;");}
    }
}
