using AIGameEngine.Authoring;

internal static class PlayLatencyRunner{
    internal static async Task<int> RunMain(string[] args){
        switch(args){
            case ["build",var Engine,var Games,var Game,var Tool,..]:
                foreach(var Platform in new[]{LivePlatform.Windows,LivePlatform.Browser}){
                    var Clock=System.Diagnostics.Stopwatch.StartNew();
                    using var Live=new LiveGame(Tool,new(Engine,Games,null),Game,Platform);
                    Live.Building+=()=>Console.WriteLine("  普通のビルドをする");
                    await Live.Latest(new Dictionary<string,string>(),default,ToRun:true);
                    Console.WriteLine($"{Platform} 用の最初の版 {Clock.Elapsed.TotalSeconds:0.0} 秒");
                }
                return 0;
            case ["compile",var Engine,var Games,var Game,var Tool,var Code,var Scene,..]:
                await CompileProbe.Run(new(Engine,Games,null),Game,Tool,Code,Scene,args.Length>7?int.Parse(args[7]):5);
                return 0;
            case ["swap",var Engine,var Games,var Game,var Tool,var Host,var Code,var Scene,..]:
                await SwapProbe.Run(new(Engine,Games,null),Game,Tool,Host,Code,Scene,args.Length>8?int.Parse(args[8]):10);
                return 0;
            case ["run",var Engine,var Games,var Game,var Tool,var Host,var Code,var Scene,..]:
                await RunProbe.Run(new(Engine,Games,null),Game,Tool,Host,Code,Scene,args.Length>8?int.Parse(args[8]):5,
                    args.Length>12?new(args[9],args[10]):null,args.Length>12?new(args[11],args[12]):null);
                return 0;
            case ["browser",var Engine,var Games,var Game,var Tool,var Code,var Scene,..]:
                await BrowserProbe.Run(new(Engine,Games,null),Game,Tool,Code,Scene,args.Length>7?int.Parse(args[7]):5);
                return 0;
            default:
                Console.Error.WriteLine("""
                    PlayLatencyProbe build <エンジン> <ゲームの親> <ゲーム> <AIGameEngine.GameCompiler.dll>
                    PlayLatencyProbe compile <エンジン> <ゲームの親> <ゲーム> <AIGameEngine.GameCompiler.dll> <変える C#> <シーン> [回数]
                    PlayLatencyProbe swap <エンジン> <ゲームの親> <ゲーム> <AIGameEngine.GameCompiler.dll> <EditorPreview.Host.dll> <変える C#> <シーン> [回数]
                    PlayLatencyProbe run <エンジン> <ゲームの親> <ゲーム> <AIGameEngine.GameCompiler.dll> <EditorPreview.Host.dll> <変える C#> <シーン> [回数] [C# の前の文字 後の文字 シーンの前の文字 後の文字]
                    PlayLatencyProbe browser <エンジン> <ゲームの親> <ゲーム> <AIGameEngine.GameCompiler.dll> <変える C#> <シーン> [回数]
                    """);
                return 2;
        }
    }
}
