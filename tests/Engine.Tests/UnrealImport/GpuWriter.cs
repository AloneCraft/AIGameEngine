using AIGameEngine.UnrealImport.Particles;
namespace UnrealImportTests;
/// <summary>UE の粒子の計算の文を、GPU の計算の文へ直す所。</summary>
public sealed class GpuWriter{
    /// <summary>関数 1 つを読んで書き直す。外の口は使わない。</summary>
    private static string Written(string Text,string Entry="Made"){
        var File=HlslReader.Read(Text,new Dictionary<string,string>());
        var Tidy=new Tidy(File,[Entry],static _=>true,static _=>false);
        return new AIGameEngine.UnrealImport.Particles.GpuWriter(File,Tidy,static Place=>Place.Path,static (_,_)=>null,static _=>null,new()).Write();
    }
    [Fact,Trait("Category","Unit")]public void Write(){
        {
            //負の数を引いても、記号が「--」につながらない
            var Made=Written("void Made(float From,out float To){ To=rand(From - (-500.0)); }");
            Assert.DoesNotContain("--",Made);
            Assert.Contains("From-(-500.0)",Made);
        }
        {
            //粒の番号札を作る式は、HLSL が読める関数になる
            var Made=Written("struct NiagaraID{ int Index;int AcquireTag; };\nvoid Made(out NiagaraID To){ NiagaraID Empty={ -1,-1 }; To=(NiagaraID)Empty; }");
            Assert.DoesNotContain("new ",Made);
        }
        {
            //書く値の無い条件の片側は、書かない
            var Made=Written("void Made(float From,out float To){ To=0; if(From>1.0){ To=From*2.0; } }");
            Assert.Contains("if(",Made);
            Assert.DoesNotContain("else",Made);
        }
    }
    [Fact,Trait("Category","Unit")]public void Real(){
        {
            //整数に見える値にも、小数点を付ける
            Assert.Equal("5.0",AIGameEngine.UnrealImport.Particles.GpuWriter.Real("5"));
        }
        {
            //float に入らない値は、いちばん大きい float にする
            Assert.Equal("3.402823466e+38",AIGameEngine.UnrealImport.Particles.GpuWriter.Real("1e60"));
        }
    }
}
