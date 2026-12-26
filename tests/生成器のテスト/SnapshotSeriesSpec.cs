using CSharpGameEngine.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
namespace CSharpGameEngine.CodeAnalysis.Tests;
/// <summary>保存できる並びだけを受け付け、ほかの並びはビルドの誤りにするか。</summary>
public sealed class SnapshotSeriesSpec {
    [Theory,Trait("Category","Unit")]
    [InlineData("FixedScalar<Q32_32>[]",true)]
    [InlineData("FixedScalar<Q64_64>[]?",true)]
    [InlineData("FixedScalar<Q96_96>[]?",true)]
    [InlineData("FixedScalar<Q32_32>[][]",false)]
    [InlineData("FixedScalar<Q32_32>[,]",false)]
    [InlineData("LogicalScalar[]",false)]
    [InlineData("int[]",false)]
    [InlineData("List<FixedScalar<Q32_32>>",false)]
    public void OnlyOneDimensionalFixedScalarsAreSaved(string Type,bool Accepted){
        var Source="using CSharpGameEngine.Entities;\nnamespace Sample;\npublic struct Series { public "+Type+" Values; }\n"
            +"public struct Subject:ISystem { public void Spawn(ref Series Series){} }\n"
            +"public static class Saver { public static byte[] Save(World World)=>World.CaptureSnapshot(1,\"\"); }";
        var Compilation=CSharpCompilation.Create("Sample",[CSharpSyntaxTree.ParseText(Source,GameSystemParallelAnalyzerSpec.Options),..GameSystemParallelAnalyzerSpec.Engine.Value],GameSystemParallelAnalyzerSpec.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,nullableContextOptions:NullableContextOptions.Enable));
        var Result=CSharpGeneratorDriver.Create([new GameSystemGenerator().AsSourceGenerator()],parseOptions:GameSystemParallelAnalyzerSpec.Options).RunGenerators(Compilation).GetRunResult();
        var Refused=Result.Diagnostics.Where(static Diagnostic=>Diagnostic.Id=="SYSGEN044").ToArray();
        if(Accepted){
            Assert.Empty(Refused);
            var Saved=Result.GeneratedTrees.Single(static Tree=>Path.GetFileName(Tree.FilePath)=="GameSystem.Snapshot.g.cs");
            Assert.Empty(Compilation.AddSyntaxTrees(Result.GeneratedTrees).GetSemanticModel(Saved).GetDiagnostics().Where(static Diagnostic=>Diagnostic.Severity>=DiagnosticSeverity.Warning));
        }else{
            Assert.Contains("Sample.Series",Assert.Single(Refused).GetMessage());
        }
    }
}
