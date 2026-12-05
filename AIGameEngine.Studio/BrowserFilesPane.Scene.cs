using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Import.Gltf;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace AIGameEngine.Studio;
public sealed partial class BrowserFilesPane{
    private readonly SceneEditHistory SceneHistory=new();
    private void UpdateSceneHistoryControls(bool Ready){
        var Visible=Visibility.Collapsed;
        if(this.IsScene){
            Visible=Visibility.Visible;
        }
        this.UndoScene.Visibility=Visible;
        this.RedoScene.Visibility=Visible;
        this.UndoScene.IsEnabled=Ready&&this.IsScene&&this.SceneHistory.CanUndo(this.Editor.Text);
        this.RedoScene.IsEnabled=Ready&&this.IsScene&&this.SceneHistory.CanRedo(this.Editor.Text);
    }
    private void SceneEditorChanged(object Sender,TextChangedEventArgs Args){
        if(this.Initialized){this.UpdateSceneHistoryControls(!this.Busy);}
    }
    private void SetSceneDraft(Document Before,string Text,string?Selection){
        this.SceneHistory.Record(Before.Text,Text,this.SelectedNode?.Id,Selection);
        this.PendingSelection=Selection;
        this.Editor.Text=Text;
        this.UpdateSceneHistoryControls(this.Initialized&&!this.Busy);
    }
    private void UndoSceneEdit(object Sender,RoutedEventArgs Args)=>this.ReplaySceneEdit(false);
    private void RedoSceneEdit(object Sender,RoutedEventArgs Args)=>this.ReplaySceneEdit(true);
    private void ReplaySceneEdit(bool Forward){
        var 知らせ="シーン編集を元に戻しました。";
        if(Forward){
            知らせ="シーン編集をやり直しました。";
        }
        this.EditScene(()=>{
            if(this.SceneHistory.Move(this.Editor.Text,Forward)is not{}Draft){return;}
            this.PendingSelection=Draft.Selection;
            this.Editor.Text=Draft.Text;
            this.UpdateSceneHistoryControls(this.Initialized);
            if(this.SceneMode.IsChecked==true){this.LoadHierarchy(Draft.Selection);}
        },知らせ);
    }
    private void RefreshEditedScenePreview(){
        if(this.Current?.Path is{}Path&&Path==this.PreviewedScenePath){
            this.DisplayPreview(this.SceneDraft(),this.SelectedNode?.Id??this.PendingSelection,OpenViewport:false);
        }
    }
    private bool IsScene=>this.Current is{}Doc&&ChangeDescription.IsScene(Doc.Path);
    private Document SceneDraft()=>this.Current!with{Text=this.Editor.Text};
    private SceneEntry?SelectedNode=>(this.SceneNodes.SelectedItem as ListViewItem)?.Tag as SceneEntry;
    private string?ComponentType=>(this.Components.SelectedItem as ComboBoxItem)?.Tag as string;
    private string?MemberName=>this.Members.SelectedItem as string;
    private JsonObject?NodeComponents;
    private JsonObject?CurrentMembers;
    private readonly Dictionary<string,ImportedScene>PreviewModels=new(StringComparer.Ordinal);
    private string?LastPreviewPath;
    private string?PreviewedScenePath;
    private string?PendingSelection;
    private(Document Scene,string Id,System.Numerics.Vector3 Position)?PlacementSurface;
    internal event Action<Document,ScenePreviewGeometry,int,bool>?PreviewReady;
    internal event Action<string?>?PreviewSelectionChanged;
    private void SetSceneAvailable(){
        this.PlacementSurface=null;
        string?シーンのパス=null;
        if(this.IsScene){
            シーンのパス=this.Current!.Path;
        }
        this.SceneHistory.Open(null,シーンのパス);
        this.UpdateSceneHistoryControls(this.Initialized&&!this.Busy);
        if(this.IsScene){
            this.SceneMode.Visibility=Visibility.Visible;
        }else{
            this.SceneMode.Visibility=Visibility.Collapsed;
        }
        this.Preview.Visibility=this.SceneMode.Visibility;
        this.UpdatePlaceModelButton(this.Initialized&&!this.Busy);
        this.PendingSelection=null;
        this.NodeComponents=null;
        this.ScenePartsBox.Items.Clear();
        this.SceneMode.IsChecked=false;
        this.UpdateRightView();
    }
    private void ToggleScene(object Sender,RoutedEventArgs Args){
        if(this.Busy){return;}
        try{
            this.UpdateRightView();
            if(this.SceneMode.IsChecked==true){this.LoadHierarchy(this.PendingSelection??this.SelectedNode?.Id);}
        }catch(Exception Error){
            this.SetSceneAvailable();
            this.Status.Text=Error.Message;
        }
    }
    private async void PreviewScene(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(!this.IsScene){return;}
        if(this.SceneMode.IsChecked!=true){
            this.SceneMode.IsChecked=true;
            this.UpdateRightView();
            this.LoadHierarchy(this.PendingSelection);
        }
        await this.UpdateScenePreview(this.SceneDraft(),this.SelectedNode?.Id??this.PendingSelection,OpenViewport:true);
    });
    private async Task UpdateScenePreview(Document Draft,string?Id,bool OpenViewport){
        if(this.LastPreviewPath!=Draft.Path){
            this.PreviewModels.Clear();
            this.LastPreviewPath=Draft.Path;
        }
        var Prefix=SceneProjectPrefix(Draft.Path);
        var Paths=ScenePreviewGeometry.MeshAssets(Draft.Text);
        foreach(var Path in Paths){
            if(this.PreviewModels.ContainsKey(Path)||!Path.EndsWith(".glb",StringComparison.OrdinalIgnoreCase)){continue;}
            var Relative=Path.Replace('\\','/');
            if(Relative.Split('/').Any(Name=>Name is""or"."or".."||Name.Contains(':'))){continue;}
            if(await BrowserProjectStorage.ReadModel(Prefix+Relative)is{}Bytes){
                using var Model=new MemoryStream(Bytes,writable:false);
                if(GltfImporter.ImportGlbScene(Model).Scene is{}Imported){this.PreviewModels.Add(Path,Imported);}
            }
        }
        this.DisplayPreview(Draft,Id,OpenViewport);
    }
    private static string SceneProjectPrefix(string Path){
        var Segments=Path.Split('/');
        var Scenes=Array.FindLastIndex(Segments,Name=>Name.Equals("Scenes",StringComparison.OrdinalIgnoreCase));
        if(Scenes>0){
            return string.Join('/',Segments.Take(Scenes))+"/";
        }else{
            return"";
        }
    }
    private void DisplayPreview(Document Draft,string?Id,bool OpenViewport){
        var Geometry=ScenePreviewGeometry.Read(Draft.Text,Path=>this.PreviewModels.GetValueOrDefault(Path));
        this.PreviewReady?.Invoke(Draft,Geometry,Array.IndexOf(Geometry.Nodes,Id),OpenViewport);
        this.PreviewedScenePath=Draft.Path;
        if(OpenViewport){this.Status.Text=$"プレビュー · 未読み込みモデル {Geometry.MissingAssets}";}
    }
    internal void ApplyViewportTransform(Document PreviewDoc,string Id,string Member,JsonElement Value){
        // 保存でリビジョンだけが更新されても、同じシーン内容のプレビューは有効。
        if(this.Busy||this.Current?.Path!=PreviewDoc.Path||this.Editor.Text!=PreviewDoc.Text){
            throw new IOException("作業中のシーンが変わりました。ファイル画面からプレビューを開き直してください。");
        }
        var Before=this.SceneDraft();
        this.SetSceneDraft(Before,AIGameEngine.Editor.SceneGizmo.ApplyEdit(Before,Id,Member,Value),Id);
        this.SelectFromViewport(Id);
        this.DisplayPreview(this.SceneDraft(),Id,OpenViewport:false);
    }
    internal void SurfacePicked(Document Scene,string?Id,System.Numerics.Vector3 Position){
        this.PlacementSurface=null;
        if(Id==null||this.Current?.Path!=Scene.Path||this.Editor.Text!=Scene.Text){return;}
        this.SelectFromViewport(Id);
        this.PlacementSurface=(Scene,Id,Position);
    }
    private void SelectFromViewport(string Id){
        if(this.Current?.Path!=this.LastPreviewPath){return;}
        this.PendingSelection=Id;
        if(this.SceneMode.IsChecked!=true){
            this.SceneMode.IsChecked=true;
            this.UpdateRightView();
        }
        if(this.SceneMode.IsChecked==true){
            try{
                this.LoadHierarchy(Id);
                this.Status.Text="3D ビューポートで選択したノードを表示しています。";
            }catch(Exception Error){this.Status.Text=Error.Message;}
        }
    }
    private void LoadHierarchy(string?Selection){
        var Outline=SceneEditing.Outline(this.SceneDraft());
        var Depths=new Dictionary<string,int>(StringComparer.Ordinal);
        this.SceneNodes.Items.Clear();
        ListViewItem?Selected=null;
        foreach(var Node in Outline){
            var Depth=0;
            if(Node.Parent!=null){
                Depth=Depths[Node.Parent]+1;
            }
            Depths.Add(Node.Id,Depth);
            var Row=new ListViewItem{Content=new TextBlock{Text=Node.Name,Margin=new Thickness(Math.Min(Depth,8)*12,0,0,0)},
                Style=(Style)this.Resources["CompactBrowserListRow"],Tag=Node};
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
        this.AddMetaballEmitterButton.IsEnabled=false;
        this.DistanceJointButton.IsEnabled=false;
        this.SetCollisionMeshButton.IsEnabled=false;
        this.ManualSunButton.Visibility=Visibility.Collapsed;
        try{
            if(this.SelectedNode is{}Node){
                this.NodeComponents=SceneEditing.Inspect(this.SceneDraft(),Node.Id);
            }else{
                this.NodeComponents=null;
            }
            this.AddCollider.IsEnabled=this.SelectedNode!=null;
            this.SetCollisionMeshButton.IsEnabled=this.NodeComponents is{}Data&&SceneEditing.CanSetCollisionMesh(Data);
            this.DistanceJointButton.IsEnabled=this.SelectedNode is{}Owner&&SceneEditing.DistanceJointTargets(this.SceneDraft(),Owner.Id).Length!=0;
            if(this.NodeComponents is{}JointOwner&&SceneEditing.HasDistanceJoint(JointOwner)){
                this.DistanceJointButton.Content="ジョイントの接続先を変更";
            }else{
                this.DistanceJointButton.Content="距離ジョイントを追加";
            }
            if(this.NodeComponents?["components"]is JsonArray Items){
                foreach(var Item in Items.OfType<JsonObject>()){
                    if((string?)Item["type"]==SceneEditing.SunPositionType&&Item["members"]?["Mode"]?.ToString()=="Geographic"){
                        this.ManualSunButton.Visibility=Visibility.Visible;
                    }
                    if(Item["type"]is JsonValue TypeValue&&TypeValue.TryGetValue<string>(out var Type)&&!string.IsNullOrWhiteSpace(Type)){
                        if(Type==ComponentForms.MetaballSurfaceType){this.AddMetaballEmitterButton.IsEnabled=true;}
                        this.Components.Items.Add(new ComboBoxItem{Content=Type[(Type.LastIndexOf('.')+1)..],Tag=Type});
                    }
                }
            }
        }catch(Exception Error){this.Status.Text=Error.Message;}
        if(this.Components.Items.Count>0){this.Components.SelectedIndex=0;}else{this.LoadMembers();}
        this.UpdateScenePartControls(this.Initialized&&!this.Busy);
        if(this.Current?.Path==this.PreviewedScenePath){this.PreviewSelectionChanged?.Invoke(this.SelectedNode?.Id);}
    }
    private void ComponentSelected(object Sender,SelectionChangedEventArgs Args)=>this.LoadMembers();
    private void AddSceneSunAndSky(object Sender,RoutedEventArgs Args){
        try{
            var Before=this.SceneDraft();
            var(Text,Id)=SceneEditing.AddSunAndSky(Before,this.SelectedNode?.Id);
            if(Text!=Before.Text){this.SetSceneDraft(Before,Text,Id);}else{this.LoadHierarchy(Id);}
        }catch(Exception Error){this.Status.Text=Error.Message;}
    }
    private void SwitchSunToManual(object Sender,RoutedEventArgs Args){
        if(this.SelectedNode is not{}Node){return;}
        try{
            var Before=this.SceneDraft();
            var Solar=(SceneEditing.Inspect(Before,Node.Id)["components"]as JsonArray)?.OfType<JsonObject>()
                .FirstOrDefault(Item=>(string?)Item["type"]==SceneEditing.SunPositionType);
            if(Solar==null||!SceneEditing.TryReadSunAngles(Solar["members"],out var Angles)){
                this.Status.Text="太陽の日時・場所を確認してください。";
                return;
            }
            using var Value=JsonDocument.Parse(new JsonObject{
                ["Mode"]="Manual",["AzimuthDegrees"]=Angles.AzimuthDegrees,["ElevationDegrees"]=Angles.ElevationDegrees,
            }.ToJsonString());
            var Text=AIGameEngine.Editor.SceneGizmo.ApplyEdit(Before,Node.Id,SceneEditing.SunPositionType+"/Direction",Value.RootElement);
            this.SetSceneDraft(Before,Text,Node.Id);
        }catch(Exception Error){this.Status.Text=Error.Message;}
    }
    private void LoadMembers(){
        this.CurrentMembers=(this.NodeComponents?["components"]as JsonArray)?.OfType<JsonObject>()
            .FirstOrDefault(C=>C["type"]is JsonValue Value&&Value.TryGetValue<string>(out var Type)&&Type==this.ComponentType)?["members"]as JsonObject;
        var Keys=this.CurrentMembers?.Select(Member=>Member.Key)??Enumerable.Empty<string>();
        if(this.ComponentType==ComponentForms.LocomotionType){
            this.CurrentMembers??=new JsonObject();
            Keys=Keys.Concat(ComponentForms.LocomotionPlaybackFields.Select(Field=>Field.Member)).Distinct(StringComparer.Ordinal);
        }
        this.Members.ItemsSource=Keys.ToArray();
        if(this.Members.Items.Count>0){this.Members.SelectedIndex=0;}else{this.ShowMember();}
    }
    private void MemberSelected(object Sender,SelectionChangedEventArgs Args)=>this.ShowMember();
    private sealed record NumericInput(string[]Path,JsonNode Original,TextBox Box,string OriginalText);
    private readonly List<NumericInput>NumericInputs=[];
    private void ShowMember(bool RetainInput=false){
        var Editable=this.MemberName is not null&&this.CurrentMembers!=null;
        this.MemberValue.IsReadOnly=!Editable;
        this.ApplyMember.IsEnabled=Editable;
        JsonNode?Value=null;
        if(Editable){
            Value=this.CurrentMembers![this.MemberName!]??this.PlaybackDefault(this.MemberName!);
        }
        Dictionary<string,string>?Edits=null;
        if(RetainInput){
            Edits=this.NumericInputs.Where(Input=>Input.Box.Text!=Input.OriginalText)
                .ToDictionary(Input=>string.Join(".",Input.Path),Input=>Input.Box.Text);
        }
        this.NumericInputs.Clear();
        this.NumericMemberFields.Children.Clear();
        bool Coordinate=Editable&&StudioNumberFormat.IsCoordinateMember(this.MemberName!);
        bool Numeric=Value!=null&&IsNumeric(Value,Coordinate);
        if(Numeric){
            this.NumericMemberFields.Visibility=Visibility.Visible;
        }else{
            this.NumericMemberFields.Visibility=Visibility.Collapsed;
        }
        if(Numeric){
            this.MemberValue.Visibility=Visibility.Collapsed;
        }else{
            this.MemberValue.Visibility=Visibility.Visible;
        }
        if(Editable&&!Numeric){
            this.MemberValue.Text=Value?.ToJsonString(new JsonSerializerOptions{WriteIndented=true})??"null";
        }else{
            this.MemberValue.Text="";
        }
        if(Numeric){AddFields(Value!,[]);}
        void AddFields(JsonNode Node,string[]Path){
            if(Node is JsonObject Children){
                foreach(var Child in Children){AddFields(Child.Value!,[..Path,Child.Key]);}
                return;
            }
            string Raw;
            if(Node.GetValueKind()==JsonValueKind.String){
                Raw=Node.GetValue<string>();
            }else{
                Raw=Node.ToJsonString();
            }
            var Key=string.Join(".",Path);
            var Label=Key;
            if(Path.Length==0){
                Label=this.MemberName!;
            }
            var Box=new TextBox{Text=Raw,TextAlignment=TextAlignment.Right,MinWidth=0,
                Foreground=new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White)};
            string 読み上げる名前;
            if(Path.Length==0){
                読み上げる名前=Label;
            }else{
                読み上げる名前=this.MemberName+"."+Key;
            }
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Box,読み上げる名前);
            var Edited=Edits?.GetValueOrDefault(Key);
            FrameworkElement Control;
            if(Coordinate){
                Control=StudioCoordinateField.Create(Box,Edited??Raw,this.CoordinateDigits);
            }else{
                Control=Box;
            }
            this.NumericInputs.Add(new(Path,Node,Box,Raw));
            // 表示桁数を変更しても、反映前の入力（編集中の符号や桁を含む）を保持する。
            if(Edited!=null){Box.Text=Edited;}
            var Row=new Grid{ColumnSpacing=2};
            Row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            var 見出し=Label;
            if(Coordinate){
                見出し=Label+" (m)";
            }
            Row.Children.Add(new TextBlock{Text=見出し,VerticalAlignment=VerticalAlignment.Center});
            Grid.SetColumn(Control,1);
            Row.Children.Add(Control);
            this.NumericMemberFields.Children.Add(Row);
        }
        static bool IsNumeric(JsonNode Node,bool AllowText){
            if(Node is JsonObject Map){return Map.Count>0&&Map.All(Entry=>Entry.Value!=null&&IsNumeric(Entry.Value,AllowText));}
            if(Node.GetValueKind()==JsonValueKind.Number){return true;}
            if(!AllowText||Node.GetValueKind()!=JsonValueKind.String){return false;}
            try{return JsonNode.Parse(Node.GetValue<string>())?.GetValueKind()==JsonValueKind.Number;}catch(JsonException){return false;}
        }
    }
    private JsonNode?PlaybackDefault(string Member){
        if(this.ComponentType==ComponentForms.LocomotionType){
            return ComponentForms.LocomotionPlaybackFields.FirstOrDefault(Field=>Field.Member==Member)?.DefaultValue();
        }else{
            return null;
        }
    }
    private void ApplySceneMember(object Sender,RoutedEventArgs Args)=>this.EditScene(()=>{
        if(this.SelectedNode is not{}Node||this.ComponentType is not{}Type||this.MemberName is not{}Member){return;}
        var Previous=this.CurrentMembers![Member];
        var Initial=Previous??this.PlaybackDefault(Member);
        JsonNode?Value;
        if(this.NumericInputs.Count==0){
            Value=JsonNode.Parse(this.MemberValue.Text);
        }else{
            Value=Initial!.DeepClone();
        }
        foreach(var Input in this.NumericInputs){
            if(Input.Box.Text==Input.OriginalText){continue;}
            var Text=Input.Box.Text.Trim();
            JsonNode?Number;
            try{Number=JsonNode.Parse(Text);}catch(JsonException){throw new InvalidDataException(Member+" には数値を入力してください。");}
            if(Number?.GetValueKind()!=JsonValueKind.Number){throw new InvalidDataException(Member+" には数値を入力してください。");}
            JsonNode NewValue;
            if(Input.Original.GetValueKind()==JsonValueKind.String){
                NewValue=JsonValue.Create(Text)!;
            }else{
                NewValue=Number;
            }
            if(Input.Path.Length==0){Value=NewValue;continue;}
            var Parent=Value!;
            foreach(var Segment in Input.Path[..^1]){Parent=Parent[Segment]!;}
            Parent[Input.Path[^1]]=NewValue;
        }
        if(Initial!=null&&(Value==null||Initial.GetValueKind()!=Value.GetValueKind()
            &&!(Initial.GetValueKind()is JsonValueKind.True or JsonValueKind.False&&Value.GetValueKind()is JsonValueKind.True or JsonValueKind.False))){
            throw new InvalidDataException("プロパティと同じ種類の JSON 値を入力してください。");
        }
        bool 変わっていないか;
        if(this.NumericInputs.Count>0){
            変わっていないか=this.NumericInputs.All(Input=>Input.Box.Text==Input.OriginalText);
        }else{
            変わっていないか=JsonNode.DeepEquals(Initial,Value);
        }
        if(変わっていないか){return;}
        var Before=this.SceneDraft();
        this.SetSceneDraft(Before,SceneEditing.EditMembers(Before,Node.Id,[new(Type,Member,Previous,Value)]),Node.Id);
        this.LoadHierarchy(Node.Id);
        this.Components.SelectedItem=this.Components.Items.OfType<ComboBoxItem>().FirstOrDefault(Item=>(string?)Item.Tag==Type);
        this.Members.SelectedItem=Member;
    });
    private void AddSceneFloor(object Sender,RoutedEventArgs Args)=>this.EditScene(()=>{
        var Before=this.SceneDraft();
        var(Text,Id)=SceneEditing.AddFloor(Before);
        this.SetSceneDraft(Before,Text,Id);
        this.LoadHierarchy(Id);
    });
    private void AddSceneWall(object Sender,RoutedEventArgs Args)=>this.EditScene(()=>{
        var Before=this.SceneDraft();
        var Local=System.Numerics.Vector3.Zero;
        if(this.PlacementSurface is{}Hit&&Hit.Scene.Path==Before.Path&&Hit.Scene.Text==Before.Text&&Hit.Id==this.SelectedNode?.Id){
            Local=ScenePreviewGeometry.RelativeToSceneRoot(Before.Text,Hit.Position);
        }
        var(Text,Id)=SceneEditing.AddWall(Before,(decimal)Local.X,(decimal)Local.Y,(decimal)Local.Z);
        this.SetSceneDraft(Before,Text,Id);
        this.LoadHierarchy(Id);
    });
    private void AddSceneParticleBurst(object Sender,RoutedEventArgs Args)=>this.EditScene(()=>{
        var Before=this.SceneDraft();
        var(Text,Id)=SceneEditing.AddParticleBurst(Before);
        this.SetSceneDraft(Before,Text,Id);
        this.LoadHierarchy(Id);
        this.Components.SelectedItem=this.Components.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(Item=>(string?)Item.Tag==ComponentForms.ParticleBurstType);
    });
    private void AddSceneMetaball(object Sender,RoutedEventArgs Args)=>this.EditScene(()=>{
        var Before=this.SceneDraft();
        var(Text,Id)=SceneEditing.AddMetaball(Before);
        this.SetSceneDraft(Before,Text,Id);
        this.LoadHierarchy(Id);
    });
    private void AddSceneMetaballEmitter(object Sender,RoutedEventArgs Args)=>this.EditScene(()=>{
        if(this.SelectedNode is not{}Owner){return;}
        var Before=this.SceneDraft();
        var(Text,Id)=SceneEditing.AddMetaballEmitter(Before,Owner.Id);
        this.SetSceneDraft(Before,Text,Id);
        this.LoadHierarchy(Id);
    });
    private void AddSceneCollider(object Sender,RoutedEventArgs Args)=>this.EditScene(()=>{
        if(this.SelectedNode is not{}Node){return;}
        var Before=this.SceneDraft();
        this.SetSceneDraft(Before,SceneEditing.AddBoxCollider(Before,Node.Id),Node.Id);
        this.LoadHierarchy(Node.Id);
    });
    private async void ChooseSceneDistanceJointTarget(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(this.SelectedNode is not{}Owner||!this.IsScene){return;}
        var Draft=this.SceneDraft();
        var Target=await DistanceJointPicker.Choose(this.XamlRoot,(Style)this.Resources["CompactBrowserListRow"],this.Files.FontSize,Draft,Owner.Id);
        if(Target==null||this.Current?.Path!=Draft.Path||this.SelectedNode?.Id!=Owner.Id){return;}
        var Before=this.SceneDraft();
        this.SetSceneDraft(Before,SceneEditing.SetDistanceJointTarget(Before,Owner.Id,Target),Owner.Id);
        this.LoadHierarchy(Owner.Id);
        this.Components.SelectedItem=this.Components.Items.OfType<ComboBoxItem>().FirstOrDefault(Item=>(string?)Item.Tag==SceneEditing.DistanceJointType);
        this.Status.Text="距離ジョイントを編集しました。";
    });
    private async void ChooseSceneCollisionMesh(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(this.SelectedNode is not{}Node||!this.IsScene){return;}
        var Draft=this.SceneDraft();
        var Data=SceneEditing.Inspect(Draft,Node.Id);
        if(!SceneEditing.CanSetCollisionMesh(Data)){return;}
        var Assets=await BrowserProjectStorage.CollisionModels(SceneProjectPrefix(Draft.Path));
        var PathName=await CollisionMeshPicker.Choose(this.XamlRoot,(Style)this.Resources["CompactBrowserListRow"],this.Files.FontSize,Data,Assets);
        if(PathName==null||this.Current?.Path!=Draft.Path){return;}
        var Before=this.SceneDraft();
        this.SetSceneDraft(Before,SceneEditing.SetCollisionMesh(Before,Node.Id,PathName),Node.Id);
        this.LoadHierarchy(Node.Id);
        this.Components.SelectedItem=this.Components.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(Item=>(string?)Item.Tag=="AIGameEngine.Runtime.Physics.StaticMeshCollider");
        this.Members.SelectedItem="CollisionMeshPath";
        this.Status.Text="編集内容を反映しました。保存すると作業フォルダーに書き込みます。";
    });
    private void EditScene(Action Change,string StatusText="編集内容を反映しました。保存すると作業フォルダーに書き込みます。"){
        if(this.Busy){return;}
        try{
            Change();
            this.RefreshEditedScenePreview();
            this.Status.Text=StatusText;
        }catch(Exception Error){this.Status.Text=Error.Message;}
    }
}
