using TerraFX.Interop.Windows;

namespace AIGameEngine.Graphics.D3D12;

/// <summary>既に取得した COM 参照を 1 つ引き取り、所有者を共有しても一度だけ解放する。</summary>
internal sealed unsafe class ComPtr<T>(T*Pointer):IDisposable where T:unmanaged {
    private nint Address=(nint)Pointer;
    internal T*Get()=>(T*)this.Address;
    public void Dispose(){
        var Previous=Interlocked.Exchange(ref this.Address,0);
        if(Previous!=0){ _=((IUnknown*)Previous)->Release(); }
    }
}
