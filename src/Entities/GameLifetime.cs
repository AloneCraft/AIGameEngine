using System.Runtime.Loader;
namespace CSharpGameEngine.Entities;
/// <summary>
/// このゲームのアセンブリが使われている間。Studio は、コードが変わるたびに新しいアセンブリへ替えて、古い方を解放する。
/// 裏で待ち続ける処理は <see cref="Ending"/> で終わらせる。終わらせないと、古いアセンブリが残り、古いデータも答え続ける。
/// ゲームを直接起動したときは、プロセスの終わりまで続く。
/// </summary>
internal static class GameLifetime {
    internal static CancellationToken Ending{get;}=Watch();
    private static CancellationToken Watch(){
        if(AssemblyLoadContext.GetLoadContext(typeof(GameLifetime).Assembly) is not { IsCollectible:true }Context){ return CancellationToken.None; }
        var Source=new CancellationTokenSource();
        Context.Unloading+=_=>Source.Cancel();
        return Source.Token;
    }
}
