using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

/// <summary>
/// C# の文字から、グラフを読む。型は調べず、書き方だけを見るので、書きかけのコードでも読める。
/// 型の間違いは、コンパイラーの知らせを <see cref="BehaviorGraphEditing.ShowDiagnostics"/> で重ねる。
/// </summary>
internal sealed class BehaviorGraphSyntax{
    internal readonly string Text;
    internal readonly CompilationUnitSyntax Root;
    internal readonly IReadOnlyList<BehaviorGraphPart> Graphs;
    private BehaviorGraphSyntax(string Text,CompilationUnitSyntax Root,IReadOnlyList<BehaviorGraphPart> Graphs)=>(this.Text,this.Root,this.Graphs)=(Text,Root,Graphs);

    internal static BehaviorGraphSyntax Read(string Text){
        var Root=(CompilationUnitSyntax)CSharpSyntaxTree.ParseText(Text).GetRoot();
        List<BehaviorGraphPart> Graphs=[];
        // 同じファイルに分けて書いた partial は、1 つのグラフとして読む。
        foreach(var Group in Root.DescendantNodes(static Node=>Node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax)
            .OfType<StructDeclarationSyntax>().GroupBy(FullNameOf,StringComparer.Ordinal)){
            if(Group.Any(IsGraph)){Graphs.Add(new([..Group],Group.Key));}
        }
        return new(Text,Root,Graphs);
    }
    internal BehaviorGraphPart Graph(string FullName)=>this.Graphs.FirstOrDefault(Graph=>Graph.FullName==FullName)
        ??throw new InvalidOperationException(T($"グラフ「{FullName}」が、このファイルにありません。",$"The graph “{FullName}” is not in this file.",$"El grafo «{FullName}» no está en este archivo.",$"此文件中没有图“{FullName}”。",$"이 파일에 그래프 ‘{FullName}’이(가) 없습니다."));

    internal static bool IsGraph(StructDeclarationSyntax Type)=>HasBase(Type,"IBehaviorGraph");
    internal static bool HasBase(StructDeclarationSyntax Type,string Name)=>Type.BaseList?.Types.Any(Base=>LastName(Base.Type)==Name)==true;
    internal static string FullNameOf(StructDeclarationSyntax Type)=>string.Join('.',Type.Ancestors().Select(static Node=>Node switch{
        BaseNamespaceDeclarationSyntax Space=>Space.Name.ToString(),
        TypeDeclarationSyntax Outer=>Outer.Identifier.ValueText,
        _=>null,
    }).OfType<string>().Reverse().Append(Type.Identifier.ValueText));
    /// <summary><c>甲.乙</c> の乙。型でなければ null。</summary>
    internal static string? LastName(ExpressionSyntax? Type)=>Type switch{
        SimpleNameSyntax Simple=>Simple.Identifier.ValueText,
        QualifiedNameSyntax Qualified=>Qualified.Right.Identifier.ValueText,
        AliasQualifiedNameSyntax Alias=>Alias.Name.Identifier.ValueText,
        MemberAccessExpressionSyntax Access=>Access.Name.Identifier.ValueText,
        _=>null,
    };
}

/// <summary>グラフ 1 つの宣言。</summary>
internal sealed class BehaviorGraphPart{
    internal readonly StructDeclarationSyntax[] Types;
    internal readonly string FullName;
    internal readonly List<BehaviorNodePart> Nodes=[];
    private readonly List<BehaviorPartView> Parts=[];
    internal BehaviorGraphPart(StructDeclarationSyntax[] Types,string FullName){
        (this.Types,this.FullName)=(Types,FullName);
        foreach(var Property in Types.SelectMany(static Type=>Type.Members).OfType<PropertyDeclarationSyntax>()){
            if(BehaviorGraphSyntax.LastName(Property.Type)=="BehaviorNode"){this.Nodes.Add(new(Property));}
            else if(PartOf(Property) is {} Part){this.Parts.Add(Part);}
        }
    }
    internal string Name=>this.Types[0].Identifier.ValueText;
    internal BehaviorNodePart Node(string Name)=>this.Nodes.FirstOrDefault(Node=>Node.Name==Name)
        ??throw new InvalidOperationException(T($"ノード「{Name}」がありません。",$"There is no node “{Name}”.",$"No existe el nodo «{Name}».",$"没有节点“{Name}”。",$"노드 ‘{Name}’이(가) 없습니다."));
    /// <summary>グラフの中で、もう使っている名前か。</summary>
    internal bool HasMember(string Name)=>Name==this.Name||this.Types.SelectMany(static Type=>Type.Members).Any(Member=>Member switch{
        PropertyDeclarationSyntax Property=>Property.Identifier.ValueText==Name,
        MethodDeclarationSyntax Method=>Method.Identifier.ValueText==Name,
        BaseTypeDeclarationSyntax Type=>Type.Identifier.ValueText==Name,
        BaseFieldDeclarationSyntax Field=>Field.Declaration.Variables.Any(Variable=>Variable.Identifier.ValueText==Name),
        _=>false,
    });

    private static BehaviorPartView? PartOf(PropertyDeclarationSyntax Property){
        if(Property.Type is not RefTypeSyntax Type){return null;}
        var Value=Property.ExpressionBody?.Expression;
        if(Value is RefExpressionSyntax Reference){Value=Reference.Expression;}
        return Value is InvocationExpressionSyntax Call&&BehaviorGraphSyntax.LastName(Call.Expression) is {} Word and ("Read" or "Write")
            ?new(Property.Identifier.ValueText,Type.Type.ToString(),Word=="Write"):null;
    }

    internal BehaviorGraphView View(){
        List<BehaviorProblem> Problems=[];
        var First=this.Types[0];
        if(this.Types.Any(static Type=>!Type.Modifiers.Any(SyntaxKind.PartialKeyword))){Problems.Add(new(T($"「{this.Name}」に partial を付けてください。",$"Add partial to “{this.Name}”.",$"Añade partial a «{this.Name}».",$"请给“{this.Name}”加上 partial。",$"‘{this.Name}’에 partial을 붙이세요.")));}
        if(First.Parent is TypeDeclarationSyntax||First.TypeParameterList is not null){Problems.Add(new(T("グラフは、名前空間に直接書いた、型引数の無い struct にしてください。","A graph must be a non-generic struct declared directly in a namespace.","El grafo debe ser un struct sin parámetros de tipo, declarado directamente en un espacio de nombres.","图必须是直接写在命名空间中、没有类型参数的 struct。","그래프는 네임스페이스에 직접 작성한 타입 인수 없는 struct여야 합니다.")));}
        if(!this.Nodes.Any(static Node=>Node.Name==BehaviorGraphView.RootName)){Problems.Add(new(T($"始まりのノード「{BehaviorGraphView.RootName}」がありません。",$"The root node “{BehaviorGraphView.RootName}” is missing.",$"Falta el nodo inicial «{BehaviorGraphView.RootName}».",$"缺少起点节点“{BehaviorGraphView.RootName}”。",$"시작 노드 ‘{BehaviorGraphView.RootName}’이(가) 없습니다.")));}
        var Reasons=this.Nodes.Select(static Node=>Node.Problems()).ToArray();
        this.CheckLinks(Reasons);
        this.CheckNames(Reasons);
        return new(this.Name,this.FullName,[..this.Nodes.Select((Node,Index)=>Node.View(Reasons[Index]))],this.Parts,Problems);
    }
    private void CheckLinks(List<BehaviorProblem>[] Reasons){
        Dictionary<string,int> ByName=new(StringComparer.Ordinal);
        for(var Index=0;Index<this.Nodes.Count;Index++){ByName.TryAdd(this.Nodes[Index].Name,Index);}
        var Parents=new int[this.Nodes.Count];
        Array.Fill(Parents,-1);
        for(var Index=0;Index<this.Nodes.Count;Index++){
            foreach(var Name in this.Nodes[Index].ChildNames){
                if(!ByName.TryGetValue(Name,out var Child)){Reasons[Index].Add(new(T($"つないだノード「{Name}」が、このファイルにありません。",$"The connected node “{Name}” is not in this file.",$"El nodo conectado «{Name}» no está en este archivo.",$"所连接的节点“{Name}”不在此文件中。",$"연결한 노드 ‘{Name}’이(가) 이 파일에 없습니다.")));}
                else if(Name==BehaviorGraphView.RootName){Reasons[Index].Add(new(T($"始まりの「{Name}」は、ほかのノードの子にできません。",$"The root “{Name}” cannot be a child of another node.",$"El nodo inicial «{Name}» no puede ser hijo de otro.",$"起点“{Name}”不能作为其他节点的子节点。",$"시작 ‘{Name}’은(는) 다른 노드의 자식이 될 수 없습니다.")));}
                else if(Parents[Child]>=0){Reasons[Index].Add(new(T($"「{Name}」は、もう「{this.Nodes[Parents[Child]].Name}」につないであります。親は 1 つだけです。",$"“{Name}” is already connected to “{this.Nodes[Parents[Child]].Name}”. A node has only one parent.",$"«{Name}» ya está conectado a «{this.Nodes[Parents[Child]].Name}». Solo puede tener un padre.",$"“{Name}”已经连接到“{this.Nodes[Parents[Child]].Name}”。父节点只能有一个。",$"‘{Name}’은(는) 이미 ‘{this.Nodes[Parents[Child]].Name}’에 연결되어 있습니다. 부모는 하나뿐입니다.")));}
                else{Parents[Child]=Index;}
            }
        }
        for(var Index=0;Index<this.Nodes.Count;Index++){
            var Current=Parents[Index];
            for(var Steps=0;Current>=0&&Current!=Index&&Steps<this.Nodes.Count;Steps++){Current=Parents[Current];}
            if(Current==Index){Reasons[Index].Add(new(T("線が輪になっています。繰り返す時は Repeat を使います。","The links form a loop. Use Repeat to repeat.","Las conexiones forman un ciclo. Usa Repeat para repetir.","连线形成了环。要重复时请用 Repeat。","선이 고리를 이룹니다. 반복할 때는 Repeat를 쓰세요.")));}
            else if(Parents[Index]<0&&this.Nodes[Index].Name!=BehaviorGraphView.RootName){Reasons[Index].Add(new(T("どこにもつないでいないので、行いません。","Not connected anywhere, so it will not run.","No está conectado a nada, así que no se ejecuta.","没有连接到任何节点，不会执行。","어디에도 연결되어 있지 않아 실행하지 않습니다."),IsWarning:true));}
        }
    }
    private void CheckNames(List<BehaviorProblem>[] Reasons){
        var Names=this.Nodes.GroupBy(static Node=>Node.Name,StringComparer.Ordinal).ToDictionary(static Group=>Group.Key,static Group=>Group.Count(),StringComparer.Ordinal);
        HashSet<string> Former=new(StringComparer.Ordinal);
        for(var Index=0;Index<this.Nodes.Count;Index++){
            var Node=this.Nodes[Index];
            if(Names[Node.Name]>1){Reasons[Index].Add(new(T($"「{Node.Name}」という名前が 2 つ以上あります。",$"The name “{Node.Name}” appears more than once.",$"El nombre «{Node.Name}» aparece más de una vez.",$"名称“{Node.Name}”有 2 个以上。",$"‘{Node.Name}’ 이름이 2개 이상 있습니다.")));}
            foreach(var Name in Node.FormerNames){
                if(Names.ContainsKey(Name)){Reasons[Index].Add(new(T($"前の名前「{Name}」は、今あるノードの名前です。",$"The former name “{Name}” is the name of an existing node.",$"El nombre anterior «{Name}» es el de un nodo actual.",$"以前的名称“{Name}”是现有节点的名称。",$"이전 이름 ‘{Name}’은(는) 지금 있는 노드의 이름입니다.")));}
                else if(!Former.Add(Name)){Reasons[Index].Add(new(T($"前の名前「{Name}」が、2 か所にあります。",$"The former name “{Name}” appears in two places.",$"El nombre anterior «{Name}» está en dos sitios.",$"以前的名称“{Name}”出现在 2 处。",$"이전 이름 ‘{Name}’이(가) 두 곳에 있습니다.")));}
            }
        }
    }
}

/// <summary>ノード 1 つの宣言。</summary>
internal sealed class BehaviorNodePart{
    internal readonly PropertyDeclarationSyntax Property;
    /// <summary><c>Sequence(…)</c> の部分。読めなければ null。</summary>
    internal readonly InvocationExpressionSyntax? Call;
    internal readonly InvocationExpressionSyntax? When;
    internal readonly BehaviorNodeShape? Shape;
    internal readonly IReadOnlyList<string> FormerNames;
    /// <summary>子を書いた引数。</summary>
    internal readonly IReadOnlyList<ArgumentSyntax> ChildArguments=[];
    private readonly bool TwoConditions;
    internal string Name=>this.Property.Identifier.ValueText;

    internal BehaviorNodePart(PropertyDeclarationSyntax Property){
        this.Property=Property;
        this.FormerNames=[..FormerAttributes(Property).Select(static Item=>Item.Name)];
        var Inner=Property.ExpressionBody?.Expression;
        if(Inner is InvocationExpressionSyntax{Expression:MemberAccessExpressionSyntax{Name.Identifier.ValueText:"When"} Access} Outer){
            this.When=Outer;
            Inner=Access.Expression;
            this.TwoConditions=Inner is InvocationExpressionSyntax{Expression:MemberAccessExpressionSyntax{Name.Identifier.ValueText:"When"}};
        }
        if(this.TwoConditions||Inner is not InvocationExpressionSyntax Found||BehaviorNodeShape.Of(BehaviorGraphSyntax.LastName(Found.Expression)??"") is not {} Kind){return;}
        (this.Call,this.Shape)=(Found,Kind);
        this.ChildArguments=this.ReadChildren();
    }
    internal static IEnumerable<(AttributeSyntax Attribute,string Name)> FormerAttributes(PropertyDeclarationSyntax Property)=>
        from List in Property.AttributeLists from Attribute in List.Attributes
        where BehaviorGraphSyntax.LastName(Attribute.Name) is "FormerName" or "FormerNameAttribute"
        let Value=(Attribute.ArgumentList?.Arguments.FirstOrDefault()?.Expression as LiteralExpressionSyntax)?.Token.Value as string
        where Value is not null select (Attribute,Value);

    private SeparatedSyntaxList<ArgumentSyntax> Arguments=>this.Call!.ArgumentList.Arguments;
    /// <summary>引数の並び。C# の宣言の順。</summary>
    internal IReadOnlyList<string> ParameterNames=>this.Shape!.Word switch{
        "Parallel" when!this.HasCounts=>["Children"],
        _=>OrderOf(this.Shape),
    };
    private static IReadOnlyList<string> OrderOf(BehaviorNodeShape Shape)=>Shape.Children switch{
        BehaviorChildren.One=>["Child",..Shape.Values.Select(static Value=>Value.Key)],
        BehaviorChildren.Many=>[..Shape.Values.Select(static Value=>Value.Key),"Children"],
        _=>Shape.Word is "Do"?[BehaviorNodeShape.StartKey]:Shape.Word is "Graph"?[]:[..Shape.Values.Select(static Value=>Value.Key)],
    };
    /// <summary><c>Parallel</c> の、終わる数を書いてあるか。子は名前 1 つだけなので、書き方で見分けられる。</summary>
    internal bool HasCounts=>this.Shape?.Word=="Parallel"&&this.Arguments.FirstOrDefault() is {} First
        &&(First.NameColon?.Name.Identifier.ValueText is "Success" or "Failure"||First.Expression is MemberAccessExpressionSyntax or IdentifierNameSyntax{Identifier.ValueText:"All" or "Any"});
    /// <summary>引数が、どの引数への物か。多すぎれば空。</summary>
    internal string ParameterOf(ArgumentSyntax Argument){
        if(Argument.NameColon is {} Colon){return Colon.Name.Identifier.ValueText;}
        var Names=this.ParameterNames;
        var Index=this.Arguments.IndexOf(Argument);
        return Index<Names.Count?Names[Index]:Names is [..,"Children"]?"Children":"";
    }
    internal ArgumentSyntax? Argument(string Parameter)=>this.Call is null?null:this.Arguments.FirstOrDefault(Argument=>this.ParameterOf(Argument)==Parameter);
    internal ArgumentSyntax? WhenArgument(string Parameter)=>WhenArgumentOf(this.When,Parameter);
    private static ArgumentSyntax? WhenArgumentOf(InvocationExpressionSyntax? When,string Parameter)=>When?.ArgumentList.Arguments
        .Where((Argument,Index)=>(Argument.NameColon?.Name.Identifier.ValueText??(Index==0?"Condition":Index==1?"Abort":""))==Parameter).FirstOrDefault();
    private IReadOnlyList<ArgumentSyntax> ReadChildren()=>this.Shape!.Children==BehaviorChildren.None?[]
        :[..this.Arguments.Where(Argument=>this.ParameterOf(Argument) is "Child" or "Children")];
    internal IEnumerable<string> ChildNames=>this.ChildArguments.Select(static Argument=>Argument.Expression).OfType<IdentifierNameSyntax>().Select(static Name=>Name.Identifier.ValueText);

    /// <summary><c>Do</c> と <c>Graph</c> の、かっこの前の型。</summary>
    internal TypeSyntax? TypeArgument=>(this.Call?.Expression switch{
        GenericNameSyntax Name=>Name,
        MemberAccessExpressionSyntax{Name:GenericNameSyntax Name}=>Name,
        _=>null,
    })?.TypeArgumentList.Arguments.FirstOrDefault();
    /// <summary><c>Do(new 歩く{…})</c> の型。</summary>
    internal TypeSyntax? StartType=>(this.Argument(BehaviorNodeShape.StartKey)?.Expression as ObjectCreationExpressionSyntax)?.Type;

    /// <summary>設定の、今の文字。書いていなければ空。</summary>
    internal string ValueOf(string Key)=>Key switch{
        BehaviorNodeShape.WhenKey=>this.WhenArgument("Condition")?.Expression.ToString(),
        BehaviorNodeShape.AbortKey=>this.WhenArgument("Abort")?.Expression.ToString(),
        BehaviorNodeShape.ActionKey=>(this.TypeArgument??this.StartType)?.ToString(),
        BehaviorNodeShape.GraphKey=>this.TypeArgument?.ToString(),
        _=>this.Argument(Key)?.Expression.ToString(),
    }??"";

    internal List<BehaviorProblem> Problems(){
        List<BehaviorProblem> Found=[..this.Property.GetDiagnostics().Where(static Item=>Item.Severity==DiagnosticSeverity.Error)
            .Select(static Item=>new BehaviorProblem(T("C# の書き方が間違っています。","C# syntax error. ","Error de sintaxis de C#. ","C# 写法有误。","C# 문법이 잘못되었습니다. ")+Item.GetMessage()))];
        if(Found.Count>0){return Found;}
        if(this.Property.ExpressionBody is null||!this.Property.Modifiers.Any(SyntaxKind.StaticKeyword)){
            Found.Add(new(T($"ノードは「static BehaviorNode {this.Name}=>…;」の形で書いてください。",$"Write a node in the form “static BehaviorNode {this.Name}=>…;”.",$"Escribe el nodo con la forma «static BehaviorNode {this.Name}=>…;».",$"节点请按“static BehaviorNode {this.Name}=>…;”的形式书写。",$"노드는 ‘static BehaviorNode {this.Name}=>…;’ 형식으로 작성하세요.")));
            return Found;
        }
        if(this.TwoConditions){
            Found.Add(new(T("When は 1 つだけです。条件は && でつないでください。","Only one When is allowed. Join conditions with &&.","Solo se permite un When. Une las condiciones con &&.","When 只能有一个。请用 && 连接条件。","When은 하나만 쓸 수 있습니다. 조건은 &&로 연결하세요.")));
            return Found;
        }
        if(this.Shape is not {} Shape||this.Call is null){
            Found.Add(new(T("1 つの宣言には、Sequence(…) や Wait(…) のような呼び出しを 1 つだけ書いてください。","Write only one call such as Sequence(…) or Wait(…) per declaration.","Escribe solo una llamada como Sequence(…) o Wait(…) por declaración.","一个声明里只写一个 Sequence(…) 或 Wait(…) 之类的调用。","선언 하나에는 Sequence(…)나 Wait(…) 같은 호출을 하나만 쓰세요.")));
            return Found;
        }
        foreach(var Child in this.ChildArguments.Where(static Argument=>Argument.Expression is not IdentifierNameSyntax)){
            Found.Add(new(T($"子にはノードの名前を書いてください。「{Child.Expression}」は、別の宣言にして名前を付けます。",$"Write node names as children. Move “{Child.Expression}” into its own named declaration.",$"Escribe nombres de nodos como hijos. Pon «{Child.Expression}» en otra declaración con nombre.",$"子节点处请写节点名称。“{Child.Expression}”要另写成声明并命名。",$"자식에는 노드 이름을 쓰세요. ‘{Child.Expression}’은(는) 별도 선언으로 만들어 이름을 붙입니다.")));
        }
        if(Shape.Children!=BehaviorChildren.None&&this.ChildArguments.Count==0){Found.Add(new(T("子がつながっていません。","No child is connected.","No hay ningún hijo conectado.","没有连接子节点。","자식이 연결되어 있지 않습니다.")));}
        foreach(var Value in Shape.Values.Where(Value=>Value.Default is null&&this.ValueOf(Value.Key).Length==0)){Found.Add(new(T($"「{Value.Label}」を入れてください。",$"Enter “{Value.Label}”.",$"Introduce «{Value.Label}».",$"请填写“{Value.Label}”。",$"‘{Value.Label}’을(를) 입력하세요.")));}
        if(this.When is not null&&this.WhenArgument("Condition") is null){Found.Add(new(T("When の条件を入れてください。","Enter the When condition.","Introduce la condición de When.","请填写 When 的条件。","When 조건을 입력하세요.")));}
        foreach(var Key in new[]{"Seconds","Times"}){
            if(this.Argument(Key)?.Expression is PrefixUnaryExpressionSyntax{RawKind:(int)SyntaxKind.UnaryMinusExpression,Operand:LiteralExpressionSyntax}){Found.Add(new(T("0 より小さい数は使えません。","Numbers below 0 are not allowed.","No se admiten números menores que 0.","不能使用小于 0 的数。","0보다 작은 수는 쓸 수 없습니다.")));}
        }
        return Found;
    }
    internal BehaviorNodeView View(List<BehaviorProblem> Problems){
        Dictionary<string,string> Values=new(StringComparer.Ordinal);
        foreach(var Value in (this.Shape?.Values??[]).Concat(BehaviorNodeShape.When)){Values.Add(Value.Key,this.ValueOf(Value.Key));}
        var Line=this.Property.SyntaxTree.GetLineSpan(this.Property.Identifier.Span).StartLinePosition.Line+1;
        return new(this.Name,this.Shape?.Word??"",[..this.ChildNames],Values,this.FormerNames,Problems,Line,this.Property.SpanStart,this.Property.Span.Length);
    }
}
