using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Automation;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage {
    private sealed record MemberField(string Type,string Name,JsonNode? Original,Func<JsonNode?> Read);
    private readonly List<MemberField> Fields=[];
    private string? ActiveNodeId;
    private bool InspectorDirty;
    private bool ChangingNode;
    private int InspectorPreviewVersion;
    private void ClearInspector(){
        this.InspectorPreviewVersion++;
        this.StopParticlePreview();
        this.ActiveNodeId=null;this.InspectorDirty=false;this.Fields.Clear();this.ComponentCards.Children.Clear();this.EntityTitle.Text="";
        this.AddBoxColliderButton.IsEnabled=false;
        this.InspectEntityBlenderObject(null);
        this.HighlightSceneNode();
    }
    private Document SceneForEdit(){
        if(this.Current is { } Current&&IsScenePath(Current.Path)){
            this.FlushInspector();
            return Current with{Text=this.Code.Text};
        }
        if(this.Game==null||this.OpenScenePath==null){throw new InvalidOperationException("シーンを開いてください。");}
        this.SavePending();
        return this.Workspace.Read(this.Game,this.OpenScenePath);
    }
    private void ShowSceneEdit(Document Scene,string Text,string Id){
        var Saved=this.Current is { } Current&&Current.Path==Scene.Path?Current:Scene;
        var WasSwitching=this.Switching;
        this.Switching=true;
        try{this.Files.SelectedItem=Scene.Path;}finally{this.Switching=WasSwitching;}
        // Rebuild the hierarchy from the edited text while retaining the saved revision and dirty state.
        this.Display(Scene with{Text=Text});
        this.Current=Saved;
        this.DisplayedText=Saved.Text;
        this.SetViewportMode(true);
        this.Nodes.SelectedItem=this.Nodes.Items.Cast<Grid>().First(R=>((SceneEntry)R.Tag).Id==Id);
        this.Status.Text="シーンを編集しました · "+Scene.Path;
    }
    private void AddFloor(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Scene=this.SceneForEdit();
        var (Text,Id)=SceneEditing.AddFloor(Scene);
        this.ShowSceneEdit(Scene,Text,Id);
    });
    private void AddBoxCollider(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.ActiveNodeId is not { } Id){throw new InvalidOperationException("対象ノードを選択してください。");}
        var Scene=this.SceneForEdit();
        this.ShowSceneEdit(Scene,SceneEditing.AddBoxCollider(Scene,Id),Id);
    });
    private void NodeSelected(object Sender,SelectionChangedEventArgs Args){
        if(this.ChangingNode||this.Nodes.SelectedItem is not Grid Row||Row.Tag is not SceneEntry Node||this.Current==null){return;}
        try{
            if(!IsScenePath(this.Current.Path)&&this.OpenScenePath is { } ScenePath){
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
            this.SelectedOutline=(Border)Row.Children[0];this.SelectedOutline.Visibility=Visibility.Visible;this.SelectedOutline.Opacity=1;
            this.EntityTitle.Text=Node.Name;
            this.HighlightSceneNode();
            this.AddBoxColliderButton.IsEnabled=true;
            var Mesh=(Data["components"] as JsonArray??[]).OfType<JsonObject>().FirstOrDefault(C=>
                (string?)C["type"] is "CSharpGameEngine.Runtime.Windows.StaticMesh" or "CSharpGameEngine.Runtime.Animation.SkeletalMesh");
            this.InspectEntityBlenderObject((string?)Mesh?["members"]?["AssetPath"]);
            ToolTipService.SetToolTip(this.EntityTitle,Node.Id);
            foreach(var Component in (Data["components"] as JsonArray??[]).OfType<JsonObject>()){
                var Type=Component["type"]!.GetValue<string>();
                if(Type is "CSharpGameEngine.Runtime.Physics.Collider" or "CSharpGameEngine.Runtime.Physics.StaticMeshCollider"){
                    this.AddBoxColliderButton.IsEnabled=false;
                }
                var Body=new StackPanel{Spacing=6};
                var Card=new Expander{Header=Type.Split('.').Last(),Content=Body,IsExpanded=this.ComponentCards.Children.Count==0,
                    HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch};
                ToolTipService.SetToolTip(Card,Type);
                this.ComponentCards.Children.Add(Card);
                var Members=Component["members"] as JsonObject??new JsonObject();
                if(!this.AddComponentForm(Body,Type,Members,Data)){
                    foreach(var Pair in Members){
                        var Read=this.PropertyField(Body,Pair.Key,Pair.Value);
                        this.Fields.Add(new(Type,Pair.Key,Pair.Value,Read));
                    }
                }
                if(Body.Children.Count==0){Body.Children.Add(new TextBlock{Text="設定項目なし",Opacity=.7});}
            }
            this.Feedback("select",this.SelectedOutline);
        }catch(Exception Error){
            this.ChangingNode=true;
            try{this.Nodes.SelectedItem=this.Nodes.Items.Cast<Grid>().FirstOrDefault(R=>((SceneEntry)R.Tag).Id==this.ActiveNodeId);}
            finally{this.ChangingNode=false;}
            this.ShowError(Error);
        }
    }
    private Func<JsonNode?> PropertyField(StackPanel Parent,string Name,JsonNode? Value){
        if(Value is JsonObject Axes && Axes.Count==3 && new[]{"R","U","F"}.All(Key=>Axes[Key]?.GetValueKind()==JsonValueKind.Number)){
            Parent.Children.Add(new TextBlock{Text=Name,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold});
            var AxesRow=new Grid{ColumnSpacing=5};
            var Inputs=new Dictionary<string,TextBox>();
            foreach(var Key in new[]{"R","U","F"}){
                var AxisInput=new TextBox{Header=Key,Text=Axes[Key]!.ToJsonString(),MinWidth=0};
                AutomationProperties.SetName(AxisInput,Name+"."+Key);
                Grid.SetColumn(AxisInput,AxesRow.ColumnDefinitions.Count);
                AxesRow.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
                AxesRow.Children.Add(AxisInput);
                AxisInput.TextChanged+=(_,_)=>this.InspectorChanged();
                Inputs.Add(Key,AxisInput);
            }
            Parent.Children.Add(AxesRow);
            return ()=>{
                var Result=new JsonObject();
                foreach(var (Key,AxisInput) in Inputs){Result[Key]=ReadValue(Name+"."+Key,AxisInput.Text,JsonValueKind.Number);}
                return Result;
            };
        }
        if(Value is JsonObject||Value is JsonArray){
            var Children=new StackPanel{Spacing=3,Margin=new Thickness(8,0,0,4)};
            Parent.Children.Add(new TextBlock{Text=Name,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold});Parent.Children.Add(Children);
            if(Value is JsonObject Obj){
                var Readers=Obj.Select(P=>(P.Key,Read:this.PropertyField(Children,P.Key,P.Value))).ToArray();
                return ()=>{
                    var Result=new JsonObject();
                    foreach(var P in Readers){Result[P.Key]=P.Read();}
                    return Result;
                };
            }
            var Items=((JsonArray)Value).Select((V,I)=>this.PropertyField(Children,"["+I+"]",V)).ToArray();
            return ()=>new JsonArray(Items.Select(Read=>Read()).ToArray());
        }
        if(Value?.GetValueKind() is JsonValueKind.True or JsonValueKind.False){
            var Field=new CheckBox{Content=Name,IsChecked=Value.GetValue<bool>()};Parent.Children.Add(Field);
            Field.Checked+=(_,_)=>this.InspectorChanged();Field.Unchecked+=(_,_)=>this.InspectorChanged();
            return ()=>JsonValue.Create(Field.IsChecked==true);
        }
        var Kind=Value?.GetValueKind()??JsonValueKind.Null;
        var Text=Kind==JsonValueKind.String?Value!.GetValue<string>():Value?.ToJsonString()??"null";
        var Row=new Grid{ColumnSpacing=6};
        Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Row.ColumnDefinitions.Add(new(){Width=new GridLength(1.4,GridUnitType.Star)});
        var Label=new TextBlock{Text=Name,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
        var Input=new TextBox{Text=Text,MinWidth=42};AutomationProperties.SetLabeledBy(Input,Label);
        Grid.SetColumn(Input,1);Row.Children.Add(Label);Row.Children.Add(Input);Parent.Children.Add(Row);
        Input.TextChanged+=(_,_)=>this.InspectorChanged();
        return ()=>ReadValue(Name,Input.Text,Kind);
    }
    private static JsonNode? ReadValue(string Name,string Text,JsonValueKind Kind){
        if(Kind==JsonValueKind.String){return JsonValue.Create(Text);}
        try{
            var Parsed=JsonNode.Parse(Text);
            if(Kind==JsonValueKind.Number&&Parsed?.GetValueKind()!=JsonValueKind.Number){throw new JsonException();}
            return Parsed;
        }catch(JsonException){throw new InvalidDataException(Name+" の入力値を確認してください。");}
    }
    private async void InspectorChanged(){
        this.InspectorDirty=true;
        var Version=++this.InspectorPreviewVersion;
        if(this.ViewportDock.Visibility!=Visibility.Visible){return;}
        try{
            await Task.Delay(220,this.Lifetime.Token);
            if(Version==this.InspectorPreviewVersion&&this.InspectorDirty&&this.Current is { } Doc&&this.ActiveNodeId is { } Id){
                this.RefreshSceneViewport(Doc with{Text=this.InspectorText(Doc,Id)});
            }
        }catch(OperationCanceledException)when(this.Lifetime.IsCancellationRequested){}
        catch(Exception Error)when(Error is IOException or InvalidDataException or JsonException or InvalidOperationException){
            // Keep the last preview while a field is incomplete or the source has a conflicting edit.
        }
    }
    private string InspectorText(Document Doc,string Id){
        var Edits=new List<SceneMemberEdit>();
        foreach(var F in this.Fields){
            var Next=F.Read();
            if(!JsonNode.DeepEquals(F.Original,Next)){Edits.Add(new(F.Type,F.Name,F.Original,Next));}
        }
        return Edits.Count>0?SceneEditing.EditMembers(Doc with{Text=this.Code.Text},Id,Edits):this.Code.Text;
    }
    private void FlushInspector(){
        if(!this.InspectorDirty||this.Current is not { } Doc||this.ActiveNodeId is not { } Id){return;}
        this.Code.Text=this.InspectorText(Doc,Id);
        this.InspectorDirty=false;
    }
}
