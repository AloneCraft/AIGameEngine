using AIGameEngine.ShaderArtifacts;
using TerraFX.Interop.DirectX;
using static TerraFX.Interop.Windows.Windows;

namespace AIGameEngine.Graphics.D3D12;

/// <summary>
/// Compute PSO 生成とシェーダーアーティファクトからのエントリ読み込みを一本化する共通ヘルパー。
/// </summary>
internal static unsafe class D3D12ComputePipelineHelper {
    public static ID3D12PipelineState*Create(
        ID3D12Device*Device,
        ID3D12RootSignature*RootSignature,
        ReadOnlySpan<byte>Dxil,
        string Context){
        fixed(byte*Code=Dxil){
            D3D12_COMPUTE_PIPELINE_STATE_DESC Desc=new(){
                pRootSignature=RootSignature,
                CS=new D3D12_SHADER_BYTECODE { pShaderBytecode=Code,BytecodeLength=(nuint)Dxil.Length },
            };
            ID3D12PipelineState*Pipeline;
            D3D12Diagnostics.EnsureSuccess(
                Device->CreateComputePipelineState(&Desc,__uuidof<ID3D12PipelineState>(),(void**)&Pipeline),
                "ID3D12Device::CreateComputePipelineState",
                $"creating the {Context}");
            return Pipeline;
        }
    }

    public static ID3D12PipelineState*LoadAndCreate(
        ID3D12Device*Device,
        ID3D12RootSignature*RootSignature,
        string ArtifactPath,
        string EntryName,
        string Context){
        if(!ShaderArtifactRuntime.TryLoad(ArtifactPath,ShaderArtifactTargetKind.Compute,out var Package,out var Error)||Package is null){
            throw new InvalidOperationException($"Failed to load compute shader artifact '{ArtifactPath}': {Error}");
        }
        return Create(Device,RootSignature,Package.GetBytecode(EntryName),Context);
    }
}
