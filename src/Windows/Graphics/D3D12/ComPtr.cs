using TerraFX.Interop.Windows;

namespace AIGameEngine.Graphics.D3D12;

/// <summary>
/// D3D12 / DXGI COM オブジェクト向けの軽量 RAII 所有ラッパー。
/// 破棄時に参照を安全に解放し、ヌルへ戻す。
/// </summary>
internal unsafe struct ComPtr<T>:IDisposable where T:unmanaged {
    private T*Pointer;

    public ComPtr(T*Pointer){
        this.Pointer=Pointer;
    }

    public readonly T*Get()=>this.Pointer;
    public readonly bool IsNull=>this.Pointer==null;

    public T**GetAddressOf(){
        this.Reset();
        fixed(T**Address=&this.Pointer){
            return Address;
        }
    }

    public T*Detach(){
        var Detached=this.Pointer;
        this.Pointer=null;
        return Detached;
    }

    public void Reset(T*Next=null){
        var Current=this.Pointer;
        this.Pointer=Next;
        if(Current!=null){
            _=((IUnknown*)Current)->Release();
        }
    }

    public void Dispose()=>this.Reset();

    public static implicit operator T*(ComPtr<T> Handle)=>Handle.Pointer;
}
