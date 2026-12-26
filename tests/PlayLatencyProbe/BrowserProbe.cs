using System.Diagnostics;
using AIGameEngine.Authoring;

/// <summary>ブラウザー用の版ができるまで。最初の 1 回だけ土台を発行し、次からはゲームの dll だけを作る。</summary>
internal static class BrowserProbe {
    internal static async Task Run(GameWorkspace Workspace,string Game,string Tool,string Code,string Scene,int Times){
        using var Live=new LiveGame(Tool,Workspace,Game,LivePlatform.Browser);
        Live.Building+=()=>Console.WriteLine("  土台を発行している");
        var Clock=new Stopwatch();
        async Task Build(string Name,Dictionary<string,string> Unsaved){
            Clock.Restart();
            var Result=await Live.Latest(Unsaved,CancellationToken.None);
            Console.WriteLine($"{Name,-10} {Clock.ElapsedMilliseconds,6} ms、dll {(Result.Code?.Assembly.Length??new FileInfo(Result.AssemblyPath).Length)/1024} KB");
        }
        await Build("最初",[]);
        await Build("変更なし",[]);
        var Folder=Workspace.GameDirectory(Game);
        var (CodeText,SceneText)=(File.ReadAllText(Path.Combine(Folder,Code)),File.ReadAllText(Path.Combine(Folder,Scene)));
        for(var Index=1;Index<=Times;Index++){
            await Build("C# "+Index,new(){[Code]=CodeText+$"\ninternal static class LatencyProbe{Index}{{internal const int Value={Index};}}\n"});
            var Rested=new Dictionary<string,string>{[Code]=CodeText+$"\ninternal static class RestedProbe{Index}{{}}\n"};
            await Live.Prepare(Rested,CancellationToken.None);
            await Build("裏で済ませた "+Index,Rested);
        }
        for(var Index=1;Index<=Times;Index++){
            await Build("シーン "+Index,new(){[Scene]=SceneText.Replace("\"name\": \"","\"name\": \"測定"+Index)});
        }
    }
}
