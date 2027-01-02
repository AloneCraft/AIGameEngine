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
    /// <summary>
    /// テスト専用：次フレーム以降、メインパスの描画をGPUタイムスタンプで囲む。プレゼンテーションの待ち時間ではなく、
    /// GPU時間を性能の証拠として計測する（M0099）。
    /// </summary>
    internal void EnableMainPassTimingForTesting(){
        this.ThrowIfDisposed();
        if(this.MainPassTimestampHeap!=null){return;}
        D3D12_QUERY_HEAP_DESC Desc=new(){Type=D3D12_QUERY_HEAP_TYPE.D3D12_QUERY_HEAP_TYPE_TIMESTAMP,Count=FrameCount*2};
        ID3D12QueryHeap*Heap;
        D3D12Diagnostics.EnsureSuccess(this.Device!.Device->CreateQueryHeap(&Desc,__uuidof<ID3D12QueryHeap>(),(void**)&Heap),
            "ID3D12Device::CreateQueryHeap","creating the main-pass timestamp heap");
        var Readback=new StageFeedbackReadback(this.Device,FrameCount,2*sizeof(ulong),"main-pass timestamp");
        ulong Frequency;
        D3D12Diagnostics.EnsureSuccess(this.Device.CommandQueue->GetTimestampFrequency(&Frequency),"ID3D12CommandQueue::GetTimestampFrequency","reading the timestamp frequency");
        this.MainPassTimestampHeap=Heap;
        this.MainPassTimestampReadback=Readback;
        this.MainPassTimestampFrequency=Frequency;
    }

    /// <summary>テスト専用：最後に計測したフレームのメインパス描画にかかったGPU時間（ミリ秒）。GPUの完了後に読み取る。</summary>
    internal float ReadMainPassGpuMillisecondsForTesting(){
        this.ThrowIfDisposed();
        if(this.MainPassTimestampReadback==null||this.LastTimedFrameIndex==uint.MaxValue){
            throw new InvalidOperationException("Main-pass timing is not enabled or no frame has been timed yet.");
        }
        this.WaitForGpuIdle();
        Span<ulong>Stamps=stackalloc ulong[2];
        if(!this.MainPassTimestampReadback.TryRead(this.LastTimedFrameIndex,Stamps)){return 0f;}
        return Stamps[1]>=Stamps[0]?(Stamps[1]-Stamps[0])*1000f/this.MainPassTimestampFrequency:0f;
    }

    /// <summary>テスト専用のメイン深度バッファのコピー。GPU完了後に読み取る（行優先、width x height）。</summary>
    internal float[]ReadDepthForTesting(){
        this.ThrowIfDisposed();
        this.WaitForGpuIdle();
        var (Data,RowPitch,Width,Height)=GpuTextureReadback.Read(this.Device!,this.DepthBuffer,D3D12_RESOURCE_STATE_DEPTH_WRITE);
        var Result=new float[Width*Height];
        fixed(byte*Bytes=Data){
            for(var Y=0;Y<Height;Y++){
                new ReadOnlySpan<float>(Bytes+Y*RowPitch,Width).CopyTo(Result.AsSpan(Y*Width,Width));
            }
        }
        return Result;
    }

    /// <summary>テスト専用の物理レイ距離。プレビュー描画をまたいで保持する（行優先）。</summary>
    internal float[]ReadSceneDistancesForTesting(){
        this.ThrowIfDisposed();
        this.WaitForGpuIdle();
        var (Data,RowPitch,Width,Height)=GpuTextureReadback.Read(this.Device!,this.SceneDistanceBuffer,D3D12_RESOURCE_STATE_RENDER_TARGET);
        var Result=new float[Width*Height];
        fixed(byte*Bytes=Data){
            for(var Y=0;Y<Height;Y++){
                new ReadOnlySpan<float>(Bytes+Y*RowPitch,Width).CopyTo(Result.AsSpan(Y*Width,Width));
            }
        }
        return Result;
    }

    /// <summary>スキニングメッシュの現在の頂点（位置、法線、接線、UV。1頂点48バイト）のテスト専用コピー。</summary>
    internal byte[]ReadSkinnedVerticesForTesting(int MeshIndex){
        this.WaitForGpuIdle();
        return this.Skinning!.ReadSkinnedVerticesForTesting(MeshIndex);
    }

    /// <summary>計画を決める、この描画面の今の状態（表示モード、選択、影の比較、物理空、自動露出、実解像度）。</summary>
    public StageFrameInputs FrameInputs=>new(
        this.PresentationMode,
        this.SelectedObjectCount>0,
        this.ShadowSettings.Compare,
        this.EnvironmentSettings.Atmosphere is not null,
        this.AutoExposureActive,
        this.SceneHold,
        (uint)Math.Max(1,this.Width),
        (uint)Math.Max(1,this.Height),
        (uint)Math.Max(1,this.OutputWidth),
        (uint)Math.Max(1,this.OutputHeight),
        (uint)ShadowAtlasSizePixels,
        (uint)this.ShadowAtlasHeight);
    /// <summary>光源の計画に要る、描画面の今のビュー（主ビューのビュー投影、カスケード用の逆行列を取れるビュー投影、カメラの位置、Forward+ のタイル）。</summary>
    public StageLightPlanInputs LightPlanInputs=>new(this.CurrentViewProjection,this.InvertibleViewProjection,this.CurrentCameraPosition,
        this.Width,this.Height,this.ForwardPlusTileCountX,this.ForwardPlusTileCountY,ForwardPlusTileSizePixels,this.EmissionInIndirectLight,this.ShadowAnchor,
        this.ShadowSettings.CascadeDistanceMeters,this.ShadowSettings.CascadeResolution);
    /// <summary>プロファイラに出す、パスごとの区間の名前。</summary>
    private static readonly string[]PassNames=[..Enum.GetNames<StagePass>().Select(static Name=>"("+Name+")")];
    /// <summary>1 フレームの記録の途中で、パスの間で受け渡す値。</summary>
    private struct FrameRecording{
        public ID3D12PipelineState*MainPipeline;
        public StagePipelineDesc MainPipelineDesc;
        public float AutoExposureDeltaSeconds;
        public bool RanComputeAfterMainPass;
    }
    /// <summary>
    /// L4 の計画のパスを順に記録して、表示する（ADR-0087 §1-3）。パスの順と主パスの PSO は計画が決め、ここは D3D12 の命令を出すだけ。
    /// 検証用の読み戻しは計画の <see cref="StagePipelinePlanKey.Capture"/> で決まる。
    /// </summary>
    public bool Execute(StagePipelinePlan Plan,StageLightSubmissions Lights){
        ArgumentNullException.ThrowIfNull(Plan);
        ArgumentNullException.ThrowIfNull(Lights);
        this.ThrowIfDisposed();
        // 削除済みデバイスへ処理（特にタイムスタンプクエリ）を記録しないこと。そうしないとWARPが、旧世代のリソース解放後に
        // その処理を実行する可能性がある。
        D3D12Diagnostics.EnsureSuccess(this.Device!.Device->GetDeviceRemovedReason(),"ID3D12Device::GetDeviceRemovedReason","checking the device before recording a frame");
        this.TryReloadShaderArtifact();
        if(this.SizeIsZero){
            return false;
        }
        this.Lights=Lights;
        var CaptureForVerification=Plan.Key.Capture;
        var Measured=Execution.FrameRecorder.Enter("(描画の命令を作る)");
        FrameRecording Recording=new(){MainPipeline=this.ResolvePipelineState(Plan.MainPipeline),MainPipelineDesc=Plan.MainPipeline};
        ID3D12CommandAllocator*Allocator=this.CommandAllocators[this.FrameIndex];
        D3D12Diagnostics.EnsureSuccess(Allocator->Reset(),"ID3D12CommandAllocator::Reset","resetting the frame command allocator");
        D3D12Diagnostics.EnsureSuccess(this.CommandList->Reset(Allocator,Recording.MainPipeline),"ID3D12GraphicsCommandList::Reset","resetting the graphics command list");
        this.PassTimings?.Begin(this.CommandList,this.FrameIndex,this.Width,this.Height);
        this.StaticBuffers!.Record(this.CommandList);
        foreach(var Pass in Plan.Passes){
            var MeasuredPass=Execution.FrameRecorder.Enter(PassNames[(int)Pass]);
            switch(Pass){
                case StagePass.Skinning:this.RecordSkinning(ref Recording);break;
                case StagePass.SceneUpload:this.RecordSceneUpload();break;
                case StagePass.FramePreparation:this.RecordFramePreparation();break;
                case StagePass.ShadowAtlas:this.RecordShadowAtlas();break;
                case StagePass.VirtualShadows:this.RecordVirtualShadows();break;
                case StagePass.FrameConstants:this.RecordFrameConstants(ref Recording);break;
                case StagePass.AutoExposureInitialize:this.RecordAutoExposureInitialize();break;
                case StagePass.GlobalDistanceField:this.UpdateGlobalDistanceField();break;
                case StagePass.GlobalIllumination:this.RenderGlobalIlluminationProbes();break;
                case StagePass.Lumen:this.RenderLumen();break;
                case StagePass.AmbientOcclusion:this.RenderAmbientOcclusion();break;
                case StagePass.VirtualGeometrySelection:this.RecordVirtualGeometrySelection(ref Recording);break;
                case StagePass.SceneCaptures:this.RecordSceneCaptures();break;
                case StagePass.MainPass:this.RecordMainPass(ref Recording,ShadowComparison:false);break;
                case StagePass.ShadowComparison:this.RecordMainPass(ref Recording,ShadowComparison:true);break;
                case StagePass.SkyComposite:this.RecordSkyComposite(ref Recording);break;
                case StagePass.BlendedSurfaces:this.RecordBlendedSurfaces(ref Recording);break;
                case StagePass.ExposureMetering:this.RecordExposureMetering(ref Recording);break;
                case StagePass.LumenSceneCopy:this.RecordLumenSceneCopy(ref Recording);break;
                case StagePass.ScreenEffects:this.RecordScreenEffects(ref Recording);break;
                case StagePass.RestoreMainBindings:this.RecordRestoreMainBindings(ref Recording);break;
                case StagePass.CameraPreviews:this.RenderCameraPreviews(this.HdrRenderTargetHandle,this.DsvHeap->GetCPUDescriptorHandleForHeapStart());break;
                case StagePass.PostProcess:this.RecordPostProcess();break;
                case StagePass.Overlay:this.RenderOverlay();break;
                case StagePass.KeepScene:this.RecordKeepScene();break;
                case StagePass.HeldScene:this.RecordHeldScene();break;
                case StagePass.ScreenLayer:this.DrawScreenLayer();break;
                case StagePass.Capture:this.RecordCapture();break;
                case StagePass.PresentTransition:this.RecordPresentTransition();break;
                default:throw new ArgumentOutOfRangeException(nameof(Plan),Pass,"The Stage executor has no such pass.");
            }
            this.PassTimings?.Mark(this.CommandList,Pass.ToString());
            Execution.FrameRecorder.Leave(MeasuredPass);
        }
        this.RestoreView();
        this.SceneHoldRule.Settle(Plan.Key.Inputs.Hold);
        this.PassTimings?.End(this.CommandList);
        D3D12Diagnostics.EnsureSuccess(this.CommandList->Close(),"ID3D12GraphicsCommandList::Close","closing the frame command list");
        Execution.FrameRecorder.Leave(Measured);

        Measured=Execution.FrameRecorder.Enter("(描画の命令を送る)");
        ID3D12CommandList*CommandListBase=(ID3D12CommandList*)this.CommandList;
        this.Device!.CommandQueue->ExecuteCommandLists(1,&CommandListBase);
        Execution.FrameRecorder.Leave(Measured);
        // 表示の手続きは、画面の更新か GPU が追いつくまで戻らないことがある。計算の時間とは分ける。
        Measured=Execution.FrameRecorder.Enter("(画面と GPU を待つ)",Waits:true);

        // 画素を渡すときは窓の画像に描いていない。表示の手続きは GPU を待たせるので、省く。
        if(this.FrameReader is null){
            // 段ごとの時間を測る間は、画面の更新を待たない。待つと GPU のクロックが下がり、時間が延びる。
            var Interval=1u;
            if(this.PassTimings is not null){Interval=0;}
            D3D12Diagnostics.EnsureSuccess(this.SwapChain->Present(Interval,0),"IDXGISwapChain3::Present","presenting the frame");
        }

        var SubmittedSlot=this.FrameIndex;
        this.FrameReadback!.Submit(SubmittedSlot,this.Fence,this.FenceValues[SubmittedSlot]);
        this.PassTimings?.MarkCpu("(送信と表示)");
        this.MoveToNextFrame();
        this.PassTimings?.MarkCpu("(GPU を待つ)");
        Execution.FrameRecorder.Leave(Measured);
        this.Device.PollDebugMessages();
        this.FramesRendered++;
        this.LumenActiveLastFrame=this.LumenActiveThisFrame;

        // 追加した光源はこのフレームだけ有効。光源のフレームは、表示を確かめた呼び出し側が閉じる（StageLightSubmissions.EndFrame）。
        this.PointShadowAtlasProjections.Clear();
        this.SpotShadowAtlasProjections.Clear();
        this.AreaShadowAtlasProjections.Clear();
        this.DroppedTileLightReferencesLastFrame=this.DroppedTileLightReferencesThisFrameValue;
        this.DroppedTileLightReferencesThisFrameValue=0;

        if(this.FrameReader is {}Reader){
            // 次に使う枠のコマは、MoveToNextFrame が完了を待ってある。今送ったコマは待たない。
            this.ReadShadowTimings(this.FrameIndex);
            this.FrameReadback.Deliver(this.FrameIndex,(long)this.FramesRendered-1L,Reader);
            this.PassTimings?.MarkCpu("(画素の写し)");
        }else if(CaptureForVerification){
            Measured=Execution.FrameRecorder.Enter("(画面と GPU を待つ)",Waits:true);
            this.WaitForGpuIdle();
            Execution.FrameRecorder.Leave(Measured);
            this.ReadShadowTimings(SubmittedSlot);
            this.LastCapturedFrame=this.ReadBackCapturedFrame();
        }
        return true;
    }
    /// <summary>HDR の色と距離の 2 つの描画先の先頭（主パスとカメラプレビューが使う）。</summary>
    private D3D12_CPU_DESCRIPTOR_HANDLE HdrRenderTargetHandle=>new(this.RtvHeap->GetCPUDescriptorHandleForHeapStart(),FrameCount,this.RtvDescriptorSize);
    private void UseDynamicVertices(int MeshIndex,ulong Address){
        if(this.Skinning!.IsSkinned(MeshIndex)){this.Skinning.SetRest(MeshIndex,Address);}else{this.VertexBufferViews[MeshIndex].BufferLocation=Address;}
    }
    private void UseSkinnedVertices(int MeshIndex,ulong Address)=>this.VertexBufferViews[MeshIndex].BufferLocation=Address;
    private void RecordSkinning(ref FrameRecording Recording){
        this.DynamicMeshes!.Record(this.FrameIndex,this.UseDynamicVertices);
        if(this.Skinning is{HasMeshes:true}){
            this.Skinning.Record(this.CommandList,this.FrameIndex,this.EnvironmentSettings.Effects is{NeedsMotion:true},this.UseSkinnedVertices);
            this.CommandList->SetPipelineState(Recording.MainPipeline);
        }
        if(this.Instancing!.Record(this.CommandList,this.FrameIndex)){
            this.CommandList->SetPipelineState(Recording.MainPipeline);
        }
    }
    private void RecordFramePreparation(){
        this.LumenActiveThisFrame=this.LumenWanted;
        if(!this.LumenActiveThisFrame){
            this.Lumen!.InvalidateHistory();
        }
        this.Atmosphere!.SkyRadianceMapRequested=this.LumenActiveThisFrame;
        this.ReadShadowTimings();
        this.PrepareDirectionalLights(this.FrameIndex);
        this.PrepareForwardPlusLocalLights(this.FrameIndex);
        this.PrepareLocalShadowAtlasProjections(this.FrameIndex);
    }
    private void RecordShadowAtlas(){
        this.ShadowTimestamp(0);
        this.RenderShadowAtlasProjections();
        this.ShadowTimestamp(1);
    }
    private void RecordVirtualShadows(){
        this.ShadowTimestamp(2);
        this.PrepareVirtualShadows();
        this.ShadowTimestamp(3);
        this.CommandList->ResolveQueryData(this.ShadowTimestampHeap,D3D12_QUERY_TYPE.D3D12_QUERY_TYPE_TIMESTAMP,this.FrameIndex*4,4,this.ShadowTimestampReadback!.Resource,this.ShadowTimestampReadback.SlotOffset(this.FrameIndex));
        this.ShadowTimestampReadback.MarkWritten(this.FrameIndex);
    }
    private void RecordFrameConstants(ref FrameRecording Recording){
        this.ShiftView();
        // A presentation-only frame can reuse the current view without submitting a new camera.
        this.WriteViewProjection(this.FrameIndex,this.CurrentViewProjection);
        this.WriteCameraPosition(this.FrameIndex,this.CurrentCameraPosition);
        this.WriteAmbientLight(this.FrameIndex,this.CurrentAmbientColor);
        this.WriteFog(this.FrameIndex,this.CurrentFog);
        this.WriteViewDepth(this.FrameIndex);
        this.PrepareCameraPreviewConstants(this.FrameIndex);
        this.WriteExposure(this.FrameIndex,this.CurrentCameraEv100);
        this.PrepareEnvironment(this.FrameIndex);
        Recording.AutoExposureDeltaSeconds=this.NextAutoExposureDeltaSeconds();
    }
    private void RecordAutoExposureInitialize(){
        if(!this.AutoExposureActive){
            this.AutoExposureInitialized=false;
        }else if(!this.AutoExposureInitialized){
            this.AutoExposureStage!.RecordInitialize(this.CommandList,this.EnvironmentSettings.Exposure);
            this.AutoExposureInitialized=true;
        }
    }
    private void RecordMainPass(ref FrameRecording Recording,bool ShadowComparison){
        D3D12_RESOURCE_BARRIER ToHdrRenderTarget=D3D12_RESOURCE_BARRIER.InitTransition(this.HdrColorBuffer,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,D3D12_RESOURCE_STATE_RENDER_TARGET);
        this.CommandList->ResourceBarrier(1,&ToHdrRenderTarget);

        D3D12_CPU_DESCRIPTOR_HANDLE HdrRtvHandle=this.HdrRenderTargetHandle;
        D3D12_CPU_DESCRIPTOR_HANDLE DsvHandle=this.DsvHeap->GetCPUDescriptorHandleForHeapStart();
        this.CommandList->OMSetRenderTargets(2,&HdrRtvHandle,TRUE,&DsvHandle);
        D3D12_CPU_DESCRIPTOR_HANDLE DistanceRtv=new(this.RtvHeap->GetCPUDescriptorHandleForHeapStart(),FrameCount+1,this.RtvDescriptorSize);
        var ClearDistance=Vector4.Zero;
        this.CommandList->ClearRenderTargetView(DistanceRtv,(float*)&ClearDistance,0,null);

        Vector4 ClearColor=this.BackgroundClearVector;
        this.CommandList->ClearRenderTargetView(HdrRtvHandle,(float*)&ClearColor,0,null);
        this.CommandList->ClearDepthStencilView(DsvHandle,D3D12_CLEAR_FLAGS.D3D12_CLEAR_FLAG_DEPTH,1.0f,0,0,null);

        this.BindMainPassState(Recording.MainPipeline);

        fixed(D3D12_VIEWPORT*PViewport=&this.Viewport)
        fixed(RECT*PScissorRect=&this.ScissorRect){
            this.CommandList->RSSetViewports(1,PViewport);
            this.CommandList->RSSetScissorRects(1,PScissorRect);
        }

        this.CommandList->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);

        if(this.MainPassTimestampHeap!=null){
            this.CommandList->EndQuery(this.MainPassTimestampHeap,D3D12_QUERY_TYPE.D3D12_QUERY_TYPE_TIMESTAMP,this.FrameIndex*2);
        }
        if(ShadowComparison){this.DrawShadowComparison(Recording.MainPipelineDesc);}
        else{this.DrawMainPassObjects(ref Recording);}
        if(this.MainPassTimestampHeap!=null){
            this.CommandList->EndQuery(this.MainPassTimestampHeap,D3D12_QUERY_TYPE.D3D12_QUERY_TYPE_TIMESTAMP,this.FrameIndex*2+1);
            this.CommandList->ResolveQueryData(this.MainPassTimestampHeap,D3D12_QUERY_TYPE.D3D12_QUERY_TYPE_TIMESTAMP,
                this.FrameIndex*2,2,this.MainPassTimestampReadback!.Resource,this.MainPassTimestampReadback.SlotOffset(this.FrameIndex));
            this.MainPassTimestampReadback.MarkWritten(this.FrameIndex);
            this.LastTimedFrameIndex=this.FrameIndex;
        }
        if(!ShadowComparison){
            this.RecordHiZAfterMainPass(ref Recording);
        }
        this.RecordVirtualShadowRequests(ref Recording);
    }
    private void RecordSkyComposite(ref FrameRecording Recording){
        if(this.EnvironmentSettings.Atmosphere is not null){
            this.Atmosphere!.CompositeSky(this.CommandList,this.FrameIndex,this.CurrentAtmosphereFrame,this.SceneDistanceBuffer,this.HdrColorBuffer,this.Width,this.Height,this.AutoExposureActive);
            Recording.RanComputeAfterMainPass=true;
        }
    }
    /// <summary>画面を塗る材質があるか。あれば、塗った後の絵を測る。</summary>
    private bool MetersAfterScreenMaterials=>this.PresentationMode==RenderPresentationMode.Lit
        &&(this.HasScreenMaterials(MaterialProgramScreenPlace.BeforeFocus)||this.HasScreenMaterials(MaterialProgramScreenPlace.AfterFocus));
    private void RecordExposureMetering(ref FrameRecording Recording){
        if(!this.MetersAfterScreenMaterials){this.MeterExposure(ref Recording);}
    }
    private void MeterExposure(ref FrameRecording Recording){
        if(this.AutoExposureActive){
            // 同じターゲットへカメラプレビューを描画する前に測光する。
            this.AutoExposureStage!.RecordMetering(this.CommandList,this.FrameIndex,this.HdrColorBuffer,this.Width,this.Height,this.EnvironmentSettings.Exposure,Recording.AutoExposureDeltaSeconds);
            Recording.RanComputeAfterMainPass=true;
        }
    }
    private void RecordLumenSceneCopy(ref FrameRecording Recording){
        if(this.LumenActiveThisFrame){
            // M0111：照明済みフレーム（空を含み、プレビュー前の状態）を、次フレームのスクリーントレース色として使う。
            this.Lumen!.CopySceneColor(this.CommandList,this.HdrColorBuffer);
            if(this.LumenVisualization!=global::AIGameEngine.Rendering.LumenVisualization.None){
                this.Lumen.RecordVisualize(this.CommandList,this.FrameIndex,this.LumenVisualization,this.HdrColorBuffer);
                Recording.RanComputeAfterMainPass=true;
            }
        }
    }
    private void RecordRestoreMainBindings(ref FrameRecording Recording){
        if(Recording.RanComputeAfterMainPass){
            // ComputeによってグラフィックスPSOとディスクリプタヒープが置き換わるため、メインパスのバインド状態を
            // 復元してから、再びStageパイプラインでカメラプレビューを描画する。
            this.BindMainPassState(Recording.MainPipeline);
            fixed(D3D12_VIEWPORT*PViewport=&this.Viewport)
            fixed(RECT*PScissorRect=&this.ScissorRect){
                this.CommandList->RSSetViewports(1,PViewport);
                this.CommandList->RSSetScissorRects(1,PScissorRect);
            }
        }
    }
    /// <summary>できた絵を描く画像。窓へ表示するときは窓の画像、毎コマの画素を渡すときは読み戻し用の画像。どちらも COMMON（表示と同じ状態）で始まり、COMMON へ戻す。</summary>
    private ID3D12Resource*OpenOutput(out D3D12_CPU_DESCRIPTOR_HANDLE View){
        if(this.FrameReader is not null){
            return this.FrameReadback!.Open(this.FrameIndex,this.OutputWidth,this.OutputHeight,BackBufferFormat,out View);
        }
        var Index=this.SwapChain->GetCurrentBackBufferIndex();
        View=new(this.RtvHeap->GetCPUDescriptorHandleForHeapStart(),(int)Index,this.RtvDescriptorSize);
        return this.BackBuffers[Index];
    }
    private void RecordPostProcess(){
        ID3D12Resource*BackBuffer=this.OpenOutput(out var RtvHandle);
        var BarrierBuffer=stackalloc D3D12_RESOURCE_BARRIER[D3D12ResourceBarrierBatcher.Capacity];
        var Barriers=new D3D12ResourceBarrierBatcher(BarrierBuffer);
        Barriers.AddTransition(this.CommandList,this.HdrColorBuffer,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
        Barriers.AddTransition(this.CommandList,BackBuffer,D3D12_RESOURCE_STATE_PRESENT,D3D12_RESOURCE_STATE_RENDER_TARGET);
        Barriers.Flush(this.CommandList);
        this.CommandList->OMSetRenderTargets(1,&RtvHandle,FALSE,null);
        this.CommandList->SetGraphicsRootSignature(this.PostProcessRootSignature);
        this.CommandList->SetPipelineState(this.PostProcessPipelineState);
        ID3D12DescriptorHeap*PostSrvHeap=this.HdrSrvHeap;
        this.CommandList->SetDescriptorHeaps(1,&PostSrvHeap);
        this.CommandList->SetGraphicsRootDescriptorTable(0,this.HdrSrvHeap->GetGPUDescriptorHandleForHeapStart());
        var Pixel=this.PixelLookSettings;
        if(Pixel.IsEnabled){
            // 整数倍で割り切れない余りは黒にする。
            float*Black=stackalloc float[4]{0f,0f,0f,1f};
            this.CommandList->ClearRenderTargetView(RtvHandle,Black,0,null);
        }
        float*PostProcessConstants=stackalloc float[4]{
            this.EnvironmentSettings.ToneMapper==ToneMapper.UnrealFilmicSrgb?1f:0f,
            // 広いにじみは、画面の効果がもう足している。
            this.PresentationMode==RenderPresentationMode.Lit&&this.EnvironmentSettings.Effects is{HasWideBloom:true}?0f:this.EnvironmentSettings.BloomIntensity,
            // 拡大する前の色の段階数と、粗い画面の画素の中心を読む指定。
            Pixel.IsEnabled?Pixel.ColorLevels:0f,Pixel.IsEnabled?1f:0f,
        };
        this.CommandList->SetGraphicsRoot32BitConstants(1,4,PostProcessConstants,0);
        this.SetOutputViewport();

        this.CommandList->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        this.CommandList->DrawInstanced(3,1,0,0);
        // 粗い画面の絵は、画素の角が絵の一部なので、ならさない。
        if(!Pixel.IsEnabled){this.AntialiasOutput(BackBuffer);}
        this.GradeOutput(BackBuffer);
    }
    private void RecordCapture(){
        if(this.FrameReader is not null){
            this.FrameReadback!.Record(this.CommandList,this.FrameIndex,(long)this.FramesRendered);
            return;
        }
        ID3D12Resource*BackBuffer=this.OpenOutput(out _);
        this.EnsureReadbackBuffer();

        D3D12_RESOURCE_BARRIER ToCopySource=D3D12_RESOURCE_BARRIER.InitTransition(BackBuffer,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_COPY_SOURCE);
        this.CommandList->ResourceBarrier(1,&ToCopySource);

        D3D12_TEXTURE_COPY_LOCATION Dst=new(){pResource=this.ReadbackBuffer,Type=D3D12_TEXTURE_COPY_TYPE.D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT};
        Dst.PlacedFootprint=this.ReadbackFootprint;
        D3D12_TEXTURE_COPY_LOCATION Src=new(){pResource=BackBuffer,Type=D3D12_TEXTURE_COPY_TYPE.D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX};
        Src.SubresourceIndex=0;
        this.CommandList->CopyTextureRegion(&Dst,0,0,0,&Src,null);

        D3D12_RESOURCE_BARRIER ToPresent=D3D12_RESOURCE_BARRIER.InitTransition(BackBuffer,D3D12_RESOURCE_STATE_COPY_SOURCE,D3D12_RESOURCE_STATE_PRESENT);
        this.CommandList->ResourceBarrier(1,&ToPresent);
    }
    private void RecordPresentTransition(){
        ID3D12Resource*BackBuffer=this.OpenOutput(out _);
        D3D12_RESOURCE_BARRIER ToPresent=D3D12_RESOURCE_BARRIER.InitTransition(BackBuffer,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_PRESENT);
        this.CommandList->ResourceBarrier(1,&ToPresent);
    }

    private void EnsureReadbackBuffer(){
        if(this.ReadbackBuffer!=null){
            return;
        }

        D3D12_RESOURCE_DESC TextureDesc=D3D12_RESOURCE_DESC.Tex2D(BackBufferFormat,(uint)this.OutputWidth,(uint)this.OutputHeight,mipLevels:1);

        D3D12_PLACED_SUBRESOURCE_FOOTPRINT Footprint;
        ulong TotalBytes;
        this.Device!.Device->GetCopyableFootprints(&TextureDesc,0,1,0,&Footprint,null,null,&TotalBytes);

        D3D12_HEAP_PROPERTIES HeapProps=new(D3D12_HEAP_TYPE_READBACK);
        D3D12_RESOURCE_DESC BufferDesc=D3D12_RESOURCE_DESC.Buffer(TotalBytes);

        ID3D12Resource*ReadbackBuffer;
        D3D12Diagnostics.EnsureSuccess(this.Device.Device->CreateCommittedResource(&HeapProps,D3D12_HEAP_FLAG_NONE,&BufferDesc,D3D12_RESOURCE_STATE_COPY_DEST,pOptimizedClearValue:null,__uuidof<ID3D12Resource>(),(void**)&ReadbackBuffer),
            "ID3D12Device::CreateCommittedResource","creating the pixel-verification readback buffer");

        this.ReadbackBuffer=ReadbackBuffer;
        this.ReadbackBufferSize=TotalBytes;
        this.ReadbackFootprint=Footprint;
    }

    private void ReleaseReadbackBuffer(){
        if(this.ReadbackBuffer!=null){
            _=this.ReadbackBuffer->Release();
            this.ReadbackBuffer=null;
            this.ReadbackBufferSize=0;
        }
    }

    private PixelReadbackResult ReadBackCapturedFrame(){
        D3D12_RANGE ReadRange=new(){Begin=0,End=(nuint)this.ReadbackBufferSize};
        void*Mapped;
        D3D12Diagnostics.EnsureSuccess(this.ReadbackBuffer->Map(0,&ReadRange,&Mapped),"ID3D12Resource::Map","mapping the readback buffer");

        var Data=new byte[this.ReadbackBufferSize];
        fixed(byte*PData=Data){
            Unsafe.CopyBlock(PData,Mapped,(uint)this.ReadbackBufferSize);
        }

        D3D12_RANGE WrittenRange=new();
        this.ReadbackBuffer->Unmap(0,&WrittenRange);

        return new PixelReadbackResult{
            Width=this.OutputWidth,
            Height=this.OutputHeight,
            RowPitch=this.ReadbackFootprint.Footprint.RowPitch,
            Format=RenderPixelFormat.Rgba8Unorm,
            Pixels=Data,
        };
    }

    private void MoveToNextFrame(){
        var CurrentFenceValue=this.FenceValues[this.FrameIndex];
        D3D12Diagnostics.EnsureSuccess(this.Device!.CommandQueue->Signal(this.Fence,CurrentFenceValue),"ID3D12CommandQueue::Signal","signaling the frame fence");
        this.SealRetirements(CurrentFenceValue);

        this.FrameIndex=(this.FrameIndex+1)%FrameCount;

        if(this.Fence->GetCompletedValue()<this.FenceValues[this.FrameIndex]){
            D3D12Diagnostics.EnsureSuccess(this.Fence->SetEventOnCompletion(this.FenceValues[this.FrameIndex],this.FenceEvent),"ID3D12Fence::SetEventOnCompletion","waiting for the next frame slot");
            _=WaitForSingleObjectEx(this.FenceEvent,INFINITE,FALSE);
        }

        this.FenceValues[this.FrameIndex]=CurrentFenceValue+1;
    }

    private void WaitForGpuIdle(){
        if(this.Device==null||this.Fence==null){
            return;
        }
        this.GpuIdleWaitCountForTesting++;

        D3D12Diagnostics.EnsureSuccess(this.Device.CommandQueue->Signal(this.Fence,this.FenceValues[this.FrameIndex]),"ID3D12CommandQueue::Signal","signaling the GPU-idle fence");
        D3D12Diagnostics.EnsureSuccess(this.Fence->SetEventOnCompletion(this.FenceValues[this.FrameIndex],this.FenceEvent),"ID3D12Fence::SetEventOnCompletion","waiting for the GPU to go idle");
        _=WaitForSingleObjectEx(this.FenceEvent,INFINITE,FALSE);
        this.FenceValues[this.FrameIndex]++;
    }

    public void Dispose(){
        if(this.Disposed){
            return;
        }

        this.Disposed=true;
        this.ShaderArtifactMonitor?.Dispose();
        this.ShaderArtifactMonitor=null;

        try{
            this.WaitForGpuIdle();
        }catch(D3D12Exception Exception){
            // 削除／リセットされたデバイスはフェンスを通知できない。次世代のデバイスを再構築できるよう
            // ネイティブオブジェクトの解放は継続しつつ、診断ログへ失敗内容を記録する。
            System.Diagnostics.Trace.TraceWarning($"StageRenderer.Dispose: WaitForGpuIdle failed ({Exception.Api}, HRESULT=0x{Exception.NativeCode:X8}): {Exception.Message}");
        }
        this.StaticBuffers?.Release();
        this.ReleaseUploadRing();
        this.ReleaseReadbackBuffer();
        this.ReleaseForwardPlusTileBuffer();
        this.Atmosphere?.Dispose();
        this.Atmosphere=null;
        this.GlobalIllumination?.Dispose();
        this.GlobalIllumination=null;
        this.AmbientOcclusion?.Dispose();
        this.AmbientOcclusion=null;
        this.HiZ?.Dispose();
        this.HiZ=null;
        this.ShadowRequests?.Dispose();
        this.ShadowRequests=null;
        this.AutoExposureStage?.Dispose();
        this.AutoExposureStage=null;
        this.Skinning?.Dispose();
        this.Skinning=null;
        this.DynamicMeshes?.Dispose();
        this.DynamicMeshes=null;
        this.GpuEffects?.Dispose();
        this.Effects?.Dispose();
        this.Compute?.Dispose();
        this.ReleaseSurfaceValues();
        this.GpuEffects=null;
        this.Instancing?.Dispose();
        this.Instancing=null;
        this.GlobalDistanceField?.Dispose();
        this.GlobalDistanceField=null;
        this.Lumen?.Dispose();
        this.FrameReadback?.Dispose();
        this.FrameReadback=null;
        this.PassTimings?.Dispose();
        this.PassTimings=null;
        this.DisposeVirtualShadows();
        this.Lumen=null;

        if(this.FrameConstantsBuffer!=null){
            this.FrameConstantsBuffer->Unmap(0,null);
            this.FrameConstantsMapped=null;
            _=this.FrameConstantsBuffer->Release();
            this.FrameConstantsBuffer=null;
        }

        if(this.LocalLightsBuffer!=null){
            this.LocalLightsBuffer->Unmap(0,null);
            this.LocalLightsMapped=null;
            _=this.LocalLightsBuffer->Release();
            this.LocalLightsBuffer=null;
        }

        if(this.SpotShadowProjectionBuffer!=null){
            this.SpotShadowProjectionBuffer->Unmap(0,null);
            this.SpotShadowProjectionMapped=null;
            _=this.SpotShadowProjectionBuffer->Release();
            this.SpotShadowProjectionBuffer=null;
        }

        if(this.PointShadowProjectionBuffer!=null){
            this.PointShadowProjectionBuffer->Unmap(0,null);
            this.PointShadowProjectionMapped=null;
            _=this.PointShadowProjectionBuffer->Release();
            this.PointShadowProjectionBuffer=null;
        }

        if(this.AreaShadowMetadataBuffer!=null){
            this.AreaShadowMetadataBuffer->Unmap(0,null);
            this.AreaShadowMetadataMapped=null;
            _=this.AreaShadowMetadataBuffer->Release();
            this.AreaShadowMetadataBuffer=null;
        }

        if(this.AreaShadowProjectionBuffer!=null){
            this.AreaShadowProjectionBuffer->Unmap(0,null);
            this.AreaShadowProjectionMapped=null;
            _=this.AreaShadowProjectionBuffer->Release();
            this.AreaShadowProjectionBuffer=null;
        }

        this.ReleaseSceneTables();
        this.ReleaseVirtualGeometry();
        this.ReleaseScreenResources();
        if(this.OverlayVertexBuffer!=null){
            this.OverlayVertexBuffer->Unmap(0,null);
            this.OverlayVertexMapped=null;
            _=this.OverlayVertexBuffer->Release();
            this.OverlayVertexBuffer=null;
        }

        if(this.ShadowConstantsBuffer!=null){
            this.ShadowConstantsBuffer->Unmap(0,null);
            this.ShadowConstantsMapped=null;
            _=this.ShadowConstantsBuffer->Release();
            this.ShadowConstantsBuffer=null;
        }

        if(this.SceneDistanceBuffer!=null){
            _=this.SceneDistanceBuffer->Release();
            this.SceneDistanceBuffer=null;
        }
        if(this.HdrColorBuffer!=null){
            _=this.HdrColorBuffer->Release();
            this.HdrColorBuffer=null;
        }

        if(this.HdrSrvHeap!=null){
            _=this.HdrSrvHeap->Release();
            this.HdrSrvHeap=null;
        }

        if(this.SrvHeap!=null){
            _=this.SrvHeap->Release();
            this.SrvHeap=null;
        }

        this.ReleaseOwnedMaterialTextures();

        for(var I=0;I<this.IndexBuffers.Length;I++){
            if(this.IndexBuffers[I]!=null){
                _=this.IndexBuffers[I]->Release();
                this.IndexBuffers[I]=null;
            }
        }

        for(var I=0;I<this.VertexBuffers.Length;I++){
            if(this.VertexBuffers[I]!=null){
                _=this.VertexBuffers[I]->Release();
                this.VertexBuffers[I]=null;
            }
        }

        this.ReleaseAllPipelineStates();
        if(this.MainPassTimestampHeap!=null){
            _=this.MainPassTimestampHeap->Release();
            this.MainPassTimestampHeap=null;
        }
        if(this.MainPassTimestampReadback!=null){
            this.MainPassTimestampReadback.Dispose();
            this.MainPassTimestampReadback=null;
        }

        if(this.RootSignature!=null){
            _=this.RootSignature->Release();
            this.RootSignature=null;
        }

        if(this.ShadowRootSignature!=null){
            _=this.ShadowRootSignature->Release();
            this.ShadowRootSignature=null;
        }

        if(this.PostProcessRootSignature!=null){
            _=this.PostProcessRootSignature->Release();
            this.PostProcessRootSignature=null;
        }

        if(this.FenceEvent!=HANDLE.NULL){
            _=CloseHandle(this.FenceEvent);
            this.FenceEvent=HANDLE.NULL;
        }

        if(this.Fence!=null){
            _=this.Fence->Release();
            this.Fence=null;
        }

        if(this.CommandList!=null){
            _=this.CommandList->Release();
            this.CommandList=null;
        }

        for(var I=0;I<FrameCount;I++){
            if(this.CommandAllocators[I]!=null){
                _=this.CommandAllocators[I]->Release();
                this.CommandAllocators[I]=null;
            }
        }

        if(this.DepthBuffer!=null){
            _=this.DepthBuffer->Release();
            this.DepthBuffer=null;
        }

        if(this.ShadowAtlas!=null){
            _=this.ShadowAtlas->Release();
            this.ShadowAtlas=null;
        }

        if(this.DsvHeap!=null){
            _=this.DsvHeap->Release();
            this.DsvHeap=null;
        }

        for(var I=0;I<FrameCount;I++){
            if(this.BackBuffers[I]!=null){
                _=this.BackBuffers[I]->Release();
                this.BackBuffers[I]=null;
            }
        }

        if(this.RtvHeap!=null){
            _=this.RtvHeap->Release();
            this.RtvHeap=null;
        }

        if(this.SwapChain!=null){
            _=this.SwapChain->Release();
            this.SwapChain=null;
        }

        this.Device?.Dispose();
        this.Device=null;
    }
}
