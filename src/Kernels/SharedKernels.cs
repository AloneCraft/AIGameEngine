using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CSharpGameEngine.Kernels;

/// <summary><c>EffectPlan</c> の値が、<c>Params</c> の何番目の語にあるか。</summary>
internal static class EffectPlanLayout {
    /// <summary>宣言した順の名前。どれも 1 語である。</summary>
    private static readonly string[]Names=[..CSharpSyntaxTree.ParseText(SharedKernels.Read("EffectPlan.cs")).GetRoot().DescendantNodes()
        .OfType<FieldDeclarationSyntax>().SelectMany(static Field=>Field.Declaration.Variables).Select(static Variable=>Variable.Identifier.Text)];
    internal static int Words=>Names.Length;
    internal static int WordOf(string Name){
        var Word=Array.IndexOf(Names,Name);
        if(Word<0){ throw new InvalidOperationException("EffectPlan has no "+Name); }
        return Word;
    }
}

/// <summary>どの効果でも同じ計算（<c>Shared/EffectKernels.cs</c>）を翻訳した物。</summary>
public static class SharedKernels {
    private static ImmutableArray<(string Name,string Hlsl,string Wgsl,string Glsl)>?Known;

    /// <param name="Library"><c>System.Runtime</c> などへの参照。答えは、どの版でも同じになる。</param>
    public static ImmutableArray<(string Name,string Hlsl,string Wgsl,string Glsl)>Translate(IEnumerable<MetadataReference>Library,CancellationToken Token=default){
        if(Known is { } Found){ return Found; }
        var Options=new CSharpParseOptions(LanguageVersion.Preview);
        var Trees=new[]{ "EffectPlan.cs","EffectWords.cs","EffectKernels.cs" }.Select(Name=>CSharpSyntaxTree.ParseText(Read(Name),Options,Name,cancellationToken:Token));
        var Compilation=CSharpCompilation.Create("EffectKernels",Trees,Library,new(OutputKind.DynamicallyLinkedLibrary));
        var Context=new KernelContext(Compilation,Token);
        var Functions=Compilation.GetTypeByMetadataName("CSharpGameEngine.Effects.EffectKernels")!.GetMembers().OfType<IMethodSymbol>()
            .Where(static Method=>Method.DeclaredAccessibility==Accessibility.Public)
            .Select(Method=>(Method.Name,Function:Context.RequireFunction(Method,Method.Locations[0]))).ToArray();
        if(Context.Problems.Items.Count>0){ throw new InvalidOperationException("The shared effect kernels do not translate: "+string.Join("; ",Context.Problems.Items)); }
        string Write(KernelFunction Function,KernelLanguage Language)=>KernelWriter.Create(Language).WriteShared(Function,Context.StructTypes);
        Known=[..Functions.Select(Item=>(Item.Name,Write(Item.Function!,KernelLanguage.Hlsl),Write(Item.Function!,KernelLanguage.Wgsl),Write(Item.Function!,KernelLanguage.Glsl)))];
        return Known.Value;
    }
    internal static string Read(string Name){
        using var Reader=new StreamReader(typeof(SharedKernels).Assembly.GetManifestResourceStream(Name)!);
        return Reader.ReadToEnd().Replace("\r\n","\n");
    }
}
