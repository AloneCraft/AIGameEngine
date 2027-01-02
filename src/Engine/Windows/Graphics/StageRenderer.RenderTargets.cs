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

public sealed unsafe partial class StageRenderer{
    private void CreateSwapChain(HWND Hwnd,int Width,int Height){
        DXGI_SWAP_CHAIN_DESC1 Desc=new(){
            BufferCount=FrameCount,
            Width=(uint)Width,
            Height=(uint)Height,
            Format=BackBufferFormat,
            BufferUsage=DXGI_USAGE_RENDER_TARGET_OUTPUT,
            SwapEffect=DXGI_SWAP_EFFECT_FLIP_DISCARD,
            SampleDesc=new DXGI_SAMPLE_DESC(1,0),
        };

        IDXGISwapChain1*SwapChain1;
        D3D12Diagnostics.EnsureSuccess(this.Device!.Factory->CreateSwapChainForHwnd(
                                                                                 (IUnknown*)this.Device.CommandQueue,
                                                                                 Hwnd,
                                                                                 &Desc,
                                                                                 pFullscreenDesc:null,
                                                                                 pRestrictToOutput:null,
                                                                                 &SwapChain1),
            "IDXGIFactory4::CreateSwapChainForHwnd","creating the swap chain");

        IDXGISwapChain3*SwapChain3;
        HRESULT Hr=SwapChain1->QueryInterface(__uuidof<IDXGISwapChain3>(),(void**)&SwapChain3);
        _=SwapChain1->Release();
        D3D12Diagnostics.EnsureSuccess(Hr,"IDXGISwapChain1::QueryInterface(IDXGISwapChain3)","upgrading the swap chain interface");

        this.SwapChain=SwapChain3;
    }

    private void CreateRtvHeap(){
        D3D12_DESCRIPTOR_HEAP_DESC Desc=new(){
            // 最後の 1 つは、描画先テクスチャへ写すときに書き直して使う。
            NumDescriptors=FrameCount+3,
            Type=D3D12_DESCRIPTOR_HEAP_TYPE_RTV,
        };

        ID3D12DescriptorHeap*Heap;
        D3D12Diagnostics.EnsureSuccess(this.Device!.Device->CreateDescriptorHeap(&Desc,__uuidof<ID3D12DescriptorHeap>(),(void**)&Heap),
            "ID3D12Device::CreateDescriptorHeap","creating the RTV descriptor heap");

        this.RtvHeap=Heap;
        this.RtvDescriptorSize=this.Device.Device->GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_RTV);
    }

    private void CreateRenderTargetViews(){
        D3D12_CPU_DESCRIPTOR_HANDLE RtvBase=this.RtvHeap->GetCPUDescriptorHandleForHeapStart();

        for(uint I=0;I<FrameCount;I++){
            ID3D12Resource*BackBuffer;
            D3D12Diagnostics.EnsureSuccess(this.SwapChain->GetBuffer(I,__uuidof<ID3D12Resource>(),(void**)&BackBuffer),
                "IDXGISwapChain3::GetBuffer","retrieving a back buffer",$"buffer[{I}]");

            D3D12_CPU_DESCRIPTOR_HANDLE RtvHandle=new(RtvBase,(int)I,this.RtvDescriptorSize);
            this.Device!.Device->CreateRenderTargetView(BackBuffer,pDesc:null,RtvHandle);

            this.BackBuffers[I]=BackBuffer;
        }
    }

    private void CreateDsvHeap(){
        D3D12_DESCRIPTOR_HEAP_DESC Desc=new(){
            NumDescriptors=2,
            Type=D3D12_DESCRIPTOR_HEAP_TYPE_DSV,
        };

        ID3D12DescriptorHeap*Heap;
        D3D12Diagnostics.EnsureSuccess(this.Device!.Device->CreateDescriptorHeap(&Desc,__uuidof<ID3D12DescriptorHeap>(),(void**)&Heap),
            "ID3D12Device::CreateDescriptorHeap","creating the DSV descriptor heap");

        this.DsvHeap=Heap;
        this.DsvDescriptorSize=this.Device.Device->GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_DSV);
    }

    private void CreateDepthBuffer(int Width,int Height){
        // 深度読み戻し用には型なしリソースを使う。シーン効果は別の物理距離ターゲットを使う。
        D3D12_RESOURCE_DESC ResourceDesc=D3D12_RESOURCE_DESC.Tex2D(DXGI_FORMAT_R32_TYPELESS,(uint)Width,(uint)Height,mipLevels:1);
        ResourceDesc.Flags|=D3D12_RESOURCE_FLAG_ALLOW_DEPTH_STENCIL;

        D3D12_HEAP_PROPERTIES HeapProps=new(D3D12_HEAP_TYPE_DEFAULT);
        D3D12_CLEAR_VALUE ClearValue=new(DepthBufferFormat,1.0f,0);

        ID3D12Resource*DepthBuffer;
        D3D12Diagnostics.EnsureSuccess(this.Device!.Device->CreateCommittedResource(&HeapProps,D3D12_HEAP_FLAG_NONE,&ResourceDesc,D3D12_RESOURCE_STATE_DEPTH_WRITE,&ClearValue,__uuidof<ID3D12Resource>(),(void**)&DepthBuffer),
            "ID3D12Device::CreateCommittedResource","creating the depth buffer");

        D3D12_DEPTH_STENCIL_VIEW_DESC DsvDesc=new(){
            Format=DepthBufferFormat,
            ViewDimension=D3D12_DSV_DIMENSION.D3D12_DSV_DIMENSION_TEXTURE2D,
        };
        this.Device.Device->CreateDepthStencilView(DepthBuffer,&DsvDesc,this.DsvHeap->GetCPUDescriptorHandleForHeapStart());

        this.DepthBuffer=DepthBuffer;
    }

    private void CreateSceneDistanceBuffer(int Width,int Height){
        var Desc=D3D12_RESOURCE_DESC.Tex2D(DXGI_FORMAT_R32_FLOAT,(uint)Width,(uint)Height,mipLevels:1);
        Desc.Flags|=D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET;
        D3D12_HEAP_PROPERTIES Heap=new(D3D12_HEAP_TYPE_DEFAULT);
        D3D12_CLEAR_VALUE Clear=new(){Format=DXGI_FORMAT_R32_FLOAT};
        ID3D12Resource*Resource;
        D3D12Diagnostics.EnsureSuccess(this.Device!.Device->CreateCommittedResource(&Heap,D3D12_HEAP_FLAG_NONE,&Desc,D3D12_RESOURCE_STATE_RENDER_TARGET,&Clear,__uuidof<ID3D12Resource>(),(void**)&Resource),
            "CreateCommittedResource","creating the physical scene distance target");
        this.SceneDistanceBuffer=Resource;
        D3D12_CPU_DESCRIPTOR_HANDLE Rtv=new(this.RtvHeap->GetCPUDescriptorHandleForHeapStart(),FrameCount+1,this.RtvDescriptorSize);
        this.Device.Device->CreateRenderTargetView(Resource,null,Rtv);
    }

    private void CreateHdrColorBuffer(int Width,int Height){
        D3D12_RESOURCE_DESC ResourceDesc=D3D12_RESOURCE_DESC.Tex2D(HdrColorFormat,(uint)Width,(uint)Height,mipLevels:1);
        ResourceDesc.Flags|=D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET|D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS;
        D3D12_HEAP_PROPERTIES HeapProps=new(D3D12_HEAP_TYPE_DEFAULT);
        D3D12_CLEAR_VALUE ClearValue=new(HdrColorFormat,0f,0);
        ID3D12Resource*Resource;
        D3D12Diagnostics.EnsureSuccess(this.Device!.Device->CreateCommittedResource(&HeapProps,D3D12_HEAP_FLAG_NONE,&ResourceDesc,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,&ClearValue,__uuidof<ID3D12Resource>(),(void**)&Resource),
            nameof(this.CreateHdrColorBuffer),nameof(this.CreateHdrColorBuffer));

        D3D12_CPU_DESCRIPTOR_HANDLE RtvHandle=new(this.RtvHeap->GetCPUDescriptorHandleForHeapStart(),FrameCount,this.RtvDescriptorSize);
        this.Device.Device->CreateRenderTargetView(Resource,pDesc:null,RtvHandle);
        this.HdrColorBuffer=Resource;

        if(this.HdrSrvHeap==null){
            D3D12_DESCRIPTOR_HEAP_DESC SrvHeapDesc=new(){Type=D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV,NumDescriptors=1,Flags=D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE};
            ID3D12DescriptorHeap*SrvHeap;
            D3D12Diagnostics.EnsureSuccess(this.Device.Device->CreateDescriptorHeap(&SrvHeapDesc,__uuidof<ID3D12DescriptorHeap>(),(void**)&SrvHeap),
                nameof(this.CreateHdrColorBuffer),nameof(this.CreateHdrColorBuffer));
            this.HdrSrvHeap=SrvHeap;
        }

        D3D12_SHADER_RESOURCE_VIEW_DESC SrvDesc=new(){
            Format=HdrColorFormat,
            ViewDimension=D3D12_SRV_DIMENSION.D3D12_SRV_DIMENSION_TEXTURE2D,
            Shader4ComponentMapping=(uint)TerraFX.Interop.DirectX.D3D12.D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING,
        };
        SrvDesc.Texture2D.MipLevels=1;
        this.Device.Device->CreateShaderResourceView(Resource,&SrvDesc,this.HdrSrvHeap->GetCPUDescriptorHandleForHeapStart());
    }

    /// <summary>
    /// 段付きの影の細かさが変わったら、アトラスを作り直す（GPU を待ち、記述子を書き直す）。段のタイルの位置も変わるので、すべてのフレームの枠へ書き直す。
    /// 光を出し直さないフレームは、前に書いた値をそのまま使うため。
    /// </summary>
    private void EnsureShadowAtlas(){
        var Resolution=this.ShadowSettings.CascadeResolution;
        if(this.ShadowAtlasCascadeResolution==Resolution){return;}
        this.WaitForGpuIdle();
        _=this.ShadowAtlas->Release();
        this.ShadowAtlas=null;
        this.ShadowAtlasCascadeResolution=Resolution;
        this.CreateShadowAtlas();
        this.Lumen?.ForgetShadowAtlas();
        this.WriteEnvironmentDescriptors();
        for(uint Frame=0;Frame<FrameCount;Frame++){
            for(var Cascade=0;Cascade<DirectionalShadowCascades.Count;Cascade++){
                *(Vector4*)(this.FrameSlot(Frame)+FrameCascadeUvScaleOffsetsOffset+(uint)(Cascade*16))=DirectionalShadowCascades.TileFor(Cascade,Resolution).UvScaleOffsetIn(this.ShadowAtlasHeight);
            }
        }
    }

    private void CreateShadowAtlas(){
        D3D12_RESOURCE_DESC ResourceDesc=D3D12_RESOURCE_DESC.Tex2D(ShadowAtlasResourceFormat,ShadowAtlasSizePixels,(uint)this.ShadowAtlasHeight,mipLevels:1);
        ResourceDesc.Flags|=D3D12_RESOURCE_FLAG_ALLOW_DEPTH_STENCIL;

        D3D12_HEAP_PROPERTIES HeapProps=new(D3D12_HEAP_TYPE_DEFAULT);
        D3D12_CLEAR_VALUE ClearValue=new(ShadowAtlasDsvFormat,1.0f,0);
        ID3D12Resource*Resource;
        D3D12Diagnostics.EnsureSuccess(this.Device!.Device->CreateCommittedResource(&HeapProps,D3D12_HEAP_FLAG_NONE,&ResourceDesc,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,&ClearValue,__uuidof<ID3D12Resource>(),(void**)&Resource),
            nameof(this.CreateShadowAtlas),nameof(this.CreateShadowAtlas));

        D3D12_DEPTH_STENCIL_VIEW_DESC DsvDesc=new(){Format=ShadowAtlasDsvFormat,ViewDimension=D3D12_DSV_DIMENSION.D3D12_DSV_DIMENSION_TEXTURE2D};
        D3D12_CPU_DESCRIPTOR_HANDLE ShadowDsv=new(this.DsvHeap->GetCPUDescriptorHandleForHeapStart(),1,this.DsvDescriptorSize);
        this.Device.Device->CreateDepthStencilView(Resource,&DsvDesc,ShadowDsv);
        this.ShadowAtlas=Resource;
    }

    private void UpdateViewportAndScissor(int Width,int Height){
        this.Viewport=new D3D12_VIEWPORT{
                                             TopLeftX=0,
                                             TopLeftY=0,
                                             Width=Width,
                                             Height=Height,
                                             MinDepth=0.0f,
                                             MaxDepth=1.0f,
                                         };

        this.ScissorRect=new RECT{left=0,top=0,right=Width,bottom=Height};
        this.Width=Width;
        this.Height=Height;
    }

    /// <summary>できた絵を出す画像の大きさ。粗く描くときは、描く大きさ（Width と Height）より大きい。</summary>
    private int OutputWidth,OutputHeight;
    private PixelLookSettings PixelLookSettings;
    public void SetPixelLook(PixelLookSettings Settings){
        this.ThrowIfDisposed();
        if(!Settings.IsEnabled){Settings=default;}
        if(this.PixelLookSettings==Settings){return;}
        this.PixelLookSettings=Settings;
        this.ApplyTargetSizes(this.OutputWidth,this.OutputHeight);
    }
    /// <summary>粗く描くときに、できた絵を出力へ写す位置。使わないときは出力の全体。</summary>
    private PixelLookLayout OutputLayout=>this.PixelLookSettings.IsEnabled
        ?PixelLook.Layout(this.OutputWidth,this.OutputHeight,this.PixelLookSettings.Width,this.PixelLookSettings.Height)
        :new(1,0,0,this.OutputWidth,this.OutputHeight);
    /// <param name="ViewShift">打ち消したい、視点のずれ（クリップ空間）。</param>
    private void SetOutputViewport(Vector2 ViewShift=default){
        var Layout=this.OutputLayout;
        var Area=new D3D12_VIEWPORT{TopLeftX=Layout.X-ViewShift.X*0.5f*Layout.Width,TopLeftY=Layout.Y+ViewShift.Y*0.5f*Layout.Height,Width=Layout.Width,Height=Layout.Height,MaxDepth=1f};
        var Clip=new RECT{left=Math.Max(0,Layout.X),top=Math.Max(0,Layout.Y),
            right=Math.Min(this.OutputWidth,Layout.X+Layout.Width),bottom=Math.Min(this.OutputHeight,Layout.Y+Layout.Height)};
        this.CommandList->RSSetViewports(1,&Area);
        this.CommandList->RSSetScissorRects(1,&Clip);
    }

    public void Resize(int Width,int Height){
        if(Width<=0||Height<=0){
            this.SizeIsZero=true;
            return;
        }

        this.SizeIsZero=false;

        if(this.OutputWidth==Width&&this.OutputHeight==Height){
            return;
        }

        this.ApplyTargetSizes(Width,Height);
    }
    /// <summary>出力の大きさと、描く大きさを合わせて作り直す。描く大きさだけが変わるときは、窓の画像は作り直さない。</summary>
    private void ApplyTargetSizes(int NewOutputWidth,int NewOutputHeight){
        var Width=NewOutputWidth;
        var Height=NewOutputHeight;
        if(this.PixelLookSettings.IsEnabled){
            Width=this.PixelLookSettings.Width;
            Height=this.PixelLookSettings.Height;
        }
        var OutputChanged=this.OutputWidth!=NewOutputWidth||this.OutputHeight!=NewOutputHeight;
        if(!OutputChanged&&this.Width==Width&&this.Height==Height){
            return;
        }
        this.SceneHoldRule.Forget();
        this.OutputWidth=NewOutputWidth;
        this.OutputHeight=NewOutputHeight;

        this.WaitForGpuIdle();

        // ADR-0003 §8を参照。ResizeBuffersによりスワップチェーンの
        // バックバッファインデックスの巡回がリセットされる。何もしないとスロットごとのフェンス値とずれる。
        var SyncedFenceValue=this.FenceValues[this.FrameIndex];
        for(var I=0;I<FrameCount;I++){
            this.FenceValues[I]=SyncedFenceValue;
        }

        if(OutputChanged){
            for(var I=0;I<FrameCount;I++){
                if(this.BackBuffers[I]!=null){
                    _=this.BackBuffers[I]->Release();
                    this.BackBuffers[I]=null;
                }
            }
            this.ReleaseReadbackBuffer();
            this.FrameReadback?.ReleaseImages();
        }
        this.ReleaseForwardPlusTileBuffer();

        if(this.DepthBuffer!=null){
            _=this.DepthBuffer->Release();
            this.DepthBuffer=null;
        }

        if(this.SceneDistanceBuffer!=null){
            _=this.SceneDistanceBuffer->Release();
            this.SceneDistanceBuffer=null;
        }
        if(this.HdrColorBuffer!=null){
            _=this.HdrColorBuffer->Release();
            this.HdrColorBuffer=null;
        }

        if(OutputChanged){
            D3D12Diagnostics.EnsureSuccess(this.SwapChain->ResizeBuffers(FrameCount,(uint)NewOutputWidth,(uint)NewOutputHeight,BackBufferFormat,0),
                "IDXGISwapChain3::ResizeBuffers","resizing the swap chain");
            this.CreateRenderTargetViews();
        }
        this.CreateDepthBuffer(Width,Height);
        this.CreateHdrColorBuffer(Width,Height);
        this.CreateSceneDistanceBuffer(Width,Height);
        this.CreateForwardPlusTileBuffer(Width,Height);
        this.WriteBlendDescriptors();
        // 新しい画像が、解放した画像と同じアドレスになることがある。アドレスで見分ける側に、ビューを必ず書き直させる。
        this.Atmosphere?.InvalidateSceneDescriptors();
        this.ShadowRequests?.InvalidateSceneDescriptors();
        this.HiZ?.InvalidateSceneDescriptors();
        this.AmbientOcclusion?.InvalidateSceneDescriptors();
        if(this.Lumen is not null){
            // GPUはアイドル状態。次のLumenフレームが新サイズのターゲットを作るまで、Stageのt16／t17ビューをnullに戻す。
            this.Lumen.ReleaseScreen();
            this.WriteEnvironmentDescriptors();
        }
        if(this.AmbientOcclusion is {Generation:>0}){
            this.AmbientOcclusion.EnsureSize(Width,Height,this.SceneDistanceBuffer);
        }
        if(OutputChanged){this.FrameIndex=this.SwapChain->GetCurrentBackBufferIndex();}
        this.UpdateViewportAndScissor(Width,Height);
        this.RebuildEffectiveCameraPreviews();
    }
}
