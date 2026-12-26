using System.Buffers.Binary;
using System.IO.Compression;

namespace CSharpGameEngine.Recipes.Cook;

/// <summary>1 点 4 バイト（赤、緑、青、濃さ）の絵を <c>.png</c> に書く。</summary>
internal static class PngWriter {
    internal static void Write(Stream Output,int Width,int Height,byte[]Pixels){
        Output.Write([137,80,78,71,13,10,26,10]);
        var Header=new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(Header,Width);
        BinaryPrimitives.WriteInt32BigEndian(Header.AsSpan(4),Height);
        // 1 色 8 ビット、4 色。
        Header[8]=8;
        Header[9]=6;
        Chunk(Output,"IHDR"u8,Header);
        using var Packed=new MemoryStream();
        using(var Zip=new ZLibStream(Packed,CompressionLevel.SmallestSize,leaveOpen:true)){
            for(var Row=0;Row<Height;Row++){
                Zip.WriteByte(0);
                Zip.Write(Pixels,Row*Width*4,Width*4);
            }
        }
        Chunk(Output,"IDAT"u8,Packed.ToArray());
        Chunk(Output,"IEND"u8,[]);
    }
    private static void Chunk(Stream Output,ReadOnlySpan<byte>Kind,ReadOnlySpan<byte>Data){
        Span<byte>Number=stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(Number,Data.Length);
        Output.Write(Number);
        Output.Write(Kind);
        Output.Write(Data);
        BinaryPrimitives.WriteUInt32BigEndian(Number,~Check(Check(uint.MaxValue,Kind),Data));
        Output.Write(Number);
    }
    /// <summary>png の決まりの、誤りを見つける値（CRC-32）。</summary>
    private static uint Check(uint Sum,ReadOnlySpan<byte>Data){
        foreach(var Item in Data){
            Sum^=Item;
            for(var Bit=0;Bit<8;Bit++){ Sum=Sum>>1^0xEDB88320u*(Sum&1u); }
        }
        return Sum;
    }
}
