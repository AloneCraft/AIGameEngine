using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CSharpGameEngine.CodeAnalysis;

/// <summary>Behavior Graph の型の名前と、その見分け方。</summary>
internal static class BehaviorGraphSymbols {
    internal const string Namespace="global::CSharpGameEngine.Runtime.Behaviour.";
    internal const string Result=Namespace+"BehaviorResult";
    private const string GraphInterface=Namespace+"IBehaviorGraph";
    private const string ActionInterface=Namespace+"IBehaviorAction";
    private const string Nodes=Namespace+"BehaviorNodes";
    private const string Node=Namespace+"BehaviorNode";

    internal static string Runtime(string Graph)=>Namespace+"BehaviorGraphRuntime<"+Graph+">";
    internal const string FormerName=Namespace+"FormerNameAttribute";
    internal const string StoppedPrefix=Namespace+"BehaviorStopped<";
    internal static string Stopped(string Action)=>StoppedPrefix+Action+">";
    internal static string Name(ITypeSymbol Type)=>Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    internal static bool IsAction(ITypeSymbol Type)=>Type.AllInterfaces.Any(static Interface=>Name(Interface)==ActionInterface);
    internal static bool IsGraph(ITypeSymbol Type)=>Type.AllInterfaces.Any(static Interface=>Name(Interface)==GraphInterface);
    internal static bool IsNode(ITypeSymbol?Type)=>Type is not null&&Name(Type)==Node;
    /// <summary><c>Sequence</c>、<c>Read</c> など、<c>BehaviorNodes</c> の関数か。</summary>
    internal static bool IsWord(IMethodSymbol Method)=>Method.ContainingType is { }Type&&Name(Type)==Nodes;
    internal static bool IsWhen(IMethodSymbol Method)=>Method.Name=="When"&&IsNode(Method.ContainingType);
    /// <summary>コードに書く名前。予約語には <c>@</c> を付ける。</summary>
    internal static string Identifier(string Name)=>SyntaxFacts.GetKeywordKind(Name)==SyntaxKind.None?Name:"@"+Name;
}
