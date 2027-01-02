using System.Text;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Code;
/// <summary>
/// Blueprint 1 つを C# のクラス 1 つに直す。変数は ECS の部品（同じ名前の構造体）に置き、図は、つながりの順に文へ直す。
/// 何か所からも来る節は、別のメソッドに分ける。時間がたってから続く節の値は、メソッドをまたぐので部品に置く。
/// </summary>
internal sealed partial class Emitter(IReadOnlyDictionary<string,BlueprintCode> All,Library Library,Names Names,Action<string> Miss){
    private BlueprintCode Code=null!;
    private readonly StringBuilder Out=new();
    private int Depth;
    private readonly List<HashSet<string>> Blocks=[];
    /// <summary>メソッドの先頭で宣言する値。名前と型。</summary>
    private readonly Dictionary<string,Dictionary<string,string>> Hoisted=new(StringComparer.Ordinal);
    /// <summary>メソッドをまたいで使う値。ECS の部品に置く。</summary>
    private readonly SortedDictionary<string,string> Fields=new(StringComparer.Ordinal);
    private readonly Dictionary<string,string> Producer=new(StringComparer.Ordinal);
    private bool Again;
    /// <summary>今書いているメソッド。</summary>
    private string Method="";
    private bool InFunction;
    private bool InLocal;
    private int LocalStart;
    private Signature? Function;
    private readonly List<(string Name,GraphPin Entry)> Heads=[];
    private readonly HashSet<string> KnownHeads=new(StringComparer.Ordinal);
    private readonly List<(string Name,GraphPin Next)> Continuations=[];
    private readonly HashSet<string> Locals=new(StringComparer.Ordinal);
    private Dictionary<GraphNode,string> Temporaries=[];
    private int TemporaryNumber;
    private readonly SortedDictionary<string,int> Missing=new(StringComparer.Ordinal);
    /// <summary>用意していない関数の、引数と値の形。土台を足すときに見る。</summary>
    internal SortedDictionary<string,string> Shapes{get;}=new(StringComparer.Ordinal);
    private void Lack(string What){
        this.Missing.TryGetValue(What,out var Count);
        this.Missing[What]=Count+1;
    }
    private void Line(string Text=""){
        if(Text.Length>0){this.Out.Append(' ',this.Depth*4).Append(Text);}
        this.Out.Append('\n');
    }
    private void Open(string Text){
        this.Line(Text+"{");
        this.Depth++;
        this.Blocks.Add(new(StringComparer.Ordinal));
    }
    private void Close(string Text="}"){
        this.Blocks.RemoveAt(this.Blocks.Count-1);
        this.Depth--;
        this.Line(Text);
    }
    internal string Write(BlueprintCode Code){
        this.Code=Code;
        this.Hoisted.Clear();
        this.Fields.Clear();
        var Number=1;
        foreach(var Node in Code.Events.Concat(Code.Functions).SelectMany(static Item=>Item.Nodes).Concat(Code.Poses?.All()??[])){Node.Number=Number++;}
        for(var Attempt=0;;Attempt++){
            this.Again=false;
            this.Out.Clear();
            this.Missing.Clear();
            this.Producer.Clear();
            this.Heads.Clear();
            this.KnownHeads.Clear();
            this.Continuations.Clear();
            this.Depth=0;
            this.TemporaryNumber=0;
            this.WriteClass();
            if(!this.Again){break;}
            if(Attempt>60){throw new InvalidDataException(T("値の置き場が決まらない：","Cannot settle where to store values: ","No se puede determinar dónde guardar los valores: ","无法确定值的存放位置：","값을 둘 위치를 정할 수 없음: ")+Code.Package);}
        }
        foreach(var (What,Count) in this.Missing){
            for(var Index=0;Index<Count;Index++){Miss(What);}
        }
        return this.Out.ToString();
    }
    private string ParentClass=>this.Code.Parent is {} Parent?Parent.Name+"の動き":Library.EventClass;
    private void WriteClass(){
        this.Line("// tools/UnrealImport が "+this.Code.Package+" から作った。手で直さない。");
        this.Line("#pragma warning disable");
        // 名前空間の中に書くと、エンジンの同じ名前の型（Transform など）より優先される。
        this.Line("namespace "+this.RootName+".変換;");
        this.Line("using "+this.RootName+".UE;");
        if(this.Code.Interface){
            this.WriteInterface();
            return;
        }
        var Body=this.Out.Length;
        this.WriteBehaviour();
        // 値の置き場は、図を書き終えてから決まる。
        var Text=this.Out.ToString(Body,this.Out.Length-Body);
        this.Out.Length=Body;
        this.WriteState();
        this.Out.Append(Text);
    }
    internal string RootName{get;init;}="UE見本";
    internal required ControlRigs ControlRigs{get;init;}
    /// <summary>名前の付いた姿勢の素材（PoseAsset）。</summary>
    internal required IReadOnlyDictionary<string,UnrealObject> PoseSets{get;init;}
    internal required Bodies Bodies{get;init;}
    internal required Pulls Pulls{get;init;}
    internal required Choosers Choosers{get;init;}
    internal required Rigs Rigs{get;init;}
    private void WriteInterface(){
        this.Open("internal interface "+this.Code.Name);
        foreach(var Item in this.Code.Signatures.Values.OrderBy(static Item=>Item.Name,StringComparer.Ordinal)){
            this.Line(this.Returns(Item)+" "+Item.Method+"("+this.ParameterList(Item)+")"+this.EmptyBody(Item));
        }
        this.Close();
    }
    private string EmptyBody(Signature Item){
        if(Item.Outputs.Count==0){return "{ }";}
        return "=>default!;";
    }
    /// <summary>Snapshot に残せるのは値と文字だけ。並びを持つ部品は、残さない印を付ける。</summary>
    private void WriteState(){
        var Rows=this.Code.Variables.Where(static Item=>Item.Type.Category!="mcdelegate").Select(Item=>(Name:this.FieldName(Item.Name),Type:Names.Type(Item.Type)))
            .Concat(this.Code.TimeLines.Select(Item=>(Name:this.FieldName(Names.Identifier(Item.Name)),Type:"時間軸")))
            .Concat(this.Fields.Select(static Item=>(Name:Item.Key,Type:Item.Value)))
            .Where(static Item=>Item.Type!=Names.Unknown).DistinctBy(static Item=>Item.Name).ToArray();
        if(Rows.Any(static Item=>Item.Type.Contains('<',StringComparison.Ordinal))||Rows.Any(Item=>this.HoldsList(Item.Type))){this.Line("[AIGameEngine.Entities.EcsSnapshotTransient]");}
        this.Line("/// <summary>"+this.Code.Name+" の変数。</summary>");
        this.Open("public struct "+this.Code.Name+"()");
        foreach(var (Name,Type) in Rows){this.Line("public "+Type+" "+Name+this.Initial(Type)+";");}
        this.Close();
    }
    /// <summary>場面に書いていない変数の、始めの値。</summary>
    private string Initial(string Type){
        if(Type=="string"){return "=\"\"";}
        if(Type.Contains('<',StringComparison.Ordinal)||Type=="時間軸"||Library.Structs.ContainsKey(Type)||Names.Structs.Values.Any(Item=>Item.Name==Type)){return "=new()";}
        return "";
    }
    private bool HoldsList(string Type){
        foreach(var Own in Names.Structs.Values){
            if(Own.Name==Type){return Own.Members.Exists(Item=>Item.Type.Container!="None"||this.HoldsList(Names.Type(Item.Type)));}
        }
        return Library.Structs.TryGetValue(Type,out var Members)&&Members.Values.Any(static Item=>Item.Contains('<',StringComparison.Ordinal));
    }
    internal string FieldName(string Name){
        if(Name==this.Code.Name){return Name+"_";}
        return Name;
    }
    private void Property(string Type,string Name,string Field,string Access){
        if(Type==Names.Unknown){
            this.Line(Access+" "+Type+" "+Name+"{ get=>default; set{ } }");
            return;
        }
        this.Line(Access+" "+Type+" "+Name+"{ get=>this.読む()."+Field+"; set{ var 値=this.読む(); 値."+Field+"=value; this.書く(値); } }");
    }
    private void WriteBehaviour(){
        var Class=this.Code.Name+"の動き";
        // 親の約束も名乗り直す。名乗らないと、子で初めて書いた関数は、約束を通して呼ばれない。
        var Interfaces=string.Concat(this.Code.Chain().SelectMany(static Item=>Item.Interfaces).Where(All.ContainsKey).Select(Item=>","+All[Item].Name).Distinct(StringComparer.Ordinal));
        this.Open("internal class "+Class+":"+this.ParentClass+Interfaces);
        this.Line("internal "+Class+"(世界 世,物 self):base(世,self){ }");
        this.Line("internal static new "+Class+"? の(世界 世,物 相手)=>世.動き(相手) as "+Class+";");
        this.Line("private "+this.Code.Name+" 読む(){ this.世.World.TryGetComponent(this.self.本体,out "+this.Code.Name+" 値); return 値; }");
        this.Line("private void 書く("+this.Code.Name+" 値)=>this.世.World.TrySetComponent(this.self.本体,値);");
        foreach(var Item in this.Code.Variables.Where(static Item=>Item.Type.Category!="mcdelegate")){
            var Type=Names.Type(Item.Type);
            if(Type=="string"||Type.Contains('<',StringComparison.Ordinal)){
                // 場面に書いていない文字と並びは空なので、初めて使うときに作る。
                var Empty="\"\"";
                if(Type!="string"){Empty="new "+Type+"()";}
                var Field=this.FieldName(Item.Name);
                this.Line("internal "+Type+" "+Item.Name+"{ get{ var 値=this.読む(); if(値."+Field+" is null){ 値."+Field+"="+Empty+"; this.書く(値); } return 値."+Field+"; } set{ var 値=this.読む(); 値."+Field+"=value; this.書く(値); } }");
            }else{
                this.Property(Type,Item.Name,this.FieldName(Item.Name),"internal");
            }
        }
        foreach(var Name in this.Code.Components.Where(Name=>this.Code.Parent?.HasComponent(Name)!=true&&this.Code.FindVariable(Name) is null).Order(StringComparer.Ordinal)){
            var Value="this.部品("+Names.Quote(Name)+")";
            if(this.Code.Animations.Contains(Name)){Value="物.素材("+Names.Quote(this.Code.Package+":"+Name)+")";}
            this.Line("internal 物 "+Names.Identifier(Name)+"=>"+Value+";");
        }
        this.WriteTimeLines();
        foreach(var Graph_ in this.Code.Functions){this.WriteFunction(Graph_);}
        this.WritePoses();
        var Bound=new List<string>();
        var Inputs=new List<string>();
        foreach(var Node in this.Code.Events.SelectMany(static Item=>Item.Nodes)){this.WriteEvent(Node,Bound,Inputs);}
        for(var Index=0;Index<this.Continuations.Count||this.Heads.Count>0;){
            // 書いている間に、続きと、分けた節が増える。
            while(this.Heads.Count>0){
                var (Name,Entry)=this.Heads[0];
                this.Heads.RemoveAt(0);
                this.Begin(Name,"private void "+Name+"()");
                this.Emit(Entry);
                this.Finish();
            }
            if(Index>=this.Continuations.Count){break;}
            var (Key,Next)=this.Continuations[Index++];
            this.Begin(Key,"private void "+Key+"()");
            this.Chain(Next);
            this.Finish();
        }
        if(this.Continuations.Count>0){
            this.Open("internal override void 続ける(string 名)");
            this.Open("switch(名)");
            foreach(var (Name,_) in this.Continuations){this.Line("case "+Names.Quote(this.Code.Name+"."+Name)+":this."+Name+"();return;");}
            this.Close();
            this.Line("base.続ける(名);");
            this.Close();
        }
        if(Bound.Count>0){
            this.Open("internal override void つなぐ()");
            this.Line("base.つなぐ();");
            foreach(var Item in Bound){this.Line(Item);}
            this.Close();
        }
        if(Inputs.Count>0){
            this.Open("internal override void 入力を受ける()");
            this.Line("base.入力を受ける();");
            foreach(var Item in Inputs){this.Line(Item);}
            this.Close();
        }
        this.WriteCallByName();
        this.WriteTargetChoice();
        this.WriteBindings();
        this.WriteFill();
        foreach(var (Name,Type) in this.Fields){
            var Empty="";
            if(Type=="string"){Empty="??\"\"";}
            if(Type.Contains('<',StringComparison.Ordinal)){Empty="??new "+Type+"()";}
            if(Type==Names.Unknown){this.Line("private "+Type+" "+Name+"{ get=>default; set{ } }");continue;}
            this.Line("private "+Type+" "+Name+"{ get=>this.読む()."+Name+Empty+"; set{ var 値=this.読む(); 値."+Name+"=value; this.書く(値); } }");
        }
        this.Close();
    }
    /// <summary>名前で呼ばれる出来事（知らせ、部品の出来事、時限）を、メソッドにつなぐ。</summary>
    private void WriteCallByName(){
        var Rows=this.Code.Signatures.Values.Where(static Item=>Item.Outputs.Count==0).OrderBy(static Item=>Item.Name,StringComparer.Ordinal).ToArray();
        // 中身の無い出来事は、メソッドを書いていない。
        var Text=this.Out.ToString();
        Rows=[.. Rows.Where(Item=>Text.Contains("void "+Item.Method+"(",StringComparison.Ordinal))];
        if(Rows.Length==0){return;}
        this.Open("internal override bool 呼ぶ(string 名,params object?[] 値)");
        this.Open("switch(名)");
        foreach(var Item in Rows){
            var Values=this.SignatureOf(Item).Inputs.Select((Input,Index)=>"値_<"+Names.Type(Input.Type)+">(値,"+Index+")");
            this.Line("case "+Names.Quote(Item.Name)+":this."+Item.Method+"("+string.Join(",",Values)+");return true;");
        }
        this.Close();
        this.Line("return base.呼ぶ(名,値);");
        this.Close();
    }
    /// <summary>時間割の相手を実行中に選ぶ関数を、名前で呼べるようにする。</summary>
    private void WriteTargetChoice(){
        var Rows=this.Code.Signatures.Values.Where(static Item=>Item.Inputs.Count==0&&Item.Outputs.Count==1&&Item.Outputs[0].Type.ObjectName=="MovieSceneDynamicBindingResolveResult").OrderBy(static Item=>Item.Name,StringComparer.Ordinal).ToArray();
        if(Rows.Length==0){return;}
        this.Open("internal override MovieSceneDynamicBindingResolveResult? 相手を選ぶ(string 名)");
        this.Open("switch(名)");
        foreach(var Item in Rows){this.Line("case "+Names.Quote(Item.Name)+":return this."+Item.Method+"();");}
        this.Close();
        this.Line("return base.相手を選ぶ(名);");
        this.Close();
    }
    /// <summary>画面の部品に結びつけた値を、毎フレーム配る。</summary>
    private void WriteBindings(){
        var Rows=new List<string>();
        foreach(var (Part,Property,Function,Variable) in this.Code.Bindings){
            var Value="";
            if(Function.Length>0&&this.Code.FindFunction(Function) is {Signature:{Inputs.Count:0,Outputs.Count:1} Own}){Value="this."+Own.Method+"()";}
            if(Variable.Length>0&&this.Code.FindVariable(Variable) is {} Known){Value="this."+Known.Variable.Name;}
            if(Value.Length==0){
                this.Lack(T("結びつき：","Binding: ","Enlace: ","绑定：","바인딩: ")+Property);
                continue;
            }
            Rows.Add("this.世.結んだ値(this.self,"+Names.Quote(Part)+","+Names.Quote(Property)+","+Value+");");
        }
        if(Rows.Count==0){return;}
        this.Open("internal override void 結ぶ()");
        foreach(var Row in Rows){this.Line(Row);}
        this.Close();
    }
    /// <summary>生み出すときに渡された値を、名前で変数に入れる。</summary>
    private void WriteFill(){
        var Rows=this.Code.Variables.Where(static Item=>Item.Type.Category!="mcdelegate"&&Item.Name.Length>0).Where(Item=>Names.Type(Item.Type)!=Names.Unknown).ToArray();
        if(Rows.Length==0){return;}
        this.Open("internal override void 入れる(string 名,object? 値)");
        this.Open("switch(名)");
        foreach(var Item in Rows){this.Line("case "+Names.Quote(Item.Name)+":this."+Item.Name+"=一つ<"+Names.Type(Item.Type)+">(値);return;");}
        this.Close();
        this.Line("base.入れる(名,値);");
        this.Close();
        this.Open("internal override object? 取り出す(string 名)");
        this.Open("switch(名)");
        foreach(var Item in Rows){this.Line("case "+Names.Quote(Item.Name)+":return this."+Item.Name+";");}
        this.Close();
        this.Line("return base.取り出す(名);");
        this.Close();
    }
    /// <summary>用意した出来事と同じ名前なら、その引数に合わせる。</summary>
    private Signature SignatureOf(Signature Item){
        if(Library.Events.TryGetValue(Item.Method,out var Event)){return new(Item.Name,[.. Event.Parameters.Select(static Entry=>(Entry.Name,Names.Back(Entry.Type)))],[]);}
        foreach(var Ancestor in this.Code.Chain().Reverse()){
            if(Ancestor.Signatures.TryGetValue(Item.Name,out var First)){return First;}
            foreach(var Name in Ancestor.Interfaces){
                if(All.TryGetValue(Name,out var Contract)&&Contract.Signatures.TryGetValue(Item.Name,out var Asked)){return Asked;}
            }
        }
        return Item;
    }
    private string Returns(Signature Item)=>Item.Outputs.Count switch{
        0=>"void",
        1=>Names.Type(Item.Outputs[0].Type),
        _=>"("+string.Join(",",Item.Outputs.Select(Output=>Names.Type(Output.Type)+" "+Names.Identifier(Output.Name)))+")",
    };
    private string ParameterList(Signature Item)=>string.Join(",",Item.Inputs.Select(Input=>Names.Type(Input.Type)+" "+Names.Identifier(Input.Name)));
    private string Modifier(string Name){
        if(Library.Events.ContainsKey(Names.Identifier(Name))||this.Code.Parent?.FindFunction(Name) is not null){return "public override ";}
        return "public virtual ";
    }
    private void Begin(string Method,string Header){
        this.Method=Method;
        this.InFunction=false;
        this.InLocal=false;
        this.LocalStart=0;
        this.Function=null;
        this.Locals.Clear();
        this.Temporaries=[];
        this.Open(Header);
        if(this.Hoisted.TryGetValue(Method,out var Rows)){
            foreach(var (Name,Type) in Rows){
                this.Line(Type+" "+Name+"=default!;");
                this.Blocks[^1].Add(Name);
            }
        }
    }
    private void Finish()=>this.Close();
    private void WriteEvent(GraphNode Node,List<string> Bound,List<string> Inputs){
        var Name=BlueprintCode.EventName(Node);
        if(Name.Length>0){
            if(Node.Kind=="K2Node_Event"&&Node.Out("then")?.Links.Count is null or 0&&Node.Kind!="K2Node_CustomEvent"){return;}
            var Signature=this.SignatureOf(this.Code.Signatures[Name]);
            this.Begin(Name,this.Modifier(Name)+"void "+Signature.Method+"("+this.ParameterList(Signature)+")");
            foreach(var Input in Signature.Inputs){this.Blocks[^1].Add(Names.Identifier(Input.Name));}
            foreach(var Pin in BlueprintCode.Parameters(Node)){
                var Key=this.ResultName(Pin);
                this.Producer[Key]=this.Method;
                var Input=Names.Identifier(Pin.Name);
                if(!Signature.Inputs.Exists(Item=>Names.Identifier(Item.Name)==Input)){
                    if(Used(Pin)){this.Lack(T("出来事の値：","Event value: ","Valor del evento: ","事件的值：","이벤트의 값: ")+Name+"."+Pin.Name);}
                    Input="default!";
                }
                if(this.Fields.ContainsKey(Key)){this.Line("this."+Key+"="+Input+";");}
            }
            if(Node.Out("then") is {} Next){this.Chain(Next);}
            this.Finish();
            if(Node.Kind=="K2Node_ComponentBoundEvent"){
                Bound.Add("this.世.つなぐ(this.部品("+Names.Quote(Node.Text("ComponentPropertyName"))+"),"+Names.Quote(Node.Text("DelegatePropertyName"))+",new 通知先(this.self,"+Names.Quote(Name)+"));");
            }else if(Node.Kind=="K2Node_ActorBoundEvent"){
                Bound.Add("this.世.つなぐ("+Names.Literal(new("object"),Node.Values.Get("EventOwner")??"")+","+Names.Quote(Node.Text("DelegatePropertyName"))+",new 通知先(this.self,"+Names.Quote(Name)+"));");
            }
            return;
        }
        var Source=Node.Kind switch{
            "K2Node_InputKey"=>("鍵",Node.Text("InputKey")),
            "K2Node_InputAction"=>("操作",Node.Text("InputActionName")),
            "K2Node_InputAxisEvent"=>("軸",Node.Text("InputAxisName")),
            "K2Node_InputAxisKeyEvent"=>("軸の鍵",Node.Text("AxisKey")),
            "K2Node_EnhancedInputAction"=>("動作",UnrealText.Reference(Node.Values.Get("InputAction"))??""),
            _=>("",""),
        };
        if(Source.Item1.Length==0){return;}
        foreach(var Next in Node.ExecOut.Where(static Pin=>Pin.Links.Count>0)){
            var Method="入力_"+Node.Number+"_"+Names.Identifier(Next.Name);
            var Values=Node.DataOut.Where(Used).ToArray();
            this.Begin(Method,"private void "+Method+"("+string.Join(",",Values.Select(Pin=>Names.Type(Pin.Type)+" "+this.ResultName(Pin)))+")");
            foreach(var Pin in Values){
                var Key=this.ResultName(Pin);
                this.Producer[Key]=Method;
                if(this.Fields.ContainsKey(Key)){this.Line("this."+Key+"="+Key+";");}else{this.Blocks[^1].Add(Key);}
            }
            this.Chain(Next);
            this.Finish();
            var Asked=Values.Select(Pin=>"this.世.入力の値<"+Names.Type(Pin.Type)+">(\""+Source.Item1+"\","+Names.Quote(Source.Item2)+","+Names.Quote(Pin.Name)+")");
            Inputs.Add("if(this.世.入力(\""+Source.Item1+"\","+Names.Quote(Source.Item2)+","+Names.Quote(Next.Name)+")){ this."+Method+"("+string.Join(",",Asked)+"); }");
        }
    }
    private void WriteFunction(Graph Graph_){
        if(!this.Code.Signatures.TryGetValue(Graph_.Name,out var Own)){return;}
        var Entry=Graph_.Nodes.Find(static Node=>Node.Kind=="K2Node_FunctionEntry")!;
        if(Graph_.Name=="UserConstructionScript"&&Entry.Out("then")?.Links.Count is null or 0){return;}
        var Signature=this.SignatureOf(Own);
        if(Signature.Outputs.Count!=Own.Outputs.Count){Signature=Own;}
        this.Begin(Graph_.Name,this.Modifier(Graph_.Name)+this.Returns(Signature)+" "+Signature.Method+"("+this.ParameterList(Signature)+")");
        this.InFunction=true;
        this.Function=Signature;
        foreach(var Input in Signature.Inputs){this.Blocks[^1].Add(Names.Identifier(Input.Name));}
        foreach(var (Key,Value) in Entry.Values.Properties){
            if(!Key.StartsWith("LocalVariables(",StringComparison.Ordinal)){continue;}
            var Values=UnrealText.Struct(Value);
            var Name=Names.Identifier(UnrealText.Unquote(Values.GetValueOrDefault("VarName","")));
            var Type=GraphType.Read(UnrealText.Struct(Values.GetValueOrDefault("VarType")),"");
            this.Locals.Add(Name);
            this.Line(Names.Type(Type)+" 自_"+Name.TrimStart('@')+"="+Names.Literal(Type,UnrealText.Unquote(Values.GetValueOrDefault("DefaultValue","")))+";");
        }
        if(Signature.Outputs.Count>0){this.Line(this.Returns(Signature)+" 戻り=default!;");}
        var Start=this.Heads.Count;
        if(Entry.Out("then") is {} Next){this.Chain(Next);}
        this.Return("return 戻り;","return;");
        for(var Index=Start;Index<this.Heads.Count;Index++){
            var (Name,Pin)=this.Heads[Index];
            this.InLocal=true;
            this.Temporaries=[];
            this.Open("bool "+Name+"()");
            this.LocalStart=this.Blocks.Count-1;
            this.Emit(Pin);
            this.Line("return false;");
            this.Close();
            this.LocalStart=0;
        }
        this.Heads.RemoveRange(Start,this.Heads.Count-Start);
        this.Finish();
    }
    private void Return(string WithValue,string Without){
        if(this.Function is {Outputs.Count:>0}){this.Line(WithValue);}else{this.Line(Without);}
    }
    private void WriteTimeLines(){
        if(this.Code.TimeLines.Count==0){return;}
        foreach(var Item in this.Code.TimeLines){
            var Name=Names.Identifier(Item.Name);
            this.Property("時間軸",Name,this.FieldName(Name),"internal");
            foreach(var (Track,_,Keys) in Item.Tracks){this.Line("private static readonly 曲線 曲線_"+Name+"_"+Names.Identifier(Track)+"=new("+string.Join(",",Keys.Select(static Row=>"(点[])["+Row+"]"))+");");}
        }
        var Nodes=this.Code.Events.SelectMany(static Item=>Item.Nodes).Where(static Node=>Node.Kind=="K2Node_Timeline").ToArray();
        this.Open("internal override void 時間軸を進める(LogicalScalar 秒)");
        this.Line("base.時間軸を進める(秒);");
        foreach(var Item in this.Code.TimeLines){
            var Name=Names.Identifier(Item.Name);
            var Loop="false";
            if(Item.Loop){Loop="true";}
            this.Open("");
            this.Line("var 軸=this."+Name+";");
            this.Line("var 前=軸.位置;");
            this.Line("var (動いた,終わった)=軸.進める(秒,"+Names.Number(Item.Length)+","+Loop+");");
            this.Line("this."+Name+"=軸;");
            foreach(var Node in Nodes.Where(Node=>Node.Text("TimelineName")==Item.Name)){
                foreach(var (Track,Kind,_) in Item.Tracks){
                    if(Kind=="Event"&&Node.Out(Track) is {Links.Count:>0} Fired){this.Line("if(動いた&&曲線_"+Name+"_"+Names.Identifier(Track)+".通った(前,軸.位置)){ this."+this.Later(Fired,"時間軸_"+Name+"_"+Names.Identifier(Track))+"(); }");}
                }
                if(Node.Out("Update") is {Links.Count:>0} Update){this.Line("if(動いた){ this."+this.Later(Update,"時間軸_"+Name+"_Update")+"(); }");}
                if(Node.Out("Finished") is {Links.Count:>0} Finished){this.Line("if(終わった){ this."+this.Later(Finished,"時間軸_"+Name+"_Finished")+"(); }");}
            }
            this.Close();
        }
        this.Close();
        this.Open("internal override 時間軸 時間軸を読む(string 名)");
        foreach(var Item in this.Code.TimeLines){this.Line("if(名=="+Names.Quote(Item.Name)+"){ return this."+Names.Identifier(Item.Name)+"; }");}
        this.Line("return base.時間軸を読む(名);");
        this.Close();
        this.Open("internal override void 時間軸を書く(string 名,時間軸 値)");
        foreach(var Item in this.Code.TimeLines){this.Line("if(名=="+Names.Quote(Item.Name)+"){ this."+Names.Identifier(Item.Name)+"=値; }");}
        this.Line("base.時間軸を書く(名,値);");
        this.Close();
    }
    private string Later(GraphPin Next,string Name){
        if(!this.Continuations.Exists(Item=>Item.Name==Name)){this.Continuations.Add((Name,Next));}
        return Name;
    }
}
