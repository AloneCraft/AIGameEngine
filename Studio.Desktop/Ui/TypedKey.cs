using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace AIGameEngine.Studio;

internal static class TypedKey{
    /// <summary>押されたキー。日本語入力がオンでも、F や WASD の操作が効くようにする。</summary>
    internal static VirtualKey Typed(this KeyRoutedEventArgs Args)=>(VirtualKey)ImeKey.Resolve((int)Args.Key,Args.KeyStatus.ScanCode);
}
