using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Import.Gltf;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
namespace AIGameEngine.Studio;
public sealed partial class StudioPage{
    private sealed record MemberField(string Type,string Name,JsonNode?Original,Func<JsonNode?>Read);
    private readonly List<MemberField>Fields=[];
    private string?ActiveNodeId;
    private bool InspectorDirty;
    private bool ChangingNode;
    private int InspectorPreviewVersion;
    private void ClearInspector(){
        this.SystemUsageCards.Clear();
        this.UsageNode=null;
        this.UsageParent=null;
        this.InspectorPreviewVersion++;
        this.StopParticlePreview();
        this.ActiveNodeId=null;this.InspectorDirty=false;this.Fields.Clear();this.ComponentCards.Children.Clear();this.EntityTitle.Text="";
        this.AddBoxColliderButton.IsEnabled=false;
        this.AddImpactFractureButton.Visibility=Visibility.Collapsed;
        this.DoorTargetButton.Visibility=Visibility.Collapsed;
        this.DoorTargetStatus.Visibility=Visibility.Collapsed;
        this.SaveScenePartButton.IsEnabled=false;
        this.DistanceJointButton.IsEnabled=false;
        this.SetCollisionMeshButton.IsEnabled=false;
        this.InspectEntityBlenderObject(null);
        this.HighlightSceneNode();
    }
    private Document SceneForEdit(){
        if(this.Current is{}Current&&IsScenePath(Current.Path)){
            this.FlushInspector();
            return Current with{Text=this.Code.Text};
        }
        if(this.Game==null||this.OpenScenePath==null){throw new InvalidOperationException("シーンを開いてください。");}
        this.SavePending();
        if(this.ExternalSceneDrafts.TryGetValue((this.Game,this.OpenScenePath),out var Draft)){
            return Draft.Original with{Text=Draft.Text};
        }
        return this.Workspace.Read(this.Game,this.OpenScenePath);
    }
    private void ShowSceneEdit(Document Scene,string Text,string Id){
        this.RecordSceneEdit(Scene,Text,Id);
        this.ShowSceneDraft(Scene,Text,Id);
    }
    private void ShowSceneDraft(Document Scene,string Text,string?Id){
        Document Saved;
        if(this.Current is{}Current&&Current.Path==Scene.Path){
            Saved=Current;
        }else{
            Saved=Scene;
        }
        if(this.Game is{}Game&&this.ExternalSceneDrafts.TryGetValue((Game,Scene.Path),out var Draft)){Saved=Draft.Original;}
        // The editor normalizes line endings. Keep the saved baseline in the same representation as Code.Text.
        var SavedDisplay=this.DisplayedText;
        if(this.Current!=Saved){
            this.Code.Text=Saved.Text;
            SavedDisplay=this.Code.Text;
        }
        var WasSwitching=this.Switching;
        this.Switching=true;
        try{this.Files.SelectedItem=Scene.Path;}finally{this.Switching=WasSwitching;}
        // Rebuild the hierarchy from the edited text while retaining the saved revision and dirty state.
        this.Display(Scene with{Text=Text});
        this.Current=Saved;
        this.DisplayedText=SavedDisplay;
        this.SetViewportMode(true);
        if(Id==null){
            this.Nodes.SelectedItem=null;
        }else{
            this.Nodes.SelectedItem=this.Nodes.Items.Cast<Grid>().FirstOrDefault(R=>((SceneEntry)R.Tag).Id==Id);
        }
        this.UpdateDocumentState();
        this.Status.Text="シーンを編集しました · "+Scene.Path;
    }
    private void AddFloor(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Scene=this.SceneForEdit();
        var(Text,Id)=SceneEditing.AddFloor(Scene);
        this.ShowSceneEdit(Scene,Text,Id);
    });
    private void AddWall(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Scene=this.SceneForEdit();
        System.Numerics.Vector3 Local;
        if(this.SelectedSurfacePosition is{}Position){
            Local=ScenePreviewGeometry.RelativeToSceneRoot(Scene.Text,Position);
        }else{
            Local=System.Numerics.Vector3.Zero;
        }
        var(Text,Id)=SceneEditing.AddWall(Scene,(decimal)Local.X,(decimal)Local.Y,(decimal)Local.Z);
        this.ShowSceneEdit(Scene,Text,Id);
    });
    private void AddParticleBurst(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Scene=this.SceneForEdit();
        var(Text,Id)=SceneEditing.AddParticleBurst(Scene);
        this.ShowSceneEdit(Scene,Text,Id);
    });
    private void AddMetaball(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Scene=this.SceneForEdit();
        System.Numerics.Vector3 Local;
        if(this.SelectedSurfacePosition is{}Position){
            Local=ScenePreviewGeometry.RelativeToSceneRoot(Scene.Text,Position);
        }else{
            Local=System.Numerics.Vector3.Zero;
        }
        var(Text,Id)=SceneEditing.AddMetaball(Scene,(decimal)Local.X,(decimal)Local.Y,(decimal)Local.Z);
        this.ShowSceneEdit(Scene,Text,Id);
    });
    private void AddBoxCollider(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.ActiveNodeId is not{}Id){throw new InvalidOperationException("対象ノードを選択してください。");}
        var Scene=this.SceneForEdit();
        this.ShowSceneEdit(Scene,SceneEditing.AddBoxCollider(Scene,Id),Id);
    });
    private void AddSwitchCourse(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Scene=this.SceneForEdit();
        System.Numerics.Vector3 Local;
        if(this.SelectedSurfacePosition is{}Position){
            Local=ScenePreviewGeometry.RelativeToSceneRoot(Scene.Text,Position);
        }else{
            Local=System.Numerics.Vector3.Zero;
        }
        var(Text,Id)=SceneEditing.AddSwitchCourse(Scene,(decimal)Local.X,(decimal)Local.Y,(decimal)Local.Z);
        this.ShowSceneEdit(Scene,Text,Id);
    });
    private async void ChooseDoorTarget(object Sender,RoutedEventArgs Args){
        if(this.Game is not{}Game||this.ActiveNodeId is not{}Id){return;}
        try{
            var Scene=this.SceneForEdit();
            var Current=SceneEditing.DoorTargetId(SceneEditing.Inspect(Scene,Id));
            var Target=await DistanceJointPicker.Choose(this.XamlRoot,(Style)this.Resources["CompactListRow"],this.Files.FontSize,
                "対象の扉",SceneEditing.DoorTargets(Scene),Current);
            if(Target==null||this.Game!=Game||this.ActiveNodeId!=Id||this.Current?.Path!=Scene.Path){return;}
            var Draft=this.SceneForEdit();
            this.ShowSceneEdit(Draft,SceneEditing.SetDoorTarget(Draft,Id,Target),Id);
        }catch(Exception Error){this.ShowError(Error);}
    }
    private async void AddImpactFracture(object Sender,RoutedEventArgs Args){
        if(this.Game is not{}Game||this.ActiveNodeId is not{}Id){return;}
        var Button=(Button)Sender;
        Button.IsEnabled=false;
        try{
            this.Feedback("click",Button);
            var Scene=this.SceneForEdit();
            var Edited=SceneEditing.AddImpactFracture(Scene,Id);
            if(SceneEditing.ImpactFractureModelPath(SceneEditing.Inspect(Scene,Id))is{}AssetPath){
                var PathName=ScenePreviewGeometry.FindAsset(this.Workspace.GameDirectory(Game),AssetPath)??
                    ScenePreviewGeometry.FindAsset(this.Workspace.TemplateAssetDirectory(Game),AssetPath)??
                    throw new FileNotFoundException("素材を読み込めませんでした。 "+AssetPath);
                var Token=this.Lifetime.Token;
                this.Status.Text="衝突破壊に使うメッシュを確認しています。";
                await Task.Run(()=>{
                    var Model=GltfImporter.ImportScene(PathName).Scene??
                        throw new InvalidDataException("素材を読み込めませんでした。 "+AssetPath);
                    SceneImpactFracture.Validate(Model,Token);
                },Token);
                if(Token.IsCancellationRequested||this.Game!=Game||this.ActiveNodeId!=Id||this.Current?.Path!=Scene.Path){return;}
                if(this.SceneForEdit().Text!=Scene.Text){
                    throw new InvalidOperationException("確認中にシーンが編集されました。もう一度「衝突破壊を追加」を実行してください。");
                }
            }
            var Enabled=this.Workspace.EnableDestruction(Game);
            this.ShowSceneEdit(Scene,Edited,Id);
            if(Enabled){
                this.Status.Text="衝突破壊を追加しました。ゲームで Destruction を有効にしました。";
            }else{
                this.Status.Text="衝突破壊を追加しました。";
            }
        }catch(OperationCanceledException)when(this.Lifetime.IsCancellationRequested){
        }catch(Exception Error){this.ShowError(Error);}finally{Button.IsEnabled=true;}
    }
    private async void ChooseDistanceJointTarget(object Sender,RoutedEventArgs Args){
        if(this.Game is not{}Game||this.ActiveNodeId is not{}Id){return;}
        try{
            var Scene=this.SceneForEdit();
            var Target=await DistanceJointPicker.Choose(this.XamlRoot,(Style)this.Resources["CompactListRow"],this.Files.FontSize,Scene,Id);
            if(Target==null||this.Game!=Game||this.ActiveNodeId!=Id||this.Current?.Path!=Scene.Path){return;}
            var Draft=this.SceneForEdit();
            this.ShowSceneEdit(Draft,SceneEditing.SetDistanceJointTarget(Draft,Id,Target),Id);
        }catch(Exception Error){this.ShowError(Error);}
    }
    private async void ChooseCollisionMesh(object Sender,RoutedEventArgs Args){
        if(this.Game is not{}Game||this.ActiveNodeId is not{}Id){return;}
        try{
            var Scene=this.SceneForEdit();
            var Node=SceneEditing.Inspect(Scene,Id);
            if(!SceneEditing.CanSetCollisionMesh(Node)){return;}
            var Roots=new[]{this.Workspace.GameDirectory(Game),this.Workspace.TemplateAssetDirectory(Game)};
            var Assets=await Task.Run(()=>Roots.OfType<string>().Distinct().SelectMany(ModelPaths).ToArray(),this.Lifetime.Token);
            if(this.Game!=Game||this.ActiveNodeId!=Id||this.Current?.Path!=Scene.Path){return;}
            var PathName=await CollisionMeshPicker.Choose(this.XamlRoot,(Style)this.Resources["CompactListRow"],this.Files.FontSize,Node,Assets);
            if(PathName==null||this.Game!=Game||this.ActiveNodeId!=Id||this.Current?.Path!=Scene.Path){return;}
            var Draft=this.SceneForEdit();
            this.ShowSceneEdit(Draft,SceneEditing.SetCollisionMesh(Draft,Id,PathName),Id);
        }catch(OperationCanceledException)when(this.Lifetime.IsCancellationRequested){
        }catch(Exception Error){this.ShowError(Error);}
        static IEnumerable<string>ModelPaths(string Root){
            var Assets=Path.Combine(Root,"Assets");
            if(!Directory.Exists(Assets)){return[];}
            var Options=new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=true,AttributesToSkip=System.IO.FileAttributes.ReparsePoint};
            return Directory.EnumerateFiles(Assets,"*",Options)
                .Select(File=>Path.GetRelativePath(Root,File).Replace('\\','/'))
                .Where(SceneEditing.IsCollisionMeshAssetPath);
        }
    }
    private void NodeSelected(object Sender,SelectionChangedEventArgs Args){
        if(this.ChangingNode||this.Nodes.SelectedItem is not Grid Row||Row.Tag is not SceneEntry Node||this.Current==null){return;}
        try{
            if(!IsScenePath(this.Current.Path)&&this.OpenScenePath is{}ScenePath){
                this.SavePending();
                var Scene=this.Workspace.Read(this.Game!,ScenePath);
                var WasSwitching=this.Switching;
                this.Switching=true;
                try{this.Files.SelectedItem=ScenePath;}finally{this.Switching=WasSwitching;}
                this.Display(Scene);
                this.SetViewportMode(true);
                this.Nodes.SelectedItem=this.Nodes.Items.Cast<Grid>().FirstOrDefault(Item=>((SceneEntry)Item.Tag).Id==Node.Id);
                return;
            }
            this.FlushInspector();
            var Data=SceneEditing.Inspect(this.Current with{Text=this.Code.Text},Node.Id);
            if(this.SelectedOutline!=null){this.SelectedOutline.Visibility=Visibility.Collapsed;}
            this.ClearInspector();this.ActiveNodeId=Node.Id;
            this.AssetDetailsSelected=false;
            this.SelectedOutline=(Border)Row.Children[0];this.SelectedOutline.Visibility=Visibility.Visible;this.SelectedOutline.Opacity=1;
            this.EntityTitle.Text=Node.Name;
            this.HighlightSceneNode();
            this.AddBoxColliderButton.IsEnabled=true;
            var Root=this.Nodes.Items.OfType<Grid>().FirstOrDefault(Item=>Item.Tag is SceneEntry{Parent:null})?.Tag as SceneEntry;
            if(Root!=null&&Node.Parent==Root.Id&&
                SceneEditing.CanAddImpactFracture(Data,SceneEditing.Inspect(this.Current with{Text=this.Code.Text},Root.Id))){
                this.AddImpactFractureButton.Visibility=Visibility.Visible;
            }else{
                this.AddImpactFractureButton.Visibility=Visibility.Collapsed;
            }
            if(SceneEditing.HasDoorLink(Data)){
                var TargetId=SceneEditing.DoorTargetId(Data);
                var Target=SceneEditing.DoorTargets(this.Current with{Text=this.Code.Text}).FirstOrDefault(Door=>Door.Id==TargetId);
                if(Target is null){
                    this.DoorTargetStatus.Text=$"{Node.Name} の TargetNodeId が解決できません。 {TargetId}";
                }else{
                    this.DoorTargetStatus.Text=Target.Name;
                }
                this.DoorTargetStatus.Visibility=Visibility.Visible;
                this.DoorTargetButton.Visibility=Visibility.Visible;
            }
            this.SaveScenePartButton.IsEnabled=Node.Parent!=null;
            this.SetCollisionMeshButton.IsEnabled=SceneEditing.CanSetCollisionMesh(Data);
            this.DistanceJointButton.IsEnabled=SceneEditing.DistanceJointTargets(this.Current with{Text=this.Code.Text},Node.Id).Length!=0;
            if(SceneEditing.HasDistanceJoint(Data)){
                this.DistanceJointButton.Content="ジョイントの接続先を変更";
            }else{
                this.DistanceJointButton.Content="距離ジョイントを追加";
            }
            var Mesh=(Data["components"]as JsonArray??[]).OfType<JsonObject>().FirstOrDefault(C=>
                (string?)C["type"]is"AIGameEngine.Runtime.Windows.StaticMesh"or"AIGameEngine.Runtime.Animation.SkeletalMesh");
            this.InspectEntityBlenderObject((string?)Mesh?["members"]?["AssetPath"]);
            ToolTipService.SetToolTip(this.EntityTitle,Node.Id);
            foreach(var Component in(Data["components"]as JsonArray??[]).OfType<JsonObject>()){
                var Type=Component["type"]!.GetValue<string>();
                if(Type is"AIGameEngine.Runtime.Physics.Collider"or"AIGameEngine.Runtime.Physics.StaticMeshCollider"){
                    this.AddBoxColliderButton.IsEnabled=false;
                }
                var Body=new StackPanel{Spacing=2};
                object 選んだ値;
                if(Type==SceneEditing.ImpactFractureType){
                    選んだ値="衝突破壊";
                }else{
                    選んだ値=Type.Split('.').Last();
                }
                var Card=new InspectorExpander{Header=選んだ値,Content=Body,
                    IsExpanded=this.ComponentCards.Children.Count==0||Type==SceneEditing.ImpactFractureType,
                    FontSize=12,CornerRadius=new CornerRadius(0),Padding=new Thickness(1),MinHeight=0,
                    HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch};
                ToolTipService.SetToolTip(Card,Type);
                this.ComponentCards.Children.Add(Card);
                var Members=Component["members"]as JsonObject??new JsonObject();
                if(!this.AddComponentForm(Body,Type,Members,Data)){
                    foreach(var Pair in Members){
                        var Read=this.PropertyField(Body,Pair.Key,Pair.Value);
                        this.Fields.Add(new(Type,Pair.Key,Pair.Value,Read));
                    }
                }
                var Usage=new InspectorExpander{Padding=new Thickness(1),HorizontalContentAlignment=HorizontalAlignment.Stretch};
                this.SystemUsageCards.Add((Type,Usage));
                if(Body.Children.Count==0){Body.Children.Add(new TextBlock{Text="設定項目なし",Opacity=.7});}
                Body.Children.Add(Usage);
            }
            this.UsageNode=Data;
            this.UsageHasParent=Node.Parent!=null;
            if(Node.Parent is{}parentId){
                this.UsageParent=SceneEditing.Inspect(this.Current with{Text=this.Code.Text},parentId);
            }else{
                this.UsageParent=null;
            }
            this.UsageParentHasParent=this.Nodes.Items.OfType<Grid>().Any(r=>r.Tag is SceneEntry e&&e.Id==Node.Parent&&e.Parent!=null);
            this.RefreshSystemUsage(force:true);
            this.Feedback("select",this.SelectedOutline);
        }catch(Exception Error){
            this.ChangingNode=true;
            try{this.Nodes.SelectedItem=this.Nodes.Items.Cast<Grid>().FirstOrDefault(R=>((SceneEntry)R.Tag).Id==this.ActiveNodeId);}finally{this.ChangingNode=false;}
            this.ShowError(Error);
        }
    }
    private Func<JsonNode?>PropertyField(StackPanel Parent,string Name,JsonNode?Value,string?DisplayName=null){
        var Coordinate=StudioNumberFormat.IsCoordinateMember(Name);
        if(Value is JsonObject Axes&&Axes.Count==3&&new[]{"R","U","F"}.All(Key=>Axes[Key]?.GetValueKind()==JsonValueKind.Number||
            (Coordinate&&Axes[Key]?.GetValueKind()==JsonValueKind.String))){
            string 選んだ値2;
            if(Coordinate){
                選んだ値2=Name+" (m)";
            }else{
                選んだ値2=Name;
            }
            Parent.Children.Add(new TextBlock{Text=選んだ値2,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold});
            var AxesRow=new Grid{ColumnSpacing=5};
            var Inputs=new Dictionary<string,TextBox>();
            foreach(var Key in new[]{"R","U","F"}){
                var Original=Axes[Key]!;
                string Raw;
                if(Original.GetValueKind()==JsonValueKind.String){
                    Raw=Original.GetValue<string>();
                }else{
                    Raw=Original.ToJsonString();
                }
                var AxisInput=new TextBox{Text=Raw,TextAlignment=TextAlignment.Right,MinWidth=0};
                FrameworkElement AxisControl;
                if(Coordinate){
                    AxisControl=StudioCoordinateField.Create(AxisInput,Raw,this.CoordinateDigits);
                }else{
                    AxisControl=AxisInput;
                }
                AutomationProperties.SetName(AxisInput,Name+"."+Key);
                var AxisLabel=new TextBlock{Text=Key,VerticalAlignment=VerticalAlignment.Center,FontSize=12,
                    Foreground=new Microsoft.UI.Xaml.Media.SolidColorBrush(Key switch{
                        "R"=>Windows.UI.Color.FromArgb(255,255,163,163),
                        "U"=>Windows.UI.Color.FromArgb(255,164,214,179),
                        _=>Windows.UI.Color.FromArgb(255,166,204,246),
                    })};
                var Axis=new Grid{ColumnSpacing=1};
                Axis.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                Axis.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
                Grid.SetColumn(AxisControl,1);
                Axis.Children.Add(AxisLabel);Axis.Children.Add(AxisControl);
                Grid.SetColumn(Axis,AxesRow.ColumnDefinitions.Count);
                AxesRow.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
                AxesRow.Children.Add(Axis);
                this.WatchInspectorText(AxisInput);
                Inputs.Add(Key,AxisInput);
            }
            Parent.Children.Add(AxesRow);
            return()=>{
                var Result=new JsonObject();
                foreach(var(Key,AxisInput)in Inputs){
                    var Parsed=ReadValue(Name+"."+Key,AxisInput.Text,JsonValueKind.Number);
                    if(Axes[Key]!.GetValueKind()==JsonValueKind.String){
                        Result[Key]=JsonValue.Create(AxisInput.Text);
                    }else{
                        Result[Key]=Parsed;
                    }
                }
                return Result;
            };
        }
        if(Value is JsonObject||Value is JsonArray){
            var Children=new StackPanel{Spacing=2,Margin=new Thickness(8,0,0,0)};
            Parent.Children.Add(new TextBlock{Text=Name,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold});Parent.Children.Add(Children);
            if(Value is JsonObject Obj){
                var Readers=Obj.Select(P=>(P.Key,Read:this.PropertyField(Children,P.Key,P.Value))).ToArray();
                return()=>{
                    var Result=new JsonObject();
                    foreach(var P in Readers){Result[P.Key]=P.Read();}
                    return Result;
                };
            }
            var Items=((JsonArray)Value).Select((V,I)=>this.PropertyField(Children,"["+I+"]",V)).ToArray();
            return()=>new JsonArray(Items.Select(Read=>Read()).ToArray());
        }
        if(Value?.GetValueKind()is JsonValueKind.True or JsonValueKind.False){
            var Field=new CheckBox{Content=DisplayName??Name,IsChecked=Value.GetValue<bool>()};Parent.Children.Add(Field);
            if(DisplayName!=null){AutomationProperties.SetName(Field,DisplayName);}
            Field.Checked+=(_,_)=>this.InspectorChanged();Field.Unchecked+=(_,_)=>this.InspectorChanged();
            return()=>JsonValue.Create(Field.IsChecked==true);
        }
        var Kind=Value?.GetValueKind()??JsonValueKind.Null;
        string Text;
        if(Kind==JsonValueKind.String){
            Text=Value!.GetValue<string>();
        }else{
            Text=Value?.ToJsonString()??"null";
        }
        var Row=new Grid{ColumnSpacing=6};
        Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Row.ColumnDefinitions.Add(new(){Width=new GridLength(1.4,GridUnitType.Star)});
        var ScalarCoordinate=Coordinate&&(Kind==JsonValueKind.Number||
            Kind==JsonValueKind.String&&IsNumericText(Text));
        string 選んだ値;
        if(ScalarCoordinate){
            選んだ値=Name+" (m)";
        }else{
            選んだ値=Name;
        }
        var Label=new TextBlock{Text=DisplayName??選んだ値,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
        var Input=new TextBox{Text=Text,MinWidth=42};AutomationProperties.SetLabeledBy(Input,Label);
        if(DisplayName!=null){AutomationProperties.SetName(Input,DisplayName);}
        if(Kind==JsonValueKind.Number){Input.TextAlignment=TextAlignment.Right;}
        FrameworkElement Control;
        if(ScalarCoordinate){
            Control=StudioCoordinateField.Create(Input,Text,this.CoordinateDigits);
        }else{
            Control=Input;
        }
        Grid.SetColumn(Control,1);Row.Children.Add(Label);Row.Children.Add(Control);Parent.Children.Add(Row);
        this.WatchInspectorText(Input);
        return()=>{
            if(ScalarCoordinate&&Kind==JsonValueKind.String){ReadValue(Name,Input.Text,JsonValueKind.Number);}
            return ReadValue(Name,Input.Text,Kind);
        };
    }
    private static bool IsNumericText(string Text){
        try{return JsonNode.Parse(Text)?.GetValueKind()==JsonValueKind.Number;}catch(JsonException){return false;}
    }
    private void WatchInspectorText(TextBox Input){
        var Previous=Input.Text;
        // 保存や選択変更と同じディスパッチ処理中でも、確定済みの Text を読み取れるようにする。
        Input.RegisterPropertyChangedCallback(TextBox.TextProperty,(_,_)=>{
            var Current=Input.Text;
            if(Current==Previous){return;}
            Previous=Current;
            this.InspectorChanged();
        });
    }
    private static JsonNode?ReadValue(string Name,string Text,JsonValueKind Kind){
        if(Kind==JsonValueKind.String){return JsonValue.Create(Text);}
        try{
            var Parsed=JsonNode.Parse(Text);
            if(Kind==JsonValueKind.Number&&Parsed?.GetValueKind()!=JsonValueKind.Number){throw new JsonException();}
            return Parsed;
        }catch(JsonException){throw new InvalidDataException(Name+" の入力値を確認してください。");}
    }
    private async void InspectorChanged(){
        this.InspectorDirty=true;
        this.UpdateDocumentState();
        var Version=++this.InspectorPreviewVersion;
        if(this.ViewportDock.Visibility!=Visibility.Visible){return;}
        try{
            await Task.Delay(220,this.Lifetime.Token);
            if(Version==this.InspectorPreviewVersion&&this.InspectorDirty&&this.Current is{}Doc&&this.ActiveNodeId is{}Id){
                this.RefreshSceneViewport(Doc with{Text=this.InspectorText(Doc,Id)});
            }
        }catch(OperationCanceledException)when(this.Lifetime.IsCancellationRequested){}catch(Exception Error)when(Error is IOException or InvalidDataException or JsonException or InvalidOperationException){
            // Keep the last preview while a field is incomplete or the source has a conflicting edit.
        }
    }
    private string InspectorText(Document Doc,string Id){
        var Edits=new List<SceneMemberEdit>();
        foreach(var F in this.Fields){
            var Next=F.Read();
            if(!JsonNode.DeepEquals(F.Original,Next)){Edits.Add(new(F.Type,F.Name,F.Original,Next));}
        }
        if(Edits.Count>0){
            return SceneEditing.EditMembers(Doc with{Text=this.Code.Text},Id,Edits);
        }else{
            return this.Code.Text;
        }
    }
    private void FlushInspector(){
        if(!this.InspectorDirty||this.Current is not{}Doc||this.ActiveNodeId is not{}Id){return;}
        var Before=Doc with{Text=this.Code.Text};
        var Text=this.InspectorText(Doc,Id);
        this.RecordSceneEdit(Before,Text,Id);
        this.Code.Text=Text;
        this.InspectorDirty=false;
        this.UpdateDocumentState();
    }
}
internal sealed partial class InspectorExpander:Expander{
    protected override void OnApplyTemplate(){
        base.OnApplyTemplate();
        // 既定テンプレートはヘッダーの Padding を静的リソースから設定する。
        if((this.GetTemplateChild("ExpanderHeader")??this.GetTemplateChild("ExpanderToggleButton"))is ToggleButton Header){
            Header.Padding=new Thickness(1);
            Header.MinHeight=0;
        }
    }
}
