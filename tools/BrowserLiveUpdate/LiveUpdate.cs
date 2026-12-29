using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

[assembly:SupportedOSPlatform("browser")]

namespace AIGameEngine.LiveUpdate;

/// <summary>
/// 束の中のゲームの dll に、違いを当てる。ゲームの dll の中に置くと、呼ぶだけでゲームの最初の処理が動いてしまうので、別の dll にする。
/// </summary>
public static partial class GamePatch {
    /// <summary>ゲームのコードを 1 つも動かさないうちに呼ぶ。</summary>
    [JSExport]
    public static void Apply(string Name,byte[] Metadata,byte[] Code,byte[] Symbols){
        // MetadataUpdater.IsSupported は見ない。ブラウザーの .NET は、最初に聞いた 1 回しか正しく答えず、起動の途中で先に聞かれている。
        // 当てられないときは、ApplyUpdate が例外で知らせる。
        MetadataUpdater.ApplyUpdate(Assembly.Load(new AssemblyName(Name)),Metadata,Code,Symbols);
    }
}
