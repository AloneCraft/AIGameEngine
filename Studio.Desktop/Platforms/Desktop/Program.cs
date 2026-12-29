using Uno.UI.Hosting;

namespace AIGameEngine.Studio;

internal static class Program{
    [STAThread]
    private static void Main(string[] Args){
        if(Args is ["--serve-studio",var Root]){
            ServeStudio(Root).GetAwaiter().GetResult();
            return;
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
