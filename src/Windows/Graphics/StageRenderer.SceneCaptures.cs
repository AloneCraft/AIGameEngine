using System.Numerics;
using System.Runtime.CompilerServices;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static CSharpGameEngine.Rendering.Pipeline.StageGpuLayouts;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D_PRIMITIVE_TOPOLOGY;
using static TerraFX.Interop.Windows.Windows;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>
/// 描画先テクスチャ（<see cref="RenderSceneCapture"/>）。主な描画の直前に、主な描画と同じ HDR 色・距離・深度の左上を借りて描き、材質の画像へ写す。
/// 借りた描画先は、すぐ後の主な描画が消してから使う。窓より大きい画像は、窓に入る大きさで描いて引き伸ばす。
/// </summary>
public sealed unsafe partial class StageRenderer {
    private const int FirstCapturePass=1+RenderCameraPreview.MaximumCount;
    private readonly List<RenderSceneCapture>SceneCaptures=[];
    private int NextSceneCapture;
    internal void SetSceneCaptures(ReadOnlySpan<RenderSceneCapture>Captures){
        this.ThrowIfDisposed();
        foreach(var Capture in Captures){
            if(!Capture.View.IsValid||!Capture.Target.IsRenderTarget){ throw new ArgumentException("A scene capture needs a validated view and a render target texture.",nameof(Captures)); }
        }
        this.SceneCaptures.Clear();
        this.SceneCaptures.AddRange(Captures);
    }
    private void RecordSceneCaptures(){
        this.RecordScreenPanels();
        this.RecordCompute();
        this.RecordCanvases();
        this.RecordDistantScene();
        if(this.SceneCaptures.Count==0||this.PresentationMode!=RenderPresentationMode.Lit||this.DirectionalShadows.Compare){ return; }
        var Count=Math.Min(this.SceneCaptures.Count,RenderSceneCapture.MaximumPerFrame);
        for(var Index=0;Index<Count;Index++){
            this.RecordSceneCapture(this.SceneCaptures[(this.NextSceneCapture+Index)%this.SceneCaptures.Count],Index);
        }
        this.NextSceneCapture=(this.NextSceneCapture+Count)%this.SceneCaptures.Count;
    }
    private void RecordSceneCapture(in RenderSceneCapture Capture,int Index){
        // どの材質も使っていない画像は、描画器に無い。
        if(!this.ResidentTextures.TryGetValue((Capture.Target.ContentHash,RenderTextureColorSpace.Srgb),out var Resident)){ return; }
        var Texture=(ID3D12Resource*)Resident;
        var Shrink=MathF.Min(1f,MathF.Min((float)this.Width/Capture.Target.Width,(float)this.Height/Capture.Target.Height));
        var Width=Math.Max((int)(Capture.Target.Width*Shrink),1);
        var Height=Math.Max((int)(Capture.Target.Height*Shrink),1);
        var View=Capture.View;
        this.BeginCapture(View,FirstCapturePass+Index,Width,Height,out var Constants,out var Viewport,out var Area);
        this.DrawObjects(-1,StagePipelines.Lit,Proxy:true);
        if(this.EnvironmentSettings.Atmosphere is not null&&Matrix4x4.Invert(View.AuxiliaryViewProjection,out var Inverse)){
            this.Atmosphere!.CompositeSky(this.CommandList,this.FrameIndex,this.CurrentAtmosphereFrame with {
                InverseViewProjection=Inverse,CameraPosition=View.CameraPosition,CameraAltitudeMeters=this.CameraAltitudeMeters+View.CameraPosition.Y-this.CurrentCameraPosition.Y,
            },this.SceneDistanceBuffer,this.HdrColorBuffer,Width,Height,this.AutoExposureActive,Index+1);
        }
        this.DrawBlendedSurfaces(View.CameraPosition,Constants,this.CaptureLightListAddress,Viewport,Area);
        this.CopyCapture(Texture,Capture.Target.Width,Capture.Target.Height,(float)Width/this.Width,(float)Height/this.Height);
    }
    /// <summary>主な描画の描画先の左上を消し、別のカメラで物を描ける状態にする。色は描画先の状態になる。</summary>
    private void BeginCapture(in RenderView View,int Pass,int Width,int Height,out ulong Constants,out D3D12_VIEWPORT UsedViewport,out RECT UsedArea){
        this.WriteCaptureConstants(View,Pass,Width,Height);
        this.WriteCaptureLights();
        Constants=this.GetFrameConstantsAddress(this.FrameIndex,Pass);
        var Barrier=D3D12_RESOURCE_BARRIER.InitTransition(this.HdrColorBuffer,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,D3D12_RESOURCE_STATE_RENDER_TARGET);
        this.CommandList->ResourceBarrier(1,&Barrier);
        var Hdr=this.HdrRenderTargetHandle;
        D3D12_CPU_DESCRIPTOR_HANDLE Distance=new(this.RtvHeap->GetCPUDescriptorHandleForHeapStart(),FrameCount+1,this.RtvDescriptorSize);
        var Depth=this.DsvHeap->GetCPUDescriptorHandleForHeapStart();
        RECT Area=new(){ right=Width,bottom=Height };
        D3D12_VIEWPORT Viewport=new(){ Width=Width,Height=Height,MaxDepth=1f };
        this.CommandList->OMSetRenderTargets(2,&Hdr,TRUE,&Depth);
        var Background=this.BackgroundClearVector;
        var Nothing=Vector4.Zero;
        this.CommandList->ClearRenderTargetView(Hdr,(float*)&Background,1,&Area);
        this.CommandList->ClearRenderTargetView(Distance,(float*)&Nothing,1,&Area);
        this.CommandList->ClearDepthStencilView(Depth,D3D12_CLEAR_FLAGS.D3D12_CLEAR_FLAG_DEPTH,1f,0,1,&Area);
        this.BindMainPassState(this.PipelineState,Constants);
        this.CommandList->SetGraphicsRootShaderResourceView(4,this.CaptureLightListAddress);
        this.CommandList->RSSetViewports(1,&Viewport);
        this.CommandList->RSSetScissorRects(1,&Area);
        this.CommandList->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        (UsedViewport,UsedArea)=(Viewport,Area);
    }
    private ulong CaptureLightListAddress=>this.GetForwardPlusTileListAddress(this.FrameIndex)+this.ForwardPlusTileFrameSize-ForwardPlusTileRecordStride;
    /// <summary>主な描画の光の一覧は主カメラの画面の区切りごとなので、別のカメラでは全部の局所光を 1 つの区切りとして渡す。</summary>
    private void WriteCaptureLights(){
        var Record=(uint*)(this.ForwardPlusTileFrameSlot(this.FrameIndex)+this.ForwardPlusTileFrameSize-ForwardPlusTileRecordStride);
        var Count=Math.Min(this.LocalLightCount,MaxLightsPerForwardPlusTile);
        Record[0]=(uint)Count;
        for(var Light=0;Light<Count;Light++){ Record[Light+1]=(uint)Light; }
    }
    private void WriteCaptureConstants(in RenderView View,int Pass,int Width,int Height){
        var Target=this.FrameSlot(this.FrameIndex,Pass);
        Unsafe.CopyBlock(Target,this.FrameSlot(this.FrameIndex),FrameConstantsSize);
        *(Matrix4x4*)(Target+FrameViewProjectionOffset)=View.ViewProjection;
        *(Vector4*)(Target+FrameCameraPositionOffset)=new Vector4(View.CameraPosition,0f);
        *(Matrix4x4*)(Target+FrameInverseViewProjectionOffset)=View.InverseViewProjection;
        *(Vector4*)(Target+FrameViewportSizeOffset)=new Vector4(Width,Height,1f/Width,1f/Height);
        *(Vector4*)(Target+FrameDepthEncoding0Offset)=View.Depth.Packet0;
        *(Vector4*)(Target+FrameDepthEncoding1Offset)=View.Depth.Packet1;
        // 画面から求めた遮蔽と間接光は、主カメラの画素にしか合わない。
        *(float*)(Target+FrameAmbientOcclusionOffset)=0f;
        *(Vector4*)(Target+FrameLumenParamsOffset)=Vector4.Zero;
        // 光の筋は主カメラの絵にだけ描く。
        *(Vector4*)(Target+FrameVolumetricFogParamsOffset)=Vector4.Zero;
        var Grid=(uint*)(Target+FrameForwardPlusGridOffset);
        Grid[0]=1;
        Grid[1]=1;
        Grid[2]=1u<<20;
        if(this.EnvironmentSettings.Fog is { }Fog){
            *(float*)(Target+FramePhysicalFogParamsOffset)=Fog.RayOriginTerms(this.CameraAltitudeMeters+View.CameraPosition.Y-this.CurrentCameraPosition.Y);
        }
    }
    private void CopyCapture(ID3D12Resource*Texture,int Width,int Height,float UsedWidth,float UsedHeight){
        var Barriers=stackalloc D3D12_RESOURCE_BARRIER[2];
        Barriers[0]=D3D12_RESOURCE_BARRIER.InitTransition(this.HdrColorBuffer,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
        Barriers[1]=D3D12_RESOURCE_BARRIER.InitTransition(Texture,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,D3D12_RESOURCE_STATE_RENDER_TARGET);
        this.CommandList->ResourceBarrier(2,Barriers);
        D3D12_CPU_DESCRIPTOR_HANDLE Target=new(this.RtvHeap->GetCPUDescriptorHandleForHeapStart(),FrameCount+2,this.RtvDescriptorSize);
        D3D12_RENDER_TARGET_VIEW_DESC Desc=new(){ Format=BackBufferFormat,ViewDimension=D3D12_RTV_DIMENSION.D3D12_RTV_DIMENSION_TEXTURE2D };
        this.Device!.Device->CreateRenderTargetView(Texture,&Desc,Target);
        this.CommandList->OMSetRenderTargets(1,&Target,FALSE,null);
        this.CommandList->SetGraphicsRootSignature(this.PostProcessRootSignature);
        this.CommandList->SetPipelineState(this.ResolvePipelineState(StagePipelines.SceneCaptureCopy));
        var Heap=this.HdrSrvHeap;
        this.CommandList->SetDescriptorHeaps(1,&Heap);
        this.CommandList->SetGraphicsRootDescriptorTable(0,this.HdrSrvHeap->GetGPUDescriptorHandleForHeapStart());
        var Used=stackalloc float[4]{ UsedWidth,UsedHeight,0.5f/this.Width,0.5f/this.Height };
        this.CommandList->SetGraphicsRoot32BitConstants(1,4,Used,0);
        D3D12_VIEWPORT Viewport=new(){ Width=Width,Height=Height,MaxDepth=1f };
        RECT Area=new(){ right=Width,bottom=Height };
        this.CommandList->RSSetViewports(1,&Viewport);
        this.CommandList->RSSetScissorRects(1,&Area);
        this.CommandList->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        this.CommandList->DrawInstanced(3,1,0,0);
        Barriers[0]=D3D12_RESOURCE_BARRIER.InitTransition(Texture,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
        this.CommandList->ResourceBarrier(1,Barriers);
    }
}
