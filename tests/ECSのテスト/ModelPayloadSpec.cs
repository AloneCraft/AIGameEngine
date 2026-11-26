using System.Buffers.Binary;
using CSharpGameEngine.Content;
using CSharpGameEngine.Content.Models;
using CSharpGameEngine.Contracts;

public sealed class ModelPayloadSpec {
    [Fact]
    public void CanonicalClipRetainsItsExactFloatBitsThroughTheCodec(){
        var Clip=new ModelAnimationClipData("Jump",0,1.0000001f,60,0,[],[],[],[],null);
        var Bytes=ModelArtifactCodec.WriteClip(Clip);
        var Decoded=ModelArtifactCodec.ReadClip(Bytes);

        Assert.Equal(BitConverter.SingleToInt32Bits(Clip.EndSeconds),BitConverter.SingleToInt32Bits(Decoded.EndSeconds));
        Assert.Equal(Bytes,ModelArtifactCodec.WriteClip(Decoded));
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(0x7f800000)]
    [InlineData(0x7fc00000)]
    public void ClipRejectsNegativeZeroAndNonfiniteFloats(int Bits){
        var Clip=new ModelAnimationClipData("Idle",0,0,60,0,[],[],[],[],null);
        var Bytes=ModelArtifactCodec.WriteClip(Clip);
        // v1 のヘッダー、ルートの存在フラグ、空の Curves の長さに続いて EndSeconds がある。
        const int EndSecondsOffset=12+1+sizeof(int);
        BinaryPrimitives.WriteInt32LittleEndian(Bytes.AsSpan(EndSecondsOffset),Bits);

        Assert.Throws<InvalidDataException>(()=>ModelArtifactCodec.ReadClip(Bytes));
    }

    [Fact]
    public async Task IndexedModelReaderChecksFileAddressAndExpectedMetadata(){
        var Root=Directory.CreateTempSubdirectory("aige-model-");
        try {
            var Key=new AssetKey(AssetId.Parse("00000000-0000-5000-8000-000000000001"),null);
            var SourceHash=Hash256.Compute([1]);
            const string SourceUri="Assets/Idle.glb";
            var Provenance=new ArtifactProvenance("test",SourceUri,SourceHash,"test",SourceHash);
            var Payload=ModelArtifactCodec.WriteClip(new("Idle",0,0,60,0,[],[],[],[],null));
            var Artifact=new ContentArtifact(ContentArtifactKind.AnimationClip,Provenance,[],Payload);
            var Envelope=ContentArtifactCodec.Write(Artifact);
            var Store=new ContentAddressedStore(Root.FullName);
            var Published=await Store.PublishAsync(Key,Envelope);
            var Entry=new ModelContentEntry(SourceUri,Key.AssetId.ToString(),"Idle",Artifact.Kind,new AssetUri(Key).ToString(),
                Artifact.ContentHash.ToString(),Published.Address.ToString(),Envelope.Length,false);
            var Reader=new ModelArtifactReader(Store,new ModelContentIndex([Entry]));

            Assert.Equal(Envelope,(await Reader.ReadAsync(Published.Address)).ToArray());
            var WrongIndex=new ModelArtifactReader(Store,new ModelContentIndex([Entry with { Hash=SourceHash.ToString() }]));
            await Assert.ThrowsAsync<InvalidDataException>(async()=>{await WrongIndex.ReadAsync(Published.Address);});

            var FilePath=Directory.EnumerateFiles(Root.FullName,"*.cgea",SearchOption.AllDirectories).Single();
            Envelope[^1]^=1;
            await File.WriteAllBytesAsync(FilePath,Envelope);
            await Assert.ThrowsAsync<InvalidDataException>(async()=>{await Reader.ReadAsync(Published.Address);});
        }finally{
            Root.Delete(true);
        }
    }
}
