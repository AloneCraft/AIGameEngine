using System.Diagnostics;
using System.Text;
using System.Text.Json;
using AIGameEngine.Authoring;
namespace AIGameEngine.Editor;
internal sealed class CodexChat{
    private string?Session;
    public async Task<string>Send(WorkspaceOptions Options,string Game,string Prompt,CancellationToken Token,IProgress<string>?Progress=null,bool ReviewOnly=false){
        var Mcp=Path.Combine(Path.GetDirectoryName(typeof(CodexChat).Assembly.Location)!,"mcp","AIGameEngine.Mcp.dll");
        if(!File.Exists(Mcp)){Mcp=Path.Combine(Options.Engine,"AIGameEngine.Mcp","bin",typeof(CodexChat).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyConfigurationAttribute),false).OfType<System.Reflection.AssemblyConfigurationAttribute>().First().Configuration,"net10.0","AIGameEngine.Mcp.dll");}
        if(!File.Exists(Mcp)){throw new FileNotFoundException("MCP サーバーをビルドしてください。",Mcp);}
        var Args=new List<string>{Mcp,"--engine",Options.Engine,"--games",Options.Games};
        if(Options.Assets!=null){Args.AddRange(["--assets",Options.Assets]);}
        var Executable=Environment.GetEnvironmentVariable("AIGE_CODEX_EXECUTABLE");
        string 選んだ値;
        if(string.IsNullOrWhiteSpace(Executable)){
            string 選んだ値2;
            if(OperatingSystem.IsWindows()){
                選んだ値2="codex.exe";
            }else{
                選んだ値2="codex";
            }
            選んだ値=選んだ値2;
        }else{
            選んだ値=Executable;
        }
        var Info=new ProcessStartInfo(選んだ値){
            WorkingDirectory=Path.Combine(Options.Games,Game),UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
        foreach(var Item in new[]{"-c","mcp_servers.aigameengine.command=\"dotnet\"","-c","mcp_servers.aigameengine.args="+JsonSerializer.Serialize(Args),"exec"}){
            Info.ArgumentList.Add(Item);
        }
        if(this.Session!=null){Info.ArgumentList.Add("resume");}
        if(ReviewOnly){Info.ArgumentList.Add("--sandbox");Info.ArgumentList.Add("read-only");}
        Info.ArgumentList.Add("--json");
        Info.ArgumentList.Add("--skip-git-repo-check");
        if(this.Session!=null){Info.ArgumentList.Add(this.Session);}
        Info.ArgumentList.Add("-");
        using var Child=Process.Start(Info)??throw new IOException("Codex CLI を起動できません。");
        var Errors=Child.StandardError.ReadToEndAsync();
        var Response=new StringBuilder();
        try{
            string Instructions;
            if(ReviewOnly){
                Instructions="現在のゲームは変更レビュー用の作業コピーです。AIGameEngine の MCP ツールで調査と編集を行い、保存した変更を読み直して確認してください。ビルドとプレイテストは依頼に含まれる場合に実行してください。";
            }else{
                Instructions="AIGameEngine の MCP ツールで現在のゲームを調べ、依頼に応じて編集・ビルドしてください。";
            }
            await Child.StandardInput.WriteLineAsync($"対象ゲームは {Game}。{Instructions}\n{Prompt}");
            Child.StandardInput.Close();
            while(await Child.StandardOutput.ReadLineAsync(Token)is{}Line){
                using var Event=JsonDocument.Parse(Line);
                var Data=Event.RootElement;
                var Type=Data.GetProperty("type").GetString();
                if(Type=="thread.started"){this.Session=Data.GetProperty("thread_id").GetString();}
                if(Type=="item.started"&&Data.TryGetProperty("item",out var Started)&&Started.GetProperty("type").GetString()=="mcp_tool_call"){
                    Progress?.Report("MCP · "+Started.GetProperty("tool").GetString());
                }
                if(Type=="item.completed"&&Data.GetProperty("item")is var Item&&Item.GetProperty("type").GetString()=="agent_message"){Response.AppendLine(Item.GetProperty("text").GetString());}
                if(Type=="error"&&Data.TryGetProperty("message",out var Message)){Response.AppendLine(Message.GetString());}
            }
            await Child.WaitForExitAsync(Token);
        }finally{
            if(!Child.HasExited){Child.Kill(true);await Child.WaitForExitAsync();}
        }
        var Error=await Errors;
        if(Child.ExitCode!=0){throw new IOException(Response+"\n"+Error);}
        return Response.ToString().Trim();
    }
}
