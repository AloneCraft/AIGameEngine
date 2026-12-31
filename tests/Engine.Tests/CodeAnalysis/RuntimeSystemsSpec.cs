using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AIGameEngine.CodeAnalysis.Tests;

/// <summary>エンジンの標準のシステム（Runtime.Core / Runtime.Ui / Effects / Physics）を対象の環境ごとに生成器へ渡し、実行順を確かめる。</summary>
public sealed class RuntimeSystemsSpec{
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

    /// <summary>効果の計算は、動かす環境の言語だけで作る。Windows は、ビルドがシェーダーを作れるように HLSL を残す。ブラウザーの入口も、ブラウザー用のときだけ作る。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData("Windows",true,false,false)]
    [InlineData("Browser",false,true,false)]
    [InlineData("Android",false,false,true)]
    public void Effects(string Name,bool Hlsl,bool Wgsl,bool Glsl){
        var Game="""
            using System.Numerics;
            using AIGameEngine.Effects;
            namespace Game;
            [Effect(Capacity=64)]
            public struct 粒(){
                public float Rate=1f;
                public struct Dot{ public Vector3 Position;public float Age;public float Life; }
                [EffectBirth(PerSecond=nameof(Rate))]
                public static void Spray(ref Dot Dot,in EffectFrame Frame,ref EffectRandom Random){Dot.Life=1f+Random.Unit();}
                [EffectDraw]
                public static EffectSprite Draw(in Dot Dot)=>new(Dot.Position,0.1f,new(1f,1f,1f),1f);
            }
            """;
        // Android 用の入口は別のプロジェクトにあり、Android のときだけ参照される。
        string[] Hosts=[];
        if(Glsl){Hosts=["namespace AIGameEngine.Runtime.Android{ public static class AndroidGameHost{ public static void SetEntryPoint(System.Action Main){} } }"];}
        var Trees=Run(Name,[Game,..Hosts]).GeneratedTrees;
        var Effect=string.Join("\n",Trees.Where(static Tree=>Path.GetFileName(Tree.FilePath).StartsWith("GameSystem.Effect",StringComparison.Ordinal)));
        Assert.Contains("粒Effect",Effect);
        Assert.Equal(Hlsl,Effect.Contains("RWStructuredBuffer",StringComparison.Ordinal));
        Assert.Equal(Wgsl,Effect.Contains("@compute",StringComparison.Ordinal));
        Assert.Equal(Glsl,Effect.Contains("#version",StringComparison.Ordinal));
        Assert.Equal(Wgsl,Trees.Any(static Tree=>Tree.ToString().Contains("class GeneratedBrowserEngineLoop",StringComparison.Ordinal)));
    }

    /// <summary>生成されたループが動かす順の名前と、順番の指定の誤り（SYSGEN033～035）。</summary>
    private static (List<string>Order,Diagnostic[]Errors)Generate(string Name,string?Game=null){
        string[] Sources=[];
        if(Game is not null){Sources=[Game];}
        var Result=Run(Name,Sources);
        var Loop=Result.GeneratedTrees.Single(static Tree=>Path.GetFileName(Tree.FilePath)=="GameSystem.Loop.g.cs").ToString();
        return (
            [..Regex.Matches(Loop,"Measurement\\?\\.Begin\\(Phase, \"([^\"]*)\"\\)").SelectMany(static Match=>Match.Groups[1].Value.Split(" + "))],
            [..Result.Diagnostics.Where(static Diagnostic=>Diagnostic.Id is "SYSGEN033" or "SYSGEN034" or "SYSGEN035")]);
    }
    private static GeneratorDriverRunResult Run(string Name,string[] Sources){
        var Options=GameSystemParallelAnalyzerSpec.Options.WithPreprocessorSymbols("CGE_PLATFORM_"+Name.ToUpperInvariant());
        List<MetadataReference>References=[
            ..GameSystemParallelAnalyzerSpec.References.Value,
        ];
        List<SyntaxTree>Trees=[CSharpSyntaxTree.ParseText(Usings,Options)];
        Trees.AddRange(Sources.Select((Source,Index)=>CSharpSyntaxTree.ParseText(Source,Options,"Game"+Index+".cs")));
        var Compilation=CSharpCompilation.Create("Sample",Trees,References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,nullableContextOptions:NullableContextOptions.Enable,allowUnsafe:true));
        var Result=CSharpGeneratorDriver.Create([new GameSystemGenerator().AsSourceGenerator()],parseOptions:Options).RunGenerators(Compilation).GetRunResult();
        Assert.All(Result.Results,static Generator=>Assert.Null(Generator.Exception));
        return Result;
    }
}
