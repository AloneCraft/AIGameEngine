using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CSharpGameEngine.CodeAnalysis;

/// <summary>グラフ 1 つから作る物。シンボルは持たない。</summary>
/// <param name="System">グラフの名前で動く System。間違いがあれば、診断だけを持つ。</param>
/// <param name="Runtime">グラフの部品と、進み具合の部品の組。</param>
/// <param name="Notices">知らせ。</param>
/// <param name="Source">生成するコード。間違いがあれば null。</param>
internal readonly struct BehaviorGraphResult(GameSystemResult System,SceneRuntimeComponentPair Runtime,ImmutableArray<Diagnostic>Notices,string?Source) {
    internal readonly GameSystemResult System=System;
    internal readonly SceneRuntimeComponentPair Runtime=Runtime;
    internal readonly ImmutableArray<Diagnostic>Notices=Notices;
    internal readonly string?Source=Source;
}

/// <summary>
/// <c>IBehaviorGraph</c> の struct を読み、ノードごとの関数を持つ System を 1 つ作る。
/// 別のグラフを呼ぶノードは、ここで中を広げる。実行時に、ほかのグラフを探すことはない。
/// </summary>
internal static class BehaviorGraphAnalyzer {
    internal static bool IsCandidate(SyntaxNode Node)=>Node is TypeDeclarationSyntax { BaseList.Types.Count:>0 } and not InterfaceDeclarationSyntax;

    /// <summary>行動の部品なら、その型の名前。</summary>
    internal static string?TryGetAction(GeneratorSyntaxContext Context,CancellationToken Cancellation)=>
        Context.SemanticModel.GetDeclaredSymbol(Context.Node,Cancellation) is INamedTypeSymbol Type&&BehaviorGraphSymbols.IsAction(Type)?BehaviorGraphSymbols.Name(Type):null;

    internal static BehaviorGraphResult?TryAnalyze(GeneratorSyntaxContext Context,CancellationToken Cancellation){
        var Declared=(TypeDeclarationSyntax)Context.Node;
        if(Context.SemanticModel.GetDeclaredSymbol(Declared,Cancellation) is not { }Type||!BehaviorGraphSymbols.IsGraph(Type)){ return null; }
        // partial を 2 か所に分けても、作るのは 1 回。
        var First=Type.DeclaringSyntaxReferences.Select(Reference=>Reference.GetSyntax(Cancellation)).First(static Syntax=>IsCandidate(Syntax));
        if(First!=Context.Node){ return null; }
        var Compilation=Context.SemanticModel.Compilation;
        var Location=Declared.Identifier.GetLocation();
        var Name=BehaviorGraphSymbols.Name(Type);
        SceneRuntimeComponentPair Runtime=new(Name,BehaviorGraphSymbols.Runtime(Name),Location);
        if(ShapeProblem(Type,Declared) is { }Problem){
            return Broken([Diagnostic.Create(BehaviorGraphDiagnostics.Shape,Location,Type.Name,Problem)]);
        }
        Dictionary<ISymbol,BehaviorGraphDeclaration>Known=new(SymbolEqualityComparer.Default);
        var Graph=Declare(Type);
        BehaviorPartTable Parts=new();
        BehaviorNodeFragment?Root=null;
        if(!Graph.IsBroken){ CheckCalls(); }
        if(!Graph.IsBroken){
            // つないでいないノードも、書き方は確かめる。
            BehaviorPartTable Unused=new();
            foreach(var Node in Graph.Nodes.Where(static Node=>Node.Parent is null)){
                BehaviorFlowBuilder Builder=new(Type,Node.Name==BehaviorGraphDeclaration.RootName?Parts:Unused,Declare,Cancellation);
                var Made=Builder.Build(Graph,Node,[string.Empty],null);
                if(Node.Name==BehaviorGraphDeclaration.RootName){ Root=Made; }
            }
        }
        var System=GameSystemAnalyzer.AnalyzeDeclaration(Type,[]);
        if(!Graph.IsBroken&&System.Phase is 0 or 4){
            Graph.Report(BehaviorGraphDiagnostics.Phase,Location,Type.Name,System.Phase==0?"FrameInput":"Presentation");
        }
        if(Graph.IsBroken||Root is null){ return Broken([.. Graph.Diagnostics]); }
        return new(System.WithMethods([BehaviorGraphEmitter.Method(Name,Parts)]),Runtime,[.. Graph.Diagnostics],BehaviorGraphEmitter.Emit(Type,Declared,Name,Root,Parts));

        BehaviorGraphResult Broken(ImmutableArray<Diagnostic>Diagnostics)=>
            new(GameSystemAnalyzer.AnalyzeDeclaration(Type,[.. Diagnostics.Where(static Diagnostic=>Diagnostic.Severity==DiagnosticSeverity.Error)]),Runtime,Diagnostics,null);

        BehaviorGraphDeclaration Declare(INamedTypeSymbol Other){
            if(!Known.TryGetValue(Other,out var Found)){
                Found=BehaviorGraphDeclaration.Read(Other,Compilation,Cancellation);
                Known.Add(Other,Found);
            }
            return Found;
        }

        void CheckCalls(){
            foreach(var Node in Graph.Nodes){
                if(Called(Node) is { }Target&&Reaches(Target,[])){
                    Graph.Report(BehaviorGraphDiagnostics.Recursion,Node.Call.GetLocation(),Type.Name,Target.Name);
                }else if(Called(Node) is { }Other&&Loops(Other,[])){
                    // 呼んだ先だけで回っている。そちらのグラフが知らせる。
                    Graph.IsBroken=true;
                }
            }
        }
        bool Reaches(INamedTypeSymbol From,HashSet<string>Seen)=>
            SymbolEqualityComparer.Default.Equals(From,Type)||Seen.Add(BehaviorGraphSymbols.Name(From))&&Declare(From).Nodes.Any(Node=>Called(Node) is { }Next&&Reaches(Next,Seen));
        bool Loops(INamedTypeSymbol From,ImmutableHashSet<string>Path)=>
            Path.Contains(BehaviorGraphSymbols.Name(From))||Declare(From).Nodes.Any(Node=>Called(Node) is { }Next&&Loops(Next,Path.Add(BehaviorGraphSymbols.Name(From))));
    }

    /// <summary><c>Graph&lt;別のグラフ>()</c> が呼ぶ型。</summary>
    internal static INamedTypeSymbol?Called(BehaviorNodeDeclaration Node)=>Node.Word.Name=="Graph"?Node.Word.TypeArguments[0] as INamedTypeSymbol:null;

    private static string?ShapeProblem(INamedTypeSymbol Type,TypeDeclarationSyntax Declared){
        if(Type.TypeKind!=TypeKind.Struct){ return "it is a class"; }
        if(Type.ContainingType is not null){ return "it is inside another type"; }
        if(Type.IsGenericType){ return "it has type parameters"; }
        if(!Declared.Modifiers.Any(SyntaxKind.PartialKeyword)){ return "it is not partial"; }
        if(Type.IsFileLocal){ return "it is a file type"; }
        if(Type.IsRefLikeType){ return "it is a ref struct"; }
        return Type.AllInterfaces.Any(static Interface=>BehaviorGraphSymbols.Name(Interface)==GameSystemAnalyzer.SystemInterfaceFullyQualifiedName)?"it is also a system":null;
    }
}

/// <summary>宣言から、実行するノードの木を作る。別のグラフは中を広げる。</summary>
/// <param name="Host">コードを置くグラフ。</param>
/// <param name="Parts">部品の一覧。</param>
/// <param name="Declare">グラフの宣言を読む。</param>
/// <param name="Cancellation">取り消し。</param>
internal sealed class BehaviorFlowBuilder(INamedTypeSymbol Host,BehaviorPartTable Parts,Func<INamedTypeSymbol,BehaviorGraphDeclaration>Declare,CancellationToken Cancellation) {
    private int Count;

    /// <param name="Graph">ノードを書いたグラフ。</param>
    /// <param name="Node">作るノード。</param>
    /// <param name="Prefixes">呼んだノードの名前。<c>呼ぶ/</c> の形。2 つ目からは、前の名前。</param>
    /// <param name="Caller"><paramref name="Graph"/> を呼んだ、<see cref="Host"/> のグラフと場所。自分のグラフなら null。</param>
    internal BehaviorNodeFragment?Build(BehaviorGraphDeclaration Graph,BehaviorNodeDeclaration Node,string[]Prefixes,(BehaviorGraphDeclaration Graph,Location Location)?Caller){
        Cancellation.ThrowIfCancellationRequested();
        BehaviorExpressionWriter Writer=new(Node.Model,Graph,Host,Parts);
        var Index=this.Count++;
        try{
            if(this.Create(Graph,Node,Writer) is not { }Made){ return null; }
            Made.Index=Index;
            string[]Names=[.. Prefixes.SelectMany(Prefix=>(string[])[Prefix+Node.Name,.. Node.FormerNames.Select(Name=>Prefix+Name)])];
            Made.Name=Names[0];
            Made.FormerNames=[.. Names.Skip(1)];
            Made.Kind=Made is DoFragment Leaf?"Do "+Leaf.Action.TypeFullyQualifiedName.Replace("global::",string.Empty):Node.Word.Name;
            if(Node.WhenArgument("Condition") is { }Condition){
                Made.Condition=Writer.Write(Condition);
                if(Constant(Graph,Node,Node.WhenArgument("Abort"),"Abort",3) is not { }Abort){ return null; }
                var InSelector=Node.Parent?.Word.Name=="Selector";
                if(Abort==2&&!InSelector){
                    Graph.Report(BehaviorGraphDiagnostics.Argument,Node.WhenArgument("Abort")!.GetLocation(),Node.Name,"'BehaviorAbort.Lower' stops the later children of a Selector, but this node is not directly in a Selector");
                    return null;
                }
                Made.AbortsSelf=Abort is 1 or 3;
                Made.AbortsLower=Abort is 2 or 3&&InSelector;
            }
            foreach(var (Child,_) in Node.Children){
                if(this.Build(Graph,Child,Prefixes,Caller) is { }Built){ Made.Children.Add(Built); }
            }
            if(BehaviorGraphAnalyzer.Called(Node) is { }Target){
                var Other=Declare(Target);
                if(Other.IsBroken||Other.Root is null){
                    Graph.IsBroken=true;
                    return null;
                }
                if(this.Build(Other,Other.Root,[.. Names.Select(static Name=>Name+"/")],Caller??(Graph,Node.Call.GetLocation())) is { }Inner){ Made.Children.Add(Inner); }
                if(Other.IsBroken){ Graph.IsBroken=true; }
            }
            if(Made is ParallelFragment&&Repeated(Made) is { }Action){
                Graph.Report(BehaviorGraphDiagnostics.SameAction,Node.Location,Node.Name,Action);
            }
            return Made;
        }catch(BehaviorExpressionException Problem){
            if(Problem.IsAccess&&Caller is { }From){
                From.Graph.Report(BehaviorGraphDiagnostics.Expression,From.Location,Problem.Syntax.ToString(),Problem.Message);
            }else{
                Graph.Report(BehaviorGraphDiagnostics.Expression,Problem.Syntax.GetLocation(),Problem.Syntax.ToString(),Problem.Message);
            }
            return null;
        }
    }

    private BehaviorNodeFragment?Create(BehaviorGraphDeclaration Graph,BehaviorNodeDeclaration Node,BehaviorExpressionWriter Writer){
        switch(Node.Word.Name){
            case "Sequence" or "Selector" or "Parallel" when Node.Children.Count==0:
                Graph.Report(BehaviorGraphDiagnostics.Argument,Node.Call.GetLocation(),Node.Name,$"'{Node.Word.Name}' needs at least one child");
                return null;
            case "Sequence":
                return new SequenceFragment();
            case "Selector":
                return new SelectorFragment();
            case "Parallel":
                return Constant(Graph,Node,Node.Argument("Success"),"Success",0) is { }ForSuccess&&Constant(Graph,Node,Node.Argument("Failure"),"Failure",1) is { }ForFailure
                    ?new ParallelFragment(ForSuccess==1,ForFailure==1):null;
            case "Repeat":
                if(Constant(Graph,Node,Node.Argument("Times"),"Times",0) is not { }Times||Constant(Graph,Node,Node.Argument("Until"),"Until",0) is not { }Until){ return null; }
                if(Times<1&&Node.Argument("Times") is { }Written){
                    Graph.Report(BehaviorGraphDiagnostics.Argument,Written.GetLocation(),Node.Name,"'Times' must be 1 or more. Leave it out to repeat without end.");
                    return null;
                }
                return new RepeatFragment(Times,Until switch{ 1=>"Success",2=>"Failure",_=>null });
            case "Invert":
                return new InvertFragment();
            case "Graph":
                return new GraphFragment();
            case "Cooldown":
                return Seconds(Graph,Node,Writer) is { }Pause?new CooldownFragment(Pause):null;
            case "Timeout":
                return Seconds(Graph,Node,Writer) is { }Limit?new TimeoutFragment(Limit):null;
            case "Wait":
                return Seconds(Graph,Node,Writer) is { }Length?new WaitFragment(Length):null;
            case "Condition":
                return new ConditionFragment(Writer.Write(Node.Argument("Condition")!));
            case "Set":
                var Target=Writer.WriteTarget(Node.Argument("Target")!);
                return new SetFragment(PartOf(Target),Target,Writer.Write(Node.Argument("Value")!));
            case "Do":
                return new DoFragment(Parts.TakeAction(Node.Word.TypeArguments[0]),Node.Argument("Start") is { }Start?Writer.Write(Start):null);
            default:
                throw new InvalidOperationException("Unknown behavior node "+Node.Word.Name+".");
        }
    }

    /// <summary><c>this.Part3.Name</c> の番号。</summary>
    private static int PartOf(string Target){
        const string Start="this.Part";
        var Digits=new string([.. Target.Substring(Start.Length).TakeWhile(char.IsDigit)]);
        return int.Parse(Digits,System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string?Seconds(BehaviorGraphDeclaration Graph,BehaviorNodeDeclaration Node,BehaviorExpressionWriter Writer){
        var Written=Node.Argument("Seconds")!;
        if(Node.Model.GetConstantValue(Written) is { HasValue:true,Value:{ }Value }&&Value is IConvertible Number&&Value is not (string or bool or char)
            &&Number.ToDouble(System.Globalization.CultureInfo.InvariantCulture)<0){
            Graph.Report(BehaviorGraphDiagnostics.Argument,Written.GetLocation(),Node.Name,"'Seconds' cannot be negative");
            return null;
        }
        return Writer.Write(Written);
    }

    /// <summary>ビルド時に決まる設定。書いていなければ <paramref name="Default"/>。</summary>
    private static int?Constant(BehaviorGraphDeclaration Graph,BehaviorNodeDeclaration Node,ExpressionSyntax?Written,string Name,int Default){
        if(Written is null){ return Default; }
        if(Node.Model.GetConstantValue(Written) is { HasValue:true,Value:IConvertible Value }){ return Value.ToInt32(System.Globalization.CultureInfo.InvariantCulture); }
        Graph.Report(BehaviorGraphDiagnostics.Argument,Written.GetLocation(),Node.Name,$"'{Name}' must be a constant, because it decides the shape of the graph");
        return null;
    }

    /// <summary>2 つの子が、同じ行動を同時に行いうるか。</summary>
    private static string?Repeated(BehaviorNodeFragment Parallel){
        HashSet<string>Before=new(StringComparer.Ordinal);
        foreach(var Child in Parallel.Children){
            var Mine=Actions(Child).Distinct(StringComparer.Ordinal).ToList();
            if(Mine.FirstOrDefault(Before.Contains) is { }Shared){ return Shared.Substring(Shared.LastIndexOf('.')+1).Replace("global::",string.Empty); }
            Before.UnionWith(Mine);
        }
        return null;
        static IEnumerable<string>Actions(BehaviorNodeFragment Node)=>Node is DoFragment Leaf?[Leaf.Action.TypeFullyQualifiedName]:Node.Children.SelectMany(Actions);
    }
}
