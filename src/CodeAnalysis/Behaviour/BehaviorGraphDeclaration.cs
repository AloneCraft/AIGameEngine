using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CSharpGameEngine.CodeAnalysis;

/// <summary>宣言 1 つ＝ノード 1 つ。かっこの中を読み分けただけで、式の中身はまだ調べていない。</summary>
internal sealed class BehaviorNodeDeclaration(IPropertySymbol Symbol,Location Location,SemanticModel Model,InvocationExpressionSyntax Call,IMethodSymbol Word,InvocationExpressionSyntax?When) {
    internal readonly IPropertySymbol Symbol=Symbol;
    internal readonly Location Location=Location;
    internal readonly SemanticModel Model=Model;
    /// <summary><c>Sequence(…)</c> の部分。</summary>
    internal readonly InvocationExpressionSyntax Call=Call;
    internal readonly IMethodSymbol Word=Word;
    /// <summary><c>….When(…)</c> の全体。</summary>
    internal readonly InvocationExpressionSyntax?When=When;
    internal readonly List<(BehaviorNodeDeclaration Node,Location Location)>Children=[];
    internal BehaviorNodeDeclaration?Parent;
    /// <summary><c>FormerName</c> に書いた、前の名前。</summary>
    internal readonly List<string>FormerNames=[];
    internal string Name=>this.Symbol.Name;

    /// <summary>引数を、名前で取り出す。書いていなければ null。</summary>
    internal ExpressionSyntax?Argument(string Name)=>Arguments(this.Call,this.Word,Name).FirstOrDefault();
    internal ExpressionSyntax?WhenArgument(string Name)=>this.When is null?null
        :Arguments(this.When,(IMethodSymbol)this.Model.GetSymbolInfo(this.When).Symbol!,Name).FirstOrDefault();
    /// <summary>子を書いた引数。</summary>
    internal IEnumerable<ExpressionSyntax>ChildArguments()=>
        this.Word.Parameters.Where(static Parameter=>Parameter.Name is "Child" or "Children").SelectMany(Parameter=>Arguments(this.Call,this.Word,Parameter.Name));

    private static IEnumerable<ExpressionSyntax>Arguments(InvocationExpressionSyntax Call,IMethodSymbol Method,string Name){
        var Position=0;
        foreach(var Argument in Call.ArgumentList.Arguments){
            var Parameter=Argument.NameColon is { }Colon?Colon.Name.Identifier.ValueText:Method.Parameters[Math.Min(Position,Method.Parameters.Length-1)].Name;
            Position++;
            if(Parameter==Name){ yield return Argument.Expression; }
        }
    }
}

/// <summary>グラフ 1 つの宣言。ノードと部品を読み、線をつなぐ。</summary>
internal sealed class BehaviorGraphDeclaration {
    internal const string RootName="Root";
    internal readonly INamedTypeSymbol Type;
    /// <summary>書いた順に並ぶ。</summary>
    internal readonly List<BehaviorNodeDeclaration>Nodes=[];
    /// <summary><c>Read</c> と <c>Write</c> で宣言した部品。</summary>
    internal readonly Dictionary<ISymbol,(ITypeSymbol Type,bool Writes)>Parts=new(SymbolEqualityComparer.Default);
    internal readonly List<Diagnostic>Diagnostics=[];
    /// <summary>決まりから外れたか、C# として間違っている。C# の間違いは、コンパイラーが知らせる。</summary>
    internal bool IsBroken;

    private BehaviorGraphDeclaration(INamedTypeSymbol Type){
        this.Type=Type;
    }

    internal BehaviorNodeDeclaration?Root=>this.Nodes.FirstOrDefault(static Node=>Node.Name==RootName);

    internal static BehaviorGraphDeclaration Read(INamedTypeSymbol Type,Compilation Compilation,CancellationToken Cancellation){
        BehaviorGraphDeclaration Graph=new(Type);
        foreach(var Member in Type.GetMembers().Where(static Member=>!Member.IsImplicitlyDeclared&&Member.DeclaringSyntaxReferences.Length>0)
            .OrderBy(static Member=>Member.Locations[0].SourceTree?.FilePath,StringComparer.Ordinal).ThenBy(static Member=>Member.Locations[0].SourceSpan.Start)){
            Cancellation.ThrowIfCancellationRequested();
            Graph.ReadMember(Member,Compilation,Cancellation);
        }
        if(!Graph.IsBroken){ Graph.ReadFormerNames(Cancellation); }
        if(!Graph.IsBroken){ Graph.Connect(); }
        if(!Graph.IsBroken&&Graph.Root is null){ Graph.IsBroken=true; }
        return Graph;
    }

    internal void Report(DiagnosticDescriptor Descriptor,Location Location,params object[]Arguments){
        this.IsBroken=true;
        this.Diagnostics.Add(Diagnostic.Create(Descriptor,Location,Arguments));
    }

    private void ReadMember(ISymbol Member,Compilation Compilation,CancellationToken Cancellation){
        var Location=Member.Locations[0];
        if(Member is IFieldSymbol Field&&BehaviorGraphSymbols.IsNode(Field.Type)||Member is IMethodSymbol { MethodKind:MethodKind.Ordinary }Method&&BehaviorGraphSymbols.IsNode(Method.ReturnType)){
            this.Report(BehaviorGraphDiagnostics.Declaration,Location,Member.Name,$"a node is a static property. Write 'static BehaviorNode {Member.Name}=>…;'.");
            return;
        }
        if(Member is not IPropertySymbol Property||Property.DeclaringSyntaxReferences[0].GetSyntax(Cancellation) is not PropertyDeclarationSyntax Syntax){ return; }
        var IsNode=BehaviorGraphSymbols.IsNode(Property.Type);
        if(!IsNode&&!Property.ReturnsByRef&&!Property.ReturnsByRefReadonly&&!IsPartCall(Syntax.ExpressionBody?.Expression)){ return; }
        if(Syntax.ExpressionBody is not { }Arrow||!Property.IsStatic){
            this.Report(BehaviorGraphDiagnostics.Declaration,Location,Member.Name,IsNode
                ?$"a node is one expression. Write 'static BehaviorNode {Member.Name}=>…;'."
                :$"a component is one expression. Write 'static ref readonly {Property.Type.Name} {Member.Name}=>ref Read<{Property.Type.Name}>();'.");
            return;
        }
        var Model=Compilation.GetSemanticModel(Syntax.SyntaxTree);
        if(IsNode){
            this.ReadNode(Property,Location,Model,Arrow.Expression);
            return;
        }
        var Source=Arrow.Expression is RefExpressionSyntax Reference?Reference.Expression:Arrow.Expression;
        if(Model.GetSymbolInfo(Source,Cancellation).Symbol is not { }Symbol){
            this.IsBroken=true;
        }else if(Symbol is IMethodSymbol { Name:"Read" or "Write" }Call&&BehaviorGraphSymbols.IsWord(Call)){
            this.Parts.Add(Property,(Property.Type,Call.Name=="Write"));
        }else{
            this.Report(BehaviorGraphDiagnostics.Declaration,Location,Member.Name,"only 'Read' and 'Write' give the graph a component.");
        }
    }

    /// <summary><c>Read</c> か <c>Write</c> を呼んでいそうか。戻り値を写しで受けた宣言も拾う。</summary>
    private static bool IsPartCall(ExpressionSyntax?Expression)=>
        Expression is InvocationExpressionSyntax { Expression:GenericNameSyntax { Identifier.ValueText:"Read" or "Write" } or MemberAccessExpressionSyntax { Name:GenericNameSyntax { Identifier.ValueText:"Read" or "Write" } } };

    private void ReadNode(IPropertySymbol Property,Location Location,SemanticModel Model,ExpressionSyntax Expression){
        InvocationExpressionSyntax?When=null;
        var Inner=Expression;
        if(Expression is InvocationExpressionSyntax { Expression:MemberAccessExpressionSyntax Access }Outer){
            var Info=Model.GetSymbolInfo(Outer);
            if(Info.Symbol is IMethodSymbol Condition&&BehaviorGraphSymbols.IsWhen(Condition)){
                When=Outer;
                Inner=Access.Expression;
                if(Inner is InvocationExpressionSyntax Again&&Model.GetSymbolInfo(Again).Symbol is IMethodSymbol Second&&BehaviorGraphSymbols.IsWhen(Second)){
                    this.Report(BehaviorGraphDiagnostics.Declaration,Expression.GetLocation(),Property.Name,"a node has only one 'When'. Join the conditions with '&&'.");
                    return;
                }
            }
        }
        if(Inner is InvocationExpressionSyntax Call){
            if(Model.GetSymbolInfo(Call).Symbol is not IMethodSymbol Word){
                // 引数の間違いなど。コンパイラーが知らせる。
                this.IsBroken=true;
                return;
            }
            if(BehaviorGraphSymbols.IsWord(Word)&&BehaviorGraphSymbols.IsNode(Word.ReturnType)){
                this.Nodes.Add(new(Property,Location,Model,Call,Word,When));
                return;
            }
        }else if(Inner is NameSyntax or MemberAccessExpressionSyntax&&Model.GetSymbolInfo(Inner).Symbol is null){
            this.IsBroken=true;
            return;
        }
        this.Report(BehaviorGraphDiagnostics.Declaration,Inner.GetLocation(),Property.Name,
            "one declaration makes one node, so it must be a single call such as 'Sequence(…)', 'Do<…>()', or 'Wait(…)', with an optional '.When(…)'.");
    }

    /// <summary>前の名前を読む。前の名前で保存した物が、2 つのノードのどちらか分からなくなる書き方は断る。</summary>
    private void ReadFormerNames(CancellationToken Cancellation){
        Dictionary<string,BehaviorNodeDeclaration>Current=new(StringComparer.Ordinal);
        foreach(var Node in this.Nodes){ Current.Add(Node.Name,Node); }
        HashSet<string>Taken=new(StringComparer.Ordinal);
        foreach(var Property in this.Type.GetMembers().OfType<IPropertySymbol>()){
            foreach(var Attribute in Property.GetAttributes()){
                if(Attribute.AttributeClass is not { }Kind||BehaviorGraphSymbols.Name(Kind)!=BehaviorGraphSymbols.FormerName||Attribute.ApplicationSyntaxReference is not { }Reference){ continue; }
                if(Attribute.ConstructorArguments.FirstOrDefault().Value is not string Name){
                    // null か、引数の間違い。後の方は、コンパイラーも知らせる。
                    Refuse("it is not a name");
                }else if(!Current.TryGetValue(Property.Name,out var Node)){
                    Refuse("it is not a behavior node");
                }else if(!SyntaxFacts.IsValidIdentifier(Name)){
                    Refuse($"'{Name}' cannot be the name of a node");
                }else if(Current.ContainsKey(Name)){
                    Refuse($"'{Name}' is the name of a node now");
                }else if(!Taken.Add(Name)){
                    Refuse($"'{Name}' is already a former name of another node");
                }else{
                    Node.FormerNames.Add(Name);
                }
                void Refuse(string Reason)=>this.Report(BehaviorGraphDiagnostics.FormerName,Reference.GetSyntax(Cancellation).GetLocation(),Property.Name,Reason);
            }
        }
    }

    private void Connect(){
        Dictionary<ISymbol,BehaviorNodeDeclaration>BySymbol=new(SymbolEqualityComparer.Default);
        foreach(var Node in this.Nodes){ BySymbol.Add(Node.Symbol,Node); }
        foreach(var Node in this.Nodes){
            foreach(var Argument in Node.ChildArguments()){
                var Symbol=Node.Model.GetSymbolInfo(Argument).Symbol;
                if(Argument is IdentifierNameSyntax&&Symbol is not null&&BySymbol.TryGetValue(Symbol,out var Child)){
                    this.ConnectTo(Node,Child,Argument.GetLocation());
                }else if(Symbol is IPropertySymbol { ContainingType:{ }Owner }&&BehaviorGraphSymbols.IsNode(((IPropertySymbol)Symbol).Type)&&!SymbolEqualityComparer.Default.Equals(Owner,this.Type)){
                    this.Report(BehaviorGraphDiagnostics.Declaration,Argument.GetLocation(),Node.Name,$"a node of another graph cannot be connected. Declare a node 'Graph<{Owner.Name}>()' and connect its name.");
                }else if(Symbol is null&&Argument is NameSyntax){
                    this.IsBroken=true;
                }else{
                    this.Report(BehaviorGraphDiagnostics.Declaration,Argument.GetLocation(),Node.Name,"a child must be the name of a node. Give this node its own declaration and write its name here.");
                }
            }
        }
        if(this.IsBroken){ return; }
        foreach(var Node in this.Nodes){
            HashSet<BehaviorNodeDeclaration>Seen=[];
            for(var Current=Node;Current is not null;Current=Current.Parent){
                if(!Seen.Add(Current)){
                    if(Current==Node){
                        var (Child,Location)=Node.Children.First(Link=>Seen.Contains(Link.Node));
                        this.Report(BehaviorGraphDiagnostics.Link,Location,$"The connections from '{Node.Name}' to '{Child.Name}' come back to '{Node.Name}', so they would never end. Use Repeat to do something again.");
                    }
                    break;
                }
            }
            if(this.IsBroken){ return; }
        }
        foreach(var Node in this.Nodes){
            if(Node.Parent is null&&Node.Name!=RootName){ this.Diagnostics.Add(Diagnostic.Create(BehaviorGraphDiagnostics.Unconnected,Node.Location,Node.Name)); }
        }
    }

    private void ConnectTo(BehaviorNodeDeclaration Parent,BehaviorNodeDeclaration Child,Location Location){
        if(Child.Name==RootName){
            this.Report(BehaviorGraphDiagnostics.Link,Location,$"'{RootName}' is where the graph begins, so '{Parent.Name}' cannot have it as a child");
        }else if(Child.Parent is { }Other){
            this.Report(BehaviorGraphDiagnostics.Link,Location,$"Behavior node '{Child.Name}' is already connected to '{Other.Name}', and a node has only one parent. Declare another node for '{Parent.Name}'.");
        }else{
            Child.Parent=Parent;
            Parent.Children.Add((Child,Location));
        }
    }
}
