using System.Diagnostics;

/// <summary>作ってから <see cref="Take"/> までに、この試験と dotnet の各プロセスが使った CPU 時間。どれがコアを取り合っているかを見る。</summary>
internal sealed class CpuShares:IDisposable{
    private readonly Dictionary<int,(Process Held,double Before)> Seen=[];
    public CpuShares(){this.Look(true);}
    private void Look(bool First){
        foreach(var Found in Process.GetProcessesByName("dotnet").Append(Process.GetCurrentProcess())){
            try{
                // 後から始まったプロセスは、始めからの全部を数える。
                var Before=0d;
                if(First){Before=Found.TotalProcessorTime.TotalSeconds;}
                // 終わった後も時間を読めるように、つかんでおく。
                _=Found.SafeHandle;
                if(this.Seen.TryAdd(Found.Id,(Found,Before))){continue;}
            }catch(Exception Error)when(Error is InvalidOperationException or System.ComponentModel.Win32Exception){Trace.WriteLine(Error.Message);}
            Found.Dispose();
        }
    }
    public string Take(){
        this.Look(false);
        var Spent=this.Seen.Select(static Item=>(Id:Item.Key,Seconds:Item.Value.Held.TotalProcessorTime.TotalSeconds-Item.Value.Before)).Where(static Item=>Item.Seconds>=.05).OrderByDescending(static Item=>Item.Seconds).ToArray();
        var Names=Commands();
        return string.Join("、",Spent.Select(Item=>$"{Name(Names.GetValueOrDefault(Item.Id,""),Item.Id)} {Item.Seconds:0.0} 秒"));
    }
    private static string Name(string Command,int Id){
        if(Id==Environment.ProcessId){return "Studio";}
        if(Command==""){return "終わったプロセス";}
        foreach(var (Mark,Shown) in new[]{("--run-game","実行用"),("EditorPreview.Host","3D 画面"),("GameCompiler","コンパイラー"),("Mcp.dll","MCP"),("MSBuild","ビルド")}){
            if(Command.Contains(Mark,StringComparison.Ordinal)){return Shown;}
        }
        return "そのほか";
    }
    /// <summary>プロセスの始め方。番号だけでは役割が分からない。</summary>
    private static Dictionary<int,string> Commands(){
        var Info=new ProcessStartInfo("powershell.exe"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
        foreach(var Part in new[]{"-NoProfile","-NonInteractive","-Command","Get-CimInstance Win32_Process -Filter \"Name='dotnet.exe'\" | ForEach-Object { \"$($_.ProcessId) $($_.CommandLine)\" }"}){Info.ArgumentList.Add(Part);}
        using var Child=Process.Start(Info)!;
        var Lines=Child.StandardOutput.ReadToEnd().Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        Child.WaitForExit();
        var Result=new Dictionary<int,string>();
        foreach(var Line in Lines){
            if(Line.Split(' ',2) is [var Id,var Command]&&int.TryParse(Id,out var Number)){Result[Number]=Command;}
        }
        return Result;
    }
    public void Dispose(){
        foreach(var (Held,_) in this.Seen.Values){Held.Dispose();}
    }
}
