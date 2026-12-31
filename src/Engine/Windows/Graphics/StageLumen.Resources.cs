using AIGameEngine.Rendering;
using AIGameEngine.Rendering.Pipeline;
using System.Numerics;
using System.Runtime.InteropServices;
using AIGameEngine.ShaderArtifacts;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_RANGE_TYPE;
using static TerraFX.Interop.DirectX.D3D12_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D12_ROOT_PARAMETER_TYPE;
using static TerraFX.Interop.DirectX.D3D12_SHADER_VISIBILITY;
using static TerraFX.Interop.DirectX.DirectX;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;
using static TerraFX.Interop.Windows.Windows;
namespace AIGameEngine.Graphics.D3D12;

internal sealed unsafe partial class StageLumen{
    // ---------------------------------------------------------------------------------------------------------------------------------------
    // リソース。
    private void EnsurePipeline(){
        if(this.Pipelines.Length!=0){
            return;
        }
        if(!ShaderArtifactRuntime.TryLoad(this.ArtifactPath,ShaderArtifactTargetKind.Compute,out var Package,out var Error)||Package is null){
            throw new InvalidDataException($"The Lumen-like lighting requires '{this.ArtifactPath}': {Error}");
        }
        this.RootSignature=this.CreateRootSignature();
        this.Pipelines=new ID3D12PipelineState*[PassCount];
        for(var Pass=0;Pass<this.Pipelines.Length;Pass++){
            this.Pipelines[Pass]=D3D12ComputePipelineHelper.Create(this.Device.Device,this.RootSignature,Package.GetBytecode(PassEntries[Pass]),$"Lumen pipeline '{PassEntries[Pass]}'");
        }
        this.DescriptorHeap=this.CreateHeap(D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV,DescriptorCount,D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE);
        this.RtvHeap=this.CreateHeap(D3D12_DESCRIPTOR_HEAP_TYPE_RTV,5,D3D12_DESCRIPTOR_HEAP_FLAG_NONE);
        this.DsvHeap=this.CreateHeap(D3D12_DESCRIPTOR_HEAP_TYPE_DSV,2,D3D12_DESCRIPTOR_HEAP_FLAG_NONE);
        this.DescriptorSize=this.Device.Device->GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV);
        this.RtvSize=this.Device.Device->GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_RTV);
        this.DsvSize=this.Device.Device->GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_DSV);
        this.ConstantsBuffer=this.CreateUploadBuffer((ulong)this.FrameCount*PassCount*ConstantsStride,out this.ConstantsMapped);
        this.CaptureConstants=this.CreateUploadBuffer((ulong)this.FrameCount*MaximumCaptures*this.FrameConstantsStride,out this.CaptureConstantsMapped);
        D3D12_HEAP_PROPERTIES DefaultHeap=new(D3D12_HEAP_TYPE_DEFAULT);
        var DummyDesc=D3D12_RESOURCE_DESC.Buffer(256);
        ID3D12Resource*Dummy;
        D3D12Diagnostics.EnsureSuccess(this.Device.Device->CreateCommittedResource(&DefaultHeap,D3D12_HEAP_FLAG_NONE,&DummyDesc,D3D12_RESOURCE_STATE_COMMON,null,__uuidof<ID3D12Resource>(),(void**)&Dummy),
            "ID3D12Device::CreateCommittedResource","creating the Lumen placeholder buffer");
        this.DummyBuffer=Dummy;
        // レンダラーのリソースが記述されるまでは、外部スロットにnullビューを保持する。
        for(var Slot=0;Slot<SrvCount;Slot++){
            this.WriteTextureSrv(null,RadianceFormat,Slot);
        }
        this.HistoryExposure=this.CreateBuffer(16);
        D3D12_SHADER_RESOURCE_VIEW_DESC ExposureSrv=new(){Format=DXGI_FORMAT_UNKNOWN,ViewDimension=D3D12_SRV_DIMENSION.D3D12_SRV_DIMENSION_BUFFER,Shader4ComponentMapping=(uint)TerraFX.Interop.DirectX.D3D12.D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING};
        ExposureSrv.Buffer=new D3D12_BUFFER_SRV{FirstElement=0,NumElements=1,StructureByteStride=16};
        this.Device.Device->CreateShaderResourceView(this.HistoryExposure,&ExposureSrv,this.CpuHandle(SrvHistoryExposure));
        for(var Level=0;Level<GlobalDistanceFieldSettings.MaximumClipmapCount;Level++){
            D3D12_SHADER_RESOURCE_VIEW_DESC Srv=new(){Format=DXGI_FORMAT_R16_FLOAT,ViewDimension=D3D12_SRV_DIMENSION.D3D12_SRV_DIMENSION_TEXTURE3D,Shader4ComponentMapping=(uint)TerraFX.Interop.DirectX.D3D12.D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING};
            Srv.Texture3D.MipLevels=1;
            this.Device.Device->CreateShaderResourceView(null,&Srv,this.CpuHandle(SrvClipmap+Level));
        }
        this.WriteTextureUav(null,RadianceFormat,UavVisualize);
    }
    private void EnsureTier(in LumenTier Tier,Action WaitForGpuIdle){
        var Key=new TierKey(Tier.AtlasTexels,Tier.CacheLevels,Tier.CacheResolution);
        if(this.Tier==Key){
            return;
        }
        if(this.Tier is not null){
            WaitForGpuIdle();
        }
        this.ReleaseTierResources();
        this.Tier=Key;
        this.Atlas=new LumenCardAtlas(Tier.AtlasTexels);
        this.CardPlan=LumenCardPlan.Full;
        (this.PlannedObjects,this.FramesSinceRepack,this.AllocationFailed)=(0,0,false);
        for(var Index=0;Index<this.Objects.Length;Index++){
            this.Objects[Index]=default;
        }
        var Size=Tier.AtlasTexels;
        D3D12_CLEAR_VALUE ColorClear=new(){Format=CardAlbedoFormat};
        this.CardAlbedo=this.CreateTexture(CardAlbedoFormat,Size,Size,D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET,&ColorClear);
        this.CardNormal=this.CreateTexture(CardNormalFormat,Size,Size,D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET,&ColorClear);
        D3D12_CLEAR_VALUE EmissiveClear=new(){Format=CardEmissiveFormat};
        this.CardEmissive=this.CreateTexture(CardEmissiveFormat,Size,Size,D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET,&EmissiveClear);
        D3D12_CLEAR_VALUE DepthClear=new(){Format=DXGI_FORMAT_D32_FLOAT};
        DepthClear.DepthStencil.Depth=1f;
        this.CardDepth=this.CreateTexture(DXGI_FORMAT_R32_TYPELESS,Size,Size,D3D12_RESOURCE_FLAG_ALLOW_DEPTH_STENCIL,&DepthClear);
        this.CardRadiance=this.CreateTexture(RadianceFormat,Size,Size,D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS,null);
        this.WriteRtv(this.CardAlbedo,CardAlbedoFormat,RtvCardAlbedo);
        this.WriteRtv(this.CardNormal,CardNormalFormat,RtvCardAlbedo+1);
        this.WriteRtv(this.CardEmissive,CardEmissiveFormat,RtvCardAlbedo+2);
        this.WriteDsv(this.CardDepth,DsvCard);
        this.WriteTextureSrv(this.CardAlbedo,CardAlbedoFormat,SrvCardAlbedo);
        this.WriteTextureSrv(this.CardNormal,CardNormalFormat,SrvCardNormal);
        this.WriteTextureSrv(this.CardEmissive,CardEmissiveFormat,SrvCardEmissive);
        this.WriteTextureSrv(this.CardDepth,DXGI_FORMAT_R32_FLOAT,SrvCardDepth);
        this.WriteTextureSrv(this.CardRadiance,RadianceFormat,SrvCardRadiance);
        this.WriteTextureUav(this.CardRadiance,RadianceFormat,UavCardRadiance);
        this.CardIndirect=this.CreateTexture(RadianceFormat,Size,Size,D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS,null,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
        this.WriteTextureUav(this.CardIndirect,RadianceFormat,UavCardIndirect);
        // 放射輝度キャッシュ：プローブごとにアトラスタイル1つとSH係数9つ。
        this.CacheProbeCount=Tier.CacheLevels*Tier.CacheResolution*Tier.CacheResolution*Tier.CacheResolution;
        this.CacheProbesPerRow=(int)MathF.Ceiling(MathF.Sqrt(this.CacheProbeCount));
        var Rows=(this.CacheProbeCount+this.CacheProbesPerRow-1)/this.CacheProbesPerRow;
        this.CacheRadiance=this.CreateTexture(RadianceFormat,this.CacheProbesPerRow*CacheTile,Rows*CacheTile,D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS,null);
        this.CacheIrradiance=this.CreateBuffer((ulong)this.CacheProbeCount*9*16);
        this.WriteTextureSrv(this.CacheRadiance,RadianceFormat,SrvCacheRadiance);
        this.WriteTextureUav(this.CacheRadiance,RadianceFormat,UavCacheRadiance);
        this.WriteBufferViews(this.CacheIrradiance,this.CacheProbeCount*9,SrvCacheIrradiance,UavCacheIrradiance);
        this.CacheScheduler.Reset(Tier.CacheLevels,Tier.CacheResolution);
        this.InvalidateHistory();
    }
    private void EnsureScreen(int Width,int Height,in LumenTier Tier,Action WaitForGpuIdle){
        var Key=(Width,Height,Tier.ProbeTexels,Tier.ReflectionDownsample);
        if(this.ScreenKey==Key){
            return;
        }
        // サイズ変更はResizeから行う。GPU完了を待ち、先にReleaseScreenを呼び出す。別の変更では、フレームが読み取り中の可能性があるターゲットを置き換える。
        if(this.ScreenKey is not null){
            WaitForGpuIdle();
        }
        this.ReleaseScreen();
        this.ScreenKey=Key;
        this.ProbeCountX=(Width+Tier.ProbeTexels-1)/Tier.ProbeTexels;
        this.ProbeCountY=(Height+Tier.ProbeTexels-1)/Tier.ProbeTexels;
        this.TraceWidth=(Width+Tier.ReflectionDownsample-1)/Tier.ReflectionDownsample;
        this.TraceHeight=(Height+Tier.ReflectionDownsample-1)/Tier.ReflectionDownsample;
        D3D12_CLEAR_VALUE ColorClear=new(){Format=SurfaceNormalFormat};
        this.SurfaceNormal=this.CreateTexture(SurfaceNormalFormat,Width,Height,D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET,&ColorClear);
        D3D12_CLEAR_VALUE DistanceClear=new(){Format=SurfaceDistanceFormat};
        this.SurfaceDistance=this.CreateTexture(SurfaceDistanceFormat,Width,Height,D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET,&DistanceClear);
        this.PreviousSurfaceNormal=this.CreateTexture(SurfaceNormalFormat,Width,Height,D3D12_RESOURCE_FLAG_NONE,null);
        this.PreviousSurfaceDistance=this.CreateTexture(SurfaceDistanceFormat,Width,Height,D3D12_RESOURCE_FLAG_NONE,null);
        D3D12_CLEAR_VALUE DepthClear=new(){Format=DXGI_FORMAT_D32_FLOAT};
        DepthClear.DepthStencil.Depth=1f;
        this.SurfaceDepth=this.CreateTexture(DXGI_FORMAT_D32_FLOAT,Width,Height,D3D12_RESOURCE_FLAG_ALLOW_DEPTH_STENCIL,&DepthClear,D3D12_RESOURCE_STATE_DEPTH_WRITE);
        this.SceneColorHistory=this.CreateTexture(RadianceFormat,Width,Height,D3D12_RESOURCE_FLAG_NONE,null);
        this.ProbeRadiance=this.CreateTexture(RadianceFormat,this.ProbeCountX*OctahedronTexels,this.ProbeCountY*OctahedronTexels,D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS,null);
        var Probes=this.ProbeCountX*this.ProbeCountY;
        this.ProbeInfo=this.CreateBuffer((ulong)Probes*2*16);
        this.ProbeSh=this.CreateBuffer((ulong)Probes*9*16);
        this.Diffuse=this.CreateTexture(IrradianceFormat,Width,Height,D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS,null);
        this.DiffuseHistory=this.CreateTexture(IrradianceFormat,Width,Height,D3D12_RESOURCE_FLAG_NONE,null);
        this.DiffuseFrames=this.CreateTexture(DXGI_FORMAT_R8_UNORM,Width,Height,D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS,null);
        this.DiffuseFramesHistory=this.CreateTexture(DXGI_FORMAT_R8_UNORM,Width,Height,D3D12_RESOURCE_FLAG_NONE,null);
        this.ReflectionTrace=this.CreateTexture(RadianceFormat,this.TraceWidth,this.TraceHeight,D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS,null);
        this.Reflection=this.CreateTexture(RadianceFormat,Width,Height,D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS,null);
        this.ReflectionHistory=this.CreateTexture(RadianceFormat,Width,Height,D3D12_RESOURCE_FLAG_NONE,null);
        this.OcclusionTrace=this.CreateTexture(OcclusionTraceFormat,Width,Height,D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS,null);
        this.Occlusion=this.CreateTexture(OcclusionFormat,Width,Height,D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS,null);
        this.OcclusionHistory=this.CreateTexture(OcclusionFormat,Width,Height,D3D12_RESOURCE_FLAG_NONE,null);
        this.WriteRtv(this.SurfaceNormal,SurfaceNormalFormat,RtvSurfaceNormal);
        this.WriteRtv(this.SurfaceDistance,SurfaceDistanceFormat,RtvSurfaceNormal+1);
        D3D12_DEPTH_STENCIL_VIEW_DESC Dsv=new(){Format=DXGI_FORMAT_D32_FLOAT,ViewDimension=D3D12_DSV_DIMENSION.D3D12_DSV_DIMENSION_TEXTURE2D};
        this.Device.Device->CreateDepthStencilView(this.SurfaceDepth,&Dsv,this.SurfaceDsv);
        this.WriteTextureSrv(this.SurfaceNormal,SurfaceNormalFormat,SrvSurfaceNormal);
        this.WriteTextureSrv(this.SurfaceDistance,SurfaceDistanceFormat,SrvSurfaceDistance);
        this.WriteTextureSrv(this.PreviousSurfaceNormal,SurfaceNormalFormat,SrvPreviousSurfaceNormal);
        this.WriteTextureSrv(this.PreviousSurfaceDistance,SurfaceDistanceFormat,SrvPreviousSurfaceDistance);
        this.WriteTextureSrv(this.SceneColorHistory,RadianceFormat,SrvSceneColorHistory);
        this.WriteTextureSrv(this.ProbeRadiance,RadianceFormat,SrvProbeRadiance);
        this.WriteTextureUav(this.ProbeRadiance,RadianceFormat,UavProbeRadiance);
        this.WriteBufferViews(this.ProbeInfo,Probes*2,SrvProbeInfo,UavProbeInfo);
        this.WriteBufferViews(this.ProbeSh,Probes*9,SrvProbeSh,UavProbeSh);
        this.WriteTextureSrv(this.DiffuseHistory,IrradianceFormat,SrvDiffuseHistory);
        this.WriteTextureUav(this.Diffuse,IrradianceFormat,UavDiffuse);
        this.WriteTextureSrv(this.DiffuseFramesHistory,DXGI_FORMAT_R8_UNORM,SrvDiffuseFramesHistory);
        this.WriteTextureUav(this.DiffuseFrames,DXGI_FORMAT_R8_UNORM,UavDiffuseFrames);
        this.WriteTextureSrv(this.ReflectionHistory,RadianceFormat,SrvReflectionHistory);
        this.WriteTextureSrv(this.ReflectionTrace,RadianceFormat,SrvReflectionTrace);
        this.WriteTextureUav(this.ReflectionTrace,RadianceFormat,UavReflectionTrace);
        this.WriteTextureUav(this.Reflection,RadianceFormat,UavReflection);
        this.WriteTextureSrv(this.OcclusionTrace,OcclusionTraceFormat,SrvOcclusionTrace);
        this.WriteTextureUav(this.OcclusionTrace,OcclusionTraceFormat,UavOcclusionTrace);
        this.WriteTextureSrv(this.OcclusionHistory,OcclusionFormat,SrvOcclusionHistory);
        this.WriteTextureUav(this.Occlusion,OcclusionFormat,UavOcclusion);
        this.InvalidateHistory();
        this.Generation++;
    }
    /// <summary>画面サイズのターゲットを解放する。呼び出し側がGPUで未使用であることを保証する（Resizeは事前に完了を待つ）。</summary>
    internal void ReleaseScreen(){
        ReleaseResource(ref this.SurfaceNormal);
        ReleaseResource(ref this.SurfaceDistance);
        ReleaseResource(ref this.PreviousSurfaceNormal);
        ReleaseResource(ref this.PreviousSurfaceDistance);
        ReleaseResource(ref this.SurfaceDepth);
        ReleaseResource(ref this.SceneColorHistory);
        ReleaseResource(ref this.ProbeRadiance);
        ReleaseResource(ref this.ProbeInfo);
        ReleaseResource(ref this.ProbeSh);
        ReleaseResource(ref this.Diffuse);
        ReleaseResource(ref this.DiffuseHistory);
        ReleaseResource(ref this.DiffuseFrames);
        ReleaseResource(ref this.DiffuseFramesHistory);
        ReleaseResource(ref this.ReflectionTrace);
        ReleaseResource(ref this.OcclusionTrace);
        ReleaseResource(ref this.Occlusion);
        ReleaseResource(ref this.OcclusionHistory);
        ReleaseResource(ref this.Reflection);
        ReleaseResource(ref this.ReflectionHistory);
        this.ScreenKey=null;
        // 色の画像も作り直される。新しい画像が同じアドレスになることがあるので、確認用の表示のビューを必ず書き直させる。
        this.DescribedSceneColor=0;
        this.InvalidateHistory();
    }
    private void ReleaseTierResources(){
        ReleaseResource(ref this.CardAlbedo);
        ReleaseResource(ref this.CardNormal);
        ReleaseResource(ref this.CardEmissive);
        ReleaseResource(ref this.CardDepth);
        ReleaseResource(ref this.CardRadiance);
        ReleaseResource(ref this.CardIndirect);
        ReleaseResource(ref this.CacheRadiance);
        ReleaseResource(ref this.CacheIrradiance);
        this.Atlas=null;
        this.Tier=null;
    }
    private static void ReleaseResource(ref ID3D12Resource*Resource){
        if(Resource!=null){
            _=Resource->Release();
            Resource=null;
        }
    }
    private ID3D12RootSignature*CreateRootSignature(){
        D3D12_DESCRIPTOR_RANGE SrvRange=new(){RangeType=D3D12_DESCRIPTOR_RANGE_TYPE_SRV,NumDescriptors=SrvCount,BaseShaderRegister=13};
        D3D12_DESCRIPTOR_RANGE UavRange=new(){RangeType=D3D12_DESCRIPTOR_RANGE_TYPE_UAV,NumDescriptors=DescriptorCount-SrvCount,BaseShaderRegister=0};
        D3D12_ROOT_PARAMETER*Parameters=stackalloc D3D12_ROOT_PARAMETER[17];
        for(var Index=0;Index<2;Index++){
            Parameters[Index]=new D3D12_ROOT_PARAMETER{ParameterType=D3D12_ROOT_PARAMETER_TYPE_CBV,ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL};
            Parameters[Index].Descriptor=new D3D12_ROOT_DESCRIPTOR{ShaderRegister=(uint)Index};
        }
        for(var Index=0;Index<13;Index++){
            Parameters[2+Index]=new D3D12_ROOT_PARAMETER{ParameterType=D3D12_ROOT_PARAMETER_TYPE_SRV,ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL};
            Parameters[2+Index].Descriptor=new D3D12_ROOT_DESCRIPTOR{ShaderRegister=(uint)Index};
        }
        Parameters[15]=new D3D12_ROOT_PARAMETER{ParameterType=D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE,ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL};
        Parameters[15].DescriptorTable=new D3D12_ROOT_DESCRIPTOR_TABLE{NumDescriptorRanges=1,pDescriptorRanges=&SrvRange};
        Parameters[16]=new D3D12_ROOT_PARAMETER{ParameterType=D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE,ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL};
        Parameters[16].DescriptorTable=new D3D12_ROOT_DESCRIPTOR_TABLE{NumDescriptorRanges=1,pDescriptorRanges=&UavRange};
        D3D12_STATIC_SAMPLER_DESC*Samplers=stackalloc D3D12_STATIC_SAMPLER_DESC[4];
        Samplers[0]=new(){
            Filter=D3D12_FILTER.D3D12_FILTER_MIN_MAG_MIP_LINEAR,
            AddressU=D3D12_TEXTURE_ADDRESS_MODE.D3D12_TEXTURE_ADDRESS_MODE_CLAMP,
            AddressV=D3D12_TEXTURE_ADDRESS_MODE.D3D12_TEXTURE_ADDRESS_MODE_CLAMP,
            AddressW=D3D12_TEXTURE_ADDRESS_MODE.D3D12_TEXTURE_ADDRESS_MODE_CLAMP,
            ComparisonFunc=D3D12_COMPARISON_FUNC.D3D12_COMPARISON_FUNC_NEVER,
            MaxLOD=float.MaxValue,
            ShaderRegister=0,
            ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL,
        };
        Samplers[1]=Samplers[0];
        Samplers[1].AddressU=D3D12_TEXTURE_ADDRESS_MODE.D3D12_TEXTURE_ADDRESS_MODE_WRAP;
        Samplers[1].AddressV=D3D12_TEXTURE_ADDRESS_MODE.D3D12_TEXTURE_ADDRESS_MODE_WRAP;
        Samplers[1].AddressW=D3D12_TEXTURE_ADDRESS_MODE.D3D12_TEXTURE_ADDRESS_MODE_WRAP;
        Samplers[1].ShaderRegister=1;
        Samplers[2]=new(){
            Filter=D3D12_FILTER.D3D12_FILTER_COMPARISON_MIN_MAG_LINEAR_MIP_POINT,
            AddressU=D3D12_TEXTURE_ADDRESS_MODE.D3D12_TEXTURE_ADDRESS_MODE_BORDER,
            AddressV=D3D12_TEXTURE_ADDRESS_MODE.D3D12_TEXTURE_ADDRESS_MODE_BORDER,
            AddressW=D3D12_TEXTURE_ADDRESS_MODE.D3D12_TEXTURE_ADDRESS_MODE_BORDER,
            ComparisonFunc=D3D12_COMPARISON_FUNC.D3D12_COMPARISON_FUNC_LESS_EQUAL,
            BorderColor=D3D12_STATIC_BORDER_COLOR.D3D12_STATIC_BORDER_COLOR_OPAQUE_WHITE,
            MaxLOD=float.MaxValue,
            ShaderRegister=2,
            ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL,
        };
        Samplers[3]=Samplers[0];
        Samplers[3].Filter=D3D12_FILTER.D3D12_FILTER_MIN_MAG_MIP_POINT;
        Samplers[3].ShaderRegister=3;
        D3D12_ROOT_SIGNATURE_DESC Desc=new(){NumParameters=17,pParameters=Parameters,NumStaticSamplers=4,pStaticSamplers=Samplers};
        return D3D12RootSignatureHelper.Create(this.Device.Device,Desc,"Lumen root signature");
    }
    private ID3D12DescriptorHeap*CreateHeap(D3D12_DESCRIPTOR_HEAP_TYPE Type,uint Count,D3D12_DESCRIPTOR_HEAP_FLAGS Flags){
        D3D12_DESCRIPTOR_HEAP_DESC Desc=new(){Type=Type,NumDescriptors=Count,Flags=Flags};
        ID3D12DescriptorHeap*Heap;
        D3D12Diagnostics.EnsureSuccess(this.Device.Device->CreateDescriptorHeap(&Desc,__uuidof<ID3D12DescriptorHeap>(),(void**)&Heap),
            "ID3D12Device::CreateDescriptorHeap","creating a Lumen descriptor heap");
        return Heap;
    }
    private ID3D12Resource*CreateTexture(DXGI_FORMAT Format,int Width,int Height,D3D12_RESOURCE_FLAGS Flags,D3D12_CLEAR_VALUE*Clear,D3D12_RESOURCE_STATES State=ShaderResourceState){
        var Desc=D3D12_RESOURCE_DESC.Tex2D(Format,(ulong)Math.Max(Width,1),(uint)Math.Max(Height,1),1,1);
        Desc.Flags|=Flags;
        D3D12_HEAP_PROPERTIES Heap=new(D3D12_HEAP_TYPE_DEFAULT);
        ID3D12Resource*Resource;
        D3D12Diagnostics.EnsureSuccess(this.Device.Device->CreateCommittedResource(&Heap,D3D12_HEAP_FLAG_NONE,&Desc,State,Clear,__uuidof<ID3D12Resource>(),(void**)&Resource),
            "ID3D12Device::CreateCommittedResource","creating a Lumen texture");
        return Resource;
    }
    private ID3D12Resource*CreateBuffer(ulong Size){
        var Desc=D3D12_RESOURCE_DESC.Buffer(Math.Max(Size,16UL),D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS);
        D3D12_HEAP_PROPERTIES Heap=new(D3D12_HEAP_TYPE_DEFAULT);
        ID3D12Resource*Resource;
        D3D12Diagnostics.EnsureSuccess(this.Device.Device->CreateCommittedResource(&Heap,D3D12_HEAP_FLAG_NONE,&Desc,ShaderResourceState,null,__uuidof<ID3D12Resource>(),(void**)&Resource),
            "ID3D12Device::CreateCommittedResource","creating a Lumen buffer");
        return Resource;
    }
    private ID3D12Resource*CreateUploadBuffer(ulong Size,out byte*Mapped){
        D3D12_HEAP_PROPERTIES Heap=new(D3D12_HEAP_TYPE_UPLOAD);
        var Desc=D3D12_RESOURCE_DESC.Buffer(Math.Max(Size,16UL));
        ID3D12Resource*Resource;
        D3D12Diagnostics.EnsureSuccess(this.Device.Device->CreateCommittedResource(&Heap,D3D12_HEAP_FLAG_NONE,&Desc,D3D12_RESOURCE_STATE_GENERIC_READ,null,__uuidof<ID3D12Resource>(),(void**)&Resource),
            "ID3D12Device::CreateCommittedResource","creating a Lumen upload buffer");
        D3D12_RANGE NoRead=new();
        byte*Pointer;
        D3D12Diagnostics.EnsureSuccess(Resource->Map(0,&NoRead,(void**)&Pointer),"ID3D12Resource::Map","mapping a Lumen upload buffer");
        Mapped=Pointer;
        return Resource;
    }
    private void WriteRtv(ID3D12Resource*Resource,DXGI_FORMAT Format,int Slot){
        D3D12_RENDER_TARGET_VIEW_DESC Rtv=new(){Format=Format,ViewDimension=D3D12_RTV_DIMENSION.D3D12_RTV_DIMENSION_TEXTURE2D};
        this.Device.Device->CreateRenderTargetView(Resource,&Rtv,new D3D12_CPU_DESCRIPTOR_HANDLE(this.RtvHeap->GetCPUDescriptorHandleForHeapStart(),Slot,this.RtvSize));
    }
    private void WriteDsv(ID3D12Resource*Resource,int Slot){
        D3D12_DEPTH_STENCIL_VIEW_DESC Dsv=new(){Format=DXGI_FORMAT_D32_FLOAT,ViewDimension=D3D12_DSV_DIMENSION.D3D12_DSV_DIMENSION_TEXTURE2D};
        this.Device.Device->CreateDepthStencilView(Resource,&Dsv,new D3D12_CPU_DESCRIPTOR_HANDLE(this.DsvHeap->GetCPUDescriptorHandleForHeapStart(),Slot,this.DsvSize));
    }
    private void WriteTextureSrv(ID3D12Resource*Resource,DXGI_FORMAT Format,int Slot){
        D3D12_SHADER_RESOURCE_VIEW_DESC Srv=new(){Format=Format,ViewDimension=D3D12_SRV_DIMENSION.D3D12_SRV_DIMENSION_TEXTURE2D,Shader4ComponentMapping=(uint)TerraFX.Interop.DirectX.D3D12.D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING};
        Srv.Texture2D.MipLevels=uint.MaxValue;
        this.Device.Device->CreateShaderResourceView(Resource,&Srv,this.CpuHandle(Slot));
    }
    private void WriteTextureUav(ID3D12Resource*Resource,DXGI_FORMAT Format,int Slot){
        D3D12_UNORDERED_ACCESS_VIEW_DESC Uav=new(){Format=Format,ViewDimension=D3D12_UAV_DIMENSION.D3D12_UAV_DIMENSION_TEXTURE2D};
        this.Device.Device->CreateUnorderedAccessView(Resource,null,&Uav,this.CpuHandle(Slot));
    }
    private void WriteBufferViews(ID3D12Resource*Resource,int Elements,int SrvSlot,int UavSlot){
        D3D12_SHADER_RESOURCE_VIEW_DESC Srv=new(){Format=DXGI_FORMAT_UNKNOWN,ViewDimension=D3D12_SRV_DIMENSION.D3D12_SRV_DIMENSION_BUFFER,Shader4ComponentMapping=(uint)TerraFX.Interop.DirectX.D3D12.D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING};
        Srv.Buffer=new D3D12_BUFFER_SRV{FirstElement=0,NumElements=(uint)Elements,StructureByteStride=16};
        this.Device.Device->CreateShaderResourceView(Resource,&Srv,this.CpuHandle(SrvSlot));
        D3D12_UNORDERED_ACCESS_VIEW_DESC Uav=new(){Format=DXGI_FORMAT_UNKNOWN,ViewDimension=D3D12_UAV_DIMENSION.D3D12_UAV_DIMENSION_BUFFER};
        Uav.Buffer=new D3D12_BUFFER_UAV{FirstElement=0,NumElements=(uint)Elements,StructureByteStride=16};
        this.Device.Device->CreateUnorderedAccessView(Resource,null,&Uav,this.CpuHandle(UavSlot));
    }
    private D3D12_CPU_DESCRIPTOR_HANDLE CpuHandle(int Slot)=>new(this.DescriptorHeap->GetCPUDescriptorHandleForHeapStart(),Slot,this.DescriptorSize);
    // ---------------------------------------------------------------------------------------------------------------------------------------
    // テスト専用の読み戻し（呼び出し側がキューをアイドル状態にすること）。
    internal (Vector4[]Texels,int Width,int Height)ReadDiffuseForTesting(){
        if(this.Diffuse==null){
            throw new InvalidOperationException("The Lumen-like lighting has not run yet.");
        }
        var (Data,RowPitch,Width,Height)=GpuTextureReadback.Read(this.Device,this.Diffuse,ShaderResourceState);
        var Result=new Vector4[Width*Height];
        fixed(byte*Bytes=Data){
            for(var Y=0;Y<Height;Y++){
                new ReadOnlySpan<Vector4>(Bytes+Y*RowPitch,Width).CopyTo(Result.AsSpan(Y*Width,Width));
            }
        }
        return (Result,Width,Height);
    }
    internal (float[]Distances,int Width,int Height)ReadSurfaceDistancesForTesting(){
        if(this.SurfaceDistance==null){
            throw new InvalidOperationException("The Lumen-like surface prepass has not run yet.");
        }
        var (Data,RowPitch,Width,Height)=GpuTextureReadback.Read(this.Device,this.SurfaceDistance,ShaderResourceState);
        var Distances=new float[Width*Height];
        fixed(byte*Bytes=Data){
            for(var Y=0;Y<Height;Y++){
                new ReadOnlySpan<float>(Bytes+Y*RowPitch,Width).CopyTo(Distances.AsSpan(Y*Width,Width));
            }
        }
        return (Distances,Width,Height);
    }
    internal (Vector4[]Texels,int Width,int Height)ReadReflectionForTesting()=>this.ReadHalfTexture(this.Reflection);
    /// <summary>スクリーンプローブがトレースした放射輝度。プローブ(x, y)ごとに、(8x, 8y)から8 x 8の八面体タイルを保持する。</summary>
    internal (Vector4[]Texels,int Width,int Height)ReadProbeRadianceForTesting()=>this.ReadHalfTexture(this.ProbeRadiance);
    internal (int X,int Y,int Texels)ProbeLayoutForTesting=>(this.ProbeCountX,this.ProbeCountY,this.Plan.Tier.ProbeTexels);
    /// <summary>レンダラーのオブジェクト1つにあるカードのサーフェスキャッシュ放射輝度。対象テクセルの平均値と、対象テクセル数。</summary>
    internal (Vector3 Average,int Covered)ReadCardForTesting(int ObjectIndex,int Face){
        if((uint)ObjectIndex>=(uint)this.Objects.Length||!this.Objects[ObjectIndex].Tracked||!this.Objects[ObjectIndex].Faces[Face].Allocated){
            return (Vector3.Zero,0);
        }
        var Card=this.Objects[ObjectIndex].Faces[Face];
        var (Radiance,Width,_)=this.ReadHalfTexture(this.CardRadiance);
        var Total=Vector3.Zero;
        var Covered=0;
        for(var Y=Card.Y;Y<Card.Y+Card.Height;Y++){
            for(var X=Card.X;X<Card.X+Card.Width;X++){
                var Texel=Radiance[Y*Width+X];
                if(Texel.W>0.5f){
                    Total+=new Vector3(Texel.X,Texel.Y,Texel.Z);
                    Covered++;
                }
            }
        }
        return (Covered>0?Total/Covered:Vector3.Zero,Covered);
    }
    private (Vector4[]Texels,int Width,int Height)ReadHalfTexture(ID3D12Resource*Texture){
        if(Texture==null){
            throw new InvalidOperationException("The Lumen-like lighting has not run yet.");
        }
        var (Data,RowPitch,Width,Height)=GpuTextureReadback.Read(this.Device,Texture,ShaderResourceState);
        var Result=new Vector4[Width*Height];
        fixed(byte*Bytes=Data){
            for(var Y=0;Y<Height;Y++){
                var Row=(Half*)(Bytes+Y*RowPitch);
                for(var X=0;X<Width;X++){
                    Result[Y*Width+X]=new Vector4((float)Row[X*4],(float)Row[X*4+1],(float)Row[X*4+2],(float)Row[X*4+3]);
                }
            }
        }
        return (Result,Width,Height);
    }
    public void Dispose(){
        if(this.Disposed){
            return;
        }
        this.Disposed=true;
        this.ReleaseScreen();
        this.ReleaseTierResources();
        this.ObjectRing.Release();
        this.CardRing.Release();
        this.CellRing.Release();
        this.CellObjectRing.Release();
        this.WorkRing.Release();
        this.ValidRing.Release();
        if(this.ConstantsBuffer!=null){
            this.ConstantsBuffer->Unmap(0,null);
            ReleaseResource(ref this.ConstantsBuffer);
        }
        if(this.CaptureConstants!=null){
            this.CaptureConstants->Unmap(0,null);
            ReleaseResource(ref this.CaptureConstants);
        }
        ReleaseResource(ref this.DummyBuffer);
        ReleaseResource(ref this.HistoryExposure);
        foreach(var Pipeline in this.Pipelines){
            if(Pipeline!=null){_=Pipeline->Release();}
        }
        if(this.RootSignature!=null){_=this.RootSignature->Release();}
        if(this.DescriptorHeap!=null){_=this.DescriptorHeap->Release();}
        if(this.RtvHeap!=null){_=this.RtvHeap->Release();}
        if(this.DsvHeap!=null){_=this.DsvHeap->Release();}
    }
    internal readonly record struct Capture(int ObjectIndex,int Face,Matrix4x4 Projection,int X,int Y,int Width,int Height);
    private struct CardAllocation{
        public bool Allocated;
        public int X;
        public int Y;
        public int Width;
        public int Height;
    }
    private struct ObjectState{
        public bool Tracked;
        public int Mesh;
        public int Material;
        public int MaterialVersion;
        public int MeshRecord;
        public int RecordIndex;
        public CardAllocation[]Faces;
        public byte Captured;
        /// <summary>場所を取ってから、照り返しを集めたことがある面の印。</summary>
        public byte Gathered;
        /// <summary>このフレームの照明対象に入れた面の印。</summary>
        public byte LitThisFrame;
        public float EmissiveScale;
        public Vector3 BoxMinimum;
        /// <summary>目から物の表面までの、おおよその距離（m）。</summary>
        public float Distance;
        /// <summary>スケールを掛けた、箱の各ローカル軸の長さ（m）。</summary>
        public Vector3 Size;
        public Vector3 BoxMaximum;
    }
    private readonly record struct TierKey(int AtlasTexels,int CacheLevels,int CacheResolution);
    private readonly record struct FramePlan(LumenTier Tier,LumenFrameInput Input,int CardTiles,int CacheProbes,Vector2 GridOrigin,Matrix4x4 PreviousViewProjection,
        Vector3 PreviousCamera,bool HistoryValid,bool SceneColorValid,Vector4[]CacheOrigins,uint[]CacheSlots,Vector4[]CacheScales,int CacheLevels);
    /// <summary>処理中のフレームごとに領域を持つマップ済みアップロードバッファ。フレームで容量が足りなくなれば、GPUアイドル後に拡張する。</summary>
    private struct UploadRing{
        private ID3D12Resource*Buffer;
        private byte*Mapped;
        private int BytesPerFrame;
        internal void Ensure(StageLumen Owner,int Bytes,Action WaitForGpuIdle){
            if(this.Buffer!=null&&Bytes<=this.BytesPerFrame){
                return;
            }
            if(this.Buffer!=null){
                WaitForGpuIdle();
                this.Release();
            }
            this.BytesPerFrame=Math.Max(4096,(int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(Bytes,1)));
            this.Buffer=Owner.CreateUploadBuffer((ulong)this.BytesPerFrame*Owner.FrameCount,out this.Mapped);
        }
        internal readonly byte*Slot(uint FrameIndex)=>this.Mapped+FrameIndex*(uint)this.BytesPerFrame;
        internal readonly ulong Address(uint FrameIndex,ID3D12Resource*Fallback)=>this.Buffer!=null?this.Buffer->GetGPUVirtualAddress()+FrameIndex*(ulong)this.BytesPerFrame:Fallback->GetGPUVirtualAddress();
        internal void Release(){
            if(this.Buffer!=null){
                this.Buffer->Unmap(0,null);
                _=this.Buffer->Release();
                this.Buffer=null;
                this.Mapped=null;
            }
        }
    }
}
