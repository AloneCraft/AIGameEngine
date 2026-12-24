using System.Runtime.InteropServices;
using CSharpGameEngine.Content;
using CSharpGameEngine.Contracts;

public sealed class ContentAddressedStoreSpec {
    private static readonly AssetKey Key=new(AssetId.Parse("00000000-0000-5000-8000-000000000001"),null);
    private static byte[]Envelope(byte Value){
        var Hash=Hash256.Compute([Value]);
        return ContentArtifactCodec.Write(new(ContentArtifactKind.Audio,new("test","Assets/a.wav",Hash,"test",Hash),[],[Value,1,2,3,4,5,6,7]));
    }
    private static byte[]Whole(ReadOnlyMemory<byte>Bytes){
        Assert.True(MemoryMarshal.TryGetArray(Bytes,out var Part));
        return Part.Array!;
    }

    /// <summary>変わっていないファイルは、読み直しも検査のやり直しもしない。別の入口から開いても同じ。</summary>
    [Fact]
    public async Task UnchangedArtifactIsReadOnce(){
        var Root=Directory.CreateTempSubdirectory("aige-store-");
        try {
            var Published=await new ContentAddressedStore(Root.FullName).PublishAsync(Key,Envelope(1));
            var First=await new ContentAddressedStore(Root.FullName).ReadAsync(Published.Address);
            var Second=await new ContentAddressedStore(Root.FullName).ReadAsync(Published.Address);
            Assert.Same(Whole(First),Whole(Second));
        }finally{ Root.Delete(true); }
    }

    /// <summary>一度検査した後でも、ファイルが変わったら必ず見つける。</summary>
    [Fact]
    public async Task ArtifactChangedAfterReadingIsRejected(){
        var Root=Directory.CreateTempSubdirectory("aige-store-");
        try {
            var Store=new ContentAddressedStore(Root.FullName);
            var Published=await Store.PublishAsync(Key,Envelope(1));
            var Good=await Store.ReadAsync(Published.Address);
            var PathName=Directory.GetFiles(Root.FullName,"*.cgea",SearchOption.AllDirectories).Single();
            // 大きさは同じで、中身だけが違う。
            var Broken=Good.ToArray();
            Broken[^1]^=1;
            File.WriteAllBytes(PathName,Broken);
            File.SetLastWriteTimeUtc(PathName,DateTime.UtcNow.AddSeconds(5));
            await Assert.ThrowsAsync<InvalidDataException>(async()=>await Store.ReadAsync(Published.Address));
            File.WriteAllBytes(PathName,Good.ToArray());
            Assert.Equal(Good.ToArray(),(await Store.ReadAsync(Published.Address)).ToArray());
            File.Delete(PathName);
            await Assert.ThrowsAsync<FileNotFoundException>(async()=>await Store.ReadAsync(Published.Address));
            GC.KeepAlive(Whole(Good));
        }finally{ Root.Delete(true); }
    }

    /// <summary>同じ名前の別の中身を置いても、頼んだ中身として渡さない。</summary>
    [Fact]
    public async Task ArtifactUnderAnotherAddressIsRejected(){
        var Root=Directory.CreateTempSubdirectory("aige-store-");
        try {
            var Store=new ContentAddressedStore(Root.FullName);
            var (One,Two)=(await Store.PublishAsync(Key,Envelope(1)),await Store.PublishAsync(Key,Envelope(2)));
            _=await Store.ReadAsync(One.Address);
            _=await Store.ReadAsync(Two.Address);
            string PathOf(PublishedContentArtifact Item)=>Directory.GetFiles(Root.FullName,Item.Address+".cgea",SearchOption.AllDirectories).Single();
            File.Copy(PathOf(Two),PathOf(One),overwrite:true);
            await Assert.ThrowsAsync<InvalidDataException>(async()=>await Store.ReadAsync(One.Address));
        }finally{ Root.Delete(true); }
    }
}
