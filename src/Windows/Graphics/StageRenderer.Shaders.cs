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
private void LoadShaderArtifact(string ShaderArtifactPath){
        if(!ShaderArtifactRuntime.TryLoad(ShaderArtifactPath,ShaderArtifactTargetKind.Stage,out var Package,out var Error)||Package is null){
            this.ShaderArtifactLoaded=false;
            this.ShaderArtifactDiagnostics=[Error];
            throw new InvalidOperationException($"Shader artifact load failed for '{ShaderArtifactPath}':{Environment.NewLine}{Error}");
        }
        this.ApplyShaderArtifact(Package);
        this.CommitShaderArtifact(Package);
    }
    private void ApplyShaderArtifact(ShaderArtifactPackage Package){
        this.VertexShaderBytecode=Package.GetBytecode("VSMain");
        this.PixelShaderBytecode=Package.GetBytecode("PSMain");
        this.PreviewPixelShaderBytecode=Package.GetBytecode("PreviewPSMain");
        this.PreviewCleanPixelShaderBytecode=Package.GetBytecode("PreviewCleanPSMain");
        this.OverlayVertexShaderBytecode=Package.GetBytecode("OverlayVSMain");
        this.OverlayPixelShaderBytecode=Package.GetBytecode("OverlayPSMain");
        this.FullscreenVertexShaderBytecode=Package.GetBytecode("FullscreenVS");
        this.PostProcessPixelShaderBytecode=Package.GetBytecode("PostProcessPS");
        this.ApplyScreenShaders(Package);
        this.ShadowVertexShaderBytecode=Package.GetBytecode("VSShadowMain");
        this.ShadowPixelShaderBytecode=Package.GetBytecode("ShadowPSMain");
        this.ObserverVertexShaderBytecode=Package.GetBytecode("ObserverVSMain");
        this.LumenSurfacePixelShaderBytecode=Package.GetBytecode("SurfacePrepassPSMain");
        this.LumenCardPixelShaderBytecode=Package.GetBytecode("LumenCardPSMain");
        this.VirtualGeometryVertexShaderBytecode=Package.GetBytecode(StagePipelines.VirtualGeometryVertexEntry);
        this.VirtualGeometryShadowVertexShaderBytecode=Package.GetBytecode(StagePipelines.VirtualGeometryShadowVertexEntry);
        this.SurfaceBytecodes=SurfaceEntries.ToDictionary(Entry=>Entry,Package.GetBytecode);
    }
    private void CommitShaderArtifact(ShaderArtifactPackage Package){
        this.LastKnownGoodShaderPackage=Package;
        this.ShaderArtifactLoaded=true;
        this.ShaderSemanticHash=Package.Document.SemanticHash;
        this.ShaderArtifactDiagnostics=[];
    }
    private void TryReloadShaderArtifact(){
        if(this.ShaderArtifactMonitor?.ConsumeReloadRequest()!=true){
            return;
        }
        if(!ShaderArtifactRuntime.TryLoad(this.ShaderArtifactPath,ShaderArtifactTargetKind.Stage,out var Package,out var Error)||Package is null){
            this.ShaderArtifactDiagnostics=[Error];
            return;
        }
        var OldVertexShader=this.VertexShaderBytecode;
        var OldPixelShader=this.PixelShaderBytecode;
        var OldSurfaces=this.SurfaceBytecodes;
        var OldPreviewPixelShader=this.PreviewPixelShaderBytecode;
        var OldPreviewCleanPixelShader=this.PreviewCleanPixelShaderBytecode;
        var OldOverlayVertexShader=this.OverlayVertexShaderBytecode;
        var OldOverlayPixelShader=this.OverlayPixelShaderBytecode;
        var OldFullscreenVertexShader=this.FullscreenVertexShaderBytecode;
        var OldPostProcessPixelShader=this.PostProcessPixelShaderBytecode;
        var OldShadowVertexShader=this.ShadowVertexShaderBytecode;
        var OldShadowPixelShader=this.ShadowPixelShaderBytecode;
        var OldObserverVertexShader=this.ObserverVertexShaderBytecode;
        var OldScreenVertexShader=this.ScreenVertexShaderBytecode;
        var OldScreenPixelShader=this.ScreenPixelShaderBytecode;
        var OldLumenSurfacePixelShader=this.LumenSurfacePixelShaderBytecode;
        var OldLumenCardPixelShader=this.LumenCardPixelShaderBytecode;
        var OldVirtualGeometryVertexShader=this.VirtualGeometryVertexShaderBytecode;
        var OldVirtualGeometryShadowVertexShader=this.VirtualGeometryShadowVertexShaderBytecode;
        try{
            this.ApplyShaderArtifact(Package);
            var Created=this.BuildPipelineStates();
            try{
                this.WaitForGpuIdle();
            }catch{
                ReleasePipelineStates(Created);
                throw;
            }
            ReleasePipelineStates(this.UsePipelineStates(Created));
            this.CommitShaderArtifact(Package);
        }catch(Exception Exception)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Exception)){
            this.VertexShaderBytecode=OldVertexShader;
            this.PixelShaderBytecode=OldPixelShader;
            this.SurfaceBytecodes=OldSurfaces;
            this.PreviewPixelShaderBytecode=OldPreviewPixelShader;
            this.PreviewCleanPixelShaderBytecode=OldPreviewCleanPixelShader;
            this.OverlayVertexShaderBytecode=OldOverlayVertexShader;
            this.OverlayPixelShaderBytecode=OldOverlayPixelShader;
            this.FullscreenVertexShaderBytecode=OldFullscreenVertexShader;
            this.PostProcessPixelShaderBytecode=OldPostProcessPixelShader;
            this.ShadowVertexShaderBytecode=OldShadowVertexShader;
            this.ShadowPixelShaderBytecode=OldShadowPixelShader;
            this.ObserverVertexShaderBytecode=OldObserverVertexShader;
            this.ScreenVertexShaderBytecode=OldScreenVertexShader;
            this.ScreenPixelShaderBytecode=OldScreenPixelShader;
            this.LumenSurfacePixelShaderBytecode=OldLumenSurfacePixelShader;
            this.LumenCardPixelShaderBytecode=OldLumenCardPixelShader;
            this.VirtualGeometryVertexShaderBytecode=OldVirtualGeometryVertexShader;
            this.VirtualGeometryShadowVertexShaderBytecode=OldVirtualGeometryShadowVertexShader;
            this.ShaderArtifactDiagnostics=[Exception.Message];
        }
    }
    private byte[]VertexShaderBytecode=[];
    private byte[]VirtualGeometryVertexShaderBytecode=[];
    private byte[]VirtualGeometryShadowVertexShaderBytecode=[];
    private byte[]PixelShaderBytecode=[];

    private void CreateRootSignature(){
        D3D12_ROOT_PARAMETER FrameParam=new(){
            ParameterType=D3D12_ROOT_PARAMETER_TYPE_CBV,
            ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL,
        };
        FrameParam.Descriptor=new D3D12_ROOT_DESCRIPTOR { ShaderRegister=0,RegisterSpace=0 };

        // 描画ごとの定数（b1）。描く物体の番号、表示モード、描画の印（ADR-0100 決定 2）。
        D3D12_ROOT_PARAMETER DrawParam=new(){
            ParameterType=D3D12_ROOT_PARAMETER_TYPE_32BIT_CONSTANTS,
            ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL,
        };
        DrawParam.Constants=new D3D12_ROOT_CONSTANTS { ShaderRegister=1,RegisterSpace=0,Num32BitValues=DrawConstantCount };
        // 物体の表（t20）は頂点とピクセルの両方が読む。材質の表（t21）はピクセルだけが読む。
        D3D12_ROOT_PARAMETER InstanceTableParam=new(){
            ParameterType=D3D12_ROOT_PARAMETER_TYPE_SRV,
            ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL,
        };
        InstanceTableParam.Descriptor=new D3D12_ROOT_DESCRIPTOR { ShaderRegister=20,RegisterSpace=0 };
        D3D12_ROOT_PARAMETER MaterialTableParam=new(){
            ParameterType=D3D12_ROOT_PARAMETER_TYPE_SRV,
            ShaderVisibility=D3D12_SHADER_VISIBILITY_PIXEL,
        };
        MaterialTableParam.Descriptor=new D3D12_ROOT_DESCRIPTOR { ShaderRegister=21,RegisterSpace=0 };

        // 材質のテクスチャの配列（t0 space1、上限なし）。シェーダーは材質の表に書いた番号で引く（ADR-0100 決定 2）。
        // その手前に、材質から読む距離の場（t0～t3 space2）を置く。
        D3D12_DESCRIPTOR_RANGE*MaterialRanges=stackalloc D3D12_DESCRIPTOR_RANGE[2];
        WriteMaterialRanges(MaterialRanges);

        // 画像と繰り返しの読み方は、頂点を動かす材質の計算も使う。
        D3D12_ROOT_PARAMETER TextureParam=new(){
            ParameterType=D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE,
            ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL,
        };

        // M0110：マテリアルテクスチャにはミップがある。異方性フィルタリング（Unrealの既定r.MaxAnisotropy 8）で斜めの面を鮮明に保つ。
        D3D12_STATIC_SAMPLER_DESC StaticSampler=new(){
            Filter=D3D12_FILTER_ANISOTROPIC,
            MaxAnisotropy=MaterialMaxAnisotropy,
            AddressU=D3D12_TEXTURE_ADDRESS_MODE_WRAP,
            AddressV=D3D12_TEXTURE_ADDRESS_MODE_WRAP,
            AddressW=D3D12_TEXTURE_ADDRESS_MODE_WRAP,
            ComparisonFunc=D3D12_COMPARISON_FUNC_NEVER,
            BorderColor=D3D12_STATIC_BORDER_COLOR_OPAQUE_WHITE,
            MaxLOD=float.MaxValue,
            ShaderRegister=0,
            ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL,
        };

        D3D12_STATIC_SAMPLER_DESC ShadowSampler=new(){
            Filter=D3D12_FILTER_COMPARISON_MIN_MAG_LINEAR_MIP_POINT,
            AddressU=D3D12_TEXTURE_ADDRESS_MODE_BORDER,
            AddressV=D3D12_TEXTURE_ADDRESS_MODE_BORDER,
            AddressW=D3D12_TEXTURE_ADDRESS_MODE_BORDER,
            ComparisonFunc=D3D12_COMPARISON_FUNC_LESS_EQUAL,
            BorderColor=D3D12_STATIC_BORDER_COLOR_OPAQUE_WHITE,
            MaxLOD=float.MaxValue,
            ShaderRegister=1,
            ShaderVisibility=D3D12_SHADER_VISIBILITY_PIXEL,
        };

        D3D12_ROOT_PARAMETER LocalLightsParam=new(){
            ParameterType=D3D12_ROOT_PARAMETER_TYPE_SRV,
            ShaderVisibility=D3D12_SHADER_VISIBILITY_PIXEL,
        };
        LocalLightsParam.Descriptor=new D3D12_ROOT_DESCRIPTOR { ShaderRegister=5,RegisterSpace=0 };

        D3D12_ROOT_PARAMETER ForwardPlusTileListParam=new(){
            ParameterType=D3D12_ROOT_PARAMETER_TYPE_SRV,
            ShaderVisibility=D3D12_SHADER_VISIBILITY_PIXEL,
        };
        ForwardPlusTileListParam.Descriptor=new D3D12_ROOT_DESCRIPTOR { ShaderRegister=6,RegisterSpace=0 };

        D3D12_ROOT_PARAMETER SpotShadowProjectionsParam=new(){
            ParameterType=D3D12_ROOT_PARAMETER_TYPE_SRV,
            ShaderVisibility=D3D12_SHADER_VISIBILITY_PIXEL,
        };
        SpotShadowProjectionsParam.Descriptor=new D3D12_ROOT_DESCRIPTOR { ShaderRegister=7,RegisterSpace=0 };

        D3D12_ROOT_PARAMETER PointShadowProjectionsParam=new(){
            ParameterType=D3D12_ROOT_PARAMETER_TYPE_SRV,
            ShaderVisibility=D3D12_SHADER_VISIBILITY_PIXEL,
        };
        PointShadowProjectionsParam.Descriptor=new D3D12_ROOT_DESCRIPTOR { ShaderRegister=8,RegisterSpace=0 };

        D3D12_ROOT_PARAMETER AreaShadowMetadataParam=new(){
            ParameterType=D3D12_ROOT_PARAMETER_TYPE_SRV,
            ShaderVisibility=D3D12_SHADER_VISIBILITY_PIXEL,
        };
        AreaShadowMetadataParam.Descriptor=new D3D12_ROOT_DESCRIPTOR { ShaderRegister=9,RegisterSpace=0 };

        D3D12_ROOT_PARAMETER AreaShadowProjectionsParam=new(){
            ParameterType=D3D12_ROOT_PARAMETER_TYPE_SRV,
            ShaderVisibility=D3D12_SHADER_VISIBILITY_PIXEL,
        };
        AreaShadowProjectionsParam.Descriptor=new D3D12_ROOT_DESCRIPTOR { ShaderRegister=10,RegisterSpace=0 };

        D3D12_ROOT_PARAMETER SkyIrradianceParam=new(){
            ParameterType=D3D12_ROOT_PARAMETER_TYPE_SRV,
            ShaderVisibility=D3D12_SHADER_VISIBILITY_PIXEL,
        };
        SkyIrradianceParam.Descriptor=new D3D12_ROOT_DESCRIPTOR { ShaderRegister=11,RegisterSpace=0 };

        // 環境の表: t12〜t19 と、その後ろに影の画像（t4）。
        D3D12_DESCRIPTOR_RANGE*GlobalIlluminationRanges=stackalloc D3D12_DESCRIPTOR_RANGE[2];
        GlobalIlluminationRanges[0]=new(){
            RangeType=D3D12_DESCRIPTOR_RANGE_TYPE_SRV,
            NumDescriptors=EnvironmentDescriptorCount,
            BaseShaderRegister=12,
            OffsetInDescriptorsFromTableStart=0,
        };
        GlobalIlluminationRanges[1]=new(){
            RangeType=D3D12_DESCRIPTOR_RANGE_TYPE_SRV,
            NumDescriptors=1,
            BaseShaderRegister=4,
            OffsetInDescriptorsFromTableStart=ShadowAtlasEnvironmentSlot,
        };

        D3D12_ROOT_PARAMETER GlobalIlluminationParam=new(){
            ParameterType=D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE,
            ShaderVisibility=D3D12_SHADER_VISIBILITY_PIXEL,
        };
        GlobalIlluminationParam.DescriptorTable=new D3D12_ROOT_DESCRIPTOR_TABLE { NumDescriptorRanges=2,pDescriptorRanges=GlobalIlluminationRanges };

        D3D12_ROOT_PARAMETER*RootParams=stackalloc D3D12_ROOT_PARAMETER[(int)MainRootParameterCount];
        RootParams[0]=FrameParam;
        RootParams[DrawConstantsRootParameter]=DrawParam;
        RootParams[2]=TextureParam;
        RootParams[2].DescriptorTable=new D3D12_ROOT_DESCRIPTOR_TABLE { NumDescriptorRanges=2,pDescriptorRanges=MaterialRanges };
        RootParams[3]=LocalLightsParam;
        RootParams[4]=ForwardPlusTileListParam;
        RootParams[5]=SpotShadowProjectionsParam;
        RootParams[6]=PointShadowProjectionsParam;
        RootParams[7]=AreaShadowMetadataParam;
        RootParams[8]=AreaShadowProjectionsParam;
        RootParams[9]=SkyIrradianceParam;
        RootParams[10]=GlobalIlluminationParam;
        RootParams[InstanceTableRootParameter]=InstanceTableParam;
        RootParams[MaterialTableRootParameter]=MaterialTableParam;
        // 仮想ジオメトリの頂点・索引・塊・描く塊の番号（t22〜t25、頂点シェーダーだけが読む。ADR-0100 決定 3）。
        for(var Index=0u;Index<VirtualGeometryRootParameterCount;Index++){
            RootParams[VirtualGeometryVerticesRootParameter+Index]=new D3D12_ROOT_PARAMETER{ ParameterType=D3D12_ROOT_PARAMETER_TYPE_SRV,ShaderVisibility=D3D12_SHADER_VISIBILITY_VERTEX };
            RootParams[VirtualGeometryVerticesRootParameter+Index].Descriptor=new D3D12_ROOT_DESCRIPTOR { ShaderRegister=22+Index,RegisterSpace=0 };
        }
        // 特別な表面の表（t26）と、混ぜる描画が読む距離・色の写し（t27・t28）と書く色（u0）。
        RootParams[SurfaceTableRootParameter]=ProgramTable(26);
        // 材質の計算の値（t30）と、頂点の追加の値（t31）。
        RootParams[ProgramRowsRootParameter]=ProgramTable(30);
        RootParams[VertexExtrasRootParameter]=ProgramTable(31);
        RootParams[MotionTableRootParameter]=PixelTable(29);
        // 粒子と煙は、頂点シェーダーからも読む。
        RootParams[MotionTableRootParameter].ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL;
        var BlendRanges=stackalloc D3D12_DESCRIPTOR_RANGE[2];
        BlendRanges[0]=new(){ RangeType=D3D12_DESCRIPTOR_RANGE_TYPE_SRV,NumDescriptors=2,BaseShaderRegister=27 };
        BlendRanges[1]=new(){ RangeType=D3D12_DESCRIPTOR_RANGE_TYPE.D3D12_DESCRIPTOR_RANGE_TYPE_UAV,NumDescriptors=1,OffsetInDescriptorsFromTableStart=2 };
        RootParams[BlendTableRootParameter]=new(){ ParameterType=D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE,ShaderVisibility=D3D12_SHADER_VISIBILITY_PIXEL };
        RootParams[BlendTableRootParameter].DescriptorTable=new D3D12_ROOT_DESCRIPTOR_TABLE { NumDescriptorRanges=2,pDescriptorRanges=BlendRanges };
        D3D12_STATIC_SAMPLER_DESC*StaticSamplers=stackalloc D3D12_STATIC_SAMPLER_DESC[2];
        StaticSamplers[0]=StaticSampler;
        StaticSamplers[1]=ShadowSampler;

        D3D12_ROOT_SIGNATURE_DESC RootSignatureDesc=new(){
            NumParameters=MainRootParameterCount,
            pParameters=RootParams,
            NumStaticSamplers=2,
            pStaticSamplers=StaticSamplers,
            Flags=D3D12_ROOT_SIGNATURE_FLAG_ALLOW_INPUT_ASSEMBLER_INPUT_LAYOUT,
        };

        this.RootSignature=D3D12RootSignatureHelper.Create(this.Device!.Device,RootSignatureDesc,"stage root signature");
    }

    /// <summary>材質の束の並び。距離の場（t0～t3 space2）の後ろに、材質のテクスチャ（t0～ space1、上限なし）。</summary>
    private static void WriteMaterialRanges(D3D12_DESCRIPTOR_RANGE*Ranges){
        Ranges[0]=new(){ RangeType=D3D12_DESCRIPTOR_RANGE_TYPE_SRV,NumDescriptors=MaterialProgramDocument.DistanceLevels,RegisterSpace=2 };
        Ranges[1]=new(){ RangeType=D3D12_DESCRIPTOR_RANGE_TYPE_SRV,NumDescriptors=uint.MaxValue,RegisterSpace=1,OffsetInDescriptorsFromTableStart=MaterialProgramDocument.DistanceLevels };
    }
    private void CreateShadowRootSignature(){
        // 体積の影は、画素の計算でも光の行列と物の番号を読む。
        D3D12_ROOT_PARAMETER FrameParam=new(){ ParameterType=D3D12_ROOT_PARAMETER_TYPE_CBV,ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL };
        FrameParam.Descriptor=new D3D12_ROOT_DESCRIPTOR { ShaderRegister=0,RegisterSpace=0 };
        D3D12_ROOT_PARAMETER DrawParam=new(){ ParameterType=D3D12_ROOT_PARAMETER_TYPE_32BIT_CONSTANTS,ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL };
        DrawParam.Constants=new D3D12_ROOT_CONSTANTS { ShaderRegister=1,RegisterSpace=0,Num32BitValues=DrawConstantCount };
        D3D12_ROOT_PARAMETER InstanceTableParam=new(){ ParameterType=D3D12_ROOT_PARAMETER_TYPE_SRV,ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL };
        InstanceTableParam.Descriptor=new D3D12_ROOT_DESCRIPTOR { ShaderRegister=20,RegisterSpace=0 };
        D3D12_ROOT_PARAMETER*RootParams=stackalloc D3D12_ROOT_PARAMETER[(int)ShadowRootParameterCount];
        RootParams[0]=FrameParam;
        RootParams[DrawConstantsRootParameter]=DrawParam;
        RootParams[ShadowInstanceTableRootParameter]=InstanceTableParam;
        // 仮想ジオメトリの頂点・索引・塊・描く塊の番号(t22〜t25、主パスと同じレジスター。M0130 単位 5)。
        for(var Index=0u;Index<VirtualGeometryRootParameterCount;Index++){
            RootParams[ShadowVirtualGeometryVerticesRootParameter+Index]=new D3D12_ROOT_PARAMETER{ ParameterType=D3D12_ROOT_PARAMETER_TYPE_SRV,ShaderVisibility=D3D12_SHADER_VISIBILITY_VERTEX };
            RootParams[ShadowVirtualGeometryVerticesRootParameter+Index].Descriptor=new D3D12_ROOT_DESCRIPTOR { ShaderRegister=22+Index,RegisterSpace=0 };
        }
        // 抜いた表面の影が読む、材質の表・特別な表面の表・材質の画像。
        RootParams[ShadowMaterialTableRootParameter]=PixelTable(21);
        RootParams[ShadowSurfaceTableRootParameter]=ProgramTable(26);
        RootParams[ShadowProgramRowsRootParameter]=ProgramTable(30);
        RootParams[ShadowVertexExtrasRootParameter]=ProgramTable(31);
        D3D12_DESCRIPTOR_RANGE*MaterialRanges=stackalloc D3D12_DESCRIPTOR_RANGE[2];
        WriteMaterialRanges(MaterialRanges);
        RootParams[ShadowTextureTableRootParameter]=new(){ ParameterType=D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE,ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL };
        RootParams[ShadowTextureTableRootParameter].DescriptorTable=new D3D12_ROOT_DESCRIPTOR_TABLE { NumDescriptorRanges=2,pDescriptorRanges=MaterialRanges };
        D3D12_STATIC_SAMPLER_DESC MaskSampler=new(){
            Filter=D3D12_FILTER.D3D12_FILTER_MIN_MAG_MIP_LINEAR,AddressU=D3D12_TEXTURE_ADDRESS_MODE_WRAP,AddressV=D3D12_TEXTURE_ADDRESS_MODE_WRAP,AddressW=D3D12_TEXTURE_ADDRESS_MODE_WRAP,
            MaxLOD=float.MaxValue,ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL,
        };
        D3D12_ROOT_SIGNATURE_DESC RootSignatureDesc=new(){ NumParameters=ShadowRootParameterCount,pParameters=RootParams,NumStaticSamplers=1,pStaticSamplers=&MaskSampler,Flags=D3D12_ROOT_SIGNATURE_FLAG_ALLOW_INPUT_ASSEMBLER_INPUT_LAYOUT };
        this.ShadowRootSignature=D3D12RootSignatureHelper.Create(this.Device!.Device,RootSignatureDesc,"shadow root signature");
    }

    private void CreatePostProcessRootSignature(){
        this.PostProcessRootSignature=this.CreateSrvAndConstantsRootSignature(D3D12_ROOT_SIGNATURE_FLAG_NONE,"post process root signature");
    }

    /// <summary>
    /// テクスチャ1つと定数4つを読むパスのルートシグネチャ。0 = ピクセルSRVテーブルt0、1 = 32ビット定数4つのb0、
    /// 線形クランプサンプラーs0。ポストプロセスパスではそのまま使い、スクリーンレイヤーでは入力アセンブラーのフラグを追加する。
    /// </summary>
    private ID3D12RootSignature*CreateSrvAndConstantsRootSignature(D3D12_ROOT_SIGNATURE_FLAGS Flags,string Context){
        D3D12_DESCRIPTOR_RANGE SceneRange=new(){
            RangeType=D3D12_DESCRIPTOR_RANGE_TYPE_SRV,
            NumDescriptors=1,
            BaseShaderRegister=0,
        };
        D3D12_ROOT_PARAMETER SceneParam=new(){
            ParameterType=D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE,
            ShaderVisibility=D3D12_SHADER_VISIBILITY_PIXEL,
        };
        SceneParam.DescriptorTable=new D3D12_ROOT_DESCRIPTOR_TABLE { NumDescriptorRanges=1,pDescriptorRanges=&SceneRange };

        D3D12_STATIC_SAMPLER_DESC Sampler=new(){
            Filter=D3D12_FILTER_MIN_MAG_MIP_LINEAR,
            AddressU=D3D12_TEXTURE_ADDRESS_MODE_CLAMP,
            AddressV=D3D12_TEXTURE_ADDRESS_MODE_CLAMP,
            AddressW=D3D12_TEXTURE_ADDRESS_MODE_CLAMP,
            ComparisonFunc=D3D12_COMPARISON_FUNC_NEVER,
            BorderColor=D3D12_STATIC_BORDER_COLOR_OPAQUE_WHITE,
            MaxLOD=float.MaxValue,
            ShaderRegister=0,
            ShaderVisibility=D3D12_SHADER_VISIBILITY_PIXEL,
        };

        D3D12_ROOT_PARAMETER PostProcessParams=new(){
            ParameterType=D3D12_ROOT_PARAMETER_TYPE_32BIT_CONSTANTS,
            ShaderVisibility=D3D12_SHADER_VISIBILITY_PIXEL,
        };
        PostProcessParams.Constants=new D3D12_ROOT_CONSTANTS { ShaderRegister=0,RegisterSpace=0,Num32BitValues=4 };

        D3D12_ROOT_PARAMETER*RootParams=stackalloc D3D12_ROOT_PARAMETER[2];
        RootParams[0]=SceneParam;
        RootParams[1]=PostProcessParams;
        D3D12_ROOT_SIGNATURE_DESC RootSignatureDesc=new(){
            NumParameters=2,
            pParameters=RootParams,
            NumStaticSamplers=1,
            pStaticSamplers=&Sampler,
            Flags=Flags,
        };
        return D3D12RootSignatureHelper.Create(this.Device!.Device,RootSignatureDesc,Context);
    }

}
