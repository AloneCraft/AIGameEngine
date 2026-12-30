using System.Diagnostics;
using System.Text;
using System.Text.Json;
using AIGameEngine.Authoring;
namespace AIGameEngine.Editor;
internal sealed class CodexChat{
    private string? Session;
    public async Task<string> Send(WorkspaceOptions Options,string Game,string Prompt,CancellationToken Token,IProgress<string>? Progress=null,bool ReviewOnly=false){
        var BaseDir=AppContext.BaseDirectory;
        var HostDll=Path.Combine(BaseDir,"Studio.Desktop.dll");
        if(!File.Exists(HostDll)){
            var Config=typeof(CodexChat).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyConfigurationAttribute),false).OfType<System.Reflection.AssemblyConfigurationAttribute>().FirstOrDefault()?.Configuration??"Debug";
            HostDll=Path.Combine(Options.Engine,"Studio.Desktop","bin",Config,"Studio.Desktop.dll");
        }
        var LegacyMcp=Path.Combine(BaseDir,"mcp","Mcp.dll");
        var Args=File.Exists(HostDll)
            ?new List<string>{HostDll,"--mcp","--engine",Options.Engine,"--games",Options.Games}
            :File.Exists(LegacyMcp)
                ?new List<string>{LegacyMcp,"--engine",Options.Engine,"--games",Options.Games}
                :throw new FileNotFoundException("MCP サーバー（Studio.Desktop.dll）をビルドしてください。",HostDll);
        if(Options.Assets!=null){Args.AddRange(["--assets",Options.Assets]);}
        var CodexExe=FindCodexExecutable();
        var Info=new ProcessStartInfo(CodexExe){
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
        using var Stopping=Child.KillWith(Token);
        var Errors=Child.StandardError.ReadToEndAsync();
        var Response=new StringBuilder();
        try{
            var Instructions=ReviewOnly
                ?"現在のゲームは変更レビュー用の作業コピーです。AIGameEngine の MCP ツールで調査と編集を行い、保存した変更を読み直して確認してください。ビルドとプレイテストは依頼に含まれる場合に実行してください。"
                :"AIGameEngine の MCP ツールで現在のゲームを調べ、依頼に応じて編集・ビルドしてください。";
            const string Harness="game_context で対象の版と ID を確認できます。複数ファイルは review_game_changes で差分を確認してから同じ案を apply_game_changes に渡してください。試遊の判定には play_game_scenario の passed と sourcesUnchanged を確認してください。";
            await Child.StandardInput.WriteLineAsync($"対象ゲームは {Game}。{Instructions}\n{Harness}\n{Prompt}");
            Child.StandardInput.Close();
            while(await Child.StandardOutput.ReadLineAsync(Token) is {} Line){
                using var Event=JsonDocument.Parse(Line);
                var Data=Event.RootElement;
                var Type=Data.GetProperty("type").GetString();
                if(Type=="thread.started"){this.Session=Data.GetProperty("thread_id").GetString();}
                if(Type=="item.started"&&Data.TryGetProperty("item",out var Started)&&Started.GetProperty("type").GetString()=="mcp_tool_call"){
                    Progress?.Report("MCP · "+Started.GetProperty("tool").GetString());
                }
                if(Type=="item.completed"&&Data.GetProperty("item") is var Item&&Item.GetProperty("type").GetString()=="agent_message"){Response.AppendLine(Item.GetProperty("text").GetString());}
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

    private static string FindCodexExecutable(){
        var Name=OperatingSystem.IsWindows()?"codex.exe":"codex";
        if(OperatingSystem.IsWindows()){
            var PathEnv=Environment.GetEnvironmentVariable("PATH")??"";
            foreach(var Dir in PathEnv.Split(Path.PathSeparator,StringSplitOptions.RemoveEmptyEntries)){
                var Candidate=Path.Combine(Dir.Trim(),Name);
                if(File.Exists(Candidate)){return Candidate;}
            }
            var Profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach(var Rel in new[]{
                Path.Combine(".codex","plugins",".plugin-appserver","codex.exe"),
                Path.Combine(".codex",".sandbox-bin","codex.exe"),
            }){
                var Candidate=Path.Combine(Profile,Rel);
                if(File.Exists(Candidate)){return Candidate;}
            }
        }
        return Name;
    }
}
