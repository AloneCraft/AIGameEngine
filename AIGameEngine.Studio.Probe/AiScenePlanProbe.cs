using System.Text;
using System.Text.Json;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
namespace AIGameEngine.Studio.Probe;
internal sealed class AiScenePlanProbe(WorkspaceOptions Options,bool Play=false,bool Design=false):Application{
    private const string Game="AI Scene Plan";
    private const string PartPath="Parts/DoorCourse.part.json";
    private const string Marker="AI Probe Marker";
    private const string Prompt="保存済みの部品 Switch and door を R=0、U=0、F=6 に1つ配置し、"+
        "R=2、U=1、F=4 に AI Probe Marker という1m四方の箱を1つ置いてください。";
    private const string PlayPrompt="R=9、U=0、F=-7.5 に新しいスイッチ・扉・出口を配置し、"+
        "スイッチは範囲に入ると開く設定にしてください。出口とスイッチはその扉に接続し、"+
        "R=13、U=1、F=4 に AI Probe Marker という1m四方の箱を置いてください。";
    private const string DesignPrompt="2人で、1分程度の見下ろしパズルを作ります。幅優先で確かめる前に、"+
        "出口条件について確認質問を一つだけしてください。";
    private const string DesignAnswer="出口は扉を1枚開ければ到達でクリアです。確定した1分の制約を含め、"+
        "幅優先の設計、2人の担当と最初のプレイテストを日本語で300文字以内にまとめてください。";
    private Window?Window;
    internal static void RunCodexFixture(){
        Console.InputEncoding=Encoding.UTF8;
        var Request=Console.In.ReadToEnd();
        var Json=Request[(Request.LastIndexOf('\n')+1)..];
        using var Context=JsonDocument.Parse(Json);
        var Instruction=Context.RootElement.GetProperty("request").GetString();
        if(Context.RootElement.TryGetProperty("history",out var History)){
            string Answer;
            if(Instruction==DesignPrompt&&History.GetArrayLength()==0){
                Answer="出口に到達する前に、どの条件を満たす必要がありますか？";
            }else if(Instruction==DesignAnswer&&History.GetArrayLength()==1&&
                History[0].GetProperty("Request").GetString()==DesignPrompt&&
                History[0].GetProperty("Answer").GetString()?.Contains("出口",StringComparison.Ordinal)==true){
                Answer="1分で、扉を1枚開いて出口へ着く。最初の担当は導線と配置、もう一人は扉の判定と検証。開始地点から出口までを一巡する。";
            }else{throw new InvalidDataException("前の回答が次の企画相談に渡されませんでした。");}
            Console.WriteLine(JsonSerializer.Serialize(new{type="item.completed",item=new{type="agent_message",text=Answer}}));
            return;
        }
        if(Instruction!=PlayPrompt&&(Instruction!=Prompt||
            !Context.RootElement.GetProperty("assets").EnumerateArray().Any(Asset=>
                Asset.GetProperty("Path").GetString()==PartPath&&Asset.GetProperty("Kind").GetString()=="scene_part"))){
            throw new InvalidDataException("CLI に指示とシーン部品の一覧が渡されませんでした。");
        }
        string Plan;
        if(Instruction==PlayPrompt){
            Plan="""
            {"message":"扉のコースと入口の目印を置きます。","operations":[
              {"op":"create_entity","name":"AI Probe Marker","ref":"marker","position":[13,1,4],"size":[1,1,1]},
              {"op":"create_door_course","ref":"course","position":[9,0,-7.5]},
              {"op":"set_door_property","entity":"@course.switch","member":"Activation","value":"Enter"}
            ]}
            """;
        }else{
            Plan="""
            {"message":"扉のコースと入口の目印を置きます。","operations":[
              {"op":"create_entity","name":"AI Probe Marker","ref":"marker","position":[2,1,4],"size":[1,1,1]},
              {"op":"place_scene_part","asset":"Parts/DoorCourse.part.json","ref":"course","position":[0,0,6]}
            ]}
            """;
        }
        Console.WriteLine(JsonSerializer.Serialize(new{type="item.completed",item=new{type="agent_message",text=Plan}}));
    }
    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Workspace=Options.Open();
        string Template;
        if(Play){
            Template="ThirdPerson";
        }else{
            Template="TopDown";
        }
        var Path=Workspace.TemplateStartupScene(Template);
        Workspace.Create(Game,Template);
        var Original=Workspace.Read(Game,Path);
        if(!Play){
            var Source=SceneEditing.AddSwitchCourse(Original,0,0,0);
            var Part=SceneEditing.CapturePart(Original with{Text=Source.Text},Source.Id);
            Workspace.Save(Game,PartPath,Part,"new");
        }
        var Page=new StudioPage(Options,Game);
        this.Window=new Window{Content=Page};
        Page.Loaded+=async(_,_)=>{
            try{
                if(Design){await this.CheckDesign(Page,Workspace,Original);}else{await this.Check(Page,Workspace,Original);}
            }catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}finally{Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }
    private async Task Check(StudioPage Page,GameWorkspace Workspace,Document Original){
        T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
        static void Invoke(Button Button)=>((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
        void Click(string Name)=>Invoke(Find<Button>(Name));
        var ReviewLayer=Find<Grid>("ReviewLayer");
        var Code=Find<TextBox>("Code");
        var Status=Find<TextBlock>("Status");
        string Draft()=>Code.Text.ReplaceLineEndings("\n");
        var Baseline=Original.Text.ReplaceLineEndings("\n");
        var Live=this.ConfigureCli();
        long 選んだ値;
        if(Live){
            選んだ値=260;
        }else{
            選んだ値=25;
        }
        using var Deadline=new CancellationTokenSource(TimeSpan.FromSeconds(選んだ値));
        Find<CheckBox>("Audio").IsChecked=false;
        ((IToggleProvider)new ToggleButtonAutomationPeer(Find<ToggleButton>("ChatTab"))).Toggle();
        await Wait(()=>Draft()==Baseline&&Find<Grid>("ChatDock").Visibility==Visibility.Visible);
        async Task Propose(){
            string 選んだ値3;
            if(Play){
                選んだ値3=PlayPrompt;
            }else{
                選んだ値3=Prompt;
            }
            Find<TextBox>("Prompt").Text=選んだ値3;
            Click("ProposeAiSceneButton");
            await Wait(()=>ReviewLayer.Visibility==Visibility.Visible);
            var Summary=(TextBox)Find<Border>("ReviewContent").Child;
            string 選んだ値4;
            if(Play){
                選んだ値4="Activation";
            }else{
                選んだ値4=PartPath;
            }
            if(!Summary.Text.Contains(Marker,StringComparison.Ordinal)||
                !Summary.Text.Contains(選んだ値4,StringComparison.Ordinal)||Draft()!=Baseline||
                Workspace.Read(Game,Original.Path).Revision!=Original.Revision){
                throw new InvalidDataException("レビューに実際の操作が表示されていないか、承認前にシーンが変わりました。");
            }
        }
        await Propose();
        Click("RejectReviewButton");
        await Wait(()=>ReviewLayer.Visibility==Visibility.Collapsed&&Find<Button>("ProposeAiSceneButton").IsEnabled);
        if(Draft()!=Baseline){throw new InvalidDataException("却下した変更が適用されました。");}
        await Propose();
        Click("ApplyReviewButton");
        await Wait(()=>ReviewLayer.Visibility==Visibility.Collapsed&&Find<Button>("UndoSceneButton").IsEnabled);
        var Applied=Draft();
        Verify(Original with{Text=Applied});
        if(Find<FrameworkElement>("ViewportDock").Visibility!=Visibility.Visible||
            !Find<ListView>("Nodes").Items.OfType<Grid>().Any(Row=>Row.Tag is SceneEntry Entry&&Entry.Name==Marker)){
            throw new InvalidDataException("適用後の目印が通常のレベル編集画面に表示されません。");
        }
        if(Workspace.Read(Game,Original.Path).Revision!=Original.Revision){
            throw new InvalidDataException("プラン適用時にディスク上のシーンが変わりました。");
        }
        Click("UndoSceneButton");
        await Wait(()=>Draft()==Baseline&&Find<Button>("RedoSceneButton").IsEnabled);
        if(Find<Button>("UndoSceneButton").IsEnabled){throw new InvalidDataException("AI プランが複数の履歴に分割されています。");}
        Click("RedoSceneButton");
        await Wait(()=>Draft()==Applied);
        Verify(Original with{Text=Draft()});
        Click("SaveButton");
        await Wait(()=>Workspace.Read(Game,Original.Path).Text.ReplaceLineEndings("\n")==Applied);
        Click("StudioSettingsButton");
        var Settings=(StackPanel)Find<ScrollViewer>("SettingsScroll").Content;
        Invoke(Settings.Children.OfType<Button>().Single(Button=>Equals(Button.Content,"再読込")));
        await Wait(()=>Status.Text=="再読込しました");
        Verify(Original with{Text=Draft()});
        string 選んだ値2;
        if(Live){
            選んだ値2="official CLI";
        }else{
            選んだ値2="CLI fixture";
        }
        Console.WriteLine($"PASS Studio ({選んだ値2}): review, rejection, apply, Undo, Redo, save and reload.");
        if(Play){
            using var GameplayDeadline=new CancellationTokenSource(TimeSpan.FromMinutes(5));
            var Result=await Playtest.Run(Workspace,Game,56,"D@5-49",GameplayDeadline.Token);
            var Focus=Result.Report.GetProperty("focusPositions").EnumerateArray()
                .Where(Point=>Point.ValueKind==JsonValueKind.Array).ToArray();
            if(!Result.Report.GetProperty("isWarp").GetBoolean()||Focus.Length==0||
                !Focus.Any(Point=>Point[2].GetDouble()<-8.5)||
                !Focus.Any(Point=>Math.Abs(Point[0].GetDouble()-9)<.5&&Point[2].GetDouble()>-5.5)){
                throw new InvalidDataException("プレイヤーが扉を通過しませんでした。 "+Result.Screenshot);
            }
            Console.WriteLine($"PASS WARP: scripted player movement crossed the AI-authored door. {Result.Screenshot}");
        }
        async Task Wait(Func<bool>Condition){
            while(!Condition()){
                if(Deadline.IsCancellationRequested){throw new TimeoutException(Status.Text);}
                await Task.Delay(25);
            }
        }
    }
    private async Task CheckDesign(StudioPage Page,GameWorkspace Workspace,Document Original){
        T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
        var Live=this.ConfigureCli();
        Find<CheckBox>("Audio").IsChecked=false;
        ((IToggleProvider)new ToggleButtonAutomationPeer(Find<ToggleButton>("ChatTab"))).Toggle();
        var PromptBox=Find<TextBox>("Prompt");
        var History=Find<TextBox>("History");
        var Button=Find<Button>("DiscussAiDesignButton");
        long 選んだ値3;
        if(Live){
            選んだ値3=260;
        }else{
            選んだ値3=25;
        }
        using var Deadline=new CancellationTokenSource(TimeSpan.FromSeconds(選んだ値3));
        var Before=Find<TextBox>("Code").Text;
        var First=await Send(DesignPrompt);
        var Second=await Send(DesignAnswer);
        if(!First.Contains("出口",StringComparison.Ordinal)||First.Contains("2人とも",StringComparison.Ordinal)||
            !(Second.Contains("1分",StringComparison.Ordinal)||Second.Contains("60秒",StringComparison.Ordinal))||
            !(Second.Contains("担当",StringComparison.Ordinal)||Second.Contains("分担",StringComparison.Ordinal))||
            Workspace.Read(Game,Original.Path).Revision!=Original.Revision||Find<TextBox>("Code").Text!=Before){
            throw new InvalidDataException("相談の制約、担当、またはシーンの状態が一致しません。\n"+First+"\n"+Second);
        }
        string 選んだ値4;
        if(Live){
            選んだ値4="official CLI";
        }else{
            選んだ値4="CLI fixture";
        }
        Console.WriteLine($"PASS Studio design ({選んだ値4}): follow-up, stated constraints and roles.\n{First}\n{Second}");
        async Task<string>Send(string Request){
            var Previous=History.Text.Length;
            PromptBox.Text=Request;
            ((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
            while(PromptBox.Text.Length!=0||!Button.IsEnabled){
                if(Deadline.IsCancellationRequested){throw new TimeoutException(Find<TextBlock>("Status").Text);}
                await Task.Delay(25);
            }
            var Response=History.Text[Previous..];
            return Response[(Response.LastIndexOf("AI　",StringComparison.Ordinal)+2)..];
        }
    }
    private bool ConfigureCli(){
        var Live=Environment.GetEnvironmentVariable("AIGE_TEST_LIVE_SCENE_PLAN")=="1";
        if(!Live){
            string 選んだ値5;
            if(OperatingSystem.IsWindows()){
                選んだ値5="AIGameEngine.Studio.Probe.exe";
            }else{
                選んだ値5="AIGameEngine.Studio.Probe";
            }
            var Fixture=Path.Combine(AppContext.BaseDirectory,選んだ値5);
            if(!File.Exists(Fixture)){throw new FileNotFoundException("CLI 検証用の実行ファイルが見つかりません。",Fixture);}
            Environment.SetEnvironmentVariable("AIGE_CODEX_EXECUTABLE",Fixture);
            Environment.SetEnvironmentVariable("AIGE_CODEX_SETTINGS",null);
            Environment.SetEnvironmentVariable("AIGE_TEST_SCENE_PLAN_CHAT","1");
        }
        Environment.SetEnvironmentVariable("AIGE_CODEX_WORKING_DIRECTORY",Options.Games);
        return Live;
    }
    private void Verify(Document Scene){
        var Nodes=SceneEditing.Outline(Scene);
        var MarkerNode=Nodes.Single(Node=>Node.Name==Marker);
        var Position=SceneEditing.Inspect(Scene,MarkerNode.Id)["components"]![0]!["members"]!["Position"];
        if((decimal?)Position?["F"]!=4){throw new InvalidDataException("目印が指定した位置にありません。");}
        var Course=Nodes.Single(Node=>Node.Name=="Switch and door");
        var Door=Nodes.Single(Node=>Node.Parent==Course.Id&&Node.Name=="Door");
        if(Play){
            var Switch=Nodes.Single(Node=>Node.Parent==Course.Id&&Node.Name=="Switch");
            var Fields=SceneEditing.Inspect(Scene,Switch.Id)["components"]!.AsArray()
                .Single(Component=>(string?)Component?["type"]==SceneEditing.DoorSwitchType)!["members"];
            if((string?)Fields?["Activation"]!="Enter"){
                throw new InvalidDataException("スイッチの起動条件が範囲進入に設定されていません。");
            }
        }
        foreach(var Name in new[]{"Switch","Exit"}){
            var Owner=Nodes.Single(Node=>Node.Parent==Course.Id&&Node.Name==Name);
            if(SceneEditing.DoorTargetId(SceneEditing.Inspect(Scene,Owner.Id))!=Door.Id){
                throw new InvalidDataException($"部品の {Name} の扉参照が壊れています。");
            }
        }
    }
}
