namespace AIGameEngine.SdkTool;

internal static class Program{
    private static Task<int> Main(string[] Args){
        AIGameEngine.Authoring.ToolLanguage.Apply();
        // "--cook" は、焼き込みを別のプロセスで走らせるときの呼び方。ほかは道具のコマンドをそのまま受ける。
        if(Args is ["--cook",..]){
            return AIGameEngine.Cook.Cli.CookCliEntry.RunMain(Args[1..]);
        }
        return AIGameEngine.Cge.Program.RunMain(Args);
    }
}
