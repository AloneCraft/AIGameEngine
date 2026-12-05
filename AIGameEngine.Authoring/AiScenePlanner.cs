using System.Diagnostics;
using System.Text;
using System.Text.Json;
namespace AIGameEngine.Authoring;
public interface IAiScenePlanner{
    Task<string>ProposeAsync(string Request,IProgress<string>?Progress,CancellationToken Token);
}
public sealed class CodexScenePlanner(string Executable,string WorkingDirectory,TimeSpan Timeout,string?Model=null,
    string?ReasoningEffort=null,IReadOnlyDictionary<string,string>?EnvironmentSources=null):IAiScenePlanner{
    private sealed record Settings(string?Executable,string?WorkingDirectory,int?TimeoutSeconds,string?Model,
        string?ReasoningEffort,Dictionary<string,string>?EnvironmentSources);
    public static CodexScenePlanner FromEnvironment(){
        var PathName=Environment.GetEnvironmentVariable("AIGE_CODEX_SETTINGS");
        Settings?Settings=null;
        if(!string.IsNullOrWhiteSpace(PathName)){
            using var FileStream=File.OpenRead(PathName);
            if(FileStream.Length>32_768){throw new InvalidDataException("CLI 設定ファイルが大きすぎます。");}
            Settings=JsonSerializer.Deserialize<Settings>(FileStream,JsonSerializerOptions.Web)
                ??throw new InvalidDataException("CLI 設定ファイルを読み取れません。");
        }
        var Seconds=Environment.GetEnvironmentVariable("AIGE_CODEX_TIMEOUT_SECONDS");
        var Limit=Settings?.TimeoutSeconds??120;
        if(Seconds!=null&&!int.TryParse(Seconds,out Limit)||Limit is<1 or>600){
            throw new InvalidDataException("CLI の制限時間は1〜600秒で指定してください。");
        }
        string 既定の実行ファイル;
        if(OperatingSystem.IsWindows()){
            既定の実行ファイル="codex.exe";
        }else{
            既定の実行ファイル="codex";
        }
        return new(
            Environment.GetEnvironmentVariable("AIGE_CODEX_EXECUTABLE")??Settings?.Executable??既定の実行ファイル,
            Environment.GetEnvironmentVariable("AIGE_CODEX_WORKING_DIRECTORY")??Settings?.WorkingDirectory??AppContext.BaseDirectory,
            TimeSpan.FromSeconds(Limit),Environment.GetEnvironmentVariable("AIGE_CODEX_MODEL")??Settings?.Model,
            Settings?.ReasoningEffort,Settings?.EnvironmentSources);
    }
    public async Task<string>ProposeAsync(string Request,IProgress<string>?Progress,CancellationToken Token){
        var Info=new ProcessStartInfo(Executable){
            WorkingDirectory=Path.GetFullPath(WorkingDirectory),UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
        // The user's authentication still applies. Suppress user MCP, hooks, plugins and shell tools.
        foreach(var Arg in new[]{
            "-a","never","--disable","shell_tool","--disable","hooks","--disable","plugins",
            "--disable","enable_mcp_apps","--disable","codex_apps_mcp_2026_07_28",
            "exec","--ignore-user-config","--ignore-rules","--sandbox","read-only","--ephemeral","--skip-git-repo-check","--json"
        }){Info.ArgumentList.Add(Arg);}
        if(!string.IsNullOrWhiteSpace(Model)){Info.ArgumentList.Add("--model");Info.ArgumentList.Add(Model);}
        if(ReasoningEffort!=null){
            if(ReasoningEffort is not("low"or"medium"or"high"or"xhigh")){
                throw new InvalidDataException("CLI の reasoningEffort は low、medium、high、xhigh のいずれかを指定してください。");
            }
            Info.ArgumentList.Add("-c");
            Info.ArgumentList.Add("model_reasoning_effort="+JsonSerializer.Serialize(ReasoningEffort));
        }
        if(EnvironmentSources!=null){
            foreach(var(Target,Source)in EnvironmentSources){
                if(string.IsNullOrWhiteSpace(Target)||string.IsNullOrWhiteSpace(Source)||Target.Contains('=')||
                    Target.Contains(char.MinValue)||Source.Contains(char.MinValue)){
                    throw new InvalidDataException("CLI の環境変数名が無効です。");
                }
                var Value=Environment.GetEnvironmentVariable(Source);
                if(Value!=null){Info.Environment[Target]=Value;}else{Info.Environment.Remove(Target);}
            }
        }
        Info.ArgumentList.Add("-");
        return await RunAsync(Info,Request,Timeout,Progress,Token);
    }
    internal static async Task<string>RunAsync(ProcessStartInfo Info,string Request,TimeSpan Timeout,
        IProgress<string>?Progress,CancellationToken Token){
        if(Timeout<=TimeSpan.Zero||Timeout>TimeSpan.FromMinutes(10)){throw new ArgumentOutOfRangeException(nameof(Timeout));}
        using var Deadline=CancellationTokenSource.CreateLinkedTokenSource(Token);
        Deadline.CancelAfter(Timeout);
        var Cancellation=Deadline.Token;
        Cancellation.ThrowIfCancellationRequested();
        using var Child=Process.Start(Info)??throw new IOException("Codex CLI を起動できません。");
        string?Answer=null;
        var Failed=false;
        var ToolUsed=false;
        var Stdout=Pump(Child.StandardOutput,Line=>{
            using var Event=JsonDocument.Parse(Line);
            var Data=Event.RootElement;
            var EventType=Data.GetProperty("type").GetString();
            switch(EventType){
                case"turn.started":Progress?.Report("Codex CLI がプランを作成中…");break;
                case"turn.failed":Failed=true;break;
                case"item.started":
                case"item.completed":
                    var Item=Data.GetProperty("item");
                    var Kind=Item.GetProperty("type").GetString();
                    if(Kind is"command_execution"or"file_change"or"mcp_tool_call"or"dynamic_tool_call"or"web_search"){ToolUsed=true;}
                    if(Kind=="agent_message"&&EventType=="item.completed"){Answer=Item.GetProperty("text").GetString();}
                    break;
            }
        },Cancellation);
        var Stderr=Pump(Child.StandardError,_=>Progress?.Report("Codex CLI が診断を出力しました。"),Cancellation);
        var Input=SendRequest(Child,Request,Cancellation);
        var Exit=Child.WaitForExitAsync(Cancellation);
        try{
            var Pending=new List<Task>{Stdout,Stderr,Input,Exit};
            while(Pending.Count>0){
                var Done=await Task.WhenAny(Pending).WaitAsync(Cancellation);
                await Done;
                Pending.Remove(Done);
            }
            Cancellation.ThrowIfCancellationRequested();
            if(ToolUsed){throw new InvalidDataException("プラン専用の CLI 実行でツール操作を検出しました。");}
            if(Child.ExitCode!=0||Failed){throw new IOException($"Codex CLI の実行に失敗しました（終了コード {Child.ExitCode}）。CLI の認証と設定を確認してください。");}
            if(string.IsNullOrWhiteSpace(Answer)){throw new InvalidDataException("Codex CLI がプランを返しませんでした。");}
            return Answer;
        }catch(OperationCanceledException)when(!Token.IsCancellationRequested){
            throw new TimeoutException("Codex CLI が制限時間内に完了しませんでした。");
        }finally{
            await Deadline.CancelAsync();
            if(!Child.HasExited){
                try{Child.Kill(entireProcessTree:true);}catch(InvalidOperationException)when(Child.HasExited){}
                await Child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
            try{await Task.WhenAll(Stdout,Stderr,Input,Exit).WaitAsync(TimeSpan.FromSeconds(5));}catch(Exception)when(Stdout.IsCompleted&&Stderr.IsCompleted&&Input.IsCompleted&&Exit.IsCompleted){
                // The main loop already reports the first failure or cancellation.
            }
        }
    }
    private static async Task SendRequest(Process Child,string Request,CancellationToken Token){
        await Child.StandardInput.WriteAsync(Request.AsMemory(),Token);
        await Child.StandardInput.FlushAsync(Token);
        Child.StandardInput.Close();
    }
    private static async Task Pump(StreamReader Stream,Action<string>Handle,CancellationToken Token){
        var Buffer=new char[4096];
        var Line=new StringBuilder();
        var Total=0;
        int Count;
        while((Count=await Stream.ReadAsync(Buffer.AsMemory(),Token))>0){
            Total+=Count;
            if(Total>1_048_576){throw new InvalidDataException("Codex CLI の出力が上限を超えました。");}
            for(var Index=0;Index<Count;Index++){
                if(Buffer[Index]!='\n'){Line.Append(Buffer[Index]);continue;}
                if(Line.Length>0){Handle(Line.ToString().TrimEnd('\r'));}
                Line.Clear();
            }
        }
        if(Line.Length>0){Handle(Line.ToString());}
    }
}
