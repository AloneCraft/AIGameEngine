using System.Buffers.Binary;
namespace CSharpGameEngine.Content;
/// <summary>4×4 の区画ごとに詰める画像の形式。番号は保存の形に書くので変えない。</summary>
public enum TextureBlockFormat:byte { Bc1=1,Bc3=2,Bc4=3,Bc5=4,Bc7=5,Astc4x4=6 }
/// <summary>
/// 区画に詰めた画像の大きさと、RGBA8 への戻し方。BC7 と ASTC は区画の書き方が多いので、取り込み側（TextureBlockEncoder）が作る形だけを読む。
/// BC7 はモード 6、ASTC は区分 1 つで重み 4×4（RGB は 8 段、RGBA は 4 段）。
/// </summary>
public static class TextureBlocks {
    /// <summary>ASTC の区画の書き方。重み 4×4 の 8 段と 4 段。</summary>
    public const int AstcRgbMode=0x53,AstcRgbaMode=0x42;
    /// <summary>ASTC の色の持ち方。RGB を直に 2 色、RGBA を直に 2 色。</summary>
    public const int AstcRgbEndpoints=8,AstcRgbaEndpoints=12;
    public static ReadOnlySpan<byte>Bc7Weights=>[0,4,9,13,17,21,26,30,34,38,43,47,51,55,60,64];
    public static ReadOnlySpan<byte>AstcRgbWeights=>[0,9,18,27,37,46,55,64];
    public static ReadOnlySpan<byte>AstcRgbaWeights=>[0,21,43,64];
    public static int BlockBytes(TextureBlockFormat Format)=>Format is TextureBlockFormat.Bc1 or TextureBlockFormat.Bc4?8:16;
    public static int ByteLength(TextureBlockFormat Format,int Width,int Height)=>checked((Width+3)/4*((Height+3)/4)*BlockBytes(Format));
    public static byte[]Decode(TextureBlockFormat Format,ReadOnlySpan<byte>Blocks,int Width,int Height){
        if(!Enum.IsDefined(Format)||Blocks.Length!=ByteLength(Format,Width,Height)){ throw new InvalidDataException("Compressed texture level has the wrong format or length."); }
        var Result=new byte[checked(Width*Height*4)];
        Span<byte>Texels=stackalloc byte[64];
        var Size=BlockBytes(Format);
        var At=0;
        for(var Top=0;Top<Height;Top+=4){
            for(var Left=0;Left<Width;Left+=4){
                DecodeBlock(Format,Blocks.Slice(At,Size),Texels);
                At+=Size;
                for(var Y=0;Y<4&&Top+Y<Height;Y++){
                    Texels.Slice(Y*16,Math.Min(4,Width-Left)*4).CopyTo(Result.AsSpan(((Top+Y)*Width+Left)*4));
                }
            }
        }
        return Result;
    }
    private static void DecodeBlock(TextureBlockFormat Format,ReadOnlySpan<byte>Block,Span<byte>Texels){
        switch(Format){
            case TextureBlockFormat.Bc1:
                DecodeColor(Block,Texels,true);
                break;
            case TextureBlockFormat.Bc3:
                DecodeColor(Block[8..],Texels,false);
                DecodeChannel(Block,Texels,3);
                break;
            case TextureBlockFormat.Bc4:
                DecodeChannel(Block,Texels,0);
                for(var At=0;At<64;At+=4){
                    Texels[At+1]=Texels[At+2]=Texels[At];
                    Texels[At+3]=255;
                }
                break;
            case TextureBlockFormat.Bc5:
                DecodeChannel(Block,Texels,0);
                DecodeChannel(Block[8..],Texels,1);
                // 法線の 3 つ目の成分は、長さが 1 になる値。
                for(var At=0;At<64;At+=4){
                    var X=Texels[At]/127.5f-1f;
                    var Y=Texels[At+1]/127.5f-1f;
                    Texels[At+2]=(byte)Math.Clamp((int)MathF.Round((MathF.Sqrt(Math.Max(0f,1f-X*X-Y*Y))+1f)*127.5f),0,255);
                    Texels[At+3]=255;
                }
                break;
            case TextureBlockFormat.Bc7:
                DecodeBc7(Block,Texels);
                break;
            default:
                DecodeAstc(Block,Texels);
                break;
        }
    }
    /// <summary>赤 5、緑 6、青 5 ビットの色を 8 ビットにする。</summary>
    public static void Expand565(int Value,Span<byte>Color){
        var Red=Value>>11&31;
        var Green=Value>>5&63;
        var Blue=Value&31;
        Color[0]=(byte)(Red<<3|Red>>2);
        Color[1]=(byte)(Green<<2|Green>>4);
        Color[2]=(byte)(Blue<<3|Blue>>2);
        Color[3]=255;
    }
    /// <summary>BC1 の 4 色。<paramref name="Punch"/> が有効で 1 つ目が大きくないときは、3 色と透明。</summary>
    public static void ColorPalette(int First,int Second,bool Punch,Span<byte>Palette){
        Expand565(First,Palette);
        Expand565(Second,Palette[4..]);
        var Three=Punch&&First<=Second;
        for(var Channel=0;Channel<3;Channel++){
            var A=Palette[Channel];
            var B=Palette[4+Channel];
            if(Three){
                Palette[8+Channel]=(byte)((A+B)/2);
                Palette[12+Channel]=0;
            }else{
                Palette[8+Channel]=(byte)((2*A+B+1)/3);
                Palette[12+Channel]=(byte)((A+2*B+1)/3);
            }
        }
        Palette[11]=255;
        Palette[15]=Three?(byte)0:(byte)255;
    }
    private static void DecodeColor(ReadOnlySpan<byte>Block,Span<byte>Texels,bool Punch){
        Span<byte>Palette=stackalloc byte[16];
        ColorPalette(BinaryPrimitives.ReadUInt16LittleEndian(Block),BinaryPrimitives.ReadUInt16LittleEndian(Block[2..]),Punch,Palette);
        var Indices=BinaryPrimitives.ReadUInt32LittleEndian(Block[4..]);
        for(var Texel=0;Texel<16;Texel++){ Palette.Slice((int)(Indices>>Texel*2&3)*4,4).CopyTo(Texels[(Texel*4)..]); }
    }
    /// <summary>BC4 の 8 段。</summary>
    public static void ChannelPalette(int First,int Second,Span<byte>Palette){
        Palette[0]=(byte)First;
        Palette[1]=(byte)Second;
        if(First>Second){
            for(var Step=1;Step<7;Step++){ Palette[Step+1]=(byte)(((7-Step)*First+Step*Second)/7); }
        }else{
            for(var Step=1;Step<5;Step++){ Palette[Step+1]=(byte)(((5-Step)*First+Step*Second)/5); }
            Palette[6]=0;
            Palette[7]=255;
        }
    }
    private static void DecodeChannel(ReadOnlySpan<byte>Block,Span<byte>Texels,int Channel){
        Span<byte>Palette=stackalloc byte[8];
        ChannelPalette(Block[0],Block[1],Palette);
        var Indices=BinaryPrimitives.ReadUInt64LittleEndian(Block)>>16;
        for(var Texel=0;Texel<16;Texel++){ Texels[Texel*4+Channel]=Palette[(int)(Indices>>Texel*3&7)]; }
    }
    private static int Read(ReadOnlySpan<byte>Block,ref int Position,int Count){
        var Value=0;
        for(var Bit=0;Bit<Count;Bit++,Position++){ Value|=(Block[Position>>3]>>(Position&7)&1)<<Bit; }
        return Value;
    }
    private static void DecodeBc7(ReadOnlySpan<byte>Block,Span<byte>Texels){
        var Position=0;
        if(Read(Block,ref Position,7)!=64){ throw new InvalidDataException("Only BC7 mode 6 blocks are supported."); }
        Span<int>Ends=stackalloc int[8];
        for(var Channel=0;Channel<4;Channel++){
            Ends[Channel]=Read(Block,ref Position,7)<<1;
            Ends[4+Channel]=Read(Block,ref Position,7)<<1;
        }
        var First=Read(Block,ref Position,1);
        var Second=Read(Block,ref Position,1);
        for(var Channel=0;Channel<4;Channel++){
            Ends[Channel]|=First;
            Ends[4+Channel]|=Second;
        }
        for(var Texel=0;Texel<16;Texel++){
            var Weight=Bc7Weights[Read(Block,ref Position,Texel==0?3:4)];
            for(var Channel=0;Channel<4;Channel++){ Texels[Texel*4+Channel]=(byte)((64-Weight)*Ends[Channel]+Weight*Ends[4+Channel]+32>>6); }
        }
    }
    /// <summary>ASTC の 2 色の間の値。8 ビットを 16 ビットに広げて混ぜ、上の 8 ビットを返す。</summary>
    public static byte AstcMix(int First,int Second,int Weight)=>(byte)(((First*257)*(64-Weight)+(Second*257)*Weight+32>>6)>>8);
    private static void DecodeAstc(ReadOnlySpan<byte>Block,Span<byte>Texels){
        var Position=0;
        var Mode=Read(Block,ref Position,11);
        var Partitions=Read(Block,ref Position,2);
        var Endpoints=Read(Block,ref Position,4);
        var Alpha=Mode==AstcRgbaMode&&Endpoints==AstcRgbaEndpoints;
        if(Partitions!=0||!Alpha&&(Mode!=AstcRgbMode||Endpoints!=AstcRgbEndpoints)){ throw new InvalidDataException("Unsupported ASTC block."); }
        Span<int>Values=stackalloc int[8];
        Values[6]=Values[7]=255;
        for(var Value=0;Value<(Alpha?8:6);Value++){ Values[Value]=Read(Block,ref Position,8); }
        // 2 つ目の色の合計が小さいときは、青に寄せる別の読み方になる。作らない形なので受け付けない。
        if(Values[1]+Values[3]+Values[5]<Values[0]+Values[2]+Values[4]){ throw new InvalidDataException("Unsupported ASTC endpoint order."); }
        var Bits=Alpha?2:3;
        var Weights=Alpha?AstcRgbaWeights:AstcRgbWeights;
        for(var Texel=0;Texel<16;Texel++){
            var Index=0;
            // 重みは区画の後ろから、逆向きに入っている。
            for(var Bit=0;Bit<Bits;Bit++){
                var At=127-(Texel*Bits+Bit);
                Index|=(Block[At>>3]>>(At&7)&1)<<Bit;
            }
            for(var Channel=0;Channel<4;Channel++){ Texels[Texel*4+Channel]=AstcMix(Values[Channel*2],Values[Channel*2+1],Weights[Index]); }
        }
    }
}
