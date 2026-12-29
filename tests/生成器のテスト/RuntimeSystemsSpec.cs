using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AIGameEngine.CodeAnalysis.Tests;

/// <summary>エンジンの標準のシステム（Runtime.Core / Runtime.Ui / Effects / Physics）を対象の環境ごとに生成器へ渡し、実行順を確かめる。</summary>
public sealed class RuntimeSystemsSpec {
    private const string Usings="""
        global using System; global using System.IO; global using System.Linq; global using System.Collections.Generic; global using System.Net.Http; global using System.Threading; global using System.Threading.Tasks;
        global using AIGameEngine.Lighting; global using AIGameEngine.Runtime.Animation; global using AIGameEngine.Runtime.Character; global using AIGameEngine.Runtime.Lighting;
        global using Logical = Logical128;
        """;

    /// <summary>順番の指定に循環や誤りがなく、物の位置を描画へ渡した後に画面を出す。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData("Browser")]
    [InlineData("Android")]
    [InlineData("Windows")]
    public void Present(string Name){
        var (Order,Errors)=Generate(Name);
        Assert.True(Errors.Length==0,Name+": "+string.Join("\n",Errors));
        foreach(var NameOfSystem in new[]{"MovingMeshBuild","MovingModelsBuild","ScreenMaterialSubmit","SkinnedClothUpdate","ScreenSnapshotCollect"}){
            Assert.Contains("AIGameEngine.Runtime.Windows."+NameOfSystem,Order);
        }
        var Sync=Order.IndexOf("AIGameEngine.Runtime.Windows.TransformSync");
        var Present=Order.IndexOf("AIGameEngine.Runtime.Windows.Present");
        Assert.True(Sync>=0&&Present>Sync,$"{Name}: TransformSync は {Sync} 番目、Present は {Present} 番目");
    }

    /// <summary>位置を書くゲームのシステムは、指定が無ければ描画がカメラを取る前に動く。指定があれば、それを守る。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData("Browser")]
    [InlineData("Android")]
    [InlineData("Windows")]
    public void CameraFollow(string Name){
        const string Game="""
            using AIGameEngine.Entities;
            using AIGameEngine.Runtime.Windows;
            namespace Game;
            [SystemPhase(SystemPhase.Presentation)]
            public struct 追う:ISystem { public void Update(ref Transform Value){} }
            [SystemPhase(SystemPhase.Presentation)]
            [RunsAfter(typeof(CameraOriginSync))]
            public struct 後で:ISystem { public void Update(ref Transform Value){} }
            """;
        var (Order,Errors)=Generate(Name,Game);
        Assert.True(Errors.Length==0,Name+": "+string.Join("\n",Errors));
        var Load=Order.IndexOf("AIGameEngine.Runtime.Windows.LevelLoad");
        var Sync=Order.IndexOf("AIGameEngine.Runtime.Windows.CameraOriginSync");
        var Follow=Order.IndexOf("Game.追う");
        var Late=Order.IndexOf("Game.後で");
        Assert.True(Follow>=0&&Follow<Load&&Load<Sync&&Sync<Late,$"{Name}: 追う {Follow}、LevelLoad {Load}、CameraOriginSync {Sync}、後で {Late}");
    }

    /// <summary>生成されたループが動かす順の名前と、順番の指定の誤り（SYSGEN033～035）。</summary>
    private static (List<string>Order,Diagnostic[]Errors)Generate(string Name,string?Game=null){
        var Options=GameSystemParallelAnalyzerSpec.Options.WithPreprocessorSymbols("CGE_PLATFORM_"+Name.ToUpperInvariant());
        List<MetadataReference>References=[
            ..GameSystemParallelAnalyzerSpec.References.Value,
            MetadataReference.CreateFromFile(Path.Combine(AppContext.BaseDirectory,"Engine.dll")),
            MetadataReference.CreateFromFile(Path.Combine(AppContext.BaseDirectory,"World.dll")),
            MetadataReference.CreateFromFile(Path.Combine(AppContext.BaseDirectory,"Physics.dll")),
            MetadataReference.CreateFromFile(Path.Combine(AppContext.BaseDirectory,"Effects.dll")),
            MetadataReference.CreateFromFile(Path.Combine(AppContext.BaseDirectory,"Runtime.Ui.dll")),
            MetadataReference.CreateFromFile(Path.Combine(AppContext.BaseDirectory,"Runtime.Core.dll")),
        ];
        if(Name=="Browser"){
            References.Add(MetadataReference.CreateFromFile(Path.Combine(AppContext.BaseDirectory,"Runtime.Browser.dll")));
        }
        List<SyntaxTree>Trees=[CSharpSyntaxTree.ParseText(Usings,Options)];
        if(Game is not null){ Trees.Add(CSharpSyntaxTree.ParseText(Game,Options,"Game.cs")); }
        var Compilation=CSharpCompilation.Create("Sample",Trees,References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,nullableContextOptions:NullableContextOptions.Enable,allowUnsafe:true));
        var Result=CSharpGeneratorDriver.Create([new GameSystemGenerator().AsSourceGenerator()],parseOptions:Options).RunGenerators(Compilation).GetRunResult();
        Assert.All(Result.Results,static Generator=>Assert.Null(Generator.Exception));
        var Loop=Result.GeneratedTrees.Single(static Tree=>Path.GetFileName(Tree.FilePath)=="GameSystem.Loop.g.cs").ToString();
        return (
            [..Regex.Matches(Loop,"Measurement\\?\\.Begin\\(Phase, \"([^\"]*)\"\\)").SelectMany(static Match=>Match.Groups[1].Value.Split(" + "))],
            [..Result.Diagnostics.Where(static Diagnostic=>Diagnostic.Id is "SYSGEN033" or "SYSGEN034" or "SYSGEN035")]);
    }
}
