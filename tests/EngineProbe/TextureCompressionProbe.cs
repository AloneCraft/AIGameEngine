using System.Diagnostics;
using System.Numerics;
using System.Text.Json.Nodes;
using CSharpGameEngine.Content;
using CSharpGameEngine.Import.Images;

namespace AIGameEngine.EngineProbe;

/// <summary>画像を区画に詰めたときの、画質（PSNR）、大きさ、時間を測る。画像は、照明の基準の絵 6 枚と、式で作る法線の画像。</summary>
internal static class TextureCompressionProbe{
    internal static JsonObject Run(){
        var Folder=Path.Combine(Root(),"features","lighting.baseline");
        var Pictures=Directory.GetFiles(Folder,"room-*.png").Order(StringComparer.Ordinal).Select(static File_=>Load(File.ReadAllBytes(File_))).ToArray();
        var Normal=Normals(960,540);
        var Result=new JsonObject{["pictures"]=Pictures.Length,["width"]=Pictures[0].Width,["height"]=Pictures[0].Height,["processors"]=Environment.ProcessorCount};
        foreach(var Format in Enum.GetValues<TextureBlockFormat>()){
            var Sources=Format==TextureBlockFormat.Bc5?[Normal]:Pictures;
            var Channels=Format switch{TextureBlockFormat.Bc4=>1,TextureBlockFormat.Bc5=>2,_=>3};
            // 1 回目は実行の準備の時間が入るので、捨てる。
            _=TextureBlocks.Decode(Format,TextureBlockEncoder.Encode(Format,Sources[0].Pixels,Sources[0].Width,Sources[0].Height),Sources[0].Width,Sources[0].Height);
            double Encoding=0,Decoding=0,Worst=double.MaxValue,Sum=0;
            long Packed=0,Plain=0;
            foreach(var (Width,Height,Pixels) in Sources){
                var Watch=Stopwatch.StartNew();
                var Blocks=TextureBlockEncoder.Encode(Format,Pixels,Width,Height);
                Encoding+=Watch.Elapsed.TotalMilliseconds;
                Watch.Restart();
                var Decoded=TextureBlocks.Decode(Format,Blocks,Width,Height);
                Decoding+=Watch.Elapsed.TotalMilliseconds;
                var Quality=Psnr(Pixels,Decoded,Channels);
                Worst=Math.Min(Worst,Quality);
                Sum+=Quality;
                Packed+=Blocks.Length;
                Plain+=Pixels.Length;
            }
            var Megapixels=Plain/4/1e6;
            Result[Format.ToString()]=new JsonObject{
                ["psnrMean"]=Math.Round(Sum/Sources.Length,1),["psnrWorst"]=Math.Round(Worst,1),["sizeRatio"]=Math.Round((double)Plain/Packed,2),
                ["encodeMsPerMegapixel"]=Math.Round(Encoding/Megapixels,1),["decodeMsPerMegapixel"]=Math.Round(Decoding/Megapixels,1)};
        }
        return Result;
    }
    private static string Root(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder is not null;Folder=Folder.Parent){
            if(File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){return Folder.FullName;}
        }
        throw new InvalidOperationException("リポジトリの場所が分からない");
    }
    private static (int Width,int Height,byte[] Pixels) Load(byte[] Data){
        var Image=PngImage.Read(Data);
        var Pixels=new byte[Image.Width*Image.Height*4];
        for(var Y=0;Y<Image.Height;Y++){
            for(var X=0;X<Image.Width;X++){
                var (R,G,B)=Image.At(X,Y);
                var At=(Y*Image.Width+X)*4;
                Pixels[At]=(byte)R;
                Pixels[At+1]=(byte)G;
                Pixels[At+2]=(byte)B;
                Pixels[At+3]=255;
            }
        }
        return (Image.Width,Image.Height,Pixels);
    }
    /// <summary>なだらかな丸い凹凸の法線の画像。</summary>
    private static (int Width,int Height,byte[] Pixels) Normals(int Width,int Height){
        var Pixels=new byte[Width*Height*4];
        for(var Y=0;Y<Height;Y++){
            for(var X=0;X<Width;X++){
                var Normal=Vector3.Normalize(new(MathF.Sin(X*0.11f)*0.6f,MathF.Cos(Y*0.07f)*0.6f,1));
                var At=(Y*Width+X)*4;
                for(var Channel=0;Channel<3;Channel++){Pixels[At+Channel]=(byte)Math.Clamp((int)MathF.Round((Normal[Channel]+1)*127.5f),0,255);}
                Pixels[At+3]=255;
            }
        }
        return (Width,Height,Pixels);
    }
    private static double Psnr(byte[] Expected,byte[] Actual,int Channels){
        var Sum=0.0;
        for(var At=0;At<Expected.Length;At+=4){
            for(var Channel=0;Channel<Channels;Channel++){
                var Difference=Expected[At+Channel]-Actual[At+Channel];
                Sum+=(double)Difference*Difference;
            }
        }
        return Sum==0?99:10*Math.Log10(255.0*255.0*(Expected.Length/4*Channels)/Sum);
    }
}
