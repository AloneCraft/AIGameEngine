using CSharpGameEngine.Graphics.D3D12;

namespace CSharpGameEngine.EditorPreview.Host;

/// <summary>
/// D3D12 の装置を 1 つつかんだままにする。装置はプロセスで共有されるので、ゲームを替えるたびに作り直す時間がなくなる。
/// </summary>
internal static class GraphicsKeeper {
    private static readonly Lock Gate=new();
    private static GraphicsDevice?Kept;
    private static bool KeptWarp;
    /// <summary>ゲームの描画を始める前に呼ぶ。ドライバーの更新などで失われた装置は、つかみ直す。</summary>
    internal static void Keep(bool UseWarp){
        lock(Gate){
            if(Kept is not null&&KeptWarp==UseWarp&&!Kept.IsRemoved){ return; }
            Kept?.Dispose();
            Kept=null;
            Kept=GraphicsDevice.Create(new GraphicsDeviceOptions { UseWarp=UseWarp });
            KeptWarp=UseWarp;
        }
    }
}
