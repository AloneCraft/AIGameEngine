using TerraFX.Interop.DirectX;
using static TerraFX.Interop.DirectX.D3D12_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.Windows.Windows;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>1 フレームの間だけ使う、CPU から GPU へ渡す値。足りなくなったらページを足し、次に同じ枠が回ってきたら先頭から使い直す。</summary>
internal sealed unsafe class UploadPages(GraphicsDevice Device) {
    private const ulong PageSize=1<<18;
    private const ulong ConstantAlignment=256;
    private readonly List<(nint Resource,nint Mapped,ulong Size)>Pages=[];
    private int Page;
    private ulong Next;
    internal void Reset()=>(this.Page,this.Next)=(0,0);
    internal byte*Take(ulong Bytes,out ulong Address){
        var At=(this.Next+ConstantAlignment-1)&~(ConstantAlignment-1);
        while(this.Page<this.Pages.Count&&At+Bytes>this.Pages[this.Page].Size){
            this.Page++;
            At=0;
        }
        if(this.Page==this.Pages.Count){
            At=0;
            var Size=Math.Max(PageSize,Bytes);
            var Made=CreateBuffer(Device,D3D12_HEAP_TYPE_UPLOAD,Size,D3D12_RESOURCE_FLAG_NONE,D3D12_RESOURCE_STATE_GENERIC_READ);
            D3D12_RANGE NoRead=new();
            byte*Mapped;
            D3D12Diagnostics.EnsureSuccess(Made->Map(0,&NoRead,(void**)&Mapped),"ID3D12Resource::Map","mapping the values given to the GPU");
            this.Pages.Add(((nint)Made,(nint)Mapped,Size));
        }
        this.Next=At+Bytes;
        var Used=this.Pages[this.Page];
        Address=((ID3D12Resource*)Used.Resource)->GetGPUVirtualAddress()+At;
        return (byte*)Used.Mapped+At;
    }
    internal void Release(){
        foreach(var (Resource,_,_) in this.Pages){
            ((ID3D12Resource*)Resource)->Unmap(0,null);
            _=((ID3D12Resource*)Resource)->Release();
        }
        this.Pages.Clear();
        this.Reset();
    }
    internal static ID3D12Resource*CreateBuffer(GraphicsDevice Device,D3D12_HEAP_TYPE Type,ulong Bytes,D3D12_RESOURCE_FLAGS Flags,D3D12_RESOURCE_STATES State){
        D3D12_HEAP_PROPERTIES Heap=new(Type);
        var Desc=D3D12_RESOURCE_DESC.Buffer(Bytes,Flags);
        ID3D12Resource*Buffer;
        D3D12Diagnostics.EnsureSuccess(Device.Device->CreateCommittedResource(&Heap,D3D12_HEAP_FLAG_NONE,&Desc,State,null,__uuidof<ID3D12Resource>(),(void**)&Buffer),
            "ID3D12Device::CreateCommittedResource","creating a buffer of the GPU steps");
        return Buffer;
    }
}
