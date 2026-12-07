namespace Dev.Tool;
/// <summary>開発用の道具の入口。<c>style</c> は書式、<c>env</c> は開発環境の構成を扱う。</summary>
public static class Program{
    public static int Main(string[]args){
        if(args.Length>0&&args[0]=="style"){
            return CodeStyle.書式コマンド.実行(args[1..]);
        }
        if(args.Length>0&&args[0]=="env"){
            return DevEnv.構成コマンド.実行(args[1..]);
        }
        Console.Error.WriteLine("使い方: Dev.Tool style check|fix [--root <フォルダー>]");
        Console.Error.WriteLine("        Dev.Tool env check|sync|install-hooks [--root <フォルダー>]");
        return 2;
    }
}
