using System.Buffers.Binary;
using System.Text;
namespace CSharpGameEngine.Rendering;
/// <summary>
/// 小数の値を持つ画像を読む。0〜1 に収まらない明るさ、位置や向きを書いた画像に使う。
/// 受け付けるのは、Radiance の <c>.hdr</c> と、圧縮していない小数の <c>.dds</c>（RGBA16F、RGBA32F、R16F、R32F、RG16F、RG32F）。どちらも赤・緑・青・透明度の 16 ビット小数に直す。
/// </summary>
public static class HalfImageDecoder {
    private const int DdsHeaderSize=148;
    private const int MaximumSide=16384;
    /// <summary>小数の画像の形式か。先頭の印だけを見る。</summary>
    public static bool Recognizes(ReadOnlySpan<byte>Bytes)=>Bytes.StartsWith("DDS "u8)||Bytes.StartsWith("#?"u8);
    public static RenderTextureResource Decode(ReadOnlySpan<byte>Bytes){
        if(Bytes.StartsWith("DDS "u8)){ return DecodeDds(Bytes); }
        return DecodeRadiance(Bytes);
    }
    private static void CheckSize(int Width,int Height){
        if(Width is <1 or >MaximumSide||Height is <1 or >MaximumSide){ throw new InvalidDataException($"The image is {Width} x {Height}, which is outside 1 to {MaximumSide}."); }
    }
    private static RenderTextureResource DecodeDds(ReadOnlySpan<byte>Bytes){
        if(Bytes.Length<DdsHeaderSize||!Bytes.Slice(84,4).SequenceEqual("DX10"u8)){ throw new InvalidDataException("The DDS image needs the DX10 header."); }
        var Height=BinaryPrimitives.ReadInt32LittleEndian(Bytes[12..]);
        var Width=BinaryPrimitives.ReadInt32LittleEndian(Bytes[16..]);
        CheckSize(Width,Height);
        // DXGI_FORMAT の番号。成分の数と、1 成分のバイト数。
        var (Channels,Size)=BinaryPrimitives.ReadInt32LittleEndian(Bytes[128..]) switch{
            2=>(4,4),
            10=>(4,2),
            16=>(2,4),
            34=>(2,2),
            41=>(1,4),
            54=>(1,2),
            var Other=>throw new InvalidDataException($"The DDS format {Other} is not one of the supported floating point formats."),
        };
        var Stride=Channels*Size;
        if(Bytes.Length-DdsHeaderSize<(long)Width*Height*Stride){ throw new InvalidDataException("The DDS image ends too early."); }
        var Pixels=new byte[checked(Width*Height*8)];
        for(var Index=0;Index<Width*Height;Index++){
            var From=Bytes[(DdsHeaderSize+Index*Stride)..];
            for(var Channel=0;Channel<4;Channel++){
                var Value=Channel==3?Half.One:Half.Zero;
                if(Channel<Channels){
                    Value=Size==2?BinaryPrimitives.ReadHalfLittleEndian(From[(Channel*2)..]):(Half)BinaryPrimitives.ReadSingleLittleEndian(From[(Channel*4)..]);
                }
                BinaryPrimitives.WriteHalfLittleEndian(Pixels.AsSpan(Index*8+Channel*2),Value);
            }
        }
        return RenderTextureResource.CreateHalf(Width,Height,Pixels);
    }
    private static RenderTextureResource DecodeRadiance(ReadOnlySpan<byte>Bytes){
        var At=0;
        string Line(ReadOnlySpan<byte>From){
            var End=From[At..].IndexOf((byte)'\n');
            if(End<0){ throw new InvalidDataException("The HDR image has no end of its header."); }
            var Text=Encoding.ASCII.GetString(From.Slice(At,End)).TrimEnd('\r');
            At+=End+1;
            return Text;
        }
        while(Line(Bytes).Length>0){ }
        var Parts=Line(Bytes).Split(' ');
        if(Parts.Length!=4||Parts[0]!="-Y"||Parts[2]!="+X"||!int.TryParse(Parts[1],out var Height)||!int.TryParse(Parts[3],out var Width)){
            throw new InvalidDataException("The HDR image must be written from the top left (-Y height +X width).");
        }
        CheckSize(Width,Height);
        var Pixels=new byte[checked(Width*Height*8)];
        var Row=new byte[Width*4];
        byte Next(ReadOnlySpan<byte>From){
            if(At>=From.Length){ throw new InvalidDataException("The HDR image ends too early."); }
            return From[At++];
        }
        for(var Y=0;Y<Height;Y++){
            Span<byte>Head=[Next(Bytes),Next(Bytes),Next(Bytes),Next(Bytes)];
            if(Head[0]==2&&Head[1]==2&&(Head[2]<<8|Head[3])==Width){
                // 1 行を成分ごとに分け、同じ値の続きを縮めた形。
                for(var Channel=0;Channel<4;Channel++){
                    for(var X=0;X<Width;){
                        var Count=(int)Next(Bytes);
                        var Repeat=Count>128;
                        if(Repeat){ Count-=128; }
                        if(Count==0||X+Count>Width){ throw new InvalidDataException("The HDR image has a broken row."); }
                        var Value=Repeat?Next(Bytes):(byte)0;
                        for(;Count>0;Count--,X++){ Row[X*4+Channel]=Repeat?Value:Next(Bytes); }
                    }
                }
            } else {
                Head.CopyTo(Row);
                for(var Index=4;Index<Row.Length;Index++){ Row[Index]=Next(Bytes); }
            }
            for(var X=0;X<Width;X++){
                var Scale=Row[X*4+3]==0?0f:MathF.ScaleB(1f,Row[X*4+3]-136);
                var To=Pixels.AsSpan((Y*Width+X)*8);
                for(var Channel=0;Channel<3;Channel++){ BinaryPrimitives.WriteHalfLittleEndian(To[(Channel*2)..],(Half)MathF.Min(Row[X*4+Channel]*Scale,65504f)); }
                BinaryPrimitives.WriteHalfLittleEndian(To[6..],Half.One);
            }
        }
        return RenderTextureResource.CreateHalf(Width,Height,Pixels);
    }
}
