using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
namespace AIGameEngine.Studio.Probe;
internal sealed partial class StarterAssetsProbe(WorkspaceOptions Options,string Game,bool Course=false,string?FabSource=null,string?BlenderSource=null,bool Media=false):Application{
    private Window?Window;
    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options,Game);
        this.Window=new Window{Content=Page};
        Page.Loaded+=async(_,_)=>{
            try{
                if(Media){
                    await VerifyMedia(Page,Options,Game);
                    return;
                }
                if(BlenderSource!=null){
                    await VerifyBlender(Page,Options,Game,BlenderSource);
                    return;
                }
                if(FabSource!=null){
                    await VerifyFab(Page,Options,Game,FabSource);
                    return;
                }
                T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
                void Click(Button Button)=>((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
                using var Timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var Workspace=Options.Open();
                string Template;
                if(Course){
                    Template="FirstPerson";
                }else{
                    Template="TopDown";
                }
                var Scene=Workspace.TemplateStartupScene(Template);
                var OldIds=SceneEditing.Outline(Workspace.Read(Game,Scene)).Select(Node=>Node.Id).ToHashSet();
                Find<CheckBox>("Audio").IsChecked=false;
                var Files=Find<ListView>("Files");
                Find<ToggleButton>("FileProjectTab").IsChecked=true;
                if(Course){
                    Files.SelectedItem="Gameplay/CheckpointCourse.cs";
                }else{
                    Files.SelectedItem="Scenes/CursorMarker.json";
                }
                var Toggle=Find<ToggleButton>("AssetLibraryToggle");
                ((IToggleProvider)new ToggleButtonAutomationPeer(Toggle)).Toggle();
                await Task.Yield();
                var Tree=Find<StackPanel>("AssetTree");
                IEnumerable<Button>Rows()=>Tree.Children.OfType<StackPanel>().SelectMany(Group=>Group.Children.OfType<Button>());
                Button Row(string Label)=>Rows()
                    .Single(Button=>AutomationProperties.GetName(Button)==Label);
                foreach(var RowTemplate in Workspace.Templates){
                    _=Row(RowTemplate+" · "+Path.GetFileNameWithoutExtension(Workspace.TemplateStartupScene(RowTemplate)));
                }
                if(Course){
                    async Task SelectTemplate(string TargetTemplate,string Name){
                        var Level=Path.GetFileNameWithoutExtension(Workspace.TemplateStartupScene(TargetTemplate));
                        Click(Row(TargetTemplate+" · "+Level));
                        T?Popup<T>(Func<T,bool>Match)where T:DependencyObject=>
                            VisualTreeHelper.GetOpenPopupsForXamlRoot(Page.XamlRoot).SelectMany(Popup=>Descendants(Popup.Child)).OfType<T>().FirstOrDefault(Match);
                        while(Popup<ComboBox>(Box=>Equals(Box.Header,"開く既存ゲーム"))==null){await Task.Delay(40,Timeout.Token);}
                        Popup<ComboBox>(Box=>Equals(Box.Header,"開く既存ゲーム"))!.SelectedItem=Name;
                        while(Popup<Button>(Button=>Equals(Button.Content,"既存を開く")&&Button.IsEnabled)==null){await Task.Delay(40,Timeout.Token);}
                        Click(Popup<Button>(Button=>Equals(Button.Content,"既存を開く")&&Button.IsEnabled)!);
                        while(!Equals(Find<ComboBox>("GamesBox").SelectedItem,Name)||
                            Find<TextBlock>("ViewportTitle").Text!=Level){await Task.Delay(40,Timeout.Token);}
                    }
                    await SelectTemplate("TopDown","Starter Assets Probe");
                    await SelectTemplate("FirstPerson",Game);
                    Console.WriteLine("素材一覧から別テンプレートの既存ゲームを選び、TopDown と FirstPerson の起動レベルを開きました。");
                }
                var LevelName=Path.GetFileNameWithoutExtension(Scene);
                Click(Row(Template+" · "+LevelName));
                await Task.Yield();
                if(Find<TextBlock>("ViewportTitle").Text!=LevelName){
                    throw new InvalidDataException("素材一覧から起動レベルを開けません。");
                }
                Click(Row("EngineCube.glb"));
                var Place=Find<Button>("AssetPlaceButton");
                while(!Place.IsEnabled){await Task.Delay(80,Timeout.Token);}
                var Mesh=Workspace.ImportedAssets(Game).Single(Asset=>Path.GetFileName(Asset.Path)=="EngineCube.glb").Children.First(Asset=>Asset.AssetPath!=null);
                while(Find<ContentControl>("AssetThumbnail").Content is not Canvas{Children.Count:>0}){
                    await Task.Delay(40,Timeout.Token);
                }
                Click(Place);
                await Task.Yield();
                Click(Find<Button>("SaveButton"));
                await Task.Yield();
                var Saved=Workspace.Read(Game,Scene);
                var Added=SceneEditing.Outline(Saved).Single(Node=>!OldIds.Contains(Node.Id));
                if(Added.Name!=Mesh.Name||!Saved.Text.Contains(Mesh.AssetPath!,StringComparison.Ordinal)||
                    !File.Exists(Path.Combine(Workspace.GameDirectory(Game),Mesh.AssetPath!))){
                    throw new InvalidDataException("カタログから選んだメッシュの配置を再読込できません。");
                }
                Console.WriteLine($"Studio の素材一覧に4つの起動レベルを表示し、{Template} を開いて EngineCube.glb をプレビュー・配置し、保存・再読込しました。");
                if(Course){
                    var Catalog=Environment.GetEnvironmentVariable("AIGE_STUDIO_LOCAL_ASSETS")
                        ??throw new InvalidOperationException("作業用カタログを指定してください。");
                    var SourcePath=Path.Combine(Catalog,"Replacement.gltf");
                    AssetReimportProbe.WriteTriangle(SourcePath,1,ReplaceLikeBlender:false);
                    Find<TextBox>("FileSearch").Text="Replacement";
                    while(!Rows().Any(Button=>AutomationProperties.GetName(Button)=="Replacement.gltf")){
                        await Task.Delay(40,Timeout.Token);
                    }
                    Click(Row("Replacement.gltf"));
                    var MeshPath=await WaitForReplacement();
                    Click(Place);
                    await Task.Yield();
                    Click(Find<Button>("SaveButton"));
                    await Task.Yield();
                    var Before=Workspace.Read(Game,Scene);
                    var Source=Workspace.ImportedAssets(Game).Single(Asset=>Asset.Path==SourcePath);
                    var Bytes=File.ReadAllBytes(MeshPath);
                    AssetReimportProbe.WriteTriangle(SourcePath,3,ReplaceLikeBlender:true);
                    while(File.ReadAllBytes(MeshPath).SequenceEqual(Bytes)||
                        !Tree.Children.OfType<Expander>().Any(Group=>Equals(Group.Header,"Replacement.gltf · 最新"))){
                        await Task.Delay(80,Timeout.Token);
                    }
                    if(Workspace.Read(Game,Scene)!=Before||Workspace.ImportedAssets(Game).Single(Asset=>Asset.Path==SourcePath).Children
                        .Single(Asset=>Asset.AssetPath!=null)!=Source.Children.Single(Asset=>Asset.AssetPath!=null)){
                        throw new InvalidDataException("素材の差し替えで保存済みシーンまたは素材参照が変化しました。");
                    }
                    Console.WriteLine("同じカタログパスに置き換え保存し、メッシュ実データの更新と保存済みシーン・素材 ID・参照の維持を確認しました。");
                    async Task<string>WaitForReplacement(){
                        while(true){
                            var Asset=Workspace.ImportedAssets(Game).FirstOrDefault(Asset=>Asset.Path==SourcePath);
                            if(Place.IsEnabled&&Find<TextBlock>("AssetDetail").Text.Contains(SourcePath,StringComparison.Ordinal)&&
                                Asset?.Children.FirstOrDefault(Child=>Child.AssetPath!=null)?.AssetPath is{}Relative){
                                return Path.Combine(Workspace.GameDirectory(Game),Relative);
                            }
                            await Task.Delay(80,Timeout.Token);
                        }
                    }
                }
            }catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}finally{Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }
    private static async Task VerifyFab(StudioPage Page,WorkspaceOptions Options,string Game,string SourcePath){
        T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
        void Click(Button Button)=>((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
        using var Timeout=new CancellationTokenSource(TimeSpan.FromSeconds(75));
        var Workspace=Options.Open();
        var Scene=Workspace.TemplateStartupScene("FirstPerson");
        var Status=Find<TextBlock>("Status");
        Find<CheckBox>("Audio").IsChecked=false;
        ((IToggleProvider)new ToggleButtonAutomationPeer(Find<ToggleButton>("AssetLibraryToggle"))).Toggle();
        await Task.Yield();
        var Tree=Find<StackPanel>("AssetTree");
        var SourceName=Path.GetFileName(SourcePath);
        await OpenFabFile(Path.GetDirectoryName(SourcePath)!,SourceName);
        AssetSource?Source=null;
        await WaitUntil(()=>(Source=Workspace.ImportedAssets(Game).FirstOrDefault(Asset=>Asset.Path==SourcePath))!=null);
        var Mesh=Source!.Children.First(Asset=>Asset.AssetPath!=null);
        var Group=Tree.Children.OfType<Expander>().Single(Item=>Item.Header?.ToString()?.StartsWith(SourceName+" ·",StringComparison.Ordinal)==true);
        var Row=((StackPanel)Group.Content).Children.OfType<Button>().Single(Button=>AutomationProperties.GetName(Button)==Mesh.Kind+" · "+Mesh.Name);
        Click(Row);
        await WaitUntil(()=>Find<ContentControl>("AssetThumbnail").Content is Canvas{Children.Count:>0});
        var Old=Workspace.Read(Game,Scene);
        var Ids=SceneEditing.Outline(Old).Select(Node=>Node.Id).ToHashSet();
        Click(Find<Button>("AssetPlaceButton"));
        await Task.Yield();
        Click(Find<Button>("SaveButton"));
        await WaitUntil(()=>Workspace.Read(Game,Scene).Revision!=Old.Revision);
        var Saved=Workspace.Read(Game,Scene);
        var Added=SceneEditing.Outline(Saved).Single(Node=>!Ids.Contains(Node.Id));
        if(Added.Name!=Mesh.Name||!Saved.Text.Contains(Mesh.AssetPath!,StringComparison.Ordinal)){
            throw new InvalidDataException("Fab から選んだ子メッシュが保存済みシーンにありません。");
        }
        Console.WriteLine($"Fab の書き出しフォルダーから {Source.Path} を選び、{Mesh.Name} をプレビュー・配置し、保存・再読込しました。");
        var MissingFolder=Directory.CreateDirectory(Path.Combine(Options.Games,".fab-missing-dependency")).FullName;
        var BrokenName="MissingDependency.gltf";
        var BrokenPath=Path.Combine(MissingFolder,BrokenName);
        AssetReimportProbe.WriteTriangle(BrokenPath,1,ReplaceLikeBlender:false);
        var MissingBuffer="missing-fab-buffer.bin";
        File.WriteAllText(BrokenPath,File.ReadAllText(BrokenPath).Replace("triangle.bin",MissingBuffer,StringComparison.Ordinal));
        await OpenFabFile(MissingFolder,BrokenName);
        await WaitUntil(()=>Status.Text.Contains(MissingBuffer,StringComparison.OrdinalIgnoreCase));
        if(Workspace.ImportedAssets(Game).Any(Asset=>Asset.Path==BrokenPath)||Workspace.Read(Game,Scene)!=Saved){
            throw new InvalidDataException("依存ファイルがない Fab アセットが登録されたか、既存シーンが変更されました。");
        }
        Console.WriteLine("不足した Fab 依存ファイルを Studio に表示し、既存シーンと素材登録を保護しました。"+Environment.NewLine+Status.Text);
        async Task OpenFabFile(string Folder,string Name){
            Click(Find<Button>("FabButton"));
            var Secondary=await Popup<Button>(Button=>Equals(Button.Content,"書き出しフォルダー")&&Button.IsEnabled&&Button.IsLoaded);
            Click(Secondary);
            (await Popup<TextBox>(Box=>Equals(Box.Header,"Fab のエクスポート先"))).Text=Folder;
            Click(await Popup<Button>(Button=>Equals(Button.Content,"素材を探す")&&Button.IsEnabled));
            (await Popup<ListView>(List=>List.Items.Contains(Name))).SelectedItem=Name;
            Click(await Popup<Button>(Button=>Equals(Button.Content,"取り込む")&&Button.IsEnabled));
        }
        async Task<T>Popup<T>(Func<T,bool>Match)where T:DependencyObject{
            T?Result=null;
            await WaitUntil(()=>(Result=VisualTreeHelper.GetOpenPopupsForXamlRoot(Page.XamlRoot)
                .SelectMany(Popup=>Descendants(Popup.Child)).OfType<T>().FirstOrDefault(Match))!=null);
            return Result!;
        }
        async Task WaitUntil(Func<bool>Ready){
            while(!Ready()){
                if(Timeout.IsCancellationRequested){throw new TimeoutException("Fab の操作を確認できません。 "+Status.Text+" · "+string.Join(", ",VisualTreeHelper.GetOpenPopupsForXamlRoot(Page.XamlRoot)
                    .SelectMany(Popup=>Descendants(Popup.Child)).OfType<Control>().Select(Item=>Item.GetType().Name+"/"+Item.Name+"/"+(Item as Button)?.Content)));}
                await Task.Delay(75);
            }
        }
    }
    private static IEnumerable<DependencyObject>Descendants(DependencyObject?Root){
        if(Root==null){yield break;}
        yield return Root;
        for(var Index=0;Index<VisualTreeHelper.GetChildrenCount(Root);Index++){
            foreach(var Child in Descendants(VisualTreeHelper.GetChild(Root,Index))){yield return Child;}
        }
    }
}
