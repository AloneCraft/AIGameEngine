using CSharpGameEngine.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AIGameEngine.Authoring.Tests;

/// <summary>編集した結果の C# を、本物の生成器に通す。</summary>
public sealed class BehaviorGraphBuild{
    private const string G="Sample.見張り";
    private const string Types=
        """
        using CSharpGameEngine.Runtime.Behaviour;
        namespace Sample;
        public struct 視界{ public int 距離;public int 東; }
        public struct 記憶{ public int 回数; }
        public struct 追う:IBehaviorAction{ public int 速さ;public BehaviorResult Result{get;set;} }
        public struct 歩く:IBehaviorAction{ public int 行き先;public BehaviorResult Result{get;set;} }
        """;

    /// <summary>空のファイルから、操作だけで見本のグラフを作る。</summary>
    [Fact,Trait("Category","Unit")]public void FromNothing(){
        BehaviorGraphEditingOf(out var Editing);
        Assert.Equal(
            """
            using CSharpGameEngine.Runtime.Behaviour;
            using static CSharpGameEngine.Runtime.Behaviour.BehaviorNodes;
            namespace Sample;
            public partial struct 見張り:IBehaviorGraph{
                static ref readonly 視界 B=>ref Read<視界>();
                static ref 記憶 M=>ref Write<記憶>();
                public static BehaviorNode Root=>Selector(追跡,巡回);
                static BehaviorNode 追跡=>Do<追う>().When(B.距離<5);
                static BehaviorNode 巡回=>Sequence(東へ,Wait1,数える);
                static BehaviorNode Wait1=>Wait(2);
                static BehaviorNode 数える=>Set(ref M.回数,M.回数+1);
                static BehaviorNode 東へ=>Do(new 歩く{行き先=B.東});
            }

            """.ReplaceLineEndings("\n"),Editing.Text);
        Assert.All(Editing.Graph(G).Nodes,static Node=>Assert.Empty(Node.Problems));
        Assert.Empty(Diagnostics(Editing.Text));
    }
    private static void BehaviorGraphEditingOf(out Authoring.BehaviorGraphEditing Editing){
        Editing=new("namespace Sample;\n");
        Editing.AddGraph("見張り");
        Editing.Load(Editing.Text.Replace("    public static BehaviorNode Root","    static ref readonly 視界 B=>ref Read<視界>();\n    static ref 記憶 M=>ref Write<記憶>();\n    public static BehaviorNode Root",StringComparison.Ordinal));
        Editing.Rename(G,Editing.AddNode(G,"Do",new Dictionary<string,string>{["Action"]="追う"},Parent:"Root"),"追跡");
        Editing.SetValue(G,"追跡","When","B.距離<5");
        Editing.Rename(G,Editing.AddNode(G,"Sequence",Parent:"Root"),"巡回");
        Editing.AddNode(G,"Wait",new Dictionary<string,string>{["Seconds"]="2"},Parent:"巡回");
        Editing.Rename(G,Editing.AddNode(G,"Set",new Dictionary<string,string>{["Target"]="M.回数",["Value"]="M.回数+1"},Parent:"巡回"),"数える");
        Editing.Rename(G,Editing.AddNode(G,"Do",new Dictionary<string,string>{["Action"]="歩く",["Start"]="new 歩く{行き先=B.東}"}),"東へ");
        Editing.Connect(G,"巡回","東へ",0);
    }

    /// <summary>全部の種類と、操作の後の書き方が、生成器にも同じ意味で読める。</summary>
    [Fact,Trait("Category","Unit")]public void EveryWord(){
        BehaviorGraphEditingOf(out var Editing);
        foreach(var (Word,Key,Value) in new[]{("Parallel","",""),("Repeat","Times","3"),("Invert","",""),("Cooldown","Seconds","1"),("Timeout","Seconds","2")}){
            var Name=Editing.AddNode(G,Word,Key.Length==0?null:new Dictionary<string,string>{[Key]=Value},Parent:"Root");
            Editing.AddNode(G,"Condition",new Dictionary<string,string>{["Condition"]="B.距離<9"},Parent:Name);
        }
        Editing.SetValue(G,"Parallel1","Success","BehaviorCount.Any");
        Editing.SetValue(G,"Repeat1","Until","BehaviorResult.Success");
        Editing.SetValue(G,"追跡","Abort","BehaviorAbort.Lower");
        Assert.All(Editing.Graph(G).Nodes,static Node=>Assert.Empty(Node.Problems));
        Assert.Empty(Diagnostics(Editing.Text));
        //子を外して別の子をつないでも、設定の意味は変わらない
        Editing.Disconnect(G,"Condition2");
        Editing.Connect(G,"Repeat1","Condition2");
        Editing.SetValue(G,"Repeat1","Times","");
        Assert.Empty(Diagnostics(Editing.Text));
        //名前を変えて保存した後も読める
        Editing.MarkSaved();
        Editing.Rename(G,"Wait1","一息");
        Assert.Contains("[FormerName(\"Wait1\")]",Editing.Text,StringComparison.Ordinal);
        Assert.Empty(Diagnostics(Editing.Text));
    }

    /// <summary>画面の間違いと、生成器の間違いが、同じノードに付く。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData("巡回","static BehaviorNode 巡回=>Sequence();")]
    [InlineData("巡回","static BehaviorNode 巡回=>Sequence(Wait(1));")]
    [InlineData("巡回","static BehaviorNode 巡回=>Wait(1).When(true).When(true);")]
    [InlineData("巡回","static BehaviorNode 巡回=>Sequence(Root);")]
    [InlineData("巡回","static BehaviorNode 巡回=>Wait(-1);")]
    [InlineData("Wait1","static BehaviorNode 巡回=>Sequence(東へ);")]
    public void SameNode(string Node,string Line){
        BehaviorGraphEditingOf(out var Editing);
        Editing.Load(Editing.Text.Replace("static BehaviorNode 巡回=>Sequence(東へ,Wait1,数える);",Line,StringComparison.Ordinal));
        Assert.NotEmpty(Editing.Graph(G).Find(Node)!.Problems);
        //間違いのある所を比べる。間違いが無ければ、つないでいない警告を比べる。書き方の間違いがあると、生成器は警告まで進まない
        var Errors=Editing.Graph(G).Nodes.Any(static Item=>Item.HasError);
        var Own=Editing.Graph(G).Nodes.Where(Item=>Errors?Item.HasError:Item.Problems.Count>0).Select(static Item=>Item.Name).ToArray();
        var Found=Diagnostics(Editing.Text);
        Editing.Load(Editing.Text+"\n");
        Editing.ShowDiagnostics("G.cs",Found);
        Assert.Equal(Own,Editing.Graph(G).Nodes.Where(Item=>Item.Problems.Any(Problem=>Problem.IsWarning!=Errors&&Problem.Text.StartsWith("BEHAVIOR",StringComparison.Ordinal))).Select(static Item=>Item.Name));
    }

    private static readonly CSharpParseOptions Options=new(LanguageVersion.Preview);
    private static readonly Lazy<SyntaxTree[]> Engine=new(static()=>[..typeof(BehaviorGraphBuild).Assembly.GetManifestResourceNames().Where(static Name=>Name.StartsWith("Entities/",StringComparison.Ordinal)||Name.StartsWith("Behaviour/",StringComparison.Ordinal)).Select(static Name=>{
        using StreamReader Reader=new(typeof(BehaviorGraphBuild).Assembly.GetManifestResourceStream(Name)!);
        return CSharpSyntaxTree.ParseText(Reader.ReadToEnd(),Options);
    }),CSharpSyntaxTree.ParseText("global using System; global using System.IO; global using System.Linq; global using System.Collections.Generic; global using System.Threading; global using System.Threading.Tasks; global using CSharpGameEngine.Numerics;",Options)]);
    private static readonly Lazy<MetadataReference[]> References=new(static()=>[..((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Where(static Item=>Path.GetFileNameWithoutExtension(Item) is { } Name&&(Name.StartsWith("System",StringComparison.Ordinal)||Name is "mscorlib" or "netstandard" or "Contracts" or "Contracts.Shared" or "Numerics" or "Execution"))
        .Select(static Item=>MetadataReference.CreateFromFile(Item))]);
    /// <summary>生成器の知らせと、渡した C# の間違い。</summary>
    private static CompilerDiagnostic[] Diagnostics(string Text){
        var Tree=CSharpSyntaxTree.ParseText(Text,Options,"/game/G.cs");
        var Compilation=CSharpCompilation.Create("Sample",[Tree,CSharpSyntaxTree.ParseText(Types,Options),..Engine.Value],References.Value,new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,nullableContextOptions:NullableContextOptions.Enable));
        var Result=CSharpGeneratorDriver.Create([new GameSystemGenerator().AsSourceGenerator()],parseOptions:Options).RunGenerators(Compilation).GetRunResult();
        Assert.All(Result.Results,static Generator=>Assert.Null(Generator.Exception));
        var Errors=Compilation.AddSyntaxTrees(Result.GeneratedTrees).GetSemanticModel(Tree).GetDiagnostics().Where(static Item=>Item.Severity==DiagnosticSeverity.Error);
        return [..Result.Diagnostics.Where(static Item=>Item.Severity>=DiagnosticSeverity.Warning).Concat(Errors).Select(static Item=>{
            var At=Item.Location.GetLineSpan();
            return new CompilerDiagnostic(At.Path,At.StartLinePosition.Line+1,At.StartLinePosition.Character+1,Item.Severity==DiagnosticSeverity.Error?"error":"warning",Item.Id,Item.GetMessage(System.Globalization.CultureInfo.InvariantCulture));
        })];
    }
}
