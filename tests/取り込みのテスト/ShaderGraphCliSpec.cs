using CSharpGameEngine.ShaderArtifacts;
using CSharpGameEngine.ShaderGraph.Cli;

namespace CSharpGameEngine.ContentCompiler.Tests;

/// <summary>前に作ったシェーダーの成果物を使い回せるかの判断を確かめる。HLSL の変換は動かさないので、どの OS でも動く。</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows6.1")]
public sealed class ShaderGraphCliSpec:IDisposable {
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
    }
}
