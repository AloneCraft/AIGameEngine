using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
namespace CSharpGameEngine.Content.Models;
/// <summary>L6ランタイムペイロード。エンベロープは引き続きContentArtifactCodecが扱い、Cooking/Importアセンブリは参照しない。</summary>
public static class ModelArtifactCodec {
    private const uint Magic=0x4d454743;
    private const ushort Schema=1;
    private const int HeaderSize=12;
    public const int MaximumPayloadBytes=512*1024*1024;
    public static byte[]WriteMesh(ModelMeshData Value)=>Write(Value,ContentArtifactKind.Mesh,ModelArtifactJsonContext.Default.ModelMeshData);
    public static ModelMeshData ReadMesh(ReadOnlySpan<byte>Bytes)=>Read(Bytes,ContentArtifactKind.Mesh,static(ref ModelBinaryReader Reader)=>Reader.Mesh());
    public static byte[]WriteModel(ModelData Value)=>Write(Value,ContentArtifactKind.Model,ModelArtifactJsonContext.Default.ModelData);
    public static ModelData ReadModel(ReadOnlySpan<byte>Bytes)=>Read(Bytes,ContentArtifactKind.Model,static(ref ModelBinaryReader Reader)=>Reader.Model());
    public static byte[]WriteSkeleton(ModelSkeletonData Value)=>Write(Value,ContentArtifactKind.Skeleton,ModelArtifactJsonContext.Default.ModelSkeletonData);
    public static ModelSkeletonData ReadSkeleton(ReadOnlySpan<byte>Bytes)=>Read(Bytes,ContentArtifactKind.Skeleton,static(ref ModelBinaryReader Reader)=>Reader.Skeleton());
    public static byte[]WriteClip(ModelAnimationClipData Value)=>Write(Value,ContentArtifactKind.AnimationClip,ModelArtifactJsonContext.Default.ModelAnimationClipData);
    public static ModelAnimationClipData ReadClip(ReadOnlySpan<byte>Bytes)=>Read(Bytes,ContentArtifactKind.AnimationClip,static(ref ModelBinaryReader Reader)=>Reader.Clip());
    public static byte[]WriteLicense(ModelLicenseData Value)=>Write(Value,ContentArtifactKind.License,ModelArtifactJsonContext.Default.ModelLicenseData);
    public static ModelLicenseData ReadLicense(ReadOnlySpan<byte>Bytes)=>Read(Bytes,ContentArtifactKind.License,static(ref ModelBinaryReader Reader)=>Reader.License());
    private static byte[]Write<T>(T Value,ContentArtifactKind Kind,JsonTypeInfo<T>TypeInfo) where T:class{
        ArgumentNullException.ThrowIfNull(Value);
        ModelDataValidation.Validate(Value);
        var Element=JsonSerializer.SerializeToElement(Value,TypeInfo);
        using var Buffer=new MemoryStream();
        using(var Writer=new BinaryWriter(Buffer,System.Text.Encoding.UTF8,true)){ ModelBinaryPayload.Write(Writer,typeof(T),Element,MaximumPayloadBytes-HeaderSize); }
        if(Buffer.Length>MaximumPayloadBytes-HeaderSize){ throw new InvalidDataException("Model payload exceeds its bound."); }
        var Bytes=new byte[checked(HeaderSize+(int)Buffer.Length)];
        BinaryPrimitives.WriteUInt32LittleEndian(Bytes,Magic);
        BinaryPrimitives.WriteUInt16LittleEndian(Bytes.AsSpan(4),Schema);
        BinaryPrimitives.WriteUInt16LittleEndian(Bytes.AsSpan(6),(ushort)Kind);
        BinaryPrimitives.WriteInt32LittleEndian(Bytes.AsSpan(8),(int)Buffer.Length);
        Buffer.GetBuffer().AsSpan(0,(int)Buffer.Length).CopyTo(Bytes.AsSpan(HeaderSize));
        return Bytes;
    }
    private delegate T? PayloadReader<T>(ref ModelBinaryReader Reader) where T:class;
    private static T Read<T>(ReadOnlySpan<byte>Bytes,ContentArtifactKind Kind,PayloadReader<T>Decode) where T:class{
        if(Bytes.Length<HeaderSize||Bytes.Length>MaximumPayloadBytes||BinaryPrimitives.ReadUInt32LittleEndian(Bytes)!=Magic||BinaryPrimitives.ReadUInt16LittleEndian(Bytes[4..])!=Schema||BinaryPrimitives.ReadUInt16LittleEndian(Bytes[6..])!=(ushort)Kind||BinaryPrimitives.ReadInt32LittleEndian(Bytes[8..])!=Bytes.Length-HeaderSize){ throw new InvalidDataException("Invalid model payload header, kind or length."); }
        try {
            var Reader=new ModelBinaryReader(Bytes[HeaderSize..]);
            var Value=Decode(ref Reader);
            if(!Reader.AtEnd){ throw new InvalidDataException("Trailing model payload data."); }
            if(Value is null){ throw new InvalidDataException("Missing model payload."); }
            ModelDataValidation.Validate(Value);
            // 項目順はスキーマで固定し、各スカラー・長さ・UTF-8 の正規形式は読み取り時に検査する。
            return Value;
        } catch(Exception Error) when(Error is ArgumentException or OverflowException or NullReferenceException or InvalidOperationException or IndexOutOfRangeException){ throw new InvalidDataException("Invalid model payload.",Error); }
    }
}
[JsonSourceGenerationOptions(IncludeFields=true,IgnoreReadOnlyProperties=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,MaxDepth=64)]
[JsonSerializable(typeof(ModelMeshData))]
[JsonSerializable(typeof(ModelData))]
[JsonSerializable(typeof(ModelSkeletonData))]
[JsonSerializable(typeof(ModelAnimationClipData))]
[JsonSerializable(typeof(ModelLicenseData))]
internal partial class ModelArtifactJsonContext:JsonSerializerContext {
}
