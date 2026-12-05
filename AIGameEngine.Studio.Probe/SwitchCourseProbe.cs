using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;
namespace AIGameEngine.Studio.Probe;
internal sealed class SwitchCourseProbe(WorkspaceOptions Options,bool Play):Application{
    private Window?Window;
    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Workspace=Options.Open();
        const string Game="ThirdPerson Switch Course";
        var Path=Workspace.TemplateStartupScene("ThirdPerson");
        var Reopen=Workspace.Games().Contains(Game);
        if(!Reopen){Workspace.Create(Game,"ThirdPerson");}
        var Page=new StudioPage(Options,Game);
        this.Window=new Window{Content=Page};
        Page.Loaded+=async(_,_)=>{
            try{
                if(!Reopen){await Author(Page,Workspace,Game,Path);}
                await Configure(Page,Workspace,Game,Path);
                Verify(Workspace.Read(Game,Path));
                if(Reopen){await InspectInteractions(Page,Workspace.Read(Game,Path));}
                if(Play){await RunCourse(Page);}
                string 選んだ値;
                if(Reopen){
                    選んだ値="REOPEN ";
                }else{
                    選んだ値="SAVED ";
                }
                Console.WriteLine(選んだ値+Workspace.GameDirectory(Game));
            }catch(Exception Error){
                Console.Error.WriteLine(Error);
                Environment.ExitCode=1;
            }finally{
                Page.Stop();
                this.Exit();
            }
        };
        this.Window.Activate();
    }
    private static async Task RunCourse(StudioPage Page){
        var Report=Environment.GetEnvironmentVariable("CGE_AUTOMATION_REPORT");
        if(string.IsNullOrWhiteSpace(Report)||File.Exists(Report)){
            throw new InvalidOperationException("ゲームの実行レポートには未使用の出力先を指定してください。");
        }
        var Status=(TextBlock)Page.FindName("Status");
        var Run=(Button)Page.FindName("RunGameButton");
        using var Timeout=new CancellationTokenSource(TimeSpan.FromMinutes(6));
        ((IInvokeProvider)new ButtonAutomationPeer(Run)).Invoke();
        await Task.Yield();
        while(!Page.IsEnabled){await Task.Delay(100,Timeout.Token);}
        if(Status.Text!="Windows ゲームを起動しました"){
            throw new InvalidOperationException(Status.Text+"\n"+((TextBox)Page.FindName("Inspector")).Text);
        }
        System.Text.Json.Nodes.JsonNode?Runtime=null;
        while(Runtime==null){
            try{Runtime=System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(Report,Timeout.Token));}catch(IOException){await Task.Delay(100,Timeout.Token);}
        }
        var Positions=Runtime["focusPositions"]!.AsArray();
        var FinalForward=Positions.LastOrDefault()?[2]?.GetValue<double>();
        if(Runtime["d3d12Errors"]?.GetValue<int>()!=0||FinalForward is null or<=-5.5){
            throw new InvalidDataException("Studio から起動したゲームで出口まで通れませんでした。");
        }
        Console.WriteLine("PLAY Studio の実行から起動し、扉の先まで移動しました。");
    }
    private static async Task InspectInteractions(StudioPage Page,Document Scene){
        T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
        static void Click(Button Button)=>((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
        var Hierarchy=Find<ListView>("Nodes");
        var Nodes=SceneEditing.Outline(Scene);
        var First=Nodes.First(Node=>Node.Name=="Switch and door");
        var Door=Nodes.Single(Node=>Node.Parent==First.Id&&Node.Name=="Door");
        var Switch=Nodes.Single(Node=>Node.Parent==First.Id&&Node.Name=="Switch");
        var Editor=Find<TextBox>("Code");
        await Select(Door.Id);
        var Cards=Find<StackPanel>("ComponentCards");
        var DoorCard=Cards.Children.OfType<Expander>().Single(Card=>Equals(Card.Header,"SlidingDoor"));
        DoorCard.IsExpanded=true;
        var DoorFields=(StackPanel)DoorCard.Content;
        var PreviewButton=DoorFields.Children.OfType<Button>().Single(Button=>Equals(Button.Content,"開く動きをプレビュー"));
        Click(PreviewButton);
        var Preview=await Dialog("扉クリップのプレビュー");
        var PreviewPanel=(StackPanel)Preview.Content;
        var Scrub=PreviewPanel.Children.OfType<Slider>().Single();
        var Result=PreviewPanel.Children.OfType<TextBlock>().Single();
        Scrub.Value=50;
        if(!Result.Text.Contains("通過不可",StringComparison.Ordinal)){throw new InvalidDataException(Result.Text);}
        Scrub.Value=51;
        if(!Result.Text.Contains("通過可",StringComparison.Ordinal)){throw new InvalidDataException(Result.Text);}
        Preview.Hide();
        DoorFields.Children.OfType<ComboBox>().Single().SelectedIndex=1;
        DoorFields.Children.OfType<Grid>().Single(Row=>Row.Children.OfType<TextBlock>()
            .Any(Label=>Label.Text=="通過を許可する進行率 (%)")).Children.OfType<TextBox>().Single().Text="50";
        await Select(Switch.Id);
        var DoorSettings=Members(Door.Id,SceneEditing.SlidingDoorType);
        if(DoorSettings["Clip"]?.ToString()!="SlideRight"||DoorSettings["PassagePercent"]?.GetValue<int>()!=50){
            throw new InvalidDataException("The edited clip and passage threshold were not written to the scene.");
        }
        await Select(Door.Id);
        DoorCard=Cards.Children.OfType<Expander>().Single(Card=>Equals(Card.Header,"SlidingDoor"));
        DoorCard.IsExpanded=true;
        Click(((StackPanel)DoorCard.Content).Children.OfType<Button>().Single(Button=>Equals(Button.Content,"開く動きをプレビュー")));
        Preview=await Dialog("扉クリップのプレビュー");
        PreviewPanel=(StackPanel)Preview.Content;
        Scrub=PreviewPanel.Children.OfType<Slider>().Single();
        Result=PreviewPanel.Children.OfType<TextBlock>().Single();
        var Panel=PreviewPanel.Children.OfType<Canvas>().Single().Children.OfType<Border>().Last();
        var ClosedLeft=Canvas.GetLeft(Panel);
        var ClosedTop=Canvas.GetTop(Panel);
        Scrub.Value=29;
        if(!Result.Text.Contains("通過不可",StringComparison.Ordinal)){throw new InvalidDataException(Result.Text);}
        Scrub.Value=30;
        if(!Result.Text.Contains("通過可",StringComparison.Ordinal)||Canvas.GetLeft(Panel)<=ClosedLeft||Canvas.GetTop(Panel)!=ClosedTop){
            throw new InvalidDataException("The edited clip did not preview rightward travel and the new passage tick.");
        }
        Preview.Hide();
        await Select(Switch.Id);
        var SwitchFields=(StackPanel)Cards.Children.OfType<Expander>().Single(Card=>Equals(Card.Header,"DoorSwitch")).Content;
        SwitchFields.Children.OfType<ComboBox>().Single().SelectedIndex=1;
        var SwitchCollider=Cards.Children.OfType<Expander>().Single(Card=>Equals(Card.Header,"Collider"));
        SwitchCollider.IsExpanded=true;
        Descendants(SwitchCollider).OfType<TextBox>().Single(Field=>AutomationProperties.GetName(Field)=="HalfExtents.F").Text="0.25";
        await Select(Door.Id);
        if(Members(Switch.Id,SceneEditing.DoorSwitchType)["Activation"]?.ToString()!="Enter"){
            throw new InvalidDataException("The edited switch activation was not written to the scene.");
        }
        if(Members(Switch.Id,"AIGameEngine.Runtime.Physics.Collider")["HalfExtents"]?["F"]?.ToString()!="0.25"){
            throw new InvalidDataException("The edited switch range was not written to the scene.");
        }
        await Select(Switch.Id);
        Click(Find<Button>("DoorTargetButton"));
        var Picker=await Dialog("対象の扉");
        var List=((StackPanel)Picker.Content).Children.OfType<ListView>().Single();
        var Choices=List.Items.Cast<SceneEntry>().ToArray();
        if(Choices.Length!=2||Choices[0].Name==Choices[1].Name||((SceneEntry)List.SelectedItem).Id!=Door.Id){
            throw new InvalidDataException("Two same-named doors must be distinct, with the current target preselected.");
        }
        var Other=Choices.Single(Choice=>Choice.Id!=Door.Id);
        List.SelectedItem=Other;
        var PrimaryClicked=false;
        Picker.PrimaryButtonClick+=(_,_)=>PrimaryClicked=true;
        var Apply=Descendants(Picker).OfType<Button>().Single(Button=>Equals(Button.Content,"適用"));
        for(var Attempt=0;Attempt<60&&(!Apply.IsLoaded||!Apply.IsEnabled||Apply.ActualWidth<=0);Attempt++){
            await Task.Delay(25);
        }
        Click(Apply);
        for(var Attempt=0;Attempt<60&&Members(Switch.Id,SceneEditing.DoorSwitchType)["TargetNodeId"]?.ToString()!=Other.Id;Attempt++){
            await Task.Delay(25);
        }
        if(Members(Switch.Id,SceneEditing.DoorSwitchType)["TargetNodeId"]?.ToString()!=Other.Id){
            throw new InvalidDataException($"Target was not applied. Selection: {((SceneEntry?)List.SelectedItem)?.Id}. "
                +$"Primary clicked: {PrimaryClicked}, enabled: {Apply.IsEnabled}, width: {Apply.ActualWidth}. "
                +$"Status: {Find<TextBlock>("Status").Text}.");
        }
        await Select(Door.Id);
        Editor.Text=SceneEditing.ApplyBatch(Scene,[new("delete",Id:Door.Id)]);
        await Task.Yield();
        await Select(Switch.Id);
        var Warning=Find<TextBlock>("DoorTargetStatus").Text;
        if(!Warning.Contains("Switch の TargetNodeId が解決できません",StringComparison.Ordinal)||!Warning.Contains(Door.Id,StringComparison.Ordinal)){
            throw new InvalidDataException(Warning);
        }
        Editor.Text=Scene.Text;
        Console.WriteLine("INSPECTED clip, activation, range and target edits, clip thresholds, and deleted target diagnostic");
        System.Text.Json.Nodes.JsonNode Members(string Id,string Type)=>SceneEditing.Inspect(Scene with{Text=Editor.Text},Id)
            ["components"]!.AsArray().Single(Component=>Component?["type"]?.ToString()==Type)!["members"]!;
        async Task Select(string Id){
            Hierarchy.SelectedItem=Hierarchy.Items.OfType<Grid>().Single(Row=>((SceneEntry)Row.Tag).Id==Id);
            await Task.Yield();
        }
        async Task<ContentDialog>Dialog(string Title){
            for(var Attempt=0;Attempt<60;Attempt++){
                var Match=VisualTreeHelper.GetOpenPopupsForXamlRoot(Page.XamlRoot)
                    .SelectMany(Popup=>Descendants(Popup.Child)).OfType<ContentDialog>().FirstOrDefault(Control=>Equals(Control.Title,Title));
                if(Match!=null){return Match;}
                await Task.Delay(25);
            }
            throw new InvalidDataException(Title+" did not open.");
        }
        static IEnumerable<DependencyObject>Descendants(DependencyObject Parent){
            yield return Parent;
            for(var Index=0;Index<VisualTreeHelper.GetChildrenCount(Parent);Index++){
                foreach(var Child in Descendants(VisualTreeHelper.GetChild(Parent,Index))){yield return Child;}
            }
        }
    }
    private static async Task Author(StudioPage Page,GameWorkspace Workspace,string Game,string ScenePath){
        T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
        static void Click(Button Button)=>((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
        var Original=Workspace.Read(Game,ScenePath);
        var Placement=Find<Button>("ViewportPlacementButton");
        var Menu=(MenuFlyout)Placement.Flyout;
        var Opened=new TaskCompletionSource();
        Menu.Opened+=(_,_)=>Opened.TrySetResult();
        Click(Placement);
        await Opened.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var Add=Menu.Items.OfType<MenuFlyoutItem>().Single(Item=>Item.Text=="スイッチと扉を追加");
        ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(Add)).Invoke();
        await Task.Yield();
        var Source=SceneEditing.Outline(Original with{Text=Find<TextBox>("Code").Text})
            .Single(Node=>Node.Name=="Switch and door");
        var Nodes=Find<ListView>("Nodes");
        Nodes.SelectedItem=Nodes.Items.OfType<Grid>().Single(Row=>((SceneEntry)Row.Tag).Id==Source.Id);
        await Task.Yield();
        Click(Find<Button>("SaveScenePartButton"));
        await Task.Yield();
        var Part=Find<ComboBox>("ScenePartsBox").SelectedItem as ComboBoxItem;
        if(!Equals(Part?.Content,"Switch and door")){throw new InvalidDataException(Find<TextBlock>("Status").Text);}
        Click(Find<Button>("PlaceScenePartButton"));
        await Task.Yield();
        Click(Find<Button>("UndoSceneButton"));
        await Task.Yield();
        if(SceneEditing.Outline(Original with{Text=Find<TextBox>("Code").Text}).Count(Node=>Node.Name=="Switch and door")!=1){
            throw new InvalidDataException("Undo did not remove only the second course.");
        }
        Click(Find<Button>("RedoSceneButton"));
        await Task.Yield();
        Verify(Original with{Text=Find<TextBox>("Code").Text});
        if(Workspace.Read(Game,ScenePath)!=Original){throw new InvalidDataException("The original scene was changed before Save.");}
        Click(Find<Button>("SaveButton"));
        await Task.Yield();
    }
    private static async Task Configure(StudioPage Page,GameWorkspace Workspace,string Game,string Path){
        var Template=Workspace.TemplateAssetDirectory(Game)??Workspace.GameDirectory(Game);
        if(!File.Exists(System.IO.Path.Combine(Template,"Assets/Sounds/Land.wav"))){
            throw new InvalidDataException("The ThirdPerson template's local sound was not copied.");
        }
        T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
        var Saved=Workspace.Read(Game,Path);
        var Nodes=SceneEditing.Outline(Saved);
        var Courses=Nodes.Where(Node=>Node.Name=="Switch and door").ToArray();
        for(int Index=0;Index<Courses.Length;Index++){
            var Course=Courses[Index];
            string R;
            if(Index==0){
                R="9";
            }else{
                R="14";
            }
            await Select(Course.Id);
            var Transform=Card("Transform");
            Position(Transform,"Position.R").Text=R;
            Position(Transform,"Position.F").Text="-7.5";
            var Switch=Nodes.Single(Node=>Node.Parent==Course.Id&&Node.Name=="Switch");
            await Select(Switch.Id);
            var SwitchCard=Card("DoorSwitch");
            var Sound=((StackPanel)SwitchCard.Content).Children.OfType<Grid>()
                .Single(Row=>Row.Children.OfType<TextBlock>().Any(Label=>Label.Text=="SoundPath"))
                .Children.OfType<TextBox>().Single();
            Sound.Text="Assets/Sounds/Land.wav";
        }
        ((IInvokeProvider)new ButtonAutomationPeer(Find<Button>("SaveButton"))).Invoke();
        await Task.Yield();
        var Result=Workspace.Read(Game,Path);
        var GroupPositions=Courses.Select(Course=>SceneEditing.Inspect(Result,Course.Id)["components"]![0]!["members"]!["Position"]).ToArray();
        if(GroupPositions.Select(Position=>(string?)Position?["R"]?.ToString()).SequenceEqual(["9","14"])==false
            ||GroupPositions.Any(Position=>Position?["F"]?.ToString()!="-7.5")){
            throw new InvalidDataException("The two courses were not saved at different positions.");
        }
        async Task Select(string Id){
            var Hierarchy=Find<ListView>("Nodes");
            Hierarchy.SelectedItem=Hierarchy.Items.OfType<Grid>().Single(Row=>((SceneEntry)Row.Tag).Id==Id);
            await Task.Yield();
        }
        Expander Card(string Header){
            var Control=Find<StackPanel>("ComponentCards").Children.OfType<Expander>().Single(Item=>Equals(Item.Header,Header));
            Control.IsExpanded=true;
            return Control;
        }
        static TextBox Position(Expander Card,string Name)=>
            ((StackPanel)Card.Content).Children.OfType<Grid>().SelectMany(Row=>Row.Children.OfType<Grid>())
                .SelectMany(Axis=>Axis.Children.OfType<FrameworkElement>()).Select(Control=>{TextBox?選んだ値;
                if(Control is TextBox Field){
                    選んだ値=Field;
                }else if(Control is Grid Layer){
                    選んだ値=Layer.Children.OfType<TextBox>().FirstOrDefault();
                }else{
                    選んだ値=null;
                }
                return 選んだ値;}).OfType<TextBox>()
                .Single(Field=>AutomationProperties.GetName(Field)==Name);
    }
    private static void Verify(Document Scene){
        var Nodes=SceneEditing.Outline(Scene);
        var Courses=Nodes.Where(Node=>Node.Name=="Switch and door").ToArray();
        if(Courses.Length!=2){throw new InvalidDataException($"Expected two courses, found {Courses.Length}.");}
        foreach(var Course in Courses){
            var Door=Nodes.Single(Node=>Node.Parent==Course.Id&&Node.Name=="Door");
            foreach(var Name in new[]{"Switch","Exit"}){
                var Node=Nodes.Single(Node=>Node.Parent==Course.Id&&Node.Name==Name);
                if(SceneEditing.DoorTargetId(SceneEditing.Inspect(Scene,Node.Id))!=Door.Id){
                    throw new InvalidDataException(Name+" targets another course.");
                }
            }
        }
        Console.WriteLine($"COURSES {Courses[0].Id} {Courses[1].Id}");
    }
}
