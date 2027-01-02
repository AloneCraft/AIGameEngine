using Uno.UI.Hosting;

namespace AIGameEngine.Studio;

internal static class Program{
    [STAThread]
    private static int Main(string[] Args){
        if(Args.Length>0){
            //画面のない道具の言語。Studio の画面は、起動の途中で設定の言語にする。
            AIGameEngine.Authoring.ToolLanguage.Apply();
            switch(Args[0]){
                case "--cge":return AIGameEngine.Cge.Program.RunMain(Args[1..]).GetAwaiter().GetResult();
                case "--cook":return AIGameEngine.Cook.Cli.CookCliEntry.RunMain(Args[1..]).GetAwaiter().GetResult();
                case "--game-compiler":return AIGameEngine.Compiler.GameCompilerEntry.RunMain(Args[1..]).GetAwaiter().GetResult();
                case "--preview-host":AIGameEngine.EditorPreview.Host.EditorPreviewHostEntry.RunMain(Args[1..]).GetAwaiter().GetResult();return 0;
                case "--engine-harness":return AIGameEngine.EngineHarness.Program.RunMain(Args[1..]).GetAwaiter().GetResult();
                case "--game-harness":return AIGameEngine.GameHarness.Program.RunMain(Args[1..]).GetAwaiter().GetResult();
                case "--mcp":AIGameEngine.Mcp.McpEntry.RunMain(Args[1..]).GetAwaiter().GetResult();return 0;
                case "--studio-cli":return AIGameEngine.StudioCli.StudioCliEntry.RunMain(Args[1..]);
                case "--unreal-import":return AIGameEngine.UnrealImport.Program.RunMain(Args[1..]);
            }
        }
        if(Args is ["--serve-studio",var Root]){
            ServeStudio(Root).GetAwaiter().GetResult();
            return 0;
        }
        var Builder=UnoPlatformHostBuilder.Create()
            .GraphicsBackend(Uno.UI.Composition.WebGpu.WebGpuBackend.CreateGraphicsProvider())
            .GraphicsBackend(Uno.UI.Composition.Skia.SkiaBackend.CreateGraphicsProvider());
        if(Args.Contains("--viewport-check",StringComparer.Ordinal)){
            Builder.App(()=>new App());
        }else{
            var Options=AIGameEngine.Authoring.WorkspaceOptions.Parse(Args);
            var Controlled=Args.Contains("--control",StringComparer.Ordinal);
            string? Option(string Name){
                var Index=Array.IndexOf(Args,Name);
                if(Index<0){return null;}
                return Args.ElementAtOrDefault(Index+1)??throw new ArgumentException(Name);
            }
            Builder.App(()=>new App(Options,Controlled,Option("--game"),Option("--scene")));
        }
        Builder.UseX11().UseMacOS().UseWin32().Build().Run();
        return 0;
    }

    private static async Task ServeStudio(string Root){
        using var Stop=new CancellationTokenSource();
        Console.CancelKeyPress+=Cancel;
        try{
            await using var Host=await BrowserGamePreview.Start(Path.GetFullPath(Root),Stop.Token,ServeStudio:true,Port:5128);
            Console.WriteLine(Host.Url);
            try{await Task.Delay(Timeout.InfiniteTimeSpan,Stop.Token);}
            catch(OperationCanceledException) when(Stop.IsCancellationRequested){}
        }finally{Console.CancelKeyPress-=Cancel;}
        void Cancel(object? Sender,ConsoleCancelEventArgs Args){Args.Cancel=true;Stop.Cancel();}
    }
}
