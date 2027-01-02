using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Import.Gltf;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

public sealed partial class BrowserFilesPane{
    private bool IsScene=>this.Current is {} Doc&&ChangeDescription.IsScene(Doc.Path);
    private Document SceneDraft()=>this.Current! with{Text=this.Editor.Text};
    private SceneEntry? SelectedNode=>(this.SceneNodes.SelectedItem as ListViewItem)?.Tag as SceneEntry;
    private string? ComponentType=>(this.Components.SelectedItem as ComboBoxItem)?.Tag as string;
    private string? MemberName=>this.Members.SelectedItem as string;
    private JsonObject? NodeComponents;
    private JsonObject? CurrentMembers;
    private readonly Dictionary<string,ImportedScene> PreviewModels=new(StringComparer.Ordinal);
    /// <summary>プロジェクトにある場面の、パスと中身。編集中の場面が、ほかの場面を置いているときだけ読む。</summary>
    private readonly Dictionary<string,string> PreviewScenes=new(StringComparer.Ordinal);
    private string? LastPreviewPath;
    private string? PreviewedScenePath;
    private string? PendingSelection;
    internal event Action<Document,ScenePreviewGeometry,int,bool>? PreviewReady;

    private void SetSceneAvailable(){
        this.SceneMode.Visibility=this.IsScene?Visibility.Visible:Visibility.Collapsed;
        this.Preview.Visibility=this.SceneMode.Visibility;
        this.PendingSelection=null;
        this.SceneMode.IsChecked=false;
        this.ScenePanel.Visibility=Visibility.Collapsed;
        this.Editor.Visibility=Visibility.Visible;
    }

    private void ToggleScene(object Sender,RoutedEventArgs Args){
        if(this.Busy){return;}
        try{
            this.ScenePanel.Visibility=this.SceneMode.IsChecked==true?Visibility.Visible:Visibility.Collapsed;
            this.Editor.Visibility=this.SceneMode.IsChecked==true?Visibility.Collapsed:Visibility.Visible;
            if(this.SceneMode.IsChecked==true){this.LoadHierarchy(this.PendingSelection??this.SelectedNode?.Id);}
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.SetSceneAvailable();
            this.Status.Text=Error.Message;
        }
    }

    private async void PreviewScene(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(!this.IsScene){return;}
        await this.UpdateScenePreview(this.SceneDraft(),this.SelectedNode?.Id??this.PendingSelection,OpenViewport:true);
    });

    private async Task UpdateScenePreview(Document Draft,string? Id,bool OpenViewport){
        if(this.LastPreviewPath!=Draft.Path){
            this.PreviewModels.Clear();
            this.LastPreviewPath=Draft.Path;
        }
        var Segments=Draft.Path.Split('/');
        var Scenes=Array.FindLastIndex(Segments,Name=>Name.Equals("Scenes",StringComparison.OrdinalIgnoreCase));
        var Prefix=Scenes>0?string.Join('/',Segments.Take(Scenes))+"/":"";
        this.PreviewScenes.Clear();
        if(SceneComposition.UsesScenes(Draft.Text)){
            foreach(var Path in (await BrowserProjectStorage.List()).Where(Path=>Path.StartsWith(Prefix+"Scenes/",StringComparison.OrdinalIgnoreCase)&&Path.EndsWith(".json",StringComparison.OrdinalIgnoreCase))){
                this.PreviewScenes.Add(Path,(await BrowserProjectStorage.Read(Path)).Text);
            }
        }
        var Paths=ScenePreviewGeometry.MeshAssets(SceneComposition.Expand(Draft.Text,this.PreviewScenes));
        foreach(var Path in Paths){
            if(this.PreviewModels.ContainsKey(Path)||!Path.EndsWith(".glb",StringComparison.OrdinalIgnoreCase)){continue;}
            var Relative=Path.Replace('\\','/');
            if(Relative.Split('/').Any(Name=>Name is "" or "." or ".."||Name.Contains(':'))){continue;}
            if(await BrowserProjectStorage.ReadModel(Prefix+Relative) is {} Bytes){
                using var Model=new MemoryStream(Bytes,writable:false);
                if(GltfImporter.ImportGlbScene(Model).Scene is {} Imported){this.PreviewModels.Add(Path,Imported);}
            }
        }
        this.DisplayPreview(Draft,Id,OpenViewport);
    }

    private void DisplayPreview(Document Draft,string? Id,bool OpenViewport){
        var Geometry=ScenePreviewGeometry.Read(SceneComposition.Expand(Draft.Text,this.PreviewScenes),Path=>this.PreviewModels.GetValueOrDefault(Path),CancellationToken.None);
        this.PreviewReady?.Invoke(Draft,Geometry,Array.IndexOf(Geometry.Nodes,Id),OpenViewport);
        this.PreviewedScenePath=Draft.Path;
        if(OpenViewport){this.Status.Text=T($"プレビュー · 未読み込みモデル {Geometry.MissingAssets}",$"Preview · models not loaded: {Geometry.MissingAssets}",$"Vista previa · modelos sin cargar: {Geometry.MissingAssets}",$"预览 · 未加载的模型 {Geometry.MissingAssets}",$"미리보기 · 불러오지 않은 모델 {Geometry.MissingAssets}");}
    }

    internal void ApplyViewportTransform(Document PreviewDoc,string Id,string Member,JsonElement Value){
        // 保存でリビジョンだけが更新されても、同じシーン内容のプレビューは有効。
        if(this.Busy||this.Current?.Path!=PreviewDoc.Path||this.Editor.Text!=PreviewDoc.Text){
            throw new IOException(T("作業中のシーンが変わりました。ファイル画面からプレビューを開き直してください。","The scene being edited has changed. Reopen the preview from the Files screen.","La escena en edición ha cambiado. Vuelva a abrir la vista previa desde la pantalla de archivos.","正在编辑的场景已更改。请从文件画面重新打开预览。","작업 중인 씬이 바뀌었습니다. 파일 화면에서 미리보기를 다시 여세요."));
        }
        this.Editor.Text=SceneEditing.SetTransform(this.SceneDraft(),Id,Member,Value);
        this.SelectFromViewport(Id);
        this.DisplayPreview(this.SceneDraft(),Id,OpenViewport:false);
    }

    internal void SelectFromViewport(string Id){
        if(this.Current?.Path!=this.LastPreviewPath){return;}
        this.PendingSelection=Id;
        if(this.SceneMode.IsChecked==true){
            try{
                this.LoadHierarchy(Id);
                this.Status.Text=T("3D ビューポートで選択したノードを表示しています。","Showing the selected node in the 3D viewport.","Mostrando el nodo seleccionado en la vista 3D.","正在 3D 视口中显示所选节点。","3D 뷰포트에 선택한 노드를 표시하고 있습니다.");
            }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.Status.Text=Error.Message;}
        }
    }

    private void LoadHierarchy(string? Selection){
        var Outline=SceneEditing.Outline(this.SceneDraft());
        var Depths=new Dictionary<string,int>(StringComparer.Ordinal);
        this.SceneNodes.Items.Clear();
        ListViewItem? Selected=null;
        foreach(var Node in Outline){
            var Depth=Node.Parent==null?0:Depths[Node.Parent]+1;
            Depths.Add(Node.Id,Depth);
            var Row=new ListViewItem{Content=new TextBlock{Text=Node.Name,Margin=new Thickness(Math.Min(Depth,8)*12,0,0,0)},Tag=Node};
            this.SceneNodes.Items.Add(Row);
            if(Node.Id==Selection){Selected=Row;}
        }
        this.SceneNodes.SelectedItem=Selected??this.SceneNodes.Items.FirstOrDefault();
        if(Selected!=null){this.SceneNodes.ScrollIntoView(Selected);}
    }

    private void NodeSelected(object Sender,SelectionChangedEventArgs Args){
        this.NodeComponents=null;
        this.Components.Items.Clear();
        this.AddCollider.IsEnabled=false;
        try{
            this.NodeComponents=this.SelectedNode is {} Node?SceneEditing.Inspect(this.SceneDraft(),Node.Id):null;
            this.AddCollider.IsEnabled=this.SelectedNode!=null;
            if(this.NodeComponents?["components"] is JsonArray Items){
                foreach(var Item in Items.OfType<JsonObject>()){
                    if(Item["type"] is JsonValue TypeValue&&TypeValue.TryGetValue<string>(out var Type)&&!string.IsNullOrWhiteSpace(Type)){
                        this.Components.Items.Add(new ComboBoxItem{Content=Type[(Type.LastIndexOf('.')+1)..],Tag=Type});
                    }
                }
            }
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.Status.Text=Error.Message;}
        if(this.Components.Items.Count>0){this.Components.SelectedIndex=0;}
        else{this.LoadMembers();}
    }

    private void ComponentSelected(object Sender,SelectionChangedEventArgs Args)=>this.LoadMembers();

    private void LoadMembers(){
        this.CurrentMembers=(this.NodeComponents?["components"] as JsonArray)?.OfType<JsonObject>()
            .FirstOrDefault(C=>C["type"] is JsonValue Value&&Value.TryGetValue<string>(out var Type)&&Type==this.ComponentType)?["members"] as JsonObject;
        this.Members.ItemsSource=this.CurrentMembers?.Select(Member=>Member.Key).ToArray();
        if(this.Members.Items.Count>0){this.Members.SelectedIndex=0;}
        else{this.ShowMember();}
    }

    private void MemberSelected(object Sender,SelectionChangedEventArgs Args)=>this.ShowMember();

    private void ShowMember(){
        var Editable=this.MemberName is not null&&this.CurrentMembers!=null;
        this.MemberValue.IsReadOnly=!Editable;
        this.ApplyMember.IsEnabled=Editable;
        this.MemberValue.Text=Editable?this.CurrentMembers![this.MemberName!]?.ToJsonString(new JsonSerializerOptions{WriteIndented=true})??"null":"";
    }

    private void ApplySceneMember(object Sender,RoutedEventArgs Args)=>this.EditScene(()=>{
        if(this.SelectedNode is not {} Node||this.ComponentType is not {} Type||this.MemberName is not {} Member){return;}
        var Value=JsonNode.Parse(this.MemberValue.Text);
        var Previous=this.CurrentMembers![Member];
        if(Previous!=null&&(Value==null||Previous.GetValueKind()!=Value.GetValueKind()
            &&!(Previous.GetValueKind() is JsonValueKind.True or JsonValueKind.False&&Value.GetValueKind() is JsonValueKind.True or JsonValueKind.False))){
            throw new InvalidDataException(T("プロパティと同じ種類の JSON 値を入力してください。","Enter a JSON value of the same kind as the property.","Introduzca un valor JSON del mismo tipo que la propiedad.","请输入与属性类型相同的 JSON 值。","속성과 같은 종류의 JSON 값을 입력하세요."));
        }
        this.Editor.Text=SceneEditing.EditMembers(this.SceneDraft(),Node.Id,[new(Type,Member,Previous,Value)]);
        this.LoadHierarchy(Node.Id);
        this.Components.SelectedItem=this.Components.Items.OfType<ComboBoxItem>().FirstOrDefault(Item=>(string?)Item.Tag==Type);
        this.Members.SelectedItem=Member;
    });

    private void AddSceneFloor(object Sender,RoutedEventArgs Args)=>this.EditScene(()=>{
        var (Text,Id)=SceneEditing.AddFloor(this.SceneDraft());
        this.Editor.Text=Text;
        this.LoadHierarchy(Id);
    });

    private void AddSceneCollider(object Sender,RoutedEventArgs Args)=>this.EditScene(()=>{
        if(this.SelectedNode is not {} Node){return;}
        this.Editor.Text=SceneEditing.AddBoxCollider(this.SceneDraft(),Node.Id);
        this.LoadHierarchy(Node.Id);
    });

    private void EditScene(Action Change){
        if(this.Busy){return;}
        try{
            Change();
            this.Status.Text=T("編集内容を反映しました。保存すると作業フォルダーに書き込みます。","Edit applied. Save to write it to the work folder.","Cambio aplicado. Guarde para escribirlo en la carpeta de trabajo.","已应用编辑内容。保存后写入工作文件夹。","편집 내용을 반영했습니다. 저장하면 작업 폴더에 기록됩니다.");
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.Status.Text=Error.Message;}
    }
}
