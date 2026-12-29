using AIGameEngine.Rendering.Backend;
using static AIGameEngine.Rendering.Pipeline.StageGpuLayouts;
using AIGameEngine.Rendering.Pipeline;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AIGameEngine.Contracts;
using AIGameEngine.Rendering;
using System.Runtime.CompilerServices;
using AIGameEngine.ShaderArtifacts;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D_PRIMITIVE_TOPOLOGY;
using static TerraFX.Interop.DirectX.D3D_ROOT_SIGNATURE_VERSION;
using static TerraFX.Interop.DirectX.D3D12_COMMAND_LIST_TYPE;
using static TerraFX.Interop.DirectX.D3D12_COMPARISON_FUNC;
using static TerraFX.Interop.DirectX.D3D12_CULL_MODE;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_RANGE_TYPE;
using static TerraFX.Interop.DirectX.D3D12_FENCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_FILTER;
using static TerraFX.Interop.DirectX.D3D12_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_INPUT_CLASSIFICATION;
using static TerraFX.Interop.DirectX.D3D12_PRIMITIVE_TOPOLOGY_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D12_ROOT_PARAMETER_TYPE;
using static TerraFX.Interop.DirectX.D3D12_ROOT_SIGNATURE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_SHADER_VISIBILITY;
using static TerraFX.Interop.DirectX.D3D12_SRV_DIMENSION;
using static TerraFX.Interop.DirectX.D3D12_STATIC_BORDER_COLOR;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_ADDRESS_MODE;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_COPY_TYPE;
using static TerraFX.Interop.DirectX.DirectX;
using static TerraFX.Interop.DirectX.DXGI;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;
using static TerraFX.Interop.DirectX.DXGI_SWAP_EFFECT;
using static TerraFX.Interop.Windows.Windows;

namespace AIGameEngine.Graphics.D3D12;

public sealed unsafe partial class StageRenderer {
    /// <summary>
    /// 作成後にメッシュを1つ追加する（M0105）。ゲームでまだ使われていないアセットのEntityを新たに生成する場合に使う。
    /// バッファは個別のリソースなので、GPUが描画中のものには触れない。新しいメッシュインデックスを返す。
    /// スキニングメッシュ（M0107。レベル読み込み後に生成したキャラクター）もスキニングパスへ追加する。
    /// パレットリングが拡張され、処理中フレームがまだ読み取っている可能性があるため、その場合は一度GPUの完了を待つ。
    /// </summary>
    public int AddMesh(StageMeshCreateInfo Mesh){
        this.ThrowIfDisposed();
        if(Mesh.Positions.Count==0||Mesh.Positions.Count!=Mesh.Normals.Count
            ||Mesh.Positions.Count!=Mesh.Tangents.Count||Mesh.Positions.Count!=Mesh.Uvs.Count
            ||Mesh.Indices.Count==0){
            throw new ArgumentException("A mesh must have at least one vertex with matching Positions/Normals/Tangents/Uvs counts, and at least one index.",nameof(Mesh));
        }
        if(Mesh.Instancing is not null){
            StageMeshInstancing.Validate(Mesh);
        } else if(Mesh.Skin is not null){
            this.WaitForGpuIdle();
        }
        var Index=this.MeshCount;
        this.GrowMeshArrays(Index+1);
        this.MeshBoundsCentres[Index]=BoundsCentre(Mesh.Positions);
        (this.MeshBoundsMinimums[Index],this.MeshBoundsMaximums[Index])=Bounds(Mesh.Positions);
        this.CreateVertexBuffer(Index,Mesh.Positions,Mesh.Normals,Mesh.Tangents,Mesh.Uvs);
        this.CreateIndexBuffer(Index,Mesh.Indices);
        this.SetVertexExtras(Index,Mesh);
        this.SetVirtualGeometryMesh(Index,Mesh.VirtualGeometry);
        if(Mesh.Instancing is not null){
            this.AddInstancing(Index,Mesh);
        } else if(Mesh.Skin is{ }Skin){
            // すべてのパスでスキニング済みコピーを描画する。頂点バッファには、スキニング元のレスト姿勢を保持する。
            this.VertexBufferViews[Index]=this.Skinning!.AddMesh(Index,this.VertexBuffers[Index],(uint)Mesh.Positions.Count,(uint)sizeof(Vertex),Skin.JointCount,Skin.JointIndices,Skin.Weights);
        }
        // M0110：スキニングメッシュは頂点が毎フレーム動くため、レスト姿勢の距離場では誤りになる。Unrealでもスキニングメッシュは対象外。
        this.GlobalDistanceField!.SetMesh(Index,Mesh.Skin is null&&Mesh.Instancing is null?Mesh.DistanceField:null);
        this.MeshCount=Index+1;
        return Index;
    }

    /// <summary>
    /// メッシュ <paramref name="MeshIndex"/> の頂点と索引を差し替える（M0134、地形のマスの入れ替え）。GPU を待たない: 新しいバッファを作り、古いバッファは
    /// それを使ったかもしれないフレームが終わってから解放する。スキニング・仮想ジオメトリのメッシュは差し替えられない。距離場は外す。
    /// </summary>
    public void ReplaceMesh(int MeshIndex,StageMeshCreateInfo Mesh){
        this.ThrowIfDisposed();
        ArgumentOutOfRangeException.ThrowIfNegative(MeshIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(MeshIndex,this.MeshCount);
        if(Mesh.Positions.Count==0||Mesh.Positions.Count!=Mesh.Normals.Count
            ||Mesh.Positions.Count!=Mesh.Tangents.Count||Mesh.Positions.Count!=Mesh.Uvs.Count
            ||Mesh.Indices.Count==0){
            throw new ArgumentException("A mesh must have at least one vertex with matching Positions/Normals/Tangents/Uvs counts, and at least one index.",nameof(Mesh));
        }
        if(Mesh.Skin is not null||Mesh.VirtualGeometry is not null||Mesh.Instancing is not null
            ||this.Skinning!.IsSkinned(MeshIndex)||this.MeshHasVirtualGeometry(MeshIndex)||this.Instancing!.IsInstanced(MeshIndex)){
            throw new InvalidOperationException("Skinned, virtual geometry and instanced meshes cannot be replaced.");
        }
        var OldVertices=this.VertexBuffers[MeshIndex];
        var OldIndices=this.IndexBuffers[MeshIndex];
        this.MeshBoundsCentres[MeshIndex]=BoundsCentre(Mesh.Positions);
        (this.MeshBoundsMinimums[MeshIndex],this.MeshBoundsMaximums[MeshIndex])=Bounds(Mesh.Positions);
        this.CreateVertexBuffer(MeshIndex,Mesh.Positions,Mesh.Normals,Mesh.Tangents,Mesh.Uvs);
        this.CreateIndexBuffer(MeshIndex,Mesh.Indices);
        this.SetVertexExtras(MeshIndex,Mesh);
        this.Retire(OldVertices);
        this.Retire(OldIndices);
        this.DynamicMeshes!.Remove(MeshIndex,Resource=>this.Retire((void*)Resource));
        this.GlobalDistanceField!.SetMesh(MeshIndex,Mesh.DistanceField);
    }

    /// <summary>まとめて描くメッシュにする。索引を全員分に替え、頂点は GPU が書き出したものを描く。最初は 0 人。</summary>
    private void AddInstancing(int Index,in StageMeshCreateInfo Mesh){
        this.VertexBufferViews[Index]=this.Instancing!.AddMesh(Index,Mesh,this.VertexBuffers[Index],(uint)sizeof(Vertex));
        // 作ったばかりの 1 人分の索引は、まだどのフレームも使っていない。写す予定は StaticBuffers が持つ。
        _=this.IndexBuffers[Index]->Release();
        this.IndexBuffers[Index]=null;
        this.CreateIndexBuffer(Index,StageMeshInstancing.RepeatIndices(Mesh.Indices,Mesh.Positions.Count,Mesh.Instancing!.MaximumInstances));
        this.IndexCounts[Index]=0;
    }

    /// <summary>まとめて描くメッシュの、次のフレームからの置き方。</summary>
    public void SetMeshInstances(int MeshIndex,ReadOnlySpan<StageMeshInstance>Instances,ReadOnlySpan<StageMeshPiece>Pieces){
        this.ThrowIfDisposed();
        var (IndexCount,Minimum,Maximum)=this.Instancing!.SetInstances(MeshIndex,Instances,Pieces);
        this.IndexCounts[MeshIndex]=IndexCount;
        this.MeshBoundsMinimums[MeshIndex]=Minimum;
        this.MeshBoundsMaximums[MeshIndex]=Maximum;
        this.MeshBoundsCentres[MeshIndex]=(Minimum+Maximum)*0.5f;
    }

    private void GrowMeshArrays(int Required){
        if(this.VertexBuffers.Length>=Required){ return; }
        var Length=Math.Max(Required,Math.Max(16,this.VertexBuffers.Length*2));
        var VertexBuffers=new ID3D12Resource*[Length];
        var IndexBuffers=new ID3D12Resource*[Length];
        var VertexBufferViews=new D3D12_VERTEX_BUFFER_VIEW[Length];
        var IndexBufferViews=new D3D12_INDEX_BUFFER_VIEW[Length];
        var IndexCounts=new uint[Length];
        var MeshBoundsCentres=new Vector3[Length];
        var MeshBoundsMinimums=new Vector3[Length];
        var MeshBoundsMaximums=new Vector3[Length];
        for(var I=0;I<this.MeshCount;I++){
            VertexBuffers[I]=this.VertexBuffers[I];
            IndexBuffers[I]=this.IndexBuffers[I];
            VertexBufferViews[I]=this.VertexBufferViews[I];
            IndexBufferViews[I]=this.IndexBufferViews[I];
            IndexCounts[I]=this.IndexCounts[I];
            MeshBoundsCentres[I]=this.MeshBoundsCentres[I];
            MeshBoundsMinimums[I]=this.MeshBoundsMinimums[I];
            MeshBoundsMaximums[I]=this.MeshBoundsMaximums[I];
        }
        this.VertexBuffers=VertexBuffers;
        this.IndexBuffers=IndexBuffers;
        this.VertexBufferViews=VertexBufferViews;
        this.IndexBufferViews=IndexBufferViews;
        this.IndexCounts=IndexCounts;
        this.MeshBoundsCentres=MeshBoundsCentres;
        this.MeshBoundsMinimums=MeshBoundsMinimums;
        this.MeshBoundsMaximums=MeshBoundsMaximums;
    }

    private void CreateMeshBuffers(IReadOnlyList<StageMeshCreateInfo>Meshes){
        this.MeshCount=Meshes.Count;
        this.VertexBuffers=new ID3D12Resource*[this.MeshCount];
        this.VertexBufferViews=new D3D12_VERTEX_BUFFER_VIEW[this.MeshCount];
        this.IndexBuffers=new ID3D12Resource*[this.MeshCount];
        this.IndexBufferViews=new D3D12_INDEX_BUFFER_VIEW[this.MeshCount];
        this.IndexCounts=new uint[this.MeshCount];

        this.MeshBoundsCentres=new Vector3[this.MeshCount];
        this.MeshBoundsMinimums=new Vector3[this.MeshCount];
        this.MeshBoundsMaximums=new Vector3[this.MeshCount];
        for(var I=0;I< this.MeshCount;I++){
            StageMeshCreateInfo Mesh=Meshes[I];
            this.MeshBoundsCentres[I]=BoundsCentre(Mesh.Positions);
            (this.MeshBoundsMinimums[I],this.MeshBoundsMaximums[I])=Bounds(Mesh.Positions);
            this.CreateVertexBuffer(I,Mesh.Positions,Mesh.Normals,Mesh.Tangents,Mesh.Uvs);
            this.CreateIndexBuffer(I,Mesh.Indices);
            this.SetVertexExtras(I,Mesh);
            this.SetVirtualGeometryMesh(I,Mesh.VirtualGeometry);
            if(Mesh.Instancing is not null){
                this.AddInstancing(I,Mesh);
            } else if(Mesh.Skin is{ }Skin){
                // すべてのパスでスキニング済みコピーを描画する。頂点バッファには、スキニング元のレスト姿勢を保持する。
                this.VertexBufferViews[I]=this.Skinning!.AddMesh(I,this.VertexBuffers[I],(uint)Mesh.Positions.Count,(uint)sizeof(Vertex),Skin.JointCount,Skin.JointIndices,Skin.Weights);
            }
            this.GlobalDistanceField!.SetMesh(I,Mesh.Skin is null&&Mesh.Instancing is null?Mesh.DistanceField:null);
        }
    }

    /// <summary>メッシュの軸平行境界（M0111では、サーフェスキャッシュカードを囲むボックス）。</summary>
    private static (Vector3 Minimum,Vector3 Maximum)Bounds(IReadOnlyList<Vector3>Positions){
        if(Positions.Count==0){ return (Vector3.Zero,Vector3.Zero); }
        var Minimum=Positions[0];
        var Maximum=Positions[0];
        for(var I=1;I<Positions.Count;I++){
            Minimum=Vector3.Min(Minimum,Positions[I]);
            Maximum=Vector3.Max(Maximum,Positions[I]);
        }
        return (Minimum,Maximum);
    }

    /// <summary>メッシュの軸平行境界の中心（スキニングメッシュの場合はレスト姿勢での中心）。</summary>
    private static Vector3 BoundsCentre(IReadOnlyList<Vector3>Positions){
        if(Positions.Count==0){ return Vector3.Zero; }
        var Minimum=Positions[0];
        var Maximum=Positions[0];
        for(var I=1;I<Positions.Count;I++){
            Minimum=Vector3.Min(Minimum,Positions[I]);
            Maximum=Vector3.Max(Maximum,Positions[I]);
        }
        return (Minimum+Maximum)*0.5f;
    }

    private void CreateVertexBuffer(int MeshIndex,IReadOnlyList<Vector3>Positions,IReadOnlyList<Vector3>Normals,IReadOnlyList<Vector4>Tangents,IReadOnlyList<Vector2>Uvs){
        var VertexCount=Positions.Count;
        Vertex[]Vertices=new Vertex[VertexCount];
        for(var I=0;I<VertexCount;I++){
            Vertices[I]=new Vertex { Position=Positions[I],Normal=Normals[I],Tangent=Tangents[I],Uv=Uvs[I]};
        }

        var BufferSize=(uint)(sizeof(Vertex)*VertexCount);
        var VertexBuffer=this.StaticBuffers!.Create<Vertex>(Vertices,"creating a stage vertex buffer");

        this.VertexBuffers[MeshIndex]=VertexBuffer;
        this.VertexBufferViews[MeshIndex]=new D3D12_VERTEX_BUFFER_VIEW {
                                                                           BufferLocation=VertexBuffer->GetGPUVirtualAddress(),
                                                                           StrideInBytes=(uint)sizeof(Vertex),
                                                                           SizeInBytes=BufferSize,
                                                                       };
    }

    private void CreateIndexBuffer(int MeshIndex,IReadOnlyList<uint>Indices){
        var IndexCount=Indices.Count;
        var IndexArray=Indices as uint[]??[.. Indices];
        var BufferSize=(uint)(sizeof(uint)*IndexCount);
        var IndexBuffer=this.StaticBuffers!.Create<uint>(IndexArray,"creating a stage index buffer");

        this.IndexBuffers[MeshIndex]=IndexBuffer;
        this.IndexCounts[MeshIndex]=(uint)IndexCount;
        this.IndexBufferViews[MeshIndex]=new D3D12_INDEX_BUFFER_VIEW {
                                                                         BufferLocation=IndexBuffer->GetGPUVirtualAddress(),
                                                                         SizeInBytes=BufferSize,
                                                                         Format=DXGI_FORMAT_R32_UINT,
                                                                     };
    }

    private void CreateMaterialResources(IReadOnlyList<StageMaterialCreateInfo>Materials){
        this.MaterialCount=Materials.Count;
        this.CreateMaterialStorage(this.MaterialCount+DynamicMaterialHeadroom);
        try {
            for(var I=0;I< this.MaterialCount;I++){
                this.SetUpMaterial(I,Materials[I]);
                this.SendTexturesWhenFull();
            }
        } catch {
            this.ReleaseOwnedMaterialTextures();
            throw;
        }
        this.WriteEnvironmentDescriptors();
    }

    /// <summary>
    /// 作成後にマテリアルを1つ追加する（M0105）。GPU は待たない。テクスチャは次のフレームの最初に送る（M0129 単位 5）。
    /// 新しいマテリアルインデックスを返す。材質の数に上限は無く、足りなければ材質の表と記述子の置き場を広げる（M0129 単位 4）。
    /// 広げる前のものは、それを使ったかもしれないフレームが済んでから放す。
    /// </summary>
    public int AddMaterial(StageMaterialCreateInfo Material){
        this.ThrowIfDisposed();
        var Index=this.MaterialCount;
        this.EnsureMaterialCapacity(Index+1);
        var OwnedBefore=this.OwnedMaterialTextures.Count;
        var ViewsBefore=this.MaterialTextureViews.Count;
        var UploadsBefore=this.PendingTextureUploads.Count;
        try {
            this.SetUpMaterial(Index,Material);
        } catch {
            this.CancelPendingTextureUploads(UploadsBefore);
            for(var I=this.OwnedMaterialTextures.Count-1;I>=OwnedBefore;I--){
                var Pointer=this.OwnedMaterialTextures[I];
                this.ResidentTextures.Remove(this.OwnedTextureHashes[Pointer]);
                this.OwnedTextureHashes.Remove(Pointer);
                _=((ID3D12Resource*)Pointer)->Release();
                this.OwnedMaterialTextures.RemoveAt(I);
            }
            this.TruncateMaterialTextureViews(ViewsBefore);
            throw;
        }
        this.MaterialCount=Index+1;
        this.SendTexturesWhenFull();
        return Index;
    }

    private readonly Dictionary<nint,(Hash256 Hash,RenderTextureColorSpace ColorSpace)>OwnedTextureHashes=[];

    /// <summary>マテリアル1つ分のマテリアル単位状態を埋め、常駐テクスチャを共有してアップロードし、4つのテクスチャの番号を決める。</summary>
    private void SetUpMaterial(int I,StageMaterialCreateInfo Material){
        this.MaterialBaseColorFactors[I]=Material.BaseColorFactor;
        this.MaterialRoughnessFactors[I]=Material.RoughnessFactor;
        this.MaterialMetallicFactors[I]=Material.MetallicFactor;
        this.MaterialWorldGrids[I]=Material.WorldGrid;
        this.SetUpSurface(I,Material.Surface);
        this.MaterialWorldGridAnchors[I]=Vector3.Zero;
        this.MaterialEmissiveNits[I]=Material.EmissiveNits!=Vector3.Zero
            ?Material.EmissiveNits
            :Material.EmissiveFactor*GltfImportEmissiveDefaultNits;

        // スロット0（ベースカラー）と3（発光）はsRGB色。1（法線）と2（metallic-roughness）はリニアデータ。
        // ミップの平均方法も色空間で決まる（M0110）。
        // 見え方は材質のどの欄で使うかで決まる。基本色と発光は sRGB、法線と metallic・粗さはそのままの値。
        this.MaterialTextureIndices[I]=new StageUInt4 {
            X=this.GetOrAddMaterialTextureView((nint)GetOrCreateTexture(Material.BaseColorTexture??RenderMaterialDefaults.White,RenderTextureColorSpace.Srgb),Srgb:true),
            Y=this.GetOrAddMaterialTextureView((nint)GetOrCreateTexture(Material.NormalTexture??RenderMaterialDefaults.FlatNormal,RenderTextureColorSpace.Linear),Srgb:false),
            Z=this.GetOrAddMaterialTextureView((nint)GetOrCreateTexture(Material.MetallicRoughnessTexture??RenderMaterialDefaults.White,RenderTextureColorSpace.Linear),Srgb:false),
            W=this.GetOrAddMaterialTextureView((nint)GetOrCreateTexture(Material.EmissiveTexture??RenderMaterialDefaults.White,RenderTextureColorSpace.Srgb),Srgb:true),
        };

        ID3D12Resource*GetOrCreateTexture(RenderTextureResource Texture,RenderTextureColorSpace ColorSpace)=>this.GetOrCreateMaterialTexture(Texture,ColorSpace);
    }
    /// <summary>常駐のテクスチャを中身のハッシュと色空間で共有して返す。無ければミップを作って送る（次のフレームの最初）。</summary>
    private ID3D12Resource*GetOrCreateMaterialTexture(RenderTextureResource Texture,RenderTextureColorSpace ColorSpace){
        ColorSpace=Texture.PreparedColorSpace??ColorSpace;
        var Key=(Texture.ContentHash,ColorSpace);
        if(this.ResidentTextures.TryGetValue(Key,out nint Existing)){
            return(ID3D12Resource*)Existing;
        }
        var Chain=Texture.PreparedMipChain??RenderTextureMipChain.Build(Texture,ColorSpace);
        var LevelCount=MaterialMipLevelLimitForTesting>0?Math.Min(MaterialMipLevelLimitForTesting,Chain.Levels.Count):Chain.Levels.Count;
        ID3D12Resource*Created=this.CreateTextureResource(Chain.Levels,LevelCount,Texture.IsRenderTarget);
        this.ResidentTextures.Add(Key,(nint)Created);
        this.OwnedMaterialTextures.Add((nint)Created);
        this.OwnedTextureHashes[(nint)Created]=Key;
        Texture.ReleasePixels();
        return Created;
    }

    /// <summary>
    /// マテリアルテクスチャのテスト用ミップレベル上限（M0110）。同じテクスチャをミップなし（1）とあり（0 = 全レベル）で描画し、
    /// 差を測定する。製品コードでは設定しない。GPUテストは一度に1つずつ実行する。
    /// </summary>
    internal static int MaterialMipLevelLimitForTesting { get;set; }
    private void ReleaseOwnedMaterialTextures(){
        foreach(var Pointer in this.OwnedMaterialTextures){
            _=((ID3D12Resource*)Pointer)->Release();
        }
        this.OwnedMaterialTextures.Clear();
        this.OwnedTextureHashes.Clear();
        this.ResidentTextures.Clear();
        this.MaterialTextureViews.Clear();
        this.MaterialTextureViewIndices.Clear();
    }

    /// <summary>検証済みの正規RGBA8テクスチャ1枚を、単一レベルでアップロードする（スクリーンレイヤー用）。デコード／フォールバック方針はL0より上位で扱う。</summary>
    private ID3D12Resource*CreateTextureResource(RenderTextureResource Texture){
        return this.CreateTextureResource(RenderTextureMipChain.TopLevelOnly(Texture).Levels,1);
    }
    /// <summary>
    /// テクスチャの先頭<paramref name="LevelCount"/>レベルを一時の置き場へ書き、次のフレームの最初に1回のコピーで送る（M0110、M0129 単位 5）。
    /// GPU は待たない。テクスチャは送り終えるまで写し先の状態で、送るのはどの描画よりも前。
    /// </summary>
    private ID3D12Resource*CreateTextureResource(IReadOnlyList<RenderTextureMipLevel>Levels,int LevelCount,bool RenderTarget=false){
        var Base=Levels[0];
        D3D12_RESOURCE_DESC TextureDesc=D3D12_RESOURCE_DESC.Tex2D(
            Base.IsHalf?DXGI_FORMAT_R16G16B16A16_FLOAT:MaterialTextureResourceFormat,(uint)Base.Width,(uint)Base.Height,mipLevels:(ushort)LevelCount);
        if(RenderTarget){ TextureDesc.Flags|=D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET; }

        D3D12_HEAP_PROPERTIES DefaultHeapProps=new(D3D12_HEAP_TYPE_DEFAULT);
        ID3D12Resource*GpuTexture;
        D3D12Diagnostics.EnsureSuccess(this.Device!.Device->CreateCommittedResource(&DefaultHeapProps,D3D12_HEAP_FLAG_NONE,&TextureDesc,D3D12_RESOURCE_STATE_COPY_DEST,pOptimizedClearValue:null,__uuidof<ID3D12Resource>(),(void**)&GpuTexture),
            "ID3D12Device::CreateCommittedResource","creating a material texture");

        var Footprints=new D3D12_PLACED_SUBRESOURCE_FOOTPRINT[LevelCount];
        ulong TotalBytes;
        fixed(D3D12_PLACED_SUBRESOURCE_FOOTPRINT*PFootprints=Footprints){
            this.Device.Device->GetCopyableFootprints(&TextureDesc,0,(uint)LevelCount,0,PFootprints,null,null,&TotalBytes);
        }

        D3D12_HEAP_PROPERTIES UploadHeapProps=new(D3D12_HEAP_TYPE_UPLOAD);
        D3D12_RESOURCE_DESC StagingDesc=D3D12_RESOURCE_DESC.Buffer(TotalBytes);

        ID3D12Resource*Staging=null;
        try {
            D3D12Diagnostics.EnsureSuccess(this.Device.Device->CreateCommittedResource(&UploadHeapProps,D3D12_HEAP_FLAG_NONE,&StagingDesc,D3D12_RESOURCE_STATE_GENERIC_READ,pOptimizedClearValue:null,__uuidof<ID3D12Resource>(),(void**)&Staging),
                "ID3D12Device::CreateCommittedResource","creating a material texture upload staging buffer");
            // GetCopyableFootprintsのRowPitchは256バイト境界。デコード済み画像は隙間なく
            // 配置される（stride = Width*1 画素のバイト数）。それが256の倍数でなければ行ピッチは一致
            // しないため、テクスチャの行ピッチを守るには一括CopyBlockではなく行ごとにコピーする。
            D3D12_RANGE NoRead=new();
            byte*Mapped;
            D3D12Diagnostics.EnsureSuccess(Staging->Map(0,&NoRead,(void**)&Mapped),"ID3D12Resource::Map","mapping a material texture upload staging buffer");
            for(var Level=0;Level<LevelCount;Level++){
                var Source=Levels[Level];
                var SrcRowPitch=(uint)(Source.Width*Source.BytesPerPixel);
                var DstRowPitch=Footprints[Level].Footprint.RowPitch;
                var Destination=Mapped+Footprints[Level].Offset;
                fixed(byte*PSrc=Source.Pixels){
                    for(uint Y=0;Y<(uint)Source.Height;Y++){
                        Unsafe.CopyBlock(Destination+(Y*DstRowPitch),PSrc+(Y*SrcRowPitch),SrcRowPitch);
                    }
                }
            }
            Staging->Unmap(0,null);
            this.PendingTextureUploads.Add(new PendingTextureUpload((nint)GpuTexture,(nint)Staging,Footprints,TotalBytes));
        } catch {
            if(Staging!=null){ _=Staging->Release(); }
            _=GpuTexture->Release();
            throw;
        }
        return GpuTexture;
    }

    private void CreateObjectMappings(IReadOnlyList<StageObjectCreateInfo>Objects){
        this.ObjectCount=Objects.Count;
        this.ObjectCapacity=this.ObjectCount+DynamicObjectHeadroom;
        this.ObjectMeshIndices=new int[this.ObjectCapacity];
        this.ObjectMaterialIndices=new int[this.ObjectCapacity];
        this.ObjectTransforms=new Matrix4x4[this.ObjectCapacity];
        this.ObjectSelectionWeights=new float[this.ObjectCapacity];
        this.ObjectActive=new bool[this.ObjectCapacity];
        this.ObjectHiddenFromView=new bool[this.ObjectCapacity];
        this.ObjectNoShadow=new bool[this.ObjectCapacity];
        this.ObjectNoIndirectLight=new bool[this.ObjectCapacity];
        this.ObjectInScene=new bool[this.ObjectCapacity];
        this.ObjectEmissiveScales=new float[this.ObjectCapacity];
        Array.Fill(this.ObjectEmissiveScales,1f);

        for(var I=0;I< this.ObjectCount;I++){
            this.ObjectMeshIndices[I]=Objects[I].MeshIndex;
            this.ObjectMaterialIndices[I]=Objects[I].MaterialIndex;
            this.ObjectTransforms[I]=Matrix4x4.Identity;
            this.ObjectActive[I]=!Objects[I].Removed;
            this.ObjectInScene[I]=!Objects[I].Removed&&!this.BlendsWithScene(I);
            if(Objects[I].Removed){ this.FreeObjectSlots.Add(I); }
        }
    }

    /// <summary>物体をもう 1 つ置けるようにする。足りなければ倍に広げ、物体の表も作り直す。古い表は、それを読んだかもしれないフレームが済んでから放す。</summary>
    private void EnsureObjectCapacity(int Count){
        if(Count<=this.ObjectCapacity){ return; }
        var Before=this.ObjectCapacity;
        var Capacity=Math.Max(Count,Before*2);
        Array.Resize(ref this.ObjectMeshIndices,Capacity);
        Array.Resize(ref this.ObjectMaterialIndices,Capacity);
        Array.Resize(ref this.ObjectTransforms,Capacity);
        Array.Resize(ref this.ObjectSelectionWeights,Capacity);
        Array.Resize(ref this.ObjectActive,Capacity);
        Array.Resize(ref this.ObjectHiddenFromView,Capacity);
        Array.Resize(ref this.ObjectNoShadow,Capacity);
        Array.Resize(ref this.ObjectNoIndirectLight,Capacity);
        Array.Resize(ref this.ObjectInScene,Capacity);
        Array.Resize(ref this.ObjectEmissiveScales,Capacity);
        Array.Fill(this.ObjectEmissiveScales,1f,Before,Capacity-Before);
        this.ObjectCapacity=Capacity;
        this.GrowInstanceTable();
    }

    /// <summary>
    /// 作成後に描画オブジェクトを1つ追加する（M0105）。ゲーム実行中にEntityを生成する場合に使う。
    /// 削除済みオブジェクトのスロットがあれば再利用する。オブジェクトの数に上限は無く、足りなければ物体の表を広げる。
    /// オブジェクトは原点から開始するため、他のオブジェクトと同様に毎フレーム変換を設定する。現在のフレームの定数だけを書き込むため、
    /// 処理中のフレームは既に渡された値で描画を続ける。
    /// </summary>
    public int AddObject(int MeshIndex,int MaterialIndex){
        this.ThrowIfDisposed();
        ArgumentOutOfRangeException.ThrowIfNegative(MeshIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(MeshIndex,this.MeshCount);
        ArgumentOutOfRangeException.ThrowIfNegative(MaterialIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(MaterialIndex,this.MaterialCount);
        int Index;
        if(this.FreeObjectSlots.Count>0){
            Index=this.FreeObjectSlots[^1];
            this.FreeObjectSlots.RemoveAt(this.FreeObjectSlots.Count-1);
        } else {
            this.EnsureObjectCapacity(this.ObjectCount+1);
            Index=this.ObjectCount++;
        }
        this.ObjectMeshIndices[Index]=MeshIndex;
        this.ObjectMaterialIndices[Index]=MaterialIndex;
        this.ObjectTransforms[Index]=Matrix4x4.Identity;
        this.ObjectSelectionWeights[Index]=0f;
        this.ObjectActive[Index]=true;
        this.ObjectHiddenFromView[Index]=false;
        this.ObjectNoShadow[Index]=false;
        this.ObjectNoIndirectLight[Index]=false;
        this.RefreshObjectInScene(Index);
        this.ObjectEmissiveScales[Index]=1f;
        this.CameraPreviewDiagnosticsDirty=true;
        return Index;
    }

    /// <summary>
    /// オブジェクトの描画方法を選択する（M0107。UEのOwnerNoSee／OnlyOwnerSeeおよびCastShadowに相当）。
    /// <paramref name="VisibleInView"/>がfalseならカメラパス（GIプローブおよびプレビューも含む）から省く。
    /// <paramref name="CastsShadow"/>がfalseならすべてのシャドウマップから省く。どちらもオブジェクト追加時の既定値はtrue。
    /// 両方falseなら完全に隠れ、間接光（Lumen）と距離場からも省く。<paramref name="AffectsIndirectLight"/>がfalseなら、映っていても間接光と距離場から省く。
    /// 設定した値は変更するまで有効であり、フレームごとの呼び出しは不要。
    /// </summary>
    public void SetObjectVisibility(int ObjectIndex,bool VisibleInView,bool CastsShadow,bool AffectsIndirectLight=true){
        this.ThrowIfDisposed();
        if((uint)ObjectIndex>=(uint)this.ObjectCount){
            throw new ArgumentOutOfRangeException(nameof(ObjectIndex));
        }
        this.ObjectHiddenFromView[ObjectIndex]=!VisibleInView;
        this.ObjectNoShadow[ObjectIndex]=!CastsShadow;
        this.ObjectNoIndirectLight[ObjectIndex]=!AffectsIndirectLight;
        this.RefreshObjectInScene(ObjectIndex);
    }

    /// <summary>
    /// オブジェクトのマテリアル発光（シェーダーが発光テクスチャと乗算する発光ニト）に<paramref name="Scale"/>を掛ける
    ///（ADR-0078/M0109）。物体の表の倍率として渡し、シェーダーが材質の発光に掛ける（ADR-0100 決定 2）。
    /// 1ならマテリアル本来の発光。変更されるまで値を維持する。
    /// </summary>
    public void SetObjectEmissiveScale(int ObjectIndex,float Scale){
        this.ThrowIfDisposed();
        if((uint)ObjectIndex>=(uint)this.ObjectCount){
            throw new ArgumentOutOfRangeException(nameof(ObjectIndex));
        }
        if(!float.IsFinite(Scale)||Scale<0f){
            throw new ArgumentOutOfRangeException(nameof(Scale),"Emissive scale must be finite and not negative.");
        }
        if(this.ObjectEmissiveScales[ObjectIndex]==Scale){ return; }
        this.ObjectEmissiveScales[ObjectIndex]=Scale;
    }

    /// <summary>オブジェクト1つの描画を停止する（M0105）。後続の<see cref="AddObject"/>でそのスロットを再利用する。削除済みのものを再度削除しても何もしない。</summary>
    public void RemoveObject(int ObjectIndex){
        this.ThrowIfDisposed();
        if((uint)ObjectIndex>=(uint)this.ObjectCount){
            throw new ArgumentOutOfRangeException(nameof(ObjectIndex));
        }
        if(!this.ObjectActive[ObjectIndex]){ return; }
        if(this.ObjectSelectionWeights[ObjectIndex]>0f){ this.SelectedObjectCount--; }
        this.ObjectSelectionWeights[ObjectIndex]=0f;
        this.ObjectActive[ObjectIndex]=false;
        this.ObjectInScene[ObjectIndex]=false;
        this.FreeObjectSlots.Add(ObjectIndex);
        this.CameraPreviewDiagnosticsDirty=true;
    }


    /// <summary>次フレーム以降、スキニングメッシュのスキンパレット（ジョイントごとに逆バインド×ジョイントモデル、行ベクトル規約）を設定する。</summary>
    /// <summary>次のフレームからの頂点。数は、作ったときの頂点の数と同じにする。<paramref name="Extras"/> は、空なら前のまま。距離場は元の形のままなので外す。</summary>
    /// <param name="Earlier">前のフレームの頂点の場所。渡すと、頂点の動きもぶれになる。</param>
    /// <param name="KeepsOrder">頂点の順が変わらない形か。真なら、前に渡された場所を前のフレームの場所として使う。</param>
    public void SetMeshVertices(int MeshIndex,ReadOnlySpan<StageDynamicVertex>Vertices,ReadOnlySpan<StageVertexExtra>Extras=default,ReadOnlySpan<Vector3>Earlier=default,bool KeepsOrder=false){
        this.ThrowIfDisposed();
        ArgumentOutOfRangeException.ThrowIfNegative(MeshIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(MeshIndex,this.MeshCount);
        if((uint)Vertices.Length*(uint)sizeof(Vertex)!=this.VertexBufferViews[MeshIndex].SizeInBytes){
            throw new ArgumentException($"Mesh {MeshIndex} has {this.VertexBufferViews[MeshIndex].SizeInBytes/(uint)sizeof(Vertex)} vertices, but {Vertices.Length} were given.",nameof(Vertices));
        }
        var WantedExtras=Vertices.Length;
        if(this.MorePieceMeshes.Contains(MeshIndex)){ WantedExtras*=2; }
        if(!Extras.IsEmpty&&Extras.Length!=WantedExtras){ throw new ArgumentException($"{Vertices.Length} vertices of this mesh need {WantedExtras} extras, not {Extras.Length}.",nameof(Extras)); }
        if(!Earlier.IsEmpty&&Earlier.Length!=Vertices.Length){ throw new ArgumentException($"{Vertices.Length} vertices need as many earlier positions, not {Earlier.Length}.",nameof(Earlier)); }
        if(this.MeshHasVirtualGeometry(MeshIndex)||this.Instancing!.IsInstanced(MeshIndex)){
            throw new InvalidOperationException("The vertices of virtual geometry and instanced meshes cannot be set.");
        }
        if(!this.DynamicMeshes!.IsDynamic(MeshIndex)){ this.GlobalDistanceField!.SetMesh(MeshIndex,null); }
        var (Minimum,Maximum)=this.DynamicMeshes.Set(MeshIndex,Vertices,Extras,Earlier,KeepsOrder);
        this.MeshBoundsMinimums[MeshIndex]=Minimum;
        this.MeshBoundsMaximums[MeshIndex]=Maximum;
        this.MeshBoundsCentres[MeshIndex]=(Minimum+Maximum)*0.5f;
    }

    public void SetSkinPalette(int MeshIndex,ReadOnlySpan<Matrix4x4>Palette){
        this.ThrowIfDisposed();
        this.Skinning!.SetPalette(MeshIndex,Palette);
    }

}
