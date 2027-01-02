using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring;

/// <summary>
/// ゲームワークスペースのビルドおよびドキュメント編集に対するプロセス間ファイルロック管理。
/// </summary>
internal static class WorkspaceLock{
    private static FileStream Open(string Path)=>new(Path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    internal static FileStream? TryAcquireBuildLock(string CacheDirectory){
        try{return Open(Path.Combine(CacheDirectory,"build.lock"));}
        catch(IOException Error)when((Error.HResult&0xffff) is 32 or 33 or 11){return null;}
    }
    internal static FileStream AcquireBuildLock(string LockPath){
        try{return Open(LockPath);}
        catch(IOException Error)when((Error.HResult&0xffff) is 32 or 33){throw new IOException(T("このゲームは別のクライアントがビルド中です。","Another client is building this game.","Otro cliente está compilando este juego.","此游戏正在由另一个客户端构建。","이 게임은 다른 클라이언트가 빌드 중입니다."),Error);}
    }
    internal static FileStream AcquireEditLock(string GameDirectory){
        return Open(Path.Combine(GameDirectory,".authoring.lock"));
    }
}
