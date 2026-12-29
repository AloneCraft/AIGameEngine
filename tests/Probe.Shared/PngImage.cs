using System.Buffers.Binary;
using System.IO.Compression;

namespace AIGameEngine.EngineProbe;

/// <summary>1 色 8 ビットの PNG を読んだ、赤緑青の点の並び。</summary>
internal sealed class PngImage{
    private readonly byte[] Pixels;
    internal int Width{get;}
    internal int Height{get;}

    private PngImage(int Width,int Height,byte[] Pixels){
        this.Width=Width;
        this.Height=Height;
        this.Pixels=Pixels;
    }

    internal (int R,int G,int B) At(int X,int Y){
        var I=(Y*this.Width+X)*3;
        return (this.Pixels[I],this.Pixels[I+1],this.Pixels[I+2]);
    }

    internal static PngImage Read(byte[] Data){
        int Width=0,Height=0,Channels=0;
        using var Packed=new MemoryStream();
        for(var At=8;At<Data.Length;){
            var Size=BinaryPrimitives.ReadInt32BigEndian(Data.AsSpan(At));
            var Body=Data.AsSpan(At+8,Size);
            if(Data.AsSpan(At+4,4).SequenceEqual("IHDR"u8)){
                Width=BinaryPrimitives.ReadInt32BigEndian(Body);
                Height=BinaryPrimitives.ReadInt32BigEndian(Body[4..]);
                Channels=Body[9]==6?4:3;
                if(Body[8]!=8||Body[9] is not (2 or 6)||Body[12]!=0){throw new InvalidDataException("読めない種類の PNG です。");}
            }else if(Data.AsSpan(At+4,4).SequenceEqual("IDAT"u8)){
                Packed.Write(Body);
            }
            At+=Size+12;
        }
        Packed.Position=0;
        using var Unpacked=new ZLibStream(Packed,CompressionMode.Decompress);
        var Result=new byte[Width*Height*3];
        var Before=new byte[Width*Channels];
        var Row=new byte[Width*Channels];
        for(var Y=0;Y<Height;Y++){
            var Filter=Unpacked.ReadByte();
            Unpacked.ReadExactly(Row);
            for(var X=0;X<Row.Length;X++){
                int Left=0,Corner=0;
                if(X>=Channels){
                    Left=Row[X-Channels];
                    Corner=Before[X-Channels];
                }
                Row[X]+=(byte)Predict(Filter,Left,Before[X],Corner);
            }
            for(var X=0;X<Width;X++){
                Row.AsSpan(X*Channels,3).CopyTo(Result.AsSpan((Y*Width+X)*3));
            }
            (Before,Row)=(Row,Before);
        }
        return new(Width,Height,Result);
    }

    private static int Predict(int Filter,int Left,int Up,int Corner){
        switch(Filter){
            case 0:return 0;
            case 1:return Left;
            case 2:return Up;
            case 3:return (Left+Up)/2;
        }
        var ToLeft=Math.Abs(Up-Corner);
        var ToUp=Math.Abs(Left-Corner);
        var ToCorner=Math.Abs(Left+Up-2*Corner);
        if(ToLeft<=ToUp&&ToLeft<=ToCorner){return Left;}
        if(ToUp<=ToCorner){return Up;}
        return Corner;
    }
}
