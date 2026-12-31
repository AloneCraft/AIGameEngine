using System.Runtime.InteropServices;

namespace AIGameEngine.Studio;

/// <summary>
/// 日本語入力がオンのとき、Windows はキーを「変換中」の番号（229）で届ける。Uno は元のキーを渡さないので、
/// キーの物理的な位置の番号から戻す。
/// </summary>
internal static partial class ImeKey{
    internal const int Processing=229;
    private const uint ScanCodeToVirtualKey=1;

    [LibraryImport("user32.dll",EntryPoint="MapVirtualKeyW")]
    private static partial uint MapVirtualKey(uint Code,uint Kind);

    internal static int Resolve(int Key,uint ScanCode){
        if(Key!=Processing||!OperatingSystem.IsWindows()){return Key;}
        var Found=(int)MapVirtualKey(ScanCode,ScanCodeToVirtualKey);
        return Found==0?Key:Found;
    }
}
