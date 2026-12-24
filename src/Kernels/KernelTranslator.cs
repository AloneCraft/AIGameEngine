using Microsoft.CodeAnalysis;

namespace CSharpGameEngine.Kernels;

/// <summary>視覚効果の C# を、GPU の計算に翻訳する。</summary>
public static class KernelTranslator {
    /// <param name="Effect"><c>[Effect]</c> の付いた struct。</param>
    public static KernelResult Translate(Compilation Compilation,INamedTypeSymbol Effect,KernelOptions?Options=null,CancellationToken Token=default){
        Options??=new();
        var Context=new KernelContext(Compilation,Token);
        var Reader=new StageReader(Context,Effect);
        Reader.Read();
        if(Context.Problems.Items.Count>0||Reader.Element==null){ return new(null,[..Context.Problems.Items]); }
        return new(new(Context,Reader,Effect,Options),[]);
    }
}
