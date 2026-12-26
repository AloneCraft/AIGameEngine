using AIGameEngine.Authoring;

switch(args){
    case ["compile",var Engine,var Games,var Game,var Tool,var Code,var Scene,..]:
        await CompileProbe.Run(new(Engine,Games,null),Game,Tool,Code,Scene,args.Length>7?int.Parse(args[7]):5);
        return 0;
    case ["swap",var Engine,var Games,var Game,var Tool,var Host,var Code,var Scene,..]:
        await SwapProbe.Run(new(Engine,Games,null),Game,Tool,Host,Code,Scene,args.Length>8?int.Parse(args[8]):10);
        return 0;
    case ["run",var Engine,var Games,var Game,var Tool,var Host,var Code,var Scene,..]:
        await RunProbe.Run(new(Engine,Games,null),Game,Tool,Host,Code,Scene,args.Length>8?int.Parse(args[8]):5);
        return 0;
    case ["browser",var Engine,var Games,var Game,var Tool,var Code,var Scene,..]:
        await BrowserProbe.Run(new(Engine,Games,null),Game,Tool,Code,Scene,args.Length>7?int.Parse(args[7]):5);
        return 0;
    default:
        Console.Error.WriteLine("""
            PlayLatencyProbe compile <エンジン> <ゲームの親> <ゲーム> <AIGameEngine.GameCompiler.dll> <変える C#> <シーン> [回数]
            PlayLatencyProbe swap <エンジン> <ゲームの親> <ゲーム> <AIGameEngine.GameCompiler.dll> <EditorPreview.Host.dll> <変える C#> <シーン> [回数]
            PlayLatencyProbe run <エンジン> <ゲームの親> <ゲーム> <AIGameEngine.GameCompiler.dll> <EditorPreview.Host.dll> <変える C#> <シーン> [回数]
            PlayLatencyProbe browser <エンジン> <ゲームの親> <ゲーム> <AIGameEngine.GameCompiler.dll> <変える C#> <シーン> [回数]
            """);
        return 2;
}
