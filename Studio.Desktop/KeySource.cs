namespace AIGameEngine.Studio;

/// <summary>Shift や Ctrl を、どこから読むか。画面の部品ができる前に決められるように、StudioPage と分ける。</summary>
internal static class KeySource{
    /// <summary>画面の中だけにキーを送る検査では true。本物のキーボードの代わりに、送ったキーの状態を読む。</summary>
    internal static bool IsSent{get;set;}
}
