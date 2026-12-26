using CSharpGameEngine.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
namespace CSharpGameEngine.CodeAnalysis.Tests;
/// <summary>固定長の並び（<c>[InlineArray]</c>）を持つ部品を、中身を落として保存せず、ビルドの誤りにするか。</summary>
public sealed class SnapshotInlineArraySpec {
    private const string Buffer="[System.Runtime.CompilerServices.InlineArray(4)]public struct Cells{ ";
    [Theory,Trait("Category","Unit")]
    //要素が非公開のとき。直す前は、空の値として保存していた
    [InlineData(Buffer+"private long First; }\npublic struct Part { public int Count;public Cells Values; }")]
    //要素が公開のとき。直す前は、先頭の値だけを保存していた
    [InlineData(Buffer+"public long First; }\npublic struct Part { public Cells Values; }")]
    //値の中のさらに中にあるとき
    [InlineData(Buffer+"private long First; }\npublic struct Inner { public Cells Values; }\npublic struct Part { public Inner Inner; }")]
    //値が無いことを許すとき
    [InlineData(Buffer+"private long First; }\npublic struct Part { public Cells? Values; }")]
    //部品そのものが固定長の並びのとき
    [InlineData("[System.Runtime.CompilerServices.InlineArray(4)]public struct Part{ private long First; }")]
    public void InlineArraysAreRefused(string Types){
        Assert.Contains("Sample.Part",Assert.Single(Refusals(Types)).GetMessage());
    }
    [Theory,Trait("Category","Unit")]
    //保存しない印があれば、固定長の並びを持てる
    [InlineData(Buffer+"private long First; }\n[EcsSnapshotTransient]public struct Part { public Cells Values; }")]
    //公開していない所で使うだけなら、今までどおり受け付ける
    [InlineData(Buffer+"private long First; }\npublic struct Part { public int Count;private Cells Scratch; }")]
    public void UnsavedInlineArraysAreAllowed(string Types){
        Assert.Empty(Refusals(Types));
    }
    private static Diagnostic[]Refusals(string Types){
        var Source="using CSharpGameEngine.Entities;\nnamespace Sample;\n"+Types+"\n"
            +"public struct Subject:ISystem { public void Spawn(ref Part Part){} }\n"
            +"public static class Saver { public static byte[] Save(World World)=>World.CaptureSnapshot(1,\"\"); }";
        var Compilation=CSharpCompilation.Create("Sample",[CSharpSyntaxTree.ParseText(Source,GameSystemParallelAnalyzerSpec.Options),..GameSystemParallelAnalyzerSpec.Engine.Value],GameSystemParallelAnalyzerSpec.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,nullableContextOptions:NullableContextOptions.Enable));
        var Result=CSharpGeneratorDriver.Create([new GameSystemGenerator().AsSourceGenerator()],parseOptions:GameSystemParallelAnalyzerSpec.Options).RunGenerators(Compilation).GetRunResult();
        return Result.Diagnostics.Where(static Diagnostic=>Diagnostic.Id=="SYSGEN044").ToArray();
    }
}
