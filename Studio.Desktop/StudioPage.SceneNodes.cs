using AIGameEngine.Authoring;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace AIGameEngine.Studio;

/// <summary>シーン階層の下の操作。物と部品を足し、複製し、取り除く。</summary>
public sealed partial class StudioPage{
    private string SelectedNode()=>this.ActiveNodeId??throw new InvalidOperationException("対象の物を選択してください。");

    private void UpdateNodeTools(SceneEntry? Entry,IReadOnlyList<string> ComponentTypes){
        var HasNode=Entry!=null;
        var CanMutateNode=Entry?.Parent!=null;
        var HasComponents=HasNode&&ComponentTypes.Count>0;
        this.DuplicateNodeButton.Visibility=CanMutateNode?Visibility.Visible:Visibility.Collapsed;
        this.RemoveNodeButton.Visibility=CanMutateNode?Visibility.Visible:Visibility.Collapsed;
        this.AddComponentButton.Visibility=HasNode?Visibility.Visible:Visibility.Collapsed;
        this.RemoveComponentMenuItem.Visibility=HasComponents?Visibility.Visible:Visibility.Collapsed;
        this.RemoveComponentDivider.Visibility=HasComponents?Visibility.Visible:Visibility.Collapsed;
    }

    private FrameworkElement ScenePopupAnchor(object Sender)=>
        Sender is FrameworkElement Element&&Contains(this.MenuLayer,Element)?this.SceneMoreButton:(FrameworkElement)Sender;

    private void CreateScene(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Game=this.Game??throw new InvalidOperationException("ゲームを開いてください。");
        var Anchor=this.ScenePopupAnchor(Sender);
        var Name=new TextBox{PlaceholderText="場面の名前",Width=UiScale.Size(260)};
        AutomationProperties.SetName(Name,"場面の名前");
        var Make=Ui.PrimaryButton("plus","作成");
        AutomationProperties.SetName(Make,"場面を作成");
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        Panel.Children.Add(Ui.Line("cube","新しい場面"));
        Panel.Children.Add(Name);
        Panel.Children.Add(Make);
        var Popup=Ui.Flyout(Panel);
        Make.Click+=(_,_)=>this.Command(Make,()=>{
            this.SavePending();
            var Path_="Scenes/"+Name.Text+".json";
            var Text=SceneEditing.NewScene(this.SceneNamespace(Game),Name.Text);
            this.Workspace.Save(Game,Path_,Text,"new");
            this.LibraryFiles=this.Workspace.Inspect(Game).Files.ToArray();
            this.ApplyFileFilter(null);
            this.SelectFilePath(Path_);
            Popup.Hide();
        });
        Popup.ShowAt(Anchor);
    });

    /// <summary>場面の C# の名前空間。ゲームにある場面と同じにし、場面がなければゲームの名前を使う。</summary>
    private string SceneNamespace(string Game){
        foreach(var File in this.LibraryFiles.Where(IsScenePath)){
            if(System.Text.Json.Nodes.JsonNode.Parse(this.Workspace.Read(Game,File).Text)?["namespace"] is {} Found){return (string)Found!;}
        }
        return Game;
    }

    private void ChooseStartupOrder(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Anchor=this.ScenePopupAnchor(Sender);
        var Order=new TextBox{PlaceholderText="起動順（空なら指定なし）",Width=UiScale.Size(260),
            Text=System.Text.Json.Nodes.JsonNode.Parse(this.SceneForEdit().Text)?["startupOrder"]?.ToJsonString()??""};
        AutomationProperties.SetName(Order,"起動順");
        var Apply=Ui.PrimaryButton("check","反映");
        AutomationProperties.SetName(Apply,"起動順を反映");
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        Panel.Children.Add(Ui.Line("sliders","起動順"));
        Panel.Children.Add(Order);
        Panel.Children.Add(Apply);
        var Popup=Ui.Flyout(Panel);
        Apply.Click+=(_,_)=>this.Command(Apply,()=>{
            int? Value=null;
            if(Order.Text.Trim().Length>0){
                if(!int.TryParse(Order.Text,out var Number)){throw new InvalidOperationException("起動順は整数で入力してください。");}
                Value=Number;
            }
            var Scene=this.SceneForEdit();
            this.ShowSceneEdit(Scene,SceneEditing.SetStartupOrder(Scene,Value),this.ActiveNodeId??SceneEditing.Outline(Scene)[0].Id,"sliders","起動順を変更",Value?.ToString()??"指定なし");
            Popup.Hide();
        });
        Popup.ShowAt(Anchor);
    });

    private void AddEmptyNode(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Scene=this.SceneForEdit();
        var Parent=this.ActiveNodeId??SceneEditing.Outline(Scene)[0].Id;
        var ParentName=this.NodeDisplayName(Parent);
        var (Text,Id)=SceneEditing.AddNode(Scene,Parent,"新しい物");
        this.ShowSceneEdit(Scene,Text,Id,"plus","新しい物を追加",ParentName+" の子");
    });

    private void DuplicateSelectedNode(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Target=this.SelectedNode();
        var Name=this.NodeDisplayName(Target);
        var Scene=this.SceneForEdit();
        var (Text,Id)=SceneEditing.DuplicateNode(Scene,Target);
        this.ShowSceneEdit(Scene,Text,Id,"copy",Name+" を複製","ノード複製");
    });

    private void RemoveSelectedNode(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Target=this.SelectedNode();
        var Name=this.NodeDisplayName(Target);
        var Scene=this.SceneForEdit();
        var Parent=SceneEditing.Outline(Scene).Single(Entry=>Entry.Id==Target).Parent;
        var Text=SceneEditing.RemoveNode(Scene,Target);
        this.ShowSceneEdit(Scene,Text,Parent!,"trash",Name+" を削除","ノード削除");
    });

    private void ChooseComponent(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Target=this.SelectedNode();
        var Names=(this.Catalog??throw new InvalidOperationException("部品の一覧は、ゲームをビルドすると出ます。")).ComponentNames.ToArray();
        this.ChooseType(this.ScenePopupAnchor(Sender),"部品を追加",Names,Type=>{
            var Scene=this.SceneForEdit();
            var ShortType=Type[(Type.LastIndexOf('.')+1)..];
            this.ShowSceneEdit(Scene,SceneEditing.AddComponent(Scene,Target,Type),Target,"plus",this.NodeDisplayName(Target)+" に部品を追加",ShortType);
        });
    });

    private void ChooseRemovedComponent(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Target=this.SelectedNode();
        var Names=SceneEditing.ComponentTypes(this.SceneForEdit())[Target];
        this.ChooseType(this.ScenePopupAnchor(Sender),"部品を外す",Names,Type=>{
            var Scene=this.SceneForEdit();
            var ShortType=Type[(Type.LastIndexOf('.')+1)..];
            this.ShowSceneEdit(Scene,SceneEditing.RemoveComponent(Scene,Target,Type),Target,"trash",this.NodeDisplayName(Target)+" から部品を外す",ShortType);
        });
    });

    /// <summary>型名を、文字で絞り込んで 1 つ選ぶ。</summary>
    private void ChooseType(FrameworkElement Anchor,string Heading,IReadOnlyList<string> Names,Action<string> Chosen){
        var Search=new TextBox{PlaceholderText="部品を検索",Width=UiScale.Size(320)};
        AutomationProperties.SetName(Search,"部品を検索");
        var List=new ListView{Height=UiScale.Size(320),SelectionMode=ListViewSelectionMode.Single};
        AutomationProperties.SetName(List,"部品の一覧");
        void Fill()=>List.ItemsSource=Names.Where(Name=>Name.Contains(Search.Text,StringComparison.OrdinalIgnoreCase)).ToArray();
        Search.TextChanged+=(_,_)=>Fill();
        Fill();
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        Panel.Children.Add(Ui.Line("sliders",Heading));
        Panel.Children.Add(Search);
        Panel.Children.Add(List);
        var Popup=Ui.Flyout(Panel);
        List.SelectionChanged+=(_,_)=>{
            if(List.SelectedItem is not string Picked){return;}
            Popup.Hide();
            this.Command(Anchor,()=>Chosen(Picked));
        };
        Popup.ShowAt(Anchor);
    }
}
