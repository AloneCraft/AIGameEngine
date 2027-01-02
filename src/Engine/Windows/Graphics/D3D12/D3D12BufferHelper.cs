using TerraFX.Interop.DirectX;
using static TerraFX.Interop.DirectX.D3D12_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.Windows.Windows;

namespace AIGameEngine.Graphics.D3D12;

/// <summary>
/// D3D12 バッファ生成・マップ・安全な解放を集約する共通ヘルパー。
/// </summary>
internal static unsafe class D3D12BufferHelper{
    public static ID3D12Resource*CreateBuffer(
        ID3D12Device*Device,
        D3D12_HEAP_TYPE HeapType,
        ulong ByteSize,
        D3D12_RESOURCE_FLAGS Flags,
        D3D12_RESOURCE_STATES InitialState,
        string Context){
        D3D12_HEAP_PROPERTIES Heap=new(HeapType);
        var Desc=D3D12_RESOURCE_DESC.Buffer(ByteSize,Flags);
        ID3D12Resource*Resource;
        D3D12Diagnostics.EnsureSuccess(
            Device->CreateCommittedResource(&Heap,D3D12_HEAP_FLAG_NONE,&Desc,InitialState,null,__uuidof<ID3D12Resource>(),(void**)&Resource),
            "ID3D12Device::CreateCommittedResource",
            Context);
        return Resource;
    }

    public static void Release(ref ID3D12Resource*Resource){
        if(Resource!=null){
            _=Resource->Release();
            Resource=null;
        }
    }
}
