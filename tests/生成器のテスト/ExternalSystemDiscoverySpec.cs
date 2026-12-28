using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CSharpGameEngine.CodeAnalysis.Tests;

/// <summary>外部参照アセンブリの [assembly: EcsSystemAssembly] / [assembly: EcsRegisteredComponent] 検出を検証する。</summary>
public sealed class ExternalSystemDiscoverySpec {
    [Fact,Trait("Category","Unit")]
    public void DiscoversExternalSystemsAndSpawnArchetypesFromAnnotatedAssembly(){
        const string LibrarySource="""
            using CSharpGameEngine.Contracts;
            using CSharpGameEngine.Entities;
            [assembly: EcsSystemAssembly]
            [assembly: EcsRegisteredComponent(typeof(ExternalLib.ExtraTag))]
            namespace ExternalLib;
            public struct Health { public int Value; }
            public struct ExtraTag { public int Flag; }
            public struct SpawnedMarker { public int Kind; }
            [SystemPhase(SystemPhase.FixedSimulation)]
            public struct ExternalTickSystem:ISystem {
                public void Spawn(ref SpawnedMarker Marker){}
                public void Update(ref Health Health){
                    Health.Value++;
                }
            }
            """;
        const string UnmarkedSource="""
            using CSharpGameEngine.Entities;
            namespace PlainLib;
            public struct IgnoredComp { public int Value; }
            [SystemPhase(SystemPhase.FixedSimulation)]
            public struct IgnoredSystem:ISystem {
                public void Update(ref IgnoredComp Comp){ Comp.Value++; }
            }
            """;
        const string GameSource="""
            using CSharpGameEngine.Entities;
            namespace Sample;
            public struct LocalComp { public int Value; }
            [SystemPhase(SystemPhase.FixedSimulation)]
            public struct LocalSystem:ISystem {
                public void Update(ref LocalComp Comp){ Comp.Value++; }
            }
            """;

        var LibraryRef=CompileToReference("ExternalLib",LibrarySource);
        var UnmarkedRef=CompileToReference("PlainLib",UnmarkedSource);

        var GameCompilation=CSharpCompilation.Create(
            "SampleGame",
            [CSharpSyntaxTree.ParseText(GameSource,GameSystemParallelAnalyzerSpec.Options),..GameSystemParallelAnalyzerSpec.Engine.Value],
            [..GameSystemParallelAnalyzerSpec.References.Value,LibraryRef,UnmarkedRef],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,nullableContextOptions:NullableContextOptions.Enable));

        var Result=CSharpGeneratorDriver.Create([new GameSystemGenerator().AsSourceGenerator()],parseOptions:GameSystemParallelAnalyzerSpec.Options)
            .RunGenerators(GameCompilation)
            .GetRunResult();

        Assert.All(Result.Results,static Generator=>Assert.Null(Generator.Exception));
        Assert.Empty(Result.Diagnostics.Where(static Diagnostic=>Diagnostic.Severity==DiagnosticSeverity.Error));

        var LoopText=Result.GeneratedTrees.Single(static Tree=>Path.GetFileName(Tree.FilePath)=="GameSystem.Loop.g.cs").ToString();
        var TypesText=Result.GeneratedTrees.Single(static Tree=>Path.GetFileName(Tree.FilePath)=="GameSystem.Types.g.cs").ToString();
        var WorldText=Result.GeneratedTrees.Single(static Tree=>Path.GetFileName(Tree.FilePath)=="GameSystem.World.g.cs").ToString();

        Assert.Contains("global::ExternalLib.ExternalTickSystem",LoopText,StringComparison.Ordinal);
        Assert.Contains("global::Sample.LocalSystem",LoopText,StringComparison.Ordinal);
        Assert.DoesNotContain("IgnoredSystem",LoopText,StringComparison.Ordinal);
        Assert.Contains("global::ExternalLib.ExtraTag",WorldText,StringComparison.Ordinal);
        Assert.Contains("global::ExternalLib.SpawnedMarker",TypesText,StringComparison.Ordinal);
        Assert.DoesNotContain("IgnoredComp",TypesText,StringComparison.Ordinal);
        Assert.DoesNotContain("IgnoredComp",WorldText,StringComparison.Ordinal);
    }

    private static MetadataReference CompileToReference(string AssemblyName,string Source){
        var Compilation=CSharpCompilation.Create(
            AssemblyName,
            [CSharpSyntaxTree.ParseText(Source,GameSystemParallelAnalyzerSpec.Options),..GameSystemParallelAnalyzerSpec.Engine.Value],
            GameSystemParallelAnalyzerSpec.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,nullableContextOptions:NullableContextOptions.Enable));
        using var Stream=new MemoryStream();
        var Emit=Compilation.Emit(Stream);
        Assert.True(Emit.Success,string.Join("\n",Emit.Diagnostics.Where(static Diagnostic=>Diagnostic.Severity==DiagnosticSeverity.Error)));
        Stream.Position=0;
        return MetadataReference.CreateFromImage(Stream.ToArray());
    }
}
