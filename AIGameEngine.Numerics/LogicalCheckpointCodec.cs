using System.Security.Cryptography;
using System.Text;
using AIGameEngine.Contracts;
namespace AIGameEngine.Numerics;
public enum LogicalCheckpointStatus:byte{Success,InvalidData,NumericProfileMismatch}
/// <summary>論理座標を正確に再開するチェックポイントの共通ヘッダーと整合性検査。</summary>
public static class LogicalCheckpointCodec{
    private static readonly byte[]Profile=Encoding.ASCII.GetBytes(LogicalNumeric.ProfileId);
    public const int IdSize=16;
    public static byte[]Allocate(ReadOnlySpan<byte>Magic,int PayloadSize,out Span<byte>Payload){
        int Offset=checked(Magic.Length+1+Profile.Length);
        byte[]Artifact=new byte[checked(Offset+PayloadSize+SHA256.HashSizeInBytes)];
        Magic.CopyTo(Artifact);
        Artifact[Magic.Length]=(byte)Profile.Length;
        Profile.CopyTo(Artifact.AsSpan(Magic.Length+1));
        Payload=Artifact.AsSpan(Offset,PayloadSize);
        return Artifact;
    }
    public static void Seal(Span<byte>Artifact)=>SHA256.HashData(
        Artifact[..^SHA256.HashSizeInBytes],Artifact[^SHA256.HashSizeInBytes..]);
    public static LogicalCheckpointStatus Open(ReadOnlySpan<byte>Artifact,ReadOnlySpan<byte>Magic,out ReadOnlySpan<byte>Payload){
        Payload=default;
        int Prefix=Magic.Length+1;
        if(Artifact.Length<Prefix+SHA256.HashSizeInBytes||!Artifact.StartsWith(Magic)){return LogicalCheckpointStatus.InvalidData;}
        var Data=Artifact[..^SHA256.HashSizeInBytes];
        int Size=Data[Magic.Length];
        if(Size==0||Data.Length-Prefix<Size){return LogicalCheckpointStatus.InvalidData;}
        Span<byte>Digest=stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Data,Digest);
        if(!Digest.SequenceEqual(Artifact[^SHA256.HashSizeInBytes..])){return LogicalCheckpointStatus.InvalidData;}
        if(!Data.Slice(Prefix,Size).SequenceEqual(Profile)){return LogicalCheckpointStatus.NumericProfileMismatch;}
        Payload=Data[(Prefix+Size)..];
        return LogicalCheckpointStatus.Success;
    }
    public static void WriteScalar(ref Span<byte>Data,LogicalScalar Value){
        Value.WriteLittleEndian(Data[..LogicalScalar.SerializedSize]);
        Data=Data[LogicalScalar.SerializedSize..];
    }
    public static LogicalScalar ReadScalar(ref ReadOnlySpan<byte>Data){
        if(!LogicalScalar.TryReadLittleEndian(Data[..LogicalScalar.SerializedSize],out var Value)){throw new InvalidDataException();}
        Data=Data[LogicalScalar.SerializedSize..];
        return Value;
    }
    public static void WriteVector(ref Span<byte>Data,LogicalScalar R,LogicalScalar U,LogicalScalar F){
        WriteScalar(ref Data,R);
        WriteScalar(ref Data,U);
        WriteScalar(ref Data,F);
    }
    public static Logical.Vector3 ReadVector(ref ReadOnlySpan<byte>Data)=>
        new(ReadScalar(ref Data),ReadScalar(ref Data),ReadScalar(ref Data));
    public static void WriteId(ref Span<byte>Data,StableId Id){
        Guid.ParseExact(Id.ToString(),"D").TryWriteBytes(Data[..IdSize],bigEndian:true,out _);
        Data=Data[IdSize..];
    }
    public static StableId ReadId(ref ReadOnlySpan<byte>Data){
        var Value=new Guid(Data[..IdSize],bigEndian:true);
        Data=Data[IdSize..];
        if(Value==Guid.Empty){
            return default;
        }else{
            return StableId.Parse(Value.ToString("D"));
        }
    }
}
