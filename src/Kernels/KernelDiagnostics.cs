using Microsoft.CodeAnalysis;

namespace AIGameEngine.Kernels;

/// <summary>視覚効果の C# に出すエラー。どれも、GPU で動かせない理由と、直し方を 1 文で伝える。</summary>
internal static class KernelDiagnostics {
    internal static readonly DiagnosticDescriptor UnsupportedCode=Create("KERNEL001","This code cannot run on the GPU",
        "'{0}' cannot run on the GPU; use assignments, if, counted for loops and static methods");
    internal static readonly DiagnosticDescriptor UnsupportedType=Create("KERNEL002","This type cannot be used on the GPU",
        "The type '{0}' cannot be used on the GPU; use float, int, uint, bool, Vector2, Vector3, Vector4 or a struct made of them");
    internal static readonly DiagnosticDescriptor UnsupportedCall=Create("KERNEL003","This method has no GPU version",
        "'{0}' has no GPU version; call a MathF or Vector method that has one, or a non-generic method with source in this project");
    internal static readonly DiagnosticDescriptor Recursion=Create("KERNEL004","GPU code must not be recursive",
        "'{0}' calls itself, directly or through another method; use a counted for loop");
    internal static readonly DiagnosticDescriptor UnboundedLoop=Create("KERNEL005","A GPU loop must have a known limit",
        "This loop has no limit known at build time: {0}");
    internal static readonly DiagnosticDescriptor OverlappingReferences=Create("KERNEL006","References in one call must not overlap",
        "'{0}' receives the same value through two references; copy one of them to a variable first");
    internal static readonly DiagnosticDescriptor StageShape=Create("KERNEL007","This is not a valid effect stage",
        "'{0}' is not a valid effect stage: {1}");
    internal static readonly DiagnosticDescriptor GridUse=Create("KERNEL008","This is not a valid use of an effect grid",
        "'{0}' is not a valid use of an effect grid: {1}");
    internal static readonly DiagnosticDescriptor StaticValue=Create("KERNEL009","GPU code cannot use static values",
        "The static value '{0}' cannot be used on the GPU; use const, or pass it as an 'in' parameter of the stage");

    private static DiagnosticDescriptor Create(string Id,string Title,string Message)=>new(Id,Title,Message,"AIGameEngine.Effects",DiagnosticSeverity.Error,true);
}

/// <summary>エラーを集める。同じ所の同じエラーは 1 回だけ残す。</summary>
internal sealed class KernelProblems {
    private readonly HashSet<(string Id,Location Location)>Known=[];
    internal List<Diagnostic>Items { get; }=[];

    internal void Report(DiagnosticDescriptor Kind,Location Location,params object[]Arguments){
        if(this.Known.Add((Kind.Id,Location))){ this.Items.Add(Diagnostic.Create(Kind,Location,Arguments)); }
    }
    internal void Report(DiagnosticDescriptor Kind,SyntaxNode Node)=>this.Report(Kind,Node.GetLocation(),Shorten(Node.ToString()));

    private static string Shorten(string Text){
        const int Longest=60;
        var Line=Text.Split('\n')[0].Trim();
        if(Line.Length>Longest){ return Line.Substring(0,Longest)+"..."; }
        return Line;
    }
}

internal static class SymbolLocationExtensions {
    internal static Location FirstLocation(this ISymbol? Symbol)=>Symbol?.Locations.FirstOrDefault()??Location.None;
}
