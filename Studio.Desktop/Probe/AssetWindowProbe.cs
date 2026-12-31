using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;

internal sealed class AssetWindowProbe(WorkspaceOptions Options,string Game,AssetSource Imported,ImportedAsset Mesh):Application{
    private Window? Window;

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options);
        this.Window=new Window{Content=Page};
        Page.Loaded+=async (_,_)=>{
            try{
                T Find<T>(string Name) where T:FrameworkElement=>(T)Page.FindName(Name);
                void Click(Button Button)=>((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
                Find<CheckBox>("Audio").IsChecked=false;
                var Browser=Find<ContentBrowserPane>("Browser");
                string PlaceOf(ImportedAsset Asset)=>$"Imported/{Imported.Id}/{Asset.Id.Replace('/','_')}";
                var Workspace=Options.Open();
                var Scene=Workspace.Read(Game,"Scenes/Lvl_TopDown.json");
                var Previous=SceneEditing.Outline(Scene).Select(Node=>Node.Id).ToHashSet();
                if(Imported.Children.FirstOrDefault(static Asset=>Asset is {Name:"Marker",BlenderObject:{Type:"EMPTY"}}) is {} Marker){
                    await ContentProbe.Choose(Browser,PlaceOf(Marker));
                    if(!Find<Button>("AssetBlenderButton").IsEnabled||Find<Button>("AssetPlaceButton").IsEnabled){
                        throw new InvalidDataException("形状を持たないオブジェクトの編集ボタンが不正です。");
                    }
                }
                await ContentProbe.Choose(Browser,PlaceOf(Mesh));
                if(!Imported.Children.Select(PlaceOf).Order(StringComparer.Ordinal).SequenceEqual(Browser.Items.Select(static Item=>Item.Path).Order(StringComparer.Ordinal))){
                    throw new InvalidDataException("元ファイルの全項目が表示されていません。");
                }
                var Detail=Find<TextBlock>("AssetDetail");
                if(!Detail.Text.Contains("ID:")||!Find<Button>("AssetPreviewButton").IsEnabled){throw new InvalidDataException("アセットを選択できません。");}
                Click(Find<Button>("AssetPlaceButton"));
                await Task.Yield();
                Click(Find<Button>("SaveButton"));
                await Task.Yield();
                var Saved=Workspace.Read(Game,Scene.Path);
                var Added=SceneEditing.Outline(Saved).Single(Node=>!Previous.Contains(Node.Id));
                var PathName=SceneEditing.Inspect(Saved,Added.Id)["components"]![1]!["members"]!["AssetPath"]!.GetValue<string>();
                if(Added.Name!=Mesh.Name||PathName!=Mesh.AssetPath||!File.Exists(Path.Combine(Workspace.GameDirectory(Game),PathName))){
                    throw new InvalidDataException("メッシュの配置を保存できません。");
                }
                if(Environment.GetEnvironmentVariable("STUDIO_ASSET_SIMULATE_BLENDER_EDIT")=="1"){
                    var MeshFile=Path.Combine(Workspace.GameDirectory(Game),PathName);
                    var Before=File.ReadAllBytes(MeshFile);
                    var FromEntity=Find<Button>("EntityBlenderButton");
                    if(!FromEntity.IsEnabled||FromEntity.Visibility!=Visibility.Visible){
                        throw new InvalidDataException("配置した Entity から元の Blender オブジェクトを開けません。");
                    }
                    Click(FromEntity);
                    using var Timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
                    while(true){
                        Timeout.Token.ThrowIfCancellationRequested();
                        if(File.Exists(MeshFile)&&!File.ReadAllBytes(MeshFile).SequenceEqual(Before)&&
                            FromEntity.IsEnabled){break;}
                        await Task.Delay(150,Timeout.Token);
                    }
                    if((string?)SceneEditing.Inspect(Workspace.Read(Game,Scene.Path),Added.Id)["components"]![1]!["members"]!["AssetPath"]!=PathName){
                        throw new InvalidDataException("Blender 保存後に配置済みの参照が変わりました。");
                    }
                    Console.WriteLine("Entity の Blender 編集ボタン → 選択オブジェクトの保存 → 自動再取り込みを確認しました。");
                }
                Console.WriteLine($"Uno Studio: 子項目の選択、Entity 作成、保存と再読込を確認 · {Added.Name} · {PathName}");
            }catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}
            finally{Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }
}
