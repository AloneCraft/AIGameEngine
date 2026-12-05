using System.Reflection;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
namespace AIGameEngine.Authoring.Tests;
public sealed class HistoricalWatchProbe{
    [Fact,Trait("Category","Unit")]public void ReadsOriginalValuesAtRepeatedSourceLocations(){
        const string Source="""
            public sealed class Enemy {
                public int Hp { get; set; } = 80;
            }

            public static class Game {
                public static readonly System.Collections.Generic.List<string> Records = new();

                private static void ApplyDamage(Enemy target,int damage) {
                    target.Hp -= damage;
                }

                public static void Run() {
                    var target = new Enemy();
                    ApplyDamage(target,10);
                    ApplyDamage(target,999);
                    ApplyDamage(target,20);
                }
            }
            """;
        var Tree=CSharpSyntaxTree.ParseText(Source,path:"Damage.cs");
        var References=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator).Select(Path=>MetadataReference.CreateFromFile(Path));
        var Compilation=CSharpCompilation.Create("TraceProbe",[Tree],References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var Model=Compilation.GetSemanticModel(Tree);
        var Root=Tree.GetRoot();
        // 試作の対象はサンプル中の独立した式文。検索する行や変数は実行後に選ぶ。
        var Rewritten=Root.ReplaceNodes(Root.DescendantNodes().OfType<ExpressionStatementSyntax>(),(Statement,_)=>{
            var Line=Statement.GetLocation().GetLineSpan().StartLinePosition.Line+1;
            var Assigned=Model.AnalyzeDataFlow(Statement)!.DefinitelyAssignedOnEntry;
            var Variables=Model.LookupSymbols(Statement.SpanStart)
                .Where(Symbol=>Symbol is IParameterSymbol or ILocalSymbol&&Assigned.Contains(Symbol,SymbolEqualityComparer.Default))
                .OrderBy(Symbol=>Symbol.Name,StringComparer.Ordinal).Select(Symbol=>Symbol.Name).ToArray();
            return Trace(Statement,Line,Variables);
        });
        Compilation=Compilation.ReplaceSyntaxTree(Tree,Tree.WithRootAndOptions(Rewritten,Tree.Options));
        using var Image=new MemoryStream();
        var Emit=Compilation.Emit(Image);
        Assert.True(Emit.Success,string.Join(Environment.NewLine,Emit.Diagnostics));
        var Game=Assembly.Load(Image.ToArray()).GetType("Game")!;
        Game.GetMethod("Run")!.Invoke(null,null);
        var Records=(List<string>)Game.GetField("Records")!.GetValue(null)!;
        var Entries=Records.Select(Record=>JsonSerializer.Deserialize<JsonElement>(Record)).ToArray();
        var Assignment=Root.DescendantNodes().OfType<ExpressionStatementSyntax>()
            .Single(Statement=>Statement.Expression.IsKind(SyntaxKind.SubtractAssignmentExpression));
        var DamageLine=Assignment.GetLocation().GetLineSpan().StartLinePosition.Line+1;
        var DamageEntries=Entries.Where(Entry=>Entry.GetProperty("Line").GetInt32()==DamageLine).ToArray();
        Assert.Equal(6,DamageEntries.Length);
        var Match=Assert.Single(DamageEntries,Entry=>Entry.GetProperty("Phase").GetString()=="before"
            &&Entry.GetProperty("damage").GetInt32()>100);
        Assert.Equal(70,Match.GetProperty("target").GetProperty("Hp").GetInt32());
        Assert.Equal(-929,DamageEntries[3].GetProperty("target").GetProperty("Hp").GetInt32());
    }
    private static BlockSyntax Trace(ExpressionStatementSyntax Statement,int Line,string[]Variables){
        StatementSyntax Capture(string Phase){
            var Fields=new List<string>{$"Line = {Line}",$"Phase = \"{Phase}\""};
            Fields.AddRange(Variables);
            return SyntaxFactory.ParseStatement(
                $"Records.Add(global::System.Text.Json.JsonSerializer.Serialize(new {{ {string.Join(", ",Fields)} }}));");
        }
        return SyntaxFactory.Block(Capture("before"),Statement,Capture("after"));
    }
}
