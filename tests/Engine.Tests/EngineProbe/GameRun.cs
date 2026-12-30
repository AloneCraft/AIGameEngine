using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// tests の中のゲームを、窓を出さずに 1 回動かす。Windows でない環境では、<c>CGE_WINDOWS_RUNNER</c> に書いたプログラムへ exe を渡して動かす（Wine など）。
/// </summary>
internal sealed class GameRun(string Name){
    private const string RunnerVariable="CGE_WINDOWS_RUNNER";
    private readonly string Name=Name;
    internal string PicturePath=>this.Name+".png";
    internal JsonNode Report=>JsonNode.Parse(File.ReadAllText(this.Name+".json"))!;
    internal PngImage Picture()=>PngImage.Read(File.ReadAllBytes(this.PicturePath));

    /// <summary>後ろの <paramref name="Frames"/> コマの、GPU 全体の時間（ms）の中央の値。</summary>
    internal double GpuMilliseconds(int Frames){
        var Times=File.ReadLines(this.Name+".txt").Where(static Line=>Line.StartsWith("(GPU 全体)\t",StringComparison.Ordinal)).Select(static Line=>double.Parse(Line.Split('\t')[1],CultureInfo.InvariantCulture)).TakeLast(Frames).Order().ToArray();
        if(Times.Length<Frames){throw new InvalidDataException($"GPU の時間が {Times.Length} コマ分しかありません。");}
        return Times[Times.Length/2];
    }

    internal static GameRun Start(string Folder,string Game,int Frames,int Ticks,params (string Name,string Value)[] Settings){
        var Name=Path.Combine(Folder,Guid.NewGuid().ToString("N"));
        var Bin=Path.Combine(Root(),"tests",Game,"bin","Debug");
        var Program=Directory.EnumerateFiles(Bin,Game+".exe",SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).First();
        var Info=new ProcessStartInfo(Program){WorkingDirectory=Path.GetDirectoryName(Program),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        var Drive=string.Empty;
        if(!OperatingSystem.IsWindows()){
            Info.FileName=Environment.GetEnvironmentVariable(RunnerVariable)??throw new PlatformNotSupportedException($"Windows のゲームを動かすプログラムを {RunnerVariable} に書いてください。");
            Info.ArgumentList.Add(Program);
            // Wine は、ほかの環境のファイルを Z: に置く。
            Drive="Z:";
        }
        // 呼び出し元の設定で、測る条件が変わらないようにする。
        foreach(var Variable in Info.Environment.Keys.Where(static Key=>Key.StartsWith("CGE_",StringComparison.OrdinalIgnoreCase)).ToArray()){Info.Environment.Remove(Variable);}
        foreach(var (Key,Value) in Settings){Info.Environment[Key]=Value;}
        Info.Environment["CGE_AUTOMATION_TICKS"]=Ticks.ToString(CultureInfo.InvariantCulture);
        Info.Environment["CGE_AUTOMATION_FRAMES"]=Frames.ToString(CultureInfo.InvariantCulture);
        Info.Environment["CGE_AUTOMATION_CAPTURE"]=Drive+Name+".png";
        Info.Environment["CGE_AUTOMATION_REPORT"]=Drive+Name+".json";
        Info.Environment["CGE_PASS_TIMINGS"]=Drive+Name+".txt";
        Info.Environment["CGE_PASS_TIMINGS_FRAMES"]="1";
        using var Child=Process.Start(Info)!;
        var Errors=Child.StandardError.ReadToEndAsync();
        var Output=Child.StandardOutput.ReadToEndAsync();
        if(!Child.WaitForExit(TimeSpan.FromSeconds(180))){
            Child.Kill(true);
            throw new TimeoutException($"{Game} が終わりません。");
        }
        if(Child.ExitCode!=0){throw new InvalidOperationException($"{Game} を実行できません。\n{Errors.Result}\n{Output.Result}");}
        var Run=new GameRun(Name);
        if((int)Run.Report["d3d12Errors"]!!=0||(bool)Run.Report["isWarp"]!){throw new InvalidOperationException($"{Game} の描画の条件が違います。機材 {Run.Report["graphicsAdapter"]}、エラー {Run.Report["d3d12Errors"]}");}
        return Run;
    }

    internal static string Root(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder is not null;Folder=Folder.Parent){
            if(File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){return Folder.FullName;}
        }
        throw new DirectoryNotFoundException("AIGameEngine.slnx が見つかりません。");
    }
}
