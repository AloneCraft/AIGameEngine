using System.Numerics;
using CSharpGameEngine.Rendering;
namespace ECSのテスト;
public sealed class BloomGlowSpec{
    [Fact,Trait("Category","Unit")]public void IsValid(){
        {
            //Unreal の既定の値は使える
            Assert.True(new BloomGlow(-1f,4f,BloomLayers.Unreal).IsValid);
        }
        {
            //負の幅、負の色、数でない値は使えない
            var Narrow=BloomLayers.Unreal;
            Narrow[2]=new(0.1f,0.1f,0.1f,-1f);
            Assert.False(new BloomGlow(-1f,4f,Narrow).IsValid);
            var Dark=BloomLayers.Unreal;
            Dark[5]=new(-0.1f,0f,0f,1f);
            Assert.False(new BloomGlow(-1f,4f,Dark).IsValid);
            Assert.False(new BloomGlow(float.NaN,4f,BloomLayers.Unreal).IsValid);
            Assert.False(new BloomGlow(-1f,-1f,BloomLayers.Unreal).IsValid);
        }
    }
}
public sealed class BloomLayersSpec{
    [Fact,Trait("Category","Unit")]public void Parse(){
        {
            //空なら Unreal の既定
            Assert.True(BloomLayers.Unreal==BloomLayers.Parse(""));
        }
        {
            //書いた段だけが変わる。幅は 1 番目に書く
            var Layers=BloomLayers.Parse("0.5,1,0.25,0||0,1,1,1");
            Assert.Equal(new Vector4(1f,0.25f,0f,0.5f),Layers[0]);
            Assert.Equal(BloomLayers.Unreal[1],Layers[1]);
            Assert.Equal(new Vector4(1f,1f,1f,0f),Layers[2]);
            Assert.Equal(BloomLayers.Unreal[5],Layers[5]);
        }
        {
            //数が足りない段と、多すぎる段は受け付けない
            Assert.Throws<FormatException>(()=>BloomLayers.Parse("1,1,1"));
            Assert.Throws<FormatException>(()=>BloomLayers.Parse("||||||1,1,1,1"));
        }
    }
}
