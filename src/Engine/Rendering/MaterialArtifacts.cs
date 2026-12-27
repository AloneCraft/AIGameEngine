using System.Buffers.Binary;
using System.Numerics;
using CSharpGameEngine.Content;
using CSharpGameEngine.Contracts;

namespace CSharpGameEngine.Rendering;

public readonly record struct RenderMaterialArtifactDefinition(
    Vector4 BaseColorFactor,float RoughnessFactor,float MetallicFactor,
    Vector3 EmissiveNits,float EmissiveTextureLuminanceScale,
    AssetArtifactReference BaseColorTexture,
    AssetArtifactReference NormalTexture,
    AssetArtifactReference MetallicRoughnessTexture,
    AssetArtifactReference EmissiveTexture,StageWorldGrid?WorldGrid=null,StageImportedLook?Look=null);
/// <summary>取り込んだ材質の、普通の不透明な面との違い。</summary>
/// <param name="Blend">透明の扱い。</param>
/// <param name="MaskThreshold">抜くかどうかを決める透明度のしきい値。</param>
/// <param name="TwoSided">裏からも見えるか。</param>
public sealed record StageImportedLook(StageSurfaceBlend Blend,float MaskThreshold,bool TwoSided,StageImportedToon?Toon);
/// <summary>取り込んだトゥーンの陰影と輪郭線。値の意味は <see cref="StageToon"/> と <see cref="StageOutline"/> と同じ。</summary>
public sealed record StageImportedToon(float ShadowEdge,float Blur,Vector3 ShadowColor,float OutlineWidthMeters,Vector3 OutlineColor);

public sealed class RenderTextureResource {
    private readonly byte[]PixelsStorage;

    internal RenderTextureResource(Hash256 ContentHash,int Width,int Height,byte[]Pixels,TextureOutputData?Prepared=null){
        this.ImportedMipChain=Prepared is null?null:RenderTextureMipChain.FromImported(Prepared);
        this.PreparedColorSpace=Prepared is null?null:Prepared.Srgb?RenderTextureColorSpace.Srgb:RenderTextureColorSpace.Linear;
        this.ContentHash=ContentHash;
        this.Width=Width;
        this.Height=Height;
        this.PixelsStorage=Pixels;
    }
    private RenderTextureResource(int Width,int Height,RenderTextureColorSpace ColorSpace,bool IsHalf=false){
        this.ContentHash=Hash256.Compute(Guid.NewGuid().ToByteArray());
        this.Width=Width;
        this.Height=Height;
        this.PixelsStorage=new byte[checked(Width*Height*(IsHalf?8:4))];
        this.PreparedColorSpace=ColorSpace;
        this.IsHalf=IsHalf;
        this.IsDynamic=true;
    }
    /// <summary>
    /// 中身を後から書き換えられる画像（M0135、仮想テクスチャの置き場）。ほかの画像と共有しないよう、作るたびに別のキーを持つ。ミップは段 0 だけ。
    /// 書き換えは <c>RenderServer.UpdateTextureRegion</c> で行う（描画器の画像と、デバイスを作り直すときに使う中身の両方が変わる）。
    /// </summary>
    public static RenderTextureResource CreateDynamic(int Width,int Height,RenderTextureColorSpace ColorSpace){
        ArgumentOutOfRangeException.ThrowIfLessThan(Width,1);
        ArgumentOutOfRangeException.ThrowIfLessThan(Height,1);
        return new RenderTextureResource(Width,Height,ColorSpace);
    }
    private RenderTextureResource(int Width,int Height,byte[]Half,Hash256 ContentHash){
        this.ContentHash=ContentHash;
        this.Width=Width;
        this.Height=Height;
        this.PixelsStorage=Half;
        this.PreparedColorSpace=RenderTextureColorSpace.Linear;
        this.IsHalf=true;
        this.ImportedMipChain=RenderTextureMipChain.BuildHalf(Width,Height,Half);
    }
    /// <summary>1 成分が 16 ビット小数の画像（<see cref="HalfImageDecoder"/>）。値はそのまま読み、色の符号化はしない。</summary>
    public static RenderTextureResource CreateHalf(int Width,int Height,byte[]Rgba16Float){
        ArgumentOutOfRangeException.ThrowIfLessThan(Width,1);
        ArgumentOutOfRangeException.ThrowIfLessThan(Height,1);
        if(Rgba16Float.Length!=checked(Width*Height*8)){ throw new ArgumentException("The RGBA16F byte length does not match the texture dimensions.",nameof(Rgba16Float)); }
        return new(Width,Height,Rgba16Float,Hash256.Compute(System.Text.Encoding.ASCII.GetBytes($"half {Width} {Height} {Hash256.Compute(Rgba16Float)}")));
    }
    /// <summary>1 成分が 16 ビット小数か。そうでなければ 8 ビット。</summary>
    public bool IsHalf { get; }
    /// <summary>描画器が別のカメラの絵を描き込む画像（<see cref="RenderSceneCapture"/>）。描かれるまでは黒い。</summary>
    public static RenderTextureResource CreateRenderTarget(int Width,int Height){
        ArgumentOutOfRangeException.ThrowIfLessThan(Width,1);
        ArgumentOutOfRangeException.ThrowIfLessThan(Height,1);
        return new RenderTextureResource(Width,Height,RenderTextureColorSpace.Srgb){ IsRenderTarget=true };
    }
    /// <summary>材質の計算で描き込む画像（<see cref="RenderCanvasDraw"/>）。1 成分が 16 ビット小数で、値はそのまま読む。描かれるまでは 0。</summary>
    public static RenderTextureResource CreateCanvas(int Width,int Height){
        ArgumentOutOfRangeException.ThrowIfLessThan(Width,1);
        ArgumentOutOfRangeException.ThrowIfLessThan(Height,1);
        return new RenderTextureResource(Width,Height,RenderTextureColorSpace.Linear,IsHalf:true){ IsRenderTarget=true };
    }
    /// <summary>描画器が描き込む画像か（<see cref="CreateRenderTarget"/>）。</summary>
    public bool IsRenderTarget { get;private init; }
    private readonly RenderTextureMipChain?ImportedMipChain;
    /// <summary>書き換えられる画像か（<see cref="CreateDynamic"/>）。</summary>
    public bool IsDynamic { get; }
    /// <summary>描画器が使うミップの鎖。取り込みで作った鎖か、書き換えられる画像なら今の中身の段 0 だけ。どちらでもなければ null（描画器が作る）。</summary>
    public RenderTextureMipChain?PreparedMipChain=>this.IsDynamic?RenderTextureMipChain.TopLevelOnly(this):this.ImportedMipChain;
    public RenderTextureColorSpace?PreparedColorSpace { get; }
    /// <summary>書き換えられる画像の、(X, Y) から幅 × 高さの RGBA8 を書く。</summary>
    internal void WriteRegion(int X,int Y,int RegionWidth,int RegionHeight,ReadOnlySpan<byte>Rgba8){
        if(!this.IsDynamic||this.IsHalf){ throw new InvalidOperationException("Only a dynamic texture can be written."); }
        if(X<0||Y<0||RegionWidth<1||RegionHeight<1||X+RegionWidth>this.Width||Y+RegionHeight>this.Height){ throw new ArgumentOutOfRangeException(nameof(X),"The region must lie inside the texture."); }
        if(Rgba8.Length!=checked(RegionWidth*RegionHeight*4)){ throw new ArgumentException("The RGBA8 byte length does not match the region.",nameof(Rgba8)); }
        for(var Row=0;Row<RegionHeight;Row++){
            Rgba8.Slice(Row*RegionWidth*4,RegionWidth*4).CopyTo(this.PixelsStorage.AsSpan(((Y+Row)*this.Width+X)*4));
        }
    }
    public Hash256 ContentHash { get; }
    public int Width { get; }
    public int Height { get; }
    public ReadOnlySpan<byte>Pixels=>this.PixelsStorage;

    internal Vector4 Sample(float U,float V){
        float ClampedU=Math.Clamp(U,0f,1f);
        float ClampedV=Math.Clamp(V,0f,1f);
        int X=Math.Min(this.Width-1,(int)(ClampedU*this.Width));
        int Y=Math.Min(this.Height-1,(int)(ClampedV*this.Height));
        if(this.IsHalf){
            var Pixel=this.PixelsStorage.AsSpan((Y*this.Width+X)*8);
            return new Vector4((float)BinaryPrimitives.ReadHalfLittleEndian(Pixel),(float)BinaryPrimitives.ReadHalfLittleEndian(Pixel[2..]),
                (float)BinaryPrimitives.ReadHalfLittleEndian(Pixel[4..]),(float)BinaryPrimitives.ReadHalfLittleEndian(Pixel[6..]));
        }
        int Offset=(Y*this.Width+X)*4;
        const float Scale=1f/255f;
        return new Vector4(
            this.PixelsStorage[Offset]*Scale,
            this.PixelsStorage[Offset+1]*Scale,
            this.PixelsStorage[Offset+2]*Scale,
            this.PixelsStorage[Offset+3]*Scale);
    }
}

public sealed class RenderMaterialResource {
    internal RenderMaterialResource(
        Hash256 ArtifactAddress,in RenderMaterialArtifactDefinition Definition,
        RenderTextureResource BaseColorTexture,RenderTextureResource NormalTexture,
        RenderTextureResource MetallicRoughnessTexture,RenderTextureResource EmissiveTexture){
        this.ArtifactAddress=ArtifactAddress;
        this.BaseColorFactor=Definition.BaseColorFactor;
        this.RoughnessFactor=Definition.RoughnessFactor;
        this.MetallicFactor=Definition.MetallicFactor;
        this.EmissiveNits=Definition.EmissiveNits;
        this.EmissiveTextureLuminanceScale=Definition.EmissiveTextureLuminanceScale;
        this.BaseColorTexture=BaseColorTexture;
        this.NormalTexture=NormalTexture;
        this.MetallicRoughnessTexture=MetallicRoughnessTexture;
        this.EmissiveTexture=EmissiveTexture;
        this.WorldGrid=Definition.WorldGrid;
        this.Look=Definition.Look;
    }

    public Hash256 ArtifactAddress { get; }
    public Vector4 BaseColorFactor { get; }
    public float RoughnessFactor { get; }
    public float MetallicFactor { get; }
    public Vector3 EmissiveNits { get; }
    public float EmissiveTextureLuminanceScale { get; }
    public RenderTextureResource BaseColorTexture { get; }
    public RenderTextureResource NormalTexture { get; }
    public RenderTextureResource MetallicRoughnessTexture { get; }
    public RenderTextureResource EmissiveTexture { get; }
    public StageWorldGrid?WorldGrid { get; }
    public StageImportedLook?Look { get; }

    public Vector4 ShadeBaseColor(float U,float V)=>
        this.BaseColorTexture.Sample(U,V)*this.BaseColorFactor;
}

public static class RenderArtifactCodec {
    private const uint TextureMagic=0x31584554;
    private const uint MaterialMagic=0x3154414D;
    private const ushort SchemaVersion=1;
    private const ushort Rgba8UnormFormat=1;
    private const int TextureHeaderSize=16;
    private const int MaterialHeaderSize=48;
    private const int WorldGridSize=36;
    private const int LookSize=48;
    private const int TextureSlotCount=4;
    private const int MaterialPayloadSize=MaterialHeaderSize+
        TextureSlotCount*CanonicalAssetKeyCodec.EncodedLength;
    private const int MaximumTextureDimension=16384;

    public static byte[]CreateTextureEnvelope(
        ArtifactProvenance Provenance,int Width,int Height,ReadOnlySpan<byte>Rgba8Pixels){
        byte[]Payload=CreateTexturePayload(Width,Height,Rgba8Pixels);
        return ContentArtifactCodec.Write(new ContentArtifact(
            ContentArtifactKind.Texture,Provenance,[],Payload));
    }

    public static RenderTextureResource CreateProceduralTexture(
        int Width,int Height,ReadOnlySpan<byte>Rgba8Pixels){
        byte[]Payload=CreateTexturePayload(Width,Height,Rgba8Pixels);
        return new RenderTextureResource(
            Hash256.Compute(Payload),Width,Height,Rgba8Pixels.ToArray());
    }

    private static byte[]CreateTexturePayload(
        int Width,int Height,ReadOnlySpan<byte>Rgba8Pixels){
        ValidateTexture(Width,Height,Rgba8Pixels);
        byte[]Payload=new byte[checked(TextureHeaderSize+Rgba8Pixels.Length)];
        BinaryPrimitives.WriteUInt32LittleEndian(Payload.AsSpan(0,4),TextureMagic);
        BinaryPrimitives.WriteUInt16LittleEndian(Payload.AsSpan(4,2),SchemaVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(Payload.AsSpan(6,2),Rgba8UnormFormat);
        BinaryPrimitives.WriteUInt32LittleEndian(Payload.AsSpan(8,4),(uint)Width);
        BinaryPrimitives.WriteUInt32LittleEndian(Payload.AsSpan(12,4),(uint)Height);
        Rgba8Pixels.CopyTo(Payload.AsSpan(TextureHeaderSize));
        return Payload;
    }

    public static byte[]CreateMaterialEnvelope(
        ArtifactProvenance Provenance,in RenderMaterialArtifactDefinition Definition){
        ValidateMaterial(Definition);
        AssetArtifactReference[]Slots=GetSlots(Definition);
        Dictionary<AssetKey,AssetArtifactReference>Dependencies=[];
        foreach(AssetArtifactReference Slot in Slots){
            if(Dependencies.TryGetValue(Slot.Key,out AssetArtifactReference Existing)
                &&Existing.ContentHash!=Slot.ContentHash){
                throw new ArgumentException(
                    $"Texture dependency '{Slot.Key}' has conflicting content hashes.",
                    nameof(Definition));
            }
            Dependencies[Slot.Key]=Slot;
        }
        // 見せ方を持つ材質だけが版 3。持たない材質の中身は、以前と 1 バイトも変わらない。
        var GridStart=MaterialHeaderSize;
        var LookStart=GridStart+(Definition.WorldGrid.HasValue?WorldGridSize:0);
        var SlotStart=LookStart+(Definition.Look is null?0:LookSize);
        byte[]Payload=new byte[MaterialPayloadSize+SlotStart-MaterialHeaderSize];
        BinaryPrimitives.WriteUInt32LittleEndian(Payload.AsSpan(0,4),MaterialMagic);
        BinaryPrimitives.WriteUInt16LittleEndian(Payload.AsSpan(4,2),Definition.Look is not null?(ushort)3:Definition.WorldGrid.HasValue?(ushort)2:SchemaVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(Payload.AsSpan(6,2),Definition.WorldGrid is { }GridFlags?(ushort)(GridFlags.AnchorToObject?3:1):(ushort)0);
        if(Definition.Look is{ }Look){ WriteLook(Payload.AsSpan(LookStart,LookSize),Look); }
        WriteVector4(Payload.AsSpan(8,16),Definition.BaseColorFactor);
        WriteSingle(Payload.AsSpan(24,4),Definition.RoughnessFactor);
        WriteSingle(Payload.AsSpan(28,4),Definition.MetallicFactor);
        WriteVector3(Payload.AsSpan(32,12),Definition.EmissiveNits);
        WriteSingle(Payload.AsSpan(44,4),Definition.EmissiveTextureLuminanceScale);
        if(Definition.WorldGrid is{}Grid){
            WriteSingle(Payload.AsSpan(48,4),Grid.GridSizeMeters);
            BinaryPrimitives.WriteInt32LittleEndian(Payload.AsSpan(52,4),Grid.SubGridDivisions);
            WriteSingle(Payload.AsSpan(56,4),Grid.WireHalfWidth);
            WriteVector3(Payload.AsSpan(60,12),Grid.GridColor);
            WriteVector3(Payload.AsSpan(72,12),Grid.SubGridColor);
        }
        for(int Index=0;Index<Slots.Length;Index++){
            CanonicalAssetKeyCodec.Write(
                Payload.AsSpan(
                    SlotStart+Index*CanonicalAssetKeyCodec.EncodedLength,
                    CanonicalAssetKeyCodec.EncodedLength),
                Slots[Index].Key);
        }
        return ContentArtifactCodec.Write(new ContentArtifact(
            ContentArtifactKind.Material,Provenance,Dependencies.Values,Payload));
    }

    /// <param name="Imported">取り込みで作ったミップ付きの画像なら、その全段。</param>
    internal static bool TryReadTexture(
        ContentArtifact Artifact,out int Width,out int Height,out byte[]Pixels,out TextureOutputData?Imported,out string Error){
        Imported=null;
        Width=0;
        Height=0;
        Pixels=[];
        Error=string.Empty;
        if(Artifact.Kind!=ContentArtifactKind.Texture){
            Error="Artifact kind is not Texture.";
            return false;
        }
        ReadOnlySpan<byte>Payload=Artifact.Payload.AsSpan();
        if(Payload.Length>=4&&BinaryPrimitives.ReadUInt32LittleEndian(Payload)==0x31544743){
            try { Imported=ImageArtifactCodec.ReadTexture(Payload);Width=Imported.Levels[0].Width;Height=Imported.Levels[0].Height;Pixels=Imported.Levels[0].Pixels;return true; }
            catch(Exception Failure)when(Failure is IOException or ArgumentException or OverflowException){ Error=Failure.Message;return false; }
        }
        if(Payload.Length<TextureHeaderSize
            ||BinaryPrimitives.ReadUInt32LittleEndian(Payload.Slice(0,4))!=TextureMagic
            ||BinaryPrimitives.ReadUInt16LittleEndian(Payload.Slice(4,2))!=SchemaVersion
            ||BinaryPrimitives.ReadUInt16LittleEndian(Payload.Slice(6,2))!=Rgba8UnormFormat){
            Error="Texture payload header is invalid or unsupported.";
            return false;
        }
        uint RawWidth=BinaryPrimitives.ReadUInt32LittleEndian(Payload.Slice(8,4));
        uint RawHeight=BinaryPrimitives.ReadUInt32LittleEndian(Payload.Slice(12,4));
        if(RawWidth is 0 or >MaximumTextureDimension
            ||RawHeight is 0 or >MaximumTextureDimension){
            Error="Texture dimensions are outside the supported range.";
            return false;
        }
        int ExpectedLength;
        try { ExpectedLength=checked(TextureHeaderSize+(int)RawWidth*(int)RawHeight*4); }
        catch(OverflowException){
            Error="Texture payload dimensions overflow its byte length.";
            return false;
        }
        if(Payload.Length!=ExpectedLength){
            Error="Texture payload byte length does not match its dimensions.";
            return false;
        }
        Width=(int)RawWidth;
        Height=(int)RawHeight;
        Pixels=Payload.Slice(TextureHeaderSize).ToArray();
        return true;
    }

    /// <summary>素材の設定とテクスチャ参照を読み取る。参照先のテクスチャは展開しない。</summary>
    public static RenderMaterialArtifactDefinition ReadMaterialDefinition(ReadOnlyMemory<byte>Envelope){
        if(!VerifiedEnvelopes.TryRead(Envelope,out var Verified,out var Error)||Verified is null){
            throw new InvalidDataException($"Material envelope is invalid: {Error.Field}: {Error.Message}");
        }
        if(!TryReadMaterial(Verified.Artifact,out var Definition,out var PayloadError)){
            throw new InvalidDataException(PayloadError);
        }
        return Definition;
    }

    internal static bool TryReadMaterial(
        ContentArtifact Artifact,out RenderMaterialArtifactDefinition Definition,out string Error){
        Definition=default;
        Error=string.Empty;
        if(Artifact.Kind!=ContentArtifactKind.Material){
            Error="Artifact kind is not Material.";
            return false;
        }
        ReadOnlySpan<byte>Payload=Artifact.Payload.AsSpan();
        if(Payload.Length<MaterialPayloadSize||BinaryPrimitives.ReadUInt32LittleEndian(Payload.Slice(0,4))!=MaterialMagic){
            Error="Material payload header is invalid or unsupported.";
            return false;
        }
        var Version=BinaryPrimitives.ReadUInt16LittleEndian(Payload.Slice(4,2));
        var Flags=BinaryPrimitives.ReadUInt16LittleEndian(Payload.Slice(6,2));
        var HasGrid=Flags is 1 or 3;
        var HasLook=Version==3;
        var LookStart=MaterialHeaderSize+(HasGrid?WorldGridSize:0);
        var SlotStart=LookStart+(HasLook?LookSize:0);
        if(!(Version==SchemaVersion&&Flags==0||Version==2&&HasGrid||HasLook&&(Flags==0||HasGrid))||Payload.Length!=MaterialPayloadSize+SlotStart-MaterialHeaderSize){
            Error="Material payload header is invalid or unsupported.";
            return false;
        }
        StageWorldGrid?Grid=HasGrid?new(ReadSingle(Payload.Slice(48,4)),BinaryPrimitives.ReadInt32LittleEndian(Payload.Slice(52,4)),ReadSingle(Payload.Slice(56,4)),ReadVector3(Payload.Slice(60,12)),ReadVector3(Payload.Slice(72,12)),BinaryPrimitives.ReadUInt16LittleEndian(Payload.Slice(6,2))==3):null;
        AssetKey[]Keys=new AssetKey[TextureSlotCount];
        for(int Index=0;Index<Keys.Length;Index++){
            if(!CanonicalAssetKeyCodec.TryRead(
                Payload.Slice(
                    SlotStart+Index*CanonicalAssetKeyCodec.EncodedLength,
                    CanonicalAssetKeyCodec.EncodedLength),
                out Keys[Index])){
                Error=$"Material texture slot {Index} has an invalid AssetKey.";
                return false;
            }
        }
        Dictionary<AssetKey,Hash256>Dependencies=[];
        foreach(AssetArtifactReference Dependency in Artifact.Dependencies){
            Dependencies.Add(Dependency.Key,Dependency.ContentHash);
        }
        var Slots=new AssetArtifactReference[TextureSlotCount];
        for(int Index=0;Index<Slots.Length;Index++){
            if(!Dependencies.TryGetValue(Keys[Index],out Hash256 Hash)){
                Error=$"Material texture slot {Index} is absent from envelope dependencies.";
                return false;
            }
            Slots[Index]=new AssetArtifactReference(Keys[Index],Hash);
        }
        if(Dependencies.Keys.Any(Key=>!Keys.Contains(Key))){
            Error="Material envelope contains an undeclared texture dependency.";
            return false;
        }
        Definition=new RenderMaterialArtifactDefinition(
            ReadVector4(Payload.Slice(8,16)),
            ReadSingle(Payload.Slice(24,4)),
            ReadSingle(Payload.Slice(28,4)),
            ReadVector3(Payload.Slice(32,12)),
            ReadSingle(Payload.Slice(44,4)),
            Slots[0],Slots[1],Slots[2],Slots[3],Grid,HasLook?ReadLook(Payload.Slice(LookStart,LookSize)):null);
        try { ValidateMaterial(Definition); }
        catch(ArgumentException Exception){
            Error=Exception.Message;
            Definition=default;
            return false;
        }
        return true;
    }

    private static void WriteLook(Span<byte>Bytes,StageImportedLook Look){
        BinaryPrimitives.WriteUInt16LittleEndian(Bytes,(ushort)Look.Blend);
        BinaryPrimitives.WriteUInt16LittleEndian(Bytes[2..],(ushort)((Look.TwoSided?1:0)|(Look.Toon is null?0:2)));
        WriteSingle(Bytes.Slice(4,4),Look.MaskThreshold);
        if(Look.Toon is not{ }Toon){ return; }
        WriteSingle(Bytes.Slice(8,4),Toon.ShadowEdge);
        WriteSingle(Bytes.Slice(12,4),Toon.Blur);
        WriteVector3(Bytes.Slice(16,12),Toon.ShadowColor);
        WriteSingle(Bytes.Slice(28,4),Toon.OutlineWidthMeters);
        WriteVector3(Bytes.Slice(32,12),Toon.OutlineColor);
    }
    private static StageImportedLook ReadLook(ReadOnlySpan<byte>Bytes){
        var Flags=BinaryPrimitives.ReadUInt16LittleEndian(Bytes[2..]);
        var Toon=(Flags&2)==0?null:new StageImportedToon(ReadSingle(Bytes.Slice(8,4)),ReadSingle(Bytes.Slice(12,4)),ReadVector3(Bytes.Slice(16,12)),ReadSingle(Bytes.Slice(28,4)),ReadVector3(Bytes.Slice(32,12)));
        return new((StageSurfaceBlend)BinaryPrimitives.ReadUInt16LittleEndian(Bytes),ReadSingle(Bytes.Slice(4,4)),(Flags&1)!=0,Toon);
    }

    private static AssetArtifactReference[]GetSlots(
        in RenderMaterialArtifactDefinition Definition)=>
        [Definition.BaseColorTexture,Definition.NormalTexture,
            Definition.MetallicRoughnessTexture,Definition.EmissiveTexture];

    private static void ValidateTexture(int Width,int Height,ReadOnlySpan<byte>Pixels){
        if(Width is <1 or >MaximumTextureDimension){ throw new ArgumentOutOfRangeException(nameof(Width)); }
        if(Height is <1 or >MaximumTextureDimension){ throw new ArgumentOutOfRangeException(nameof(Height)); }
        int Expected=checked(Width*Height*4);
        if(Pixels.Length!=Expected){
            throw new ArgumentException("RGBA8 byte length does not match texture dimensions.",nameof(Pixels));
        }
    }

    private static void ValidateMaterial(in RenderMaterialArtifactDefinition Definition){
        if(Definition.Look is{ }Look){
            if(Look.Blend is not(StageSurfaceBlend.Opaque or StageSurfaceBlend.Masked or StageSurfaceBlend.Translucent)||Look.MaskThreshold is not(>=0f and <=1f)){
                throw new ArgumentOutOfRangeException(nameof(Definition),"The surface look is outside the supported range.");
            }
            if(Look.Toon is{ }Toon&&!(float.IsFinite(Toon.ShadowEdge)&&float.IsFinite(Toon.Blur)&&Toon.OutlineWidthMeters>=0f&&float.IsFinite(Toon.OutlineWidthMeters)
                &&float.IsFinite(Toon.ShadowColor.LengthSquared())&&float.IsFinite(Toon.OutlineColor.LengthSquared()))){
                throw new ArgumentOutOfRangeException(nameof(Definition),"The toon values are outside the supported range.");
            }
        }
        if(Definition.WorldGrid is{}Grid){
            ValidateFinite(Grid.GridColor,nameof(Grid.GridColor));ValidateFinite(Grid.SubGridColor,nameof(Grid.SubGridColor));
            if(!float.IsFinite(Grid.GridSizeMeters)||Grid.GridSizeMeters<=0f||Grid.SubGridDivisions<1||!float.IsFinite(Grid.WireHalfWidth)||Grid.WireHalfWidth<=0f||Grid.WireHalfWidth>=0.5f
                ||Grid.GridColor.X<0f||Grid.GridColor.Y<0f||Grid.GridColor.Z<0f||Grid.SubGridColor.X<0f||Grid.SubGridColor.Y<0f||Grid.SubGridColor.Z<0f){
                throw new ArgumentOutOfRangeException(nameof(Definition),"World grid values are outside the supported range.");
            }
        }
        ValidateFinite(Definition.BaseColorFactor,nameof(Definition.BaseColorFactor));
        if(Definition.BaseColorFactor.X is <0f or >1f
            ||Definition.BaseColorFactor.Y is <0f or >1f
            ||Definition.BaseColorFactor.Z is <0f or >1f
            ||Definition.BaseColorFactor.W is <0f or >1f){
            throw new ArgumentOutOfRangeException(nameof(Definition),"Base color factor must be within zero and one.");
        }
        if(!float.IsFinite(Definition.RoughnessFactor)
            ||Definition.RoughnessFactor is <0f or >1f){
            throw new ArgumentOutOfRangeException(nameof(Definition),"Roughness must be within zero and one.");
        }
        if(!float.IsFinite(Definition.MetallicFactor)
            ||Definition.MetallicFactor is <0f or >1f){
            throw new ArgumentOutOfRangeException(nameof(Definition),"Metallic must be within zero and one.");
        }
        ValidateFinite(Definition.EmissiveNits,nameof(Definition.EmissiveNits));
        if(Definition.EmissiveNits.X<0f||Definition.EmissiveNits.Y<0f
            ||Definition.EmissiveNits.Z<0f){
            throw new ArgumentOutOfRangeException(nameof(Definition),"Emissive nits cannot be negative.");
        }
        if(!float.IsFinite(Definition.EmissiveTextureLuminanceScale)
            ||Definition.EmissiveTextureLuminanceScale<0f){
            throw new ArgumentOutOfRangeException(
                nameof(Definition),"Emissive texture luminance scale cannot be negative.");
        }
        foreach(AssetArtifactReference Slot in GetSlots(Definition)){
            if(!Slot.IsValid){
                throw new ArgumentException("Every material texture slot requires a valid artifact reference.",nameof(Definition));
            }
        }
    }

    private static void ValidateFinite(Vector4 Value,string Name){
        if(!float.IsFinite(Value.X)||!float.IsFinite(Value.Y)
            ||!float.IsFinite(Value.Z)||!float.IsFinite(Value.W)){
            throw new ArgumentException($"{Name} must be finite.",Name);
        }
    }

    private static void ValidateFinite(Vector3 Value,string Name){
        if(!float.IsFinite(Value.X)||!float.IsFinite(Value.Y)||!float.IsFinite(Value.Z)){
            throw new ArgumentException($"{Name} must be finite.",Name);
        }
    }

    private static void WriteSingle(Span<byte>Bytes,float Value){
        if(Value==0f){ Value=0f; }
        BinaryPrimitives.WriteInt32LittleEndian(Bytes,BitConverter.SingleToInt32Bits(Value));
    }
    private static float ReadSingle(ReadOnlySpan<byte>Bytes)=>
        BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(Bytes));
    private static void WriteVector3(Span<byte>Bytes,Vector3 Value){
        WriteSingle(Bytes.Slice(0,4),Value.X);
        WriteSingle(Bytes.Slice(4,4),Value.Y);
        WriteSingle(Bytes.Slice(8,4),Value.Z);
    }
    private static Vector3 ReadVector3(ReadOnlySpan<byte>Bytes)=>new(
        ReadSingle(Bytes.Slice(0,4)),
        ReadSingle(Bytes.Slice(4,4)),
        ReadSingle(Bytes.Slice(8,4)));
    private static void WriteVector4(Span<byte>Bytes,Vector4 Value){
        WriteVector3(Bytes.Slice(0,12),new Vector3(Value.X,Value.Y,Value.Z));
        WriteSingle(Bytes.Slice(12,4),Value.W);
    }
    private static Vector4 ReadVector4(ReadOnlySpan<byte>Bytes){
        Vector3 Xyz=ReadVector3(Bytes.Slice(0,12));
        return new Vector4(Xyz,ReadSingle(Bytes.Slice(12,4)));
    }
}

public static class RenderMaterialDefaults {
    public static RenderTextureResource White { get; }=
        RenderArtifactCodec.CreateProceduralTexture(1,1,[255,255,255,255]);
    public static RenderTextureResource FlatNormal { get; }=
        RenderArtifactCodec.CreateProceduralTexture(1,1,[128,128,255,255]);
}

public sealed class RenderMaterialCatalog {
    private readonly Dictionary<AssetKey,TextureRegistration>Textures=[];
    private readonly Dictionary<Hash256,RenderTextureResource>TextureResidency=[];
    private readonly Dictionary<AssetKey,MaterialRegistration>Materials=[];

    public int TextureAssetCount=>this.Textures.Count;
    public int ResidentTextureCount=>this.TextureResidency.Count;
    public int MaterialCount=>this.Materials.Count;

    public RenderTextureResource RegisterTexture(AssetKey Key,ReadOnlyMemory<byte>Envelope){
        if(!Key.IsValid){ throw new ArgumentException("A valid texture AssetKey is required.",nameof(Key)); }
        if(!VerifiedEnvelopes.TryRead(Envelope,out var Verified,out ContentArtifactError Error)||Verified is null){
            throw new InvalidDataException($"Texture envelope is invalid: {Error.Field}: {Error.Message}");
        }
        var (Address,Artifact)=(Verified.Address,Verified.Artifact);
        if(this.Textures.TryGetValue(Key,out TextureRegistration?Existing)){
            if(Existing.Address!=Address){
                throw new InvalidOperationException($"Texture AssetKey is already bound to another artifact: {Key}.");
            }
            return Existing.Resource;
        }
        if(!this.TextureResidency.TryGetValue(Artifact.ContentHash,out RenderTextureResource?Resource)){
            if(!RenderArtifactCodec.TryReadTexture(Artifact,out int Width,out int Height,out byte[]Pixels,out var Imported,out string PayloadError)){
                throw new InvalidDataException(PayloadError);
            }
            Resource=new RenderTextureResource(Artifact.ContentHash,Width,Height,Pixels,Imported);
            this.TextureResidency.Add(Artifact.ContentHash,Resource);
        }
        this.Textures.Add(Key,new TextureRegistration(Address,Resource));
        return Resource;
    }

    public RenderMaterialResource RegisterMaterial(AssetKey Key,ReadOnlyMemory<byte>Envelope){
        if(!Key.IsValid){ throw new ArgumentException("A valid material AssetKey is required.",nameof(Key)); }
        var Definition=RenderArtifactCodec.ReadMaterialDefinition(Envelope);
        Hash256 Address=VerifiedEnvelopes.AddressOf(Envelope);
        if(this.Materials.TryGetValue(Key,out MaterialRegistration?Existing)){
            if(Existing.Address!=Address){
                throw new InvalidOperationException($"Material AssetKey is already bound to another artifact: {Key}.");
            }
            return Existing.Resource;
        }
        RenderTextureResource BaseColor=Resolve(Definition.BaseColorTexture);
        RenderTextureResource Normal=Resolve(Definition.NormalTexture);
        RenderTextureResource MetallicRoughness=Resolve(Definition.MetallicRoughnessTexture);
        RenderTextureResource Emissive=Resolve(Definition.EmissiveTexture);
        RenderMaterialResource Resource=new(
            Address,Definition,BaseColor,Normal,MetallicRoughness,Emissive);
        this.Materials.Add(Key,new MaterialRegistration(Address,Resource));
        return Resource;
    }

    public bool TryGetMaterial(AssetKey Key,out RenderMaterialResource?Material){
        if(this.Materials.TryGetValue(Key,out MaterialRegistration?Registration)){
            Material=Registration.Resource;
            return true;
        }
        Material=null;
        return false;
    }

    private RenderTextureResource Resolve(AssetArtifactReference Reference){
        if(!this.Textures.TryGetValue(Reference.Key,out TextureRegistration?Registration)){
            throw new InvalidDataException($"Material texture dependency is not resident: {Reference.Key}.");
        }
        if(Registration.Resource.ContentHash!=Reference.ContentHash){
            throw new InvalidDataException($"Material texture dependency hash does not match: {Reference.Key}.");
        }
        return Registration.Resource;
    }

    private sealed record TextureRegistration(Hash256 Address,RenderTextureResource Resource);
    private sealed record MaterialRegistration(Hash256 Address,RenderMaterialResource Resource);
}
