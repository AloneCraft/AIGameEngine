using TerraFX.Interop.DirectX;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_BARRIER_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_BARRIER_TYPE;

namespace AIGameEngine.Graphics.D3D12;

/// <summary>
/// 複数の遷移バリアおよび UAV バリアをまとめて 1 回の <c>ResourceBarrier</c> 呼び出しへ統合するスタックバッチャー。
/// </summary>
internal unsafe ref struct D3D12ResourceBarrierBatcher {
    public const int Capacity=32;
    private D3D12_RESOURCE_BARRIER*Barriers;
    private int Count;

    public D3D12ResourceBarrierBatcher(D3D12_RESOURCE_BARRIER*Buffer){
        this.Barriers=Buffer;
        this.Count=0;
    }

    public void AddTransition(ID3D12GraphicsCommandList*CommandList,ID3D12Resource*Resource,D3D12_RESOURCE_STATES Before,D3D12_RESOURCE_STATES After){
        if(Resource==null||Before==After){
            return;
        }
        if(this.Count==Capacity){
            this.Flush(CommandList);
        }
        this.Barriers[this.Count++]=D3D12_RESOURCE_BARRIER.InitTransition(Resource,Before,After);
    }

    public void AddUav(ID3D12GraphicsCommandList*CommandList,ID3D12Resource*Resource){
        if(this.Count==Capacity){
            this.Flush(CommandList);
        }
        D3D12_RESOURCE_BARRIER Barrier=new(){
            Type=D3D12_RESOURCE_BARRIER_TYPE_UAV,
            Flags=D3D12_RESOURCE_BARRIER_FLAG_NONE,
        };
        Barrier.UAV=new D3D12_RESOURCE_UAV_BARRIER { pResource=Resource };
        this.Barriers[this.Count++]=Barrier;
    }

    public void Flush(ID3D12GraphicsCommandList*CommandList){
        if(this.Count==0){
            return;
        }
        CommandList->ResourceBarrier((uint)this.Count,this.Barriers);
        this.Count=0;
    }
}
