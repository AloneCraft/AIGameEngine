using CSharpGameEngine.ShaderArtifacts;
using CSharpGameEngine.ShaderGraph.Cli;
using Vortice.Dxc;

namespace CSharpGameEngine.Drawing.Tests;

/// <summary>製品の Stage のシェーダーを組み立て、入口ごとに翻訳する。</summary>
internal static class StageShader {
    /// <summary>試験で用意する材質の画像の数。製品では数を決めない配列なので、ここだけ書き換える。</summary>
    internal const int TextureCount=4;
    private static readonly Lazy<string>Product=new(Compose);
    private static readonly Dictionary<string,byte[]>Compiled=[];
    private static readonly Lock Gate=new();

    /// <summary>製品と同じ文字列。</summary>
    internal static string Source=>Product.Value;

    private static string Compose(){
        var Folder=new DirectoryInfo(AppContext.BaseDirectory);
        while(!File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){ Folder=Folder.Parent??throw new DirectoryNotFoundException("AIGameEngine.slnx が見つかりません。"); }
        var Written=Path.Combine(Path.GetTempPath(),"stage-"+Guid.NewGuid().ToString("N")+".hlsl");
        try{
#pragma warning disable CA1416 // 文字列を書き出すだけの命令は、Windows の機能を使わない。
            Assert.Equal(0,ShaderGraphCli.Run(["dump-hlsl",Path.Combine(Folder.FullName,"assets","Shaders","Stage.cgeshadergraph"),Written]));
#pragma warning restore CA1416
            return File.ReadAllText(Written);
        }finally{
            File.Delete(Written);
        }
    }

    internal static byte[]Dxil(ShaderArtifactEntryContract Entry)=>Compile(Source,Entry.LogicalName,Entry.Profile);

    internal static byte[]DxilOf(string Text,string Entry,string Profile)=>Compile(Text,Entry,Profile);

    internal static byte[]Spirv(string Entry,string Profile){
        lock(Gate){
            if(Compiled.TryGetValue(Entry,out var Known)){ return Known; }
            var Text=Source.Replace("Texture2D MaterialTextures[] :",$"Texture2D MaterialTextures[{TextureCount}] :",StringComparison.Ordinal).Replace("NonUniformResourceIndex","uint",StringComparison.Ordinal);
            var Code=Compile(Text,Entry,Profile,"-spirv","-fspv-target-env=vulkan1.3","-fvk-use-dx-layout","-fvk-t-shift","100","0","-fvk-s-shift","200","0","-fvk-u-shift","300","0");
            Compiled.Add(Entry,Code);
            return Code;
        }
    }

    private static byte[]Compile(string Text,string Entry,string Profile,params string[]More){
        string[]Arguments=["-T",Profile,"-E",Entry,"-HV","2021",..More];
        // Linux の DXC は 1 文字 4 バイトの文字列を読む。.NET は 2 バイトで渡すので、間に 0 を挟んで合わせる。
        if(!OperatingSystem.IsWindows()){ Arguments=[..Arguments.Select(static Item=>string.Concat(Item.Select(static Letter=>Letter+"\0"))+"\0")]; }
        // この道具は長さを文字の数で渡すので、日本語の注釈があると末尾が切れる。UTF-8 で増える分だけ改行を足す。
        Text+=new string('\n',System.Text.Encoding.UTF8.GetByteCount(Text)-Text.Length);
        using var Result=DxcCompiler.Compile(Text,Arguments,null!)!;
        if(Result.GetStatus().Failure){ Assert.Fail("DXC ("+Entry+"): "+Result.GetErrors()); }
        return Result.GetObjectBytecodeArray();
    }
}
