using System.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.View;
using Xunit;

namespace CSharpGameEngine.Tests;

/// <summary>正投影のカメラが作る画面の位置を、手計算と比べる。縦 11.25 m を 320×180 点で描くので、1 m は 16 点。</summary>
public class OrthographicCameraSpec{
    private static RenderCamera Camera(float Size=11.25f){
        var Result=RenderCamera.CreateFirstPerson(new Vector3(0,3,0));
        Result.Orthographic=true;
        Result.OrthographicSize=Size;
        return Result;
    }

    private static Vector2 Pixel(in RenderView View,Vector3 Point){
        var Clip=Vector4.Transform(new Vector4(Point,1),View.ViewProjection);
        return new((Clip.X/Clip.W*.5f+.5f)*320,(.5f-Clip.Y/Clip.W*.5f)*180);
    }

    [Theory,Trait("Category","Unit")]
    [InlineData(0,3,160,90)]
    [InlineData(1,3,176,90)]
    [InlineData(-4.5,4.5,88,66)]
    [InlineData(10,-2.625,320,180)]
    public void 位置は奥行きによらず手計算と一致する(float R,float U,float X,float Y){
        var View=RenderViewPolicy.FromCamera(Camera(),320f/180f);
        foreach(var F in new[]{.2f,2f,40f,290f}){
            var At=Pixel(View,new Vector3(R,U,F));
            Assert.Equal(X,At.X,.01f);
            Assert.Equal(Y,At.Y,.01f);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 横に入る長さは縦横比で決まる(){
        var View=RenderViewPolicy.FromCamera(Camera(),1f);
        // 縦横比 1 では、横にも 11.25 m が入る。
        Assert.Equal(320,Pixel(View,new Vector3(5.625f,3,10)).X,.01f);
    }

    [Fact,Trait("Category","Unit")]
    public void カメラが返す行列は描画に使う行列と同じ(){
        var Value=Camera();
        var View=RenderViewPolicy.FromCamera(Value,320f/180f);
        Assert.Equal(Value.GetView()*Value.GetProjection(320f/180f),View.ViewProjection);
    }

    [Fact,Trait("Category","Unit")]
    public void 深度は対数で符号化する(){
        var View=RenderViewPolicy.FromCamera(Camera(),320f/180f);
        Assert.Equal(RenderDepthEncoding.OrthographicLogarithmic,View.Depth.Encoding);
    }

    [Theory,Trait("Category","Unit")]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void 使えない長さは受け付けない(float Size)=>
        Assert.Throws<ArgumentException>(()=>RenderViewPolicy.FromCamera(Camera(Size),320f/180f));

    [Fact,Trait("Category","Unit")]
    public void 透視の行列は変わらない(){
        var Perspective=RenderCamera.CreateFirstPerson(new Vector3(0,3,0));
        var View=RenderViewPolicy.FromCamera(Perspective,320f/180f);
        Assert.Equal(Perspective.GetView()*Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/4f,320f/180f,.1f,300f),View.ViewProjection);
    }
}
