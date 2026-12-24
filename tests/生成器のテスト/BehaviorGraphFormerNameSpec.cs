using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CSharpGameEngine.CodeAnalysis.Tests;

/// <summary>ノードの前の名前（<c>FormerName</c>）を、保存した名前から 1 つのノードに決まる書き方だけに限るか。</summary>
public sealed class BehaviorGraphFormerNameSpec {
    [Theory,Trait("Category","Unit")]
    [InlineData("1 つ","public static BehaviorNode Root=>Sequence(A,B);[FormerName(\"Wait1\")]static BehaviorNode A=>Wait(1);static BehaviorNode B=>Wait(1);")]
    [InlineData("2 つと、予約語","public static BehaviorNode Root=>Sequence(A,B);[FormerName(\"Wait1\")][FormerName(\"Wait2\")]static BehaviorNode A=>Wait(1);[FormerName(\"while\")]static BehaviorNode B=>Wait(1);")]
    [InlineData("ほかのグラフにある名前","public static BehaviorNode Root=>Sequence(A,B);[FormerName(\"Inside\")]static BehaviorNode A=>Graph<Other>();static BehaviorNode B=>Wait(1);")]
    public void Accepted(string Name,string Members){
        var Diagnostics=Generate(Members);
        Assert.True(Diagnostics.Length==0,Name+": "+string.Join("\n",Diagnostics));
    }

    /// <summary>断る書き方。理由に入る言葉と、赤線の場所を確かめる。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData("今あるノードの名前","'B'","FormerName(\"B\")","public static BehaviorNode Root=>Sequence(A,B);[FormerName(\"B\")]static BehaviorNode A=>Wait(1);static BehaviorNode B=>Wait(1);")]
    [InlineData("自分の名前","'A'","FormerName(\"A\")","public static BehaviorNode Root=>Sequence(A);[FormerName(\"A\")]static BehaviorNode A=>Wait(1);")]
    [InlineData("2 つのノードに同じ名前","'Wait1'","FormerName(\"Wait1\")","public static BehaviorNode Root=>Sequence(A,B);[FormerName(\"Wait1\")]static BehaviorNode A=>Wait(1);[FormerName(\"Wait1\")]static BehaviorNode B=>Wait(1);")]
    [InlineData("名前にならない文字","'a/b'","FormerName(\"a/b\")","public static BehaviorNode Root=>Sequence(A);[FormerName(\"a/b\")]static BehaviorNode A=>Wait(1);")]
    [InlineData("空","''","FormerName(\"\")","public static BehaviorNode Root=>Sequence(A);[FormerName(\"\")]static BehaviorNode A=>Wait(1);")]
    [InlineData("ノードでない所","'S'","FormerName(\"T\")","[FormerName(\"T\")]static ref readonly Sight S=>ref Read<Sight>();public static BehaviorNode Root=>Wait(S.Distance);")]
    public void Refused(string Name,string Word,string Place,string Members){
        var Diagnostic=Assert.Single(Generate(Members));
        Assert.True(Diagnostic.Id=="BEHAVIOR012",Name+": "+Diagnostic);
        Assert.Equal(DiagnosticSeverity.Error,Diagnostic.Severity);
        Assert.Contains(Word,Diagnostic.GetMessage(),StringComparison.Ordinal);
        Assert.Equal(Place,Diagnostic.Location.SourceTree!.GetText().ToString(Diagnostic.Location.SourceSpan));
    }

    private static ImmutableArray<Diagnostic>Generate(string Members){
        var Source="""
            using CSharpGameEngine.Entities;
            using CSharpGameEngine.Runtime.Behaviour;
            using static CSharpGameEngine.Runtime.Behaviour.BehaviorNodes;
            namespace Sample;
            public struct Sight { public int Distance; }
            public partial struct Other:IBehaviorGraph { public static BehaviorNode Root=>Sequence(Inside);[FormerName("Before")]static BehaviorNode Inside=>Wait(1); }
            public partial struct G:IBehaviorGraph {
            """+"\n"+Members+"\n}";
        var Options=GameSystemParallelAnalyzerSpec.Options;
        using StreamReader Reader=new(typeof(BehaviorGraphFormerNameSpec).Assembly.GetManifestResourceStream("Behaviour/BehaviorGraph.cs")!);
        var Compilation=CSharpCompilation.Create("Sample",
            [CSharpSyntaxTree.ParseText(Source,Options),CSharpSyntaxTree.ParseText(Reader.ReadToEnd(),Options),..GameSystemParallelAnalyzerSpec.Engine.Value],
            GameSystemParallelAnalyzerSpec.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,nullableContextOptions:NullableContextOptions.Enable));
        var Result=CSharpGeneratorDriver.Create([new GameSystemGenerator().AsSourceGenerator()],parseOptions:Options).RunGenerators(Compilation).GetRunResult();
        Assert.All(Result.Results,static Generator=>Assert.Null(Generator.Exception));
        var Complete=Compilation.AddSyntaxTrees(Result.GeneratedTrees);
        Assert.Empty(Errors(Compilation.SyntaxTrees[0]));
        foreach(var Tree in Result.GeneratedTrees.Where(static Tree=>Path.GetFileName(Tree.FilePath).StartsWith("BehaviorGraph.",StringComparison.Ordinal))){ Assert.Empty(Errors(Tree)); }
        return [..Result.Diagnostics.Where(static Diagnostic=>Diagnostic.Severity>=DiagnosticSeverity.Warning).OrderBy(static Diagnostic=>Diagnostic.Location.SourceSpan.Start)];
        IEnumerable<Diagnostic>Errors(SyntaxTree Tree)=>Complete.GetSemanticModel(Tree).GetDiagnostics().Where(static Diagnostic=>Diagnostic.Severity==DiagnosticSeverity.Error);
    }
}
