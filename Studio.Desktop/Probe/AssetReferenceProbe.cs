using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;

/// <summary>
/// 元ファイルでメッシュ名を変えて保存したとき、シーンの参照が確認待ちになり、
/// 置き換えと「変更しない」の両方が期待どおりにシーンへ反映されることを確かめる。
/// </summary>
internal sealed class AssetReferenceProbe(WorkspaceOptions Options,string Game,string SourcePath,string ScenePath,string NodeId):Application{
    internal const string GameName="Asset Reference Probe";
    private const string MeshType="AIGameEngine.Runtime.Windows.StaticMesh";
    private Window? Window;

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options);
        this.Window=new Window{Content=Page};
        Page.Loaded+=async (_,_)=>{
            try{
                T Find<T>(string Name) where T:FrameworkElement=>(T)Page.FindName(Name);
                Find<CheckBox>("Audio").IsChecked=false;
                var Workspace=Options.Open();
                var Browser=Find<ContentBrowserPane>("Browser");
                var Side=Find<ScrollViewer>("AssetSide");
                var Imported=Workspace.ImportedAssets(Game).Single();
                await ContentProbe.Choose(Browser,$"Imported/{Imported.Id}/{Imported.Children[0].Id.Replace('/','_')}");
                var Name=Path.GetFileName(SourcePath);
                string MeshPath()=>(string)SceneEditing.Inspect(Workspace.Read(Game,ScenePath),NodeId)["components"]!.AsArray()
                    .Single(Component=>(string?)Component!["type"]==MeshType)!["members"]!["AssetPath"]!;
                async Task WaitForHeader(string Expected){
                    using var Timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    while(ContentProbe.Here(Browser)!=Expected){
                        if(Timeout.IsCancellationRequested){
                            throw new TimeoutException($"見出しが「{Expected}」になりません。 現在: {ContentProbe.Here(Browser)} 状態: {Find<TextBlock>("Status").Text}");
                        }
                        await Task.Delay(100);
                    }
                }
                T Named<T>(string Label) where T:FrameworkElement=>Descendants(Side).OfType<T>()
                    .Single(Item=>AutomationProperties.GetName(Item)==Label);
                var Original=MeshPath();

                // 1回目: 改名後のメッシュが提案され、適用するとシーンの参照が置き換わる。
                AssetReimportProbe.WriteTriangle(SourcePath,2,ReplaceLikeBlender:true,MeshName:"CrateRenamed");
                await WaitForHeader(Name+" · 確認待ち 1 件");
                var Choice=Named<ComboBox>("置き換え先 · Crate · StaticMesh.AssetPath");
                if((string?)Choice.SelectedItem!="メッシュ · CrateRenamed"){
                    throw new InvalidDataException("改名後のメッシュが提案されません。 "+Choice.SelectedItem);
                }
                if(MeshPath()!=Original){throw new InvalidDataException("確認する前にシーンが書き換わりました。");}
                ((IInvokeProvider)new ButtonAutomationPeer(Named<Button>("参照の置き換えを適用 · "+Name))).Invoke();
                await WaitForHeader(Name+" · 最新");
                var Renamed=MeshPath();
                var Expected=Workspace.ImportedAssets(Game).Single().Children.Single(Child=>Child.Name=="CrateRenamed").AssetPath;
                if(Renamed!=Expected){throw new InvalidDataException($"参照が置き換わりません。 {Renamed} / {Expected}");}
                if(Descendants(Side).OfType<ComboBox>().Any()){throw new InvalidDataException("適用後も確認欄が残っています。");}
                Console.WriteLine("改名したメッシュの参照を確認待ちにし、提案どおりに置き換えました。");

                // 2回目: 「変更しない」を選ぶとシーンは変わらず、同じ参照は再表示しない。
                AssetReimportProbe.WriteTriangle(SourcePath,3,ReplaceLikeBlender:true,MeshName:"CrateFinal");
                await WaitForHeader(Name+" · 確認待ち 1 件");
                Choice=Named<ComboBox>("置き換え先 · Crate · StaticMesh.AssetPath");
                Choice.SelectedIndex=0;
                ((IInvokeProvider)new ButtonAutomationPeer(Named<Button>("参照の置き換えを適用 · "+Name))).Invoke();
                await WaitForHeader(Name+" · 最新");
                if(MeshPath()!=Renamed){throw new InvalidDataException("「変更しない」を選んだのに参照が変わりました。");}
                Console.WriteLine("「変更しない」を選んだ参照はそのまま残し、確認欄を閉じました。");
            }catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}
            finally{Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }

    /// <summary>隠れた窓にも同じ名前の部品があるので、見えている物だけを選ぶときに使う。</summary>
    internal static bool IsShown(DependencyObject? Item){
        for(;Item!=null;Item=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(Item)){
            if(Item is UIElement{Visibility:Visibility.Collapsed}){return false;}
        }
        return true;
    }
    internal static IEnumerable<FrameworkElement> Descendants(FrameworkElement Root){
        yield return Root;
        IEnumerable<UIElement> Children=Root switch{
            Panel Panel=>Panel.Children,
            Border{Child:{} Child}=>[Child],
            ContentControl{Content:UIElement Content}=>[Content],
            _=>[]
        };
        foreach(var Child in Children.OfType<FrameworkElement>()){
            foreach(var Item in Descendants(Child)){yield return Item;}
        }
    }
}
