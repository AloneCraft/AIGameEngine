using System.Collections.Immutable;
using System.Reflection;
using CSharpGameEngine.Effects;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CSharpGameEngine.Kernels.Tests;

/// <summary>C# の文字列 1 つ。翻訳する側と CPU で動かす側が、同じ文字列を使う。</summary>
internal sealed class EffectSource {
    private static readonly ImmutableArray<MetadataReference>References=[
        ..((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(static File=>Path.GetFileName(File) is var Name&&(Name.StartsWith("System.",StringComparison.Ordinal)||Name is "netstandard.dll" or "mscorlib.dll" or "Engine.dll" or "Entities.dll"))
            .Select(static File=>(MetadataReference)MetadataReference.CreateFromFile(File))];
    internal const string Header="using System;\nusing System.Numerics;\nusing CSharpGameEngine.Effects;\nnamespace Sample;\n";
    internal string Text { get; }
    internal CSharpCompilation Compilation { get; }
    internal INamedTypeSymbol Effect { get; }

    internal EffectSource(string Body,string EffectName="Fx",bool AllowErrors=false){
        this.Text=Header+Body;
        this.Compilation=CSharpCompilation.Create("Effect"+Guid.NewGuid().ToString("N"),[CSharpSyntaxTree.ParseText(this.Text,new(LanguageVersion.Preview),"Effect.cs")],References,
            new(OutputKind.DynamicallyLinkedLibrary,optimizationLevel:OptimizationLevel.Release,allowUnsafe:true));
        var Errors=this.Compilation.GetDiagnostics().Where(static Item=>Item.Severity==DiagnosticSeverity.Error).ToArray();
        if(!AllowErrors){ Assert.True(Errors.Length==0,string.Join("\n",Errors.Take(5).Select(static Item=>Item.ToString()))+"\n"+this.Text); }
        this.Effect=this.Compilation.GetTypeByMetadataName("Sample."+EffectName)!;
        Assert.True(this.Effect!=null,"Sample."+EffectName+" がありません。");
    }

    internal static EffectSource Sample(string Name){
        using var Reader=new StreamReader(typeof(EffectSource).Assembly.GetManifestResourceStream(Name+".cs")!);
        return new(Reader.ReadToEnd().ReplaceLineEndings("\n"),Name);
    }

    internal KernelResult Translate(KernelOptions?Options=null)=>KernelTranslator.Translate(this.Compilation,this.Effect,Options);

    /// <summary>エラーなしで翻訳できることも確かめる。</summary>
    internal KernelProgram Program(KernelOptions?Options=null){
        var Result=this.Translate(Options);
        Assert.True(Result.Diagnostics.IsEmpty,string.Join("\n",Result.Diagnostics)+"\n"+this.Text);
        return Result.Program!;
    }

    internal Type Load(){
        using var Stream=new MemoryStream();
        var Result=this.Compilation.Emit(Stream);
        Assert.True(Result.Success,string.Join("\n",Result.Diagnostics));
        return Assembly.Load(Stream.ToArray()).GetType(this.Effect.ContainingNamespace+"."+this.Effect.Name)!;
    }
}
