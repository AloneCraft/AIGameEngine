using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AIGameEngine.CodeAnalysis.Tests;

/// <summary>システムと構成が増えても、1 つのメソッドに処理が集まらないか。集まると、AOT のスタックが大きくなってビルドが止まる。</summary>
public sealed class GameSystemLoopEmitterSpec{
    [Fact,Trait("Category","Unit")]
    public void Emit(){
        const int Count=40;
        var Each=string.Concat(Enumerable.Range(0,Count).Select(static Index=>string.Create(CultureInfo.InvariantCulture,$$"""
            public struct P{{Index}} { public int Value; }
            [SystemPhase(SystemPhase.FixedSimulation)]
            public struct S{{Index}}:ISystem { public void Spawn(ref A A,ref P{{Index}} Part){} public void Update(ref P{{Index}} Part,ref State State){} }

            """)));
        //どの構成にも当てはまるシステムを 1 つ足す
        var (Loop,_)=GameSystemParallelAnalyzerSpec.GenerateSystems(Each
            +"[SystemPhase(SystemPhase.FixedSimulation)]\npublic struct Every:ISystem { public void Update(ref A A,ref State State){} }\n");
        var Methods=CSharpSyntaxTree.ParseText(Loop,GameSystemParallelAnalyzerSpec.Options).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(static Method=>Method.Identifier.Text.StartsWith("Run",StringComparison.Ordinal))
            .ToDictionary(static Method=>Method.Identifier.Text,static Method=>Method.DescendantNodes().OfType<ForStatementSyntax>().Count(),StringComparer.Ordinal);
        Assert.Equal(0,Methods["RunPhase"]);
        Assert.InRange(Methods.Values.Max(),1,16);
        //分けても、行のループは 1 つも減らない。S0〜S39 は自分の部品を持つ 2 つの構成、Every は A を持つ全部の構成を回す
        Assert.Equal(Count*2,Regex.Count(Loop,@"Systems\.S\d+\.Update\(ref State\.World\."));
        Assert.True(Loop.Split("Systems.Every.Update(").Length-1>Count);
    }
}
