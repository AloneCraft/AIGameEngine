using System.Diagnostics;
using System.Text;

namespace AIGameEngine.EngineHarness;

internal sealed record ProcessOutcome(int ExitCode,bool TimedOut,double Seconds,string Output);

/// <summary>シェルを通さずにプログラムを起動する。止めるのは、自分が起動したものとその子だけにする。</summary>
internal static class ProcessRunner{
    internal static async Task<ProcessOutcome> Run(IReadOnlyList<string> Command,string Directory,TimeSpan Timeout,CancellationToken Token){
        var Info=new ProcessStartInfo(Command[0]){
            WorkingDirectory=Directory,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
        foreach(var Argument in Command.Skip(1)){Info.ArgumentList.Add(Argument);}
        // ビルドの常駐プロセスが出力の口を持ち続けると、終了を待てなくなる。
        Info.Environment["MSBUILDDISABLENODEREUSE"]="1";
        Info.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"]="0";
        Info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"]="1";
        Info.Environment["DOTNET_NOLOGO"]="1";
        var Output=new StringBuilder();
        void Append(object Sender,DataReceivedEventArgs Line){
            if(Line.Data!=null){
                lock(Output){Output.Append(Line.Data).Append('\n');}
            }
        }
        using var Child=new Process{StartInfo=Info};
        Child.OutputDataReceived+=Append;
        Child.ErrorDataReceived+=Append;
        var Clock=Stopwatch.StartNew();
        Child.Start();
        Child.BeginOutputReadLine();
        Child.BeginErrorReadLine();
        using var Limit=CancellationTokenSource.CreateLinkedTokenSource(Token);
        Limit.CancelAfter(Timeout);
        var TimedOut=false;
        try{
            await Child.WaitForExitAsync(Limit.Token);
        }catch(OperationCanceledException){
            if(!Child.HasExited){
                Child.Kill(true);
                await Child.WaitForExitAsync(CancellationToken.None);
            }
            Token.ThrowIfCancellationRequested();
            TimedOut=true;
        }
        lock(Output){return new(Child.ExitCode,TimedOut,Clock.Elapsed.TotalSeconds,Output.ToString());}
    }

    /// <summary>PATH から実行ファイルを探す。見つからなければ null。</summary>
    internal static string? Find(string Name){
        if(Path.IsPathRooted(Name)){
            if(File.Exists(Name)){return Name;}
            return null;
        }
        var Extensions=new List<string>{""};
        if(OperatingSystem.IsWindows()){Extensions.AddRange((Environment.GetEnvironmentVariable("PATHEXT")??".EXE").Split(';'));}
        foreach(var Folder in (Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator,StringSplitOptions.RemoveEmptyEntries)){
            foreach(var Extension in Extensions){
                var Candidate=Path.Combine(Folder,Name+Extension);
                if(File.Exists(Candidate)){return Candidate;}
            }
        }
        return null;
    }
}
