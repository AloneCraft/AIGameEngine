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
internal static unsafe class D3D12BufferHelper {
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

    public static void CreateMappedUploadBuffer(
        ID3D12Device*Device,
        ulong ByteSize,
        out ID3D12Resource*Buffer,
        out byte*Mapped,
        string Context){
        var Resource=CreateBuffer(Device,D3D12_HEAP_TYPE_UPLOAD,ByteSize,D3D12_RESOURCE_FLAG_NONE,D3D12_RESOURCE_STATE_GENERIC_READ,Context);
        D3D12_RANGE NoRead=new();
        byte*Pointer;
        try {
            D3D12Diagnostics.EnsureSuccess(Resource->Map(0,&NoRead,(void**)&Pointer),"ID3D12Resource::Map",Context);
        } catch {
            _=Resource->Release();
            throw;
        }
        Buffer=Resource;
        Mapped=Pointer;
    }

    public static void Release(ref ID3D12Resource*Resource){
        if(Resource!=null){
            _=Resource->Release();
            Resource=null;
        }
    }

    public static void UnmapAndRelease(ref ID3D12Resource*Resource,ref byte*Mapped){
        if(Resource!=null){
            if(Mapped!=null){
                Resource->Unmap(0,null);
                Mapped=null;
            }
            _=Resource->Release();
            Resource=null;
        } else {
            Mapped=null;
        }
    }
}
