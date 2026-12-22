using TerraFX.Interop.DirectX;
using static TerraFX.Interop.DirectX.D3D12_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.Windows.Windows;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>
/// 作った後に書き換えない置き場（頂点、索引、骨の重み）を、GPU のメモリに作る。
/// CPU 側のメモリに置いたままだと、GPU は使うたびに遅い経路で読む。中身は一時の置き場に書き、次に記録する命令の最初で GPU のメモリへ写す。GPU は待たない。
/// </summary>
/// <param name="Device">置き場を作るデバイス。</param>
/// <param name="Retire">記録中のフレームが済んだら放す資源を渡す。</param>
internal sealed unsafe class StageStaticBuffers(GraphicsDevice Device,Action<nint>Retire){
    private readonly List<(nint Buffer,nint Staging,ulong Size)>Pending=[];
    /// <summary>中身を持つ置き場を作る。読めるのは <see cref="Record"/> の後の命令から。</summary>
    internal ID3D12Resource*Create<T>(ReadOnlySpan<T>Data,string Context) where T:unmanaged {
        var Bytes=System.Runtime.InteropServices.MemoryMarshal.AsBytes(Data);
        var Desc=D3D12_RESOURCE_DESC.Buffer((ulong)Math.Max(Bytes.Length,16));
        D3D12_HEAP_PROPERTIES Upload=new(D3D12_HEAP_TYPE_UPLOAD);
        ID3D12Resource*Staging;
        D3D12Diagnostics.EnsureSuccess(Device.Device->CreateCommittedResource(&Upload,D3D12_HEAP_FLAG_NONE,&Desc,D3D12_RESOURCE_STATE_GENERIC_READ,null,__uuidof<ID3D12Resource>(),(void**)&Staging),
            "ID3D12Device::CreateCommittedResource",Context);
        ID3D12Resource*Buffer=null;
        try {
            D3D12_RANGE NoRead=new();
            byte*Mapped;
            D3D12Diagnostics.EnsureSuccess(Staging->Map(0,&NoRead,(void**)&Mapped),"ID3D12Resource::Map",Context);
            Bytes.CopyTo(new Span<byte>(Mapped,Bytes.Length));
            Staging->Unmap(0,null);
            D3D12_HEAP_PROPERTIES Local=new(D3D12_HEAP_TYPE_DEFAULT);
            D3D12Diagnostics.EnsureSuccess(Device.Device->CreateCommittedResource(&Local,D3D12_HEAP_FLAG_NONE,&Desc,D3D12_RESOURCE_STATE_COMMON,null,__uuidof<ID3D12Resource>(),(void**)&Buffer),
                "ID3D12Device::CreateCommittedResource",Context);
        } catch {
            _=Staging->Release();
            throw;
        }
        // 写す前に持ち主が放しても、写し終わるまで残す。
        _=Buffer->AddRef();
        this.Pending.Add(((nint)Buffer,(nint)Staging,Desc.Width));
        return Buffer;
    }
    /// <summary>まだ写していない中身を GPU のメモリへ写す。置き場を読む命令より前に呼ぶ。</summary>
    internal void Record(ID3D12GraphicsCommandList*CommandList){
        if(this.Pending.Count==0){ return; }
        var Barriers=new D3D12_RESOURCE_BARRIER[this.Pending.Count];
        for(var Index=0;Index<this.Pending.Count;Index++){
            var (Buffer,Staging,Size)=this.Pending[Index];
            // COMMON の置き場は、写し先として使うと自動で状態が変わる。
            CommandList->CopyBufferRegion((ID3D12Resource*)Buffer,0,(ID3D12Resource*)Staging,0,Size);
            Barriers[Index]=D3D12_RESOURCE_BARRIER.InitTransition((ID3D12Resource*)Buffer,D3D12_RESOURCE_STATE_COPY_DEST,D3D12_RESOURCE_STATE_GENERIC_READ);
            Retire(Staging);
            Retire(Buffer);
        }
        fixed(D3D12_RESOURCE_BARRIER*First=Barriers){ CommandList->ResourceBarrier((uint)Barriers.Length,First); }
        this.Pending.Clear();
    }
    /// <summary>写さなかった分を放す。GPU の完了を待った後に呼ぶ。</summary>
    internal void Release(){
        foreach(var (Buffer,Staging,_) in this.Pending){
            _=((ID3D12Resource*)Staging)->Release();
            _=((ID3D12Resource*)Buffer)->Release();
        }
        this.Pending.Clear();
    }
}
