using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Code;
/// <summary>状態木（StateTree）と、場所を選ぶ問い（EnvQuery）を、C# の表に直す。</summary>
internal sealed partial class StateTrees(Names Names,Dictionary<string,BlueprintCode> All,Action<string> Miss){
    [GeneratedRegex(@"^-?\d+$")]private static partial Regex Whole();
    [GeneratedRegex(@"^-?\d+\.\d+$")]private static partial Regex Decimal();
    [GeneratedRegex(@"^\(X=[-\d.]+,Y=[-\d.]+,Z=[-\d.]+\)$")]private static partial Regex Triple();
    [GeneratedRegex(@"^\(B=\d+,G=\d+,R=\d+,A=\d+\)$")]private static partial Regex Bytes();
    [GeneratedRegex(@"^(Tasks|EnterConditions|Conditions|Transitions|Children|SubTrees|Evaluators|GlobalTasks)\((\d+)\)$")]private static partial Regex Row();
    private readonly SortedDictionary<string,UnrealObject> Trees=new(StringComparer.Ordinal);
    private readonly SortedDictionary<string,UnrealObject> Queries=new(StringComparer.Ordinal);
    /// <summary>関数でつないであるが、いつも同じ値になる項目。節の番号から。</summary>
    private readonly Dictionary<string,(string Name,string Value)[]> Fixed=new(StringComparer.Ordinal);
    /// <summary>部品ごとに変えた引数。鍵から、C# の値の並びへ。</summary>
    private readonly SortedDictionary<string,string> Values=new(StringComparer.Ordinal);
    internal void Add(string Package,string File_)=>this.Trees[Package]=UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0];
    internal void AddQuery(string Package,string File_)=>this.Queries[Package]=UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0];
    /// <summary>状態木を動かす部品。場所を持たないので、物の根に付ける。</summary>
    internal JsonObject ComponentOf(string Owner,Part Part){
        var Result=new JsonObject{["名前"]=Part.Name,["自動"]=UnrealText.Bool(Part.Value("bStartLogicAutomatically"),true)};
        var Used=UnrealText.Struct(Part.Value("StateTreeRef"));
        if(UnrealText.Reference(Used.GetValueOrDefault("StateTree")) is {} Tree){Result["木"]=Source.Package(Tree);}
        // 変えた印の無い値は、木を選び直す前の残り。
        if(Used.ContainsKey("PropertyOverrides")&&this.Bag(Used.GetValueOrDefault("Parameters")) is {Length:>0} Written){
            Result["値"]=Owner+":"+Part.Name;
            this.Values[Owner+":"+Part.Name]=Written;
        }
        return Result;
    }
    internal void Write(StringBuilder Text){
        Text.Append("internal static class 状態木の表{\n    internal static readonly Dictionary<string,木の形> 全部=new(StringComparer.Ordinal){\n");
        foreach(var (Package,Root) in this.Trees){
            if(Root.Children.Find(static Item=>Item.Name.StartsWith("StateTreeEditorData",StringComparison.Ordinal)) is {} Data){Text.Append("        [").Append(Names.Quote(Package)).Append("]=").Append(this.Tree(Data)).Append(",\n");}
        }
        Text.Append("    };\n    internal static readonly Dictionary<string,(string 名,object? 値)[]> 値=new(StringComparer.Ordinal){\n");
        foreach(var (Key,Written) in this.Values){Text.Append("        [").Append(Names.Quote(Key)).Append("]=[").Append(Written).Append("],\n");}
        Text.Append("    };\n    internal static readonly Dictionary<string,問い> 問い=new(StringComparer.Ordinal){\n");
        foreach(var (Package,Root) in this.Queries){Text.Append("        [").Append(Names.Quote(Package)).Append("]=").Append(this.Query(Root)).Append(",\n");}
        Text.Append("    };\n}\n");
    }
    private static IEnumerable<string> Rows(UnrealObject Item,string Name)=>Item.Properties.Select(Entry=>(Match:Row().Match(Entry.Key),Entry.Value)).Where(Entry=>Entry.Match.Success&&Entry.Match.Groups[1].Value==Name)
        .OrderBy(static Entry=>int.Parse(Entry.Match.Groups[2].Value,CultureInfo.InvariantCulture)).Select(static Entry=>Entry.Value);
    /// <summary><c>"/Script/A.B'ST_X:Data_0.State_1'"</c> の <c>State_1</c>。</summary>
    private static string Last(string Reference){
        var Path=UnrealText.Reference(Reference)??"";
        return Path[(Path.LastIndexOfAny(['.',':'])+1)..];
    }
    private static string Plain(string? Text)=>UnrealText.Unquote(Text??"");
    private string Tree(UnrealObject Data){
        var Schema=Data.Children.SelectMany(static Item=>Item.Properties).Where(static Item=>Item.Key.StartsWith("ContextDataDescs(",StringComparison.Ordinal)).Select(static Item=>UnrealText.Struct(Item.Value)).ToArray();
        // 始めの書き方では番号を省くので、UE が決めている番号を使う。
        const string Actor="1D971B0028884FDEB543680236984FD5";
        const string Controller="EDB3CD9795F94E0ABD15207B98645CDC";
        var States=new List<(UnrealObject Item,int Parent)>();
        void Walk(string Reference,int Parent){
            var Name=Last(Reference);
            if(Data.Children.Find(Item=>Item.Name==Name) is not {} State||States.Exists(Item=>Item.Item==State)){return;}
            var Index=States.Count;
            States.Add((State,Parent));
            foreach(var Child in Rows(State,"Children")){Walk(Child,Index);}
        }
        foreach(var Item in Rows(Data,"SubTrees")){Walk(Item,-1);}
        var Links=new List<(string From,string[] Path,string To,string[] Target)>();
        foreach(var Item in UnrealText.Struct(UnrealText.Struct(Data.Get("EditorBindings")).GetValueOrDefault("PropertyBindings")).Values){
            var Link=UnrealText.Struct(Item);
            var (From,Path)=Side(Link.GetValueOrDefault("SourcePropertyPath"));
            var (To,Target)=Side(Link.GetValueOrDefault("TargetPropertyPath"));
            if(Target.Length==0){continue;}
            var (Function,_)=Typed(UnrealText.Struct(Link.GetValueOrDefault("PropertyFunctionNode")).GetValueOrDefault("Node"));
            if(Function=="StateTreeMakeIntervalPropertyFunction"&&Path is ["Result",var End]){
                // 2 つの数を並べるだけの関数なので、つながず、その数を書く。
                var (_,Given)=Typed(UnrealText.Struct(Link["PropertyFunctionNode"]).GetValueOrDefault("Instance"));
                this.Fixed[To]=[.. this.Fixed.GetValueOrDefault(To,[]),(Target[^1],Given.GetValueOrDefault(End,"0.0"))];
                continue;
            }
            if(Function.Length>0){Miss(T("状態木の、値を作る関数：","State Tree function that produces values: ","Función de State Tree que genera valores: ","状态树中生成值的函数：","스테이트 트리의 값을 만드는 함수: ")+Function);}
            Links.Add((From,Path,To,Target));
        }
        var Text=new StringBuilder("new(){ 引数の番号=").Append(Names.Quote(Data.Get("RootParametersGuid")??"")).Append(",持ち主の番号=").Append(Names.Quote(Actor)).Append(",操り手の番号=").Append(Names.Quote(Controller));
        Text.Append(",引数=[").Append(this.Bag(Data.Get("RootParameterPropertyBag"))).Append(']');
        string Nodes(IEnumerable<string> Items,UnrealObject Holder)=>"["+string.Join(",",Items.Select(Item=>this.Node(Item,Holder,Links,Actor,Controller)).Where(static Item=>Item.Length>0))+"]";
        Text.Append(",評価=").Append(Nodes(Rows(Data,"Evaluators"),Data)).Append(",全体=").Append(Nodes(Rows(Data,"GlobalTasks"),Data));
        if(Data.Get("GlobalTasksCompletion")=="All"){Text.Append(",全体を全部=true");}
        Text.Append(",状態=[\n");
        foreach(var (Item,Parent) in States){
            Text.Append("            new(").Append(Names.Quote(Item.Get("ID")??"")).Append(',').Append(Names.Quote(Plain(Item.Get("Name")))).Append(',').Append(Parent.ToString(CultureInfo.InvariantCulture)).Append("){ ");
            if(Item.Get("Type") is {} Kind&&Kind is not("State" or "Group")){Miss(T("状態木の状態：","State Tree state: ","Estado de State Tree: ","状态树的状态：","스테이트 트리의 상태: ")+Kind);}
            if(Item.Get("SelectionBehavior") is {} Behavior){Text.Append("選び方=").Append(Names.Quote(Behavior)).Append(',');}
            if(!UnrealText.Bool(Item.Get("bEnabled"),true)){Text.Append("使う=false,");}
            if(Item.Get("TasksCompletion")=="All"){Text.Append("全部=true,");}
            if(!UnrealText.Bool(Item.Get("bCheckPrerequisitesWhenActivatingChildDirectly"),true)){Text.Append("親を確かめる=false,");}
            // 合図を待つ印が無くても、名前があれば待つ。
            if(Tag(Item.Get("RequiredEventToEnter")) is {Length:>0} Event){Text.Append("合図=").Append(Names.Quote(Event)).Append(',');}
            var Tasks=Rows(Item,"Tasks");
            if(Item.Get("SingleTask") is {} Single&&Single.Contains("Node=/",StringComparison.Ordinal)){Tasks=Tasks.Append(Single);}
            Text.Append("条件=").Append(Nodes(Rows(Item,"EnterConditions"),Item)).Append(",作業=").Append(Nodes(Tasks,Item)).Append(",移り=[");
            foreach(var Transition in Rows(Item,"Transitions")){Text.Append(this.Transition(Transition,Item,Nodes));}
            Text.Append("] },\n");
        }
        static string Names_(string[] Path)=>"["+string.Join(",",Path.Select(Names.Quote))+"]";
        return Text.Append("        ],つなぎ=[").Append(string.Join(",",Links.Select(static Link=>"new("+Names.Quote(Link.From)+","+Names_(Link.Path)+","+Names.Quote(Link.To)+","+Names_(Link.Target)+")"))).Append("] }").ToString();
    }
    private static (string Id,string[] Path) Side(string? Text){
        var Values=UnrealText.Struct(Text);
        return (Values.GetValueOrDefault("StructID",""),[.. UnrealText.Struct(Values.GetValueOrDefault("Segments")).Values.Select(static Item=>Names.Identifier(Plain(UnrealText.Struct(Item).GetValueOrDefault("Name"))))]);
    }
    private static string Tag(string? Event)=>Plain(UnrealText.Struct(UnrealText.Struct(Event).GetValueOrDefault("Tag")).GetValueOrDefault("TagName"));
    private string Transition(string Text,UnrealObject Holder,Func<IEnumerable<string>,UnrealObject,string> Nodes){
        var Values=UnrealText.Struct(Text);
        if(!UnrealText.Bool(Values.GetValueOrDefault("bTransitionEnabled"),true)){return "";}
        if(UnrealText.Bool(Values.GetValueOrDefault("bDelayTransition"),false)){Miss(T("状態木の、待ってから移る移り","State Tree: delayed transition","State Tree: transición con espera","状态树：延迟过渡","스테이트 트리: 기다린 뒤 옮기는 전환"));}
        var State=UnrealText.Struct(Values.GetValueOrDefault("State"));
        var Force=Values.GetValueOrDefault("Priority") switch{"Low"=>1,"Medium"=>3,"High"=>4,"Critical"=>5,_=>2};
        return "new("+Names.Quote(Values.GetValueOrDefault("ID",""))+","+Names.Quote(Values.GetValueOrDefault("Trigger","OnStateCompleted"))+","+Names.Quote(State.GetValueOrDefault("LinkType","None"))+","+Names.Quote(State.GetValueOrDefault("ID",""))
            +"){ 合図="+Names.Quote(Tag(Values.GetValueOrDefault("RequiredEvent")))+",強さ="+Force.ToString(CultureInfo.InvariantCulture)+",条件="+Nodes(UnrealText.Struct(Values.GetValueOrDefault("Conditions")).Values,Holder)+" },";
    }
    /// <summary><c>/Script/Module.Name(…)</c> を、名前と値に分ける。</summary>
    private static (string Name,Dictionary<string,string> Values) Typed(string? Text){
        if(Text is null||!Text.Contains('(')){return ("",[]);}
        var Open=Text.IndexOf('(');
        return (Text[(Text.LastIndexOf('.',Open)+1)..Open],UnrealText.Struct(Text[Open..]));
    }
    private string Node(string Text,UnrealObject Holder,List<(string From,string[] Path,string To,string[] Target)> Links,string Actor,string Controller){
        var Values=UnrealText.Struct(Text);
        var (Kind,Own)=Typed(Values.GetValueOrDefault("Node"));
        var Id=Values.GetValueOrDefault("ID","");
        if(!UnrealText.Bool(Own.GetValueOrDefault("bTaskEnabled"),true)){return "";}
        if(Values.GetValueOrDefault("ExpressionIndent","0")!="0"){Miss(T("状態木の、かっこのある条件","State Tree: condition with parentheses","State Tree: condición con paréntesis","状态树：带括号的条件","스테이트 트리: 괄호가 있는 조건"));}
        var Rows=new List<string>();
        string Name;
        if((Own.GetValueOrDefault("TaskClass")??Own.GetValueOrDefault("EvaluatorClass")??Own.GetValueOrDefault("ConditionClass")) is {} Class&&UnrealText.Reference(Class) is {} Path){
            Name=Path;
            if(!All.TryGetValue(Source.Package(Path),out var Code)){
                Miss(T("状態木の節：","State Tree node: ","Nodo de State Tree: ","状态树节点：","스테이트 트리의 노드: ")+Path);
                return "";
            }
            if(Holder.Children.Find(Item=>Item.Name==Last(Values.GetValueOrDefault("InstanceObject",""))) is {} Written){
                foreach(var (Key,Value) in Written.Properties){
                    if(Code.FindVariable(Key) is not {} Known||Names.Type(Known.Variable.Type)==Names.Unknown){continue;}
                    Rows.Add("("+Names.Quote(Known.Variable.Name)+","+Names.Literal(Known.Variable.Type,Value)+")");
                }
            }
            // 「文脈」の変数は、つながなくても、持ち主か操り手が入る。
            foreach(var Variable in Code.Chain().SelectMany(static Item=>Item.Variables).Where(static Item=>Item.Context)){
                if(Links.Exists(Item=>Item.To==Id&&Item.Target[0]==Variable.Name)){continue;}
                var From=Actor;
                if(Variable.Type.Object.Contains("Controller",StringComparison.Ordinal)){From=Controller;}
                Links.Add((From,[],Id,[Variable.Name]));
            }
        }else{
            Name=Kind.Replace("StateTree","",StringComparison.Ordinal);
            if(Name=="RunParallelTask"){Name="RunParallelStateTreeTask";}
            var (_,Given)=Typed(Values.GetValueOrDefault("Instance"));
            foreach(var (Member,Value) in this.Fixed.GetValueOrDefault(Id,[])){Given[Member]=Value;}
            foreach(var (Key,Value) in Own.Where(static Item=>Item.Key is "Text" or "TextColor" or "Offset" or "Operator" or "bInvert").Concat(Given)){Rows.Add("("+Names.Quote(Key)+","+this.Guess(Value)+")");}
            if(Own.TryGetValue("AllowedAnnotationTags",out var Allowed)){Rows.Add("(\"AllowedAnnotationTags\",new 車線の選び"+Crowds.Filter(Allowed)[3..]+")");}
        }
        var Result="new("+Names.Quote(Id)+","+Names.Quote(Name)+string.Concat(Rows.Select(static Item=>","+Item))+")";
        var Marks=new List<string>();
        if(!UnrealText.Bool(Own.GetValueOrDefault("bConsideredForCompletion"),true)){Marks.Add("数える=false");}
        if(Values.GetValueOrDefault("ExpressionOperand")=="Or"){Marks.Add("または=true");}
        if(Marks.Count>0){Result+="{ "+string.Join(",",Marks)+" }";}
        return Result;
    }
    /// <summary>引数の入れ物（PropertyBag）の中身を、名前と値の並びにする。</summary>
    private string Bag(string? Text){
        var (_,Values)=Typed(UnrealText.Struct(Text).GetValueOrDefault("Value"));
        return string.Join(",",Values.Select(Item=>"("+Names.Quote(Names.Identifier(Item.Key))+","+this.Guess(Item.Value)+")"));
    }
    /// <summary>型が書いていない値を、文字の形から C# にする。</summary>
    private string Guess(string Text){
        if(Text is "True" or "False"){return Text.ToLowerInvariant();}
        if(Whole().IsMatch(Text)){return Text;}
        if(Decimal().IsMatch(Text)){return Names.Number(UnrealText.Number(Text,0));}
        if(Triple().IsMatch(Text)){return Names.Literal(new("struct","/Script/CoreUObject.Vector"),Text);}
        if(Bytes().IsMatch(Text)){
            var Color=UnrealText.Struct(Text);
            return "new LinearColor("+string.Join(",",new[]{"R","G","B","A"}.Select(Name=>Names.Number(Math.Round(UnrealText.Number(Color[Name],0)/255,4))))+")";
        }
        if(Text.StartsWith("(StateTree=",StringComparison.Ordinal)){
            var Used=UnrealText.Struct(Text);
            var Written="";
            if(Used.ContainsKey("PropertyOverrides")&&this.Bag(Used.GetValueOrDefault("Parameters")) is {Length:>0} Given){Written=","+Given;}
            return "new 木の参照("+Names.Quote(Source.Package(UnrealText.Reference(Used["StateTree"])??""))+Written+")";
        }
        if(Text.StartsWith("\"/",StringComparison.Ordinal)){return Names.Literal(new("object"),Text);}
        if(Text.StartsWith('"')||Text.StartsWith("NSLOCTEXT",StringComparison.Ordinal)){return Names.Quote(Graph.LocalizedText(Text));}
        if(Text.Length==0||Text=="None"||Text[0]=='('){return "null";}
        return Names.Quote(Names.Enum(Text));
    }
    private string Query(UnrealObject Root){
        static double Default(UnrealObject? Item,string Name,double Fallback)=>UnrealText.Number(UnrealText.Struct(Item?.Get(Name)).GetValueOrDefault("DefaultValue"),Fallback);
        UnrealObject? One(string Start)=>Root.All().FirstOrDefault(Item=>Item.Name.StartsWith(Start,StringComparison.Ordinal)&&Item.Properties.Count>0);
        var Grid=One("EnvQueryGenerator_SimpleGrid");
        if(Grid is null){Miss(T("場所を選ぶ問いの、点の並べ方","Location query: point layout","Consulta de ubicación: disposición de puntos","位置查询：点的排列方式","위치 선택 쿼리: 점 배치 방식"));}
        var Test=One("EnvQueryTest_Distance");
        foreach(var Other in Root.All().Where(static Item=>Item.Name.StartsWith("EnvQueryTest_",StringComparison.Ordinal)&&!Item.Name.StartsWith("EnvQueryTest_Distance",StringComparison.Ordinal))){Miss(T("場所を選ぶ問いの試し：","Location query test: ","Prueba de la consulta de ubicación: ","位置查询的测试：","위치 선택 쿼리의 테스트: ")+Other.Name);}
        return "new("+Names.Number(Default(Grid,"GridSize",500))+","+Names.Number(Default(Grid,"SpaceBetween",100))+","+Names.Quote(UnrealText.Reference(Test?.Get("DistanceTo"))??"")+","+Names.Number(Default(Test,"FloatValueMin",0))
            +","+Names.Number(UnrealText.Number(UnrealText.Struct(Grid?.Get("ProjectionData")).GetValueOrDefault("PostProjectionVerticalOffset"),0))+")";
    }
}
