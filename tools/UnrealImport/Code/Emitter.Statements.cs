using System.Globalization;
namespace AIGameEngine.UnrealImport.Code;
/// <summary>実行の線を、C# の文に直す。</summary>
internal sealed partial class Emitter{
    /// <summary>出る実行の線の先を書く。線が無ければ何も書かない。</summary>
    private void Chain(GraphPin? Out){
        if(Out is null){ return; }
        foreach(var Next in Out.Links.ToArray()){ this.Enter(Next); }
    }
    private void Enter(GraphPin Entry){
        while(true){
            if(Entry.Links.Count>1){
                this.Jump(Entry);
                return;
            }
            if(Entry.Node.Kind!="K2Node_Knot"){ break; }
            var Next=Entry.Node.Pins.Find(static Item=>Item.Output);
            if(Next is null||Next.Links.Count==0){ return; }
            Entry=Next.Links[0];
        }
        this.Emit(Entry);
    }
    /// <summary>何か所からも来る節は、別のメソッドにして呼ぶ。</summary>
    private void Jump(GraphPin Entry){
        var Name="節_"+Entry.Node.Number;
        if(Entry.Node.ExecIn.Count()>1){ Name+="_"+Names.Identifier(Entry.Name).TrimStart('@'); }
        if(this.KnownHeads.Add(Name)){ this.Heads.Add((Name,Entry)); }
        if(!this.InFunction){
            this.Line("this."+Name+"();");
        } else if(this.InLocal){
            this.Line("if("+Name+"()){ return true; }");
        } else {
            this.Return("if("+Name+"()){ return 戻り; }","if("+Name+"()){ return; }");
        }
    }
    private void Else(){
        this.Close("} else {");
        this.Depth++;
        this.Blocks.Add(new(StringComparer.Ordinal));
    }
    private static bool Linked(GraphPin? Pin)=>Pin is { Links.Count:>0 };
    /// <summary>場面と一緒に残す値。無ければ、部品に置き場を作って書き直す。</summary>
    private string Kept(string Name,string Type){
        if(this.Fields.TryAdd(Name,Type)){ this.Again=true; }
        return "this."+Name;
    }
    private void Branch(string Condition,GraphPin? True,GraphPin? False){
        if(!Linked(True)&&!Linked(False)){ return; }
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
                foreach(var Next in Node.ExecOut){ this.Chain(Next); }
                return;
            case "K2Node_VariableSet":this.SetVariable(Node);break;
            case "K2Node_VariableGet":{
                // 「有効な値」の形の節。値が使えるかどうかで、先が分かれる。
                this.Prepare(Node.DataIn);
                var Shown=Node.DataOut.First();
                this.Line("var 得"+Node.Number+"="+this.VariableValue(Node)+";");
                this.Assign(Shown,"得"+Node.Number);
                var Test="this.世.有効(得"+Node.Number+")";
                if(Names.Type(Shown.Type)=="bool"){ Test="得"+Node.Number; }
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
            case "K2Node_Timeline":this.Play(Node,Entry);return;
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
                this.Lack("節："+Node.Kind);
                this.Line("this.世.未対応("+Names.Quote(Node.Kind)+");");
                break;
        }
        this.Chain(Node.Out("then")??Node.ExecOut.FirstOrDefault());
    }
    private void Call(GraphNode Node){
        this.Prepare(Node.DataIn);
        var Later="続き_"+Node.Number;
        var Text=this.CallText(Node,out var Method,this.Code.Name+"."+Later);
        var Waits=Method is { Latent:true };
        var Parts=this.PartsOf(Node);
        var Used=Node.DataOut.Where(Emitter.Used).ToArray();
        if(Parts.Count>0){
            this.Line("var 組"+Node.Number+"="+Text+";");
            foreach(var Pin in Used){ this.Assign(Pin,this.CallPart(Node,Pin,"組"+Node.Number)); }
        } else {
            var Empty=Method is not null&&Method.Returns=="void"||this.Resolve(Node) is { Signature.Outputs.Count:0 };
            if(!Empty&&Used.Length>0){ this.Assign(Used[0],Text); } else if(!Empty&&!Text.StartsWith("this.世.",StringComparison.Ordinal)&&!Text.StartsWith("UE.",StringComparison.Ordinal)){ this.Line("_="+Text+";"); } else {
                this.Line(Text+";");
                foreach(var Pin in Used){
                    this.Lack("関数の値："+this.FunctionName(Node)+"."+Pin.Name);
                    this.Assign(Pin,"default!");
                }
            }
        }
        var Next=Node.Out("then");
        if(!Waits){
            this.Chain(Next??Node.ExecOut.FirstOrDefault());
            return;
        }
        if(Linked(Next)){ this.Later(Next!,Later); }
    }
    /// <summary>UE は並びを写して渡す。C# の List は写さないので、変数に入れるときに写す。</summary>
    private static string Copy(string Type,string Text){
        if(Type.StartsWith("List<",StringComparison.Ordinal)||Type.StartsWith("Dictionary<",StringComparison.Ordinal)){ return "変える.写す("+Text+")"; }
        return Text;
    }
    private void SetVariable(GraphNode Node){
        this.Prepare(Node.DataIn);
        var Pin=Node.DataIn.FirstOrDefault(static Item=>Item.Name!="self");
        if(Pin is null){ return; }
        var Text=Copy(Names.Type(Pin.Type),this.Value(Pin));
        this.SetVariable(Node,Text);
        if(Node.Out("Output_Get") is { Links.Count:>0 } Out){ this.Assign(Out,this.VariableValue(Node)); }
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
            if(this.Code.FindVariable(Raw) is not null){
                this.Line("this."+Name+"="+Text+";");
                return;
            }
            this.SetNative(Parent,Name,"this.self",Text);
            return;
        }
        if(this.OwnerOf(Parent) is { } Owner&&Owner.FindVariable(Raw) is not null){
            this.Line("if("+Owner.Name+"の動き.の(this.世,"+this.Value(Target)+") is { } 相手"+Node.Number+"){ 相手"+Node.Number+"."+Name+"="+Text+"; }");
            return;
        }
        this.SetNative(Parent,Name,this.Value(Target),Text);
    }
    private void SetNative(string Parent,string Name,string Target,string Text){
        var Class=Parent[(Parent.LastIndexOf('.')+1)..];
        if(Library.Find(Class,"Set_"+Name.TrimStart('@')) is { } Method){
            this.Line("UE."+Method.Class+"."+Method.Name+"(this.世,"+Target+","+Text+");");
            return;
        }
        this.Lack("書く項目："+Class+"."+Name);
        this.Line("this.世.未対応("+Names.Quote(Class+"."+Name)+");");
    }
    /// <summary>参照の線の先にある変数へ書く。</summary>
    private void SetReference(GraphPin? Pin,string Text){
        var From=Pin?.Links.FirstOrDefault();
        while(From is { Node.Kind:"K2Node_Knot" }){ From=From.Node.Pins.Find(static Item=>!Item.Output)?.Links.FirstOrDefault(); }
        if(From is null){ return; }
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
        this.Lack("参照へ書く："+From.Node.Kind);
    }
    private void Cast(GraphNode Node){
        this.Prepare(Node.DataIn);
        var Text="this.世.型を変える("+this.Value(Node.In("Object")??Node.In("Class"))+","+Names.Quote(UnrealText.Reference(Node.Values.Get("TargetType"))??"")+")";
        var Name="型"+Node.Number;
        this.Line("var "+Name+"="+Text+";");
        foreach(var Pin in Node.DataOut){
            if(Pin.Name=="bSuccess"){ this.Assign(Pin,Name+".ある"); } else { this.Assign(Pin,Name); }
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
                if(Name[0]=='R'){ Header="for(var "+Counter+"=列"+Number+".Count-1;"+Counter+">=0;"+Counter+"--)"; }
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
                if(Closed){ (Ready,Reset,Used)=(Flag,"true","false"); }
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
                if(Node.Out("Counter") is { } Pin){ this.Assign(Pin,Count); }
                this.Chain(Node.Out("Exit"));
                this.Close();
                return;
            }
            case "FlipFlop":{
                var Flag=this.Kept("表_"+Number,"bool");
                this.Line(Flag+"=!"+Flag+";");
                if(Node.Out("IsA") is { } Pin){ this.Assign(Pin,Flag); }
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
                if(!Closed){ Flag="!"+Flag; }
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
                if(Name[0]=='D'){ Sign="-"; }
                this.SetReference(Target,"("+this.Value(Target)+Sign+"1)");
                foreach(var Pin in Node.DataOut){ this.Assign(Pin,this.Value(Target)); }
                break;
            }
            default:
                this.Lack("マクロ："+Name);
                break;
        }
        this.Chain(Node.ExecOut.FirstOrDefault());
    }
    private void Switch(GraphNode Node){
        this.Prepare(Node.DataIn);
        this.Open("switch("+this.Value(Node.In("Selection"))+")");
        foreach(var Pin in Node.ExecOut.Where(Linked)){
            var Case="case "+Names.Quote(Names.Enum(Pin.Name))+":";
            if(Node.Kind=="K2Node_SwitchInteger"){ Case="case "+Pin.Name+":"; }
            if(Pin.Name=="Default"){ Case="default:"; }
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
            if(!Linked(Ways[Index])){ continue; }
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
                if(Known.Contains(Names.Identifier(Pin.Name))){ this.Line(Name+"."+Names.Identifier(Pin.Name)+"="+this.Value(Pin)+";"); } else { this.Lack("構造体の項目："+Target.Type.ObjectName+"."+Pin.Name); }
            }
        }
        this.SetReference(Target,Name);
        if(Node.Out("StructOut") is { } Out){ this.Assign(Out,Name); }
    }
    private string DelegateTarget(GraphNode Node){
        if(Linked(Node.In("self"))){ return this.Value(Node.In("self")); }
        return "this.self";
    }
    private void Bind(GraphNode Node,string Verb){
        this.Prepare(Node.DataIn);
        var Text="this.世."+Verb+"("+this.DelegateTarget(Node)+","+Names.Quote(Node.Member("DelegateReference").Name);
        if(Verb!="全部外す"){ Text+=","+this.Value(Node.In("Delegate")); }
        this.Line(Text+");");
    }
    private void Notify(GraphNode Node){
        this.Prepare(Node.DataIn);
        this.Line("this.世.知らせる("+this.DelegateTarget(Node)+","+Names.Quote(Node.Member("DelegateReference").Name)+string.Concat(Node.DataIn.Where(static Item=>Item.Name!="self").Select(Item=>","+this.Value(Item)))+");");
    }
    private static readonly HashSet<string> SpawnPins=new(StringComparer.Ordinal){ "self","Class","SpawnTransform","CollisionHandlingOverride","TransformScaleMethod","Owner","Instigator","WorldContextObject","OwningPlayer","Outer","TemplateName","bManualAttachment","RelativeTransform","ComponentTemplateContext","bDeferredFinish" };
    private void Fill(GraphNode Node,string Name){
        foreach(var Pin in Node.DataIn.Where(static Item=>!SpawnPins.Contains(Item.Name))){ this.Line("this.世.入れる("+Name+","+Names.Quote(Names.Identifier(Pin.Name))+","+this.Value(Pin)+");"); }
        if(Node.Out("ReturnValue") is { } Out){ this.Assign(Out,Name); }
    }
    private void Spawn(GraphNode Node){
        this.Prepare(Node.DataIn);
        var Name="生"+Node.Number;
        var Owner="default";
        if(Linked(Node.In("Owner"))){ Owner=this.Value(Node.In("Owner")); }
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
    private void AddPart(GraphNode Node){
        this.Prepare(Node.DataIn);
        var Name="生"+Node.Number;
        // 力の場の節は、置く物ではなく計算だけ。場所も形も持たない。
        if(Node.Out("ReturnValue")?.Type.Object.StartsWith("/Script/FieldSystemEngine.",StringComparison.Ordinal)==true){
            this.Line("var "+Name+"=this.世.場を作る();");
            this.Assign(Node.Out("ReturnValue")!,Name);
            return;
        }
        // 古い版で作った節は、ひな形の名前を線の既定値に持つ。
        var Template=Node.Text("TemplateName");
        if(Template.Length==0){ Template=Node.In("TemplateName")?.Default??""; }
        this.Line("var "+Name+"=this.世.部品を足す(this.self,"+Names.Quote(this.Code.Package)+","+Names.Quote(Template)+","+this.Value(Node.In("RelativeTransform"))+","+this.Value(Node.In("bManualAttachment"))+");");
        this.Fill(Node,Name);
    }
    private void Play(GraphNode Node,GraphPin Entry){
        this.Prepare(Node.DataIn);
        var Name=Names.Identifier(Node.Text("TimelineName"));
        if(!this.Code.Chain().Any(Item=>Item.TimeLines.Exists(Line=>Names.Identifier(Line.Name)==Name))){
            this.Lack("時間軸："+Name);
            return;
        }
        this.Line("{");
        this.Line("var 軸"+Node.Number+"=this."+Name+";");
        var Time=Names.Number(0);
        if(Entry.Name=="SetNewTime"){ Time=this.Value(Node.In("NewTime")); }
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
            if(Pin is null){ return "default!"; }
            return Copy(Names.Type(Pin.Type),this.Value(Pin));
        }).ToArray();
        if(Values.Length==1){ this.Line("戻り="+Values[0]+";"); }
        if(Values.Length>1){ this.Line("戻り=("+string.Join(",",Values)+");"); }
        if(this.InLocal){ this.Line("return true;"); } else { this.Return("return 戻り;","return;"); }
    }
}
