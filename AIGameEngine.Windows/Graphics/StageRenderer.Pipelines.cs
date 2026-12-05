using AIGameEngine.Engine.Rendering.Pipeline;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D12_CULL_MODE;
using static TerraFX.Interop.DirectX.D3D12_INPUT_CLASSIFICATION;
using static TerraFX.Interop.DirectX.D3D12_PRIMITIVE_TOPOLOGY_TYPE;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;
using static TerraFX.Interop.Windows.Windows;
namespace AIGameEngine.Windows.Graphics;
/// <summary>
/// Stage の描画契約をキーに、同じデバイスとルート署名で使う PSO を再利用する。
/// </summary>
public sealed unsafe partial class StageRenderer{
    /// <summary>入力要素の意味名（D3D12 に渡す NUL 終端の文字列）。固定した配列に置くので、アドレスは動かない。</summary>
    private static readonly byte[]入力の意味名=入力の意味名を固定する("POSITION\0NORMAL\0TANGENT\0TEXCOORD\0COLOR\0"u8);
    private static readonly sbyte*POSITIONの意味名=意味名の場所(0);
    private static readonly sbyte*NORMALの意味名=意味名の場所(9);
    private static readonly sbyte*TANGENTの意味名=意味名の場所(16);
    private static readonly sbyte*TEXCOORDの意味名=意味名の場所(24);
    private static readonly sbyte*COLORの意味名=意味名の場所(33);
    private static byte[]入力の意味名を固定する(ReadOnlySpan<byte>文字){
        var 配列=GC.AllocateArray<byte>(文字.Length,pinned:true);
        文字.CopyTo(配列);
        return 配列;
    }
    private static sbyte*意味名の場所(int 位置)=>(sbyte*)System.Runtime.InteropServices.Marshal.UnsafeAddrOfPinnedArrayElement(入力の意味名,位置);
    private readonly Dictionary<StagePipelineDesc,nint>PipelineStates=new();
    private static readonly StagePipelineDesc[]InitialPipelines=[StagePipelines.Lit,StagePipelines.Shadow,StagePipelines.PostProcess];
    private void WarmPipelineStates(){
        foreach(var Pair in this.BuildPipelineStates(InitialPipelines,this.LastKnownGoodShaderPackage!)){
            this.PipelineStates.Add(Pair.Key,Pair.Value);
        }
    }
    /// <summary>途中で失敗したら作ったものを解放し、使用中の PSO は保持する。</summary>
    private Dictionary<StagePipelineDesc,nint>BuildPipelineStates(IEnumerable<StagePipelineDesc>Descriptors,ShaderArtifactPackage Package){
        var Created=new Dictionary<StagePipelineDesc,nint>();
        try{
            foreach(var Desc in Descriptors){
                Created.Add(Desc,(nint)this.CreatePipelineState(Desc,Package));
            }
            return Created;
        }catch{
            ReleasePipelineStates(Created);
            throw;
        }
    }
    private void ReloadPipelineStates(ShaderArtifactPackage Package){
        var Previous=this.LastKnownGoodShaderPackage!;
        var ChangedEntries=Package.Document.Entries
            .Where(Entry=>!Entry.Dxil.AsSpan().SequenceEqual(Previous.GetBytecode(Entry.LogicalName)))
            .Select(Entry=>Entry.LogicalName)
            .ToHashSet(StringComparer.Ordinal);
        var Changed=this.PipelineStates.Keys.Where(Desc=>ChangedEntries.Contains(Desc.VertexEntry)
            ||(Desc.PixelEntry is{}Pixel&&ChangedEntries.Contains(Pixel))).ToArray();
        if(Changed.Length==0){return;}
        var Created=this.BuildPipelineStates(Changed,Package);
        try{
            this.WaitForGpuIdle();
        }catch{
            ReleasePipelineStates(Created);
            throw;
        }
        foreach(var Pair in Created){
            var Retired=(ID3D12PipelineState*)this.PipelineStates[Pair.Key];
            this.PipelineStates[Pair.Key]=Pair.Value;
            _=Retired->Release();
        }
    }
    private ID3D12PipelineState*ResolvePipelineState(in StagePipelineDesc Desc){
        if(!this.PipelineStates.TryGetValue(Desc,out var Pipeline)){
            Pipeline=(nint)this.CreatePipelineState(Desc,this.LastKnownGoodShaderPackage!);
            this.PipelineStates.Add(Desc,Pipeline);
        }
        return(ID3D12PipelineState*)Pipeline;
    }
    private static void ReleasePipelineStates(Dictionary<StagePipelineDesc,nint>Pipelines){
        foreach(var Pipeline in Pipelines.Values){
            _=((ID3D12PipelineState*)Pipeline)->Release();
        }
        Pipelines.Clear();
    }
    private ID3D12RootSignature*RootSignatureFor(StageRootSignature Signature)=>Signature switch{
        StageRootSignature.Main=>this.RootSignature,
        StageRootSignature.Shadow=>this.ShadowRootSignature,
        StageRootSignature.PostProcess=>this.PostProcessRootSignature,
        StageRootSignature.Screen=>this.ScreenRootSignature,
        _=>throw new ArgumentOutOfRangeException(nameof(Signature)),
    };
    /// <summary>1 つの PSO を作る。設定は、値の各項目を D3D12 の設定へそのまま写したもの。</summary>
    private ID3D12PipelineState*CreatePipelineState(in StagePipelineDesc Desc,ShaderArtifactPackage Package){
        var VertexShader=Package.GetBytecode(Desc.VertexEntry);
        byte[]PixelShader=[];
        if(Desc.PixelEntry is not null){
            PixelShader=Package.GetBytecode(Desc.PixelEntry);
        }
        fixed(byte*PVertexShader=VertexShader){
            fixed(byte*PPixelShader=PixelShader){
                var InputElements=stackalloc D3D12_INPUT_ELEMENT_DESC[4];
                var InputElementCount=0u;
                switch(Desc.InputLayout){
                    case StageInputLayout.Mesh:
                        InputElements[0]=new(){SemanticName=POSITIONの意味名,Format=DXGI_FORMAT_R32G32B32_FLOAT,InputSlotClass=D3D12_INPUT_CLASSIFICATION_PER_VERTEX_DATA};
                        InputElements[1]=new(){SemanticName=NORMALの意味名,Format=DXGI_FORMAT_R32G32B32_FLOAT,AlignedByteOffset=12,InputSlotClass=D3D12_INPUT_CLASSIFICATION_PER_VERTEX_DATA};
                        InputElements[2]=new(){SemanticName=TANGENTの意味名,Format=DXGI_FORMAT_R32G32B32A32_FLOAT,AlignedByteOffset=24,InputSlotClass=D3D12_INPUT_CLASSIFICATION_PER_VERTEX_DATA};
                        InputElements[3]=new(){SemanticName=TEXCOORDの意味名,Format=DXGI_FORMAT_R32G32_FLOAT,AlignedByteOffset=40,InputSlotClass=D3D12_INPUT_CLASSIFICATION_PER_VERTEX_DATA};
                        InputElementCount=4;
                        break;
                    case StageInputLayout.OverlayColor:
                        InputElements[0]=new(){SemanticName=POSITIONの意味名,Format=DXGI_FORMAT_R32G32B32_FLOAT,InputSlotClass=D3D12_INPUT_CLASSIFICATION_PER_VERTEX_DATA};
                        InputElements[1]=new(){SemanticName=COLORの意味名,Format=DXGI_FORMAT_R32G32B32A32_FLOAT,AlignedByteOffset=12,InputSlotClass=D3D12_INPUT_CLASSIFICATION_PER_VERTEX_DATA};
                        InputElementCount=2;
                        break;
                    case StageInputLayout.Screen:
                        InputElements[0]=new(){SemanticName=POSITIONの意味名,Format=DXGI_FORMAT_R32G32_FLOAT,AlignedByteOffset=0,InputSlotClass=D3D12_INPUT_CLASSIFICATION_PER_VERTEX_DATA};
                        InputElements[1]=new(){SemanticName=TEXCOORDの意味名,Format=DXGI_FORMAT_R32G32_FLOAT,AlignedByteOffset=8,InputSlotClass=D3D12_INPUT_CLASSIFICATION_PER_VERTEX_DATA};
                        InputElements[2]=new(){SemanticName=COLORの意味名,Format=DXGI_FORMAT_R32G32B32A32_FLOAT,AlignedByteOffset=16,InputSlotClass=D3D12_INPUT_CLASSIFICATION_PER_VERTEX_DATA};
                        InputElementCount=3;
                        break;
                }
                D3D12_PRIMITIVE_TOPOLOGY_TYPE 選んだ値;
                if(Desc.Topology==StagePrimitiveTopology.Line){
                    選んだ値=D3D12_PRIMITIVE_TOPOLOGY_TYPE_LINE;
                }else{
                    選んだ値=D3D12_PRIMITIVE_TOPOLOGY_TYPE_TRIANGLE;
                }
                D3D12_GRAPHICS_PIPELINE_STATE_DESC PsoDesc=new(){
                    pRootSignature=this.RootSignatureFor(Desc.RootSignature),
                    VS=new D3D12_SHADER_BYTECODE{pShaderBytecode=PVertexShader,BytecodeLength=(nuint)VertexShader.Length},
                    RasterizerState=D3D12_RASTERIZER_DESC.DEFAULT,
                    BlendState=D3D12_BLEND_DESC.DEFAULT,
                    DepthStencilState=D3D12_DEPTH_STENCIL_DESC.DEFAULT,
                    SampleMask=uint.MaxValue,
                    PrimitiveTopologyType=選んだ値,
                    SampleDesc=new DXGI_SAMPLE_DESC(1,0),
                };
                if(InputElementCount>0){
                    PsoDesc.InputLayout=new D3D12_INPUT_LAYOUT_DESC{pInputElementDescs=InputElements,NumElements=InputElementCount};
                }
                if(Desc.PixelEntry is not null){
                    PsoDesc.PS=new D3D12_SHADER_BYTECODE{pShaderBytecode=PPixelShader,BytecodeLength=(nuint)PixelShader.Length};
                }
                PsoDesc.RasterizerState.CullMode=D3D12_CULL_MODE_NONE;
                if(Desc.Fill==StageFillMode.Wireframe){
                    PsoDesc.RasterizerState.FillMode=D3D12_FILL_MODE.D3D12_FILL_MODE_WIREFRAME;
                }else{
                    PsoDesc.RasterizerState.FillMode=D3D12_FILL_MODE.D3D12_FILL_MODE_SOLID;
                }
                if(Desc.DepthClip){
                    PsoDesc.RasterizerState.DepthClipEnable=TRUE;
                }else{
                    PsoDesc.RasterizerState.DepthClipEnable=FALSE;
                }
                switch(Desc.Targets){
                    case StageRenderTargets.SceneColorAndDistance:
                        PsoDesc.NumRenderTargets=2;
                        PsoDesc.RTVFormats[0]=HdrColorFormat;
                        PsoDesc.RTVFormats[1]=DXGI_FORMAT_R32_FLOAT;
                        if(!Desc.WriteSceneDistance){
                            PsoDesc.BlendState.IndependentBlendEnable=TRUE;
                            PsoDesc.BlendState.RenderTarget[1].RenderTargetWriteMask=0;
                        }
                        break;
                    case StageRenderTargets.LumenSurface:
                        PsoDesc.NumRenderTargets=2;
                        PsoDesc.RTVFormats[0]=StageLumen.SurfaceNormalFormat;
                        PsoDesc.RTVFormats[1]=StageLumen.SurfaceDistanceFormat;
                        break;
                    case StageRenderTargets.LumenCard:
                        PsoDesc.NumRenderTargets=3;
                        PsoDesc.RTVFormats[0]=StageLumen.CardAlbedoFormat;
                        PsoDesc.RTVFormats[1]=StageLumen.CardNormalFormat;
                        PsoDesc.RTVFormats[2]=StageLumen.CardEmissiveFormat;
                        break;
                    case StageRenderTargets.BackBuffer:
                        PsoDesc.NumRenderTargets=1;
                        PsoDesc.RTVFormats[0]=BackBufferFormat;
                        break;
                    case StageRenderTargets.None:
                        PsoDesc.NumRenderTargets=0;
                        break;
                }
                PsoDesc.DSVFormat=Desc.Depth switch{
                    StageDepthTarget.Scene=>DepthBufferFormat,
                    StageDepthTarget.ShadowAtlas=>ShadowAtlasDsvFormat,
                    _=>DXGI_FORMAT_UNKNOWN,
                };
                if(!Desc.DepthTest){
                    PsoDesc.DepthStencilState.DepthEnable=FALSE;
                    PsoDesc.DepthStencilState.StencilEnable=FALSE;
                }
                if(Desc.Blend!=StageBlend.Opaque){
                    var KeepFrameAlpha=Desc.Blend==StageBlend.AlphaOverKeepingFrameAlpha;
                    D3D12_BLEND 選んだ値2;
                    if(KeepFrameAlpha){
                        選んだ値2=D3D12_BLEND.D3D12_BLEND_ZERO;
                    }else{
                        選んだ値2=D3D12_BLEND.D3D12_BLEND_ONE;
                    }
                    D3D12_BLEND 選んだ値3;
                    if(KeepFrameAlpha){
                        選んだ値3=D3D12_BLEND.D3D12_BLEND_ONE;
                    }else{
                        選んだ値3=D3D12_BLEND.D3D12_BLEND_INV_SRC_ALPHA;
                    }
                    PsoDesc.BlendState.RenderTarget[0]=new D3D12_RENDER_TARGET_BLEND_DESC{
                        BlendEnable=TRUE,
                        LogicOpEnable=FALSE,
                        SrcBlend=D3D12_BLEND.D3D12_BLEND_SRC_ALPHA,
                        DestBlend=D3D12_BLEND.D3D12_BLEND_INV_SRC_ALPHA,
                        BlendOp=D3D12_BLEND_OP.D3D12_BLEND_OP_ADD,
                        SrcBlendAlpha=選んだ値2,
                        DestBlendAlpha=選んだ値3,
                        BlendOpAlpha=D3D12_BLEND_OP.D3D12_BLEND_OP_ADD,
                        LogicOp=D3D12_LOGIC_OP.D3D12_LOGIC_OP_NOOP,
                        RenderTargetWriteMask=(byte)D3D12_COLOR_WRITE_ENABLE.D3D12_COLOR_WRITE_ENABLE_ALL,
                    };
                }
                ID3D12PipelineState*Pipeline;
                HRESULT Result=this.Device!.Device->CreateGraphicsPipelineState(&PsoDesc,__uuidof<ID3D12PipelineState>(),(void**)&Pipeline);
                if(Result.FAILED){
                    this.Device.PollDebugMessages();
                    D3D12Diagnostics.EnsureSuccess(Result,"ID3D12Device::CreateGraphicsPipelineState",
                        $"creating the Stage pipeline state {Desc.VertexEntry}/{Desc.PixelEntry??"(depth only)"}"+Environment.NewLine+string.Join(Environment.NewLine,this.Device.CollectedMessages));
                }
                return Pipeline;
            }
        }
    }
}
