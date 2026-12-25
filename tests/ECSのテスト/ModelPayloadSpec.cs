using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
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

    /// <summary>項目を取り違えると書き直した結果が変わるように、すべての項目へ違う値を入れる。</summary>
    [Fact]
    public void EveryFieldSurvivesReadingAndTruncatedPayloadsAreRejected(){
        var Last=0;
        float Next()=>++Last/8f;
        Vector2 V2()=>new(Next(),Next());
        Vector3 V3()=>new(Next(),Next(),Next());
        Vector4 V4()=>new(Next(),Next(),Next(),Next());
        Quaternion Q()=>new(Next(),Next(),Next(),Next());
        Matrix4x4 M()=>new(Next(),Next(),Next(),Next(),Next(),Next(),Next(),Next(),Next(),Next(),Next(),Next(),Next(),Next(),Next(),Next());
        ImmutableArray<T> Many<T>(int Count,Func<T> Make)=>[..Enumerable.Range(0,Count).Select(_=>Make())];
        ModelKeys<T> Keys<T>(Func<T> Make) where T:struct=>new(Many(3,Next),Many(3,Make),ModelInterpolation.CubicSpline,Many(3,Make),Many(3,Make));
        ModelReference Reference(string Name)=>ModelReference.From(new(new(AssetId.Parse("00000000-0000-5000-8000-000000000001"),null),Hash256.Compute(System.Text.Encoding.UTF8.GetBytes(Name))));
        ModelLocalTransform Pose()=>new(V3(),new(.5f,-.5f,.5f,-.5f),V3());

        const int Vertices=3;
        ImmutableArray<float> Weights=[..Enumerable.Range(0,Vertices).SelectMany(Index=>new[]{.5f,.25f,.125f,.125f,0f,0f,0f,0f}.Skip(Index).Concat(new[]{.5f,.25f,.125f}.Take(Index)))];
        Check(new ModelMeshData("Mesh",Many(Vertices,V3),Many(Vertices,V3),Many(Vertices,V4),[Many(Vertices,V2),Many(Vertices,V2)],[Many(Vertices,V4)],[2,0,1],
            [new(0,3,7)],[4,5],new([..Enumerable.Range(1,Vertices*8).Select(Index=>(ushort)Index)],Weights),
            [new("Morph",[],Many(Vertices,V3),Many(Vertices,V3),Many(Vertices,V3),Next(),[new(Next(),Many(Vertices,V3),Many(Vertices,V3),Many(Vertices,V3))]),new("Sparse",[2,1],Many(2,V3),[],[],Next(),[])],
            [new("Custom",2,Many(Vertices*2,Next))],new(V3(),V3())),
            ModelArtifactCodec.WriteMesh,ModelArtifactCodec.ReadMesh);
        Check(new ModelData("Model",[new("Root",-1,Pose(),0,[0,-1],0,11),new("Child",0,Pose(),-1,[],-1,12)],[Reference("mesh")],[Reference("material")],[Reference("skeleton")],
            [new("Skin",0,[3,4],[M(),M()],M())],[new(0,1,[new(HumanoidBone.Hips,6)],[Q(),Q()],Next(),"Source")],[new("Block",[1,2,3])],new(-1,(Int128)1<<100,3)),
            ModelArtifactCodec.WriteModel,ModelArtifactCodec.ReadModel);
        Check(new ModelSkeletonData("Skeleton",["Root","腕"],[-1,0],[Pose(),Pose()],[8,9],M()),ModelArtifactCodec.WriteSkeleton,ModelArtifactCodec.ReadSkeleton);
        Check(new ModelAnimationClipData("Clip",Next(),Next(),Next(),13,[new("Root",1,Keys(V3),Keys(Q),Keys(V3)),new("Bare",2,null,null,null)],[new(3,4,Keys(Next))],
            [new("Curve",Keys(Next))],[new(Next(),"Event","中身")],new(5,Keys(V3),Keys(Q))),ModelArtifactCodec.WriteClip,ModelArtifactCodec.ReadClip);
        Check(new ModelLicenseData("Kind",true,"Credit","https://example.invalid/",["A","B"]),ModelArtifactCodec.WriteLicense,ModelArtifactCodec.ReadLicense);

        static void Check<T>(T Value,Func<T,byte[]> Write,Reader<T> Read){
            var Bytes=Write(Value);
            Assert.Equal(Bytes,Write(Read(Bytes)));
            const int Header=12;
            for(var Length=Header;Length<Bytes.Length;Length++){
                var Short=Bytes[..Length];
                BinaryPrimitives.WriteInt32LittleEndian(Short.AsSpan(8),Length-Header);
                Assert.Throws<InvalidDataException>(()=>{Read(Short);});
            }
        }
    }
    private delegate T Reader<T>(ReadOnlySpan<byte> Bytes);

    /// <summary>並びは数個ずつまとめて調べる。まとまりの途中と、余りの両方で見つけること。</summary>
    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.NegativeInfinity)]
    [InlineData(-0f)]
    public void ArraysRejectNoncanonicalFloatsAtEveryPosition(float Bad){
        ImmutableArray<float> Times=[1,2,3,4,5,6,7];
        var Bytes=ModelArtifactCodec.WriteClip(new("Idle",0,0,60,0,[],[],[new("Curve",new(Times,Times,ModelInterpolation.Linear,[],[]))],[],null));
        var First=new byte[8];
        BinaryPrimitives.WriteSingleLittleEndian(First,1);
        BinaryPrimitives.WriteSingleLittleEndian(First.AsSpan(4),2);
        var Start=Bytes.AsSpan().LastIndexOf(First);
        for(var Index=0;Index<Times.Length;Index++){
            var Changed=Bytes.ToArray();
            BinaryPrimitives.WriteSingleLittleEndian(Changed.AsSpan(Start+Index*sizeof(float)),Bad);
            Assert.Throws<InvalidDataException>(()=>ModelArtifactCodec.ReadClip(Changed));
        }
    }

    /// <summary>中身より多い個数が書いてあっても、その個数の配列を作る前に断る。</summary>
    [Fact]
    public void ImpossibleItemCountsAreRejectedBeforeAllocating(){
        var Small=ModelArtifactCodec.WriteSkeleton(new("A",["R"],[-1],[new(default,Quaternion.Identity,Vector3.One)],[0],Matrix4x4.Identity));
        // ヘッダー、存在の印、JointFlags、JointNames、Name、ParentIndices に続いて Rest の個数がある。
        const int Header=12,RestOffset=Header+1+(4+1)+(4+1+4+1)+(1+4+1)+(4+4),Claimed=1_000_000;
        Assert.Equal(1,BinaryPrimitives.ReadInt32LittleEndian(Small.AsSpan(RestOffset)));
        var Bytes=new byte[RestOffset+4+Claimed];
        Small.AsSpan(0,RestOffset).CopyTo(Bytes);
        BinaryPrimitives.WriteInt32LittleEndian(Bytes.AsSpan(8),Bytes.Length-Header);
        BinaryPrimitives.WriteInt32LittleEndian(Bytes.AsSpan(RestOffset),Claimed);
        var Before=GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<InvalidDataException>(()=>{ModelArtifactCodec.ReadSkeleton(Bytes);});
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread()-Before,0,Claimed);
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
