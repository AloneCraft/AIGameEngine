using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
using System.Text.Json.Nodes;
using System.Xml.Linq;
namespace AIGameEngine.Studio.Probe;
internal sealed class ImpactFractureStudioProbe(WorkspaceOptions Options):Application{
    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Workspace=Options.Open();
        const string Game="Impact Workshop";
        Workspace.Create(Game,"ThirdPerson");
        var ModelPath=Environment.GetEnvironmentVariable("STUDIO_IMPACT_MESH");
        AssetSource?Source;
        if(ModelPath is null){
            Source=null;
        }else{
            Source=Workspace.ImportAssetAsync(Game,ModelPath,CancellationToken.None).GetAwaiter().GetResult();
        }
        var OpenMesh=Environment.GetEnvironmentVariable("STUDIO_IMPACT_OPEN_MESH")=="1";
        var Page=new StudioPage(Options,Game);
        var Window=new Window{Content=Page};
        Page.Loaded+=async(_,_)=>{
            try{await Verify(Page,Workspace,Game,Source,OpenMesh);}catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}finally{Page.Stop();this.Exit();}
        };
        Window.Activate();
    }
    private static async Task Verify(StudioPage Page,GameWorkspace Workspace,string Game,AssetSource?Source,bool OpenMesh){
        T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
        static void Click(Button Control)=>((IInvokeProvider)new ButtonAutomationPeer(Control)).Invoke();
        var Status=Find<TextBlock>("Status");
        var PathName=Workspace.TemplateStartupScene("ThirdPerson");
        var Initial=Workspace.Read(Game,PathName);
        Find<CheckBox>("Audio").IsChecked=false;
        ImportedAsset?Mesh=null;
        if(Source is null){
            var Place=Find<Button>("ViewportPlacementButton");
            var Menu=(MenuFlyout)Place.Flyout;
            var Wall=Menu.Items.OfType<MenuFlyoutItem>().Single(Item=>Item.Text=="壁（ボックス）を追加");
            var Open=new TaskCompletionSource();
            Menu.Opened+=(_,_)=>Open.TrySetResult();
            Click(Place);
            await Open.Task.WaitAsync(TimeSpan.FromSeconds(5));
            ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(Wall)).Invoke();
        }else{
            Mesh=Source.Children.Single(Asset=>Asset.Kind=="メッシュ"&&!Asset.HasSkin&&Asset.AssetPath is not null);
            var Toggle=Find<ToggleButton>("AssetLibraryToggle");
            if(Toggle.IsChecked!=true){((IToggleProvider)new ToggleButtonAutomationPeer(Toggle)).Toggle();}
            await Task.Yield();
            var Group=Find<StackPanel>("AssetTree").Children.OfType<Expander>().Single();
            Group.IsExpanded=true;
            await Task.Yield();
            var Row=((StackPanel)Group.Content).Children.OfType<Button>().Single(Button=>
                AutomationProperties.GetName(Button)=="メッシュ · "+Mesh.Name);
            Click(Row);
            await Task.Yield();
            Click(Find<Button>("AssetPlaceButton"));
        }
        await Task.Yield();
        var Code=Find<TextBox>("Code");
        var Added=SceneEditing.Outline(Initial with{Text=Code.Text})
            .Single(Node=>!SceneEditing.Outline(Initial).Any(Existing=>Existing.Id==Node.Id));
        var Action=Find<Button>("AddImpactFractureButton");
        if(Action.Visibility!=Visibility.Visible){throw new InvalidOperationException("配置した壁に衝突破壊の操作が表示されません。");}
        var Transform=(StackPanel)Find<StackPanel>("ComponentCards").Children.OfType<Expander>()
            .Single(Card=>Equals(Card.Header,"Transform")).Content;
        var Position=Transform.Children.OfType<Grid>().SelectMany(Row=>Row.Children.OfType<Grid>())
            .SelectMany(Axis=>Axis.Children.OfType<FrameworkElement>()).Select(Control=>{TextBox?選んだ値2;
            if(Control is TextBox Field){
                選んだ値2=Field;
            }else if(Control is Grid Layer){
                選んだ値2=Layer.Children.OfType<TextBox>().FirstOrDefault();
            }else{
                選んだ値2=null;
            }
            return 選んだ値2;}).OfType<TextBox>()
            .Where(Field=>AutomationProperties.GetName(Field).StartsWith("Position.",StringComparison.Ordinal))
            .ToDictionary(Field=>AutomationProperties.GetName(Field));
        if(Source is null){
            Position["Position.R"].Text="10";
        }else{
            Position["Position.R"].Text="11";
        }
        if(Source is null){
            Position["Position.U"].Text="1.1";
        }else{
            Position["Position.U"].Text="1.2";
        }
        if(Source is null){
            Position["Position.F"].Text="-8";
        }else{
            Position["Position.F"].Text="-10";
        }
        Click(Action);
        for(var Attempt=0;Attempt<150&&!Action.IsEnabled;Attempt++){await Task.Delay(25);}
        if(!Action.IsEnabled){throw new TimeoutException(Status.Text);}
        await Task.Yield();
        if(OpenMesh){
            var Current=Initial with{Text=Code.Text};
            if(!Status.Text.Contains("つながった閉じたメッシュ",StringComparison.Ordinal)||
                Impact(Current)!=null||SceneEditing.StaticMeshColliderMembers(SceneEditing.Inspect(Current,Added.Id))!=null){
                throw new InvalidDataException("開いたメッシュの配置に対して設定が作られました。 "+Status.Text);
            }
            Console.WriteLine("Studio で開いたメッシュの衝突破壊を拒否し、シーンに設定を追加しませんでした。");
            return;
        }
        Inspector().IsExpanded=true;
        var BreakDepth=Input("破壊段数");
        if(BreakDepth.Text!="1"){throw new InvalidDataException("破壊段数の既定値が異なります。");}
        BreakDepth.Text="2";
        Input("しきい値 (N·s)").Text="20";
        string 選んだ値2;
        if(Mesh is null){
            選んだ値2="10";
        }else{
            選んだ値2="2";
        }
        Input("密度 (kg/m³)").Text=選んだ値2;
        Click(Find<Button>("SaveButton"));
        await Task.Yield();
        var Saved=Workspace.Read(Game,PathName);
        int?選んだ値3;
        if(Mesh is null){
            選んだ値3=10;
        }else{
            選んだ値3=2;
        }
        if((int?)Impact(Saved)?["MinimumImpulse"]!=20||(int?)Impact(Saved)?["Density"]!=選んだ値3||
            (int?)Impact(Saved)?["BreakDepth"]!=2){
            throw new InvalidDataException(Status.Text);
        }
        if(Mesh is not null){
            var Node=SceneEditing.Inspect(Saved,Added.Id);
            var MeshComponent=Node["components"]!.AsArray().Single(Component=>(string?)Component?["type"]=="AIGameEngine.Runtime.Windows.StaticMesh");
            if((string?)SceneEditing.StaticMeshColliderMembers(Node)?["CollisionMeshPath"]!=""||
                (string?)MeshComponent?["members"]?["AssetPath"]!=Mesh.AssetPath){throw new InvalidDataException("描画と衝突の素材参照を保持できません。");}
        }
        var Project=Workspace.GameDirectory(Game);
        if(!XDocument.Load(Path.Combine(Project,Game+".csproj")).Descendants("CgePlugins")
            .SelectMany(Element=>Element.Value.Split(';')).Contains("Destruction")){
            throw new InvalidDataException("Destruction がプロジェクトに登録されていません。");
        }
        Click(Find<Button>("UndoSceneButton"));
        await Task.Yield();
        var Undone=Impact(Initial with{Text=Code.Text});
        if((int?)Undone?["MinimumImpulse"]!=500||Undone?["BreakDepth"]is not null){throw new InvalidDataException("Undo で破壊設定が戻りません。");}
        Click(Find<Button>("RedoSceneButton"));
        await Task.Yield();
        var Redone=Impact(Initial with{Text=Code.Text});
        if((int?)Redone?["MinimumImpulse"]!=20||(int?)Redone?["BreakDepth"]!=2){throw new InvalidDataException("Redo で破壊設定を復元できません。");}
        Click(Find<Button>("SaveButton"));
        var Reloaded=new StudioPage(new WorkspaceOptions(Workspace.EngineRoot,Workspace.GamesRoot,Workspace.AssetRoot),Game);
        var Loaded=Workspace.Read(Game,PathName);
        if((int?)Impact(Loaded)?["MinimumImpulse"]!=20||(int?)Impact(Loaded)?["BreakDepth"]!=2||Mesh is not null&&
            (string?)SceneEditing.StaticMeshColliderMembers(SceneEditing.Inspect(Loaded,Added.Id))?["CollisionMeshPath"]!=""){
            throw new InvalidDataException("再読込した値が異なります。");
        }
        Reloaded.Stop();
        Console.WriteLine("Studio の配置・衝突破壊の追加・設定・保存・Undo/Redo・再読込を確認しました。");
        Console.WriteLine("PROJECT "+Project);
        string 選んだ値;
        if(Mesh is null){
            選んだ値="WALL-ID ";
        }else{
            選んだ値="MESH-ID ";
        }
        Console.WriteLine(選んだ値+Added.Id);
        if(Mesh is not null){Console.WriteLine("MODEL "+Mesh.AssetPath);}
        Expander Inspector()=>Find<StackPanel>("ComponentCards").Children.OfType<Expander>()
            .Single(Card=>Equals(Card.Header,"衝突破壊"));
        TextBox Input(string Label)=>((StackPanel)Inspector().Content).Children.OfType<Grid>().Single(Row=>
            Row.Children.OfType<TextBlock>().Any(Title=>Title.Text==Label)).Children.OfType<TextBox>().Single();
        JsonNode?Impact(Document Scene)=>SceneEditing.Inspect(Scene,Added.Id)["components"]!.AsArray()
            .SingleOrDefault(Node=>(string?)Node?["type"]==SceneEditing.ImpactFractureType)?["members"];
    }
}
