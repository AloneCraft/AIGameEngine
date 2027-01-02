using System.Globalization;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Automation;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 移動アニメーションとパーティクルの専用インスペクター。シーンに書かれていない項目も既定値付きで並べ、
/// 変更した項目だけを他のインスペクターと同じ編集経路（<see cref="SceneEditing.EditMembers"/>）で書き込む。
/// </summary>
public sealed partial class StudioPage{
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
        if(this.Game is {} Game){
            try{
                Clips=this.Workspace.AnimationClipChoices(Game,MeshPath,Slots.Select(Slot=>(string?)Members[Slot.Member]??""));
            }catch(Exception Error)when(Error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException){
                Body.Children.Add(new TextBlock{Text=T("クリップの候補を読めません。 ","Cannot read the clip list. ","No se puede leer la lista de clips. ","无法读取剪辑候选。 ","클립 후보를 읽을 수 없습니다. ")+Error.Message,TextWrapping=TextWrapping.Wrap});
            }
        }
        Body.Children.Add(Ui.Line("film",T("アニメーション割り当て","Animation assignment","Asignación de animaciones","动画分配","애니메이션 지정")));
        Body.Children.Add(new TextBlock{Opacity=.75,TextWrapping=TextWrapping.Wrap,
            Text=T("方向別の欄が空なら、その歩き・走りの「前」のクリップを使います。","If a direction is empty, the \"forward\" clip of that walk or run is used.","Si una dirección está vacía, se usa el clip \"adelante\" de esa marcha o carrera.","方向栏为空时，使用该步行/奔跑的“前”剪辑。","방향별 칸이 비어 있으면 해당 걷기·달리기의 \"앞\" 클립을 사용합니다.")});
        foreach(var Slot in Slots){
            Members.TryGetPropertyValue(Slot.Member,out var Original);
            var Current=(string?)Original??"";
            var Empty=T("前のクリップを使う","Use the forward clip","Usar el clip adelante","使用向前的剪辑","앞 클립 사용");
            if(Slot.Required){Empty=T("未設定","Not set","Sin asignar","未设置","설정 안 함");}
            var Items=new List<ClipOption>{new("",Empty)};
            if(Current!=""&&Clips.All(Clip=>Clip.Value!=Current)){Items.Add(new(Current,T("現在: ","Current: ","Actual: ","当前：","현재: ")+Path.ChangeExtension(Ui.ShortPath(Current),null)));}
            Items.AddRange(Clips.Select(Clip=>new ClipOption(Clip.Value,Clip.Label)));
            var Box=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch,ItemsSource=Items.Select(Item=>Item.Label).ToList()};
            Box.SelectedIndex=Items.FindIndex(Item=>Item.Value==Current);
            ToolTipService.SetToolTip(Box,Current);
            AutomationProperties.SetName(Box,T("クリップ · ","Clip · ","Clip · ","剪辑 · ","클립 · ")+Slot.Label);
            var Label=new TextBlock{Text=Slot.Label,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
            void Mark(){
                var Missing=Slot.Required&&Items[Math.Max(Box.SelectedIndex,0)].Value=="";
                Label.Text=Slot.Label;
                if(Missing){Label.Text+=T(" （必須）"," (required)"," (obligatorio)"," （必填）"," (필수)");}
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
            Text=T("ノードの位置から一度だけ放出します。各粒子は寿命の間に、開始時から終了時の大きさへ一定の割合で変わります。同じシードなら毎回同じ飛び方になります。","Emits once from the node position. Each particle changes steadily from start size to end size over its life. The same seed gives the same motion every time.","Emite una sola vez desde la posición del nodo. Cada partícula cambia de forma uniforme del tamaño inicial al final durante su vida. Con la misma semilla, el movimiento es igual.","从节点位置只发射一次。每个粒子在寿命内从初始大小匀速变为结束大小。种子相同则每次运动一致。","노드 위치에서 한 번만 방출합니다. 각 입자는 수명 동안 시작 크기에서 끝 크기로 일정하게 변합니다. 시드가 같으면 매번 같게 날아갑니다.")});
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
                if(Default==""){Default=T("（なし）","(none)","(ninguno)","（无）","(없음)");}
                var Input=new TextBox{Text=Shown,PlaceholderText=T("既定 ","Default ","Predet. ","默认 ","기본값 ")+Default,MinWidth=42};
                Input.TextChanged+=(_,_)=>{
                    this.InspectorChanged();
                    Refresh?.Invoke();
                };
                Editor=Input;
                Cells=[Input];
                if(Field.Kind==ParticleFieldKind.Seed){
                    var Shuffle=Ui.Button("reload",T("別の値","Reroll","Otro valor","换一个值","다른 값"));
                    AutomationProperties.SetName(Shuffle,T("乱数シードを変える","Change random seed","Cambiar semilla","更改随机种子","난수 시드 변경"));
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
            throw new InvalidDataException(Field.Label+T(" には数値を入力してください。",": enter a number.",": introduce un número."," 请输入数值。","에는 숫자를 입력하세요."));
        }
        var Whole=Field.Kind is ParticleFieldKind.Integer or ParticleFieldKind.Seed;
        if(Whole&&decimal.Truncate(Value)!=Value){throw new InvalidDataException(Field.Label+T(" には整数を入力してください。",": enter an integer.",": introduce un número entero."," 请输入整数。","에는 정수를 입력하세요."));}
        if(Field.Minimum is {} Minimum&&Value<Minimum||Field.Maximum is {} Maximum&&Value>Maximum){
            var Range=T($"{Field.Minimum} 以上",$"{Field.Minimum} or more",$"{Field.Minimum} o más",$"{Field.Minimum} 以上",$"{Field.Minimum} 이상");
            if(Field.Maximum is {} Upper){Range=T($"{Field.Minimum}〜{Upper}",$"{Field.Minimum}–{Upper}",$"{Field.Minimum}–{Upper}",$"{Field.Minimum}～{Upper}",$"{Field.Minimum}~{Upper}");}
            throw new InvalidDataException(T($"{Field.Label}は {Range} にしてください。",$"{Field.Label} must be {Range}.",$"{Field.Label} debe ser {Range}.",$"{Field.Label} 须为 {Range}。",$"{Field.Label}은(는) {Range}(으)로 하세요."));
        }
        if(Whole){return JsonValue.Create((long)Value);}
        return JsonValue.Create(Value);
    }
}
