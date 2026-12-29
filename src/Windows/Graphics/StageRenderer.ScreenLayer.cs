using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D_PRIMITIVE_TOPOLOGY;
using static TerraFX.Interop.DirectX.D3D12_CULL_MODE;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_INPUT_CLASSIFICATION;
using static TerraFX.Interop.DirectX.D3D12_PRIMITIVE_TOPOLOGY_TYPE;
using static TerraFX.Interop.DirectX.D3D12_SRV_DIMENSION;
using static TerraFX.Interop.DirectX.DirectX;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;
using static TerraFX.Interop.Windows.Windows;

namespace CSharpGameEngine.Graphics.D3D12;

/// <summary>
/// スクリーンレイヤー（ADR-0078/M0104）：完成フレーム上に描画するゲームUI。トーンマッピングとオーバーレイの後、バックバッファへ直接描画するため、
/// 色はsRGB値としてそのまま書き込まれる。ランタイムは毎フレームレイヤーを設定する（<see cref="SetScreenLayer"/>）。設定されなかったフレームには何も描画しない。
/// テクスチャはコンテンツハッシュで常駐管理し、デバイス喪失後は記録済みレイヤーから再作成する。テクスチャはフレームを記録中でないときに作成し、
/// GPUのアイドルを待つ。フレーム用コマンドリストを共有しているためである。
/// </summary>
public sealed unsafe partial class StageRenderer {
    /// <summary>同時に常駐可能な画面テクスチャの最大種類数（フォントごとにアトラス1つ、画像ごとに1つ）。</summary>
    public const int MaxResidentScreenTextures=512;
    private const int ScreenVertexStride=32;
    private const int ScreenRootConstantCount=4;

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenVertexGpu {
        public float X;
        public float Y;
        public float U;
        public float V;
        public float R;
        public float G;
        public float B;
        public float A;
    }

    private byte[]ScreenVertexShaderBytecode=[];
    private byte[]ScreenPixelShaderBytecode=[];
    private ID3D12RootSignature*ScreenRootSignature;
    private ID3D12PipelineState*ScreenPipelineState;
    private ID3D12Resource*ScreenVertexBuffer;
    private byte*ScreenVertexMapped;
    private ID3D12DescriptorHeap*ScreenSrvHeap;
    private readonly Dictionary<Hash256,nint>ScreenTextures=[];
    private readonly RenderScreenBatch[]ScreenBatches=new RenderScreenBatch[RenderScreenLayer.MaximumBatches];
    private readonly ID3D12Resource*[]ScreenBatchResources=new ID3D12Resource*[RenderScreenLayer.MaximumBatches];
    private int ScreenBatchCount;
    private int ScreenVertexCount;
    /// <summary>材質で塗るバッチの、計算の番号と、材質の行の始まり（<see cref="CanvasRows"/>）。</summary>
    private readonly (int Program,int First)[]ScreenMaterials=new (int,int)[RenderScreenLayer.MaximumBatches];

    /// <summary>現在常駐している画面テクスチャ数（診断とテスト用）。</summary>
    public int ResidentScreenTextureCount=>this.ScreenTextures.Count;

    private void ApplyScreenShaders(ShaderArtifactPackage Package){
        this.ScreenVertexShaderBytecode=Package.GetBytecode("ScreenVSMain");
        this.ScreenPixelShaderBytecode=Package.GetBytecode("ScreenPSMain");
    }

    /// <summary>
    /// これから描画するフレームのスクリーンレイヤーを設定する。<paramref name="Vertices"/>は描画サーフェス上のピクセル座標（原点は左上）。
    /// <paramref name="Batches"/>を順番に描画する。レイヤーは次の<see cref="Execute"/>で消費される。
    /// </summary>
    public void SetScreenLayer(ReadOnlySpan<RenderScreenVertex>Vertices,ReadOnlySpan<RenderScreenBatch>Batches){
        this.ThrowIfDisposed();
        RenderScreenLayer.Validate(Vertices,Batches);
        if(Batches.IsEmpty||Vertices.IsEmpty){
            this.ScreenBatchCount=0;
            this.ScreenVertexCount=0;
            return;
        }
        this.EnsureScreenResources();
        for(int Index=0;Index<Batches.Length;Index++){
            this.ScreenBatchResources[Index]=this.PrepareScreenBatch(Index,Batches[Index],Vertices);
        }
        // 画面の UI と文字は、粗く描くときも出力の解像度で重ねる。
        float ScaleX=2f/this.OutputWidth;
        float ScaleY=2f/this.OutputHeight;
        byte*Destination=this.ScreenVertexMapped+((nuint)this.FrameIndex*(nuint)RenderScreenLayer.MaximumVertices*ScreenVertexStride);
        PackScreenVertices(Vertices,(ScreenVertexGpu*)Destination,ScaleX,ScaleY);
        foreach(ref readonly var Batch in Batches){
            if(Batch.Shading is not(RenderScreenShading.Material or RenderScreenShading.Backdrop)){ continue; }
            // どちらも、画面と同じ大きさの画像に描いた物を、同じ場所へ写す。
            for(var Index=Batch.FirstVertex;Index<Batch.FirstVertex+Batch.VertexCount;Index++){
                var Packed=(ScreenVertexGpu*)Destination+Index;
                (Packed->U,Packed->V)=(Vertices[Index].Position.X/this.OutputWidth,Vertices[Index].Position.Y/this.OutputHeight);
            }
        }
        Batches.CopyTo(this.ScreenBatches);
        this.ScreenBatchCount=Batches.Length;
        this.ScreenVertexCount=Vertices.Length;
    }

    /// <summary>バッチが読む画像を用意する。画像は、フレームを記録する前に作る。</summary>
    private ID3D12Resource*PrepareScreenBatch(int Index,in RenderScreenBatch Batch,ReadOnlySpan<RenderScreenVertex>Vertices){
        if(Batch.Shading is not(RenderScreenShading.Material or RenderScreenShading.Backdrop or RenderScreenShading.Snapshot)){ return this.GetOrCreateScreenTexture(Batch.Texture); }
        (this.ScreenEffects??=new StageScreenEffects(this.Device!,this.ShaderArtifactPath,FrameCount)).EnsureDisplay(this.OutputWidth,this.OutputHeight,this.WaitForGpuIdle);
        if(Batch.Shading==RenderScreenShading.Snapshot){ return this.GetOrCreateMaterialTexture(Batch.Texture,RenderTextureColorSpace.Linear); }
        if(Batch.Material is{ }Material&&Batch.Shading==RenderScreenShading.Material){
            var (From,To)=(Vertices[Batch.FirstVertex],Vertices[Batch.FirstVertex+4]);
            var Output=new System.Numerics.Vector2(this.OutputWidth,this.OutputHeight);
            var (Origin,Size,Uv)=(From.Position/Output,(To.Position-From.Position)/Output,To.Uv-From.Uv);
            var First=this.AddCanvasRows(Material,new(Origin,1f/this.OutputWidth,1f/this.OutputHeight),new(Size.X,0f,0f,Size.Y),new(From.Uv,Uv.X,Uv.Y));
            this.ScreenMaterials[Index]=(this.NumberOf(Material.Program),First);
        }
        return null;
    }

    private static void PackScreenVertices(ReadOnlySpan<RenderScreenVertex>Vertices,ScreenVertexGpu*Destination,float ScaleX,float ScaleY){
        for(int Index=0;Index<Vertices.Length;Index++){
            ref readonly RenderScreenVertex Vertex=ref Vertices[Index];
            ScreenVertexGpu*Packed=Destination+Index;
            Packed->X=(Vertex.Position.X*ScaleX)-1f;
            Packed->Y=1f-(Vertex.Position.Y*ScaleY);
            Packed->U=Vertex.Uv.X;
            Packed->V=Vertex.Uv.Y;
            Packed->R=Vertex.Color.X;
            Packed->G=Vertex.Color.Y;
            Packed->B=Vertex.Color.Z;
            Packed->A=Vertex.Color.W;
        }
    }

    private void CreateScreenRootSignature(){
        this.ScreenRootSignature=this.CreateSrvAndConstantsRootSignature(D3D12_ROOT_SIGNATURE_FLAGS.D3D12_ROOT_SIGNATURE_FLAG_ALLOW_INPUT_ASSEMBLER_INPUT_LAYOUT,nameof(this.CreateScreenRootSignature));
    }

    /// <summary>初回使用時に頂点バッファとディスクリプタヒープを作成する。スクリーンレイヤーを使わないゲームにはコストを発生させない。</summary>
    private void EnsureScreenResources(){
        if(this.ScreenVertexBuffer!=null){ return; }
        uint BufferSize=checked((uint)(RenderScreenLayer.MaximumVertices*ScreenVertexStride*FrameCount));
        this.CreateUploadBuffer(BufferSize,out this.ScreenVertexBuffer,out this.ScreenVertexMapped,"creating the screen layer vertex buffer");
        D3D12_DESCRIPTOR_HEAP_DESC HeapDesc=new(){
            Type=D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV,
            NumDescriptors=(uint)(RenderScreenLayer.MaximumBatches*FrameCount),
            Flags=D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE,
        };
        ID3D12DescriptorHeap*Heap;
        D3D12Diagnostics.EnsureSuccess(this.Device!.Device->CreateDescriptorHeap(&HeapDesc,__uuidof<ID3D12DescriptorHeap>(),(void**)&Heap),
            "ID3D12Device::CreateDescriptorHeap","creating the screen layer descriptor heap");
        this.ScreenSrvHeap=Heap;
    }

    private ID3D12Resource*GetOrCreateScreenTexture(RenderTextureResource Texture){
        if(this.ScreenTextures.TryGetValue(Texture.ContentHash,out nint Existing)){
            return(ID3D12Resource*)Existing;
        }
        if(this.ScreenTextures.Count>=MaxResidentScreenTextures){
            throw new InvalidOperationException($"More than {MaxResidentScreenTextures} distinct screen textures are in use.");
        }
        // テクスチャは次のフレームの最初に、スクリーンレイヤーを描くより前に送る（M0129 単位 5）。GPU は待たない。
        ID3D12Resource*Created=this.CreateTextureResource(Texture);
        this.ScreenTextures.Add(Texture.ContentHash,(nint)Created);
        return Created;
    }

    /// <summary>今フレームに設定されたレイヤーを、完成フレームとオーバーレイの上へ描画してから破棄する。</summary>
    private void DrawScreenLayer(){
        if(this.ScreenBatchCount==0){ return; }
        int BatchCount=this.ScreenBatchCount;
        this.ScreenBatchCount=0;
        this.ScreenEffects?.BeginDisplay(this.FrameIndex);
        this.BindScreenLayer();
        D3D12_SHADER_RESOURCE_VIEW_DESC SrvDesc=new(){
            Format=MaterialTextureFormat,
            ViewDimension=D3D12_SRV_DIMENSION_TEXTURE2D,
            Shader4ComponentMapping=(uint)TerraFX.Interop.DirectX.D3D12.D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING,
        };
        SrvDesc.Texture2D.MipLevels=1;
        D3D12_CPU_DESCRIPTOR_HANDLE CpuStart=this.ScreenSrvHeap->GetCPUDescriptorHandleForHeapStart();
        D3D12_GPU_DESCRIPTOR_HANDLE GpuStart=this.ScreenSrvHeap->GetGPUDescriptorHandleForHeapStart();
        // フレームスロットごとにディスクリプターのブロックを用意する。処理中フレームがもう一方のスロットを読み取っている可能性があるため。
        int FirstDescriptor=(int)this.FrameIndex*RenderScreenLayer.MaximumBatches;
        float*Constants=stackalloc float[ScreenRootConstantCount];
        for(int Index=0;Index<BatchCount;Index++){
            RenderScreenBatch Batch=this.ScreenBatches[Index];
            if(Batch.VertexCount==0&&Batch.Shading!=RenderScreenShading.Snapshot){ continue; }
            var Source=this.ScreenBatchResources[Index];
            var Shading=Batch.Shading;
            SrvDesc.Format=MaterialTextureFormat;
            if(Shading==RenderScreenShading.Behind){
                Source=this.CopyOutput();
            } else if(Shading is RenderScreenShading.Material or RenderScreenShading.Backdrop or RenderScreenShading.Snapshot){
                Source=this.MakeScreenSource(Index,Batch);
                this.BindScreenLayer();
                if(Source==null){ continue; }
                SrvDesc.Format=StageScreenEffects.TargetFormat;
                Shading=RenderScreenShading.Image;
            }
            this.Device!.Device->CreateShaderResourceView(Source,&SrvDesc,new D3D12_CPU_DESCRIPTOR_HANDLE(CpuStart,FirstDescriptor+Index,this.SrvDescriptorSize));
            this.CommandList->SetGraphicsRootDescriptorTable(0,new D3D12_GPU_DESCRIPTOR_HANDLE(GpuStart,FirstDescriptor+Index,this.SrvDescriptorSize));
            Constants[0]=(float)Shading;
            Constants[1]=Batch.PixelScale;
            Constants[2]=Batch.PixelOrigin.X;
            Constants[3]=Batch.PixelOrigin.Y;
            this.CommandList->SetGraphicsRoot32BitConstants(1,ScreenRootConstantCount,Constants,0);
            this.CommandList->DrawInstanced((uint)Batch.VertexCount,1,(uint)Batch.FirstVertex,0);
        }
        this.ScreenVertexCount=0;
    }

    private void BindScreenLayer(){
        _=this.OpenOutput(out var Target);
        this.CommandList->OMSetRenderTargets(1,&Target,FALSE,null);
        this.CommandList->SetGraphicsRootSignature(this.ScreenRootSignature);
        this.CommandList->SetPipelineState(this.ScreenPipelineState);
        ID3D12DescriptorHeap*Heap=this.ScreenSrvHeap;
        this.CommandList->SetDescriptorHeaps(1,&Heap);
        var Area=new D3D12_VIEWPORT { Width=this.OutputWidth,Height=this.OutputHeight,MaxDepth=1f };
        var Clip=new RECT { left=0,top=0,right=this.OutputWidth,bottom=this.OutputHeight };
        this.CommandList->RSSetViewports(1,&Area);
        this.CommandList->RSSetScissorRects(1,&Clip);
        this.CommandList->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        D3D12_VERTEX_BUFFER_VIEW View=new(){
            BufferLocation=this.ScreenVertexBuffer->GetGPUVirtualAddress()+((ulong)this.FrameIndex*(ulong)RenderScreenLayer.MaximumVertices*ScreenVertexStride),
            SizeInBytes=checked((uint)(this.ScreenVertexCount*ScreenVertexStride)),
            StrideInBytes=ScreenVertexStride,
        };
        this.CommandList->IASetVertexBuffers(0,1,&View);
    }
    /// <summary>塗る前に、画面と同じ大きさの画像を作る。塗る物が無ければ null。描く先と束縛は変わったまま返す。</summary>
    private ID3D12Resource*MakeScreenSource(int Index,in RenderScreenBatch Batch){
        var Effects=this.ScreenEffects!;
        if(Batch.Shading==RenderScreenShading.Material){
            if(this.CanvasRowsAddress==0){ return null; }
            var (Program,First)=this.ScreenMaterials[Index];
            var Target=Effects.DisplayTarget;
            Effects.OpenDisplay(this.CommandList);
            this.BindCanvasTarget(Target,this.OutputWidth,this.OutputHeight,this.CanvasRowsAddress);
            var Nothing=stackalloc float[4];
            this.CommandList->ClearRenderTargetView(Target,Nothing,0,null);
            // 混ぜるのは画面へ塗るときの 1 度だけ。ここでは、色と濃さをそのまま残す。
            this.CommandList->SetPipelineState(this.ProgramPipeline(StagePipelines.Canvas(Program,ShaderArtifacts.MaterialProgramBlend.Opaque)));
            this.SetDrawConstants(First);
            this.CommandList->DrawInstanced(6,1,0,0);
            return Effects.EncodeDisplay(this.CommandList);
        }
        var Copied=Effects.BlurDisplay(this.CommandList,this.OpenOutput(out _),Batch.Blur);
        if(Batch.Shading!=RenderScreenShading.Snapshot||Copied==null){ return Copied; }
        var Kept=this.ScreenBatchResources[Index];
        var Size=Kept->GetDesc();
        if(Size.Width==(ulong)this.OutputWidth&&Size.Height==(uint)this.OutputHeight){ StageScreenEffects.Keep(this.CommandList,Copied,Kept); }
        return null;
    }

    private void ReleaseScreenResources(){
        this.ReleaseScreenPanelResources();
        this.ReleaseSceneHold();
        foreach(nint Pointer in this.ScreenTextures.Values){ _=((ID3D12Resource*)Pointer)->Release(); }
        this.ScreenTextures.Clear();
        Array.Clear(this.ScreenBatchResources);
        this.ScreenBatchCount=0;
        this.ScreenVertexCount=0;
        if(this.ScreenVertexBuffer!=null){
            this.ScreenVertexBuffer->Unmap(0,null);
            this.ScreenVertexMapped=null;
            _=this.ScreenVertexBuffer->Release();
            this.ScreenVertexBuffer=null;
        }
        if(this.ScreenSrvHeap!=null){
            _=this.ScreenSrvHeap->Release();
            this.ScreenSrvHeap=null;
        }
        if(this.ScreenRootSignature!=null){
            _=this.ScreenRootSignature->Release();
            this.ScreenRootSignature=null;
        }
    }
}
