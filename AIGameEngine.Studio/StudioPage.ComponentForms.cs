using System.Globalization;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Automation;
namespace AIGameEngine.Studio;
/// <summary>
/// 移動アニメーションとパーティクルの専用インスペクター。シーンに書かれていない項目も既定値付きで並べ、
/// 変更した項目だけを他のインスペクターと同じ編集経路（<see cref="SceneEditing.EditMembers"/>）で書き込む。
/// </summary>
public sealed partial class StudioPage{
    private sealed record ClipOption(string Value,string Label);
    /// <summary>専用の表を持つ部品なら表を作って true を返す。表に含まれないメンバーは汎用の欄で表示する。</summary>
    private static bool 衝撃の値が範囲外か(string 名前,decimal 値){
        if(名前 is"MinimumImpulse"or"Density"){
            return 値<=0;
        }else{
            return 値<0||値>1;
        }
    }
    private bool AddComponentForm(StackPanel Body,string Type,JsonObject Members,JsonObject Node){
        if(Type is SceneEditing.SlidingDoorType or SceneEditing.DoorSwitchType){
            this.AddDoorInteractionForm(Body,Type,Members);
            return true;
        }
        if(Type==SceneEditing.ImpactFractureType){
            var ImpactDefaults=SceneEditing.ImpactFractureDefaults();
            ImpactDefaults["BreakDepth"]=1;
            var UsesModelMaterials=SceneEditing.ImpactFractureModelPath(Node)is not null;
            foreach(var Key in ImpactDefaults.Select(Pair=>Pair.Key).Concat(Members.Select(Pair=>Pair.Key)).Distinct(StringComparer.Ordinal)){
                if(UsesModelMaterials&&Key is"OuterColorR"or"OuterColorG"or"OuterColorB"){continue;}
                var Original=Members[Key];
                var Initial=Original??ImpactDefaults[Key];
                var Label=Key switch{
                    "MinimumImpulse"=>"しきい値 (N·s)","Density"=>"密度 (kg/m³)","BreakDepth"=>"破壊段数",
                    "OuterColorR"=>"外面 R","OuterColorG"=>"外面 G","OuterColorB"=>"外面 B",
                    "InteriorColorR"=>"断面 R","InteriorColorG"=>"断面 G","InteriorColorB"=>"断面 B",
                    _=>Key
                };
                var Read=this.PropertyField(Body,Key,Initial,Label);
                this.Fields.Add(new(Type,Key,Original,()=>{
                    var Updated=Read();
                    if(Key=="BreakDepth"&&!JsonNode.DeepEquals(Updated,Initial)){
                        if(!int.TryParse(Updated?.ToString(),NumberStyles.Integer,CultureInfo.InvariantCulture,out var Depth)||
                            Depth<1||Depth>SceneEditing.MaximumImpactBreakDepth){
                            throw new InvalidDataException($"破壊段数は1から{SceneEditing.MaximumImpactBreakDepth}の整数を入力してください。");
                        }
                        return JsonValue.Create(Depth);
                    }
                    if(ImpactDefaults.ContainsKey(Key)&&!JsonNode.DeepEquals(Updated,Initial)&&
                        (!decimal.TryParse(Updated?.ToString(),NumberStyles.Float,CultureInfo.InvariantCulture,out var Number)||
                            衝撃の値が範囲外か(Key,Number))){
                        string 選んだ値;
                        if(Key is"MinimumImpulse"or"Density"){
                            選んだ値=" に正の値を入力してください。";
                        }else{
                            選んだ値=" に0から1の値を入力してください。";
                        }
                        throw new InvalidDataException(Label+選んだ値);
                    }
                    if(Original is null&&JsonNode.DeepEquals(Updated,Initial)){
                        return null;
                    }else{
                        return Updated;
                    }
                }));
            }
            return true;
        }
        if(Type is ComponentForms.MetaballSurfaceType or ComponentForms.MetaballEmitterType){
            var Surface=Type==ComponentForms.MetaballSurfaceType;
            JsonObject BallDefaults;
            if(Surface){
                BallDefaults=new JsonObject{["Threshold"]=.3f,["Resolution"]=28};
            }else{
                BallDefaults=new JsonObject{["Radius"]=1,["Strength"]=1};
            }
            foreach(var Key in BallDefaults.Select(Pair=>Pair.Key).Concat(Members.Select(Pair=>Pair.Key)).Distinct(StringComparer.Ordinal)){
                var Original=Members[Key];
                var Initial=Original??BallDefaults[Key];
                var Read=this.PropertyField(Body,Key,Initial);
                this.Fields.Add(new(Type,Key,Original,()=>{
                    var Updated=Read();
                    if(Original is null&&JsonNode.DeepEquals(Updated,Initial)){
                        return null;
                    }else{
                        return Updated;
                    }
                }));
            }
            if(Surface){
                var Add=new Button{Content="発生源を追加"};
                Add.Click+=(Sender,_)=>this.Command(Sender,()=>{
                    var Scene=this.SceneForEdit();
                    var(Text,Id)=SceneEditing.AddMetaballEmitter(Scene,(string)Node["id"]!);
                    this.ShowSceneEdit(Scene,Text,Id);
                });
                Body.Children.Add(Add);
            }
            return true;
        }
        if(SceneEditing.EnvironmentEditorDefaults(Type)is{}Defaults){
            foreach(var Key in Defaults.Select(P=>P.Key).Concat(Members.Select(P=>P.Key)).Distinct(StringComparer.Ordinal)){
                var Original=Members[Key];
                var Initial=Original??Defaults[Key];
                if(Type==SceneEditing.SunPositionType&&Key=="Mode"){
                    var Modes=new[]{"Manual","Geographic"};
                    var 選んだモード=0;
                    if(Initial?.ToString()=="Geographic"){
                        選んだモード=1;
                    }
                    var Box=new ComboBox{ItemsSource=new[]{"手動","日時・場所"},SelectedIndex=選んだモード};
                    AutomationProperties.SetName(Box,"太陽の操作モード");
                    Body.Children.Add(Box);
                    Box.SelectionChanged+=(_,_)=>this.InspectorChanged();
                    this.Fields.Add(new(Type,Key,Original,()=>JsonValue.Create(Modes[Math.Max(0,Box.SelectedIndex)])));
                    if(Box.SelectedIndex==1){
                        var Manual=new Button{Content="手動で調整"};
                        Manual.Click+=(Sender,_)=>this.Command(Sender,()=>{
                            var Scene=this.SceneForEdit();
                            var Id=(string)Node["id"]!;
                            var Solar=SceneEditing.Inspect(Scene,Id)["components"]!.AsArray().OfType<JsonObject>()
                                .Single(Item=>(string?)Item["type"]==Type);
                            if(!SceneEditing.TryReadSunAngles(Solar["members"],out var Angles)){
                                throw new InvalidDataException("太陽の日時・場所を確認してください。");
                            }
                            var Value=System.Text.Json.JsonSerializer.SerializeToElement(new{
                                Mode="Manual",Angles.AzimuthDegrees,Angles.ElevationDegrees,
                            });
                            this.ShowSceneEdit(Scene,AIGameEngine.Editor.SceneGizmo.ApplyEdit(Scene,Id,Type+"/Direction",Value),Id);
                        });
                        Body.Children.Add(Manual);
                    }
                }else{
                    var Read=this.PropertyField(Body,Key,Initial);
                    this.Fields.Add(new(Type,Key,Original,()=>{
                        var Updated=Read();
                        if(Original==null&&JsonNode.DeepEquals(Updated,Initial)){
                            return null;
                        }else{
                            return Updated;
                        }
                    }));
                }
            }
            return true;
        }
        HashSet<string>Covered;
        if(Type==ComponentForms.LocomotionType){
            var Mesh=(Node["components"]as JsonArray??[]).OfType<JsonObject>()
                .FirstOrDefault(Component=>(string?)Component["type"]==ComponentForms.SkeletalMeshType);
            this.LocomotionForm(Body,Type,Members,(string?)Mesh?["members"]?["AssetPath"]);
            Covered=ComponentForms.LocomotionSlots.Select(Slot=>Slot.Member)
                .Concat(ComponentForms.LocomotionPlaybackFields.Select(Field=>Field.Member)).ToHashSet(StringComparer.Ordinal);
        }else if(Type==ComponentForms.ParticleBurstType){
            this.ParticleForm(Body,Type,Members);
            Covered=ComponentForms.ParticleFields.Select(Field=>Field.Member).ToHashSet(StringComparer.Ordinal);
        }else{
            return false;
        }
        foreach(var Pair in Members.Where(Pair=>!Covered.Contains(Pair.Key))){
            var Read=this.PropertyField(Body,Pair.Key,Pair.Value);
            this.Fields.Add(new(Type,Pair.Key,Pair.Value,Read));
        }
        return true;
    }
    private void LocomotionForm(StackPanel Body,string Type,JsonObject Members,string?MeshPath){
        var Slots=ComponentForms.LocomotionSlots;
        Body.Children.Add(new TextBlock{Text="再生と切替",FontWeight=Microsoft.UI.Text.FontWeights.SemiBold});
        foreach(var Field in ComponentForms.LocomotionPlaybackFields){
            var Original=Members[Field.Member];
            var Initial=Original??Field.DefaultValue();
            var Read=this.PropertyField(Body,Field.Member,Initial,Field.Label);
            this.Fields.Add(new(Type,Field.Member,Original,()=>{
                var Updated=Read();
                if(Original==null&&JsonNode.DeepEquals(Updated,Initial)){
                    return null;
                }else{
                    return Updated;
                }
            }));
        }
        ClipChoice[]Clips=[];
        if(this.Game is{}Game){
            try{
                Clips=this.Workspace.AnimationClipChoices(Game,MeshPath,Slots.Select(Slot=>(string?)Members[Slot.Member]??""));
            }catch(Exception Error)when(Error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException){
                Body.Children.Add(new TextBlock{Text="クリップの候補を読めません。 "+Error.Message,TextWrapping=TextWrapping.Wrap});
            }
        }
        Body.Children.Add(new TextBlock{Text="アニメーション割り当て",FontWeight=Microsoft.UI.Text.FontWeights.SemiBold});
        Body.Children.Add(new TextBlock{Opacity=.75,TextWrapping=TextWrapping.Wrap,
            Text="方向別の欄が空なら、その歩き・走りの「前」のクリップを使います。"});
        foreach(var Slot in Slots){
            Members.TryGetPropertyValue(Slot.Member,out var Original);
            var Current=(string?)Original??"";
            var Empty="前のクリップを使う";
            if(Slot.Required){Empty="未設定";}
            var Items=new List<ClipOption>{new("",Empty)};
            if(Current!=""&&Clips.All(Clip=>Clip.Value!=Current)){Items.Add(new(Current,"現在: "+Current));}
            Items.AddRange(Clips.Select(Clip=>new ClipOption(Clip.Value,Clip.Label)));
            var Box=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch,ItemsSource=Items.Select(Item=>Item.Label).ToList()};
            Box.SelectedIndex=Items.FindIndex(Item=>Item.Value==Current);
            ToolTipService.SetToolTip(Box,Current);
            AutomationProperties.SetName(Box,"クリップ · "+Slot.Label);
            var Label=new TextBlock{Text=Slot.Label,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
            void Mark(){
                var Missing=Slot.Required&&Items[Math.Max(Box.SelectedIndex,0)].Value=="";
                Label.Text=Slot.Label;
                if(Missing){Label.Text+=" （必須）";}
                Label.Opacity=1;
                if(!Slot.Required&&Items[Math.Max(Box.SelectedIndex,0)].Value==""){Label.Opacity=.7;}
            }
            Mark();
            Box.SelectionChanged+=(_,_)=>{
                Mark();
                ToolTipService.SetToolTip(Box,Items[Math.Max(Box.SelectedIndex,0)].Value);
                this.InspectorChanged();
            };
            var Row=new Grid{ColumnSpacing=6};
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(1.8,GridUnitType.Star)});
            Grid.SetColumn(Box,1);
            Row.Children.Add(Label);
            Row.Children.Add(Box);
            Body.Children.Add(Row);
            this.Fields.Add(new(Type,Slot.Member,Original,()=>{
                var Picked=Items[Math.Max(Box.SelectedIndex,0)].Value;
                if(Original==null&&Picked==""){return null;}
                return JsonValue.Create(Picked);
            }));
        }
    }
    private void ParticleForm(StackPanel Body,string Type,JsonObject Members){
        Body.Children.Add(new TextBlock{Opacity=.75,TextWrapping=TextWrapping.Wrap,
            Text="ノードの位置から一度だけ放出します。各粒子は寿命の間に、開始時から終了時の大きさへ一定の割合で変わります。同じシードなら毎回同じ飛び方になります。"});
        // プレビューは値を変えながら見るため、欄より上に置く。中身は欄を作った後で入れる。
        var PreviewArea=new StackPanel{Spacing=6};
        Body.Children.Add(PreviewArea);
        var Readers=new Dictionary<string,Func<JsonNode?>>(StringComparer.Ordinal);
        Action?Refresh=null;
        foreach(var Field in ComponentForms.ParticleFields){
            Members.TryGetPropertyValue(Field.Member,out var Original);
            var Label=new TextBlock{Text=Field.Label,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
            FrameworkElement Editor;
            Func<JsonNode?>Read;
            if(Field.Kind==ParticleFieldKind.Shape){
                var Shapes=ComponentForms.PrimitiveShapes.ToList();
                var Box=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch,ItemsSource=Shapes};
                Box.SelectedIndex=Math.Max(Shapes.IndexOf((string?)Original??Field.Default),0);
                Box.SelectionChanged+=(_,_)=>{
                    this.InspectorChanged();
                    Refresh?.Invoke();
                };
                Editor=Box;
                Read=()=>{
                    var Picked=Shapes[Math.Max(Box.SelectedIndex,0)];
                    if(Original==null&&Picked==Field.Default){return null;}
                    return JsonValue.Create(Picked);
                };
            }else{
                var Shown=Original?.ToJsonString()??"";
                if(Original is JsonValue Value&&Value.TryGetValue<string>(out var Text)){Shown=Text;}
                var Default=Field.Default;
                if(Default==""){Default="（なし）";}
                var Input=new TextBox{Text=Shown,PlaceholderText="既定 "+Default,MinWidth=42};
                if(Field.Kind!=ParticleFieldKind.Text){Input.TextAlignment=TextAlignment.Right;}
                Input.TextChanged+=(_,_)=>{
                    this.InspectorChanged();
                    Refresh?.Invoke();
                };
                Editor=Input;
                if(Field.Kind==ParticleFieldKind.Seed){
                    var Shuffle=new Button{Content="別の値"};
                    AutomationProperties.SetName(Shuffle,"乱数シードを変える");
                    Shuffle.Click+=(_,_)=>Input.Text=Random.Shared.Next(1,int.MaxValue).ToString(CultureInfo.InvariantCulture);
                    var Pair=new Grid{ColumnSpacing=4};
                    Pair.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
                    Pair.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                    Grid.SetColumn(Shuffle,1);
                    Pair.Children.Add(Input);
                    Pair.Children.Add(Shuffle);
                    Editor=Pair;
                }
                Read=()=>ReadParticleField(Field,Original,Input.Text);
                AutomationProperties.SetName(Input,Field.Label);
            }
            AutomationProperties.SetName(Editor,Field.Label);
            var Row=new Grid{ColumnSpacing=6};
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(1.4,GridUnitType.Star)});
            Grid.SetColumn(Editor,1);
            Row.Children.Add(Label);
            Row.Children.Add(Editor);
            Body.Children.Add(Row);
            this.Fields.Add(new(Type,Field.Member,Original,Read));
            Readers[Field.Member]=Read;
        }
        var Defaults=ComponentForms.ParticleFields.ToDictionary(Field=>Field.Member,Field=>Field.Default,StringComparer.Ordinal);
        Refresh=this.AddParticlePreview(PreviewArea,()=>ParticleSettings(Member=>{
            var Node=Readers[Member]();
            if(Node==null){return Defaults[Member];}
            if(Node is JsonValue Value&&Value.TryGetValue<string>(out var Text)){return Text;}
            return Node.ToJsonString();
        }));
    }
    /// <summary>空欄は変更なし（シーンにない項目は実行側の既定値のまま）として扱う。</summary>
    private static JsonNode?ReadParticleField(ParticleField Field,JsonNode?Original,string Text){
        Text=Text.Trim();
        if(Text==""){return Original;}
        if(Field.Kind==ParticleFieldKind.Text){return JsonValue.Create(Text);}
        if(!decimal.TryParse(Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var Value)){
            throw new InvalidDataException(Field.Label+" には数値を入力してください。");
        }
        var Whole=Field.Kind is ParticleFieldKind.Integer or ParticleFieldKind.Seed;
        if(Whole&&decimal.Truncate(Value)!=Value){throw new InvalidDataException(Field.Label+" には整数を入力してください。");}
        if(Field.Minimum is{}Minimum&&Value<Minimum||Field.Maximum is{}Maximum&&Value>Maximum){
            var Range=$"{Field.Minimum} 以上";
            if(Field.Maximum is{}Upper){Range=$"{Field.Minimum}〜{Upper}";}
            throw new InvalidDataException($"{Field.Label}は {Range} にしてください。");
        }
        if(Whole){return JsonValue.Create((long)Value);}
        return JsonValue.Create(Value);
    }
}
