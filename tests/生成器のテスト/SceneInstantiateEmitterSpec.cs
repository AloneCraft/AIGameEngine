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
        public struct C1 { public int Value; /*Wide*/ }
        public struct C2 { public long Value; /*Wide*/ }
        public struct C3 { public float Value; }
        public struct C4 { public double Value; }
        public struct C5 { public int Value; }
        public static class Runner {
            /// <summary>作った物のうち、親が「(番号-1)/3 の物」になっている子の数。</summary>
            public static int CountChildrenWithTheRightParent(){
                var World=new CSharpGameEngine.Entities.World();
                Scenes.Level.Instantiate(ref World);
                Scenes.Level.InstantiateDeferred(ref World);
                var State=new CSharpGameEngine.Entities.State();
                World.PlaybackStructuralChanges(ref State);
                var Right=0;
                for(var Index=0;Index<10000;Index++){
                    for(var Generation=0U;Generation<4;Generation++){
                        var Entity=new CSharpGameEngine.Entities.Entity(Index,Generation);
                        if(!World.IsAlive(Entity)||!World.TryGetComponent(Entity,out C1 Value)||Value.Value==0){ continue; }
                        if(World.TryGetComponent(Entity,out CSharpGameEngine.Entities.Parent Parent)
                            &&World.TryGetComponent(Parent.Value,out C1 Above)&&Above.Value==(Value.Value-1)/3){ Right++; }
                    }
                }
                return Right;
            }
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
    [InlineData(3,0)]
    [InlineData(1000,0)]
    // 1 つの物あたりの値が大きいと、1000 個でも分けない生成処理はスタックに収まらない。
    [InlineData(1000,48)]
    [InlineData(10000,0)]
    public void Emit(int Nodes,int ExtraFields){
        // 生成した処理を、ゲームの主スレッドと同じ大きさ（1.5 MB）のスタックで動かす。収まらなければ、この試験の実行ごと落ちる。
        var Run=Compile(Scene(Nodes),ExtraFields).GetType("Sample.Runner",throwOnError:true)!.GetMethod("Run")!;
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

    [Theory,Trait("Category","Unit")]
    // 分けない数、分ける境目、何回も分ける数。親と子が別の関数に入る。
    [InlineData(31)]
    [InlineData(33)]
    [InlineData(200)]
    public void ParentsAcrossSplitMethods(int Nodes){
        var Run=Compile(NestedScene(Nodes),0).GetType("Sample.Runner",throwOnError:true)!.GetMethod("CountChildrenWithTheRightParent")!;
        Assert.Equal((Nodes-1)*2,(int)Run.Invoke(null,null)!);
    }

    /// <summary>
    /// 部品、構成、物が増えても、生成したメソッドのローカル変数と World の大きさが増え続けないか。
    /// どちらかが増え続けると、AOT のスタックが大きくなり、ゲームが育った所でビルドが止まる。
    /// </summary>
    [Fact,Trait("Category","Unit")]
    public void LocalsDoNotGrow(){
        var (SmallLocals,SmallFields)=Measure(12);
        var (LargeLocals,LargeFields)=Measure(60);
        Assert.InRange(LargeLocals.Count,1,SmallLocals.Count);
        Assert.InRange(LargeFields,1,SmallFields);

        static ((string Method,int Count) Locals,int Fields) Measure(int Parts){
            var Code="using CSharpGameEngine.Entities;\nnamespace Sample;\n"+string.Concat(Enumerable.Range(0,Parts).Select(static Index=>string.Create(CultureInfo.InvariantCulture,$"public struct P{Index} {{ public int Value; }}\n")));
            // 部品が 3 つの構成を部品の数だけ作り、それぞれを 6 個ずつ置く。
            var Children=string.Join(",",Enumerable.Range(0,Parts*6).Select(Index=>string.Create(CultureInfo.InvariantCulture,$$$"""
                {"id":"00000000-0000-0000-0001-{{{Index:D12}}}","name":"N{{{Index}}}","components":[
                {"type":"Sample.P{{{Index%Parts}}}","members":{"Value":{{{Index}}}}},{"type":"Sample.P{{{(Index+1)%Parts}}}","members":{"Value":{{{Index}}}}}],"children":[]}
                """)));
            var Built=CompileWith(Code,$$$"""
                {"schemaVersion":3,"namespace":"Sample.Scenes","className":"Level",
                "root":{"id":"00000000-0000-0000-0000-000000000001","name":"Level","components":[{"type":"CSharpGameEngine.Entities.Transform","members":{} }],"children":[{{{Children}}}]}}
                """,0);
            const BindingFlags Declared=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly;
            var World=Built.GetType("CSharpGameEngine.Entities.World",throwOnError:true)!;
            MethodBase[]Methods=[..World.GetMethods(Declared),..World.GetConstructors(Declared),..Built.GetType("Sample.Scenes.Level",throwOnError:true)!.GetMethods(Declared)];
            return (Methods.Select(static Method=>(Method.Name,Method.GetMethodBody()?.LocalVariables.Count??0)).MaxBy(static Item=>Item.Item2),
                World.GetFields(Declared).Count(static Field=>!Field.IsStatic));
        }
    }

    /// <summary>番号 i の物の親が (i-1)/3 の、入れ子の場面。</summary>
    private static string NestedScene(int Nodes){
        string Node(int Index)=>string.Create(CultureInfo.InvariantCulture,$$$"""
            {"id":"00000000-0000-0000-0001-{{{Index:D12}}}","name":"N{{{Index}}}","components":[
            {"type":"CSharpGameEngine.Entities.Transform","members":{} },{"type":"Sample.C1","members":{"Value":{{{Index}}}}}],
            "children":[{{{string.Join(",",Enumerable.Range(Index*3+1,3).Where(Child=>Child<Nodes).Select(Node))}}}]}
            """);
        return $$$"""
            {"schemaVersion":3,"namespace":"Sample.Scenes","className":"Level",
            "root":{"id":"00000000-0000-0000-0000-000000000001","name":"Level","components":[],"children":[{{{Node(0)}}}]}}
            """;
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

    /// <summary>場面のファイルを解析器に通し、報告された誤りを返す。</summary>
    internal static async Task<ImmutableArray<Diagnostic>>Analyze(params (string Name,string Json)[] Scenes){
        var Project=Path.GetTempPath();
        return await Prepare(0).WithAnalyzers([new SceneJsonDslAnalyzer()],
            new AnalyzerOptions([..Scenes.Select(Scene=>new Text(Path.Combine(Project,"Scenes",Scene.Name+".json"),Scene.Json))],new ProjectOptions(Project))).GetAnalyzerDiagnosticsAsync();
    }

    /// <summary>無い素材を場面に書いたら知らせる。ただし、プラグインが組み立ての途中で作ると申告した拡張子は、無くても知らせない。</summary>
    [Fact,Trait("Category","Unit")]
    public void ReportMissing(){
        const string Json="""{"schemaVersion":3,"nodes":[{"id":"a","name":"Assets/Destruction/A.cgefracture","components":{}},{"id":"b","name":"Assets/B.wav","components":{}}]}""";
        static string[] Missing(string?Cooked){
            var Project=Path.GetTempPath();
            var Driver=CSharpGeneratorDriver.Create([new GameSystemGenerator().AsSourceGenerator()],
                [new Text(Path.Combine(Project,"Scenes","Level.json"),Json)],GameSystemParallelAnalyzerSpec.Options,new ProjectOptions(Project,Cooked)).RunGenerators(Prepare(0));
            return [.. Driver.GetRunResult().Diagnostics.Where(static Diagnostic=>Diagnostic.Id=="SCENE208").Select(static Diagnostic=>Diagnostic.GetMessage(CultureInfo.InvariantCulture).Split('\'')[1]).Order(StringComparer.Ordinal)];
        }
        Assert.Equal(["Assets/B.wav","Assets/Destruction/A.cgefracture"],Missing(null));
        Assert.Equal(["Assets/B.wav"],Missing("|.cgefracture"));
    }

    private static CSharpCompilation Prepare(int ExtraFields,string?Code=null){
        var Extra=string.Concat(Enumerable.Range(0,ExtraFields).Select(static Index=>string.Create(CultureInfo.InvariantCulture,$"public long Extra{Index};")));
        return CSharpCompilation.Create("SceneSample"+Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText((Code??Source).Replace("/*Wide*/",Extra,StringComparison.Ordinal),GameSystemParallelAnalyzerSpec.Options),CSharpSyntaxTree.ParseText("global using Logical=Logical128;",GameSystemParallelAnalyzerSpec.Options),..GameSystemParallelAnalyzerSpec.Engine.Value],
            GameSystemParallelAnalyzerSpec.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,nullableContextOptions:NullableContextOptions.Enable,allowUnsafe:true,optimizationLevel:OptimizationLevel.Release));
    }

    internal static Assembly Compile(string Json,int ExtraFields,params (string Name,string Json)[] Others)=>CompileWith(null,Json,ExtraFields,Others);

    /// <param name="Code">場面と一緒に組み立てるゲームのコード。無ければ、このファイルの物を使う。</param>
    internal static Assembly CompileWith(string?Code,string Json,int ExtraFields,params (string Name,string Json)[] Others){
        var Compilation=Prepare(ExtraFields,Code);
        var Project=Path.GetTempPath();
        var Driver=CSharpGeneratorDriver.Create([new GameSystemGenerator().AsSourceGenerator()],
            [new Text(Path.Combine(Project,"Scenes","Level.json"),Json),..Others.Select(Scene=>new Text(Path.Combine(Project,"Scenes",Scene.Name+".json"),Scene.Json))],GameSystemParallelAnalyzerSpec.Options,new ProjectOptions(Project)).RunGenerators(Compilation);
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

    private sealed class ProjectOptions(string Directory,string?Cooked=null):AnalyzerConfigOptionsProvider {
        private readonly AnalyzerConfigOptions Global=new Values(Directory,Cooked);
        public override AnalyzerConfigOptions GlobalOptions=>this.Global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree Tree)=>this.Global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText TextFile)=>this.Global;
        private sealed class Values(string Directory,string?Cooked):AnalyzerConfigOptions {
            public override bool TryGetValue(string Key,[NotNullWhen(true)]out string?Value){
                Value=Key switch{ "build_property.ProjectDir"=>Directory,"build_property.CgeCookedAssetExtensions"=>Cooked,_=>null };
                return Value is not null;
            }
        }
    }
}
