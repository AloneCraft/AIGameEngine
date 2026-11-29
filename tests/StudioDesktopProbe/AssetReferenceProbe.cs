using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;

/// <summary>
/// 同じ素材の二つの配置に対して、形状の更新、改名後の参照の置き換えと保持を確かめる。
/// </summary>
internal sealed class AssetReferenceProbe(WorkspaceOptions Options,string Game,string SourcePath):Application {
    internal const string GameName="Asset Reference Probe";
    private const string ScenePath="Scenes/Lvl_TopDown.json";
    private const string MeshType="CSharpGameEngine.Runtime.Windows.StaticMesh";
    private Window? Window;

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options);
        this.Window=new Window{Content=Page};
        Page.Loaded+=async (_,_)=>{
            try{
                T Find<T>(string Name) where T:FrameworkElement=>(T)Page.FindName(Name);
                Find<CheckBox>("Audio").IsChecked=false;
                ((IToggleProvider)new ToggleButtonAutomationPeer(Find<ToggleButton>("AssetLibraryToggle"))).Toggle();
                await Task.Yield();
                var Workspace=Options.Open();
                var Tree=Find<StackPanel>("AssetTree");
                var Name=Path.GetFileName(SourcePath);
                void Click(Button Button)=>((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
                var Initial=Workspace.Read(Game,ScenePath);
                var OriginalNodes=SceneEditing.Outline(Initial).Select(Node=>Node.Id).ToHashSet();
                var Source=Tree.Children.OfType<Expander>().Single();
                Source.IsExpanded=true;
                Click(Named<Button>("メッシュ · Crate"));
                await Task.Yield();
                Click(Find<Button>("AssetPlaceButton"));
                await Task.Yield();
                Click(Find<Button>("SaveScenePartButton"));
                await Task.Yield();
                var Part=Workspace.Inspect(Game).Files.Single(SceneEditing.IsPartPath);
                if(SceneEditing.PartName(Workspace.Read(Game,Part))!="Crate"){throw new InvalidDataException("メッシュを部品に保存できませんでした。");}
                Click(Find<Button>("UndoSceneButton"));
                await Task.Yield();
                for(var Index=0;Index<2;Index++){
                    Click(Find<Button>("PlaceScenePartButton"));
                    await Task.Yield();
                }
                var PositionField=Descendants(Find<StackPanel>("ComponentCards")).OfType<TextBox>()
                    .Single(Input=>AutomationProperties.GetName(Input)=="Position.R");
                PositionField.Text="8";
                await Task.Yield();
                Click(Find<Button>("SaveButton"));
                await Task.Yield();
                var Placed=Workspace.Read(Game,ScenePath);
                var Ids=SceneEditing.Outline(Placed).Where(Node=>!OriginalNodes.Contains(Node.Id)).Select(Node=>Node.Id).ToArray();
                if(Ids.Length!=2){throw new InvalidDataException("同じ素材を二つ配置できませんでした。 "+Find<TextBlock>("Status").Text);}
                (string Mesh,decimal Right) Placement(Document Scene,string Id){
                    var Components=SceneEditing.Inspect(Scene,Id)["components"]!.AsArray();
                    var Mesh=(string)Components.Single(Component=>(string?)Component!["type"]==MeshType)!["members"]!["AssetPath"]!;
                    var Right=(decimal)Components.Single(Component=>(string?)Component!["type"]=="CSharpGameEngine.Entities.Transform")!
                        ["members"]!["Position"]!["R"]!;
                    return (Mesh,Right);
                }
                void RequirePlacements(string ExpectedMesh){
                    var Scene=Workspace.Read(Game,ScenePath);
                    var Current=Ids.Select(Id=>Placement(Scene,Id)).ToArray();
                    if(Current.Any(Item=>Item.Mesh!=ExpectedMesh)||!Current.Select(Item=>Item.Right).Order().SequenceEqual([0m,8m])){
                        throw new InvalidDataException("配置済み Entity の位置または参照が維持されませんでした。");
                    }
                }
                var Original=Placement(Placed,Ids[0]).Mesh;
                RequirePlacements(Original);
                var MeshFile=Path.Combine(Workspace.GameDirectory(Game),Original);
                var Before=File.ReadAllBytes(MeshFile);
                AssetReimportProbe.WriteTriangle(SourcePath,2,ReplaceLikeBlender:true,MeshName:"Crate");
                using(var Timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30))){
                    while(File.ReadAllBytes(MeshFile).SequenceEqual(Before)){await Task.Delay(100,Timeout.Token);}
                }
                await WaitForHeader(Name+" · 最新");
                RequirePlacements(Original);
                if(Workspace.Read(Game,ScenePath)!=Placed){throw new InvalidDataException("形状の変更でシーンが書き換わりました。");}
                Console.WriteLine("アセットから二つ配置し、別々の位置に保存しました。形状の再取り込み後も両方の ID・位置・参照が維持されました。");
                async Task WaitForHeader(string Expected){
                    using var Timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    while((string?)Tree.Children.OfType<Expander>().SingleOrDefault()?.Header!=Expected){
                        if(Timeout.IsCancellationRequested){
                            throw new TimeoutException($"見出しが「{Expected}」になりません。 現在: {Tree.Children.OfType<Expander>().SingleOrDefault()?.Header} 状態: {Find<TextBlock>("Status").Text}");
                        }
                        await Task.Delay(100);
                    }
                }
                T Named<T>(string Label) where T:FrameworkElement=>Descendants(Tree).OfType<T>()
                    .Single(Item=>AutomationProperties.GetName(Item)==Label);
                ComboBox[] Choices()=>Ids.Select(Id=>Named<ComboBox>("置き換え先 · Crate · StaticMesh.AssetPath · "+Id)).ToArray();

                AssetReimportProbe.WriteTriangle(SourcePath,3,ReplaceLikeBlender:true,MeshName:"CrateRenamed");
                await WaitForHeader(Name+" · 確認待ち 2 件");
                var Changes=Choices();
                if(Changes.Length!=2||Changes.Any(Choice=>(string?)Choice.SelectedItem!="メッシュ · CrateRenamed")){
                    throw new InvalidDataException("二つの参照に改名後のメッシュが提案されません。");
                }
                RequirePlacements(Original);
                foreach(var Id in Ids){
                    Click(Named<Button>("シーンで選択 · "+Id));
                    await Task.Yield();
                    if((Find<ListView>("Nodes").SelectedItem as Grid)?.Tag is not SceneEntry Node||Node.Id!=Id){
                        throw new InvalidDataException("同名の参照から正しい Entity を選択できませんでした。");
                    }
                }
                Click(Named<Button>("参照の置き換えを適用 · "+Name));
                await WaitForHeader(Name+" · 最新");
                var Renamed=Workspace.ImportedAssets(Game).Single().Children.Single(Child=>Child.Name=="CrateRenamed").AssetPath!;
                RequirePlacements(Renamed);
                if(Descendants(Tree).OfType<ComboBox>().Any()){throw new InvalidDataException("適用後も確認欄が残っています。");}
                Console.WriteLine("改名したメッシュの参照を確認待ちにし、提案どおりに置き換えました。");

                // 2回目: 「変更しない」を選ぶとシーンは変わらず、同じ参照は再表示しない。
                AssetReimportProbe.WriteTriangle(SourcePath,4,ReplaceLikeBlender:true,MeshName:"CrateFinal");
                await WaitForHeader(Name+" · 確認待ち 2 件");
                foreach(var Choice in Choices()){Choice.SelectedIndex=0;}
                Click(Named<Button>("参照の置き換えを適用 · "+Name));
                await WaitForHeader(Name+" · 最新");
                RequirePlacements(Renamed);
                Console.WriteLine("「変更しない」を選んだ参照はそのまま残し、確認欄を閉じました。");
            }catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}
            finally{Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }

    internal static IEnumerable<FrameworkElement> Descendants(FrameworkElement Root){
        yield return Root;
        IEnumerable<UIElement> Children=Root switch{
            Panel Panel=>Panel.Children,
            Border{Child:{ } Child}=>[Child],
            ContentControl{Content:UIElement Content}=>[Content],
            _=>[]
        };
        foreach(var Child in Children.OfType<FrameworkElement>()){
            foreach(var Item in Descendants(Child)){yield return Item;}
        }
    }
}
