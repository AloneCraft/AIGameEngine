using System.Numerics;
using CSharpGameEngine.Rendering;
namespace ECSのテスト;
public sealed class BloomKernelSpec {
    /// <summary>黒い 32×32 の中に、明るさ 1 の画素と、周りの 5×5 の明るさ 0.25 がある形。</summary>
    private static RenderTextureResource Shape(int CenterX,int CenterY,Vector3 Around){
        var Bytes=new byte[32*32*8];
        for(var Y=-2;Y<=2;Y++){
            for(var X=-2;X<=2;X++){
                var Color=Around;
                if(X==0&&Y==0){ Color=Vector3.One; }
                var Offset=((CenterY+Y)*32+CenterX+X)*8;
                for(var Channel=0;Channel<3;Channel++){ BitConverter.TryWriteBytes(Bytes.AsSpan(Offset+Channel*2),(Half)Color[Channel]); }
            }
        }
        return RenderTextureResource.CreateHalf(32,32,Bytes);
    }
    [Fact,Trait("Category","Unit")]public void Plan(){
        {
            //余白と形の大きさがどちらも収まる 2 の累乗になる
            Assert.Equal((800,1024,1024),new BloomKernel(Shape(16,16,Vector3.Zero)).Plan(800,450));
        }
        {
            //小さい形では、縦と横が別の大きさになる
            Assert.Equal((80,1024,512),new BloomKernel(Shape(16,16,Vector3.Zero),Size:0.1f).Plan(800,450));
        }
        {
            //上限を超えない
            Assert.Equal(BloomKernel.MaximumWaves,new BloomKernel(Shape(16,16,Vector3.Zero)).Plan(5000,100).Columns);
        }
    }
    [Fact,Trait("Category","Unit")]public void Measure(){
        {
            //中心の点と、広がる光に分ける
            var Result=BloomKernelShape.Measure(Shape(10,20,new(0.25f)),1f);
            Assert.Equal((10,20,0.25f),(Result.CenterX,Result.CenterY,Result.Limit));
            Assert.Equal(new Vector3(0.75f),Result.Center);
            Assert.Equal(new Vector3(25*0.25f),Result.Scattered);
        }
        {
            //中心が端にあっても、外は黒として数える
            Assert.Equal((2,2),(BloomKernelShape.Measure(Shape(2,2,new(0.25f)),1f).CenterX,BloomKernelShape.Measure(Shape(2,2,new(0.25f)),1f).CenterY));
        }
    }
    [Fact,Trait("Category","Unit")]public void Shares(){
        var White=BloomKernelShape.Measure(Shape(16,16,new(0.25f)),1f);
        {
            //合計は変わらない
            var (Scene,Glow)=White.Shares(0.5f);
            Assert.Equal(1f,Scene.X+Glow.X,4);
            Assert.Equal(6.25f*0.5f/7f,Glow.X,4);
        }
        {
            //割合は 1 を超えない
            var (Scene,Glow)=White.Shares(100f);
            Assert.Equal((0f,1f),(Scene.Y,Glow.Y));
        }
        {
            //真っ黒な形では、元の絵のまま
            Assert.Equal((Vector3.One,Vector3.Zero),new BloomKernelShape(0,0,0f,Vector3.Zero,Vector3.Zero).Shares(1f));
        }
        {
            //形に付いた色が、合計にも付く
            var (Scene,Glow)=new BloomKernelShape(0,0,1f,Vector3.Zero,new(2f,1f,0f)).Shares(0.5f);
            Assert.Equal(new Vector3(1f,0.5f,0f),Scene+Glow);
        }
    }
}
