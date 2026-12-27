using System.Buffers.Binary;
using System.Numerics;
using CSharpGameEngine.Content;
namespace CSharpGameEngine.Import.Images;
/// <summary>
/// RGBA8 の画像を、4×4 の区画に詰める。区画ごとに色の並びの向きを求めて両端の 2 色を選び、各点に近い段を当ててから、両端を当てはめ直す。
/// 区画ごとに別々なので、並べて実行する。結果はスレッドの数で変わらない。
/// </summary>
public static class TextureBlockEncoder {
    /// <summary>両端を当てはめ直す回数。</summary>
    private const int Refinements=3;
    public static byte[]Encode(TextureBlockFormat Format,ReadOnlySpan<byte>Pixels,int Width,int Height){
        if(!Enum.IsDefined(Format)||Width<1||Height<1||Pixels.Length!=checked(Width*Height*4)){ throw new ArgumentException("IMAGE_TEXTURE: invalid block source."); }
        var Source=Pixels.ToArray();
        var Result=new byte[TextureBlocks.ByteLength(Format,Width,Height)];
        var Size=TextureBlocks.BlockBytes(Format);
        var Across=(Width+3)/4;
        Parallel.For(0,(Height+3)/4,Row=>{
            Span<byte>Texels=stackalloc byte[64];
            for(var Column=0;Column<Across;Column++){
                // 画像の端では、端の点を繰り返す。
                for(var Y=0;Y<4;Y++){
                    for(var X=0;X<4;X++){
                        var From=(Math.Min(Row*4+Y,Height-1)*Width+Math.Min(Column*4+X,Width-1))*4;
                        Source.AsSpan(From,4).CopyTo(Texels[((Y*4+X)*4)..]);
                    }
                }
                var Block=Result.AsSpan((Row*Across+Column)*Size,Size);
                switch(Format){
                    case TextureBlockFormat.Bc1:
                        EncodeColor(Texels,Block);
                        break;
                    case TextureBlockFormat.Bc3:
                        EncodeChannel(Texels,3,Block);
                        EncodeColor(Texels,Block[8..]);
                        break;
                    case TextureBlockFormat.Bc4:
                        EncodeChannel(Texels,0,Block);
                        break;
                    case TextureBlockFormat.Bc5:
                        EncodeChannel(Texels,0,Block);
                        EncodeChannel(Texels,1,Block[8..]);
                        break;
                    case TextureBlockFormat.Bc7:
                        EncodeBc7(Texels,Block);
                        break;
                    default:
                        EncodeAstc(Texels,Block);
                        break;
                }
            }
        });
        return Result;
    }
    private static Vector4 Texel(ReadOnlySpan<byte>Texels,int Index)=>new(Texels[Index*4],Texels[Index*4+1],Texels[Index*4+2],Texels[Index*4+3]);
    /// <summary>色が一番広がる向きの、両端の色。<paramref name="Mask"/> が 0 の成分は使わない。</summary>
    private static (Vector4 Low,Vector4 High)Fit(ReadOnlySpan<byte>Texels,Vector4 Mask){
        var Mean=Vector4.Zero;
        var Minimum=new Vector4(255);
        var Maximum=Vector4.Zero;
        for(var Index=0;Index<16;Index++){
            var Color=Texel(Texels,Index)*Mask;
            Mean+=Color;
            Minimum=Vector4.Min(Minimum,Color);
            Maximum=Vector4.Max(Maximum,Color);
        }
        Mean/=16;
        var Axis=Maximum-Minimum;
        for(var Step=0;Step<8;Step++){
            var Next=Vector4.Zero;
            for(var Index=0;Index<16;Index++){
                var Offset=Texel(Texels,Index)*Mask-Mean;
                Next+=Offset*Vector4.Dot(Offset,Axis);
            }
            if(Next.LengthSquared()<1e-6f){ break; }
            Axis=Vector4.Normalize(Next);
        }
        if(Axis.LengthSquared()<1e-6f){ return (Mean,Mean); }
        Axis=Vector4.Normalize(Axis);
        var Low=float.MaxValue;
        var High=float.MinValue;
        for(var Index=0;Index<16;Index++){
            var Along=Vector4.Dot(Texel(Texels,Index)*Mask-Mean,Axis);
            Low=Math.Min(Low,Along);
            High=Math.Max(High,Along);
        }
        return (Clamp(Mean+Axis*Low),Clamp(Mean+Axis*High));
    }
    private static Vector4 Clamp(Vector4 Value)=>Vector4.Clamp(Value,Vector4.Zero,new(255));
    /// <summary>各点に一番近い段を当てる。返すのは差の 2 乗の合計。</summary>
    private static float Choose(ReadOnlySpan<byte>Texels,ReadOnlySpan<byte>Palette,Vector4 Mask,Span<byte>Indices){
        var Total=0f;
        for(var Index=0;Index<16;Index++){
            var Color=Texel(Texels,Index);
            var Best=float.MaxValue;
            for(var Entry=0;Entry<Palette.Length/4;Entry++){
                var Difference=(Color-Texel(Palette,Entry))*Mask;
                var Error=Difference.LengthSquared();
                if(Error<Best){
                    Best=Error;
                    Indices[Index]=(byte)Entry;
                }
            }
            Total+=Best;
        }
        return Total;
    }
    /// <summary>当てた段を変えずに、差が一番小さくなる両端の色を求める。<paramref name="Ratios"/> は段ごとの 2 つ目の色の割合。</summary>
    private static bool Solve(ReadOnlySpan<byte>Texels,ReadOnlySpan<byte>Indices,ReadOnlySpan<float>Ratios,ref Vector4 First,ref Vector4 Second){
        float AA=0,AB=0,BB=0;
        var AX=Vector4.Zero;
        var BX=Vector4.Zero;
        for(var Index=0;Index<16;Index++){
            var B=Ratios[Indices[Index]];
            var A=1-B;
            var Color=Texel(Texels,Index);
            AA+=A*A;
            AB+=A*B;
            BB+=B*B;
            AX+=Color*A;
            BX+=Color*B;
        }
        var Determinant=AA*BB-AB*AB;
        if(Math.Abs(Determinant)<1e-4f){ return false; }
        First=Clamp((AX*BB-BX*AB)/Determinant);
        Second=Clamp((BX*AA-AX*AB)/Determinant);
        return true;
    }
    private static int Pack565(Vector4 Color)=>(int)MathF.Round(Color.X*31/255)<<11|(int)MathF.Round(Color.Y*63/255)<<5|(int)MathF.Round(Color.Z*31/255);
    private static void EncodeColor(ReadOnlySpan<byte>Texels,Span<byte>Block){
        var Mask=new Vector4(1,1,1,0);
        var (Low,High)=Fit(Texels,Mask);
        ReadOnlySpan<float>Ratios=[0f,1f,1f/3f,2f/3f];
        Span<byte>Palette=stackalloc byte[16];
        Span<byte>Indices=stackalloc byte[16];
        var Best=float.MaxValue;
        for(var Round=0;Round<=Refinements;Round++){
            var First=Pack565(High);
            var Second=Pack565(Low);
            // 4 色の読み方にするため、1 つ目を大きくする。同じなら、どの点も 1 つ目を使う。
            if(First<Second){ (First,Second)=(Second,First); }
            TextureBlocks.ColorPalette(First,Second,First!=Second,Palette);
            var Error=Choose(Texels,First==Second?Palette[..4]:Palette,Mask,Indices);
            if(Error<Best){
                Best=Error;
                BinaryPrimitives.WriteUInt16LittleEndian(Block,(ushort)First);
                BinaryPrimitives.WriteUInt16LittleEndian(Block[2..],(ushort)Second);
                uint Bits=0;
                for(var Index=0;Index<16;Index++){ Bits|=(uint)(First==Second?0:Indices[Index])<<Index*2; }
                BinaryPrimitives.WriteUInt32LittleEndian(Block[4..],Bits);
            }
            if(First==Second||!Solve(Texels,Indices,Ratios,ref High,ref Low)){ break; }
        }
    }
    private static void EncodeChannel(ReadOnlySpan<byte>Texels,int Channel,Span<byte>Block){
        var Minimum=255;
        var Maximum=0;
        for(var Index=0;Index<16;Index++){
            Minimum=Math.Min(Minimum,Texels[Index*4+Channel]);
            Maximum=Math.Max(Maximum,Texels[Index*4+Channel]);
        }
        Span<byte>Palette=stackalloc byte[8];
        var Best=int.MaxValue;
        var Written=0UL;
        // 両端を少し内側へ寄せた方が、間の値が近くなることがある。
        var Inset=Math.Max(1,(Maximum-Minimum)/32);
        for(var Down=0;Down<=2;Down++){
            for(var Up=0;Up<=2;Up++){
                var First=Math.Max(Minimum,Maximum-Down*Inset);
                var Second=Math.Min(First,Minimum+Up*Inset);
                TextureBlocks.ChannelPalette(First,Second,Palette);
                var Error=0;
                var Bits=(ulong)(byte)First|(ulong)(byte)Second<<8;
                for(var Index=0;Index<16;Index++){
                    var Value=Texels[Index*4+Channel];
                    var Nearest=0;
                    var Distance=int.MaxValue;
                    // 両端が同じときは、8 段の読み方にならない。端の 2 つだけを使う。
                    for(var Entry=0;Entry<(First>Second?8:2);Entry++){
                        var Difference=(Value-Palette[Entry])*(Value-Palette[Entry]);
                        if(Difference<Distance){
                            Distance=Difference;
                            Nearest=Entry;
                        }
                    }
                    Error+=Distance;
                    Bits|=(ulong)(uint)Nearest<<16+Index*3;
                }
                if(Error<Best){
                    Best=Error;
                    Written=Bits;
                }
            }
        }
        BinaryPrimitives.WriteUInt64LittleEndian(Block,Written);
    }
    private static void Write(Span<byte>Block,ref int Position,int Value,int Count){
        for(var Bit=0;Bit<Count;Bit++,Position++){ Block[Position>>3]|=(byte)((Value>>Bit&1)<<(Position&7)); }
    }
    private static void EncodeBc7(ReadOnlySpan<byte>Texels,Span<byte>Block){
        var Mask=Vector4.One;
        var (Low,High)=Fit(Texels,Mask);
        var Opaque=true;
        for(var Index=0;Index<16;Index++){ Opaque&=Texels[Index*4+3]==255; }
        Span<float>Ratios=stackalloc float[16];
        for(var Index=0;Index<16;Index++){ Ratios[Index]=TextureBlocks.Bc7Weights[Index]/64f; }
        Span<byte>Palette=stackalloc byte[64];
        Span<byte>Indices=stackalloc byte[16];
        Span<byte>BestIndices=stackalloc byte[16];
        Span<int>BestEnds=stackalloc int[10];
        Span<int>Ends=stackalloc int[8];
        var Best=float.MaxValue;
        for(var Round=0;Round<=Refinements;Round++){
            var Previous=Best;
            // 両端はそれぞれ 7 ビットと共通の下 1 ビット。下 1 ビットの組を全部試す。
            for(var Pair=Opaque?3:0;Pair<4;Pair++){
                var P0=Pair&1;
                var P1=Pair>>1;
                for(var Channel=0;Channel<4;Channel++){
                    Ends[Channel]=Math.Clamp((int)MathF.Round((Low[Channel]-P0)/2),0,127)<<1|P0;
                    Ends[4+Channel]=Math.Clamp((int)MathF.Round((High[Channel]-P1)/2),0,127)<<1|P1;
                }
                for(var Entry=0;Entry<16;Entry++){
                    var Weight=TextureBlocks.Bc7Weights[Entry];
                    for(var Channel=0;Channel<4;Channel++){ Palette[Entry*4+Channel]=(byte)((64-Weight)*Ends[Channel]+Weight*Ends[4+Channel]+32>>6); }
                }
                var Error=Choose(Texels,Palette,Mask,Indices);
                if(Error<Best){
                    Best=Error;
                    Indices.CopyTo(BestIndices);
                    Ends.CopyTo(BestEnds);
                    BestEnds[8]=P0;
                    BestEnds[9]=P1;
                }
            }
            if(!(Best<Previous)||!Solve(Texels,BestIndices,Ratios,ref Low,ref High)){ break; }
        }
        // 1 点目の番号の一番上のビットは書かないので、0 になるように両端を入れ替える。
        if(BestIndices[0]>=8){
            for(var Channel=0;Channel<4;Channel++){ (BestEnds[Channel],BestEnds[4+Channel])=(BestEnds[4+Channel],BestEnds[Channel]); }
            (BestEnds[8],BestEnds[9])=(BestEnds[9],BestEnds[8]);
            for(var Index=0;Index<16;Index++){ BestIndices[Index]=(byte)(15-BestIndices[Index]); }
        }
        Block.Clear();
        var Position=0;
        Write(Block,ref Position,64,7);
        for(var Channel=0;Channel<4;Channel++){
            Write(Block,ref Position,BestEnds[Channel]>>1,7);
            Write(Block,ref Position,BestEnds[4+Channel]>>1,7);
        }
        Write(Block,ref Position,BestEnds[8],1);
        Write(Block,ref Position,BestEnds[9],1);
        for(var Index=0;Index<16;Index++){ Write(Block,ref Position,BestIndices[Index],Index==0?3:4); }
    }
    private static void EncodeAstc(ReadOnlySpan<byte>Texels,Span<byte>Block){
        var Alpha=false;
        for(var Index=0;Index<16;Index++){ Alpha|=Texels[Index*4+3]!=255; }
        var Mask=new Vector4(1,1,1,Alpha?1:0);
        var (Low,High)=Fit(Texels,Mask);
        var Weights=Alpha?TextureBlocks.AstcRgbaWeights:TextureBlocks.AstcRgbWeights;
        var Levels=Weights.Length;
        Span<float>Ratios=stackalloc float[8];
        for(var Index=0;Index<Levels;Index++){ Ratios[Index]=Weights[Index]/64f; }
        Span<byte>Palette=stackalloc byte[32];
        Span<byte>Indices=stackalloc byte[16];
        Span<byte>BestIndices=stackalloc byte[16];
        Span<int>Ends=stackalloc int[8];
        Span<int>BestEnds=stackalloc int[8];
        var Best=float.MaxValue;
        for(var Round=0;Round<=Refinements;Round++){
            for(var Channel=0;Channel<4;Channel++){
                Ends[Channel]=Channel==3&&!Alpha?255:(int)MathF.Round(Low[Channel]);
                Ends[4+Channel]=Channel==3&&!Alpha?255:(int)MathF.Round(High[Channel]);
            }
            for(var Entry=0;Entry<Levels;Entry++){
                for(var Channel=0;Channel<4;Channel++){ Palette[Entry*4+Channel]=TextureBlocks.AstcMix(Ends[Channel],Ends[4+Channel],Weights[Entry]); }
            }
            var Error=Choose(Texels,Palette[..(Levels*4)],Mask,Indices);
            if(!(Error<Best)){ break; }
            Best=Error;
            Indices.CopyTo(BestIndices);
            Ends.CopyTo(BestEnds);
            if(!Solve(Texels,BestIndices,Ratios,ref Low,ref High)){ break; }
        }
        // 2 つ目の色の合計が小さいと、別の読み方になる。両端と重みを入れ替える。
        if(BestEnds[4]+BestEnds[5]+BestEnds[6]<BestEnds[0]+BestEnds[1]+BestEnds[2]){
            for(var Channel=0;Channel<4;Channel++){ (BestEnds[Channel],BestEnds[4+Channel])=(BestEnds[4+Channel],BestEnds[Channel]); }
            for(var Index=0;Index<16;Index++){ BestIndices[Index]=(byte)(Levels-1-BestIndices[Index]); }
        }
        Block.Clear();
        var Position=0;
        Write(Block,ref Position,Alpha?TextureBlocks.AstcRgbaMode:TextureBlocks.AstcRgbMode,11);
        Write(Block,ref Position,0,2);
        Write(Block,ref Position,Alpha?TextureBlocks.AstcRgbaEndpoints:TextureBlocks.AstcRgbEndpoints,4);
        for(var Channel=0;Channel<(Alpha?4:3);Channel++){
            Write(Block,ref Position,BestEnds[Channel],8);
            Write(Block,ref Position,BestEnds[4+Channel],8);
        }
        var Bits=Alpha?2:3;
        for(var Index=0;Index<16;Index++){
            for(var Bit=0;Bit<Bits;Bit++){
                var At=127-(Index*Bits+Bit);
                Block[At>>3]|=(byte)((BestIndices[Index]>>Bit&1)<<(At&7));
            }
        }
    }
}
