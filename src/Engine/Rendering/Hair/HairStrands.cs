using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
namespace CSharpGameEngine.Rendering;
/// <summary>
/// 素材として用意した毛筋。どの毛も同じ数の点を持ち、根元から先へ並ぶ。座標は、毛を置く Entity から見た m。
/// 並びの始めの何本を取っても全体にむらなく散るように並べておくと、本数を減らしても形が崩れない。
/// </summary>
public sealed class HairStrands {
    public const int MaximumStrands=20000;
    public const int MaximumPoints=33;
    private const int HeaderBytes=16;
    private const int Version=1;
    private static ReadOnlySpan<byte>Magic=>"CGEH"u8;
    private readonly Vector3[]Positions;
    public HairStrands(int Points,Vector3[]Positions){
        ArgumentNullException.ThrowIfNull(Positions);
        ArgumentOutOfRangeException.ThrowIfLessThan(Points,2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Points,MaximumPoints);
        if(Positions.Length==0||Positions.Length%Points!=0||Positions.Length/Points>MaximumStrands){ throw new ArgumentException($"The hair needs 1 to {MaximumStrands} strands of {Points} points.",nameof(Positions)); }
        if(Array.Exists(Positions,static Position=>!float.IsFinite(Position.LengthSquared()))){ throw new ArgumentException("The hair has a point that is not finite.",nameof(Positions)); }
        this.Points=Points;
        this.Positions=Positions;
    }
    /// <summary>毛 1 本の点の数。</summary>
    public int Points { get; }
    public int Count=>this.Positions.Length/this.Points;
    /// <summary>毛 1 本の点を、根元から先へ。</summary>
    public ReadOnlySpan<Vector3>this[int Strand]=>this.Positions.AsSpan(Strand*this.Points,this.Points);
    public byte[]ToBytes(){
        var Result=new byte[HeaderBytes+this.Positions.Length*12];
        Magic.CopyTo(Result);
        BinaryPrimitives.WriteInt32LittleEndian(Result.AsSpan(4),Version);
        BinaryPrimitives.WriteInt32LittleEndian(Result.AsSpan(8),this.Count);
        BinaryPrimitives.WriteInt32LittleEndian(Result.AsSpan(12),this.Points);
        MemoryMarshal.AsBytes<Vector3>(this.Positions).CopyTo(Result.AsSpan(HeaderBytes));
        return Result;
    }
    /// <exception cref="FormatException">この形ではない、または途中で切れている。</exception>
    public static HairStrands Parse(ReadOnlySpan<byte>Bytes){
        if(Bytes.Length<HeaderBytes||!Bytes[..4].SequenceEqual(Magic)||BinaryPrimitives.ReadInt32LittleEndian(Bytes[4..])!=Version){ throw new FormatException("The file is not a hair asset of a known version."); }
        var Count=BinaryPrimitives.ReadInt32LittleEndian(Bytes[8..]);
        var Points=BinaryPrimitives.ReadInt32LittleEndian(Bytes[12..]);
        if(Count is <1 or >MaximumStrands||Points is <2 or >MaximumPoints||Bytes.Length!=HeaderBytes+Count*Points*12){ throw new FormatException("The hair asset has a wrong size."); }
        var Positions=MemoryMarshal.Cast<byte,Vector3>(Bytes[HeaderBytes..]).ToArray();
        try{ return new(Points,Positions); }catch(ArgumentException Error){ throw new FormatException(Error.Message,Error); }
    }
}
