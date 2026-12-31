using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Studio;

namespace AIGameEngine.Tests.Authoring;

public sealed class MaterialPreviewImageTests{
    private const int Size=200;

    private static byte[] Render(int ToonSteps,MaterialBackdrop Backdrop){
        var Recipe=new DccMaterialRecipe{Name="Test",ToonSteps=ToonSteps,Layers=[
            new("白",Vector3.One*0.6f,Roughness:1f,Metallic:0f,Vector3.Zero,DccMaskSource.Uniform,Opacity:1f),
        ]};
        var Bgra=new byte[Size*Size*4];
        MaterialPreviewImage.Render(Recipe,Backdrop,Size,Size,Bgra);
        return Bgra;
    }

    [Fact,Trait("Category","Unit")]public void Render_(){
        {
            //球の縁には、背景と球の間の色がある
            var Picture=Render(0,MaterialBackdrop.Dark);
            var Radius=MaterialPreviewImage.Radius(Size,Size);
            var Between=0;
            var Behind=Picture[0];
            for(var Y=0;Y<Size;Y++){
                for(var X=0;X<Size;X++){
                    var Far=MathF.Sqrt((X+0.5f-Size*0.5f)*(X+0.5f-Size*0.5f)+(Y+0.5f-Size*0.5f)*(Y+0.5f-Size*0.5f))-Radius;
                    var Value=Picture[(Y*Size+X)*4];
                    if(Far>1f){Assert.Equal(Behind,Value);}
                    if(MathF.Abs(Far)<0.3f&&Value>Behind+4&&Value<Picture[((Size/2)*Size+Size/2)*4]){Between++;}
                }
            }
            Assert.True(Between>0);
        }
        {
            //トゥーンの段の境目は、急に切り替わらず間の色を持つ
            var Picture=Render(3,MaterialBackdrop.Dark);
            var Inner=MaterialPreviewImage.Radius(Size,Size)-4;
            var Middle=0;
            for(var Y=0;Y<Size;Y++){
                for(var X=1;X<Size-1;X++){
                    if(MathF.Sqrt((X+0.5f-Size*0.5f)*(X+0.5f-Size*0.5f)+(Y+0.5f-Size*0.5f)*(Y+0.5f-Size*0.5f))>Inner){continue;}
                    var Left=Picture[(Y*Size+X)*4+1]-Picture[(Y*Size+X-1)*4+1];
                    var Right=Picture[(Y*Size+X+1)*4+1]-Picture[(Y*Size+X)*4+1];
                    // 両隣との差がどちらも大きく同じ向きなら、段と段の間の色。2 択で塗ると現れない。
                    if(Math.Abs(Left)>=5&&Math.Abs(Right)>=5&&Math.Sign(Left)==Math.Sign(Right)){Middle++;}
                }
            }
            Assert.True(Middle>10,$"{Middle}");
        }
        {
            //標準の背景は、上が空、下が床
            var Picture=Render(0,MaterialBackdrop.Studio);
            Assert.True(Picture[0]>Picture[1*4+2]);
            Assert.NotEqual(Picture[0],Picture[(Size-1)*Size*4]);
        }
        {
            //市松の背景は、隣のます目で色が違う
            var Picture=Render(0,MaterialBackdrop.Checker);
            Assert.NotEqual(Picture[0],Picture[8*4]);
        }
    }
}
