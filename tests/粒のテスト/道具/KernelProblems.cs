using CSharpGameEngine.Kernels;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>試験の中に書いた効果を翻訳し、出たエラーを調べる。</summary>
internal static class KernelProblems {
    private static readonly CSharpParseOptions Options=new(LanguageVersion.Preview);
    private static readonly Lazy<CSharpCompilation>Library=new(static ()=>{
        var Assembly=typeof(KernelProblems).Assembly;
        string Read(string Name){
            using var Reader=new StreamReader(Assembly.GetManifestResourceStream(Name)!);
            return Reader.ReadToEnd();
        }
        var Trees=Assembly.GetManifestResourceNames().Where(static Name=>Name.EndsWith(".cs",StringComparison.Ordinal)&&!Name.StartsWith("EffectGroup",StringComparison.Ordinal)&&!Name.StartsWith("EffectServer",StringComparison.Ordinal))
            .Select(Read).Append("global using System;global using Logical=Logical128;").Select(static Text=>CSharpSyntaxTree.ParseText(Text,Options));
        var References=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Append(Assembly.Location).Distinct().Select(static File=>(MetadataReference)MetadataReference.CreateFromFile(File));
        return CSharpCompilation.Create("Problems",Trees,References,new(OutputKind.DynamicallyLinkedLibrary));
    });
    /// <summary>エラーがなければ空。どの言語へも書き出せることも確かめる。</summary>
    internal static string Of(string Text,string Name){
        var Compilation=Library.Value.AddSyntaxTrees(CSharpSyntaxTree.ParseText(Text,Options));
        var Result=KernelTranslator.Translate(Compilation,Compilation.Assembly.GetTypeByMetadataName(Name)!);
        if(Result.Program is { } Program){
            foreach(var Pass in Program.Passes){
                foreach(var Language in new[]{ KernelLanguage.Hlsl,KernelLanguage.Wgsl,KernelLanguage.Glsl }){ Assert.NotEmpty(Program.Write(Pass,Language)); }
            }
        }
        return string.Join("\n",Result.Diagnostics);
    }
}
