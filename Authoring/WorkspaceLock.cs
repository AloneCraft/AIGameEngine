namespace AIGameEngine.Authoring;

/// <summary>
/// ゲームワークスペースのビルドおよびドキュメント編集に対するプロセス間ファイルロック管理。
/// </summary>
internal static class WorkspaceLock {
    private static FileStream Open(string Path)=>new(Path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    internal static FileStream? TryAcquireBuildLock(string CacheDirectory){
        try{return Open(Path.Combine(CacheDirectory,"build.lock"));}
        catch(IOException Error)when((Error.HResult&0xffff) is 32 or 33 or 11){return null;}
    }
    internal static FileStream AcquireBuildLock(string LockPath){
        try{return Open(LockPath);}
        catch(IOException Error)when((Error.HResult&0xffff) is 32 or 33){throw new IOException("このゲームは別のクライアントがビルド中です。",Error);}
    }
    internal static FileStream AcquireEditLock(string GameDirectory){
        return Open(Path.Combine(GameDirectory,".authoring.lock"));
    }
}
