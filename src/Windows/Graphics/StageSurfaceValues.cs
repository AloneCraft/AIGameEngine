using System.Numerics;
using CSharpGameEngine.Rendering;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D12_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;
using static TerraFX.Interop.Windows.Windows;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>カメラから見える面の、材質の値を描く先（<see cref="GpuSurfaces"/>）。大きさ 1 つにつき 1 組作る。使わない間は、写す元の状態に置く。</summary>
internal sealed unsafe class StageSurfaceValues {
    internal const int Planes=GpuSurfaces.Planes;
    internal const DXGI_FORMAT ColorFormat=DXGI_FORMAT_R8G8B8A8_UNORM,DepthFormat=DXGI_FORMAT_R32_FLOAT;
    private readonly nint[]Textures=new nint[Planes];
    private ID3D12Resource*Depth;
    private ID3D12DescriptorHeap*Targets;
    private ID3D12DescriptorHeap*DepthView;
    private readonly uint TargetSize;
    internal StageSurfaceValues(GraphicsDevice Device,int Width,int Height){
        (this.Width,this.Height)=(Width,Height);
        this.Targets=CreateHeap(Device,D3D12_DESCRIPTOR_HEAP_TYPE.D3D12_DESCRIPTOR_HEAP_TYPE_RTV,Planes);
        this.DepthView=CreateHeap(Device,D3D12_DESCRIPTOR_HEAP_TYPE.D3D12_DESCRIPTOR_HEAP_TYPE_DSV,1);
        this.TargetSize=Device.Device->GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE.D3D12_DESCRIPTOR_HEAP_TYPE_RTV);
        for(var Plane=0;Plane<Planes;Plane++){
            var Format=FormatOf(Plane);
            D3D12_CLEAR_VALUE Clear=new(){ Format=Format };
            var Texture=CreateTexture(Device,Format,Width,Height,D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET,&Clear,D3D12_RESOURCE_STATE_COPY_SOURCE);
            this.Textures[Plane]=(nint)Texture;
            Device.Device->CreateRenderTargetView(Texture,null,this.Target(Plane));
        }
        D3D12_CLEAR_VALUE Far=new(){ Format=StageRenderer.DepthBufferFormat };
        Far.DepthStencil.Depth=1f;
        this.Depth=CreateTexture(Device,StageRenderer.DepthBufferFormat,Width,Height,D3D12_RESOURCE_FLAG_ALLOW_DEPTH_STENCIL,&Far,D3D12_RESOURCE_STATE_DEPTH_WRITE);
        Device.Device->CreateDepthStencilView(this.Depth,null,this.DepthView->GetCPUDescriptorHandleForHeapStart());
    }
    internal int Width { get; }
    internal int Height { get; }
    internal static DXGI_FORMAT FormatOf(int Plane){
        if(Plane==GpuSurfaces.DistancePlane){ return DepthFormat; }
        return ColorFormat;
    }
    private D3D12_CPU_DESCRIPTOR_HANDLE Target(int Plane)=>new(this.Targets->GetCPUDescriptorHandleForHeapStart(),Plane,this.TargetSize);
    /// <summary>全部を消して、描ける状態にする。</summary>
    internal void Begin(ID3D12GraphicsCommandList*CommandList){
        this.Turn(CommandList,D3D12_RESOURCE_STATE_COPY_SOURCE,D3D12_RESOURCE_STATE_RENDER_TARGET);
        var First=this.Target(0);
        var View=this.DepthView->GetCPUDescriptorHandleForHeapStart();
        CommandList->OMSetRenderTargets(Planes,&First,TRUE,&View);
        var Nothing=Vector4.Zero;
        for(var Plane=0;Plane<Planes;Plane++){ CommandList->ClearRenderTargetView(this.Target(Plane),(float*)&Nothing,0,null); }
        CommandList->ClearDepthStencilView(View,D3D12_CLEAR_FLAGS.D3D12_CLEAR_FLAG_DEPTH,1f,0,0,null);
        D3D12_VIEWPORT Viewport=new(){ Width=this.Width,Height=this.Height,MaxDepth=1f };
        RECT Area=new(){ right=this.Width,bottom=this.Height };
        CommandList->RSSetViewports(1,&Viewport);
        CommandList->RSSetScissorRects(1,&Area);
    }
    internal void End(ID3D12GraphicsCommandList*CommandList)=>this.Turn(CommandList,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_COPY_SOURCE);
    /// <summary>描いた値を、写される状態の並びへ写す。</summary>
    internal void Copy(ID3D12GraphicsCommandList*CommandList,ID3D12Resource*Buffer,GpuSurfaces Asked){
        for(var Plane=0;Plane<Planes;Plane++){
            D3D12_PLACED_SUBRESOURCE_FOOTPRINT Footprint=new(){ Offset=(ulong)Asked.PlaneAt(Plane)*sizeof(int),
                Footprint=new(){ Format=FormatOf(Plane),Width=(uint)this.Width,Height=(uint)this.Height,Depth=1,RowPitch=(uint)this.Width*sizeof(int) } };
            D3D12_TEXTURE_COPY_LOCATION Source=new((ID3D12Resource*)this.Textures[Plane],0);
            D3D12_TEXTURE_COPY_LOCATION Destination=new(Buffer,&Footprint);
            CommandList->CopyTextureRegion(&Destination,0,0,0,&Source,null);
        }
    }
    private void Turn(ID3D12GraphicsCommandList*CommandList,D3D12_RESOURCE_STATES From,D3D12_RESOURCE_STATES To){
        var Barriers=stackalloc D3D12_RESOURCE_BARRIER[Planes];
        for(var Plane=0;Plane<Planes;Plane++){ Barriers[Plane]=D3D12_RESOURCE_BARRIER.InitTransition((ID3D12Resource*)this.Textures[Plane],From,To); }
        CommandList->ResourceBarrier(Planes,Barriers);
    }
    private static ID3D12DescriptorHeap*CreateHeap(GraphicsDevice Device,D3D12_DESCRIPTOR_HEAP_TYPE Type,uint Count){
        D3D12_DESCRIPTOR_HEAP_DESC Desc=new(){ Type=Type,NumDescriptors=Count };
        ID3D12DescriptorHeap*Heap;
        D3D12Diagnostics.EnsureSuccess(Device.Device->CreateDescriptorHeap(&Desc,__uuidof<ID3D12DescriptorHeap>(),(void**)&Heap),"ID3D12Device::CreateDescriptorHeap","creating a surface value descriptor heap");
        return Heap;
    }
    private static ID3D12Resource*CreateTexture(GraphicsDevice Device,DXGI_FORMAT Format,int Width,int Height,D3D12_RESOURCE_FLAGS Flags,D3D12_CLEAR_VALUE*Clear,D3D12_RESOURCE_STATES State){
        var Desc=D3D12_RESOURCE_DESC.Tex2D(Format,(ulong)Width,(uint)Height,1,1);
        Desc.Flags|=Flags;
        D3D12_HEAP_PROPERTIES Heap=new(D3D12_HEAP_TYPE_DEFAULT);
        ID3D12Resource*Resource;
        D3D12Diagnostics.EnsureSuccess(Device.Device->CreateCommittedResource(&Heap,D3D12_HEAP_FLAG_NONE,&Desc,State,Clear,__uuidof<ID3D12Resource>(),(void**)&Resource),
            "ID3D12Device::CreateCommittedResource","creating a surface value target");
        return Resource;
    }
    /// <summary>GPU が使っていないときに呼ぶ。</summary>
    internal void Release(){
        for(var Plane=0;Plane<Planes;Plane++){
            if(this.Textures[Plane]!=0){ _=((ID3D12Resource*)this.Textures[Plane])->Release();this.Textures[Plane]=0; }
        }
        if(this.Depth!=null){ _=this.Depth->Release();this.Depth=null; }
        if(this.Targets!=null){ _=this.Targets->Release();this.Targets=null; }
        if(this.DepthView!=null){ _=this.DepthView->Release();this.DepthView=null; }
    }
}
