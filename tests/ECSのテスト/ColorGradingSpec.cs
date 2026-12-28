using System.Numerics;
public sealed class ColorGrading{
    [Fact,Trait("Category","Unit")]public void Parse(){
        {
            //空の文字と、書いていない所は、何も変えない
            Assert.Equal(CSharpGameEngine.Rendering.ColorGrading.Unchanged,CSharpGameEngine.Rendering.ColorGrading.Parse(""));
            Assert.Equal(CSharpGameEngine.Rendering.ColorGrading.Unchanged,CSharpGameEngine.Rendering.ColorGrading.Parse("|;;||"));
        }
        {
            //場所と値の種類の順に読む。最後は境目
            var Read=CSharpGameEngine.Rendering.ColorGrading.Parse("0.5,0.6,0.7|;1,2,3||;;;;0.1,0,0|0.1,0.4,0.9");
            Assert.Equal(new Vector4(0.5f,0.6f,0.7f,0f),Read[0]);
            Assert.Equal(new Vector4(1f,2f,3f,0f),Read[CSharpGameEngine.Rendering.ColorGrading.Kinds+1]);
            Assert.Equal(new Vector4(0.1f,0f,0f,0f),Read[4*CSharpGameEngine.Rendering.ColorGrading.Kinds-1]);
            Assert.Equal(new Vector4(0.1f,0.4f,0.9f,0f),Read[4*CSharpGameEngine.Rendering.ColorGrading.Kinds]);
        }
        {
            //成分の数や場所の数が違う文字は、断る
            Assert.Throws<FormatException>(static()=>CSharpGameEngine.Rendering.ColorGrading.Parse("1,2"));
            Assert.Throws<FormatException>(static()=>CSharpGameEngine.Rendering.ColorGrading.Parse("|||||"));
            Assert.Throws<FormatException>(static()=>CSharpGameEngine.Rendering.ColorGrading.Parse(";;;;;"));
        }
    }
    [Fact,Trait("Category","Unit")]public void Mix(){
        {
            //割合の分だけ近づく
            var Mixed=CSharpGameEngine.Rendering.ColorGrading.Mix(CSharpGameEngine.Rendering.ColorGrading.Unchanged,CSharpGameEngine.Rendering.ColorGrading.Parse("0,0,3"),0.5f);
            Assert.Equal(new Vector4(0.5f,0.5f,2f,0f),Mixed[0]);
        }
    }
    [Fact,Trait("Category","Unit")]public void IsValid(){
        {
            Assert.True(CSharpGameEngine.Rendering.ColorGrading.Unchanged.IsValid);
            Assert.False(CSharpGameEngine.Rendering.ColorGrading.Parse("NaN,1,1").IsValid);
            Assert.False(CSharpGameEngine.Rendering.ColorGrading.Parse("1000,1,1").IsValid);
        }
    }
}
