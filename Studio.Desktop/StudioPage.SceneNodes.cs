using AIGameEngine.Authoring;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>シーン階層の下の操作。物と部品を足し、複製し、取り除く。</summary>
public sealed partial class StudioPage{
    private string SelectedNode()=>this.ActiveNodeId??throw new InvalidOperationException(T("対象の物を選択してください。","Select an object.","Selecciona un objeto.","请选择对象。","대상 개체를 선택하세요."));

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
        var Game=this.Game??throw new InvalidOperationException(T("ゲームを開いてください。","Open a game.","Abre un juego.","请打开游戏。","게임을 여세요."));
        var Anchor=this.ScenePopupAnchor(Sender);
        var Name=new TextBox{PlaceholderText=T("場面の名前","Scene name","Nombre de la escena","场景名称","씬 이름"),Width=UiScale.Size(260)};
        AutomationProperties.SetName(Name,T("場面の名前","Scene name","Nombre de la escena","场景名称","씬 이름"));
        var Make=Ui.PrimaryButton("plus",T("作成","Create","Crear","创建","만들기"));
        AutomationProperties.SetName(Make,T("場面を作成","Create scene","Crear escena","创建场景","씬 만들기"));
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        Panel.Children.Add(Ui.Line("cube",T("新しい場面","New scene","Escena nueva","新场景","새 씬")));
        Panel.Children.Add(Name);
        Panel.Children.Add(Make);
        var Popup=Ui.Flyout(Panel);
        Make.Click+=(_,_)=>this.Command(Make,()=>{
            this.SavePending();
            var Path_="Scenes/"+Name.Text+".json";
            var Text=SceneEditing.NewScene(this.SceneNamespace(Game),Name.Text);
            this.Workspace.Save(Game,Path_,Text,"new");
            this.LibraryFiles=this.Workspace.Inspect(Game).Files.ToArray();
            this.RefreshContent();
            this.OpenFile(Path_);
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
        var Order=new TextBox{PlaceholderText=T("起動順（空なら指定なし）","Startup order (empty: none)","Orden de inicio (vacío: ninguno)","启动顺序（空则不指定）","시작 순서(비우면 지정 안 함)"),Width=UiScale.Size(260),
            Text=System.Text.Json.Nodes.JsonNode.Parse(this.SceneForEdit().Text)?["startupOrder"]?.ToJsonString()??""};
        AutomationProperties.SetName(Order,T("起動順","Startup order","Orden de inicio","启动顺序","시작 순서"));
        var Apply=Ui.PrimaryButton("check",T("反映","Apply","Aplicar","应用","반영"));
        AutomationProperties.SetName(Apply,T("起動順を反映","Apply startup order","Aplicar orden de inicio","应用启动顺序","시작 순서 반영"));
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        Panel.Children.Add(Ui.Line("sliders",T("起動順","Startup order","Orden de inicio","启动顺序","시작 순서")));
        Panel.Children.Add(Order);
        Panel.Children.Add(Apply);
        var Popup=Ui.Flyout(Panel);
        Apply.Click+=(_,_)=>this.Command(Apply,()=>{
            int? Value=null;
            if(Order.Text.Trim().Length>0){
                if(!int.TryParse(Order.Text,out var Number)){throw new InvalidOperationException(T("起動順は整数で入力してください。","Enter the startup order as a whole number.","El orden de inicio debe ser un número entero.","启动顺序请输入整数。","시작 순서는 정수로 입력하세요."));}
                Value=Number;
            }
            var Scene=this.SceneForEdit();
            this.ShowSceneEdit(Scene,SceneEditing.SetStartupOrder(Scene,Value),this.ActiveNodeId??SceneEditing.Outline(Scene)[0].Id,"sliders",T("起動順を変更","Change startup order","Cambiar orden de inicio","更改启动顺序","시작 순서 변경"),Value?.ToString()??T("指定なし","Not set","Sin especificar","未指定","지정 없음"));
            Popup.Hide();
        });
        Popup.ShowAt(Anchor);
    });

    private void AddEmptyNode(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Scene=this.SceneForEdit();
        var Parent=this.ActiveNodeId??SceneEditing.Outline(Scene)[0].Id;
        var ParentName=this.NodeDisplayName(Parent);
        var (Text,Id)=SceneEditing.AddNode(Scene,Parent,T("新しい物","New object","Objeto nuevo","新对象","새 오브젝트"));
        this.ShowSceneEdit(Scene,Text,Id,"plus",T("新しい物を追加","Add new object","Añadir objeto nuevo","添加新对象","새 개체 추가"),T($"{ParentName} の子",$"Child of {ParentName}",$"Hijo de {ParentName}",$"{ParentName} 的子对象",$"{ParentName}의 자식"));
    });

    private void DuplicateSelectedNode(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Target=this.SelectedNode();
        var Name=this.NodeDisplayName(Target);
        var Scene=this.SceneForEdit();
        var (Text,Id)=SceneEditing.DuplicateNode(Scene,Target);
        this.ShowSceneEdit(Scene,Text,Id,"copy",T($"{Name} を複製",$"Duplicate {Name}",$"Duplicar {Name}",$"复制 {Name}",$"{Name} 복제"),T("ノード複製","Duplicate node","Duplicar nodo","复制节点","노드 복제"));
    });

    private void RemoveSelectedNode(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Target=this.SelectedNode();
        var Name=this.NodeDisplayName(Target);
        var Scene=this.SceneForEdit();
        var Parent=SceneEditing.Outline(Scene).Single(Entry=>Entry.Id==Target).Parent;
        var Text=SceneEditing.RemoveNode(Scene,Target);
        this.ShowSceneEdit(Scene,Text,Parent!,"trash",T($"{Name} を削除",$"Delete {Name}",$"Borrar {Name}",$"删除 {Name}",$"{Name} 삭제"),T("ノード削除","Delete node","Borrar nodo","删除节点","노드 삭제"));
    });

    private void ChooseComponent(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Target=this.SelectedNode();
        var Names=(this.Catalog??throw new InvalidOperationException(T("部品の一覧は、ゲームをビルドすると出ます。","Build the game to see the component list.","La lista de componentes aparece al compilar el juego.","构建游戏后会显示部件列表。","부품 목록은 게임을 빌드하면 나옵니다."))).ComponentNames.ToArray();
        this.ChooseType(this.ScenePopupAnchor(Sender),T("部品を追加","Add component","Añadir componente","添加部件","부품 추가"),Names,Type=>{
            var Scene=this.SceneForEdit();
            var ShortType=Type[(Type.LastIndexOf('.')+1)..];
            this.ShowSceneEdit(Scene,SceneEditing.AddComponent(Scene,Target,Type),Target,"plus",this.NodeDisplayName(Target)+T(" に部品を追加"," · add component"," · añadir componente"," · 添加部件"," · 부품 추가"),ShortType);
        });
    });

    private void ChooseRemovedComponent(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Target=this.SelectedNode();
        var Names=SceneEditing.ComponentTypes(this.SceneForEdit())[Target];
        this.ChooseType(this.ScenePopupAnchor(Sender),T("部品を外す","Remove component","Quitar componente","移除部件","부품 제거"),Names,Type=>{
            var Scene=this.SceneForEdit();
            var ShortType=Type[(Type.LastIndexOf('.')+1)..];
            this.ShowSceneEdit(Scene,SceneEditing.RemoveComponent(Scene,Target,Type),Target,"trash",this.NodeDisplayName(Target)+T(" から部品を外す"," · remove component"," · quitar componente"," · 移除部件"," · 부품 제거"),ShortType);
        });
    });

    /// <summary>型名を、文字で絞り込んで 1 つ選ぶ。</summary>
    private void ChooseType(FrameworkElement Anchor,string Heading,IReadOnlyList<string> Names,Action<string> Chosen){
        var Search=new TextBox{PlaceholderText=T("部品を検索","Search components","Buscar componentes","搜索部件","부품 검색"),Width=UiScale.Size(320)};
        AutomationProperties.SetName(Search,T("部品を検索","Search components","Buscar componentes","搜索部件","부품 검색"));
        var List=new ListView{Height=UiScale.Size(320),SelectionMode=ListViewSelectionMode.Single};
        AutomationProperties.SetName(List,T("部品の一覧","Component list","Lista de componentes","部件列表","부품 목록"));
        //訳のある部品は「訳  型名」と出し、訳でも型名でも探せる。
        var Entries=Names.Select(Type=>{
            var Label=this.Catalog?.Component(Type)?.Label??ComponentCatalog.LabelOf(Type);
            return new ComponentChoice(Type,Label==Type[(Type.LastIndexOf('.')+1)..]?Type:Label+"  "+Type);
        }).ToArray();
        void Fill()=>List.ItemsSource=Entries.Where(Entry=>Entry.Text.Contains(Search.Text,StringComparison.OrdinalIgnoreCase)).ToArray();
        Search.TextChanged+=(_,_)=>Fill();
        Fill();
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        Panel.Children.Add(Ui.Line("sliders",Heading));
        Panel.Children.Add(Search);
        Panel.Children.Add(List);
        var Popup=Ui.Flyout(Panel);
        List.SelectionChanged+=(_,_)=>{
            if(List.SelectedItem is not ComponentChoice Picked){return;}
            Popup.Hide();
            this.Command(Anchor,()=>Chosen(Picked.Type));
        };
        Popup.ShowAt(Anchor);
    }
}
/// <summary>部品を選ぶ一覧の 1 行。画面には <see cref="Text"/> を出す。</summary>
internal sealed record ComponentChoice(string Type,string Text){
    public override string ToString()=>this.Text;
}
