using AIGameEngine.Authoring;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace AIGameEngine.Studio;

/// <summary>シーン階層の下の操作。物と部品を足し、複製し、取り除く。</summary>
public sealed partial class StudioPage {
    private string SelectedNode()=>this.ActiveNodeId??throw new InvalidOperationException("対象の物を選択してください。");

    private void AddEmptyNode(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Scene=this.SceneForEdit();
        var Parent=this.ActiveNodeId??SceneEditing.Outline(Scene)[0].Id;
        var (Text,Id)=SceneEditing.AddNode(Scene,Parent,"新しい物");
        this.ShowSceneEdit(Scene,Text,Id);
    });

    private void DuplicateSelectedNode(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Target=this.SelectedNode();
        var Scene=this.SceneForEdit();
        var (Text,Id)=SceneEditing.DuplicateNode(Scene,Target);
        this.ShowSceneEdit(Scene,Text,Id);
    });

    private void RemoveSelectedNode(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Target=this.SelectedNode();
        var Scene=this.SceneForEdit();
        var Parent=SceneEditing.Outline(Scene).Single(Entry=>Entry.Id==Target).Parent;
        var Text=SceneEditing.RemoveNode(Scene,Target);
        this.ShowSceneEdit(Scene,Text,Parent!);
    });

    private void ChooseComponent(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Target=this.SelectedNode();
        var Names=(this.Catalog??throw new InvalidOperationException("部品の一覧は、ゲームをビルドすると出ます。")).ComponentNames.ToArray();
        this.ChooseType((FrameworkElement)Sender,Names,Type=>{
            var Scene=this.SceneForEdit();
            this.ShowSceneEdit(Scene,SceneEditing.AddComponent(Scene,Target,Type),Target);
        });
    });

    private void ChooseRemovedComponent(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Target=this.SelectedNode();
        var Names=SceneEditing.ComponentTypes(this.SceneForEdit())[Target];
        this.ChooseType((FrameworkElement)Sender,Names,Type=>{
            var Scene=this.SceneForEdit();
            this.ShowSceneEdit(Scene,SceneEditing.RemoveComponent(Scene,Target,Type),Target);
        });
    });

    /// <summary>型名を、文字で絞り込んで 1 つ選ぶ。</summary>
    private void ChooseType(FrameworkElement Anchor,IReadOnlyList<string> Names,Action<string> Chosen){
        var Search=new TextBox{PlaceholderText="部品を検索",Width=320};
        AutomationProperties.SetName(Search,"部品を検索");
        var List=new ListView{Height=320,IsItemClickEnabled=true,SelectionMode=ListViewSelectionMode.None};
        AutomationProperties.SetName(List,"部品の一覧");
        void Fill()=>List.ItemsSource=Names.Where(Name=>Name.Contains(Search.Text,StringComparison.OrdinalIgnoreCase)).ToArray();
        Search.TextChanged+=(_,_)=>Fill();
        Fill();
        var Panel=new StackPanel{Spacing=4};
        Panel.Children.Add(Search);
        Panel.Children.Add(List);
        var Popup=new Flyout{Content=Panel};
        List.ItemClick+=(_,Click)=>{
            Popup.Hide();
            this.Command(Anchor,()=>Chosen((string)Click.ClickedItem));
        };
        Popup.ShowAt(Anchor);
    }
}
