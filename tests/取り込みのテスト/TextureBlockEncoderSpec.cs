using AssetRipper.TextureDecoder.Astc;
using AssetRipper.TextureDecoder.Bc;
using AssetRipper.TextureDecoder.Rgb.Formats;
using CSharpGameEngine.Content;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Import.Images;

namespace CSharpGameEngine.ContentCompiler.Tests;

/// <summary>詰めた区画を第三者の復号器で戻し、元の画像との差と、エンジンの読み方が同じことを確かめる。</summary>
public sealed class TextureBlockEncoderSpec {
    /// <summary>なだらかな色の変化に、少しのざらつきと、ふちのある丸を置いた画像。</summary>
    private static byte[]Picture(int Width,int Height,bool Alpha){
        var Pixels=new byte[Width*Height*4];
        var Random=new Random(7);
        for(var Y=0;Y<Height;Y++){
            for(var X=0;X<Width;X++){
                var Inside=(X-Width/2)*(X-Width/2)+(Y-Height/2)*(Y-Height/2)<Width*Height/12;
                var Noise=Random.Next(-3,4);
                var At=(Y*Width+X)*4;
                Pixels[At]=Byte(X*255/Math.Max(1,Width-1)+Noise+(Inside?60:0));
                Pixels[At+1]=Byte(Y*255/Math.Max(1,Height-1)+Noise);
                Pixels[At+2]=Byte(128+Noise-(Inside?80:0));
                Pixels[At+3]=Alpha?Byte((X+Y)*255/Math.Max(1,Width+Height-2)):(byte)255;
            }
        }
        return Pixels;
        static byte Byte(int Value)=>(byte)Math.Clamp(Value,0,255);
    }
    /// <summary>第三者の復号器で RGBA8 にする。</summary>
    private static byte[]Reference(TextureBlockFormat Format,byte[]Blocks,int Width,int Height){
        var Output=new ColorRGBA<byte>[Width*Height];
        var Span=Output.AsSpan();
        // 大きさが 4 の倍数でないときは、区画の大きさで戻してから切り出す。
        var Wide=(Width+3)/4*4;
        var High=(Height+3)/4*4;
        var Padded=new ColorRGBA<byte>[Wide*High];
        switch(Format){
            case TextureBlockFormat.Bc1:Bc1.Decompress<ColorRGBA<byte>,byte>(Blocks,Wide,High,Padded.AsSpan());break;
            case TextureBlockFormat.Bc3:Bc3.Decompress<ColorRGBA<byte>,byte>(Blocks,Wide,High,Padded.AsSpan());break;
            case TextureBlockFormat.Bc4:Bc4.Decompress<ColorRGBA<byte>,byte>(Blocks,Wide,High,Padded.AsSpan());break;
            case TextureBlockFormat.Bc5:Bc5.Decompress<ColorRGBA<byte>,byte>(Blocks,Wide,High,Padded.AsSpan());break;
            case TextureBlockFormat.Bc7:Bc7.Decompress<ColorRGBA<byte>,byte>(Blocks,Wide,High,Padded.AsSpan());break;
            default:AstcDecoder.DecodeASTC<ColorRGBA<byte>,byte>(Blocks,Wide,High,4,4,Padded.AsSpan());break;
        }
        for(var Y=0;Y<Height;Y++){ Padded.AsSpan(Y*Wide,Width).CopyTo(Span[(Y*Width)..]); }
        return [..Output.SelectMany(static Color=>new[]{Color.R,Color.G,Color.B,Color.A})];
    }
    /// <summary><paramref name="Channels"/> の成分だけの PSNR（dB）。</summary>
    private static double Psnr(byte[]Expected,byte[]Actual,string Channels){
        var Sum=0.0;
        var Count=0;
        for(var At=0;At<Expected.Length;At+=4){
            foreach(var Channel in Channels){
                var Index=At+"rgba".IndexOf(Channel);
                var Difference=Expected[Index]-Actual[Index];
                Sum+=(double)Difference*Difference;
                Count++;
            }
        }
        return Sum==0?99:10*Math.Log10(255.0*255.0*Count/Sum);
    }
    private static void Agrees(byte[]Reference,byte[]Engine,string Channels){
        for(var At=0;At<Reference.Length;At+=4){
            foreach(var Channel in Channels){
                var Index=At+"rgba".IndexOf(Channel);
                Assert.True(Math.Abs(Reference[Index]-Engine[Index])<=1,$"pixel {At/4} {Channel}: decoder {Reference[Index]}, engine {Engine[Index]}");
            }
        }
    }

    [Theory]
    [InlineData(TextureBlockFormat.Bc1,"rgb",false,8,33.0)]
    [InlineData(TextureBlockFormat.Bc3,"rgba",true,16,34.0)]
    [InlineData(TextureBlockFormat.Bc4,"r",false,8,42.0)]
    [InlineData(TextureBlockFormat.Bc5,"rg",false,16,42.0)]
    [InlineData(TextureBlockFormat.Bc7,"rgb",false,16,38.0)]
    [InlineData(TextureBlockFormat.Bc7,"rgba",true,16,36.0)]
    [InlineData(TextureBlockFormat.Astc4x4,"rgb",false,16,36.0)]
    [InlineData(TextureBlockFormat.Astc4x4,"rgba",true,16,32.0)]
    public void Encode(TextureBlockFormat Format,string Channels,bool Alpha,int BlockBytes,double Minimum){
        foreach(var (Width,Height) in new[]{(128,128),(13,7),(1,1)}){
            var Source=Picture(Width,Height,Alpha);
            var Blocks=TextureBlockEncoder.Encode(Format,Source,Width,Height);
            Assert.Equal((Width+3)/4*((Height+3)/4)*BlockBytes,Blocks.Length);
            var Decoded=Reference(Format,Blocks,Width,Height);
            // 小さい画像は 1 区画の中で横と縦の両方に色が大きく変わり、2 色の直線では表しきれない。
            var Limit=Width==128?Minimum:22.0;
            var Quality=Psnr(Source,Decoded,Channels);
            Assert.True(Quality>=Limit,$"{Format} {Width}x{Height}: {Quality:0.0} dB");
            Agrees(Decoded,TextureBlocks.Decode(Format,Blocks,Width,Height),Channels);
        }
        {
            //上下左右を逆にして、区画の 1 点目が明るい側になる画像も同じ画質になる
            var Source=Picture(128,128,Alpha).Chunk(4).Reverse().SelectMany(static Pixel=>Pixel).ToArray();
            var Decoded=Reference(Format,TextureBlockEncoder.Encode(Format,Source,128,128),128,128);
            var Quality=Psnr(Source,Decoded,Channels);
            Assert.True(Quality>=Minimum,$"{Format} reversed: {Quality:0.0} dB");
        }
        {
            //白と黒だけの区画は、1 点目が白でも黒でもそのまま戻る
            foreach(var First in new byte[]{255,0}){
                var Source=Enumerable.Range(0,16).SelectMany(Index=>{
                    var Value=Index==0?First:(byte)(255-First);
                    return new byte[]{Value,Value,Value,255};
                }).ToArray();
                var Decoded=Reference(Format,TextureBlockEncoder.Encode(Format,Source,4,4),4,4);
                Assert.True(Psnr(Source,Decoded,Channels)>=45,$"{Format} two tone {First}: {Psnr(Source,Decoded,Channels):0.0} dB");
            }
        }
        {
            //1 色の区画は、ほぼそのまま戻る
            var Flat=Enumerable.Repeat(new byte[]{200,100,50,Alpha?(byte)128:(byte)255},16).SelectMany(static Pixel=>Pixel).ToArray();
            var Decoded=Reference(Format,TextureBlockEncoder.Encode(Format,Flat,4,4),4,4);
            Assert.True(Psnr(Flat,Decoded,Channels)>=40,$"{Format} flat: {Psnr(Flat,Decoded,Channels):0.0} dB");
        }
    }

    [Fact]public void BuildTexturePayload(){
        const int Size=64;
        var Source=Picture(Size,Size,false);
        var Plain=ImageOutputCompiler.BuildTexturePayload(Size,Size,Source,ImageOutputSettings.For(TextureUsage.Color));
        {
            //詰め方を指定すると小さくなり、読むと同じ大きさの段が戻る
            foreach(var (Usage,Compression,Channels,Ratio) in new[]{(TextureUsage.Color,TextureCompression.Auto,"rgb",3.5),(TextureUsage.Color,TextureCompression.Bc1,"rgb",7.0),
                (TextureUsage.Color,TextureCompression.Astc4x4,"rgb",3.5),(TextureUsage.Roughness,TextureCompression.Auto,"rgb",7.0),(TextureUsage.Normal,TextureCompression.Auto,"rg",3.5)}){
                var Settings=ImageOutputSettings.For(Usage);
                var Expected=ImageArtifactCodec.ReadTexture(ImageOutputCompiler.BuildTexturePayload(Size,Size,Source,Settings));
                Settings.Compression=Compression;
                var Payload=ImageOutputCompiler.BuildTexturePayload(Size,Size,Source,Settings);
                Assert.True(Plain.Length>=Payload.Length*Ratio,$"{Usage} {Compression}: {Plain.Length}/{Payload.Length}");
                var Read=ImageArtifactCodec.ReadTexture(Payload);
                Assert.Equal(Expected.Srgb,Read.Srgb);
                Assert.Equal(Expected.Levels.Length,Read.Levels.Length);
                Assert.Equal(Expected.Levels.Select(static Level=>(Level.Width,Level.Height)),Read.Levels.Select(static Level=>(Level.Width,Level.Height)));
                Assert.True(Psnr(Expected.Levels[0].Pixels,Read.Levels[0].Pixels,Channels)>=30,$"{Usage} {Compression}: {Psnr(Expected.Levels[0].Pixels,Read.Levels[0].Pixels,Channels):0.0} dB");
            }
        }
        {
            //壊れた保存データは読まない
            var Settings=ImageOutputSettings.For(TextureUsage.Color);
            Settings.Compression=TextureCompression.Bc7;
            var Payload=ImageOutputCompiler.BuildTexturePayload(Size,Size,Source,Settings);
            Assert.Throws<InvalidDataException>(()=>ImageArtifactCodec.ReadTexture(Payload.AsSpan(0,Payload.Length-1)));
            Assert.Throws<InvalidDataException>(()=>ImageArtifactCodec.ReadTexture([..Payload,0]));
            var Unknown=Payload.ToArray();
            Unknown[5]=99;
            Assert.Throws<InvalidDataException>(()=>ImageArtifactCodec.ReadTexture(Unknown));
        }
    }

    [Fact]public void Options(){
        var Settings=ImageImportSettings.Initial("a_color.png");
        {
            //指定しなければ、これまでの設定の書き方は変わらない
            Assert.DoesNotContain(Settings.ToOptions().Keys,static Key=>Key.EndsWith("compression"));
        }
        {
            Settings.Outputs[0].Compression=TextureCompression.Astc4x4;
            Assert.Equal("astc4x4",Settings.ToOptions()["image.outputs.0.compression"]);
            Assert.Equal(TextureCompression.Astc4x4,ImageImportSettings.FromOptions(Settings.ToOptions()).Outputs[0].Compression);
        }
        {
            //成分が足りなくなる組み合わせは受け付けない
            Settings.Outputs[0].Compression=TextureCompression.Bc4;
            Assert.Throws<ArgumentException>(Settings.Validate);
            Settings.Outputs[0].Compression=TextureCompression.Bc5;
            Assert.Throws<ArgumentException>(Settings.Validate);
        }
    }
}
