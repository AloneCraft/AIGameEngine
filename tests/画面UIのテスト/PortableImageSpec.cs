using System.Buffers.Binary;
using System.IO.Compression;
using CSharpGameEngine.Runtime.Windows;
namespace CSharpGameEngine.Tests;
/// <summary>ブラウザーと Android で、画面用の png と jpg をほどく。Windows は、OS の部品でほどく。</summary>
public class PortableImageSpec{
    private static byte[]Chunk(string Name,byte[]Body){
        var Result=new byte[Body.Length+12];
        BinaryPrimitives.WriteInt32BigEndian(Result,Body.Length);
        System.Text.Encoding.ASCII.GetBytes(Name).CopyTo(Result,4);
        Body.CopyTo(Result,8);
        BinaryPrimitives.WriteUInt32BigEndian(Result.AsSpan(Body.Length+8),Check(Result.AsSpan(4,Body.Length+4)));
        return Result;
    }
    private static uint Check(ReadOnlySpan<byte>Data){
        var Value=uint.MaxValue;
        foreach(var Byte in Data){
            Value^=Byte;
            for(var Bit=0;Bit<8;Bit++){ Value=(Value>>1)^(0xEDB88320u&(0u-(Value&1u))); }
        }
        return ~Value;
    }
    /// <param name="Kind">色の種類。0 灰色、2 赤緑青、3 番号、6 赤緑青と濃さ。</param>
    private static byte[]Png(int Width,int Height,byte Kind,byte[]Rows,params byte[][]Before){
        var Head=new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(Head,Width);
        BinaryPrimitives.WriteInt32BigEndian(Head.AsSpan(4),Height);
        Head[8]=8;
        Head[9]=Kind;
        using var Packed=new MemoryStream();
        using(var Pack=new ZLibStream(Packed,CompressionLevel.Fastest,true)){ Pack.Write(Rows); }
        return [0x89,0x50,0x4E,0x47,0x0D,0x0A,0x1A,0x0A,.. Chunk("IHDR",Head),.. Before.SelectMany(static Item=>Item),.. Chunk("IDAT",Packed.ToArray()),.. Chunk("IEND",[])];
    }

    [Fact,Trait("Category","Unit")]
    public void PNGは4つの色の持ち方を同じ並びへ直す(){
        //透き通った所の色も、書いてあるまま残す
        var Clear=PortableImage.Decode(Png(2,2,6,[0,10,20,30,0,40,50,60,128,0,70,80,90,255,1,2,3,4]));
        Assert.Equal((2,2),(Clear.Width,Clear.Height));
        Assert.Equal(new byte[]{10,20,30,0,40,50,60,128,70,80,90,255,1,2,3,4},Clear.Rgba8);
        Assert.Equal(new byte[]{1,2,3,255,4,5,6,255},PortableImage.Decode(Png(2,1,2,[0,1,2,3,4,5,6])).Rgba8);
        Assert.Equal(new byte[]{9,9,9,255,200,200,200,255},PortableImage.Decode(Png(2,1,0,[0,9,200])).Rgba8);
        Assert.Equal(new byte[]{4,5,6,50,1,2,3,255},PortableImage.Decode(Png(2,1,3,[0,1,0],Chunk("PLTE",[1,2,3,4,5,6]),Chunk("tRNS",[255,50]))).Rgba8);
        //前の行との差で書いた行
        Assert.Equal(new byte[]{5,5,5,255,8,9,10,255},PortableImage.Decode(Png(1,2,2,[0,5,5,5,2,3,4,5])).Rgba8);
    }

    [Fact,Trait("Category","Unit")]
    public void 壊れた絵と大きすぎる絵は理由を付けて断る(){
        Assert.Throws<InvalidDataException>(()=>PortableImage.Decode([]));
        Assert.Throws<InvalidDataException>(()=>PortableImage.Decode([1,2,3,4,5,6,7,8,9,10]));
        Assert.Throws<InvalidDataException>(()=>PortableImage.Decode(Png(2,2,6,[0,10,20,30,0,40,50,60,128])[..60]));
        Assert.Throws<InvalidDataException>(()=>PortableImage.Decode(Png(100_000,100_000,6,[0])));
    }
}
