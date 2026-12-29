using System.IO.MemoryMappedFiles;
using AIGameEngine.Contracts;
using AIGameEngine.Platform.Windows;

namespace AIGameEngine.EditorPreview.Host;

/// <summary>
/// 画像で受け渡すランタイムビューの描画先。D3D12 のスワップチェーンに要る見えない窓と、画素を書く共有メモリを持つ。
/// 窓のメッセージは専用のスレッドで処理する。呼び出し側のスレッドが応答を待っていても、窓の作成や大きさの変更が止まらないようにするため。
/// </summary>
internal sealed unsafe class RenderPreviewImage:IDisposable {
    private readonly MemoryMappedFile Memory;
    private readonly MemoryMappedViewAccessor View;
    private readonly Thread WindowThread;
    private readonly ManualResetEventSlim Stopped=new();
    private Exception?WindowError;
    internal nint Handle{get;private set;}
    internal nint Pixels{get;}
    internal const long Capacity=RenderPreviewHostProtocol.MaximumImagePixels*4L;

    internal RenderPreviewImage(string Name,int Width,int Height){
        this.Memory=MemoryMappedFile.OpenExisting(Name,MemoryMappedFileRights.ReadWrite);
        try {
            this.View=this.Memory.CreateViewAccessor(0,Capacity);
        } catch {
            this.Memory.Dispose();
            throw;
        }
        byte*Pointer=null;
        this.View.SafeMemoryMappedViewHandle.AcquirePointer(ref Pointer);
        this.Pixels=(nint)Pointer;
        using ManualResetEventSlim Ready=new();
        this.WindowThread=new Thread(()=>this.RunWindow(Width,Height,Ready)){ IsBackground=true,Name="Preview image window" };
        this.WindowThread.Start();
        Ready.Wait();
        if(this.WindowError is { }Error){
            this.Dispose();
            throw new InvalidOperationException("The preview image window could not be created.",Error);
        }
    }

    private void RunWindow(int Width,int Height,ManualResetEventSlim Ready){
        try {
            using Win32Window Window=new(new Win32WindowOptions { Title="AIGameEngine Preview",Width=Width,Height=Height,Visible=false,IgnoreDeviceInput=true });
            this.Handle=Window.Handle;
            Ready.Set();
            while(!this.Stopped.Wait(15)){ Window.PumpEvents(); }
        } catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.WindowError=Error;
            Ready.Set();
        }
    }

    /// <summary>描画を終えてから呼ぶ。描画側は、ここまで共有メモリへ書く。</summary>
    public void Dispose(){
        this.Stopped.Set();
        this.WindowThread.Join(TimeSpan.FromSeconds(5));
        this.View.SafeMemoryMappedViewHandle.ReleasePointer();
        this.View.Dispose();
        this.Memory.Dispose();
    }
}
