using CSharpGameEngine.Rendering;
using TerraFX.Interop.DirectX;
using static TerraFX.Interop.DirectX.D3D12_COMMAND_LIST_TYPE;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_FENCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.Windows.Windows;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>
/// 毎コマの画素を、描画を止めずに CPU へ渡す（<see cref="FramePixelReader"/> 用）。
/// 窓へは表示しないので、窓の画像の代わりに、ここの画像へ直接描く。CPU の置き場への時間のかかる写しは、専用の写しの列が次のコマの描画と並行して行う。
/// フレームの枠ごとに画像と置き場を 1 組持ち、その枠がまた回ってきたときに渡すので、届くのは前のコマになる。
/// </summary>
internal sealed unsafe class StageFrameReadback:IDisposable {
    private struct Slot {
        public ID3D12Resource*Image;
        public ID3D12Resource*Buffer;
        public ID3D12CommandAllocator*Allocator;
        /// <summary>まだ渡していないコマの番号（無ければ -1）。</summary>
        public long Frame;
        public ulong CopyValue;
    }
    private readonly GraphicsDevice Device;
    private readonly Slot[]Slots;
    private ID3D12DescriptorHeap*Views;
    private uint ViewSize;
    private ID3D12CommandQueue*Queue;
    private ID3D12GraphicsCommandList*CommandList;
    private ID3D12Fence*Fence;
    private ulong LastValue;
    private int Width,Height;
    private ulong BufferSize;
    private D3D12_PLACED_SUBRESOURCE_FOOTPRINT Footprint;

    internal StageFrameReadback(GraphicsDevice Device,uint FrameCount){
        this.Device=Device;
        this.Slots=new Slot[FrameCount];
        for(var Index=0;Index<this.Slots.Length;Index++){ this.Slots[Index].Frame=-1L; }
    }

    /// <summary>枠の描く先（COMMON の状態）。前の写しが終わるまで待つ。</summary>
    internal ID3D12Resource*Open(uint Frame,int Width,int Height,DXGI_FORMAT Format,out D3D12_CPU_DESCRIPTOR_HANDLE View){
        if(Width!=this.Width||Height!=this.Height){
            this.ReleaseImages();
            (this.Width,this.Height)=(Width,Height);
        }
        this.EnsureQueue();
        ref var Target=ref this.Slots[Frame];
        this.WaitFor(Target.CopyValue);
        View=new(this.Views->GetCPUDescriptorHandleForHeapStart(),(int)Frame,this.ViewSize);
        this.EnsureImages(ref Target,Format,View);
        return Target.Image;
    }

    /// <summary>枠の画像（描画先の状態）を描き終えた。写しの列が受け取れる COMMON に戻す。</summary>
    internal void Record(ID3D12GraphicsCommandList*Commands,uint Frame,long FrameNumber){
        ref var Target=ref this.Slots[Frame];
        var ToCommon=D3D12_RESOURCE_BARRIER.InitTransition(Target.Image,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_COMMON);
        Commands->ResourceBarrier(1,&ToCommon);
        Target.Frame=FrameNumber;
    }

    /// <summary>描画の列へ送った後に呼ぶ。描画の列が <paramref name="FrameValue"/> まで進んだら、枠の画像を CPU の置き場へ写す。</summary>
    internal void Submit(uint Frame,ID3D12Fence*FrameFence,ulong FrameValue){
        ref var Target=ref this.Slots[Frame];
        if(Target.Frame<0){ return; }
        D3D12Diagnostics.EnsureSuccess(Target.Allocator->Reset(),"ID3D12CommandAllocator::Reset","resetting the frame readback allocator");
        D3D12Diagnostics.EnsureSuccess(this.CommandList->Reset(Target.Allocator,null),"ID3D12GraphicsCommandList::Reset","resetting the frame readback list");
        D3D12_TEXTURE_COPY_LOCATION To=new(){ pResource=Target.Buffer,Type=D3D12_TEXTURE_COPY_TYPE.D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT };
        To.PlacedFootprint=this.Footprint;
        D3D12_TEXTURE_COPY_LOCATION From=new(){ pResource=Target.Image,Type=D3D12_TEXTURE_COPY_TYPE.D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX };
        this.CommandList->CopyTextureRegion(&To,0,0,0,&From,null);
        D3D12Diagnostics.EnsureSuccess(this.CommandList->Close(),"ID3D12GraphicsCommandList::Close","closing the frame readback list");
        D3D12Diagnostics.EnsureSuccess(this.Queue->Wait(FrameFence,FrameValue),"ID3D12CommandQueue::Wait","waiting for the frame before its readback");
        var List=(ID3D12CommandList*)this.CommandList;
        this.Queue->ExecuteCommandLists(1,&List);
        Target.CopyValue=++this.LastValue;
        D3D12Diagnostics.EnsureSuccess(this.Queue->Signal(this.Fence,Target.CopyValue),"ID3D12CommandQueue::Signal","signaling the frame readback");
    }

    /// <summary>枠に、まだ渡していないコマがあれば渡す。</summary>
    internal void Deliver(uint Frame,long CurrentFrame,FramePixelReader Reader){
        ref var Target=ref this.Slots[Frame];
        if(Target.Frame<0){ return; }
        var FramesAgo=checked((int)(CurrentFrame-Target.Frame));
        Target.Frame=-1L;
        this.WaitFor(Target.CopyValue);
        D3D12_RANGE ReadRange=new(){ Begin=0,End=(nuint)this.BufferSize };
        void*Mapped;
        D3D12Diagnostics.EnsureSuccess(Target.Buffer->Map(0,&ReadRange,&Mapped),"ID3D12Resource::Map","mapping the frame readback");
        try {
            Reader(new ReadOnlySpan<byte>(Mapped,checked((int)this.BufferSize)),this.Width,this.Height,(int)this.Footprint.Footprint.RowPitch,FramesAgo);
        } finally {
            D3D12_RANGE NoWrite=new();
            Target.Buffer->Unmap(0,&NoWrite);
        }
    }

    private void WaitFor(ulong Value){
        if(this.Fence==null||this.Fence->GetCompletedValue()>=Value){ return; }
        // イベントを渡さないと、進むまでここで待つ。
        D3D12Diagnostics.EnsureSuccess(this.Fence->SetEventOnCompletion(Value,default),"ID3D12Fence::SetEventOnCompletion","waiting for the frame readback");
    }

    private void EnsureQueue(){
        if(this.Queue!=null){ return; }
        var Native=this.Device.Device;
        D3D12_DESCRIPTOR_HEAP_DESC ViewsDesc=new(){ NumDescriptors=(uint)this.Slots.Length,Type=D3D12_DESCRIPTOR_HEAP_TYPE_RTV };
        ID3D12DescriptorHeap*NewViews;
        D3D12Diagnostics.EnsureSuccess(Native->CreateDescriptorHeap(&ViewsDesc,__uuidof<ID3D12DescriptorHeap>(),(void**)&NewViews),"ID3D12Device::CreateDescriptorHeap","creating the frame readback views");
        this.Views=NewViews;
        this.ViewSize=Native->GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_RTV);
        D3D12_COMMAND_QUEUE_DESC Desc=new(){ Type=D3D12_COMMAND_LIST_TYPE_COPY };
        ID3D12CommandQueue*NewQueue;
        D3D12Diagnostics.EnsureSuccess(Native->CreateCommandQueue(&Desc,__uuidof<ID3D12CommandQueue>(),(void**)&NewQueue),"ID3D12Device::CreateCommandQueue","creating the frame readback queue");
        this.Queue=NewQueue;
        ID3D12Fence*NewFence;
        D3D12Diagnostics.EnsureSuccess(Native->CreateFence(0,D3D12_FENCE_FLAG_NONE,__uuidof<ID3D12Fence>(),(void**)&NewFence),"ID3D12Device::CreateFence","creating the frame readback fence");
        this.Fence=NewFence;
        for(var Index=0;Index<this.Slots.Length;Index++){
            ID3D12CommandAllocator*Allocator;
            D3D12Diagnostics.EnsureSuccess(Native->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_COPY,__uuidof<ID3D12CommandAllocator>(),(void**)&Allocator),"ID3D12Device::CreateCommandAllocator","creating a frame readback allocator");
            this.Slots[Index].Allocator=Allocator;
        }
        ID3D12GraphicsCommandList*List;
        D3D12Diagnostics.EnsureSuccess(Native->CreateCommandList(0,D3D12_COMMAND_LIST_TYPE_COPY,this.Slots[0].Allocator,null,__uuidof<ID3D12GraphicsCommandList>(),(void**)&List),"ID3D12Device::CreateCommandList","creating the frame readback list");
        this.CommandList=List;
        D3D12Diagnostics.EnsureSuccess(List->Close(),"ID3D12GraphicsCommandList::Close","closing the new frame readback list");
    }

    private void EnsureImages(ref Slot Target,DXGI_FORMAT Format,D3D12_CPU_DESCRIPTOR_HANDLE View){
        if(Target.Image!=null){ return; }
        var Native=this.Device.Device;
        var Desc=D3D12_RESOURCE_DESC.Tex2D(Format,(ulong)this.Width,(uint)this.Height,mipLevels:1,flags:D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET);
        D3D12_HEAP_PROPERTIES Local=new(D3D12_HEAP_TYPE_DEFAULT);
        ID3D12Resource*Image;
        D3D12Diagnostics.EnsureSuccess(Native->CreateCommittedResource(&Local,D3D12_HEAP_FLAG_NONE,&Desc,D3D12_RESOURCE_STATE_COMMON,null,__uuidof<ID3D12Resource>(),(void**)&Image),"ID3D12Device::CreateCommittedResource","creating the frame readback image");
        Target.Image=Image;
        Native->CreateRenderTargetView(Image,null,View);
        D3D12_PLACED_SUBRESOURCE_FOOTPRINT Layout;
        ulong Bytes;
        Native->GetCopyableFootprints(&Desc,0,1,0,&Layout,null,null,&Bytes);
        (this.Footprint,this.BufferSize)=(Layout,Bytes);
        D3D12_HEAP_PROPERTIES Readback=new(D3D12_HEAP_TYPE_READBACK);
        var BufferDesc=D3D12_RESOURCE_DESC.Buffer(Bytes);
        ID3D12Resource*Buffer;
        D3D12Diagnostics.EnsureSuccess(Native->CreateCommittedResource(&Readback,D3D12_HEAP_FLAG_NONE,&BufferDesc,D3D12_RESOURCE_STATE_COPY_DEST,null,__uuidof<ID3D12Resource>(),(void**)&Buffer),"ID3D12Device::CreateCommittedResource","creating the frame readback buffer");
        Target.Buffer=Buffer;
    }

    /// <summary>大きさを変える前に、写しを終わらせて画像を捨てる。まだ渡していないコマも捨てる。描画の列が止まっていること。</summary>
    internal void ReleaseImages(){
        this.WaitFor(this.LastValue);
        for(var Index=0;Index<this.Slots.Length;Index++){
            ref var Target=ref this.Slots[Index];
            Target.Frame=-1L;
            if(Target.Image!=null){ _=Target.Image->Release();Target.Image=null; }
            if(Target.Buffer!=null){ _=Target.Buffer->Release();Target.Buffer=null; }
        }
        (this.Width,this.Height)=(0,0);
    }

    public void Dispose(){
        try {
            this.ReleaseImages();
        } catch(D3D12Exception){
            // 失われたデバイスでは待てない。残りの解放は続ける。
        }
        for(var Index=0;Index<this.Slots.Length;Index++){
            if(this.Slots[Index].Allocator!=null){ _=this.Slots[Index].Allocator->Release();this.Slots[Index].Allocator=null; }
        }
        if(this.CommandList!=null){ _=this.CommandList->Release();this.CommandList=null; }
        if(this.Fence!=null){ _=this.Fence->Release();this.Fence=null; }
        if(this.Queue!=null){ _=this.Queue->Release();this.Queue=null; }
        if(this.Views!=null){ _=this.Views->Release();this.Views=null; }
    }
}
