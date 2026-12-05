using System.Collections.Immutable;
using AIGameEngine.Contracts;
namespace AIGameEngine.Engine.Content.Models;
public sealed class ModelAssetBundle:IDisposable,IAsyncDisposable{
    private readonly ModelArtifactReader Reader;
    private readonly RuntimeAssetStore?Store;
    private readonly Lazy<ShippingContentManifest>FullManifest;
    private readonly ImmutableArray<AssetArtifactReference>PortableReferences;
    private readonly List<IDisposable>Leases=[];
    private int Disposed;
    private ModelAssetBundle(ModelArtifactReader Reader,ModelContentIndex Index,Lazy<ShippingContentManifest>FullManifest,
        RuntimeAssetStore?Store,ImmutableArray<AssetArtifactReference>PortableReferences){
        this.Reader=Reader;this.Index=Index;this.FullManifest=FullManifest;this.Store=Store;this.PortableReferences=PortableReferences;
    }
    public ModelContentIndex Index{get;}
    public ShippingContentManifest Manifest=>this.FullManifest.Value;
    public ModelData Model{get;private set;}=null!;
    public ImmutableArray<ModelMeshData>Meshes{get;private set;}=[];
    public ImmutableArray<ModelSkeletonData>Skeletons{get;private set;}=[];
    public ImmutableArray<ModelAnimationClipData>Clips{get;private set;}=[];
    /// <summary>展開済みの配布コンテンツから、セッション内で検証済み索引を共有してモデルを開く。</summary>
    public sealed class PortableCatalog{
        internal readonly string Root;
        internal readonly Lazy<ModelContentIndex>Snapshot;
        public PortableCatalog(string ContentDirectory){
            this.Root=Path.GetFullPath(ContentDirectory);
            this.Snapshot=new(()=>ReadIndexAsync(this.Root,CancellationToken.None).GetAwaiter().GetResult());
        }
        public Task<ModelAssetBundle>OpenAsync(string SourceUri,CancellationToken CancellationToken=default)=>
            OpenCoreAsync(this.Root,SourceUri,Portable:true,CancellationToken,this);
    }
    public static Task<ModelAssetBundle>OpenAsync(string ContentDirectory,string SourceUri,CancellationToken CancellationToken=default)=>
        OpenCoreAsync(ContentDirectory,SourceUri,Portable:false,CancellationToken);
    /// <summary>簡易描画・衝突・アニメーションに必要なアーティファクトを読み、テクスチャなどは要求された時点で検証する。</summary>
    public static Task<ModelAssetBundle>OpenPortableAsync(string ContentDirectory,string SourceUri,CancellationToken CancellationToken=default)=>
        OpenCoreAsync(ContentDirectory,SourceUri,Portable:true,CancellationToken);
    private static async Task<ModelContentIndex>ReadIndexAsync(string Root,CancellationToken CancellationToken){
        var IndexPath=Path.Combine(Root,"content-index.json");
        if(new FileInfo(IndexPath).Length>16*1024*1024){throw new InvalidDataException("Model content index exceeds its bound.");}
        CancellationToken.ThrowIfCancellationRequested();
        byte[]IndexBytes;
        if(OperatingSystem.IsBrowser()){
            IndexBytes=File.ReadAllBytes(IndexPath);
        }else{
            IndexBytes=await File.ReadAllBytesAsync(IndexPath,CancellationToken).ConfigureAwait(false);
        }
        return ModelContentIndex.Read(IndexBytes);
    }
    private static async Task<ModelAssetBundle>OpenCoreAsync(string ContentDirectory,string SourceUri,bool Portable,
        CancellationToken CancellationToken,PortableCatalog?Catalog=null){
        var Root=Path.GetFullPath(ContentDirectory);
        CancellationToken.ThrowIfCancellationRequested();
        var Index=Catalog?.Snapshot.Value??await ReadIndexAsync(Root,CancellationToken).ConfigureAwait(false);
        CancellationToken.ThrowIfCancellationRequested();
        AssetArtifactReference ModelReference;
        try{ModelReference=Index.Resolve(SourceUri,ContentArtifactKind.Model);}catch(KeyNotFoundException Error){throw new FileNotFoundException("Published model was not found: "+SourceUri,SourceUri,Error);}
        var Reader=new ModelArtifactReader(new ContentAddressedStore(Root),Index);
        ModelAssetBundle Bundle;
        if(Portable){
            if(!Index.TryResolve(ModelReference,out var Address)){throw new InvalidDataException("Published model address is absent.");}
            var(_,Artifact)=await Reader.ReadVerifiedAsync(Address,CancellationToken).ConfigureAwait(false);
            if(Artifact.Kind!=ContentArtifactKind.Model||Artifact.ContentHash!=ModelReference.ContentHash){
                throw new InvalidDataException("Indexed model differs from the requested model.");
            }
            foreach(var Dependency in Artifact.Dependencies){
                if(!Index.TryResolve(Dependency,out _)){throw new InvalidDataException("Model dependency is absent from the published index.");}
            }
            var LazyManifest=new Lazy<ShippingContentManifest>(()=>ShippingContentManifestBuilder.BuildAsync(Reader,Index,[ModelReference]).AsTask().GetAwaiter().GetResult());
            Bundle=new ModelAssetBundle(Reader,Index,LazyManifest,null,Artifact.Dependencies);
            Bundle.Model=ModelArtifactCodec.ReadModel(Artifact.Payload.AsSpan());
        }else{
            var Manifest=await ShippingContentManifestBuilder.BuildAsync(Reader,Index,[ModelReference],CancellationToken).ConfigureAwait(false);
            var Store=new RuntimeAssetStore(Reader,Manifest,ModelRuntimeCodecs.Create());
            Bundle=new ModelAssetBundle(Reader,Index,new Lazy<ShippingContentManifest>(()=>Manifest),Store,default);
        }
        try{
            if(!Portable){Bundle.Model=await Bundle.RetainAsync<ModelData>(ModelReference,ContentArtifactKind.Model,ModelArtifactCodec.ReadModel,CancellationToken).ConfigureAwait(false);}
            var Meshes=ImmutableArray.CreateBuilder<ModelMeshData>();var Skeletons=ImmutableArray.CreateBuilder<ModelSkeletonData>();var Clips=ImmutableArray.CreateBuilder<ModelAnimationClipData>();
            foreach(var Mesh in Bundle.Model.Meshes){Meshes.Add(await Bundle.RetainAsync<ModelMeshData>(Mesh.ToReference(),ContentArtifactKind.Mesh,ModelArtifactCodec.ReadMesh,CancellationToken).ConfigureAwait(false));}
            foreach(var Skeleton in Bundle.Model.Skeletons){Skeletons.Add(await Bundle.RetainAsync<ModelSkeletonData>(Skeleton.ToReference(),ContentArtifactKind.Skeleton,ModelArtifactCodec.ReadSkeleton,CancellationToken).ConfigureAwait(false));}
            foreach(var Clip in Index.Entries.Where(Entry=>Entry.SourceUri==SourceUri&&Entry.Kind==ContentArtifactKind.AnimationClip)){
                Clips.Add(await Bundle.RetainAsync<ModelAnimationClipData>(Reference(Clip),ContentArtifactKind.AnimationClip,ModelArtifactCodec.ReadClip,CancellationToken).ConfigureAwait(false));
            }
            foreach(var Material in Bundle.Model.Materials){Bundle.ResolveAddress(Material.ToReference());}
            Bundle.Meshes=Meshes.ToImmutable();Bundle.Skeletons=Skeletons.ToImmutable();Bundle.Clips=ModelClipOrder.Apply(Bundle.Model,Clips.ToImmutable());
            return Bundle;
        }catch{await Bundle.DisposeAsync().ConfigureAwait(false);throw;}
    }
    public async ValueTask<ReadOnlyMemory<byte>>ReadEnvelopeAsync(ModelReference Reference,CancellationToken CancellationToken=default){
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this.Disposed)!=0,this);
        if(this.Store is null){
            var Exact=Reference.ToReference();
            var(PortableBytes,Artifact)=await this.Reader.ReadVerifiedAsync(this.ResolveAddress(Exact),CancellationToken).ConfigureAwait(false);
            if(Artifact.ContentHash!=Exact.ContentHash){throw new InvalidDataException("Model resource differs from its requested hash.");}
            ObjectDisposedException.ThrowIf(Volatile.Read(ref this.Disposed)!=0,this);
            return PortableBytes;
        }
        var Entry=this.RequireReference(Reference.ToReference());
        var Bytes=await this.Reader.ReadAsync(Entry.Address,CancellationToken).ConfigureAwait(false);
        if(!ManifestArtifactValidator.TryValidate(Bytes,Entry,out _,out var Error)){throw new InvalidDataException("Model resource differs from its shipping manifest: "+Error);}
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this.Disposed)!=0,this);
        return Bytes;
    }
    private ShippingContentManifestEntry RequireReference(AssetArtifactReference Reference){
        if(!this.Manifest.TryResolve(Reference.Key,out var Entry)||Entry is null||Entry.Reference!=Reference){throw new InvalidDataException("Model payload reference differs from its declared dependency closure.");}
        return Entry;
    }
    private Hash256 ResolveAddress(AssetArtifactReference Reference){
        if(!this.PortableReferences.IsDefault&&this.PortableReferences.Contains(Reference)&&this.Index.TryResolve(Reference,out var Address)){
            return Address;
        }else{
            return this.RequireReference(Reference).Address;
        }
    }
    private delegate T PayloadReader<T>(ReadOnlySpan<byte>Bytes);
    private async Task<T>RetainAsync<T>(AssetArtifactReference Reference,ContentArtifactKind Kind,PayloadReader<T>Decode,CancellationToken CancellationToken)where T:notnull{
        if(this.Store is null){
            var(_,Artifact)=await this.Reader.ReadVerifiedAsync(this.ResolveAddress(Reference),CancellationToken).ConfigureAwait(false);
            if(Artifact.Kind!=Kind||Artifact.ContentHash!=Reference.ContentHash){throw new InvalidDataException("Model dependency differs from its requested kind or hash.");}
            return Decode(Artifact.Payload.AsSpan());
        }
        this.RequireReference(Reference);
        var Handle=await this.Store.RetainAsync<T>(Reference.Key,CancellationToken).ConfigureAwait(false);this.Leases.Add(Handle);return Handle.Value;
    }
    private static AssetArtifactReference Reference(ModelContentEntry Entry){
        _=AssetUri.TryParse(Entry.Uri,out var Uri,out _);_=Hash256.TryParse(Entry.Hash,out var Hash);return new(Uri.Key,Hash);
    }
    public void Dispose()=>this.DisposeAsync().AsTask().GetAwaiter().GetResult();
    public async ValueTask DisposeAsync(){
        if(Interlocked.Exchange(ref this.Disposed,1)!=0){return;}
        foreach(var Lease in this.Leases.AsEnumerable().Reverse()){Lease.Dispose();}
        this.Leases.Clear();
        if(this.Store is not null){await this.Store.DisposeAsync().ConfigureAwait(false);}
    }
}
