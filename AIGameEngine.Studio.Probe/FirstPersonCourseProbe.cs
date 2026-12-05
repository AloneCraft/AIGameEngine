using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;
namespace AIGameEngine.Studio.Probe;
internal sealed class FirstPersonCourseProbe(WorkspaceOptions Defaults):Application{
    private Window?Window;
    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Options=Defaults with{Games=Environment.GetEnvironmentVariable("AIGE_COURSE_GAMES")??Defaults.Games};
        var Page=new StudioPage(Options);
        this.Window=new Window{Content=Page};
        Page.Loaded+=async(_,_)=>{
            try{await Check(Page,Options);}catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}finally{Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }
    private static async Task Check(StudioPage Page,WorkspaceOptions Options){
        const string Game="FirstPerson Course";
        const string PathName="Scenes/Lvl_FirstPerson.json";
        var Workspace=Options.Open();
        T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
        static void Click(Button Control)=>((IInvokeProvider)new ButtonAutomationPeer(Control)).Invoke();
        Button Command(string Name)=>Descendants(Find<Grid>("SettingsDock")).OfType<Button>().Single(Control=>Equals(Control.Content,Name));
        Find<CheckBox>("Audio").IsChecked=false;
        Click(Find<Button>("StudioSettingsButton"));
        await Task.Yield();
        if(Workspace.Games().Contains(Game)){throw new IOException("コース作成試験には空のゲームフォルダーを指定してください。");}
        Find<ComboBox>("TemplatesBox").SelectedItem="FirstPerson";
        Find<TextBox>("GameName").Text=Game;
        Click(Command("作成"));
        await Task.Yield();
        if(Find<ListView>("Files").SelectedItem as string!=PathName){throw new InvalidDataException("作成: "+Find<TextBlock>("Status").Text);}
        Click(Find<Button>("StudioSettingsButton"));
        await Task.Yield();
        var Parts=Find<ComboBox>("ScenePartsBox");
        Parts.SelectedItem=Parts.Items.OfType<ComboBoxItem>().Single(Item=>Equals(Item.Content,"Checkpoint Course"));
        var Original=Workspace.Read(Game,PathName);
        CheckSaveState("初期",false);
        Click(Find<Button>("PlaceScenePartButton"));
        await Task.Yield();
        CheckSaveState("配置",true);
        Click(Find<Button>("UndoSceneButton"));
        await Task.Yield();
        CheckSaveState("保存時点へ Undo",false);
        Click(Find<Button>("RedoSceneButton"));
        await Task.Yield();
        CheckSaveState("Redo",true);
        if(Workspace.Read(Game,PathName)!=Original){throw new InvalidDataException("配置の確定前に保存先が変わりました。");}
        Click(Find<Button>("SaveButton"));
        await Task.Yield();
        CheckSaveState("保存",false);
        var Saved=Workspace.Read(Game,PathName);
        var Nodes=SceneEditing.Outline(Saved);
        var Course=Nodes.Single(Node=>Node.Name=="Checkpoint Course");
        if(!Nodes.Where(Node=>Node.Parent==Course.Id).Select(Node=>Node.Name).ToHashSet().SetEquals(["Checkpoint A","Checkpoint B","Exit"])){
            throw new InvalidDataException("配置したコースの子 Entity が保存されていません。");
        }
        foreach(var Marker in Nodes.Where(Node=>Node.Parent==Course.Id&&Node.Name.StartsWith("Checkpoint ",StringComparison.Ordinal))){
            var Sound=SceneEditing.Inspect(Saved,Marker.Id)["components"]!.AsArray()
                .Select(Component=>(string?)Component?["members"]?["SoundPath"]).Single(Path=>Path!=null);
            if(Sound!="Assets/Sounds/Checkpoint.wav"||!File.Exists(Path.Combine(Workspace.GameDirectory(Game),Sound))){
                throw new InvalidDataException(Marker.Name+" の専用 WAV の参照が見つかりません。");
            }
        }
        var Wave=Path.Combine(Options.Engine,"Templates","FirstPerson","Assets","Sounds","Checkpoint.wav");
        var Imported=await Workspace.ImportAssetAsync(Game,Wave,default);
        var Clip=Imported.Children.Single(Child=>Child.Kind==ImportedAsset.AudioKind);
        var MarkerA=Nodes.Single(Node=>Node.Name=="Checkpoint A"&&Node.Parent==Course.Id);
        var Hierarchy=Find<ListView>("Nodes");
        Hierarchy.SelectedItem=Hierarchy.Items.OfType<Grid>().Single(Row=>Row.Tag is SceneEntry Entry&&Entry.Id==MarkerA.Id);
        await Task.Yield();
        var Card=Find<StackPanel>("ComponentCards").Children.OfType<Expander>().Single(C=>Equals(C.Header,"Checkpoint"));
        Card.IsExpanded=true;
        var Field=((StackPanel)Card.Content).Children.OfType<Grid>().Single(Row=>Row.Children.OfType<TextBlock>().Any(Label=>Label.Text=="SoundPath"));
        var SoundInput=Field.Children.OfType<TextBox>().Single();
        SoundInput.Text="Assets/";
        await Task.Yield();
        CheckSaveState("インスペクターに入力中",true);
        if(Workspace.Read(Game,PathName)!=Saved){throw new InvalidDataException("入力中に保存先が変わりました。");}
        SoundInput.Text=Clip.AssetPath!;
        Click(Find<Button>("SaveButton"));
        await Task.Yield();
        Saved=Workspace.Read(Game,PathName);
        if(!SceneEditing.Inspect(Saved,MarkerA.Id)["components"]!.AsArray().Any(Component=>(string?)Component?["members"]?["SoundPath"]==Clip.AssetPath)
            ||!File.ReadAllBytes(Workspace.ResolveImportedAudio(Game,Imported,Clip)).AsSpan().SequenceEqual(File.ReadAllBytes(Wave))){
            throw new InvalidDataException("取り込んだ WAV の実体またはチェックポイント A への割り当てが一致しません。");
        }
        Click(Find<Button>("StudioSettingsButton"));
        await Task.Yield();
        Click(Command("再読込"));
        for(int Attempt=0;Attempt<100&&Find<TextBlock>("Status").Text!="再読込しました";Attempt++){await Task.Delay(50);}
        if(Find<TextBlock>("Status").Text!="再読込しました"||Workspace.Read(Game,PathName)!=Saved){throw new InvalidDataException("コース再読込失敗");}
        CheckSaveState("再読込",false);
        Console.WriteLine("Studio の作成・部品配置・保存・再読込を確認しました。 "+Workspace.GameDirectory(Game));
        void CheckSaveState(string Operation,bool Dirty){
            var Title=Find<TextBlock>("WorkTabTitle").Text;
            Console.WriteLine($"{Operation}: {Title}");
            if(Title.StartsWith("未保存",StringComparison.Ordinal)!=Dirty){
                var Editor=Find<TextBox>("Code").Text;
                var SavedText=Workspace.Read(Game,PathName).Text;
                throw new InvalidDataException($"{Operation} 後のタブに正しい保存状態が表示されません。"+
                    $"編集欄と保存先は {Editor.Length}/{SavedText.Length} 文字、改行正規化後の一致 {Editor.ReplaceLineEndings("\n")==SavedText.ReplaceLineEndings("\n")}。");
            }
        }
    }
    private static IEnumerable<DependencyObject>Descendants(DependencyObject Root){
        for(var Index=0;Index<VisualTreeHelper.GetChildrenCount(Root);Index++){
            var Child=VisualTreeHelper.GetChild(Root,Index);
            yield return Child;
            foreach(var Node in Descendants(Child)){yield return Node;}
        }
    }
}
