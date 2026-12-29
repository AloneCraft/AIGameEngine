using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CSharpGameEngine.CodeAnalysis.Tests;

/// <summary>エンジンの標準のシステム（src/Runtime）を対象の環境ごとに生成器へ渡し、実行順を確かめる。</summary>
public sealed class RuntimeSystemsSpec {
    private static readonly string[]HostFolders=["Android/","Browser/","Portable/"];
    private const string Usings="""
        global using System; global using System.IO; global using System.Linq; global using System.Collections.Generic; global using System.Net.Http; global using System.Threading; global using System.Threading.Tasks;
        global using CSharpGameEngine.Lighting; global using CSharpGameEngine.Runtime.Animation; global using CSharpGameEngine.Runtime.Character; global using CSharpGameEngine.Runtime.Lighting;
        global using Logical = Logical128;
        """;

    /// <summary>順番の指定に循環や誤りがなく、物の位置を描画へ渡した後に画面を出す。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData("Browser","Browser/","Portable/")]
    [InlineData("Android","Android/","Portable/")]
    [InlineData("Windows")]
    public void Present(string Name,params string[]Folders){
        var (Order,Errors)=Generate(Name,Folders);
        Assert.True(Errors.Length==0,Name+": "+string.Join("\n",Errors));
        var Sync=Order.IndexOf("CSharpGameEngine.Runtime.Windows.TransformSync");
        var Present=Order.IndexOf("CSharpGameEngine.Runtime.Windows.Present");
        Assert.True(Sync>=0&&Present>Sync,$"{Name}: TransformSync は {Sync} 番目、Present は {Present} 番目");
    }

    /// <summary>位置を書くゲームのシステムは、指定が無ければ描画がカメラを取る前に動く。指定があれば、それを守る。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData("Browser","Browser/","Portable/")]
    [InlineData("Android","Android/","Portable/")]
    [InlineData("Windows")]
    public void CameraFollow(string Name,params string[]Folders){
        const string Game="""
            using CSharpGameEngine.Entities;
            using CSharpGameEngine.Runtime.Windows;
            namespace Game;
            [SystemPhase(SystemPhase.Presentation)]
            public struct 追う:ISystem { public void Update(ref Transform Value){} }
            [SystemPhase(SystemPhase.Presentation)]
            [RunsAfter(typeof(CameraOriginSync))]
            public struct 後で:ISystem { public void Update(ref Transform Value){} }
            """;
        var (Order,Errors)=Generate(Name,Folders,Game);
        Assert.True(Errors.Length==0,Name+": "+string.Join("\n",Errors));
        var Load=Order.IndexOf("CSharpGameEngine.Runtime.Windows.LevelLoad");
        var Sync=Order.IndexOf("CSharpGameEngine.Runtime.Windows.CameraOriginSync");
        var Follow=Order.IndexOf("Game.追う");
        var Late=Order.IndexOf("Game.後で");
        Assert.True(Follow>=0&&Follow<Load&&Load<Sync&&Sync<Late,$"{Name}: 追う {Follow}、LevelLoad {Load}、CameraOriginSync {Sync}、後で {Late}");
    }

    /// <summary>生成されたループが動かす順の名前と、順番の指定の誤り（SYSGEN033～035）。</summary>
    private static (List<string>Order,Diagnostic[]Errors)Generate(string Name,string[]Folders,string?Game=null){
        var Options=GameSystemParallelAnalyzerSpec.Options.WithPreprocessorSymbols("CGE_PLATFORM_"+Name.ToUpperInvariant());
        var Assembly=typeof(RuntimeSystemsSpec).Assembly;
        List<SyntaxTree>Trees=[CSharpSyntaxTree.ParseText(Usings,Options)];
        if(Game is not null){ Trees.Add(CSharpSyntaxTree.ParseText(Game,Options,"Game.cs")); }
        foreach(var Resource in Assembly.GetManifestResourceNames()){
            var File=Resource.Replace('\\','/');
            if(!File.StartsWith("Entities/",StringComparison.Ordinal)&&!IsRuntime(File,Folders)){ continue; }
            using StreamReader Reader=new(Assembly.GetManifestResourceStream(Resource)!);
            Trees.Add(CSharpSyntaxTree.ParseText(Reader.ReadToEnd(),Options,File));
        }
        // D3D12 や Android の DLL は渡さないので、画面や音の型の一部は解決しない。システムの宣言と順番の指定は、ここにあるソースだけで決まる。
        var Compilation=CSharpCompilation.Create("Sample",Trees,
            [..GameSystemParallelAnalyzerSpec.References.Value,MetadataReference.CreateFromFile(Path.Combine(AppContext.BaseDirectory,"Engine.dll"))],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,nullableContextOptions:NullableContextOptions.Enable,allowUnsafe:true));
        var Result=CSharpGeneratorDriver.Create([new GameSystemGenerator().AsSourceGenerator()],parseOptions:Options).RunGenerators(Compilation).GetRunResult();
        Assert.All(Result.Results,static Generator=>Assert.Null(Generator.Exception));
        var Loop=Result.GeneratedTrees.Single(static Tree=>Path.GetFileName(Tree.FilePath)=="GameSystem.Loop.g.cs").ToString();
        return (
            [..Regex.Matches(Loop,"Measurement\\?\\.Begin\\(Phase, \"([^\"]*)\"\\)").SelectMany(static Match=>Match.Groups[1].Value.Split(" + "))],
            [..Result.Diagnostics.Where(static Diagnostic=>Diagnostic.Id is "SYSGEN033" or "SYSGEN034" or "SYSGEN035")]);
    }

    private static bool IsRuntime(string File,string[]Folders){
        // BehaviorGraph.cs だけは、グラフの試験と分け合うために別の名前で入れてある。
        if(File=="Behaviour/BehaviorGraph.cs"){ return true; }
        const string Root="Runtime/";
        if(!File.StartsWith(Root,StringComparison.Ordinal)){ return false; }
        var Relative=File[Root.Length..];
        return !HostFolders.Any(Folder=>Relative.StartsWith(Folder,StringComparison.Ordinal))
            ||Folders.Any(Folder=>Relative.StartsWith(Folder,StringComparison.Ordinal));
    }
}
