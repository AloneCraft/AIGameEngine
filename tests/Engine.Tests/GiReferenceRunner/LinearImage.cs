using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using AIGameEngine.EngineProbe;

namespace AIGameEngine.GiReference;

/// <summary>線形の光の値の絵。左上から右へ、上から下へ並ぶ。</summary>
internal sealed class LinearImage(int Width,int Height){
    private readonly float[] Values=new float[Width*Height*3];
    internal int Width{get;}=Width;
    internal int Height{get;}=Height;
    internal int Count=>this.Width*this.Height;

    internal Vector this[int Pixel]{
        get=>new(this.Values[Pixel*3],this.Values[Pixel*3+1],this.Values[Pixel*3+2]);
        set{
            this.Values[Pixel*3]=(float)value.X;
            this.Values[Pixel*3+1]=(float)value.Y;
            this.Values[Pixel*3+2]=(float)value.Z;
        }
    }

    internal LinearImage Map(Func<Vector,Vector> Change){
        var Result=new LinearImage(this.Width,this.Height);
        for(var I=0;I<this.Count;I++){Result[I]=Change(this[I]);}
        return Result;
    }

    internal bool SameSize(LinearImage Other)=>this.Width==Other.Width&&this.Height==Other.Height;

    /// <summary>1 ビットの違いも見つけるための指紋。</summary>
    internal string Hash(){
        var Bytes=new byte[this.Values.Length*4];
        for(var I=0;I<this.Values.Length;I++){BinaryPrimitives.WriteSingleLittleEndian(Bytes.AsSpan(I*4),this.Values[I]);}
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Bytes));
    }

    /// <summary>PFM（32 ビットの線形の値。下の行から並ぶ）で保存する。</summary>
    internal void WritePfm(string FullPath){
        using var File=System.IO.File.Create(FullPath);
        File.Write(Encoding.ASCII.GetBytes($"PF\n{this.Width} {this.Height}\n-1.0\n"));
        var Row=new byte[this.Width*12];
        for(var Y=this.Height-1;Y>=0;Y--){
            for(var I=0;I<this.Width*3;I++){BinaryPrimitives.WriteSingleLittleEndian(Row.AsSpan(I*4),this.Values[Y*this.Width*3+I]);}
            File.Write(Row);
        }
    }

    internal static LinearImage ReadPfm(string FullPath){
        var Data=System.IO.File.ReadAllBytes(FullPath);
        var At=0;
        string Word(){
            var Start=At;
            while(At<Data.Length&&Data[At]>' '){At++;}
            return Encoding.ASCII.GetString(Data,Start,At++-Start);
        }
        if(Word()!="PF"){throw new InvalidDataException(FullPath+" は 3 色の PFM ではありません。");}
        var Culture=System.Globalization.CultureInfo.InvariantCulture;
        var (Width,Height)=(int.Parse(Word(),Culture),int.Parse(Word(),Culture));
        if(double.Parse(Word(),Culture)>=0){throw new InvalidDataException(FullPath+" のバイトの並びには対応していません。");}
        if(Data.Length-At!=(long)Width*Height*12){throw new InvalidDataException(FullPath+" の大きさが合いません。");}
        var Result=new LinearImage(Width,Height);
        for(var Y=Height-1;Y>=0;Y--){
            for(var I=0;I<Width*3;I++,At+=4){Result.Values[Y*Width*3+I]=BinaryPrimitives.ReadSingleLittleEndian(Data.AsSpan(At));}
        }
        return Result;
    }

    /// <summary>0～1 の値を、そのまま 8 ビットの PNG の値として読む。</summary>
    internal static LinearImage ReadPng(string FullPath){
        var Source=PngImage.Read(System.IO.File.ReadAllBytes(FullPath));
        var Result=new LinearImage(Source.Width,Source.Height);
        for(var I=0;I<Result.Count;I++){
            var (R,G,B)=Source.At(I%Source.Width,I/Source.Width);
            Result[I]=new Vector(R,G,B)/255;
        }
        return Result;
    }

    /// <summary>0～1 の値を、8 ビットの PNG で保存する。</summary>
    internal void WritePng(string FullPath){
        using var Packed=new MemoryStream();
        using(var Zip=new ZLibStream(Packed,CompressionLevel.SmallestSize,true)){
            var Row=new byte[this.Width*3+1];
            var Before=new byte[this.Width*3+1];
            for(var Y=0;Y<this.Height;Y++){
                var Now=new byte[this.Width*3+1];
                for(var I=0;I<this.Width*3;I++){Now[I+1]=(byte)DisplayCurve.Level(this.Values[Y*this.Width*3+I]);}
                // 上の行との差で書くと、なめらかな絵が小さくなる。
                Row[0]=2;
                for(var I=1;I<Row.Length;I++){Row[I]=(byte)(Now[I]-Before[I]);}
                Zip.Write(Row);
                Before=Now;
            }
        }
        using var File=System.IO.File.Create(FullPath);
        File.Write([0x89,0x50,0x4e,0x47,0x0d,0x0a,0x1a,0x0a]);
        var Header=new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(Header,this.Width);
        BinaryPrimitives.WriteInt32BigEndian(Header.AsSpan(4),this.Height);
        Header[8]=8;
        Header[9]=2;
        Chunk(File,"IHDR",Header);
        Chunk(File,"IDAT",Packed.ToArray());
        Chunk(File,"IEND",[]);
    }

    private static void Chunk(Stream File,string Kind,byte[] Body){
        byte[] Data=[..Encoding.ASCII.GetBytes(Kind),..Body];
        var Number=new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(Number,Body.Length);
        File.Write(Number);
        File.Write(Data);
        var Check=uint.MaxValue;
        foreach(var Value in Data){
            Check^=Value;
            for(var Bit=0;Bit<8;Bit++){
                var Low=Check&1;
                Check>>=1;
                if(Low!=0){Check^=0xedb88320u;}
            }
        }
        BinaryPrimitives.WriteUInt32BigEndian(Number,~Check);
        File.Write(Number);
    }
}

/// <summary>
/// エンジンの露出と、表示用の変換（<c>ToneMapper</c> が <c>Legacy</c> の場面）。検査の場面は、この 2 つを固定している。
/// </summary>
internal static class DisplayCurve{
    /// <summary>これより明るい表示の値は、元の明るさへ正しく戻せない。</summary>
    internal const double Brightest=0.985;

    /// <summary>物理カメラの露出。nit に掛けると、表示用の変換へ渡す値になる。</summary>
    internal static double Exposure(double Ev100,double Compensation)=>Math.Pow(2,Compensation)/(1.2*Math.Pow(2,Ev100));

    internal static double Apply(double X)=>Math.Clamp(X*(2.51*X+0.03)/(X*(2.43*X+0.59)+0.14),0,1);
    internal static Vector Apply(Vector Color)=>new(Apply(Color.X),Apply(Color.Y),Apply(Color.Z));

    /// <summary><see cref="Apply(double)"/> を X について解く。</summary>
    internal static double Undo(double Y){
        Y=Math.Clamp(Y,0,Brightest);
        var A=2.51-2.43*Y;
        var B=0.03-0.59*Y;
        return (-B+Math.Sqrt(B*B+4*A*0.14*Y))/(2*A);
    }
    internal static Vector Undo(Vector Color)=>new(Undo(Color.X),Undo(Color.Y),Undo(Color.Z));

    internal static int Level(double Value)=>(int)Math.Floor(Math.Clamp(Value,0,1)*255+0.5);
    internal static Vector Quantize(Vector Color)=>new Vector(Level(Color.X),Level(Color.Y),Level(Color.Z))/255;
}
