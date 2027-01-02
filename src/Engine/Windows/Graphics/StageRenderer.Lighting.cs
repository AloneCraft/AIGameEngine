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
    private void CreateConstantBuffers(){
        var FrameBufferSize=checked(
            FrameConstantsStride*(uint)FrameCount*(uint)CameraPassCount);
        this.CreateUploadBuffer(FrameBufferSize,out this.FrameConstantsBuffer,out this.FrameConstantsMapped,"creating the frame constant buffer");

        var LocalLightBufferSize=LocalLightStride*(uint)MaxLocalLights*FrameCount;
        this.CreateUploadBuffer(LocalLightBufferSize,out this.LocalLightsBuffer,out this.LocalLightsMapped,"creating the Forward+ local-light StructuredBuffer");

        var SpotShadowProjectionBufferSize=SpotShadowProjectionStride*(uint)MaxSpotShadowProjections*FrameCount;
        this.CreateUploadBuffer(SpotShadowProjectionBufferSize,out this.SpotShadowProjectionBuffer,
            out this.SpotShadowProjectionMapped,"creating the spot shadow-projection StructuredBuffer");

        var PointShadowProjectionBufferSize=PointShadowProjectionStride*(uint)MaxPointShadowProjections*FrameCount;
        this.CreateUploadBuffer(PointShadowProjectionBufferSize,out this.PointShadowProjectionBuffer,
            out this.PointShadowProjectionMapped,"creating the point shadow-projection StructuredBuffer");

        var AreaShadowMetadataBufferSize=AreaShadowMetadataStride*(uint)MaxAreaAndEmissiveShadowProjections*FrameCount;
        this.CreateUploadBuffer(AreaShadowMetadataBufferSize,out this.AreaShadowMetadataBuffer,
            out this.AreaShadowMetadataMapped,"creating the area shadow-metadata StructuredBuffer");

        var AreaShadowProjectionBufferSize=AreaShadowProjectionStride*(uint)MaxAreaAndEmissiveShadowProjections*FrameCount;
        this.CreateUploadBuffer(AreaShadowProjectionBufferSize,out this.AreaShadowProjectionBuffer,
            out this.AreaShadowProjectionMapped,"creating the area shadow-projection StructuredBuffer");

        this.CreateSceneTables();

        uint OverlayBufferSize=checked(
            (uint)(Unsafe.SizeOf<OverlayVertexGpu>()*OverlayFrameVertexCapacity*FrameCount));
        this.CreateUploadBuffer(
            OverlayBufferSize,out this.OverlayVertexBuffer,
            out this.OverlayVertexMapped,"creating the overlay vertex buffer");
    }

    private void CreateForwardPlusTileBuffer(int Width,int Height){
        this.ForwardPlusTileCountX=(Width+ForwardPlusTileSizePixels-1)/ForwardPlusTileSizePixels;
        this.ForwardPlusTileCountY=(Height+ForwardPlusTileSizePixels-1)/ForwardPlusTileSizePixels;
        uint TileCount=checked((uint)(this.ForwardPlusTileCountX*this.ForwardPlusTileCountY));
        // 後ろの 2 つは、間接光のプローブの撮影（光る面だけ）と、描画先テクスチャのカメラ（すべての局所光）が使う。
        this.ForwardPlusTileFrameSize=checked((TileCount+2u)*ForwardPlusTileRecordStride);
        this.ForwardPlusTileRecords=new uint[checked(TileCount*ForwardPlusTileRecordUIntCount)];
        uint BufferSize=checked(this.ForwardPlusTileFrameSize*FrameCount);
        this.CreateUploadBuffer(BufferSize,out this.ForwardPlusTileListBuffer,out this.ForwardPlusTileListMapped,"creating the Forward+ tile-list StructuredBuffer");
        for(uint Frame=0;Frame<FrameCount;Frame++){
            this.WriteForwardPlusGrid(Frame);
            this.ClearForwardPlusTileList(Frame);
        }
    }

    private void ReleaseForwardPlusTileBuffer(){
        if(this.ForwardPlusTileListBuffer!=null){
            this.ForwardPlusTileListBuffer->Unmap(0,null);
            this.ForwardPlusTileListMapped=null;
            _=this.ForwardPlusTileListBuffer->Release();
            this.ForwardPlusTileListBuffer=null;
            this.ForwardPlusTileFrameSize=0;
            this.ForwardPlusTileCountX=0;
            this.ForwardPlusTileCountY=0;
        }
    }

    private void CreateShadowConstantsBuffer(){
        var ShadowBufferSize=ConstantAlignment*FrameCount*(uint)ShadowAtlasProjectionConstantSlotCount;
        this.CreateUploadBuffer(ShadowBufferSize,out this.ShadowConstantsBuffer,out this.ShadowConstantsMapped,nameof(this.CreateShadowConstantsBuffer));
    }

    private void CreateUploadBuffer(uint Size,out ID3D12Resource*Buffer,out byte*Mapped,string Context){
        D3D12_HEAP_PROPERTIES HeapProps=new(D3D12_HEAP_TYPE_UPLOAD);
        D3D12_RESOURCE_DESC BufferDesc=D3D12_RESOURCE_DESC.Buffer(Size);

        ID3D12Resource*Resource;
        D3D12Diagnostics.EnsureSuccess(this.Device!.Device->CreateCommittedResource(&HeapProps,D3D12_HEAP_FLAG_NONE,&BufferDesc,D3D12_RESOURCE_STATE_GENERIC_READ,pOptimizedClearValue:null,__uuidof<ID3D12Resource>(),(void**)&Resource),
            "ID3D12Device::CreateCommittedResource",Context);

        D3D12_RANGE NoRead=new();
        byte*Ptr;
        D3D12Diagnostics.EnsureSuccess(Resource->Map(0,&NoRead,(void**)&Ptr),"ID3D12Resource::Map",Context);

        Buffer=Resource;
        Mapped=Ptr;
    }

    /// <summary>
    /// すべての処理中フレームスロットに、既定カメラ、既定ライト／アンビエント／フォグ値を書き込む。物体と材質の表は、フレームごとに書く（<see cref="RecordSceneUpload"/>）。
    /// これにより、コンストラクターから戻った後に呼び出し側が初めてSetCamera／SetObjectTransform／SetDirectionalLightなどを呼ぶ場合でも、
    /// 最初のPresentが完全に初期化されたデータを読み取る。
    /// </summary>
    private void InitializeConstantsToDefaults(){
        this.SetViewSource(StageRenderDefaults.InitialViewSource);
        var InitialView=StageRenderDefaults.InitialViewSource.Resolve(this.ViewSourceWidth,this.Height);
        for(uint Frame=0;Frame<FrameCount;Frame++){
            this.WriteViewProjection(Frame,InitialView.ViewProjection);
            this.WriteCameraPosition(Frame,InitialView.CameraPosition);
            this.WriteDirectionalLight(Frame,0,DefaultLightDirectionTowardLight,DefaultLightColor,0.0015f);
            this.WriteAmbientLight(Frame,DefaultAmbientColor);
            this.WriteFog(Frame,FogParams.None);
            this.WriteExposure(Frame,InitialView.ExposureEv100);
            this.WriteViewDepth(Frame);
            this.WriteDirectionalCascades(Frame,StageRenderDefaults.InitialDirectionalCascades((float)this.Width/this.Height,DefaultLightDirectionTowardLight));
            this.WriteLightCounts(Frame); // D3D12はアップロードヒープメモリがゼロ初期化される保証がない。これをしないと最初のフレームでPointLights／SpotLightsの未初期化値を走査する可能性がある。
            this.WriteAreaShadowDefaults(Frame);
        }
    }

    /// <summary>
    /// 描画面の大きさで解決するビューの元を受け取り、現在のフレームスロットへ書く。影の比較表示へ切り替わったときは、半分の幅で解決し直す。
    /// ビューの方針（透視なら対数深度など）は L4・L5 が元を作るときに決め、ここは解決した値を書くだけ（ADR-0087 §1-7）。
    /// RenderServer を通さず StageRenderer を直接使う起動直後と試験のためで、RenderServer は自分の元を持って同じことをする。
    /// </summary>
    internal void SetViewSource(in RenderViewSource Source){
        this.ThrowIfDisposed();
        this.SetView(Source.Resolve(this.ViewSourceWidth,this.Height));
        this.RetainedViewSource=Source;
    }
    /// <summary>ビューの元を解決するときの幅。影の比較表示では左右に分けるので半分。</summary>
    private int ViewSourceWidth=>this.ShadowSettings.Compare?Math.Max(1,this.Width/2):this.Width;
    /// <summary>描画面の大きさ（試験の補助が、ビューの元を使わない行列のビューを解決するため）。</summary>
    internal (int Width,int Height)SurfaceSize=>(this.Width,this.Height);
    /// <summary>現在のフレームスロットに、検証済みのメインビューをアップロードする。</summary>
    public void SetView(in RenderView View){
        this.ThrowIfDisposed();
        if(!View.IsValid){throw new ArgumentException("A main view must be validated.",nameof(View));}
        this.RetainedViewSource=default;
        this.WriteViewProjection(this.FrameIndex,View.ViewProjection);
        this.WriteCameraPosition(this.FrameIndex,View.CameraPosition);
        this.WriteExposure(this.FrameIndex,View.ExposureEv100);
        this.CurrentViewDepth=View.Depth;
        this.CurrentAuxiliaryViewProjection=View.AuxiliaryViewProjection;
        this.WriteViewDepth(this.FrameIndex);
        this.HasCameraBasis=View.Basis.HasValue;
        if(View.Basis is {}Basis){
            this.CurrentCameraRight=Basis.Right;
            this.CurrentCameraUp=Basis.Up;
            this.CurrentCameraForward=Basis.Forward;
            this.CurrentCameraTanHalfFovY=Basis.TanHalfFovY;
            this.CurrentCameraAspectRatio=Basis.AspectRatio;
        }
    }

    /// <summary>
    /// 空の方向と太陽カスケードに使う、逆行列可能な投影行列。対数透視投影では物理的な遠クリップ面によって元の行列がfloatで特異になる場合があるため、
    /// 補助クリップ範囲を使う。
    /// </summary>
    private Matrix4x4 InvertibleViewProjection=>
        this.CurrentViewDepth.Encoding==RenderDepthEncoding.Logarithmic?this.CurrentAuxiliaryViewProjection:this.CurrentViewProjection;

    private void WriteViewDepth(uint FrameIndex){
        var Depth=this.CurrentViewDepth;
        var DepthEncoding0=Depth.Packet0;
        var DepthEncoding1=Depth.Packet1;
        var Slot=this.FrameSlot(FrameIndex);
        Unsafe.CopyBlock(Slot+FrameDepthEncoding0Offset,&DepthEncoding0,(uint)sizeof(Vector4));
        Unsafe.CopyBlock(Slot+FrameDepthEncoding1Offset,&DepthEncoding1,(uint)sizeof(Vector4));
        Matrix4x4.Invert(this.InvertibleViewProjection,out var Inverse);
        Vector4 ViewportSize=new(this.Width,this.Height,1f/this.Width,1f/this.Height);
        Unsafe.CopyBlock(Slot+FrameInverseViewProjectionOffset,&Inverse,(uint)sizeof(Matrix4x4));
        Unsafe.CopyBlock(Slot+FrameViewportSizeOffset,&ViewportSize,(uint)sizeof(Vector4));
    }

    /// <summary>
    /// フレームのカメラ確定後に、加算式Directional送信を確定する。直接照明の順位付けでは意図的に影の優先度を無視し、
    /// 寄与度、その後に安定した送信順で選ぶ。影の優先度は選択済みの直接ライトにだけ適用する。
    /// </summary>
    private void PrepareDirectionalLights(uint FrameIndex){
        if(!this.Lights.DirectionalsPlanned){
            return;
        }
        if(this.Lights.Sun is StageDirectionalLight Sun){
            this.RecordAtmosphereSun(Sun.DirectionTowardLight,Sun.ColorTimesIntensity);
        }
        for(int Index=0;Index<this.Lights.PlannedDirectionals.Count;Index++){
            var Submission=this.Lights.PlannedDirectionals[Index];
            this.WriteDirectionalLight(
                FrameIndex,Index,Submission.DirectionTowardLight,
                this.AttenuateForAtmosphere(Submission.DirectionTowardLight,Submission.ColorTimesIntensity),
                Submission.ShadowBiasMeters);
        }
        if(this.Lights.Cascades is{}Cascades){
            this.WriteDirectionalCascades(FrameIndex,Cascades);
        }
        this.WriteLightCounts(FrameIndex);
    }

    /// <summary>
    /// シーンの永続的な環境を置き換える（ADR-0069）。物理空、スカイライト、物理フォグ、露出モデル、トーンマッパーを設定する。
    /// <see cref="EnvironmentLightingSettings.Legacy"/>を指定すると、従来のクリアカラー、平坦なアンビエント、旧フォグ、線形ACES出力経路に戻る。
    /// </summary>
    public void SetEnvironmentLighting(in EnvironmentLightingSettings Settings){
        this.ThrowIfDisposed();
        if(!Settings.IsValid){
            throw new ArgumentException("Environment lighting settings must be finite and physically valid.",nameof(Settings));
        }
        if(Settings.DirectionalShadows is {Compare:true}&&(Settings.Atmosphere is not null||Settings.GlobalIllumination is not null||Settings.AmbientOcclusion is not null||Settings.Lumen is not null||Settings.Exposure.Mode==ExposureMode.AutoHistogram)){
            throw new ArgumentException("Shadow comparison requires directional/ambient lighting with fixed exposure; screen-space and sky environment passes need independent view execution.",nameof(Settings));
        }
        var ComparisonChanged=this.ShadowSettings.Compare!=(Settings.DirectionalShadows?.Compare??false);
        if(Settings.DirectionalShadows is {}ShadowPolicy&&(ShadowPolicy.Compare||ShadowPolicy.Mode==DirectionalShadowMode.Virtual)){this.EnsureShadowPageResources(ShadowPolicy.PageBudget);}
        this.EnvironmentSettings=Settings;
        this.EnsureShadowAtlas();
        this.PrepareEffectPictures();
        if(ComparisonChanged&&this.RetainedViewSource.HasValue){this.SetViewSource(this.RetainedViewSource);}
        this.WriteExposure(this.FrameIndex,this.CurrentCameraEv100);
    }

    /// <summary>大気と高さフォグで使う、ワールド原点からの絶対カメラ高度（m）。</summary>
    public void SetCameraAltitude(float Meters){
        this.ThrowIfDisposed();
        if(!float.IsFinite(Meters)){
            throw new ArgumentOutOfRangeException(nameof(Meters),"The camera altitude must be finite.");
        }
        this.CameraAltitudeMeters=Meters;
    }

    /// <summary>
    /// 描画空間原点のワールド原点からの高さ（m）。簡易高さフォグでは受け取り側の描画空間高度に加算する。
    /// ワールド座標で描画する呼び出し側は0のままにする。カメラ相対ランタイム経路ではカメラの高度を指定する。
    /// 変更するまで値を保持する。
    /// </summary>
    public void SetRenderOriginAltitude(float Meters){
        this.ThrowIfDisposed();
        if(!float.IsFinite(Meters)){
            throw new ArgumentOutOfRangeException(nameof(Meters),"The render origin altitude must be finite.");
        }
        this.RenderOriginAltitudeMeters=Meters;
        this.WriteFog(this.FrameIndex,this.CurrentFog);
    }

    /// <summary>
    /// マテリアルのグリッドサイズで割った、描画空間原点のワールド位置の剰余。カメラ相対描画でもワールド空間グリッドをワールド格子に沿わせる。
    /// 各成分は[0, <see cref="StageWorldGrid.GridSizeMeters"/>]の範囲に入る。ワールド座標で描画する呼び出し側は0のままにする。
    /// 変更するまで値を保持する。
    /// </summary>
    public void SetWorldGridAnchor(int MaterialIndex,Vector3 Anchor){
        this.ThrowIfDisposed();
        ArgumentOutOfRangeException.ThrowIfNegative(MaterialIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(MaterialIndex,this.MaterialCount);
        if(this.MaterialWorldGrids[MaterialIndex] is not{}Grid){
            throw new ArgumentException($"Material {MaterialIndex} has no world grid.",nameof(MaterialIndex));
        }
        if(!(Anchor.X>=0f&&Anchor.X<=Grid.GridSizeMeters&&Anchor.Y>=0f&&Anchor.Y<=Grid.GridSizeMeters&&Anchor.Z>=0f&&Anchor.Z<=Grid.GridSizeMeters)){
            throw new ArgumentOutOfRangeException(nameof(Anchor),"The world grid anchor must lie within one grid cell.");
        }
        this.MaterialWorldGridAnchors[MaterialIndex]=Anchor;
    }

    private Vector3 AttenuateForAtmosphere(Vector3 DirectionTowardLight,Vector3 ColorTimesIntensity)=>
        this.EnvironmentSettings.Atmosphere is SkyAtmosphereSettings Atmosphere
            ?ColorTimesIntensity*AtmosphereTransmittance.Evaluate(Atmosphere,this.CameraAltitudeMeters,DirectionTowardLight)
            :ColorTimesIntensity;

    private void RecordAtmosphereSun(Vector3 DirectionTowardLight,Vector3 ColorTimesIntensity){
        this.AtmosphereSunDirection=Vector3.Normalize(DirectionTowardLight);
        this.AtmosphereSunIlluminance=ColorTimesIntensity;
    }

    private void PrepareEnvironment(uint FrameIndex){
        var Settings=this.EnvironmentSettings;
        var SkyLightEnabled=0f;
        if(Settings.SkyLightSource is SkyAtmosphereSettings Atmosphere){
            var Real=Settings.Atmosphere is not null;
            if(!Matrix4x4.Invert(this.InvertibleViewProjection,out var Inverse)){
                Inverse=Matrix4x4.Identity;
            }
            // ABI互換性のため予約済みの大気パケットを保持する。空の合成ではSceneDistanceを読む。
            var DepthMapping=this.CurrentViewDepth.Encoding==RenderDepthEncoding.Logarithmic
                ?new Vector3(1f,this.CurrentViewDepth.Projection.Curve.TransitionMeters,1f/this.CurrentViewDepth.Projection.InverseMaximumG)
                :Vector3.Zero;
            var SunIlluminance=this.AtmosphereSunIlluminance;
            var Clouds=Settings.Clouds;
            if(!Real){(SunIlluminance,Clouds)=(Vector3.Zero,null);}
            this.CurrentAtmosphereFrame=new AtmosphereFrame(
                Atmosphere,Settings.SkyLight??new SkyLightSettings(0f,Vector3.Zero),Settings.Fog,
                this.AtmosphereSunDirection,SunIlluminance,Settings.SunAngularRadiusRadians,
                this.CameraAltitudeMeters,this.CurrentExposureScale(),Inverse,
                Clouds,Settings.SkySphere,DepthMapping,this.CurrentCameraPosition);
            this.Atmosphere!.Update(this.CommandList,FrameIndex,this.CurrentAtmosphereFrame);
            SkyLightEnabled=Settings.SkyLight is null?0f:1f;
        }
        Vector4 SkyLightParams=new(SkyLightEnabled,Settings.Fog is null?0f:1f,this.CameraAltitudeMeters,0f);
        Vector4 FogParams=Settings.Fog is PhysicalHeightFogSettings Fog
            ?new(Fog.RayOriginTerms(this.CameraAltitudeMeters),Fog.HeightFalloffPerMeter,1f-Fog.MaxOpacity,Fog.SkyAtmosphereContributionScale)
            :Vector4.Zero;
        Vector4 FogColor=Settings.Fog is PhysicalHeightFogSettings ColoredFog?new(ColoredFog.InscatteringLuminance,0f):Vector4.Zero;
        var Slot=this.FrameSlot(FrameIndex);
        Unsafe.CopyBlock(Slot+FrameSkyLightParamsOffset,&SkyLightParams,(uint)sizeof(Vector4));
        Unsafe.CopyBlock(Slot+FramePhysicalFogParamsOffset,&FogParams,(uint)sizeof(Vector4));
        Unsafe.CopyBlock(Slot+FramePhysicalFogColorOffset,&FogColor,(uint)sizeof(Vector4));
        var VolumetricFog=Settings.Fog is PhysicalHeightFogSettings Scattering?new Vector4(Scattering.VolumetricAlbedo,Scattering.VolumetricDistanceMeters):Vector4.Zero;
        Unsafe.CopyBlock(Slot+FrameVolumetricFogParamsOffset,&VolumetricFog,(uint)sizeof(Vector4));
        this.WriteGlobalIlluminationConstants(Slot);
        var AmbientOcclusion=Settings.AmbientOcclusion is AmbientOcclusionSettings Occlusion
            ?new Vector4(1f,Occlusion.Intensity,1f/this.Width,1f/this.Height)
            :Vector4.Zero;
        // x：1 は半解像度の遮りをすべての間接光に掛ける。2 は Lumen の近くの遮りで、拡散だけに掛ける（粗い反射には Lumen が掛けてある）。
        if(this.LumenOcclusionActive){AmbientOcclusion=new(2f,Settings.Lumen!.Value.AmbientOcclusionIntensity,1f/this.Width,1f/this.Height);}
        Unsafe.CopyBlock(Slot+FrameAmbientOcclusionOffset,&AmbientOcclusion,(uint)sizeof(Vector4));
    }

    /// <summary>間接照明のシェーディングでAOを使う前に、物理的なシーン距離を生成する。</summary>
    private void RenderSceneDistances(int Width,int Height){
        D3D12_RESOURCE_BARRIER ToTarget=D3D12_RESOURCE_BARRIER.InitTransition(this.HdrColorBuffer,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,D3D12_RESOURCE_STATE_RENDER_TARGET);
        this.CommandList->ResourceBarrier(1,&ToTarget);
        D3D12_CPU_DESCRIPTOR_HANDLE NormalTarget=new(this.RtvHeap->GetCPUDescriptorHandleForHeapStart(),FrameCount,this.RtvDescriptorSize);
        D3D12_CPU_DESCRIPTOR_HANDLE DistanceTarget=new(this.RtvHeap->GetCPUDescriptorHandleForHeapStart(),FrameCount+1,this.RtvDescriptorSize);
        var Dsv=this.DsvHeap->GetCPUDescriptorHandleForHeapStart();
        var Clear=Vector4.Zero;
        this.CommandList->ClearRenderTargetView(DistanceTarget,(float*)&Clear,0,null);
        this.CommandList->ClearDepthStencilView(Dsv,D3D12_CLEAR_FLAGS.D3D12_CLEAR_FLAG_DEPTH,1f,0,0,null);
        this.CommandList->OMSetRenderTargets(2,&NormalTarget,TRUE,&Dsv);
        // 既存のHDR割り当て領域を、ここでは作業用法線ストレージとして使う。色パスでクリアする。
        this.BindMainPassState(this.LumenSurfacePipelineState);
        // 利用側の有効領域は、再利用する全サイズターゲットの左上部分に配置する。
        D3D12_VIEWPORT Viewport=new(){Width=Width,Height=Height,MinDepth=0f,MaxDepth=1f};
        RECT Scissor=new(){right=Width,bottom=Height};
        this.CommandList->RSSetViewports(1,&Viewport);
        this.CommandList->RSSetScissorRects(1,&Scissor);
        this.CommandList->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        this.DrawObjects(ExcludedObjectIndex:-1,StagePipelines.LumenSurface);
        var ToReadable=D3D12_RESOURCE_BARRIER.InitTransition(this.HdrColorBuffer,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
        this.CommandList->ResourceBarrier(1,&ToReadable);
    }
    /// <summary>AOは共有物理距離を読み取り、半解像度の遮蔽量とぼかしを維持する。</summary>
    private void RenderAmbientOcclusion(){
        if(this.LumenOcclusionActive!=this.OcclusionViewFromLumen){
            this.WaitForGpuIdle();
            this.WriteEnvironmentDescriptors();
        }
        if(this.LumenOcclusionActive){return;}
        if(this.EnvironmentSettings.AmbientOcclusion is not AmbientOcclusionSettings Settings){
            return;
        }
        var AmbientOcclusion=this.AmbientOcclusion!;
        if(AmbientOcclusion.Generation==0){
            this.WaitForGpuIdle();
        }
        AmbientOcclusion.EnsureSize(this.Width,this.Height,this.SceneDistanceBuffer);
        if(this.AmbientOcclusionDescriptorGeneration!=AmbientOcclusion.Generation){
            this.WriteEnvironmentDescriptors();
        }
        this.RenderSceneDistances(AmbientOcclusion.Width,AmbientOcclusion.Height);
        AmbientOcclusion.RecordCompute(this.CommandList,this.FrameIndex,this.InvertibleViewProjection,this.CurrentCameraPosition,Settings);
    }

    private bool AutoExposureActive=>this.EnvironmentSettings.Exposure.Mode==ExposureMode.AutoHistogram;

    /// <summary>
    /// ADR-0078/M0110：カメラ周囲のグローバル距離場を更新し、M0111のトレースで使えるようにする。
    /// 環境に距離場がなければ何もしない。オブジェクトの描画空間行列だけを読み取るため、カメラ移動時に書き換えるのは、
    /// クリップマップが新たに覆ったブリックだけ。
    /// </summary>
    private void UpdateGlobalDistanceField(){
        if(this.EnvironmentSettings.DistanceField is not GlobalDistanceFieldSettings Settings){
            this.ProgramRows[MaterialProgramDocument.DistanceRow]=default;
            return;
        }
        this.GlobalDistanceField!.Update(this.CommandList,this.FrameIndex,Settings,this.ObjectInScene,this.ObjectMeshIndices,this.ObjectTransforms,this.ObjectCount,this.WaitForGpuIdle);
        this.ShareDistanceField(this.GlobalDistanceField);
    }
    /// <summary>グローバル距離場のレベル1つ分のテスト専用コピー（M0110）。GPUの完了を待つ。</summary>
    internal (float[]Values,int Resolution,LongVector3 ClipMinimum) ReadGlobalDistanceFieldForTesting(int Level){
        this.ThrowIfDisposed();
        this.WaitForGpuIdle();
        return this.GlobalDistanceField!.ReadLevelForTesting(Level);
    }
    /// <summary>M0111と同じ方法でグローバル距離場をトレースするテスト専用処理（M0110）。GPUの完了を待つ。</summary>
    internal Vector4[] TraceGlobalDistanceFieldForTesting(ReadOnlySpan<(Vector3 Origin,Vector3 Direction,float Length)>Rays){
        this.ThrowIfDisposed();
        this.WaitForGpuIdle();
        return this.GlobalDistanceField!.TraceForTesting(Rays);
    }
    /// <summary>テストと診断で使うグローバル距離場の状態（M0110）。</summary>
    internal StageGlobalDistanceField GlobalDistanceFieldForTesting=>this.GlobalDistanceField!;
    /// <summary>
    /// CPU側の露出スケール。ヒストグラムモードではStageプログラムと空の合成がGPU測光済みスケールを読む（ExposureParams.z）。
    /// この名目最小EV100値は、GPU状態を参照できない利用側のために残す。
    /// </summary>
    private float CurrentExposureScale()=>this.EnvironmentSettings.Exposure.Scale(this.CurrentCameraEv100);

    /// <summary>露出適応用の、前フレームからの経過秒数。スタールがあっても大きく飛ばないよう制限する。</summary>
    private float NextAutoExposureDeltaSeconds(){
        var Now=this.AutoExposureClock.Elapsed;
        var DeltaSeconds=this.AutoExposureDeltaSecondsForTesting??Math.Clamp((Now-this.LastAutoExposureTime).Ticks/(float)TimeSpan.TicksPerSecond,0f,0.25f);
        // 編集画面に渡す絵は、変化がないと描くのを休む。慣れる途中の明るさで止まらないように、慣れた後の値をすぐに使う。
        if(this.FrameReader is not null&&this.AutoExposureDeltaSecondsForTesting is null){DeltaSeconds=60f;}
        this.LastAutoExposureTime=Now;
        return DeltaSeconds;
    }

    private bool GlobalIlluminationActive=>
        this.EnvironmentSettings.GlobalIllumination is not null&&this.GlobalIllumination!.IsSupported&&!this.LumenActiveThisFrame;

    private void WriteGlobalIlluminationConstants(byte*Slot){
        var Origin=Vector4.Zero;
        var Spacing=Vector4.Zero;
        uint*Counts=stackalloc uint[4]{0,0,0,0};
        if(this.GlobalIlluminationActive&&this.EnvironmentSettings.GlobalIllumination is GlobalIlluminationSettings Settings){
            var ProbeCounts=Settings.ProbeCounts;
            Origin=new Vector4(Settings.GridOrigin,0f);
            Spacing=new Vector4(Settings.GridSpacing,Settings.Intensity);
            Counts[0]=(uint)ProbeCounts.X;
            Counts[1]=(uint)ProbeCounts.Y;
            Counts[2]=(uint)ProbeCounts.Z;
            Counts[3]=StageGlobalIllumination.ProbesPerAtlasRow;
        }
        var AtlasSize=new Vector4(
            StageGlobalIllumination.IrradianceAtlasWidth,StageGlobalIllumination.IrradianceAtlasHeight,
            StageGlobalIllumination.DistanceAtlasWidth,StageGlobalIllumination.DistanceAtlasHeight);
        Unsafe.CopyBlock(Slot+FrameGiGridOriginOffset,&Origin,(uint)sizeof(Vector4));
        Unsafe.CopyBlock(Slot+FrameGiGridSpacingOffset,&Spacing,(uint)sizeof(Vector4));
        Unsafe.CopyBlock(Slot+FrameGiGridCountsOffset,Counts,16);
        Unsafe.CopyBlock(Slot+FrameGiAtlasSizeOffset,&AtlasSize,(uint)sizeof(Vector4));
        // M0111：StageプログラムはLumen実行中だけLumen拡散出力（x）と反射出力（y）を読む。0なら従来の各フレーム経路を維持する。
        var Lumen=this.LumenActiveThisFrame
            ?new Vector4(1f,this.EnvironmentSettings.Lumen is {Reflections:true}&&this.Scalability.AllowsLumenReflections?1f:0f,0f,0f)
            :Vector4.Zero;
        Unsafe.CopyBlock(Slot+FrameLumenParamsOffset,&Lumen,(uint)sizeof(Vector4));
    }

    /// <summary>
    /// 今フレームに予定されたGIプローブを再撮影する（ADR-0069）。各面はフレーム定数のコピーを使い、照明済みStageパイプラインで描画する。
    /// プローブをカメラとして扱い、露出は1（シーン放射輝度を保持）、フォグはオフとする。Forward+のタイル一覧はメインカメラ用なので、局所ライトは使わない。
    /// ただし、直接光で数えた光る面は、発光を撮影から除き、代わりに面の光として照らす（光の跳ね返りだけを残す）。
    /// 前回のGI結果はバインドしたままにし、更新のたびに光の反射を1回追加する。
    /// </summary>
    private void RenderGlobalIlluminationProbes(){
        if(!this.GlobalIlluminationActive||this.EnvironmentSettings.GlobalIllumination is not GlobalIlluminationSettings Settings){
            return;
        }
        var GlobalIllumination=this.GlobalIllumination!;
        GlobalIllumination.Schedule(Settings);
        if(!this.GlobalIlluminationDescriptorsLive){
            this.WriteEnvironmentDescriptors();
        }
        var Source=this.FrameSlot(this.FrameIndex);
        var CaptureDepth=StageProbeCapture.Depth;
        GlobalIllumination.BeginCapture(this.CommandList);
        this.BindMainPassState(this.PipelineState);
        var CountsEmissionOnce=this.BindProbeEmission();
        this.CommandList->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        D3D12_VIEWPORT Viewport=new(){Width=StageGlobalIllumination.CaptureResolution,Height=StageGlobalIllumination.CaptureResolution,MaxDepth=1f};
        RECT Scissor=new(){right=StageGlobalIllumination.CaptureResolution,bottom=StageGlobalIllumination.CaptureResolution};
        this.CommandList->RSSetViewports(1,&Viewport);
        this.CommandList->RSSetScissorRects(1,&Scissor);
        Vector4 ClearColor=Vector4.Zero;
        for(var Index=0;Index<GlobalIllumination.ScheduledCount;Index++){
            var ProbePosition=Settings.ProbePosition(GlobalIllumination.ScheduledProbe(Index));
            for(var Face=0;Face<6;Face++){
                var Capture=Index*6+Face;
                var Destination=GlobalIllumination.CaptureFrameSlot(this.FrameIndex,Capture);
                Unsafe.CopyBlock(Destination,Source,FrameConstantsSize);
                var ViewProjection=StageGlobalIllumination.FaceViewProjection(ProbePosition,Face);
                Unsafe.CopyBlock(Destination+FrameViewProjectionOffset,&ViewProjection,(uint)sizeof(Matrix4x4));
                var CameraPosition=new Vector4(ProbePosition,0f);
                Unsafe.CopyBlock(Destination+FrameCameraPositionOffset,&CameraPosition,(uint)sizeof(Vector4));
                ((float*)(Destination+FrameExposureOffset))[0]=1f;
                ((float*)(Destination+FrameExposureOffset))[2]=0f;
                ((float*)(Destination+FrameFogParamsOffset))[0]=0f;
                ((float*)(Destination+FrameSkyLightParamsOffset))[1]=0f;
                if(CountsEmissionOnce){
                    var Grid=(uint*)(Destination+FrameForwardPlusGridOffset);
                    Grid[0]=1;
                    Grid[1]=1;
                    Grid[2]=1u<<20;
                }else{
                    ((int*)(Destination+FrameLightCountsOffset))[0]=0;
                }
                ((float*)(Destination+FrameAmbientOcclusionOffset))[0]=0f;
                *(Vector4*)(Destination+FrameLumenParamsOffset)=Vector4.Zero;
                *(Vector4*)(Destination+FrameDepthEncoding0Offset)=CaptureDepth.Packet0;
                *(Vector4*)(Destination+FrameDepthEncoding1Offset)=CaptureDepth.Packet1;
                var Rtv=GlobalIllumination.CaptureRtv(Capture);
                var Dsv=GlobalIllumination.CaptureDsv(Capture);
                this.CommandList->OMSetRenderTargets(2,&Rtv,TRUE,&Dsv);
                var DistanceRtv=GlobalIllumination.CaptureDistanceRtv(Capture);
                this.CommandList->ClearRenderTargetView(DistanceRtv,(float*)&ClearColor,0,null);
                this.CommandList->ClearRenderTargetView(Rtv,(float*)&ClearColor,0,null);
                this.CommandList->ClearDepthStencilView(Dsv,D3D12_CLEAR_FLAGS.D3D12_CLEAR_FLAG_DEPTH,1f,0,0,null);
                this.CommandList->SetGraphicsRootConstantBufferView(0,GlobalIllumination.CaptureFrameAddress(this.FrameIndex,Capture));
                this.DrawObjects(ExcludedObjectIndex:-1,StagePipelines.Lit,Proxy:true);
            }
        }
        GlobalIllumination.RecordConvolution(this.CommandList,this.FrameIndex,Settings,this.Atmosphere!.ShBufferAddress,
            this.EnvironmentSettings.SkyLight is not null&&this.EnvironmentSettings.SkyLightSource is not null);
    }

    /// <summary>
    /// 記述子の置き場の先頭に、Stageのt12～t19ビュー（GI照度、GI距離、アンビエントオクルージョン、露出状態、M0111のLumen拡散照度と反射、仮想影）と、その後ろに影の画像（t4）を書き込む。
    /// </summary>
    private void WriteEnvironmentDescriptors(){
        var Start=this.SrvHeap->GetCPUDescriptorHandleForHeapStart();
        this.GlobalIllumination!.WriteShadingDescriptors(
            new D3D12_CPU_DESCRIPTOR_HANDLE(Start,0,this.SrvDescriptorSize),
            new D3D12_CPU_DESCRIPTOR_HANDLE(Start,1,this.SrvDescriptorSize));
        D3D12_CPU_DESCRIPTOR_HANDLE OcclusionView=new(Start,2,this.SrvDescriptorSize);
        this.OcclusionViewFromLumen=this.LumenOcclusionActive;
        if(this.OcclusionViewFromLumen){this.Lumen!.WriteOcclusionDescriptor(OcclusionView);}else{this.AmbientOcclusion!.WriteShadingDescriptor(OcclusionView);}
        this.AutoExposureStage!.WriteShadingDescriptor(new D3D12_CPU_DESCRIPTOR_HANDLE(Start,3,this.SrvDescriptorSize));
        this.Lumen!.WriteShadingDescriptors(
            new D3D12_CPU_DESCRIPTOR_HANDLE(Start,4,this.SrvDescriptorSize),
            new D3D12_CPU_DESCRIPTOR_HANDLE(Start,5,this.SrvDescriptorSize));
        this.WriteVirtualShadowDescriptors(new D3D12_CPU_DESCRIPTOR_HANDLE(Start,6,this.SrvDescriptorSize),new D3D12_CPU_DESCRIPTOR_HANDLE(Start,7,this.SrvDescriptorSize));
        this.WriteShadowAtlasEnvironmentDescriptor();
        this.WriteBlendDescriptors();
        this.GlobalIlluminationDescriptorsLive=this.GlobalIllumination.HasResources;
        this.AmbientOcclusionDescriptorGeneration=this.AmbientOcclusion!.Generation;
        this.LumenDescriptorGeneration=this.Lumen.Generation;
    }

    private D3D12_GPU_DESCRIPTOR_HANDLE GetGlobalIlluminationDescriptorTable()=>
        this.SrvHeap->GetGPUDescriptorHandleForHeapStart();

    private void BindMainPassState(ID3D12PipelineState*ActivePipelineState,ulong FrameConstantsAddress=0){
        this.CommandList->SetGraphicsRootSignature(this.RootSignature);
        this.CommandList->SetPipelineState(ActivePipelineState);
        ID3D12DescriptorHeap*SrvHeap=this.SrvHeap;
        this.CommandList->SetDescriptorHeaps(1,&SrvHeap);
        this.CommandList->SetGraphicsRootConstantBufferView(0,FrameConstantsAddress!=0?FrameConstantsAddress:this.GetFrameConstantsAddress(this.FrameIndex));
        this.CommandList->SetGraphicsRootDescriptorTable(10,this.GetGlobalIlluminationDescriptorTable());
        this.CommandList->SetGraphicsRootDescriptorTable(BlendTableRootParameter,this.BlendDescriptorTable);
        this.CommandList->SetGraphicsRootDescriptorTable(2,this.GetMaterialTextureTable());
        this.CommandList->SetGraphicsRootShaderResourceView(3,this.GetLocalLightsAddress(this.FrameIndex));
        this.CommandList->SetGraphicsRootShaderResourceView(4,this.GetForwardPlusTileListAddress(this.FrameIndex));
        this.CommandList->SetGraphicsRootShaderResourceView(5,this.GetSpotShadowProjectionAddress(this.FrameIndex));
        this.CommandList->SetGraphicsRootShaderResourceView(6,this.GetPointShadowProjectionAddress(this.FrameIndex));
        this.CommandList->SetGraphicsRootShaderResourceView(7,this.GetAreaShadowMetadataAddress(this.FrameIndex));
        this.CommandList->SetGraphicsRootShaderResourceView(8,this.GetAreaShadowProjectionAddress(this.FrameIndex));
        this.CommandList->SetGraphicsRootShaderResourceView(9,this.Atmosphere!.ShBufferAddress);
        this.BindSceneTables();
    }

    /// <summary>
    /// 平坦なアンビエント項（空／間接照明の代用）を設定する。変更するまで保持する。
    /// <see cref="Execute"/>はDirectionalライトや露出と同様、記録対象のフレームスロットへ書き込むため、一度設定すればスロット間で値が交互に変わらない。
    /// </summary>
    public void SetAmbientLight(Vector3 Color){
        this.ThrowIfDisposed();
        this.CurrentAmbientColor=Color;
        this.WriteAmbientLight(this.FrameIndex,Color);
    }

    /// <summary>簡易指数型高さフォグを設定する。<see cref="SetAmbientLight"/>と同様に保持する。無効にするには<see cref="FogParams.None"/>（密度0）を渡す。</summary>
    public void SetFog(FogParams Fog){
        this.ThrowIfDisposed();
        this.CurrentFog=Fog;
        this.WriteFog(this.FrameIndex,Fog);
    }

    /// <summary>構築中のフレーム用にオブジェクト1つのワールド変換を設定する（フレームスロットの契約は<see cref="SetCamera"/>を参照）。</summary>
    public void SetObjectTransform(int ObjectIndex,Matrix4x4 World){
        this.ThrowIfDisposed();
        if(ObjectIndex<0||ObjectIndex>=this.ObjectCount){
            throw new ArgumentOutOfRangeException(nameof(ObjectIndex));
        }

        this.ObjectTransforms[ObjectIndex]=World;
        this.CameraPreviewDiagnosticsDirty=true;
    }

    public void SetPresentationMode(RenderPresentationMode Mode){
        this.ThrowIfDisposed();
        if(!Enum.IsDefined(Mode)){throw new ArgumentOutOfRangeException(nameof(Mode));}
        this.PresentationMode=Mode;
    }

    public void SetObjectSelectionWeight(int ObjectIndex,float Weight){
        this.ThrowIfDisposed();
        if((uint)ObjectIndex>=(uint)this.ObjectCount){
            throw new ArgumentOutOfRangeException(nameof(ObjectIndex));
        }
        if(!float.IsFinite(Weight)||Weight<0f||Weight>1f){
            throw new ArgumentOutOfRangeException(
                nameof(Weight),"Selection weight must be finite and between zero and one.");
        }
        if(!this.ObjectActive[ObjectIndex]){return;}
        float Previous=this.ObjectSelectionWeights[ObjectIndex];
        if(Previous<=0f&&Weight>0f){this.SelectedObjectCount++;}
        if(Previous>0f&&Weight<=0f){this.SelectedObjectCount--;}
        this.ObjectSelectionWeights[ObjectIndex]=Weight;
    }

    private void WriteViewProjection(uint FrameIndex,Matrix4x4 ViewProjection){
        this.CurrentViewProjection=ViewProjection;
        Unsafe.CopyBlock(this.FrameSlot(FrameIndex)+FrameViewProjectionOffset,&ViewProjection,(uint)sizeof(Matrix4x4));
    }

    private void WriteCameraPosition(uint FrameIndex,Vector3 CameraPosition){
        this.CurrentCameraPosition=CameraPosition;
        Vector4 Packed=new(CameraPosition,0f);
        Unsafe.CopyBlock(this.FrameSlot(FrameIndex)+FrameCameraPositionOffset,&Packed,(uint)sizeof(Vector4));
    }

    /// <summary>StageシェーダーABIのDirectionalLightData[index]を書き込む（方向＋バイアス、色×強度）。</summary>
    private void WriteDirectionalLight(
        uint FrameIndex,int Index,Vector3 DirectionTowardLight,Vector3 ColorTimesIntensity,
        float ShadowBiasMeters){
        var Destination=this.FrameSlot(FrameIndex)+FrameDirectionalLightsOffset+((uint)Index*DirectionalLightStride);
        Vector4 Direction=new(Vector3.Normalize(DirectionTowardLight),ShadowBiasMeters);
        Vector4 Color=new(ColorTimesIntensity,0f);
        Unsafe.CopyBlock(Destination,&Direction,(uint)sizeof(Vector4));
        Unsafe.CopyBlock(Destination+16,&Color,(uint)sizeof(Vector4));
    }

    private void WriteAmbientLight(uint FrameIndex,Vector3 Color){
        Vector4 Packed=new(Color,0f);
        Unsafe.CopyBlock(this.FrameSlot(FrameIndex)+FrameAmbientColorOffset,&Packed,(uint)sizeof(Vector4));
    }

    private void WriteFog(uint FrameIndex,FogParams Fog){
        Vector4 FogParams0=new(Fog.Density,Fog.HeightFalloff,this.RenderOriginAltitudeMeters,0f);
        Vector4 FogColor=new(Fog.Color,0f);
        Unsafe.CopyBlock(this.FrameSlot(FrameIndex)+FrameFogParamsOffset,&FogParams0,(uint)sizeof(Vector4));
        Unsafe.CopyBlock(this.FrameSlot(FrameIndex)+FrameFogColorOffset,&FogColor,(uint)sizeof(Vector4));
    }

    private void WriteExposure(uint FrameIndex,float ExposureEv100){
        if(!float.IsFinite(ExposureEv100)){
            throw new ArgumentOutOfRangeException(nameof(ExposureEv100),"Camera exposure must be finite.");
        }
        // 従来モードでは、EV100は整数1段ごとにHDR信号を半分にする。PhysicalCameraモードでは
        // ADR-0069に従い、カメラのEVを環境の露出設定で置き換える。
        this.CurrentCameraEv100=ExposureEv100;
        Vector4 Packed=new(this.CurrentExposureScale(),ExposureEv100,this.AutoExposureActive?1f:0f,0f);
        Unsafe.CopyBlock(this.FrameSlot(FrameIndex)+FrameExposureOffset,&Packed,(uint)sizeof(Vector4));
    }

    /// <summary>
    /// 現在のカメラに合わせて4つのDirectionalカスケードを設定し（ADR-0069）、シャドウパスとStageプログラム用に投影を書き込む。
    /// Cascade 0は、プレビューシェーダーがサンプリングする単一投影フィールドも設定する。
    /// </summary>
    private void WriteDirectionalCascades(uint FrameIndex,IReadOnlyList<DirectionalShadowCascade>Cascades){
        var Slot=this.FrameSlot(FrameIndex);
        var DepthRanges=Vector4.Zero;
        for(var Cascade=0;Cascade<Cascades.Count;Cascade++){
            var ViewProjection=Cascades[Cascade].ViewProjection;
            var Sphere=new Vector4(Cascades[Cascade].Center,Cascades[Cascade].Radius);
            var UvScaleOffset=Cascades[Cascade].Tile.UvScaleOffsetIn(this.ShadowAtlasHeight);
            Unsafe.CopyBlock(Slot+FrameCascadeViewProjectionOffset+(uint)(Cascade*64),&ViewProjection,(uint)sizeof(Matrix4x4));
            Unsafe.CopyBlock(Slot+FrameCascadeSpheresOffset+(uint)(Cascade*16),&Sphere,(uint)sizeof(Vector4));
            Unsafe.CopyBlock(Slot+FrameCascadeUvScaleOffsetsOffset+(uint)(Cascade*16),&UvScaleOffset,(uint)sizeof(Vector4));
            Unsafe.CopyBlock(this.ShadowConstantsSlot(FrameIndex,CascadeConstantSlot(Cascade)),&ViewProjection,(uint)sizeof(Matrix4x4));
            DepthRanges[Cascade]=Cascades[Cascade].DepthRangeMeters;
        }
        Unsafe.CopyBlock(Slot+FrameCascadeDepthRangesOffset,&DepthRanges,(uint)sizeof(Vector4));
    }

    private static int CascadeConstantSlot(int Cascade)=>Cascade==0?0:CascadeShadowConstantSlotOffset+Cascade-1;

    private byte*ShadowConstantsSlot(uint FrameIndex,int Slot){
        if((uint)Slot>=(uint)ShadowAtlasProjectionConstantSlotCount){
            throw new ArgumentOutOfRangeException(nameof(Slot));
        }
        uint LinearSlot=(FrameIndex*(uint)ShadowAtlasProjectionConstantSlotCount)+(uint)Slot;
        return this.ShadowConstantsMapped+(LinearSlot*ConstantAlignment);
    }

    private byte*LocalLightsFrameSlot(uint FrameIndex)=>this.LocalLightsMapped+(FrameIndex*(LocalLightStride*(uint)MaxLocalLights));

    private byte*SpotShadowProjectionFrameSlot(uint FrameIndex)=>this.SpotShadowProjectionMapped+(FrameIndex*(SpotShadowProjectionStride*(uint)MaxSpotShadowProjections));

    private byte*PointShadowProjectionFrameSlot(uint FrameIndex)=>this.PointShadowProjectionMapped+(FrameIndex*(PointShadowProjectionStride*(uint)MaxPointShadowProjections));

    private byte*AreaShadowMetadataFrameSlot(uint FrameIndex)=>this.AreaShadowMetadataMapped
        +(FrameIndex*(AreaShadowMetadataStride*(uint)MaxAreaAndEmissiveShadowProjections));

    private byte*AreaShadowProjectionFrameSlot(uint FrameIndex)=>this.AreaShadowProjectionMapped
        +(FrameIndex*(AreaShadowProjectionStride*(uint)MaxAreaAndEmissiveShadowProjections));

    private byte*ForwardPlusTileFrameSlot(uint FrameIndex)=>this.ForwardPlusTileListMapped+(FrameIndex*this.ForwardPlusTileFrameSize);

    private void WriteForwardPlusGrid(uint FrameIndex){
        var Grid=stackalloc uint[4]{
            (uint)this.ForwardPlusTileCountX,(uint)this.ForwardPlusTileCountY,
            ForwardPlusTileSizePixels,MaxLightsPerForwardPlusTile,
        };
        Unsafe.CopyBlock(this.FrameSlot(FrameIndex)+FrameForwardPlusGridOffset,Grid,16);
    }

    private void ClearForwardPlusTileList(uint FrameIndex){
        if(this.ForwardPlusTileFrameSize!=0){
            Unsafe.InitBlock(this.ForwardPlusTileFrameSlot(FrameIndex),0,this.ForwardPlusTileFrameSize);
        }
    }

    private void PrepareForwardPlusLocalLights(uint FrameIndex){
        for(int Record=0;Record<this.ForwardPlusTileRecords.Length;Record+=(int)ForwardPlusTileRecordUIntCount){this.ForwardPlusTileRecords[Record]=0;}
        this.DroppedTileLightReferencesThisFrameValue=0;
        for(int LocalIndex=0;LocalIndex<this.Lights.SelectedLocals.Count;LocalIndex++){
            this.WriteLocalLight(FrameIndex,LocalIndex,this.Lights.SelectedLocals[LocalIndex]);
            if(this.Lights.SelectedLocalTiles[LocalIndex] is StageTileRange Tiles){
                for(int TileY=Tiles.MinimumY;TileY<=Tiles.MaximumY;TileY++){
                    for(int TileX=Tiles.MinimumX;TileX<=Tiles.MaximumX;TileX++){
                        this.AddForwardPlusTileCandidate(TileX,TileY,LocalIndex);
                    }
                }
            }
        }
        this.PublishForwardPlusTiles(FrameIndex);
        this.WriteLightCounts(FrameIndex);
    }

    /// <summary>
    /// 唯一の割り当て元としてPhysicalShadowAtlasPlanを使う。選択したPointライトには、計画が所有する6面タイルを割り当てる。
    /// 選択されたSpotおよびArea／Emissiveライトには、同じ計画内で一度の選択を通じて、中心投影タイルを各1つ割り当てる。
    /// </summary>
    private void PrepareLocalShadowAtlasProjections(uint FrameIndex){
        this.PointShadowAtlasProjections.Clear();
        this.SpotShadowAtlasProjections.Clear();
        this.AreaShadowAtlasProjections.Clear();
        foreach(var Shadow in this.Lights.ShadowAllocations){
            var Submission=this.Lights.SelectedLocals[Shadow.LocalIndex];
            switch(Shadow.Kind){
                case StageLocalLightType.Point:
                    for(int FaceIndex=0;FaceIndex<MaxPointShadowProjections;FaceIndex++){
                        ShadowAtlasTile PointTile=Shadow.Allocation.GetTile(FaceIndex);
                        this.WritePointShadowProjection(FrameIndex,Shadow.ProjectionIndex+FaceIndex,this.Lights.PointFaceViewProjections[FaceIndex],PointTile);
                        this.PointShadowAtlasProjections.Add(new ShadowAtlasProjection(PointTile,PointShadowProjectionConstantSlotOffset+Shadow.ProjectionIndex+FaceIndex));
                    }
                    this.WritePointShadowMetadata(FrameIndex,Shadow.LocalIndex,Submission,Shadow.ProjectionIndex);
                    break;
                case StageLocalLightType.Spot:
                    ShadowAtlasTile Tile=Shadow.Allocation.GetTile(0);
                    this.WriteSpotShadowProjection(FrameIndex,Shadow.ProjectionIndex,Shadow.ViewProjection,Tile);
                    this.WriteSpotShadowMetadata(FrameIndex,Shadow.LocalIndex,Submission,Shadow.ProjectionIndex);
                    this.SpotShadowAtlasProjections.Add(new ShadowAtlasProjection(Tile,Shadow.ProjectionIndex+1)); // スロット0は方向光の投影用。
                    break;
                case StageLocalLightType.Area:
                    ShadowAtlasTile AreaTile=Shadow.Allocation.GetTile(0);
                    this.WriteAreaShadowProjection(FrameIndex,Shadow.ProjectionIndex,Shadow.ViewProjection,AreaTile);
                    this.WriteAreaShadowMetadata(FrameIndex,Shadow.LocalIndex,Submission,Shadow.ProjectionIndex);
                    this.AreaShadowAtlasProjections.Add(new ShadowAtlasProjection(AreaTile,AreaShadowProjectionConstantSlotOffset+Shadow.ProjectionIndex));
                    break;
            }
        }
        this.WriteLightCounts(FrameIndex);
    }

    private static bool IsFinite(Vector3 Value)=>float.IsFinite(Value.X)&&float.IsFinite(Value.Y)&&float.IsFinite(Value.Z);

    private static bool TryNormalize(Vector3 Value,out Vector3 Normalized){
        Normalized=Vector3.Zero;
        if(!IsFinite(Value)){
            return false;
        }
        float LengthSquared=Value.LengthSquared();
        if(!float.IsFinite(LengthSquared)||LengthSquared<=1e-12f){
            return false;
        }
        Normalized=Value/MathF.Sqrt(LengthSquared);
        return IsFinite(Normalized);
    }

    private void WriteLocalLight(uint FrameIndex,int Index,in StageLocalLight Submission){
        LocalLightGpuData Data=new(){
            PositionAndRange=new Vector4(Submission.Position,Submission.Range),
            DirectionAndInnerCos=new Vector4(Submission.Direction,Submission.InnerConeCos),
            ColorAndOuterCos=new Vector4(Submission.ColorTimesIntensity,Submission.OuterConeCos),
            TypeAndPadding=new Vector4((float)Submission.Type,-1f,0f,0f),
            RightAndHalfWidth=new Vector4(Submission.Right,Submission.HalfWidth),
            UpAndHalfHeight=new Vector4(Submission.Up,Submission.HalfHeight),
        };
        byte*Destination=this.LocalLightsFrameSlot(FrameIndex)+((uint)Index*LocalLightStride);
        Unsafe.CopyBlock(Destination,&Data,LocalLightStride);
    }

    private void WritePointShadowMetadata(
        uint FrameIndex,int LocalLightIndex,in StageLocalLight Submission,int ProjectionBaseIndex){
        if(Submission.Type!=StageLocalLightType.Point){
            throw new ArgumentException("Only point lights may own six-face atlas shadows.",nameof(Submission));
        }
        Vector4 Metadata=new((float)Submission.Type,ProjectionBaseIndex,Submission.ShadowBiasMeters,0f);
        byte*Destination=this.LocalLightsFrameSlot(FrameIndex)+((uint)LocalLightIndex*LocalLightStride)+48;
        Unsafe.CopyBlock(Destination,&Metadata,(uint)sizeof(Vector4));
    }

    private void WriteSpotShadowMetadata(
        uint FrameIndex,int LocalLightIndex,in StageLocalLight Submission,int ProjectionIndex){
        if(Submission.Type!=StageLocalLightType.Spot){
            throw new ArgumentException("Only spot lights may own projected atlas shadows.",nameof(Submission));
        }
        Vector4 Metadata=new((float)Submission.Type,ProjectionIndex,Submission.ShadowBiasMeters,0f);
        byte*Destination=this.LocalLightsFrameSlot(FrameIndex)+((uint)LocalLightIndex*LocalLightStride)+48;
        Unsafe.CopyBlock(Destination,&Metadata,(uint)sizeof(Vector4));
    }

    /// <summary>
    /// 真の矩形Area／Emissiveライト1つについて、光源の大きさと選択された中心投影インデックスを書き込む。
    /// メタデータレコードは投影インデックスで参照し、ローカルライトレコードにも後段のピクセルシャドウ参照用に同じインデックスを格納する。
    /// </summary>
    private void WriteAreaShadowMetadata(
        uint FrameIndex,int LocalLightIndex,in StageLocalLight Submission,int ProjectionIndex){
        if(Submission.Type!=StageLocalLightType.Area){
            throw new ArgumentException("Only Area/Emissive lights may own area atlas shadows.",nameof(Submission));
        }
        if((uint)ProjectionIndex>=(uint)MaxAreaAndEmissiveShadowProjections){
            throw new ArgumentOutOfRangeException(nameof(ProjectionIndex));
        }

        AreaShadowMetadataGpuData Data=new(){
            SourceRadiusAndPadding=new Vector4(
                MathF.Sqrt((Submission.HalfWidth*Submission.HalfWidth)
                    +(Submission.HalfHeight*Submission.HalfHeight)),
                Math.Clamp(Submission.Range*0.005f,0.01f,0.1f),
                MathF.Max(Submission.Range,
                    Math.Clamp(Submission.Range*0.005f,0.01f,0.1f)+0.01f),0f),
        };
        byte*MetadataDestination=this.AreaShadowMetadataFrameSlot(FrameIndex)
            +((uint)ProjectionIndex*AreaShadowMetadataStride);
        Unsafe.CopyBlock(MetadataDestination,&Data,AreaShadowMetadataStride);

        Vector4 Metadata=new((float)Submission.Type,ProjectionIndex,Submission.ShadowBiasMeters,0f);
        byte*LocalLightDestination=this.LocalLightsFrameSlot(FrameIndex)
            +((uint)LocalLightIndex*LocalLightStride)+48;
        Unsafe.CopyBlock(LocalLightDestination,&Metadata,(uint)sizeof(Vector4));
    }

    private void WriteAreaShadowProjection(
        uint FrameIndex,int ProjectionIndex,Matrix4x4 ViewProjection,in ShadowAtlasTile Tile){
        if((uint)ProjectionIndex>=(uint)MaxAreaAndEmissiveShadowProjections){
            throw new ArgumentOutOfRangeException(nameof(ProjectionIndex));
        }
        AreaShadowProjectionGpuData Data=new(){
            ViewProjection=ViewProjection,
            UvScaleOffset=Tile.UvScaleOffsetIn(this.ShadowAtlasHeight),
        };
        byte*Destination=this.AreaShadowProjectionFrameSlot(FrameIndex)
            +((uint)ProjectionIndex*AreaShadowProjectionStride);
        Unsafe.CopyBlock(Destination,&Data,AreaShadowProjectionStride);
        Unsafe.CopyBlock(this.ShadowConstantsSlot(
            FrameIndex,AreaShadowProjectionConstantSlotOffset+ProjectionIndex),
            &ViewProjection,(uint)sizeof(Matrix4x4));
    }

    /// <summary>Areaライトが送信される前に、独立してバインドされるt9／t10レコードを初期化する。</summary>
    private void WriteAreaShadowDefaults(uint FrameIndex){
        AreaShadowMetadataGpuData Metadata=new(){SourceRadiusAndPadding=Vector4.Zero};
        AreaShadowProjectionGpuData Projection=new(){
            ViewProjection=Matrix4x4.Identity,
            UvScaleOffset=Vector4.Zero,
        };
        for(int ProjectionIndex=0;ProjectionIndex<MaxAreaAndEmissiveShadowProjections;ProjectionIndex++){
            byte*MetadataDestination=this.AreaShadowMetadataFrameSlot(FrameIndex)
                +((uint)ProjectionIndex*AreaShadowMetadataStride);
            Unsafe.CopyBlock(MetadataDestination,&Metadata,AreaShadowMetadataStride);
            byte*ProjectionDestination=this.AreaShadowProjectionFrameSlot(FrameIndex)
                +((uint)ProjectionIndex*AreaShadowProjectionStride);
            Unsafe.CopyBlock(ProjectionDestination,&Projection,AreaShadowProjectionStride);
            Matrix4x4 ViewProjection=Projection.ViewProjection;
            Unsafe.CopyBlock(this.ShadowConstantsSlot(
                FrameIndex,AreaShadowProjectionConstantSlotOffset+ProjectionIndex),
                &ViewProjection,(uint)sizeof(Matrix4x4));
        }
    }

    private void WritePointShadowProjection(
        uint FrameIndex,int ProjectionIndex,Matrix4x4 ViewProjection,in ShadowAtlasTile Tile){
        if((uint)ProjectionIndex>=(uint)MaxPointShadowProjections){
            throw new ArgumentOutOfRangeException(nameof(ProjectionIndex));
        }
        PointShadowProjectionGpuData Data=new(){
            ViewProjection=ViewProjection,
            UvScaleOffset=Tile.UvScaleOffsetIn(this.ShadowAtlasHeight),
        };
        byte*Destination=this.PointShadowProjectionFrameSlot(FrameIndex)
            +((uint)ProjectionIndex*PointShadowProjectionStride);
        Unsafe.CopyBlock(Destination,&Data,PointShadowProjectionStride);
        Unsafe.CopyBlock(this.ShadowConstantsSlot(
            FrameIndex,PointShadowProjectionConstantSlotOffset+ProjectionIndex),
            &ViewProjection,(uint)sizeof(Matrix4x4));
    }

    private void WriteSpotShadowProjection(
        uint FrameIndex,int ProjectionIndex,Matrix4x4 ViewProjection,in ShadowAtlasTile Tile){
        if((uint)ProjectionIndex>=(uint)MaxSpotShadowProjections){
            throw new ArgumentOutOfRangeException(nameof(ProjectionIndex));
        }
        SpotShadowProjectionGpuData Data=new(){
            ViewProjection=ViewProjection,
            UvScaleOffset=Tile.UvScaleOffsetIn(this.ShadowAtlasHeight),
        };
        byte*Destination=this.SpotShadowProjectionFrameSlot(FrameIndex)
            +((uint)ProjectionIndex*SpotShadowProjectionStride);
        Unsafe.CopyBlock(Destination,&Data,SpotShadowProjectionStride);
        Unsafe.CopyBlock(this.ShadowConstantsSlot(FrameIndex,ProjectionIndex+1),
            &ViewProjection,(uint)sizeof(Matrix4x4));
    }

    private void AddForwardPlusTileCandidate(int TileX,int TileY,int LocalLightIndex){
        int TileIndex=(TileY*this.ForwardPlusTileCountX)+TileX;
        var Record=this.ForwardPlusTileRecords.AsSpan(TileIndex*(int)ForwardPlusTileRecordUIntCount,(int)ForwardPlusTileRecordUIntCount);
        uint Count=Record[0];
        if(Count>=(uint)MaxLightsPerForwardPlusTile){
            this.DroppedTileLightReferencesThisFrameValue++;
            return;
        }
        Record[(int)Count+1]=(uint)LocalLightIndex;
        Record[0]=Count+1;
    }

    /// <summary>件数と、使っている番号だけを書く。シェーダーは件数より後ろを読まない。</summary>
    private void PublishForwardPlusTiles(uint FrameIndex){
        const int RecordLength=(int)ForwardPlusTileRecordUIntCount;
        var Target=new Span<uint>(this.ForwardPlusTileFrameSlot(FrameIndex),this.ForwardPlusTileRecords.Length);
        var Source=this.ForwardPlusTileRecords.AsSpan();
        for(int Start=0;Start<Source.Length;Start+=RecordLength){
            Source.Slice(Start,(int)Source[Start]+1).CopyTo(Target.Slice(Start));
        }
    }

    /// <summary>FrameCBの個数を書き込む。ローカルStructuredBuffer数、Directionalシャドウインデックス、Directional数。</summary>
    private void WriteLightCounts(uint FrameIndex){
        var Counts=stackalloc int[4]{this.LocalLightCount,this.DirectionalShadowIndex,this.DirectionalLightCount,this.SpotShadowProjectionCount};
        Unsafe.CopyBlock(this.FrameSlot(FrameIndex)+FrameLightCountsOffset,Counts,16);
    }

    private ulong GetFrameConstantsAddress(uint FrameIndex,int PassIndex=0){
        uint LinearSlot=checked((FrameIndex*(uint)CameraPassCount)+(uint)PassIndex);
        return this.FrameConstantsBuffer->GetGPUVirtualAddress()
            +(LinearSlot*FrameConstantsStride);
    }

    private ulong GetLocalLightsAddress(uint FrameIndex)=>
        this.LocalLightsBuffer->GetGPUVirtualAddress()+(FrameIndex*(LocalLightStride*(uint)MaxLocalLights));

    private ulong GetSpotShadowProjectionAddress(uint FrameIndex)=>
        this.SpotShadowProjectionBuffer->GetGPUVirtualAddress()+(FrameIndex*(SpotShadowProjectionStride*(uint)MaxSpotShadowProjections));

    private ulong GetPointShadowProjectionAddress(uint FrameIndex)=>
        this.PointShadowProjectionBuffer->GetGPUVirtualAddress()+(FrameIndex*(PointShadowProjectionStride*(uint)MaxPointShadowProjections));

    private ulong GetAreaShadowMetadataAddress(uint FrameIndex)=>
        this.AreaShadowMetadataBuffer->GetGPUVirtualAddress()
        +(FrameIndex*(AreaShadowMetadataStride*(uint)MaxAreaAndEmissiveShadowProjections));

    private ulong GetAreaShadowProjectionAddress(uint FrameIndex)=>
        this.AreaShadowProjectionBuffer->GetGPUVirtualAddress()
        +(FrameIndex*(AreaShadowProjectionStride*(uint)MaxAreaAndEmissiveShadowProjections));

    private ulong GetForwardPlusTileListAddress(uint FrameIndex)=>
        this.ForwardPlusTileListBuffer->GetGPUVirtualAddress()+(FrameIndex*this.ForwardPlusTileFrameSize);

    private ulong GetShadowConstantsAddress(uint FrameIndex,int Slot){
        if((uint)Slot>=(uint)ShadowAtlasProjectionConstantSlotCount){
            throw new ArgumentOutOfRangeException(nameof(Slot));
        }
        ulong LinearSlot=((ulong)FrameIndex*(uint)ShadowAtlasProjectionConstantSlotCount)+(uint)Slot;
        return this.ShadowConstantsBuffer->GetGPUVirtualAddress()+(LinearSlot*ConstantAlignment);
    }

    /// <summary>選択されたDirectionalとSpotの投影タイルを、1組のアトラス遷移内で描画する。</summary>
    private void RenderShadowAtlasProjections(){
        if(this.DirectionalShadowIndex<0&&this.PointShadowAtlasProjections.Count==0
            &&this.SpotShadowAtlasProjections.Count==0
            &&this.AreaShadowAtlasProjections.Count==0){
            return;
        }
        D3D12_RESOURCE_BARRIER ToDepth=D3D12_RESOURCE_BARRIER.InitTransition(this.ShadowAtlas,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,D3D12_RESOURCE_STATE_DEPTH_WRITE);
        this.CommandList->ResourceBarrier(1,&ToDepth);
        D3D12_CPU_DESCRIPTOR_HANDLE ShadowDsv=new(this.DsvHeap->GetCPUDescriptorHandleForHeapStart(),1,this.DsvDescriptorSize);
        this.CommandList->OMSetRenderTargets(0,null,FALSE,&ShadowDsv);
        this.CommandList->SetGraphicsRootSignature(this.ShadowRootSignature);
        this.BindShadowInstanceTable();
        this.CommandList->SetPipelineState(this.ShadowPipelineState);
        this.CommandList->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        if(this.DirectionalShadowIndex>=0){
            for(var Cascade=0;Cascade<DirectionalShadowCascades.Count;Cascade++){
                this.RenderShadowAtlasProjection(new ShadowAtlasProjection(DirectionalShadowCascades.TileFor(Cascade,this.ShadowAtlasCascadeResolution),CascadeConstantSlot(Cascade)),ShadowDsv);
            }
        }
        foreach(ShadowAtlasProjection Projection in this.PointShadowAtlasProjections){
            this.RenderShadowAtlasProjection(Projection,ShadowDsv);
        }
        foreach(ShadowAtlasProjection Projection in this.SpotShadowAtlasProjections){
            this.RenderShadowAtlasProjection(Projection,ShadowDsv);
        }
        foreach(ShadowAtlasProjection Projection in this.AreaShadowAtlasProjections){
            this.RenderShadowAtlasProjection(Projection,ShadowDsv);
        }
        D3D12_RESOURCE_BARRIER ToShader=D3D12_RESOURCE_BARRIER.InitTransition(this.ShadowAtlas,D3D12_RESOURCE_STATE_DEPTH_WRITE,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
        this.CommandList->ResourceBarrier(1,&ToShader);
    }

    private void RenderShadowAtlasProjection(
        in ShadowAtlasProjection Projection,D3D12_CPU_DESCRIPTOR_HANDLE ShadowDsv){
        ShadowAtlasTile Tile=Projection.Tile;
        RECT ShadowScissor=new(){left=Tile.X,top=Tile.Y,right=Tile.X+Tile.Width,bottom=Tile.Y+Tile.Height};
        this.CommandList->ClearDepthStencilView(ShadowDsv,D3D12_CLEAR_FLAGS.D3D12_CLEAR_FLAG_DEPTH,1.0f,0,1,&ShadowScissor);
        this.CommandList->SetGraphicsRootConstantBufferView(0,
            this.GetShadowConstantsAddress(this.FrameIndex,Projection.ShadowConstantsSlot));
        D3D12_VIEWPORT ShadowViewport=new(){
            TopLeftX=Tile.X,TopLeftY=Tile.Y,Width=Tile.Width,Height=Tile.Height,
            MinDepth=0f,MaxDepth=1f,
        };
        this.CommandList->RSSetViewports(1,&ShadowViewport);
        this.CommandList->RSSetScissorRects(1,&ShadowScissor);
        var VariantAvailable=this.VirtualGeometryPipelineFor(StagePipelines.Shadow)!=null;
        for(var I=0;I<this.ObjectCount;I++){
            if(!this.ObjectActive[I]||!this.CastsShadow(I)||this.SkipsNormalDraw(I,VariantAvailable)){continue;}
            this.UseShadowPipelineFor(I);
            if(this.FillsVolume(I)){
                this.DrawVolume(I,ShadowVertexExtrasRootParameter);
                continue;
            }
            var MeshIndex=this.ObjectMeshIndices[I];
            this.SetDrawConstants(I,this.BindVertexExtras(I,ShadowVertexExtrasRootParameter));
            fixed(D3D12_VERTEX_BUFFER_VIEW*PVertexBufferView=&this.VertexBufferViews[MeshIndex])
            fixed(D3D12_INDEX_BUFFER_VIEW*PIndexBufferView=&this.IndexBufferViews[MeshIndex]){
                this.CommandList->IASetVertexBuffers(0,1,PVertexBufferView);
                this.CommandList->IASetIndexBuffer(PIndexBufferView);
                this.CommandList->DrawIndexedInstanced(this.IndexCounts[MeshIndex],1,0,0,0);
            }
        }
        this.UseShadowPipelineFor(-1);
        // 仮想ジオメトリの物体は、主ビューで選んだ塊で影を落とす（M0130 単位 5）。
        _=this.DrawSelectedVirtualGeometry(StagePipelines.Shadow,ShadowVirtualGeometryVerticesRootParameter,Index=>!this.ObjectNoShadow[Index]);
    }
}
