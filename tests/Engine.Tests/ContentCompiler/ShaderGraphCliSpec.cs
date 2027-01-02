using AIGameEngine.ShaderArtifacts;
using AIGameEngine.ShaderGraph.Cli;

namespace AIGameEngine.ContentCompiler.Tests;

/// <summary>前に作ったシェーダーの成果物を使い回せるかの判断を確かめる。HLSL の変換は動かさないので、どの OS でも動く。</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows6.1")]
public sealed class ShaderGraphCliSpec:IDisposable{
    private const ShaderArtifactTargetKind Target=ShaderArtifactTargetKind.Compute;
    private readonly string Folder=Directory.CreateTempSubdirectory("cge-shaders-").FullName;
    public void Dispose()=>Directory.Delete(this.Folder,true);

    private string Write(ShaderCompilerProvenance Provenance){
        ShaderArtifactDocument Artifact=new(){
            Target=Target,AbiHash=ShaderArtifactAbi.GetHash(Target),SemanticHash="A",DependencyHash="B",CompilerProvenance=Provenance,
            Entries=[.. ShaderArtifactAbi.GetEntries(Target).Select(static Contract=>new ShaderArtifactEntry{
                LogicalName=Contract.LogicalName,Profile=Contract.Profile,Stage=Contract.Stage,Dxil=[1],Reflection=[1],
                PsoKey=ShaderGraphCli.ComputePsoKey([1],ShaderArtifactAbi.GetHash(Target),Contract.LogicalName),
            })],
        };
        using MemoryStream Buffer=new();
        ShaderArtifactSerializer.Write(Buffer,in Artifact,out var Error);
        Assert.Equal(string.Empty,Error??string.Empty);
        var Path=System.IO.Path.Combine(this.Folder,"計算.cgeshaderartifact");
        ShaderGraphCli.WriteAtomicBytes(Path,Buffer.ToArray());
        return Path;
    }

    [Fact]public void CanReuseArtifact(){
        var Path=this.Write(ShaderGraphCli.Provenance("1-Release"));
        {
            //同じ元と同じ道具なら使い回す
            Assert.True(ShaderGraphCli.CanReuseArtifact(Path,Target,"A","B","1-Release"));
        }
        {
            //元、道具の版、最適化の設定のどれかが違えば作り直す
            Assert.False(ShaderGraphCli.CanReuseArtifact(Path,Target,"C","B","1-Release"));
            Assert.False(ShaderGraphCli.CanReuseArtifact(Path,Target,"A","C","1-Release"));
            Assert.False(ShaderGraphCli.CanReuseArtifact(Path,Target,"A","B","1-Debug"));
        }
        {
            //ほかの道具が作った物は使い回さない
            Assert.False(ShaderGraphCli.CanReuseArtifact(this.Write(new("ShaderGraph.Cli","1-Release","1.9.2607.13")),Target,"A","B","1-Release"));
        }
        {
            //ファイルがなければ作る
            Assert.False(ShaderGraphCli.CanReuseArtifact(Path+".none",Target,"A","B","1-Release"));
        }
        {
            //入口の名前が違えば作り直す
            Assert.False(ShaderGraphCli.CanReuseArtifact(this.Write(ShaderGraphCli.Provenance("1-Release")),Target,"A","B","1-Release",ShaderArtifactAbi.GetComputeEntries("//@kernel Ray\n")));
        }
    }

    /// <summary>元のファイルが同じでも、取り込むファイルが変われば、できる物は変わる。取り込みの取り込みも見る。</summary>
    [Fact,Trait("Category","Integration")]public void BuildCompute(){
        string Put(string Name,string Text){
            var Place=System.IO.Path.Combine(this.Folder,Name);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Place)!);
            File.WriteAllText(Place,Text);
            return Place;
        }
        var Source=Put("Sum.hlsl","#include \"Common/A.hlsli\"\nRWBuffer<uint> Out:register(u0);\n[numthreads(1,1,1)]void CSMain(uint3 Id:SV_DispatchThreadID){Out[Id.x]=Value();}\n");
        Put("Common/A.hlsli","#include \"B.hlsli\"\nuint Value(){return Base+1;}\n");
        Put("Common/B.hlsli","static const uint Base=10;\n");
        var Made=System.IO.Path.Combine(this.Folder,"Sum.cgeshaderartifact");
        byte[]Build(){
            Assert.Equal(0,ShaderGraphCli.Run(["build-compute",Source,Made]));
            return File.ReadAllBytes(Made);
        }
        var First=Build();
        {
            //何も変わらなければ書き直さない
            var At=File.GetLastWriteTimeUtc(Made);
            Assert.Equal(First,Build());
            Assert.Equal(At,File.GetLastWriteTimeUtc(Made));
        }
        {
            //取り込みの先で取り込むファイルが変わった
            Put("Common/B.hlsli","static const uint Base=20;\n");
            Assert.NotEqual(First,Build());
        }
    }

    [Fact]public void GetComputeEntries(){
        {
            //入口の行がなければ CSMain の 1 つ
            Assert.Equal(["CSMain"],ShaderArtifactAbi.GetComputeEntries("void CSMain(){}").Select(static Entry=>Entry.LogicalName));
        }
        {
            //入口の行があれば、書いた順にその全部
            var Entries=ShaderArtifactAbi.GetComputeEntries("//@kernel Trace\r\nvoid Trace(){}\r\n//@kernel Filter\r\nvoid Filter(){}\r\n");
            Assert.Equal(["Trace","Filter"],Entries.Select(static Entry=>Entry.LogicalName));
            Assert.All(Entries,static Entry=>Assert.Equal(ShaderArtifactEntryStage.Compute,Entry.Stage));
        }
        {
            //同じ名前を 2 度書いたら止める
            Assert.Throws<InvalidDataException>(()=>ShaderArtifactAbi.GetComputeEntries("//@kernel Trace\n//@kernel Trace\n"));
        }
    }
}
