using CSharpGameEngine.Contracts;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D12_SRV_DIMENSION;
using static TerraFX.Interop.DirectX.D3D_PRIMITIVE_TOPOLOGY;
using static TerraFX.Interop.Windows.Windows;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>
/// 世界の中に置く画面（<see cref="RenderScreenPanel"/>）。主な描画の直前に、画面 UI と同じ描き方で、材質の画像へ描く。
/// 中身が前と同じ画像は、描き直さない。
/// </summary>
public sealed unsafe partial class StageRenderer {
    private readonly List<RenderScreenPanel>ScreenPanels=[];
    /// <summary>描き終えた中身と、描いた先。描画器の画像が作り直されたら、もう一度描く。</summary>
    private readonly Dictionary<Hash256,(RenderScreenPanel Panel,nint Resource)>DrawnScreenPanels=[];
    private ID3D12Resource*PanelVertexBuffer;
    private byte*PanelVertexMapped;
    private ID3D12DescriptorHeap*PanelSrvHeap;
    internal void SetScreenPanels(ReadOnlySpan<RenderScreenPanel>Panels){
        this.ThrowIfDisposed();
        this.ScreenPanels.Clear();
        foreach(var Panel in Panels){
            ArgumentNullException.ThrowIfNull(Panel);
            // 画像は、フレームを記録する前に作る。
            foreach(var Batch in Panel.Batches){
                if(!RenderScreenLayer.NeedsScreen(Batch.Shading)){ this.GetOrCreateScreenTexture(Batch.Texture); }
            }
            this.ScreenPanels.Add(Panel);
        }
        if(this.ScreenPanels.Count>0){ this.EnsureScreenPanelResources(); }
    }
    private void EnsureScreenPanelResources(){
        if(this.PanelVertexBuffer!=null){ return; }
        this.CreateUploadBuffer(checked((uint)(RenderScreenPanel.MaximumVerticesPerFrame*ScreenVertexStride*FrameCount)),out this.PanelVertexBuffer,out this.PanelVertexMapped,"creating the screen panel vertex buffer");
        D3D12_DESCRIPTOR_HEAP_DESC HeapDesc=new(){
            Type=D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV,
            NumDescriptors=(uint)(RenderScreenPanel.MaximumBatchesPerFrame*FrameCount),
            Flags=D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE,
        };
        ID3D12DescriptorHeap*Heap;
        D3D12Diagnostics.EnsureSuccess(this.Device!.Device->CreateDescriptorHeap(&HeapDesc,__uuidof<ID3D12DescriptorHeap>(),(void**)&Heap),
            "ID3D12Device::CreateDescriptorHeap","creating the screen panel descriptor heap");
        this.PanelSrvHeap=Heap;
    }
    private void RecordScreenPanels(){
        var (Vertices,Batches)=(0,0);
        foreach(var Panel in this.ScreenPanels){
            // どの材質も使っていない画像は、描画器に無い。
            if(!this.ResidentTextures.TryGetValue((Panel.Target.ContentHash,RenderTextureColorSpace.Srgb),out var Resident)){ continue; }
            if(this.DrawnScreenPanels.TryGetValue(Panel.Target.ContentHash,out var Drawn)&&ReferenceEquals(Drawn.Panel,Panel)&&Drawn.Resource==(nint)Resident){ continue; }
            if(Vertices+Panel.Vertices.Length>RenderScreenPanel.MaximumVerticesPerFrame||Batches+Panel.Batches.Length>RenderScreenPanel.MaximumBatchesPerFrame){ continue; }
            this.RecordScreenPanel(Panel,(ID3D12Resource*)Resident,Vertices,Batches);
            this.DrawnScreenPanels[Panel.Target.ContentHash]=(Panel,(nint)Resident);
            Vertices+=Panel.Vertices.Length;
            Batches+=Panel.Batches.Length;
        }
    }
    private void RecordScreenPanel(RenderScreenPanel Panel,ID3D12Resource*Texture,int FirstVertex,int FirstBatch){
        var Barrier=D3D12_RESOURCE_BARRIER.InitTransition(Texture,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,D3D12_RESOURCE_STATE_RENDER_TARGET);
        this.CommandList->ResourceBarrier(1,&Barrier);
        D3D12_CPU_DESCRIPTOR_HANDLE Target=new(this.RtvHeap->GetCPUDescriptorHandleForHeapStart(),FrameCount+2,this.RtvDescriptorSize);
        D3D12_RENDER_TARGET_VIEW_DESC Desc=new(){ Format=BackBufferFormat,ViewDimension=D3D12_RTV_DIMENSION.D3D12_RTV_DIMENSION_TEXTURE2D };
        this.Device!.Device->CreateRenderTargetView(Texture,&Desc,Target);
        this.CommandList->OMSetRenderTargets(1,&Target,FALSE,null);
        var Nothing=stackalloc float[4];
        this.CommandList->ClearRenderTargetView(Target,Nothing,0,null);
        if(Panel.Batches.Length>0){
            var Slot=(nuint)(((int)this.FrameIndex*RenderScreenPanel.MaximumVerticesPerFrame)+FirstVertex)*ScreenVertexStride;
            PackScreenVertices(Panel.Vertices,(ScreenVertexGpu*)(this.PanelVertexMapped+Slot),2f/Panel.Target.Width,2f/Panel.Target.Height);
            this.CommandList->SetGraphicsRootSignature(this.ScreenRootSignature);
            this.CommandList->SetPipelineState(this.ResolvePipelineState(StagePipelines.ScreenPanel));
            var Heap=this.PanelSrvHeap;
            this.CommandList->SetDescriptorHeaps(1,&Heap);
            D3D12_VIEWPORT Viewport=new(){ Width=Panel.Target.Width,Height=Panel.Target.Height,MaxDepth=1f };
            RECT Area=new(){ right=Panel.Target.Width,bottom=Panel.Target.Height };
            this.CommandList->RSSetViewports(1,&Viewport);
            this.CommandList->RSSetScissorRects(1,&Area);
            this.CommandList->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
            D3D12_VERTEX_BUFFER_VIEW View=new(){
                BufferLocation=this.PanelVertexBuffer->GetGPUVirtualAddress()+Slot,
                SizeInBytes=checked((uint)(Panel.Vertices.Length*ScreenVertexStride)),
                StrideInBytes=ScreenVertexStride,
            };
            this.CommandList->IASetVertexBuffers(0,1,&View);
            this.DrawScreenPanelBatches(Panel,((int)this.FrameIndex*RenderScreenPanel.MaximumBatchesPerFrame)+FirstBatch);
        }
        Barrier=D3D12_RESOURCE_BARRIER.InitTransition(Texture,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
        this.CommandList->ResourceBarrier(1,&Barrier);
    }
    private void DrawScreenPanelBatches(RenderScreenPanel Panel,int FirstDescriptor){
        D3D12_SHADER_RESOURCE_VIEW_DESC SrvDesc=new(){
            Format=MaterialTextureFormat,
            ViewDimension=D3D12_SRV_DIMENSION_TEXTURE2D,
            Shader4ComponentMapping=(uint)TerraFX.Interop.DirectX.D3D12.D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING,
        };
        SrvDesc.Texture2D.MipLevels=1;
        var CpuStart=this.PanelSrvHeap->GetCPUDescriptorHandleForHeapStart();
        var GpuStart=this.PanelSrvHeap->GetGPUDescriptorHandleForHeapStart();
        var Constants=stackalloc float[ScreenRootConstantCount];
        for(var Index=0;Index<Panel.Batches.Length;Index++){
            var Batch=Panel.Batches[Index];
            // 画面の絵を読む物と材質は、画面の上でだけ描ける。
            if(Batch.VertexCount==0||RenderScreenLayer.NeedsScreen(Batch.Shading)){ continue; }
            this.Device!.Device->CreateShaderResourceView(this.GetOrCreateScreenTexture(Batch.Texture),&SrvDesc,new D3D12_CPU_DESCRIPTOR_HANDLE(CpuStart,FirstDescriptor+Index,this.SrvDescriptorSize));
            this.CommandList->SetGraphicsRootDescriptorTable(0,new D3D12_GPU_DESCRIPTOR_HANDLE(GpuStart,FirstDescriptor+Index,this.SrvDescriptorSize));
            (Constants[0],Constants[1],Constants[2],Constants[3])=((float)Batch.Shading,Batch.PixelScale,Batch.PixelOrigin.X,Batch.PixelOrigin.Y);
            this.CommandList->SetGraphicsRoot32BitConstants(1,ScreenRootConstantCount,Constants,0);
            this.CommandList->DrawInstanced((uint)Batch.VertexCount,1,(uint)Batch.FirstVertex,0);
        }
    }
    private void ReleaseScreenPanelResources(){
        this.ScreenPanels.Clear();
        this.DrawnScreenPanels.Clear();
        if(this.PanelVertexBuffer!=null){
            this.PanelVertexBuffer->Unmap(0,null);
            this.PanelVertexMapped=null;
            _=this.PanelVertexBuffer->Release();
            this.PanelVertexBuffer=null;
        }
        if(this.PanelSrvHeap!=null){
            _=this.PanelSrvHeap->Release();
            this.PanelSrvHeap=null;
        }
    }
}
