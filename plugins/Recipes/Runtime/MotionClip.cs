using System.IO.Compression;
using System.Numerics;

namespace CSharpGameEngine.Recipes;

/// <summary>
/// 計算済みの、点の動き（<c>.cgemotion</c>）。形の三角形は変わらず、点だけが動く。
/// 保存するのは、間をまっすぐ補っても決めた幅に収まるように選んだコマだけで、場所は整数の目に丸めてある。
/// </summary>
public sealed class MotionClip {
    /// <summary>ファイルの始めの印。形式を変えたら、最後の数字を増やす。</summary>
    private static ReadOnlySpan<byte>Magic=>"CGEMOTN1"u8;
    private const int MostPoints=1<<22;
    private const int MostFrames=1<<20;
    /// <summary>丸めた場所の合計の上限。壊れたファイルで、大きなメモリーを取らないためにも使う。</summary>
    internal const long MostValues=1L<<28;

    /// <summary>元の動きの、1 秒のコマ数。</summary>
    public float FramesPerSecond { get; }
    public int FrameCount { get; }
    public Vector2[]Uvs { get; }
    public uint[]Indices { get; }
    /// <summary>残したコマの番号。小さい順で、最初と最後のコマを必ず含む。</summary>
    internal int[]Keys { get; }
    private readonly Vector3 Low;
    /// <summary>目の大きさ（m）。</summary>
    private readonly float Grid;
    /// <summary>残したコマの、丸めた場所。コマ、点、軸の順。</summary>
    private readonly ushort[]Places;
    public int PointCount=>this.Uvs.Length;
    /// <summary>最後のコマまでの秒。</summary>
    public float Length=>(this.FrameCount-1)/this.FramesPerSecond;

    internal MotionClip(float FramesPerSecond,int FrameCount,Vector2[]Uvs,uint[]Indices,int[]Keys,Vector3 Low,float Grid,ushort[]Places){
        this.FramesPerSecond=FramesPerSecond;
        this.FrameCount=FrameCount;
        this.Uvs=Uvs;
        this.Indices=Indices;
        this.Keys=Keys;
        this.Low=Low;
        this.Grid=Grid;
        this.Places=Places;
    }
    /// <summary>決めた時刻の、点の場所。範囲の外の時刻では、端のコマになる。</summary>
    public void Sample(float Seconds,Span<Vector3>Points){
        if(Points.Length!=this.PointCount){ throw new ArgumentException("The number of points differs.",nameof(Points)); }
        var Frame=0f;
        if(float.IsFinite(Seconds)){ Frame=Math.Clamp(Seconds*this.FramesPerSecond,0f,this.FrameCount-1); }
        var After=Array.BinarySearch(this.Keys,(int)MathF.Ceiling(Frame));
        if(After<0){ After=~After; }
        var Before=Math.Max(After-1,0);
        var Part=0f;
        if(After>Before){ Part=(Frame-this.Keys[Before])/(this.Keys[After]-this.Keys[Before]); }
        for(var Point=0;Point<Points.Length;Point++){ Points[Point]=Vector3.Lerp(this.Place(Before,Point),this.Place(After,Point),Part); }
    }
    private Vector3 Place(int Key,int Point){
        var At=(Key*this.PointCount+Point)*3;
        return this.Low+new Vector3(this.Places[At],this.Places[At+1],this.Places[At+2])*this.Grid;
    }

    public void Write(Stream Output){
        Output.Write(Magic);
        using var Packed=new DeflateStream(Output,CompressionLevel.Optimal,leaveOpen:true);
        using var Writer=new BinaryWriter(Packed);
        Writer.Write(this.FramesPerSecond);
        Writer.Write(this.FrameCount);
        Writer.Write(this.PointCount);
        Writer.Write(this.Indices.Length);
        Writer.Write(this.Keys.Length);
        Writer.Write(this.Low.X);
        Writer.Write(this.Low.Y);
        Writer.Write(this.Low.Z);
        Writer.Write(this.Grid);
        foreach(var Key in this.Keys){ Writer.Write(Key); }
        foreach(var Uv in this.Uvs){
            Writer.Write(Uv.X);
            Writer.Write(Uv.Y);
        }
        foreach(var Index in this.Indices){ Writer.Write(Index); }
        // 前のコマからの差は小さいので、よく縮む。上の桁と下の桁を別に並べると、さらに縮む。
        var Row=this.PointCount*3;
        var Bytes=new byte[Row*2];
        for(var Key=0;Key<this.Keys.Length;Key++){
            for(var Value=0;Value<Row;Value++){
                var Now=this.Places[Key*Row+Value];
                var Last=0;
                if(Key>0){ Last=this.Places[(Key-1)*Row+Value]; }
                var Change=unchecked((short)(Now-Last));
                var Folded=unchecked((ushort)(Change<<1^Change>>15));
                Bytes[Value]=(byte)Folded;
                Bytes[Row+Value]=(byte)(Folded>>8);
            }
            Writer.Write(Bytes);
        }
    }
    /// <exception cref="InvalidDataException">読めないファイル。</exception>
    public static MotionClip Read(Stream Input){
        Span<byte>Mark=stackalloc byte[Magic.Length];
        if(Input.ReadAtLeast(Mark,Mark.Length,throwOnEndOfStream:false)!=Mark.Length||!Mark.SequenceEqual(Magic)){ throw new InvalidDataException("The file is not a baked motion of this version."); }
        try{
            using var Packed=new DeflateStream(Input,CompressionMode.Decompress,leaveOpen:true);
            using var Reader=new BinaryReader(Packed);
            var Rate=Reader.ReadSingle();
            var Frames=Reader.ReadInt32();
            var Points=Reader.ReadInt32();
            var Corners=Reader.ReadInt32();
            var Count=Reader.ReadInt32();
            var Low=new Vector3(Reader.ReadSingle(),Reader.ReadSingle(),Reader.ReadSingle());
            var Grid=Reader.ReadSingle();
            if(!(Rate>0f)||!float.IsFinite(Rate+Low.X+Low.Y+Low.Z+Grid)||!(Grid>0f)||Frames is <1 or >MostFrames||Points is <1 or >MostPoints
                ||Corners is <0 or >MostPoints*6||Corners%3!=0||Count<1||Count>Frames||(long)Count*Points*3>MostValues){ throw new InvalidDataException("The motion has impossible sizes."); }
            var Keys=new int[Count];
            for(var Key=0;Key<Count;Key++){
                Keys[Key]=Reader.ReadInt32();
                if(Key>0&&Keys[Key]<=Keys[Key-1]){ throw new InvalidDataException("The frames of the motion are out of order."); }
            }
            if(Keys[0]!=0||Keys[^1]!=Frames-1){ throw new InvalidDataException("The motion misses its first or last frame."); }
            var Uvs=new Vector2[Points];
            foreach(ref var Uv in Uvs.AsSpan()){ Uv=new(Reader.ReadSingle(),Reader.ReadSingle()); }
            var Indices=new uint[Corners];
            foreach(ref var Index in Indices.AsSpan()){
                Index=Reader.ReadUInt32();
                if(Index>=Points){ throw new InvalidDataException("A triangle of the motion names a point that does not exist."); }
            }
            var Row=Points*3;
            var Places=new ushort[Count*Row];
            var Bytes=new byte[Row*2];
            for(var Key=0;Key<Count;Key++){
                Reader.BaseStream.ReadExactly(Bytes);
                for(var Value=0;Value<Row;Value++){
                    var Folded=Bytes[Value]|Bytes[Row+Value]<<8;
                    var Last=0;
                    if(Key>0){ Last=Places[(Key-1)*Row+Value]; }
                    Places[Key*Row+Value]=unchecked((ushort)(Last+(Folded>>1^-(Folded&1))));
                }
            }
            return new(Rate,Frames,Uvs,Indices,Keys,Low,Grid,Places);
        }catch(EndOfStreamException Error){
            throw new InvalidDataException("The motion is cut off.",Error);
        }
    }
}
