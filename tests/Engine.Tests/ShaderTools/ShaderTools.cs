using Vortice.Dxc;
using Vortice.ShaderCompiler;

namespace AIGameEngine.Kernels.Tests;

/// <summary>書き出した HLSL と GLSL を、製品と同じ翻訳の道具に通す。</summary>
internal static class ShaderTools{
    /// <summary>Windows で使う形（DXIL）。</summary>
    internal static byte[]Dxil(string Source)=>Hlsl(Source,"-T","cs_6_0","-E","main","-HV","2021","-WX");
    internal static byte[]HlslToSpirv(string Source)=>Hlsl(Source,"-T","cs_6_0","-E","main","-HV","2021","-WX","-spirv","-fspv-target-env=vulkan1.1");

    private static byte[]Hlsl(string Source,params string[]Arguments){
        // Linux の DXC は 1 文字 4 バイトの文字列を読む。.NET は 2 バイトで渡すので、間に 0 を挟んで合わせる。
        if(!OperatingSystem.IsWindows()){Arguments=[..Arguments.Select(static Item=>string.Concat(Item.Select(static Letter=>Letter+"\0"))+"\0")];}
        using var Result=DxcCompiler.Compile(Source,Arguments,null!)!;
        if(Result.GetStatus().Failure){Assert.Fail("DXC: "+Result.GetErrors()+"\n"+Numbered(Source));}
        return Result.GetObjectBytecodeArray();
    }

    internal static byte[]GlslToSpirv(string Source){
        Assert.StartsWith("#version 310 es\n",Source);
        using var Compiler=new Vortice.ShaderCompiler.Compiler();
        var Result=Compiler.Compile(Source,"main.comp",new CompilerOptions{ShaderStage=ShaderKind.ComputeShader});
        if(Result.Status!=CompilationStatus.Success){Assert.Fail("shaderc: "+Result.ErrorMessage+"\n"+Numbered(Source));}
        return Result.Bytecode.ToArray();
    }

    internal static string Numbered(string Source)=>string.Join("\n",Source.Split('\n').Select(static (Line,Index)=>$"{Index+1,4} {Line}"));
}
