using System.Text.Json;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
namespace AIGameEngine.Studio.Probe;
internal sealed class TopDownScoreReviewProbe(WorkspaceOptions Options,string Evidence):Application{
    private static bool Course=>Environment.GetEnvironmentVariable("AIGE_TEST_FIRSTPERSON_COURSE_CHAT")=="1";
    private static string Game{
        get{
            if(Course){
                return"FirstPerson Course";
            }else{
                return"TopDown Pickup";
            }
        }
    }
    private static string Level{
        get{
            if(Course){
                return"Scenes/Lvl_FirstPerson.json";
            }else{
                return"Scenes/Lvl_TopDown.json";
            }
        }
    }
    private static string Subject{
        get{
            if(Course){
                return"Checkpoint Course";
            }else{
                return"Gold Pickup";
            }
        }
    }
    private static string Member{
        get{
            if(Course){
                return"RequiredCount";
            }else{
                return"Points";
            }
        }
    }
    private static int Initial{
        get{
            if(Course){
                return 2;
            }else{
                return 25;
            }
        }
    }
    private static int AiValue{
        get{
            if(Course){
                return 1;
            }else{
                return 40;
            }
        }
    }
    private static int McpValue{
        get{
            if(Course){
                return 1;
            }else{
                return 35;
            }
        }
    }
    private static string Prompt{
        get{
            if(Course){
                return"出口に必要なチェックポイント数を 2 から 1 に変更して。";
            }else{
                return"Gold Pickup の取得点を 25 から 40 に変更して。";
            }
        }
    }
    private static(string Id,string Type)Target(Document Scene){
        var Node=SceneEditing.Outline(Scene).Single(Entry=>Entry.Name==Subject);
        var Type=SceneEditing.Inspect(Scene,Node.Id)["components"]!.AsArray().Single(Item=>Item?["members"]?[Member]!=null)!["type"]!.GetValue<string>();
        return(Node.Id,Type);
    }
    private Window?Window;
    internal static void RunCodexFixture(string[]Args){
        Console.InputEncoding=System.Text.Encoding.UTF8;
        const string Prefix="mcp_servers.aigameengine.args=";
        var Configuration=Args.Single(Arg=>Arg.StartsWith(Prefix,StringComparison.Ordinal))[Prefix.Length..];
        var Stage=WorkspaceOptions.Parse(JsonSerializer.Deserialize<string[]>(Configuration)!);
        if(!Path.GetFileName(Stage.Games).StartsWith(".ai-review-",StringComparison.Ordinal)
            ||!Console.In.ReadToEnd().Contains(Prompt,StringComparison.Ordinal)){
            throw new InvalidOperationException("検証用のチャット提案を受け取っていません。");
        }
        var Workspace=Stage.Open();
        var Starting=Workspace.Read(Game,Level);
        var TargetMember=Target(Starting);
        SceneEditing.SetMember(Workspace,Game,Level,Starting.Revision,TargetMember.Id,TargetMember.Type,Member,JsonSerializer.SerializeToElement(AiValue));
        Console.WriteLine(JsonSerializer.Serialize(new{type="item.completed",item=new{type="agent_message",text=$"{Subject} の {Member} を {AiValue} に変更する提案です。"}}));
    }
    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options,Game);
        this.Window=new Window{Content=Page};
        Page.Loaded+=async(_,_)=>{
            try{await this.Check(Page);}catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}finally{Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }
    private async Task Check(StudioPage Page){
        T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
        void Click(string Name)=>((IInvokeProvider)new ButtonAutomationPeer(Find<Button>(Name))).Invoke();
        var Workspace=Options.Open();
        var Original=Workspace.Read(Game,Level);
        var TargetMember=Target(Original);
        var ReviewLayer=Find<Grid>("ReviewLayer");
        Find<CheckBox>("Audio").IsChecked=false;
        var LiveChat=Course&&Environment.GetEnvironmentVariable("AIGE_TEST_LIVE_COURSE_CHAT")=="1";
        long 選んだ値;
        if(LiveChat){
            選んだ値=10;
        }else{
            選んだ値=2;
        }
        using var Timeout=new CancellationTokenSource(TimeSpan.FromMinutes(選んだ値));
        Directory.CreateDirectory(Evidence);
        var Fixture=Path.Combine(AppContext.BaseDirectory,"AIGameEngine.Studio.Probe.exe");
        if(!File.Exists(Fixture)){throw new FileNotFoundException("検証用の応答プロセスが見つかりません。",Fixture);}
        if(!LiveChat){Environment.SetEnvironmentVariable("AIGE_CODEX_EXECUTABLE",Fixture);}
        Environment.SetEnvironmentVariable("AIGE_TEST_TOPDOWN_SCORE_CHAT","1");
        ((IToggleProvider)new ToggleButtonAutomationPeer(Find<ToggleButton>("ChatTab"))).Toggle();
        var 送る依頼=Prompt;
        if(LiveChat){
            送る依頼="出口の必要数を2から1にする変更を提案して";
        }
        Find<TextBox>("Prompt").Text=送る依頼;
        Click("SendPromptButton");
        int 選んだ値2;
        if(LiveChat){
            選んだ値2=480;
        }else{
            選んだ値2=8;
        }
        await WaitUntil(()=>ReviewLayer.Visibility==Visibility.Visible,選んだ値2);
        if(LiveChat){
            Console.WriteLine("Codex CLI の実応答を Studio のレビューに表示しました。");
            Environment.SetEnvironmentVariable("AIGE_CODEX_EXECUTABLE",Fixture);
        }
        CheckDiff($"{Initial} → {AiValue}");
        CheckSaved(Original.Text);
        Click("ApplyReviewButton");
        await WaitUntil(()=>Points()==AiValue);
        SaveEvidence("ai-applied",AiValue);
        Click("UndoAiButton");
        await WaitUntil(()=>Workspace.Read(Game,Level).Text==Original.Text);
        CheckSaved(Original.Text);
        Console.WriteLine($"AI review: {Initial} -> {AiValue} -> {Initial}");
        var Assembly=Path.Combine(AppContext.BaseDirectory,"AIGameEngine.Mcp.dll");
        if(!File.Exists(Assembly)){
            var Configuration=typeof(TopDownScoreReviewProbe).Assembly.GetCustomAttributes(false)
                .OfType<System.Reflection.AssemblyConfigurationAttribute>().Single().Configuration;
            Assembly=Path.Combine(Options.Engine,"AIGameEngine.Mcp","bin",Configuration,"net10.0","AIGameEngine.Mcp.dll");
        }
        if(!File.Exists(Assembly)){throw new FileNotFoundException("MCP サーバーをビルドしてください。",Assembly);}
        await using var Client=await McpClient.CreateAsync(new StdioClientTransport(new(){
            Name="aigameengine-score-review",Command="dotnet",Arguments=[Assembly,"--engine",Options.Engine,"--games",Options.Games]
        }),cancellationToken:Timeout.Token);
        var Scene=await Call("studio_inspect_scene",new(){["name"]=Game});
        var Revision=Scene.GetProperty("revision").GetString();
        var Arguments=new Dictionary<string,object?>{
            ["name"]=Game,["revision"]=Revision,
            ["edits"]=new[]{new SceneEditOperation("set_member",Id:TargetMember.Id,Component:TargetMember.Type,Member:Member){
                Value=JsonSerializer.SerializeToElement(McpValue)
            }}
        };
        var Unchanged=await Call("studio_propose_scene",Arguments);
        if(Unchanged.GetProperty("revision").GetString()!=Revision){throw new IOException("MCP の提案が承認前に適用されました。");}
        CheckDiff($"{Initial} → {McpValue}");
        CheckSaved(Original.Text);
        Click("RejectReviewButton");
        await WaitUntil(()=>ReviewLayer.Visibility==Visibility.Collapsed);
        CheckSaved(Original.Text);
        await Call("studio_propose_scene",Arguments);
        CheckDiff($"{Initial} → {McpValue}");
        Click("ApplyReviewButton");
        await WaitUntil(()=>Find<Button>("UndoMcpButton").IsEnabled);
        CheckSaved(Original.Text);
        Click("SaveButton");
        await WaitUntil(()=>Points()==McpValue);
        SaveEvidence("mcp-applied",McpValue);
        var BeforeUndo=await Call("studio_inspect_scene",new(){["name"]=Game});
        Click("UndoMcpButton");
        await WaitUntil(()=>!Find<Button>("UndoMcpButton").IsEnabled);
        var AfterUndo=await Call("studio_inspect_scene",new(){["name"]=Game});
        if(BeforeUndo.GetProperty("revision").GetString()==AfterUndo.GetProperty("revision").GetString()){
            throw new IOException("MCP の取り消しが下書きを変更しませんでした。");
        }
        Click("SaveButton");
        await WaitUntil(()=>Workspace.Read(Game,Level).Text.ReplaceLineEndings("\n")==Original.Text.ReplaceLineEndings("\n"));
        SaveEvidence("restored",Initial);
        Console.WriteLine($"MCP review: reject, then {Initial} -> {McpValue} -> {Initial}");
        if(Course){
            var Baseline=Workspace.Read(Game,Level);
            Arguments["revision"]=(await Call("studio_inspect_scene",new(){["name"]=Game})).GetProperty("revision").GetString();
            await Call("studio_propose_scene",Arguments);
            CheckDiff($"{Initial} → {McpValue}");
            ChangeOnDisk(Baseline);
            Click("ApplyReviewButton");
            await WaitUntil(()=>Find<TextBlock>("Status").Text.Contains("変更され",StringComparison.Ordinal));
            if(Find<Button>("UndoMcpButton").IsEnabled||Points()!=3){throw new InvalidDataException("MCP の競合が保持されません。");}
            var Conflict=Find<TextBlock>("Status").Text;
            Console.WriteLine("MCP conflict: "+Conflict);
            if(!Conflict.Contains(Level,StringComparison.Ordinal)||!Conflict.Contains("再読込",StringComparison.Ordinal)){
                throw new InvalidDataException("競合したシーンと再読込の操作が画面に表示されません。");
            }
            ReloadFromSettings();
            Arguments["revision"]=(await Call("studio_inspect_scene",new(){["name"]=Game})).GetProperty("revision").GetString();
            await Call("studio_propose_scene",Arguments);
            CheckDiff($"3 → {McpValue}");
            Click("ApplyReviewButton");
            await WaitUntil(()=>Find<Button>("UndoMcpButton").IsEnabled);
            if(Points()!=3){throw new InvalidDataException("再提案が明示保存前に書き込まれました。");}
            Click("SaveButton");
            await WaitUntil(()=>Points()==McpValue);
            var Expected=SceneEditing.ApplyBatch(Baseline,[new SceneEditOperation("set_member",Id:TargetMember.Id,
                Component:TargetMember.Type,Member:Member){Value=JsonSerializer.SerializeToElement(McpValue)}]);
            if(!System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(Expected),
                System.Text.Json.Nodes.JsonNode.Parse(Workspace.Read(Game,Level).Text))){
                throw new InvalidDataException("再提案で出口の必要数以外にも差分が発生しました。");
            }
            SaveEvidence("recovered",McpValue);
            Click("UndoMcpButton");
            await WaitUntil(()=>!Find<Button>("UndoMcpButton").IsEnabled);
            Click("SaveButton");
            await WaitUntil(()=>Points()==3);
            Console.WriteLine("MCP conflict recovery: reload -> review 3 to 1 -> save 1 -> undo and save 3");
            Workspace.Save(Game,Level,Baseline.Text,Workspace.Read(Game,Level).Revision);
            ReloadFromSettings();
            Find<TextBox>("Prompt").Text=Prompt;
            Click("SendPromptButton");
            await WaitUntil(()=>ReviewLayer.Visibility==Visibility.Visible);
            CheckDiff($"{Initial} → {AiValue}");
            ChangeOnDisk(Workspace.Read(Game,Level));
            Click("ApplyReviewButton");
            await WaitUntil(()=>ReviewLayer.Visibility==Visibility.Collapsed&&Page.IsEnabled);
            if(Points()!=3||Find<Button>("UndoAiButton").IsEnabled){throw new InvalidDataException("チャットの競合が保持されません。");}
            Workspace.Save(Game,Level,Baseline.Text,Workspace.Read(Game,Level).Revision);
            Console.WriteLine("AI・MCP ともに、確認中に外部で保存された値 3 を保持しました。");
        }
        void ReloadFromSettings(){
            Click("StudioSettingsButton");
            var Panel=(StackPanel)Find<ScrollViewer>("SettingsScroll").Content;
            var Reload=Panel.Children.OfType<Button>().Single(Button=>Equals(Button.Content,"再読込"));
            ((IInvokeProvider)new ButtonAutomationPeer(Reload)).Invoke();
        }
        void ChangeOnDisk(Document Before)=>SceneEditing.SetMember(Workspace,Game,Level,Before.Revision,TargetMember.Id,
            TargetMember.Type,Member,JsonSerializer.SerializeToElement(3));
        int Points()=>SceneEditing.Inspect(Workspace.Read(Game,Level),TargetMember.Id)["components"]!.AsArray()
            .Single(Node=>(string?)Node?["type"]==TargetMember.Type)!["members"]![Member]!.GetValue<int>();
        void CheckSaved(string Text){
            if(Workspace.Read(Game,Level).Text!=Text){throw new IOException("元のシーンが予期せず変わりました。");}
        }
        void CheckDiff(string Expected){
            var Body=(StackPanel)Find<Border>("ReviewContent").Child;
            if(ReviewLayer.Visibility!=Visibility.Visible||!Body.Children.OfType<TextBox>().Single().Text.Contains(Expected,StringComparison.Ordinal)){
                throw new InvalidDataException("取得点の差分が表示されません。");
            }
        }
        void SaveEvidence(string Name,int Expected){
            if(Points()!=Expected){throw new InvalidDataException("保存した取得点が一致しません。");}
            File.WriteAllText(Path.Combine(Evidence,Name+".scene.json"),Workspace.Read(Game,Level).Text);
        }
        async Task WaitUntil(Func<bool>Ready,int Seconds=8){
            var End=DateTime.UtcNow.AddSeconds(Seconds);
            while(!Ready()){
                if(DateTime.UtcNow>=End){throw new TimeoutException(Find<TextBlock>("Status").Text);}
                await Task.Delay(50,Timeout.Token);
            }
        }
        async Task<JsonElement>Call(string Name,Dictionary<string,object?>Params){
            var Result=await Client.CallToolAsync(Name,Params,cancellationToken:Timeout.Token);
            var Text=Result.Content.OfType<TextContentBlock>().Single().Text;
            if(Result.IsError==true){throw new InvalidOperationException(Text);}
            using var Json=JsonDocument.Parse(Text);
            return Json.RootElement.Clone();
        }
    }
}
