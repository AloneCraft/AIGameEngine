using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace CSharpGameEngine.CodeAnalysis.Tests;

/// <summary>物が多い場面でも、生成した生成処理が動くか。</summary>
public sealed class SceneInstantiateEmitterSpec {
    private const string Source="""
        using CSharpGameEngine.Entities;
        namespace Sample;
        public struct C1 { public int Value; }
        public struct C2 { public long Value; }
        public struct C3 { public float Value; }
        public struct C4 { public double Value; }
        public struct C5 { public int Value; }
        public static class Runner {
            public static int Run(){
                var World=new CSharpGameEngine.Entities.World();
                Scenes.Level.Instantiate(ref World);
                var Immediate=World.GetStatistics().AliveEntityCount;
                Scenes.Level.InstantiateDeferred(ref World);
                var State=new CSharpGameEngine.Entities.State();
                World.PlaybackStructuralChanges(ref State);
                return World.GetStatistics().AliveEntityCount*100000+Immediate;
            }
        }
        """;

    [Theory,Trait("Category","Unit")]
    [InlineData(3)]
    [InlineData(1000)]
    [InlineData(10000)]
    public void Emit(int Nodes){
        // 生成した処理を、ゲームの主スレッドと同じ大きさ（1.5 MB）のスタックで動かす。収まらなければ、この試験の実行ごと落ちる。
        var Run=Compile(Scene(Nodes)).GetType("Sample.Runner",throwOnError:true)!.GetMethod("Run")!;
        var Result=0;
        Exception?Failure=null;
        var Thread=new Thread(()=>{
            try { Result=(int)Run.Invoke(null,null)!; }catch(Exception Error){ Failure=Error; }
        },3<<19);
        Thread.Start();
        Thread.Join();
        Assert.Null(Failure);
        Assert.Equal((Nodes+1)*2*100000+Nodes+1,Result);
    }

    private static string Scene(int Nodes){
        var Children=new StringBuilder();
        for(var Index=0;Index<Nodes;Index++){
            if(Index>0){ Children.Append(','); }
            Children.Append(CultureInfo.InvariantCulture,$$$"""
                {"id":"00000000-0000-0000-0001-{{{Index:D12}}}","name":"N{{{Index}}}","components":[
                {"type":"CSharpGameEngine.Entities.Transform","members":{"Position":{"R":{{{Index}}},"U":0,"F":0} } },
                {"type":"Sample.C1","members":{"Value":{{{Index}}}}},{"type":"Sample.C2","members":{}},{"type":"Sample.C3","members":{}},
                {"type":"Sample.C4","members":{}},{"type":"Sample.C5","members":{}}],"children":[]}
                """);
        }
        return $$$"""
            {"schemaVersion":3,"namespace":"Sample.Scenes","className":"Level",
            "root":{"id":"00000000-0000-0000-0000-000000000001","name":"Level","components":[],"children":[{{{Children}}}]}}
            """;
    }

    private static Assembly Compile(string Json){
        var Compilation=CSharpCompilation.Create("SceneSample"+Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(Source,GameSystemParallelAnalyzerSpec.Options),CSharpSyntaxTree.ParseText("global using Logical=Logical128;",GameSystemParallelAnalyzerSpec.Options),..GameSystemParallelAnalyzerSpec.Engine.Value],
            GameSystemParallelAnalyzerSpec.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,nullableContextOptions:NullableContextOptions.Enable,allowUnsafe:true,optimizationLevel:OptimizationLevel.Release));
        var Project=Path.GetTempPath();
        var Driver=CSharpGeneratorDriver.Create([new GameSystemGenerator().AsSourceGenerator()],
            [new Text(Path.Combine(Project,"Scenes","Level.json"),Json)],GameSystemParallelAnalyzerSpec.Options,new ProjectOptions(Project)).RunGenerators(Compilation);
        var Result=Driver.GetRunResult();
        Assert.Empty(Result.Diagnostics.Where(static Diagnostic=>Diagnostic.Severity==DiagnosticSeverity.Error));
        // 場面の生成に要るファイルだけを組み立てる。ほかの生成コードは実行部（src/Runtime など）を呼ぶ。
        var Needed=Result.GeneratedTrees.Where(static Tree=>Path.GetFileName(Tree.FilePath) is { }Name
            &&(Name.EndsWith(".Scene.g.cs",StringComparison.Ordinal)||Name is "GameSystem.Types.g.cs" or "GameSystem.World.g.cs" or "GameSystem.Snapshot.g.cs"));
        var Complete=Compilation.AddSyntaxTrees(Needed);
        // 部品以外の機能で使う JSON の型は、別の生成器が作る。ここでは、それを持つファイルを外す。
        Complete=Complete.RemoveSyntaxTrees(Complete.SyntaxTrees.Where(static Tree=>Tree.ToString().Contains("JsonSerializerContext",StringComparison.Ordinal)));
        Complete=Complete.AddSyntaxTrees(CSharpSyntaxTree.ParseText("namespace CSharpGameEngine.Entities; internal static class SpatialDebugHub { public static void EnsureStarted(){} public static void Prefer(object World){} public static void Publish(object World,object Index){} }",GameSystemParallelAnalyzerSpec.Options));
        using var Stream=new MemoryStream();
        var Emitted=Complete.Emit(Stream);
        Assert.True(Emitted.Success,string.Join("\n",Emitted.Diagnostics.Where(static Diagnostic=>Diagnostic.Severity==DiagnosticSeverity.Error).Take(10)));
        Stream.Position=0;
        return AssemblyLoadContext.Default.LoadFromStream(Stream);
    }

    private sealed class Text(string FilePath,string Content):AdditionalText {
        public override string Path=>FilePath;
        public override SourceText GetText(CancellationToken CancellationToken=default)=>SourceText.From(Content,Encoding.UTF8);
    }

    private sealed class ProjectOptions(string Directory):AnalyzerConfigOptionsProvider {
        private readonly AnalyzerConfigOptions Global=new Values(Directory);
        public override AnalyzerConfigOptions GlobalOptions=>this.Global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree Tree)=>this.Global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText TextFile)=>this.Global;
        private sealed class Values(string Directory):AnalyzerConfigOptions {
            public override bool TryGetValue(string Key,[NotNullWhen(true)]out string?Value){
                Value=Key=="build_property.ProjectDir"?Directory:null;
                return Value is not null;
            }
        }
    }
}
