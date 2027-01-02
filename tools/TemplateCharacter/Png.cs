using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Text;
namespace AIGameEngine.TemplateCharacter;

/// <summary>線形の色の並びを、8ビットの PNG で書き出す。</summary>
internal static class Png{
    private static readonly byte[] Signature=[137,80,78,71,13,10,26,10];

    public static void Write(string Path,Vector3[] Color,int Width,int Height){
        var Header=new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(Header,Width);
        BinaryPrimitives.WriteInt32BigEndian(Header.AsSpan(4),Height);
        // 1色あたり8ビット、赤緑青の3色。
        Header[8]=8;
        Header[9]=2;
        using var Output=File.Create(Path);
        Output.Write(Signature);
        WriteChunk(Output,"IHDR",Header);
        WriteChunk(Output,"IDAT",Compress(Rows(Color,Width,Height)));
        WriteChunk(Output,"IEND",[]);
    }

    /// <summary>横1列ごとに、加工なしの印（0）を先頭に付けた並び。</summary>
    private static byte[] Rows(Vector3[] Color,int Width,int Height){
        var Stride=Width*3+1;
        var Rows=new byte[Height*Stride];
        for(var Y=0;Y<Height;Y++){
            for(var X=0;X<Width;X++){
                var Value=Vector3.Clamp(Color[X+Y*Width],Vector3.Zero,Vector3.One);
                for(var Channel=0;Channel<3;Channel++){
                    Rows[Y*Stride+1+X*3+Channel]=(byte)(MathF.Pow(Value[Channel],1/2.2f)*255);
                }
            }
        }
        return Rows;
    }

    private static byte[] Compress(byte[] Data){
        using var Packed=new MemoryStream();
        using(var Zip=new ZLibStream(Packed,CompressionLevel.Optimal,true)){
            Zip.Write(Data);
        }
        return Packed.ToArray();
    }

    private static void WriteChunk(Stream Output,string Name,byte[] Data){
        byte[] Body=[..Encoding.ASCII.GetBytes(Name),..Data];
        Span<byte> Number=stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(Number,Data.Length);
        Output.Write(Number);
        Output.Write(Body);
        BinaryPrimitives.WriteUInt32BigEndian(Number,Crc32(Body));
        Output.Write(Number);
    }

    private static uint Crc32(byte[] Data){
        var Check=uint.MaxValue;
        foreach(var Byte in Data){
            Check^=Byte;
            for(var Bit=0;Bit<8;Bit++){
                Check=(Check&1)!=0?Check>>1^0xEDB88320:Check>>1;
            }
        }
        return ~Check;
    }
}
