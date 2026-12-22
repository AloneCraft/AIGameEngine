using System.Globalization;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Automation;

namespace AIGameEngine.Studio;

/// <summary>
/// 移動アニメーションとパーティクルの専用インスペクター。シーンに書かれていない項目も既定値付きで並べ、
/// 変更した項目だけを他のインスペクターと同じ編集経路（<see cref="SceneEditing.EditMembers"/>）で書き込む。
/// </summary>
public sealed partial class StudioPage {
    private sealed record ClipOption(string Value,string Label);

    /// <summary>専用の表を持つ部品なら表を作り、表に含めたメンバーの名前を返す。残りは共通の欄で表示する。</summary>
    private HashSet<string> AddComponentForm(StackPanel Body,string Type,JsonObject Members,JsonObject Node,DetailLine Head){
        if(Type==ComponentForms.LocomotionType){
            var Mesh=(Node["components"] as JsonArray??[]).OfType<JsonObject>()
                .FirstOrDefault(Component=>(string?)Component["type"]==ComponentForms.SkeletalMeshType);
            this.LocomotionForm(Body,Type,Members,(string?)Mesh?["members"]?["AssetPath"],Head);
            return ComponentForms.LocomotionSlots.Select(Slot=>Slot.Member).ToHashSet(StringComparer.Ordinal);
        }
        if(Type==ComponentForms.ParticleBurstType){
            this.ParticleForm(Body,Type,Members,Head);
            return ComponentForms.ParticleFields.Select(Field=>Field.Member).ToHashSet(StringComparer.Ordinal);
        }
        return [];
    }

    /// <summary>専用の表の値。シーンの元の値と比べ、変わったものだけを書く。</summary>
    private void AddFormField(string Type,string Member,JsonNode? Original,Func<JsonNode?> Read)=>this.Fields.Add(new(()=>{
        var Next=Read();
        if(JsonNode.DeepEquals(Original,Next)){return null;}
        return new(Type,Member,Original,Next);
    },()=>Original=Read()));
    private void AddFormLine(StackPanel Body,string Type,string Member,Grid Row,DetailLine Head,params Control[] Cells){
        Body.Children.Add(Row);
        this.Lines.Add(new(){Key=Type[(Type.LastIndexOf('.')+1)..]+"/"+Member,Root=Row,Parent=Head,
            Cells=Cells.Select(Cell=>new DetailCell(()=>Cell)).ToArray()});
    }

    private void LocomotionForm(StackPanel Body,string Type,JsonObject Members,string? MeshPath,DetailLine Head){
        var Slots=ComponentForms.LocomotionSlots;
        ClipChoice[] Clips=[];
        if(this.Game is { } Game){
            try{
                Clips=this.Workspace.AnimationClipChoices(Game,MeshPath,Slots.Select(Slot=>(string?)Members[Slot.Member]??""));
            }catch(Exception Error)when(Error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException){
                Body.Children.Add(new TextBlock{Text="クリップの候補を読めません。 "+Error.Message,TextWrapping=TextWrapping.Wrap});
            }
        }
        Body.Children.Add(Ui.Line("film","アニメーション割り当て"));
        Body.Children.Add(new TextBlock{Opacity=.75,TextWrapping=TextWrapping.Wrap,
            Text="方向別の欄が空なら、その歩き・走りの「前」のクリップを使います。"});
        foreach(var Slot in Slots){
            Members.TryGetPropertyValue(Slot.Member,out var Original);
            var Current=(string?)Original??"";
            var Empty="前のクリップを使う";
            if(Slot.Required){Empty="未設定";}
            var Items=new List<ClipOption>{new("",Empty)};
            if(Current!=""&&Clips.All(Clip=>Clip.Value!=Current)){Items.Add(new(Current,"現在: "+Path.ChangeExtension(Ui.ShortPath(Current),null)));}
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
            var Row=new Grid{ColumnSpacing=UiScale.Gap};
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(2.6,GridUnitType.Star)});
            Grid.SetColumn(Box,1);
            Row.Children.Add(Label);
            Row.Children.Add(Box);
            this.AddFormLine(Body,Type,Slot.Member,Row,Head,Box);
            this.AddFormField(Type,Slot.Member,Original,()=>{
                var Picked=Items[Math.Max(Box.SelectedIndex,0)].Value;
                if(Original==null&&Picked==""){return null;}
                return JsonValue.Create(Picked);
            });
        }
    }

    private void ParticleForm(StackPanel Body,string Type,JsonObject Members,DetailLine Head){
        Body.Children.Add(new TextBlock{Opacity=.75,TextWrapping=TextWrapping.Wrap,
            Text="ノードの位置から一度だけ放出します。各粒子は寿命の間に、開始時から終了時の大きさへ一定の割合で変わります。同じシードなら毎回同じ飛び方になります。"});
        // プレビューは値を変えながら見るため、欄より上に置く。中身は欄を作った後で入れる。
        var PreviewArea=new StackPanel{Spacing=UiScale.Gap};
        Body.Children.Add(PreviewArea);
        var Readers=new Dictionary<string,Func<JsonNode?>>(StringComparer.Ordinal);
        Action? Refresh=null;
        foreach(var Field in ComponentForms.ParticleFields){
            Members.TryGetPropertyValue(Field.Member,out var Original);
            var Label=new TextBlock{Text=Field.Label,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
            FrameworkElement Editor;
            Control[] Cells;
            Func<JsonNode?> Read;
            if(Field.Kind==ParticleFieldKind.Shape){
                var Shapes=ComponentForms.PrimitiveShapes.ToList();
                var Box=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch,ItemsSource=Shapes};
                Box.SelectedIndex=Math.Max(Shapes.IndexOf((string?)Original??Field.Default),0);
                Box.SelectionChanged+=(_,_)=>{
                    this.InspectorChanged();
                    Refresh?.Invoke();
                };
                Editor=Box;
                Cells=[Box];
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
                Input.TextChanged+=(_,_)=>{
                    this.InspectorChanged();
                    Refresh?.Invoke();
                };
                Editor=Input;
                Cells=[Input];
                if(Field.Kind==ParticleFieldKind.Seed){
                    var Shuffle=Ui.Button("reload","別の値");
                    AutomationProperties.SetName(Shuffle,"乱数シードを変える");
                    Shuffle.Click+=(_,_)=>Input.Text=Random.Shared.Next(1,int.MaxValue).ToString(CultureInfo.InvariantCulture);
                    var Pair=new Grid{ColumnSpacing=UiScale.Gap};
                    Pair.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
                    Pair.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                    Grid.SetColumn(Shuffle,1);
                    Pair.Children.Add(Input);
                    Pair.Children.Add(Shuffle);
                    Editor=Pair;
                    Cells=[Input,Shuffle];
                }
                Read=()=>ReadParticleField(Field,Original,Input.Text);
                AutomationProperties.SetName(Input,Field.Label);
            }
            AutomationProperties.SetName(Editor,Field.Label);
            var Row=new Grid{ColumnSpacing=UiScale.Gap};
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(1.5,GridUnitType.Star)});
            Grid.SetColumn(Editor,1);
            Row.Children.Add(Label);
            Row.Children.Add(Editor);
            this.AddFormLine(Body,Type,Field.Member,Row,Head,Cells);
            this.AddFormField(Type,Field.Member,Original,Read);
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
    private static JsonNode? ReadParticleField(ParticleField Field,JsonNode? Original,string Text){
        Text=Text.Trim();
        if(Text==""){return Original;}
        if(Field.Kind==ParticleFieldKind.Text){return JsonValue.Create(Text);}
        if(!decimal.TryParse(Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var Value)){
            throw new InvalidDataException(Field.Label+" には数値を入力してください。");
        }
        var Whole=Field.Kind is ParticleFieldKind.Integer or ParticleFieldKind.Seed;
        if(Whole&&decimal.Truncate(Value)!=Value){throw new InvalidDataException(Field.Label+" には整数を入力してください。");}
        if(Field.Minimum is { } Minimum&&Value<Minimum||Field.Maximum is { } Maximum&&Value>Maximum){
            var Range=$"{Field.Minimum} 以上";
            if(Field.Maximum is { } Upper){Range=$"{Field.Minimum}〜{Upper}";}
            throw new InvalidDataException($"{Field.Label}は {Range} にしてください。");
        }
        if(Whole){return JsonValue.Create((long)Value);}
        return JsonValue.Create(Value);
    }
}
