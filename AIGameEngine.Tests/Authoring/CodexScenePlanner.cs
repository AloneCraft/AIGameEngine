using System.Diagnostics;
using System.Text;
namespace AIGameEngine.Tests;
using AIGameEngine.Authoring;
public sealed class CodexScenePlanner{
    [Fact,Trait("Category","External")]public async Task StreamsDiagnosticsAndReturnsOnlyFinalAgentMessage(){
        var Diagnostics=new CaptureProgress();
        var Child=Fixture(
            """
            [void][Console]::In.ReadToEnd()
            [Console]::Error.WriteLine('diagnostic')
            [Console]::WriteLine('{"type":"turn.started"}')
            [Console]::WriteLine('{"type":"item.completed","item":{"type":"agent_message","text":"a plan"}}')
            """,
            """
            cat >/dev/null
            echo diagnostic >&2
            echo '{"type":"turn.started"}'
            echo '{"type":"item.completed","item":{"type":"agent_message","text":"a plan"}}'
            """);
        var Answer=await Authoring.CodexScenePlanner.RunAsync(Child,"依頼",TimeSpan.FromSeconds(15),Diagnostics,CancellationToken.None);
        Assert.Equal("a plan",Answer);
        Assert.Contains(Diagnostics.Messages,Line=>Line.Contains("診断",StringComparison.Ordinal));
    }
    [Fact,Trait("Category","External")]public async Task ReportsNonzeroExitAndDoesNotExposeRawStderr(){
        var Child=Fixture("[void][Console]::In.ReadToEnd(); [Console]::Error.WriteLine('fixture-secret'); exit 7",
            "cat >/dev/null; echo fixture-secret >&2; exit 7");
        var Failure=await Assert.ThrowsAsync<IOException>(()=>Authoring.CodexScenePlanner.RunAsync(
            Child,"request",TimeSpan.FromSeconds(15),null,CancellationToken.None));
        Assert.Contains("7",Failure.Message);
        Assert.DoesNotContain("fixture-secret",Failure.Message);
    }
    [Fact,Trait("Category","External")]public async Task RejectsProposalFromAToolUsingRun(){
        const string Event="""{"type":"item.started","item":{"type":"command_execution"}}""";
        var Child=Fixture($"[void][Console]::In.ReadToEnd(); [Console]::WriteLine('{Event}')",$"cat >/dev/null; echo '{Event}'");
        await Assert.ThrowsAsync<InvalidDataException>(()=>Authoring.CodexScenePlanner.RunAsync(
            Child,"request",TimeSpan.FromSeconds(15),null,CancellationToken.None));
    }
    [Fact,Trait("Category","External")]public async Task DistinguishesDeadlineFromCallerCancellation(){
        var Deadline=Fixture("[void][Console]::In.ReadToEnd(); Start-Sleep -Seconds 30","cat >/dev/null; sleep 30");
        await Assert.ThrowsAsync<TimeoutException>(()=>Authoring.CodexScenePlanner.RunAsync(
            Deadline,"request",TimeSpan.FromMilliseconds(250),null,CancellationToken.None));
        var Cancelled=Fixture("[void][Console]::In.ReadToEnd(); Start-Sleep -Seconds 30","cat >/dev/null; sleep 30");
        using var Cancel=new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Authoring.CodexScenePlanner.RunAsync(
            Cancelled,"request",TimeSpan.FromSeconds(15),null,Cancel.Token));
    }
    private static ProcessStartInfo Fixture(string PowerShell,string Unix){
        var Win=OperatingSystem.IsWindows();
        string 選んだ値;
        if(Win){
            選んだ値="powershell.exe";
        }else{
            選んだ値="/bin/sh";
        }
        var Info=new ProcessStartInfo(選んだ値){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
        if(Win){
            foreach(var Arg in new[]{"-NoProfile","-NonInteractive","-EncodedCommand",
                Convert.ToBase64String(Encoding.Unicode.GetBytes(PowerShell))}){Info.ArgumentList.Add(Arg);}
        }else{
            Info.ArgumentList.Add("-c");
            Info.ArgumentList.Add(Unix);
        }
        return Info;
    }
    private sealed class CaptureProgress:IProgress<string>{
        public System.Collections.Concurrent.ConcurrentQueue<string>Messages{get;}=new();
        public void Report(string Message)=>this.Messages.Enqueue(Message);
    }
}
