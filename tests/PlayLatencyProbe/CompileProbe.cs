using System.Diagnostics;
using AIGameEngine.Authoring;

/// <summary>編集してから、新しいアセンブリが手元に届くまで。ゲームのファイルは変えず、保存していない編集として渡す。</summary>
internal static class CompileProbe {
    internal static async Task Run(GameWorkspace Workspace,string Game,string Tool,string Code,string Scene,int Times){
        var Clock=Stopwatch.StartNew();
        string? Built=null;
        try{Built=Playtest.AssemblyPath(Workspace,Game);}catch(FileNotFoundException){Console.WriteLine("ビルドした dll はまだない");}
        for(var Index=0;Index<3;Index++){
            Clock.Restart();
            var Need=new BuildFreshness(Workspace,Game).Check(Built);
            Console.WriteLine($"変更の確認 {Need} {Clock.ElapsedMilliseconds} ms");
        }
        using var Compiler=new LiveCompiler(Tool,Workspace,Game);
        var Done=new SemaphoreSlim(0);
        Compiler.Checked+=Result=>{
            Console.WriteLine($"  裏の検査 {Result.Took.TotalMilliseconds:0} ms、{Result.Diagnostics.Length} 件 {Result.Output.Split('\n')[0]}");
            Done.Release();
        };
        async Task<LiveCompilation> Build(string Name,Dictionary<string,string> Unsaved){
            Clock.Restart();
            var Result=await Compiler.Compile(Unsaved,CancellationToken.None);
            using var Child=Process.GetProcessById(Compiler.ProcessId!.Value);
            Console.WriteLine($"{Name,-10} {Clock.ElapsedMilliseconds,6} ms（うちコンパイラー {Result.Took.TotalMilliseconds:0}）dll {(Result.Built?.Assembly.Length??0)/1024} KB、メモリ {Child.PrivateMemorySize64/1048576} MB、最大 {Child.PeakWorkingSet64/1048576} MB");
            if(Result.Built==null){Console.WriteLine(Result.Output);}
            return Result;
        }
        await Build("最初",[]);
        await Build("変更なし",[]);
        var Folder=Workspace.GameDirectory(Game);
        var (CodeText,SceneText)=(File.ReadAllText(Path.Combine(Folder,Code)),File.ReadAllText(Path.Combine(Folder,Scene)));
        for(var Index=1;Index<=Times;Index++){
            await Build("C# "+Index,new(){[Code]=CodeText+$"\ninternal static class LatencyProbe{Index}{{internal const int Value={Index};}}\n"});
        }
        for(var Index=1;Index<=Times;Index++){
            await Build("シーン "+Index,new(){[Scene]=SceneText.Replace("\"name\": \"","\"name\": \"測定"+Index)});
        }
        await Build("壊れた C#",new(){[Code]=CodeText+"\nclass {"});
        await Build("元に戻す",[]);
        while(Done.CurrentCount>0){Done.Wait();}
        await Done.WaitAsync(TimeSpan.FromSeconds(60));
        await Task.Delay(6000);
        using(var Child=Process.GetProcessById(Compiler.ProcessId!.Value)){Console.WriteLine($"落ち着いた後のメモリ {Child.PrivateMemorySize64/1048576} MB、実際に使う分 {Child.WorkingSet64/1048576} MB");}
    }
}
