using CSharpGameEngine.ShaderArtifacts;
using Xunit;
namespace ECSのテスト;
/// <summary>GPU の計算の素材（//@kernel の行）の読み取り。</summary>
public sealed class ComputeProgramDocumentSpec {
    [Fact,Trait("Category","Unit")]
    public void Parse(){
        {
            //入口の名前を、書いた順に読む
            Assert.Equal(["Count","Paint"],ComputeProgramDocument.Parse("//@kernel Count\nvoid Count(){}\n  //@kernel Paint  \nvoid Paint(){}\n").Kernels);
        }
        {
            //入口が 1 つも無い物と、同じ名前を 2 回書いた物は断る
            Assert.Throws<InvalidDataException>(()=>ComputeProgramDocument.Parse("void Count(){}\n"));
            Assert.Throws<InvalidDataException>(()=>ComputeProgramDocument.Parse("//@kernel Count\n//@kernel Count\n"));
        }
    }
    [Fact,Trait("Category","Unit")]
    public void Entries(){
        //入口ごとに、同じ名前の計算を 1 つ作る
        var Entries=ComputeProgramDocument.Parse("//@kernel Count\n//@kernel Paint\n").Entries();
        Assert.Equal(["Count","Paint"],Entries.Select(static Entry=>Entry.LogicalName));
    }
}
