namespace AIGameEngine.Authoring;

/// <summary>
/// ゲームワークスペースのビルドおよびドキュメント編集に対するプロセス間ファイルロック管理。
/// </summary>
internal static class WorkspaceLock {
    internal static FileStream? TryAcquireBuildLock(string CacheDirectory){
        try{return AcquireBuildLock(Path.Combine(CacheDirectory,"build.lock"));}
        catch(IOException){return null;}
    }
    internal static FileStream AcquireBuildLock(string LockPath){
        try{return new FileStream(LockPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
        catch(IOException Error)when((Error.HResult&0xffff) is 32 or 33){throw new IOException("このゲームは別のクライアントがビルド中です。",Error);}
    }
    internal static FileStream AcquireEditLock(string GameDirectory){
        return new FileStream(Path.Combine(GameDirectory,".authoring.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    }
}
