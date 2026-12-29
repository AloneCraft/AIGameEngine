using System.Diagnostics;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>試験用のゲームを、窓なしで動かす。ゲームは、測定名と出力ファイルを引数に取り、測った値を書く。</summary>
internal static class GameProcess{
    /// <param name="Processors">ゲームから見える CPU の数。並列に使うスレッドの数は、ここから決まる。</param>
    internal static JsonObject Play(string Project,string Name,int Processors){
        var Folder=Path.Combine(Root(),"tests",Project,"bin");
        var Program=Directory.EnumerateFiles(Folder,Project+".dll",SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).First();
        var Output=Path.GetTempFileName();
        try{
            var Info=new ProcessStartInfo("dotnet"){WorkingDirectory=Path.GetDirectoryName(Program),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            Info.ArgumentList.Add(Program);
            Info.ArgumentList.Add(Name);
            Info.ArgumentList.Add(Output);
            Info.Environment["DOTNET_PROCESSOR_COUNT"]=Processors.ToString("X");
            using var Child=Process.Start(Info)!;
            var Errors=Child.StandardError.ReadToEndAsync();
            var Text=Child.StandardOutput.ReadToEndAsync();
            if(!Child.WaitForExit(TimeSpan.FromSeconds(300))){
                Child.Kill(true);
                throw new TimeoutException($"{Project} の {Name} が終わりません。");
            }
            if(Child.ExitCode!=0){throw new InvalidOperationException($"{Project} の {Name} を実行できません。\n{Errors.Result}\n{Text.Result}");}
            return JsonNode.Parse(File.ReadAllText(Output))!.AsObject();
        }finally{
            File.Delete(Output);
        }
    }
    private static string Root(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder is not null;Folder=Folder.Parent){
            if(File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){return Folder.FullName;}
        }
        throw new DirectoryNotFoundException("リポジトリの場所が分かりません。");
    }
}
