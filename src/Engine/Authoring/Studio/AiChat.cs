using System.Diagnostics;
using System.Text;
using System.Text.Json;
using AIGameEngine.Authoring;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Editor;

/// <summary>AI への 1 回の依頼。接続先の道具を起動し、AIGameEngine の MCP だけを使わせる。</summary>
/// <param name="Workspace">AI が働く場所。</param>
/// <param name="StudioPipe">開いている Studio を操作する受け口の名前。</param>
internal sealed record AiRequest(AiConnection Connection,string? Key,WorkspaceOptions Workspace,string Game,string Prompt,string? StudioPipe=null);

internal sealed record AiReply(string Text,AiUsage Usage);

internal static class AiChat{
    private const string KeyVariable="AIGE_STUDIO_AI_KEY";
    private const string Instructions="""
        あなたは、ゲームエンジン AIGameEngine の編集画面（Studio）の中で、ゲームの作者を手伝います。使えるのは AIGameEngine の MCP の道具だけです。返事は短く、作者の言葉で書いてください。
        - studio_ で始まる道具は、作者が見ている画面をすぐに動かします。視点や選択だけの依頼では、これだけを使ってください。「視点」は編集画面のカメラのことで、シーンのカメラやファイルは変えません。
        - 画面の操作（窓を開く、元に戻す、保存、実行、表示の切り替え、道具、入力欄など）は、studio_list_actions で名前を探し、studio_run_action、studio_click、studio_set_value で行ってください。これは作業コピーではなく、開いているゲームに直接働きます。同じファイルを、画面の操作と作業コピーの両方で変えないでください。
        - 普段は直接行ってください。「やり方を教えて」「どうやるの」のように方法を聞かれたときだけ、自分では変えずに studio_guide で手順を見せてください。
        - 作者が断った操作は、別の方法でもしないでください。どの道具でもできない依頼は、studio_report_missing で記録してから、できないと答えてください。
        - そのほかの道具は、ゲームの作業コピーに働きます。保存した変更は、作者が確認して選んだ分だけがゲームに入ります。game_context で対象の版と ID を確認し、保存した後は読み直して確かめてください。
        - 複数のファイルは review_game_changes で差分を確認してから、同じ案を apply_game_changes に渡してください。
        - ビルドと試遊は、依頼に含まれるときだけ行ってください。試遊の判定には play_game_scenario の passed と sourcesUnchanged を確認してください。
        - 依頼にない変更はしないでください。できないことは、できないと答えてください。
        """;

    internal static async Task<AiReply> Send(AiRequest Request,Action<AiStep> Report,CancellationToken Token){
        var Info=Prepare(Request,FindProgram(Request.Connection.Service.Runner),ServerArguments(Request));
        using var Child=Process.Start(Info)??throw new IOException(Request.Connection.Service.Title+T(" を起動できません。"," could not be started."," no se pudo iniciar."," 无法启动。","을(를) 시작할 수 없습니다."));
        using var Stopping=Child.KillWith(Token);
        var Errors=Child.StandardError.ReadToEndAsync(CancellationToken.None);
        var Transcript=new AiTranscript(Request.Connection.Service.Runner,Report);
        try{
            await Child.StandardInput.WriteLineAsync($"{Instructions}\n対象のゲームは {Request.Game}。\n{Request.Prompt}".AsMemory(),Token);
            Child.StandardInput.Close();
            while(await Child.StandardOutput.ReadLineAsync(Token) is {} Line){Transcript.Read(Line);}
            await Child.WaitForExitAsync(Token);
        }catch(IOException)when(!Token.IsCancellationRequested&&Child.WaitForExit(2000)){
            // 指示を読む前に終わった。理由は、下で標準エラーから伝える。
        }finally{
            if(!Child.HasExited){
                Child.Kill(true);
                await Child.WaitForExitAsync(CancellationToken.None);
            }
        }
        Token.ThrowIfCancellationRequested();
        var Error=await Errors;
        if(Transcript.Failure is {} Reason){throw new IOException(Hide(Reason,Request.Key));}
        if(Child.ExitCode!=0){throw new IOException(Hide((Transcript.Text+"\n"+Error).Trim(),Request.Key));}
        return new(Transcript.Text,Transcript.Usage);
    }

    /// <summary>相手のエラー文にキーが入っていても、画面と記録には出さない。</summary>
    private static string Hide(string Text,string? Key)=>string.IsNullOrEmpty(Key)?Text:Text.Replace(Key,T("（キー）","(key)","(clave)","（密钥）","(키)"),StringComparison.Ordinal);

    private static string[] ServerArguments(AiRequest Request){
        var (Options,BaseDir)=(Request.Workspace,AppContext.BaseDirectory);
        var Host=Path.Combine(BaseDir,"Studio.Desktop.dll");
        if(!File.Exists(Host)){
            var Config=typeof(AiChat).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyConfigurationAttribute),false).OfType<System.Reflection.AssemblyConfigurationAttribute>().FirstOrDefault()?.Configuration??"Debug";
            Host=Path.Combine(Options.Engine,"Studio.Desktop","bin",Config,"Studio.Desktop.dll");
        }
        if(!File.Exists(Host)){throw new FileNotFoundException(T("MCP サーバー（Studio.Desktop.dll）をビルドしてください。","Build the MCP server (Studio.Desktop.dll).","Compile el servidor MCP (Studio.Desktop.dll).","请构建 MCP 服务器（Studio.Desktop.dll）。","MCP 서버(Studio.Desktop.dll)를 빌드하세요."),Host);}
        var Args=new List<string>{Host,"--mcp","--engine",Options.Engine,"--games",Options.Games};
        if(Options.Assets!=null){Args.AddRange(["--assets",Options.Assets]);}
        if(Request.StudioPipe!=null){Args.AddRange(["--studio-pipe",Request.StudioPipe]);}
        return [..Args];
    }

    internal static ProcessStartInfo Prepare(AiRequest Request,string Program,string[] Server){
        var Info=new ProcessStartInfo(Program){
            WorkingDirectory=Request.Workspace.Games,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
        if(Request.Connection.Service.Runner==AiRunner.Codex){PrepareCodex(Info,Request,Server);}else{PrepareClaude(Info,Request,Server);}
        return Info;
    }

    private static void PrepareCodex(ProcessStartInfo Info,AiRequest Request,string[] Server){
        var (Service,Model,Effort)=(Request.Connection.Service,Request.Connection.Model,Request.Connection.Effort);
        if(Service==AiService.Codex){
            // 利用者の設定のファイルは読ませないので、モデルと深さだけを引き継ぐ。
            if(Model.Length==0){Model=CodexSetting("model");}
            if(Effort.Length==0){Effort=CodexSetting("model_reasoning_effort");}
        }
        Set("mcp_servers."+AiTranscript.ServerName+".command","dotnet");
        Info.ArgumentList.Add("-c");
        Info.ArgumentList.Add($"mcp_servers.{AiTranscript.ServerName}.args={JsonSerializer.Serialize(Server)}");
        // 画面から確認に答える人がいないので、既定のままでは道具の呼び出しが全部断られる。変更は作業コピーに入り、作者が確認する。
        Set("mcp_servers."+AiTranscript.ServerName+".default_tools_approval_mode","approve");
        // 既定では 1 分で打ち切られる。作者の確認やビルドを待つ間に切れないようにする。
        Info.ArgumentList.Add("-c");
        Info.ArgumentList.Add("mcp_servers."+AiTranscript.ServerName+".tool_timeout_sec=3600");
        foreach(var Feature in new[]{"shell_tool","plugins","apps"}){
            Info.ArgumentList.Add("-c");
            Info.ArgumentList.Add($"features.{Feature}=false");
        }
        // 開発者向けの指示のファイルは、ゲームの作者への返事には要らない。
        Info.ArgumentList.Add("-c");
        Info.ArgumentList.Add("project_doc_max_bytes=0");
        if(Effort.Length>0){Set("model_reasoning_effort",Effort);}
        if(Service.KeyVariable!=null){
            Set("model_provider","studio");
            // 「OpenAI」という名前にすると、Codex は送る中身を圧縮する。互換サービスには読めない。
            Set("model_providers.studio.name","AIGameEngine Studio");
            Set("model_providers.studio.base_url",Request.Connection.Root);
            Set("model_providers.studio.env_key",KeyVariable);
            Set("model_providers.studio.wire_api","responses");
            Info.Environment[KeyVariable]=Request.Key;
        }else{
            // キーがあると、ログインではなくキーの料金で動く。
            Info.Environment.Remove("CODEX_API_KEY");
        }
        Info.ArgumentList.Add("exec");
        // 利用者の設定には関係のない MCP サーバーがあり、その起動を待つ間、返事が来ない。
        foreach(var Item in new[]{"--ignore-user-config","--ephemeral","--sandbox","read-only","--json","--skip-git-repo-check"}){Info.ArgumentList.Add(Item);}
        if(Model.Length>0){
            Info.ArgumentList.Add("--model");
            Info.ArgumentList.Add(Model);
        }
        Info.ArgumentList.Add("-");
        void Set(string Name,string Value){
            Info.ArgumentList.Add("-c");
            Info.ArgumentList.Add(Name+"="+JsonSerializer.Serialize(Value));
        }
    }

    private static void PrepareClaude(ProcessStartInfo Info,AiRequest Request,string[] Server){
        var (Service,Model,Effort)=(Request.Connection.Service,Request.Connection.Model,Request.Connection.Effort);
        // ゲームのビルドと試遊は MCP サーバーから始まる。作者のキーを、そこへ渡さない。
        var Secrets=new Dictionary<string,string>{["ANTHROPIC_API_KEY"]="",["ANTHROPIC_AUTH_TOKEN"]=""};
        var Servers=new Dictionary<string,object>{[AiTranscript.ServerName]=new{command="dotnet",args=Server,env=Secrets,alwaysLoad=true}};
        foreach(var Item in new[]{"-p","--output-format","stream-json","--verbose","--mcp-config",JsonSerializer.Serialize(new{mcpServers=Servers}),"--strict-mcp-config",
            "--tools","","--allowedTools","mcp__"+AiTranscript.ServerName,"--setting-sources","","--no-session-persistence"}){Info.ArgumentList.Add(Item);}
        if(Model.Length>0){
            Info.ArgumentList.Add("--model");
            Info.ArgumentList.Add(Model);
        }
        if(Effort.Length>0&&Service.HasEffort){
            Info.ArgumentList.Add("--effort");
            Info.ArgumentList.Add(Effort);
        }
        Info.Environment.Remove("ANTHROPIC_API_KEY");
        Info.Environment.Remove("ANTHROPIC_AUTH_TOKEN");
        Info.Environment.Remove("ANTHROPIC_BASE_URL");
        if(Service!=AiService.Claude){
            // Claude Code は、渡した値より保存済みのログインを優先する。そのままでは、作者のログインの印をほかの接続先へ送る。
            // ログインのない設定のフォルダーを使わせ、ログインに関わる環境変数も渡さない。
            foreach(var Name in Info.Environment.Keys.Where(static Name=>Name.StartsWith("CLAUDE",StringComparison.OrdinalIgnoreCase)||Name.StartsWith("ANTHROPIC",StringComparison.OrdinalIgnoreCase)).ToArray()){Info.Environment.Remove(Name);}
            Info.Environment["CLAUDE_CONFIG_DIR"]=Path.Combine(Request.Workspace.Games,".claude-empty");
        }
        if(Service==AiService.Anthropic){Info.Environment["ANTHROPIC_API_KEY"]=Request.Key;}
        if(Service==AiService.LmStudio){
            Info.Environment["ANTHROPIC_BASE_URL"]=Request.Connection.Root;
            Info.Environment["ANTHROPIC_AUTH_TOKEN"]="lmstudio";
            Info.Environment["CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC"]="1";
            foreach(var Name in new[]{"ANTHROPIC_DEFAULT_OPUS_MODEL","ANTHROPIC_DEFAULT_SONNET_MODEL","ANTHROPIC_DEFAULT_HAIKU_MODEL"}){Info.Environment[Name]=Model;}
        }
    }

    private static string CodexHome=>Environment.GetEnvironmentVariable("CODEX_HOME") is {Length:>0} Home?Home
        :Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");

    private static string CodexSetting(string Name){
        var FileName=Path.Combine(CodexHome,"config.toml");
        return File.Exists(FileName)?TopSetting(File.ReadLines(FileName),Name):"";
    }

    /// <summary>TOML の、最初の見出しより前にある文字の設定。</summary>
    internal static string TopSetting(IEnumerable<string> Lines,string Name){
        foreach(var Line in Lines.TakeWhile(static Line=>!Line.TrimStart().StartsWith('['))){
            var Parts=Line.Split('=',2);
            if(Parts.Length==2&&Parts[0].Trim()==Name&&Parts[1].Split('"') is [_,var Value,..]){return Value;}
        }
        return "";
    }

    /// <summary>選べるモデル。名前を読めない接続先では、空を返す。</summary>
    internal static async Task<(string Id,string Title,string[] Efforts)[]> Models(AiConnection Connection,string? Key,CancellationToken Token){
        string[] Efforts=["low","medium","high","xhigh","max"];
        if(Connection.Service.Runner==AiRunner.Claude&&Connection.Service!=AiService.LmStudio){
            return [("fable","Fable",Efforts),("opus","Opus",Efforts),("sonnet","Sonnet",Efforts),("haiku","Haiku",Efforts)];
        }
        if(Connection.Service==AiService.Codex){
            var Saved=Path.Combine(CodexHome,"models_cache.json");
            return File.Exists(Saved)?CodexModels(await File.ReadAllTextAsync(Saved,Token)):[];
        }
        using var Client=new HttpClient{Timeout=TimeSpan.FromSeconds(10)};
        if(Key!=null){Client.DefaultRequestHeaders.Authorization=new("Bearer",Key);}
        var Address=Connection.Service==AiService.LmStudio?Connection.Root+"/v1/models":Connection.Root+"/models";
        using var Reply=JsonDocument.Parse(await Client.GetStringAsync(Address,Token));
        return [..Reply.RootElement.GetProperty("data").EnumerateArray().Select(static Item=>Item.GetProperty("id").GetString()!)
            .Where(Id=>Connection.Service==AiService.LmStudio?!Id.Contains("embed",StringComparison.OrdinalIgnoreCase):Id.StartsWith("gpt-",StringComparison.Ordinal))
            .OrderDescending(StringComparer.Ordinal).Select(Id=>(Id,Id,Connection.Service.HasEffort?Efforts:[]))];
    }

    internal static (string Id,string Title,string[] Efforts)[] CodexModels(string Json){
        using var Saved=JsonDocument.Parse(Json);
        return [..Saved.RootElement.GetProperty("models").EnumerateArray()
            .Where(static Item=>Item.GetProperty("visibility").GetString()=="list")
            .Select(static Item=>(Item.GetProperty("slug").GetString()!,Item.GetProperty("display_name").GetString()!,
                Item.GetProperty("supported_reasoning_levels").EnumerateArray().Select(static Level=>Level.GetProperty("effort").GetString()!).ToArray()))];
    }

    private static string FindProgram(AiRunner Runner){
        var (Name,Places,Title)=Runner==AiRunner.Codex
            ?("codex",new[]{Path.Combine(".codex","plugins",".plugin-appserver"),Path.Combine(".codex",".sandbox-bin")},"Codex CLI")
            :("claude",new[]{Path.Combine(".local","bin")},"Claude Code");
        if(OperatingSystem.IsWindows()){Name+=".exe";}
        var Profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var Folders=(Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator,StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
            .Concat(Places.Select(Place=>Path.Combine(Profile,Place)));
        return Folders.Select(Folder=>Path.Combine(Folder,Name)).FirstOrDefault(File.Exists)
            ??throw new FileNotFoundException(T($"{Title}（{Name}）が見つかりません。この接続先を使うには、{Title} を入れてください。",$"{Title} ({Name}) was not found. To use this connection, install {Title}.",$"No se encontró {Title} ({Name}). Para usar esta conexión, instale {Title}.",$"找不到 {Title}（{Name}）。要使用此连接，请安装 {Title}。",$"{Title}({Name})을(를) 찾을 수 없습니다. 이 연결을 쓰려면 {Title}을(를) 설치하세요."));
    }
}
