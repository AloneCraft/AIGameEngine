using System.Text.Json;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

internal sealed class TopDownScoreReviewProbe(WorkspaceOptions Options,string Evidence):Application {
    private const string Game="TopDown Pickup";
    private const string Level="Scenes/Lvl_TopDown.json";
    private const string Component="TopDown_Pickup.Pickup";
    private const string Prompt="Gold Pickup の取得点を 25 から 40 に変更して。";
    private Window? Window;

    internal static void RunCodexFixture(string[] Args){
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
        var Gold=SceneEditing.Outline(Starting).Single(Node=>Node.Name=="Gold Pickup");
        SceneEditing.SetMember(Workspace,Game,Level,Starting.Revision,Gold.Id,Component,"Points",JsonSerializer.SerializeToElement(40));
        Console.WriteLine(JsonSerializer.Serialize(new{type="item.completed",item=new{type="agent_message",text="Gold Pickup の取得点を 40 にする変更を提案しました。"}}));
    }

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options,Game);
        this.Window=new Window{Content=Page};
        Page.Loaded+=async (_,_)=>{
            try{await this.Check(Page);}
            catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}
            finally{Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }

    private async Task Check(StudioPage Page){
        T Find<T>(string Name) where T:FrameworkElement=>(T)Page.FindName(Name);
        void Click(string Name)=>((IInvokeProvider)new ButtonAutomationPeer(Find<Button>(Name))).Invoke();
        var Workspace=Options.Open();
        var Original=Workspace.Read(Game,Level);
        var Gold=SceneEditing.Outline(Original).Single(Node=>Node.Name=="Gold Pickup");
        var ReviewLayer=Find<Grid>("ReviewLayer");
        Find<CheckBox>("Audio").IsChecked=false;
        using var Timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        Directory.CreateDirectory(Evidence);

        var Fixture=Path.Combine(AppContext.BaseDirectory,"StudioDesktopProbe.exe");
        if(!File.Exists(Fixture)){throw new FileNotFoundException("検証用の応答プロセスが見つかりません。",Fixture);}
        Environment.SetEnvironmentVariable("AIGE_CODEX_EXECUTABLE",Fixture);
        Environment.SetEnvironmentVariable("AIGE_TEST_TOPDOWN_SCORE_CHAT","1");
        ((IToggleProvider)new ToggleButtonAutomationPeer(Find<ToggleButton>("ChatTab"))).Toggle();
        Find<TextBox>("Prompt").Text=Prompt;
        Click("SendPromptButton");
        await WaitUntil(()=>ReviewLayer.Visibility==Visibility.Visible);
        CheckDiff("25 → 40");
        CheckSaved(Original.Text);
        Click("ApplyReviewButton");
        await WaitUntil(()=>Points()==40);
        SaveEvidence("ai-applied",40);
        Click("UndoAiButton");
        await WaitUntil(()=>Workspace.Read(Game,Level).Text==Original.Text);
        CheckSaved(Original.Text);
        Console.WriteLine("AI review: 25 -> 40 -> 25");

        var Assembly=Path.Combine(AppContext.BaseDirectory,"Mcp.dll");
        await using var Client=await McpClient.CreateAsync(new StdioClientTransport(new(){
            Name="aigameengine-score-review",Command="dotnet",Arguments=[Assembly,"--engine",Options.Engine,"--games",Options.Games]
        }),cancellationToken:Timeout.Token);
        var Scene=await Call("studio_inspect_scene",new(){["name"]=Game});
        var Revision=Scene.GetProperty("revision").GetString();
        var Arguments=new Dictionary<string,object?>{
            ["name"]=Game,["revision"]=Revision,
            ["edits"]=new[]{new SceneEditOperation("set_member",Id:Gold.Id,Component:Component,Member:"Points"){
                Value=JsonSerializer.SerializeToElement(35)
            }}
        };
        var Unchanged=await Call("studio_propose_scene",Arguments);
        if(Unchanged.GetProperty("revision").GetString()!=Revision){throw new IOException("MCP の提案が承認前に適用されました。");}
        CheckDiff("25 → 35");
        CheckSaved(Original.Text);
        Click("RejectReviewButton");
        await WaitUntil(()=>ReviewLayer.Visibility==Visibility.Collapsed);
        CheckSaved(Original.Text);

        await Call("studio_propose_scene",Arguments);
        CheckDiff("25 → 35");
        Click("ApplyReviewButton");
        await WaitUntil(()=>Find<Button>("UndoMcpButton").IsEnabled);
        CheckSaved(Original.Text);
        Click("SaveButton");
        await WaitUntil(()=>Points()==35);
        SaveEvidence("mcp-applied",35);
        var BeforeUndo=await Call("studio_inspect_scene",new(){["name"]=Game});
        Click("UndoMcpButton");
        await WaitUntil(()=>!Find<Button>("UndoMcpButton").IsEnabled);
        var AfterUndo=await Call("studio_inspect_scene",new(){["name"]=Game});
        if(BeforeUndo.GetProperty("revision").GetString()==AfterUndo.GetProperty("revision").GetString()){
            throw new IOException("MCP の取り消しが下書きを変更しませんでした。");
        }
        Click("SaveButton");
        await WaitUntil(()=>Workspace.Read(Game,Level).Text.ReplaceLineEndings("\n")==Original.Text.ReplaceLineEndings("\n"));
        SaveEvidence("restored",25);
        Console.WriteLine("MCP review: reject, then 25 -> 35 -> 25");

        int Points()=>SceneEditing.Inspect(Workspace.Read(Game,Level),Gold.Id)["components"]!.AsArray()
            .Single(Node=>(string?)Node?["type"]==Component)!["members"]!["Points"]!.GetValue<int>();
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
        async Task WaitUntil(Func<bool> Ready){
            var End=DateTime.UtcNow.AddSeconds(8);
            while(!Ready()){
                if(DateTime.UtcNow>=End){throw new TimeoutException(Find<TextBlock>("Status").Text);}
                await Task.Delay(50,Timeout.Token);
            }
        }
        async Task<JsonElement> Call(string Name,Dictionary<string,object?> Params){
            var Result=await Client.CallToolAsync(Name,Params,cancellationToken:Timeout.Token);
            var Text=Result.Content.OfType<TextContentBlock>().Single().Text;
            if(Result.IsError==true){throw new InvalidOperationException(Text);}
            using var Json=JsonDocument.Parse(Text);
            return Json.RootElement.Clone();
        }
    }
}
