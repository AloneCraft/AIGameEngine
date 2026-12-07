using System.Buffers.Binary;
using System.Numerics;
using AIGameEngine.Engine.Content;
using AIGameEngine.Engine.Content.Models;
using AIGameEngine.Contracts;
namespace AIGameEngine.Tests;
using AIGameEngine.Engine;
public sealed class ModelArtifactCodec{
    [Fact,Trait("Category","Unit")]public void VersionOneMeshPreservesAllVertexStreamsAndSkinWeights(){
        var Positions=new Vector3[]{new(1,2,3),new(2,3,4),new(3,4,5)};
        var Normals=new Vector3[]{Vector3.UnitY,Vector3.UnitY,Vector3.UnitY};
        var Tangents=new Vector4[]{new(1,0,0,-1),new(0,1,0,1),new(1,0,1,-1)};
        var Mesh=new ModelMeshData("任意ストリーム",[ ..Positions],[ ..Normals],[ ..Tangents],
            [[new(0.125f,0.25f),new(0.25f,0.5f),new(0.5f,1)]],[[new(1,0.5f,0.25f,0.125f),Vector4.Zero,Vector4.One]],
            [0,1,2],[new(0,3,0)],[0],
            new([0,1,0,0,0,0,0,0,1,0,0,0,0,0,0,0,2,0,0,0,0,0,0,0],
                [0.75f,0.25f,0,0,0,0,0,0,1,0,0,0,0,0,0,0,1,0,0,0,0,0,0,0]),
            [new("形状",[1],[new(0,1,0)],[new(1,0,0)],[new(0,0,1)],0.25f,
                [new(0.5f,[new(0,2,0)],[],[new(0,0,2)])])],
            [new("DATA",2,[0,1,2,3,4,float.Epsilon])],new(Positions[0],Positions[2]));
        var Bytes=Engine.Content.Models.ModelArtifactCodec.WriteMesh(Mesh);
        var Decoded=Engine.Content.Models.ModelArtifactCodec.ReadMesh(Bytes);
        Assert.Equal(Bytes,Engine.Content.Models.ModelArtifactCodec.WriteMesh(Decoded));
        Assert.Equal(Mesh.Bounds,Decoded.Bounds);
        Assert.Equal(Tangents[0],Decoded.Tangents[0]);
        Assert.Equal(0.75f,Decoded.Influences!.Weights[0]);
        Assert.Equal(float.Epsilon,Decoded.Custom[0].Values[^1]);
    }
    [Fact,Trait("Category","Unit")]public void CanonicalClipRetainsItsExactFloatBitsThroughTheCodec(){
        var Clip=new ModelAnimationClipData("Jump",0,1.0000001f,60,0,[],[],[],[],null);
        var Bytes=Engine.Content.Models.ModelArtifactCodec.WriteClip(Clip);
        var Decoded=Engine.Content.Models.ModelArtifactCodec.ReadClip(Bytes);
        Assert.Equal(BitConverter.SingleToInt32Bits(Clip.EndSeconds),BitConverter.SingleToInt32Bits(Decoded.EndSeconds));
        Assert.Equal(Bytes,Engine.Content.Models.ModelArtifactCodec.WriteClip(Decoded));
    }
    [Fact,Trait("Category","Unit")]public void VersionOneClipPreservesAllTrackKindsAndOptionalData(){
        var Translation=new ModelKeys<Vector3>([0,1],[new(1,2,3),new(2,3,4)],ModelInterpolation.CubicSpline,
            [new(1,0,0),default],[default,new(0,0,1)]);
        var Rotation=new ModelKeys<Quaternion>([0,1],[Quaternion.Identity,new(0,1,0,0)],ModelInterpolation.Linear,[],[]);
        var Weights=new ModelKeys<float>([0,1],[float.Epsilon,0.75f],ModelInterpolation.Step,[],[]);
        var Clip=new ModelAnimationClipData("歩行",0,1,60,3,
            [new("Root",0,Translation,Rotation,null),new("Foot",1,null,null,Translation)],
            [new(2,1,Weights)],[new("Control",Weights)],[new(0.5f,"Step","右")],
            new(0,Translation,Rotation));
        var Bytes=Engine.Content.Models.ModelArtifactCodec.WriteClip(Clip);
        var Decoded=Engine.Content.Models.ModelArtifactCodec.ReadClip(Bytes);
        Assert.Equal(Bytes,Engine.Content.Models.ModelArtifactCodec.WriteClip(Decoded));
        Assert.Equal(float.Epsilon,Decoded.Curves[0].Keys.Values[0]);
        Assert.Null(Decoded.Tracks[0].Scale);
        Assert.Equal("右",Decoded.Events[0].Payload);
    }
    [Theory,Trait("Category","Unit")][InlineData(12,2)][InlineData(13,0xff)]public void ClipRejectsInvalidPresenceAndTruncatedCollections(int Offset,int Value){
        var Bytes=Engine.Content.Models.ModelArtifactCodec.WriteClip(new("Idle",0,0,60,0,[],[],[],[],null));
        Bytes[Offset]=(byte)Value;
        Assert.Throws<InvalidDataException>(()=>Engine.Content.Models.ModelArtifactCodec.ReadClip(Bytes));
    }
    [Theory,Trait("Category","Unit")][InlineData(int.MinValue)][InlineData(0x7f800000)][InlineData(0x7fc00000)]public void ClipRejectsNegativeZeroAndNonfiniteFloats(int Bits){
        var Clip=new ModelAnimationClipData("Idle",0,0,60,0,[],[],[],[],null);
        var Bytes=Engine.Content.Models.ModelArtifactCodec.WriteClip(Clip);
        // v1 のヘッダー、ルートの存在フラグ、空の Curves の長さに続いて EndSeconds がある。
        const int EndSecondsOffset=12+1+sizeof(int);
        BinaryPrimitives.WriteInt32LittleEndian(Bytes.AsSpan(EndSecondsOffset),Bits);
        Assert.Throws<InvalidDataException>(()=>Engine.Content.Models.ModelArtifactCodec.ReadClip(Bytes));
    }
    [Fact,Trait("Category","Integration")]public async Task IndexedModelReaderChecksFileAddressAndExpectedMetadata(){
        var Root=Directory.CreateTempSubdirectory("aige-model-");
        try{
            var Key=new AssetKey(AssetId.Parse("00000000-0000-5000-8000-000000000001"),null);
            var SourceHash=Hash256.Compute([1]);
            const string SourceUri="Assets/Idle.glb";
            var Provenance=new ArtifactProvenance("test",SourceUri,SourceHash,"test",SourceHash);
            var Payload=Engine.Content.Models.ModelArtifactCodec.WriteClip(new("Idle",0,0,60,0,[],[],[],[],null));
            var Artifact=new ContentArtifact(ContentArtifactKind.AnimationClip,Provenance,[],Payload);
            var Envelope=ContentArtifactCodec.Write(Artifact);
            var Store=new ContentAddressedStore(Root.FullName);
            var Published=await Store.PublishAsync(Key,Envelope);
            var Entry=new ModelContentEntry(SourceUri,Key.AssetId.ToString(),"Idle",Artifact.Kind,new AssetUri(Key).ToString(),
                Artifact.ContentHash.ToString(),Published.Address.ToString(),Envelope.Length,false);
            var Reader=new ModelArtifactReader(Store,new ModelContentIndex([Entry]));
            Assert.Equal(Envelope,(await Reader.ReadAsync(Published.Address)).ToArray());
            var WrongIndex=new ModelArtifactReader(Store,new ModelContentIndex([Entry with{Hash=SourceHash.ToString()}]));
            await Assert.ThrowsAsync<InvalidDataException>(async()=>{await WrongIndex.ReadAsync(Published.Address);});
            var FilePath=Directory.EnumerateFiles(Root.FullName,"*.cgea",SearchOption.AllDirectories).Single();
            Envelope[^1]^=1;
            await File.WriteAllBytesAsync(FilePath,Envelope);
            await Assert.ThrowsAsync<InvalidDataException>(async()=>{await Reader.ReadAsync(Published.Address);});
        }finally{
            Root.Delete(true);
        }
    }
    [Fact,Trait("Category","Integration")]public async Task PortableCatalogSharesOnlyTheValidatedIndexForItsSession(){
        var Root=Directory.CreateTempSubdirectory("aige-model-catalog-");
        try{
            const string SourceUri="Assets/Preview.glb";
            var Key=new AssetKey(AssetId.Parse("00000000-0000-5000-8000-000000000001"),null);
            var SourceHash=Hash256.Compute([1]);
            var Provenance=new ArtifactProvenance("test",SourceUri,SourceHash,"test",SourceHash);
            var Payload=Engine.Content.Models.ModelArtifactCodec.WriteModel(new("Preview",[],[],[],[],[],[],[],default));
            var Artifact=new ContentArtifact(ContentArtifactKind.Model,Provenance,[],Payload);
            var Envelope=ContentArtifactCodec.Write(Artifact);
            var Published=await new ContentAddressedStore(Root.FullName).PublishAsync(Key,Envelope);
            var Entry=new ModelContentEntry(SourceUri,Key.AssetId.ToString(),"Preview",Artifact.Kind,new AssetUri(Key).ToString(),
                Artifact.ContentHash.ToString(),Published.Address.ToString(),Envelope.Length,false);
            var IndexPath=Path.Combine(Root.FullName,"content-index.json");
            await File.WriteAllBytesAsync(IndexPath,new ModelContentIndex([Entry]).Write());
            var Catalog=new ModelAssetBundle.PortableCatalog(Root.FullName);
            await using var First=await Catalog.OpenAsync(SourceUri);
            await File.WriteAllTextAsync(IndexPath,"{}");
            await using var Second=await Catalog.OpenAsync(SourceUri);
            Assert.Same(First.Index,Second.Index);
            Assert.Equal("Preview",Second.Model.Name);
            var NewSession=new ModelAssetBundle.PortableCatalog(Root.FullName);
            await Assert.ThrowsAsync<InvalidDataException>(()=>NewSession.OpenAsync(SourceUri));
            var FilePath=Directory.EnumerateFiles(Root.FullName,"*.cgea",SearchOption.AllDirectories).Single();
            Envelope[^1]^=1;
            await File.WriteAllBytesAsync(FilePath,Envelope);
            await Assert.ThrowsAsync<InvalidDataException>(()=>Catalog.OpenAsync(SourceUri));
        }finally{
            Root.Delete(true);
        }
    }
}
