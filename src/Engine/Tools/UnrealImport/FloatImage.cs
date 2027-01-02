using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.UnrealImport;
/// <summary>UE が DDS で書き出した小数の画像。0〜1 に収まる絵は PNG に、それ以外（位置などの値）は小数のまま、エンジンが読める素材に直す。</summary>
internal static class FloatImage{
    private const int Header=148;
    /// <summary>奥行きのある画像は、断面を縦横に並べた 1 枚にする。横に並べる数。</summary>
    internal static int Columns(int Depth)=>(int)Math.Ceiling(Math.Sqrt(Depth));
    internal static (int Width,int Height,int Depth) Size(string Path){
        using var File_=File.OpenRead(Path);
        Span<byte> Head=stackalloc byte[Header];
        File_.ReadExactly(Head);
        return Size(Head);
    }
    private static (int Width,int Height,int Depth) Size(ReadOnlySpan<byte> Head){
        var Depth=1;
        // resourceDimension が 4 なら、奥行きのある画像。
        if(BinaryPrimitives.ReadInt32LittleEndian(Head[132..])==4){Depth=BinaryPrimitives.ReadInt32LittleEndian(Head[24..]);}
        return (BinaryPrimitives.ReadInt32LittleEndian(Head[16..]),BinaryPrimitives.ReadInt32LittleEndian(Head[12..]),Depth);
    }
    /// <param name="To">拡張子を除いた書き先。</param>
    /// <returns>書いた物の拡張子。</returns>
    internal static string Import(string From,string To,bool Srgb){
        var Kind=Srgb?".色":".値";
        var Time=File.GetLastWriteTimeUtc(From);
        foreach(var Ready in (string[])[".png",".dds"]){
            if(File.Exists(To+Kind+Ready)&&File.GetLastWriteTimeUtc(To+Kind+Ready)==Time){return Kind+Ready;}
        }
        var Bytes=File.ReadAllBytes(From);
        var (Width,Height,Depth)=Size(Bytes);
        var Format=BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(128));
        var (Channels,Size_)=Format switch{2=>(4,4),10=>(4,2),41=>(1,4),54=>(1,2),16=>(2,4),34=>(2,2),_=>throw new InvalidDataException(T($"{From}：DDS の形式 {Format} は読めない",$"{From}: cannot read DDS format {Format}",$"{From}: no se puede leer el formato DDS {Format}",$"{From}：无法读取 DDS 格式 {Format}",$"{From}: DDS 형식 {Format}은(는) 읽을 수 없습니다"))};
        var Across=Columns(Depth);
        var (FullWidth,FullHeight)=(Width*Across,Height*((Depth+Across-1)/Across));
        var Values=new float[FullWidth*FullHeight*4];
        var Fits=true;
        for(var Index=0;Index<Width*Height*Depth;Index++){
            var Slice=Index/(Width*Height);
            var (X,Y)=(Slice%Across*Width+Index%Width,Slice/Across*Height+Index/Width%Height);
            for(var Channel=0;Channel<4;Channel++){
                var Value=1f;
                if(Channel<Channels||Channels==1&&Channel<3){
                    var At=Bytes.AsSpan(Header+(Index*Channels+Math.Min(Channel,Channels-1))*Size_);
                    Value=Size_==2?(float)BinaryPrimitives.ReadHalfLittleEndian(At):BinaryPrimitives.ReadSingleLittleEndian(At);
                }else if(Channel<3){
                    Value=0;
                }
                if(Value is not(>=-0.001f and <=1.001f)){Fits=false;}
                Values[(Y*FullWidth+X)*4+Channel]=Value;
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(To)!);
        var Extension=Fits?".png":".dds";
        using(var Output=File.Create(To+Kind+Extension)){
            if(Fits){WritePng(Output,FullWidth,FullHeight,Values,Srgb);}else{WriteDds(Output,FullWidth,FullHeight,Values);}
        }
        File.SetLastWriteTimeUtc(To+Kind+Extension,Time);
        return Kind+Extension;
    }
    private static void WriteDds(Stream Output,int Width,int Height,float[] Values){
        var Head=new byte[Header];
        "DDS "u8.CopyTo(Head);
        void Put(int At,int Value)=>BinaryPrimitives.WriteInt32LittleEndian(Head.AsSpan(At),Value);
        Put(4,124);Put(8,0x100F);Put(12,Height);Put(16,Width);Put(20,Width*8);Put(24,1);Put(28,1);Put(76,32);Put(80,4);
        "DX10"u8.CopyTo(Head.AsSpan(84));
        Put(108,0x1000);Put(128,10);Put(132,3);Put(140,1);
        Output.Write(Head);
        var Body=new byte[Values.Length*2];
        for(var Index=0;Index<Values.Length;Index++){BinaryPrimitives.WriteHalfLittleEndian(Body.AsSpan(Index*2),(Half)Values[Index]);}
        Output.Write(Body);
    }
    private static void WritePng(Stream Output,int Width,int Height,float[] Values,bool Srgb){
        static float Encode(float Value){
            if(Value<=0.0031308f){return Value*12.92f;}
            return 1.055f*MathF.Pow(Value,1/2.4f)-0.055f;
        }
        var Pixels=new byte[Width*Height*4];
        for(var Index=0;Index<Pixels.Length;Index++){
            var Value=Math.Clamp(Values[Index],0f,1f);
            if(Srgb&&Index%4<3){Value=Encode(Value);}
            Pixels[Index]=(byte)(Value*255f+0.5f);
        }
        WritePng(Output,Width,Height,Pixels);
    }
    /// <summary>8 ビットの RGBA の画素を書く。</summary>
    internal static void WritePng(Stream Output,int Width,int Height,byte[] Pixels){
        void Chunk(ReadOnlySpan<byte> Name,ReadOnlySpan<byte> Body){
            Span<byte> Number=stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(Number,Body.Length);
            Output.Write(Number);
            Output.Write(Name);
            Output.Write(Body);
            var Check=new Crc32();
            Check.Append(Name);
            Check.Append(Body);
            BinaryPrimitives.WriteUInt32BigEndian(Number,Check.GetCurrentHashAsUInt32());
            Output.Write(Number);
        }
        Output.Write([0x89,0x50,0x4E,0x47,0x0D,0x0A,0x1A,0x0A]);
        var Head=new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(Head,Width);
        BinaryPrimitives.WriteInt32BigEndian(Head.AsSpan(4),Height);
        (Head[8],Head[9])=(8,6);
        Chunk("IHDR"u8,Head);
        using var Packed=new MemoryStream();
        using(var Zip=new ZLibStream(Packed,CompressionLevel.Fastest,leaveOpen:true)){
            var Row=new byte[Width*4+1];
            for(var Y=0;Y<Height;Y++){
                Pixels.AsSpan(Y*Width*4,Width*4).CopyTo(Row.AsSpan(1));
                Zip.Write(Row);
            }
        }
        Chunk("IDAT"u8,Packed.GetBuffer().AsSpan(0,(int)Packed.Length));
        Chunk("IEND"u8,[]);
    }
}
