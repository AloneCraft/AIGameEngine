using CSharpGameEngine.Rendering;
namespace 画像の試験;
public sealed class RenderTextureResource{
    [Fact,Trait("Category","Unit")]public void SetReload(){
        {
            //書き換えられる画像には、読み直す元が無い
            Assert.Throws<InvalidOperationException>(()=>CSharpGameEngine.Rendering.RenderTextureResource.CreateDynamic(1,1,RenderTextureColorSpace.Srgb).SetReload(()=>null));
        }
    }
    [Fact,Trait("Category","Unit")]public void ReleasePixels(){
        {
            //作り直す方法が無ければ、手放さない
            var Texture=Picture(1);
            Texture.ReleasePixels();
            Assert.Equal(1,Texture.Pixels[0]);
        }
        {
            //手放した後は、要るときに一度だけ作り直す
            var Reads=0;
            var Texture=Picture(1);
            Texture.SetReload(()=>{Reads++;return Picture(1);});
            Assert.Equal(1,Texture.Pixels[0]);
            Assert.Equal(0,Reads);
            Texture.ReleasePixels();
            Assert.Equal(1,Texture.Pixels[0]);
            Assert.Equal(1,Reads);
        }
        {
            //小数の画像は、小さい段も一緒に戻る
            var Texture=Half();
            Texture.SetReload(Half);
            var Before=Texture.PreparedMipChain!.Levels[1].Pixels.ToArray();
            Texture.ReleasePixels();
            Assert.Equal(Before,Texture.PreparedMipChain!.Levels[1].Pixels.ToArray());
        }
        {
            //ファイルが無くなったか、大きさの違う画像に変わったら、そのことを伝える
            var Texture=Picture(1);
            Texture.SetReload(()=>null);
            Texture.ReleasePixels();
            Assert.Throws<InvalidDataException>(()=>Texture.Pixels.Length);
            Texture=Picture(1);
            Texture.SetReload(()=>RenderArtifactCodec.CreateProceduralTexture(1,1,[1,1,1,1]));
            Texture.ReleasePixels();
            Assert.Throws<InvalidDataException>(()=>Texture.Pixels.Length);
        }
    }
    [Fact,Trait("Category","Unit")]public void ContentHash(){
        {
            //頭と画素を続けて並べた物のハッシュ。前に作った値と変わらない
            byte[]Payload=[0x54,0x45,0x58,0x31,1,0,1,0,1,0,0,0,1,0,0,0,9,8,7,6];
            Assert.Equal(CSharpGameEngine.Contracts.Hash256.Compute(Payload),RenderArtifactCodec.CreateProceduralTexture(1,1,[9,8,7,6]).ContentHash);
        }
    }
    private static CSharpGameEngine.Rendering.RenderTextureResource Picture(byte Value)=>RenderArtifactCodec.CreateProceduralTexture(2,2,[..Enumerable.Repeat(Value,16)]);
    private static CSharpGameEngine.Rendering.RenderTextureResource Half(){
        var Pixels=new byte[2*2*8];
        for(var Index=0;Index<16;Index++){BitConverter.TryWriteBytes(Pixels.AsSpan(Index*2),(System.Half)Index);}
        return CSharpGameEngine.Rendering.RenderTextureResource.CreateHalf(2,2,Pixels);
    }
}
