using CSharpGameEngine.Rendering;
using Xunit;

namespace CSharpGameEngine.Tests;

/// <summary>粗い画面の拡大と、カメラの丸めを、手計算と比べる。</summary>
public class PixelLookSpec{
    private static Logical.Vector3 At(float R,float U,float F)=>new(LogicalScalar.FromSingle(R),LogicalScalar.FromSingle(U),LogicalScalar.FromSingle(F));

    [Theory,Trait("Category","Unit")]
    // 1920÷320=6、1080÷180=6。
    [InlineData(1920,1080,6,0,0,1920,1080)]
    [InlineData(2560,1440,8,0,0,2560,1440)]
    [InlineData(3840,2160,12,0,0,3840,2160)]
    // 1366÷320=4.2、768÷180=4.2 なので 4 倍。余りは 86 と 48 で、半分ずつ。
    [InlineData(1366,768,4,43,24,1280,720)]
    // 縦長。横の 3 倍が小さい方。
    [InlineData(1080,2400,3,60,930,960,540)]
    // 画面の方が小さいときは 1 倍で、はみ出す分を両側で切る。
    [InlineData(300,100,1,-10,-40,320,180)]
    public void 拡大率と余白は手計算と一致する(int OutputWidth,int OutputHeight,int Scale,int X,int Y,int Width,int Height){
        Assert.Equal(new PixelLookLayout(Scale,X,Y,Width,Height),PixelLook.Layout(OutputWidth,OutputHeight,320,180));
    }

    [Fact,Trait("Category","Unit")]
    public void 出力の位置を粗い画面の位置にする(){
        var Layout=new PixelLookLayout(4,43,24,1280,720);
        Assert.True(PixelLook.TryToPixel(Layout,43,24,out var X,out var Y));
        Assert.Equal((0f,0f),(X,Y));
        Assert.True(PixelLook.TryToPixel(Layout,83,44,out X,out Y));
        Assert.Equal((10f,5f),(X,Y));
        // 余白は画面の外。
        Assert.False(PixelLook.TryToPixel(Layout,42,100,out _,out _));
        Assert.False(PixelLook.TryToPixel(Layout,100,744,out _,out _));
    }

    [Theory,Trait("Category","Unit")]
    // 4 段階は 0、1/3、2/3、1。0.5 は中間なので上へ。
    [InlineData(0f,4,0f)]
    [InlineData(1f,4,1f)]
    [InlineData(0.49f,4,1f/3f)]
    [InlineData(0.5f,4,2f/3f)]
    [InlineData(0.49f,0,0.49f)]
    [InlineData(0.49f,1,0.49f)]
    public void 色を段階にする(float Value,int Levels,float Expected){
        Assert.Equal(Expected,PixelLook.Quantize(Value,Levels),1e-6f);
    }

    [Theory,Trait("Category","Unit")]
    // 1 点は 1/16 m。右と上だけを切り下げ、奥行きは変えない。
    [InlineData(1.09375f,2.53125f,-7.01f,1.0625f,2.5f,-7.01f)]
    [InlineData(-0.03125f,0f,0f,-0.0625f,0f,0f)]
    [InlineData(1.0625f,-2.5f,3f,1.0625f,-2.5f,3f)]
    public void カメラの位置を点の幅にそろえる(float R,float U,float F,float SnappedR,float SnappedU,float SnappedF){
        Assert.Equal(At(SnappedR,SnappedU,SnappedF),
            PixelSnap.Snap(At(R,U,F),Logical.Vector3.UnitR,Logical.Vector3.UnitU,LogicalScalar.FromRatio(1,16)));
    }

    [Fact,Trait("Category","Unit")]
    public void 遠く離れた場所でも丸められる(){
        var Far=LogicalScalar.FromInt64(1_000_000_000_000);
        var Position=new Logical.Vector3(Far+LogicalScalar.FromRatio(3,32),Far,Far);
        Assert.Equal(new Logical.Vector3(Far+LogicalScalar.FromRatio(1,16),Far,Far),
            PixelSnap.Snap(Position,Logical.Vector3.UnitR,Logical.Vector3.UnitU,LogicalScalar.FromRatio(1,16)));
    }
}
