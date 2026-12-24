using System.Diagnostics;
using AIGameEngine.Authoring;

/// <summary>「実行」してから、ゲームが最初の数コマを描いて終わるまでの時間。ふつうに起動したときと、先に用意したプロセスを使ったときを比べる。</summary>
internal static class RunProbe {
    internal static async Task Run(GameWorkspace Workspace,string Game,string Tool,string Host,string Code,int Times){
        var Folder=Workspace.GameDirectory(Game);
        var Report=Path.Combine(Path.GetTempPath(),"aige-run-"+Guid.NewGuid().ToString("N"));
        void Automate(ProcessStartInfo Info){
            Info.Environment["CGE_AUTOMATION_FRAMES"]="2";
            Info.Environment["CGE_AUTOMATION_INPUT"]="Space@0-1";
            Info.Environment["CGE_AUTOMATION_REPORT"]=Report+".json";
            Info.Environment["CGE_AUTOMATION_CAPTURE"]=Report+".png";
        }
        using var Live=new LiveGame(Tool,Workspace,Game);
        var None=new Dictionary<string,string>();
        await Live.Prepare(None,default);
        var Text=File.ReadAllText(Path.Combine(Folder,Code));
        for(var Index=1;Index<=Times;Index++){
            var Clock=Stopwatch.StartNew();
            var Version=await Live.Latest(None,default);
            var Same=Clock.Elapsed.TotalMilliseconds;
            var Info=new ProcessStartInfo("dotnet",[Version.AssemblyPath]){WorkingDirectory=Path.GetDirectoryName(Version.AssemblyPath)!,CreateNoWindow=true};
            Automate(Info);
            Clock.Restart();
            using(var Plain=Process.Start(Info)!){await Plain.WaitForExitAsync();}
            var Cold=Clock.Elapsed.TotalMilliseconds;
            var Prepared=PreparedGame.Start(Host,Version.AssemblyPath,Automate);
            await Task.Delay(9000);
            using(var Waiting=Process.GetProcessById(Prepared.ProcessId)){Console.WriteLine($"待つプロセス {Waiting.PrivateMemorySize64/1048576} MB");}
            Clock.Restart();
            var Edited=await Live.Latest(new Dictionary<string,string>{[Code]=Text+$"\ninternal static class RunProbe{Index}{{}}\n"},default);
            var Compiled=Clock.Elapsed.TotalMilliseconds;
            File.Delete(Report+".json");
            using var Child=await Prepared.Run(Edited);
            await Child.WaitForExitAsync();
            Console.WriteLine($"{Index} 回目 変更なしの確認 {Same,4:0} ms、ふつうの起動 {Cold,5:0} ms、C# 1 行のコンパイル {Compiled,5:0} ms、用意した起動 {Clock.Elapsed.TotalMilliseconds-Compiled,5:0} ms（終了 {Child.ExitCode}、報告 {File.Exists(Report+".json")}）");
        }
        foreach(var Extra in Directory.EnumerateFiles(Path.GetTempPath(),Path.GetFileName(Report)+"*")){File.Delete(Extra);}
    }
}
