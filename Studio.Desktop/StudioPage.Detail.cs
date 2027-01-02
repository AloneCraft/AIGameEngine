using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 詳細の欄。C# の型の一覧（<see cref="ComponentCatalog"/>）から、部品が持つ値を宣言の順に並べる。
/// 行と欄の間は矢印で移り、Enter か F2 で編集を始める。
/// </summary>
public sealed partial class StudioPage{
    private sealed record DetailCell(Func<Control?> Target,EditCell? Edit=null);
    /// <summary>キーで移る 1 行。見出しは <see cref="Section"/> を持つ。</summary>
    private sealed class DetailLine{
        internal required string Key{get;init;}
        internal required FrameworkElement Root{get;init;}
        internal required DetailCell[] Cells{get;init;}
        internal DetailLine? Parent{get;init;}
        internal Expander? Section{get;init;}
        /// <summary>部品そのものの見出し。Tab で止まる。</summary>
        internal bool IsPart{get;init;}
        internal Action? Reset{get;init;}
    }
    private static readonly string[] AxisFills=["UiAxisRFill","UiAxisUFill","UiAxisFFill"];
    /// <summary>物の識別に使う値。画面には出さない。</summary>
    private static readonly HashSet<string> HiddenTypes=new(["ReferenceFrameId","StableId"],StringComparer.Ordinal);

    private ComponentCatalog? Catalog;
    /// <summary>最後のビルドに失敗し、その前の型の一覧を使っているか。</summary>
    private bool CatalogStale;
    private readonly List<DetailLine> Lines=[];
    private readonly HashSet<string> OpenParts=new(["Transform"],StringComparer.Ordinal);
    private readonly HashSet<string> FoldedGroups=new(StringComparer.Ordinal);
    private readonly Dictionary<string,string?> ComponentSources=new(StringComparer.Ordinal);
    /// <summary>最後にいた行と欄。別の物を選んでも、同じ欄から続けられるようにする。</summary>
    private (string Key,int Cell) Spot=("Transform",0);
    private int DetailColumn;

    /// <summary>ゲームを開いたときとビルドの後に、型の一覧を読み直す。</summary>
    private void ReadCatalog(){
        this.ComponentSources.Clear();
        this.Catalog=null;
        this.CatalogStale=false;
        if(this.Game is not {} Game){return;}
        try{
            this.Catalog=ComponentCatalog.Load(this.Workspace.GameDirectory(Game));
        }catch(Exception Error)when(Error is IOException or InvalidDataException or UnauthorizedAccessException){this.ShowError(Error);}
    }

    // ---- 部品と値の欄 ----

    /// <param name="Open">前に開いた部品でなくても、開いた状態で出す。</param>
    private void AddPart(JsonObject Component,JsonObject Node,bool Open){
        var Type=(string)Component["type"]!;
        var Name=Type[(Type.LastIndexOf('.')+1)..];
        var Members=Component["members"] as JsonObject??new JsonObject();
        var Declared=this.Catalog?.Component(Type);
        var Body=new StackPanel{Spacing=UiScale.Gap};
        var Card=new Expander{Header=new UiTitle(Name,Declared?.Label??ComponentCatalog.LabelOf(Type)),Content=Body,IsExpanded=Open||this.OpenParts.Contains(Name)};
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Card,Name);
        Card.RegisterPropertyChangedCallback(Expander.IsExpandedProperty,(_,_)=>{
            if(Card.IsExpanded){this.OpenParts.Add(Name);UiMotion.Enter(Body,SlideMs,-6);}else{this.OpenParts.Remove(Name);}
        });
        ToolTipService.SetToolTip(Card,Type);
        this.ComponentCards.Children.Add(Card);
        var Head=new DetailLine{Key=Name,Root=Card,Cells=[new(()=>SectionHead(Card))],Section=Card,IsPart=true};
        this.Lines.Add(Head);
        if(this.Catalog!=null&&Declared==null){Body.Children.Add(Notice(T("C# に ","C# has no ","En C# no existe ","C# 中没有 ","C#에 ")+Name+T(" がありません。保存した値は残しています。"," . The saved value is kept."," . Se conserva el valor guardado.","。保存的值仍保留。","이(가) 없습니다. 저장한 값은 남겨 둡니다.")));}
        var Covered=this.AddComponentForm(Body,Type,Members,Node,Head);
        if(Declared!=null){
            foreach(var Member in Declared.Members.Where(Member=>!Covered.Contains(Member.Name)&&!HiddenTypes.Contains(Member.Type.Name))){
                this.AddMember(Body,Type,Name,Member,Members,Head);
            }
            foreach(var Pair in Members.Where(Pair=>!Covered.Contains(Pair.Key)&&Declared.Members.All(Member=>Member.Name!=Pair.Key))){
                this.AddLostMember(Body,Type,Pair.Key,Pair.Value,Head);
            }
        }else{
            foreach(var Pair in Members.Where(Pair=>!Covered.Contains(Pair.Key))){
                this.AddMember(Body,Type,Name,ComponentCatalog.Undeclared(Type,Pair.Key,Pair.Value),Members,Head);
            }
        }
        if(Body.Children.Count==0){Body.Children.Add(Ui.Text(T("設定項目なし","No settings","Sin ajustes","无设置项","설정 항목 없음"),Quiet:true));}
        if(this.ComponentSource(Type) is {} Source){
            this.AddAction(Body,Name+"/source",Ui.Button("cs",T($"{Path.GetFileName(Source)} を開く",$"Open {Path.GetFileName(Source)}",$"Abrir {Path.GetFileName(Source)}",$"打开 {Path.GetFileName(Source)}",$"{Path.GetFileName(Source)} 열기"),()=>this.OpenFile(Source)),Head);
        }
    }

    private static Grid Notice(string Text){
        var Row=Ui.Line("error",Text,null,Ui.Brush("UiWarn"));
        Row.Children.OfType<TextBlock>().Single().TextWrapping=TextWrapping.Wrap;
        return Row;
    }
    private void AddAction(StackPanel Body,string Key,Button Action,DetailLine Parent){
        Action.HorizontalAlignment=HorizontalAlignment.Stretch;
        Body.Children.Add(Action);
        this.Lines.Add(new(){Key=Key,Root=Action,Cells=[new(()=>Action)],Parent=Parent});
    }

    private void AddMember(StackPanel Body,string Type,string Part,FieldMember Member,JsonObject Members,DetailLine Parent){
        var Written=Members.TryGetPropertyValue(Member.Name,out var Original);
        var Value=new MemberValue(Member,Original,Written);
        this.Fields.Add(new(()=>Value.Edit(Type),Value.Accept));
        this.AddField(Body,Value,Member,[],Part+"/"+Member.Name,Parent,0);
    }

    /// <summary>C# から消えた値。勝手には消さず、選んでもらう。</summary>
    private void AddLostMember(StackPanel Body,string Type,string Name,JsonNode? Original,DetailLine Parent){
        var Row=Notice(Name+T(" は C# にありません。保存した値は残しています。"," is not in C#. The saved value is kept."," no está en C#. Se conserva el valor guardado."," 不在 C# 中。保存的值仍保留。","은(는) C#에 없습니다. 저장한 값은 남겨 둡니다."));
        var Removed=false;
        this.Fields.Add(new(()=>Removed?new SceneMemberEdit(Type,Name,Original,null,Remove:true):null,()=>Removed=false));
        Body.Children.Add(Row);
        Button? Remove=null;
        Remove=Ui.Button("close",T($"{Name} を消す",$"Remove {Name}",$"Quitar {Name}",$"删除 {Name}",$"{Name} 지우기"),()=>{
            Removed=true;
            Row.Visibility=Visibility.Collapsed;
            Remove!.Visibility=Visibility.Collapsed;
            this.InspectorChanged();
            this.FocusDetail();
        });
        this.AddAction(Body,Type+"/lost/"+Name,Remove,Parent);
    }

    private static string FieldIcon(FieldType Type)=>Type.Kind switch{
        FieldKind.Number or FieldKind.Integer=>"number",
        FieldKind.Boolean=>"bool",
        FieldKind.Choice=>"enum",
        FieldKind.Text=>"text",
        _=>Type.Name switch{
            "LinearLightColor"=>"material",
            RotationValue.TypeName=>"rotate",
            _ when Type.IsRow=>"move",
            _ when Type.IsUnit=>"number",
            _=>"struct",
        },
    };

    private void AddField(StackPanel Body,MemberValue Value,FieldMember Member,string[] At,string Key,DetailLine Parent,int Depth){
        var Type=Member.Type;
        var Saved=Value.Read(At);
        if(Type.Kind is FieldKind.Unknown){Type=ComponentCatalog.Infer(Saved);}
        var Turn=Type.Name==RotationValue.TypeName;
        if(!Turn&&!Type.IsRow&&!Type.IsUnit&&Type.Kind is FieldKind.Group or FieldKind.List){
            this.AddGroup(Body,Value,Member,Type,Saved,At,Key,Parent,Depth);
            return;
        }
        var Name=string.Join('.',new[]{Value.Member.Name}.Concat(At));
        var Row=new Grid{ColumnSpacing=UiScale.Gap};
        Row.ColumnDefinitions.Add(new(){Width=new GridLength(2,GridUnitType.Star)});
        Row.ColumnDefinitions.Add(new(){Width=new GridLength(3,GridUnitType.Star)});
        var Label=Ui.Line(FieldIcon(Type),Member.Label);
        Label.Margin=new Thickness(1+Depth*8,0,0,0);
        Label.Background=Ui.Brush("UiClear");
        ToolTipService.SetToolTip(Label,Describe(Member,Type,Value.Default(At)));
        if(Type.IsNumber||Type.IsUnit&&Type.Members.Count==1){
            // 数値 1 つの行は欄に余裕がある。似た名前を見分けられるよう、名前が入りきるまで名前の側を広げる。
            Row.ColumnDefinitions[0].Width=GridLength.Auto;
            Row.ColumnDefinitions[1].Width=new GridLength(1,GridUnitType.Star);
            Row.SizeChanged+=(_,Args)=>{
                if(Args.NewSize.Width==Args.PreviousSize.Width){return;}
                var Room=Math.Max(0,Args.NewSize.Width-UiScale.Gap);
                Row.ColumnDefinitions[0].MinWidth=Room*.4;
                Row.ColumnDefinitions[0].MaxWidth=Math.Max(Room*.4,Room-UiScale.Size(66));
            };
        }
        var Text=Label.Children.OfType<TextBlock>().Single();
        var Cells=new List<DetailCell>();
        var Edits=new List<EditCell>();
        var Tools=new ValueRow();
        Grid.SetColumn(Tools,1);
        Action? Sync=null;
        Button? Reset=null;
        Button? Pin=null;
        // 回転の既定値は型の一覧に出ないため、3 つの角度がすべて 0 かどうかで決める。
        bool IsMoved(){
            if(Turn){return RotationValue.Read(Value.Read(At)).Any(Angle=>NumberInput.Shorten(Angle,6)!="0");}
            return Value.IsChanged(At);
        }
        void Mark(){
            var Changed=IsMoved();
            Text.Foreground=Ui.Brush(Changed?"UiInk":"UiSub");
            if(Reset!=null){Reset.Visibility=Changed&&this.Catalog!=null?Visibility.Visible:Visibility.Collapsed;}
            // 書かれていない値は、欄にいる間だけ「場面に書く」を出す。
            if(Pin!=null){
                var Here=Row.XamlRoot!=null&&Contains(Row,this.FocusedElement());
                Pin.Visibility=Here&&!Changed&&!Value.IsWritten&&this.Catalog!=null?Visibility.Visible:Visibility.Collapsed;
            }
        }
        void Touched(){
            Mark();
            this.InspectorChanged();
        }
        void Refresh(){
            foreach(var Edit in Edits){Edit.Refresh();}
            Sync?.Invoke();
        }
        void Add(EditCell Cell){
            Cell.Remember=()=>{
                var Before=Value.Save();
                return ()=>Value.Restore(Before);
            };
            Cell.Changed+=()=>{
                Sync?.Invoke();
                Touched();
            };
            Edits.Add(Cell);
            Cells.Add(new(()=>Cell.Box,Cell));
            Tools.AddCell(Cell);
        }
        string? Number(string[] Path)=>Value.Read(Path) is {} Node&&Node.GetValueKind()==JsonValueKind.Number?Node.ToJsonString():null;
        void Put(string[] Path,string Next){
            // 値も既定値も分からないときは、残りの軸を 0 にして全体を書く。
            if(Path.Length>At.Length&&Value.Read(At)==null){
                Value.Write(new JsonObject(Type.Members.Select(Item=>KeyValuePair.Create<string,JsonNode?>(Item.Name,JsonValue.Create(0)))),At);
            }
            Value.Write(JsonNode.Parse(Next),Path);
        }
        if(Turn){
            foreach(var (Axis,Index) in new[]{"R","U","F"}.Select((Axis,Index)=>(Axis,Index))){
                Add(new NumberCell(Name+"."+Axis,Axis,AxisFills[Index],false,.01m,()=>RotationValue.Read(Value.Read(At))[Index],Next=>{
                    var Turns=RotationValue.Read(Value.Read(At));
                    Turns[Index]=Next;
                    Value.Write(RotationValue.Write(Turns),At);
                }));
            }
        }else if(Type.IsRow||Type.IsUnit){
            if(Type.Name=="LinearLightColor"){Sync=this.AddColor(Tools,Cells,Name,Type,()=>Value.Read(At),Next=>{
                Value.Write(Next,At);
                Refresh();
                Touched();
            });}
            for(var Index=0;Index<Type.Members.Count;Index++){
                var Item=Type.Members[Index];
                var Path=At.Append(Item.Name).ToArray();
                string? Fill=null;
                if(Type.IsRow&&Index<AxisFills.Length){Fill=AxisFills[Index];}
                string? Prefix=Item.Name;
                if(Type.IsUnit&&Prefix=="Value"){Prefix=null;}
                Add(new NumberCell(Name+"."+Item.Name,Prefix,Fill,Item.Type.Kind==FieldKind.Integer,Item.Type.Kind==FieldKind.Integer?1:.1m,
                    ()=>Number(Path),Next=>Put(Path,Next)));
            }
        }else if(Type.IsNumber){
            var Whole=Type.Kind==FieldKind.Integer;
            Add(new NumberCell(Name,null,null,Whole,Whole?1:.1m,()=>Number(At),Next=>Put(At,Next)));
        }else if(Type.Kind==FieldKind.Text&&IsLongText(At.Length>0?At[^1]:Value.Member.Name,(string?)Saved)){
            var Box=new TextBox{AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,IsSpellCheckEnabled=false,MaxHeight=160,HorizontalAlignment=HorizontalAlignment.Stretch};
            AutomationProperties.SetName(Box,Name);
            // 入力欄は改行を CR で持つため、保存する形（LF）とそろえて比べる。
            string Lines()=>Box.Text.Replace("\r\n","\n").Replace('\r','\n');
            Sync=()=>{if(Lines()!=((string?)Value.Read(At)??"")){Box.Text=(string?)Value.Read(At)??"";}};
            Sync();
            Box.TextChanged+=(_,_)=>{
                if(Lines()==((string?)Value.Read(At)??"")){return;}
                Value.Write(JsonValue.Create(Lines()),At);
                Touched();
            };
            Cells.Add(new(()=>Box));
            Tools.AddCell(Box);
        }else if(Type.Kind==FieldKind.Text){
            Add(new TextCell(Name,()=>(string?)Value.Read(At)??"",Next=>Value.Write(JsonValue.Create(Next),At)));
        }else if(Type.Kind==FieldKind.Boolean){
            var Box=new CheckBox{VerticalAlignment=VerticalAlignment.Center};
            AutomationProperties.SetName(Box,Name);
            Sync=()=>Box.IsChecked=Value.Read(At)?.GetValueKind()==JsonValueKind.True;
            Sync();
            void Toggled(){
                if((Value.Read(At)?.GetValueKind()==JsonValueKind.True)==(Box.IsChecked==true)){return;}
                Value.Write(JsonValue.Create(Box.IsChecked==true),At);
                Touched();
            }
            Box.Checked+=(_,_)=>Toggled();
            Box.Unchecked+=(_,_)=>Toggled();
            Cells.Add(new(()=>Box));
            Tools.AddCell(Box);
        }else if(Type.Kind==FieldKind.Choice){
            var Choices=Type.Choices.ToList();
            // C# の一覧にない値も、選び直すまでは見せて残す。
            if((string?)Saved is {} Now&&!Choices.Contains(Now)){Choices.Insert(0,Now);}
            var Box=new ComboBox{ItemsSource=Choices.Select(Type.LabelOf).ToArray(),HorizontalAlignment=HorizontalAlignment.Stretch};
            AutomationProperties.SetName(Box,Name);
            Sync=()=>Box.SelectedIndex=Choices.IndexOf((string?)Value.Read(At)??"");
            Sync();
            Box.SelectionChanged+=(_,_)=>{
                if(Box.SelectedIndex<0||Choices[Box.SelectedIndex]==(string?)Value.Read(At)){return;}
                Value.Write(JsonValue.Create(Choices[Box.SelectedIndex]),At);
                Touched();
            };
            Cells.Add(new(()=>Box));
            Tools.AddCell(Box);
        }else{
            Tools.AddCell(Ui.Text(T("この種類の値は、コードで編集します","Edit this kind of value in code","Este tipo de valor se edita en el código","此类值请在代码中编辑","이 종류의 값은 코드에서 편집합니다"),Quiet:true));
        }
        void Restore(){
            if(!IsMoved()||this.Catalog==null){return;}
            Value.Reset(At);
            Refresh();
            Touched();
        }
        Reset=Ui.IconButton("reload",T($"{Name} を既定値に戻す",$"Reset {Name} to default",$"Restablecer {Name}",$"将 {Name} 恢复默认值",$"{Name}을(를) 기본값으로"),()=>{
            Restore();
            Cells.FirstOrDefault()?.Target()?.Focus(FocusState.Programmatic);
        });
        Reset.IsTabStop=false;
        Reset.Padding=new Thickness(0);
        Label.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Grid.SetColumn(Reset,Label.ColumnDefinitions.Count-1);
        Label.Children.Add(Reset);
        // 既定値と同じ値も場面に書けるようにする。書けば、C# の既定値が変わっても値が保たれ、数の丸めも欄の表示どおりになる。
        Pin=Ui.IconButton("pin",T($"{Name} を場面に書く",$"Write {Name} to scene",$"Escribir {Name} en la escena",$"将 {Name} 写入场景",$"{Name}을(를) 씬에 쓰기"),()=>{
            if(Value.IsWritten||Value.Read(At) is not {} Shown){return;}
            Value.Write(Shown.DeepClone(),At);
            Touched();
        });
        Pin.IsTabStop=false;
        Pin.Padding=new Thickness(0);
        Grid.SetColumn(Pin,Label.ColumnDefinitions.Count-1);
        Label.Children.Add(Pin);
        Row.GotFocus+=(_,_)=>Mark();
        Row.LostFocus+=(_,_)=>Mark();
        Mark();
        Row.Children.Add(Label);
        Row.Children.Add(Tools);
        Body.Children.Add(Row);
        if(Cells.Count>0){this.Lines.Add(new(){Key=Key,Root=Row,Cells=Cells.ToArray(),Parent=Parent,Reset=Restore});}
    }

    /// <summary>空の一覧に足す、最初の要素。</summary>
    private static JsonNode? NewItem(FieldType? Type)=>Type?.Kind switch{
        FieldKind.Number or FieldKind.Integer=>JsonValue.Create(0),
        FieldKind.Boolean=>JsonValue.Create(false),
        FieldKind.Text=>JsonValue.Create(""),
        FieldKind.Choice=>JsonValue.Create(Type.Choices.FirstOrDefault()??""),
        _=>new JsonObject(),
    };

    /// <summary>何行にもなる文章の欄。改行を含む値と、文章を入れる名前の欄。</summary>
    private static bool IsLongText(string Name,string? Saved)=>Name is "説明" or "Text"||Saved?.Contains('\n')==true;

    /// <summary>ほかの値を持つ型と、並んだ値。見出しの下に展開する。</summary>
    private void AddGroup(StackPanel Body,MemberValue Value,FieldMember Member,FieldType Type,JsonNode? Saved,string[] At,string Key,DetailLine Parent,int Depth){
        var Members=Type.Members;
        if(Type.Kind==FieldKind.List){
            Members=(Saved as JsonArray??[]).Select((Item,Index)=>new FieldMember("["+Index+"]",Type.Item??ComponentCatalog.Infer(Item),null,null)).ToArray();
        }
        var Inner=new StackPanel{Spacing=UiScale.Gap};
        var Section=new Expander{Header=new UiTitle(Member.Name,Member.Label),Content=Inner,IsExpanded=!this.FoldedGroups.Contains(Key),
            HeaderTemplate=(DataTemplate)this.Theme["UiGroupHeader"],Margin=new Thickness(Depth*8,0,0,0)};
        Section.RegisterPropertyChangedCallback(Expander.IsExpandedProperty,(_,_)=>{
            if(Section.IsExpanded){this.FoldedGroups.Remove(Key);UiMotion.Enter(Inner,SlideMs,-6);}else{this.FoldedGroups.Add(Key);}
        });
        ToolTipService.SetToolTip(Section,Describe(Member,Type,null));
        Body.Children.Add(Section);
        var Head=new DetailLine{Key=Key,Root=Section,Cells=[new(()=>SectionHead(Section))],Section=Section,Parent=Parent};
        this.Lines.Add(Head);
        if(Type.Kind==FieldKind.List){
            // 一覧は、末尾を写して増やし、末尾を減らす。
            void Change(Action<JsonArray> Edit){
                var List=Value.Read(At)?.DeepClone() as JsonArray??new JsonArray();
                Edit(List);
                Value.Write(List,At);
                this.InspectorChanged();
                this.FlushInspector();
                if(this.ActiveNodeId is {} Id){this.ShowNode(Id);}
            }
            var Grow=Ui.Button("plus",T($"{Member.Label} に追加",$"Add to {Member.Label}",$"Añadir a {Member.Label}",$"添加到 {Member.Label}",$"{Member.Label}에 추가"),()=>Change(List=>List.Add(List.Count>0?List[^1]?.DeepClone():NewItem(Type.Item))));
            var Shrink=Ui.Button("minus",T($"{Member.Label} の末尾を削除",$"Remove last from {Member.Label}",$"Quitar el último de {Member.Label}",$"删除 {Member.Label} 末项",$"{Member.Label}의 끝 삭제"),()=>Change(List=>{if(List.Count>0){List.RemoveAt(List.Count-1);}}));
            this.AddAction(Inner,Key+"/add",Grow,Head);
            this.AddAction(Inner,Key+"/remove",Shrink,Head);
        }
        foreach(var Item in Members.Where(Item=>!HiddenTypes.Contains(Item.Type.Name))){
            this.AddField(Inner,Value,Item,At.Append(Item.Name.Trim('[',']')).ToArray(),Key+"/"+Item.Name,Head,Depth+1);
        }
        if(Inner.Children.Count==0){Inner.Children.Add(Ui.Text(T("値はありません","No values","Sin valores","没有值","값 없음"),Quiet:true));}
    }

    /// <summary>色見本。押すと色を選べる。値を画面へ反映する処理を返す。</summary>
    private Action AddColor(ValueRow Tools,List<DetailCell> Cells,string Name,FieldType Type,Func<JsonNode?> Read,Action<JsonNode> Write){
        double[] Linear()=>Type.Members.Select(Member=>Read()?[Member.Name] is {} Node&&
            double.TryParse(Node.ToJsonString(),System.Globalization.CultureInfo.InvariantCulture,out var Part)?Part:0).ToArray();
        static byte Encode(double Light){
            Light=Math.Clamp(Light,0,1);
            return (byte)Math.Round(255*(Light<=.0031308?Light*12.92:1.055*Math.Pow(Light,1/2.4)-.055));
        }
        static double Decode(byte Part){
            var Light=Part/255d;
            return Light<=.04045?Light/12.92:Math.Pow((Light+.055)/1.055,2.4);
        }
        Windows.UI.Color Shown(){
            // 1 を超える明るい色は、最大の成分で割って色味だけを見せる。
            var Light=Linear();
            var Peak=Math.Max(1,Light.Max());
            return Windows.UI.Color.FromArgb(255,Encode(Light[0]/Peak),Encode(Light[1]/Peak),Encode(Light[2]/Peak));
        }
        var Swatch=new Button{Width=UiScale.Size(20),VerticalAlignment=VerticalAlignment.Stretch};
        AutomationProperties.SetName(Swatch,T($"{Name} の色を選ぶ",$"Choose color of {Name}",$"Elegir color de {Name}",$"选择 {Name} 的颜色",$"{Name} 색 선택"));
        ToolTipService.SetToolTip(Swatch,T("色を選ぶ","Choose color","Elegir color","选择颜色","색 선택"));
        void Sync()=>Swatch.Content=new Border{Background=new SolidColorBrush(Shown()),Height=UiScale.Line,Width=UiScale.Size(18)};
        Sync();
        Swatch.Click+=(_,_)=>{
            var Picker=new ColorPicker{Color=Shown(),IsAlphaEnabled=false,IsMoreButtonVisible=false,RequestedTheme=ElementTheme.Dark};
            Picker.ColorChanged+=(_,Args)=>{
                if(Args.NewColor==Shown()){return;}
                var Peak=Math.Max(1,Linear().Max());
                var Next=new[]{Args.NewColor.R,Args.NewColor.G,Args.NewColor.B};
                Write(new JsonObject(Type.Members.Select((Member,Index)=>
                    KeyValuePair.Create<string,JsonNode?>(Member.Name,JsonValue.Create(Math.Round((decimal)(Decode(Next[Index])*Peak),4))))));
            };
            var Popup=new Flyout{Content=Picker};
            Popup.Closed+=(_,_)=>Swatch.Focus(FocusState.Programmatic);
            Popup.ShowAt(Swatch);
        };
        Cells.Add(new(()=>Swatch));
        Tools.AddCell(Swatch,Fixed:true);
        return Sync;
    }

    private static string Describe(FieldMember Member,FieldType Type,JsonNode? Default){
        var Text=(Type.Name+" "+Member.Name).Trim();
        if(Member.Description is {} Summary){Text+="\n"+Summary;}
        if(Default==null){return Text;}
        return Text+T("\n既定値 ","\nDefault ","\nPredeterminado ","\n默认值 ","\n기본값 ")+Plain(Default);
        static string Plain(JsonNode Value)=>Value switch{
            JsonObject Object=>string.Join(T("　",", ",", ","，",", "),Object.Select(Pair=>Pair.Key+" "+(Pair.Value==null?T("なし","none","ninguno","无","없음"):Plain(Pair.Value)))),
            JsonArray List=>List.Count+T(" 件"," items"," elementos"," 项","건"),
            _ when Value.GetValueKind()==JsonValueKind.String=>(string)Value! is {Length:>0} Text?Text:T("（空）","(empty)","(vacío)","（空）","(비어 있음)"),
            _=>Value.ToJsonString(),
        };
    }

    // ---- 宣言のあるファイル ----

    private static readonly Dictionary<string,Regex> ComponentDeclarationRegexCache=new(StringComparer.Ordinal);
    private static Regex ComponentDeclarationRegex(string SimpleName){
        if(ComponentDeclarationRegexCache.TryGetValue(SimpleName,out var Cached)){return Cached;}
        var Created=new Regex(@"\b(?:struct|class|record)\s+"+Regex.Escape(SimpleName)+@"\b",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
        ComponentDeclarationRegexCache[SimpleName]=Created;
        return Created;
    }
    /// <summary>ゲームの中で部品を宣言しているファイル。エンジンの部品なら null。</summary>
    private string? ComponentSource(string Type){
        if(Type.StartsWith("AIGameEngine.",StringComparison.Ordinal)||this.Game is not {} Game){return null;}
        if(this.ComponentSources.TryGetValue(Type,out var Known)){return Known;}
        var Declared=ComponentDeclarationRegex(Type[(Type.LastIndexOf('.')+1)..]);
        string? Found=null;
        foreach(var Name in this.LibraryFiles.Where(Name=>Name.EndsWith(".cs",StringComparison.OrdinalIgnoreCase))){
            try{
                if(!Declared.IsMatch(this.Workspace.Read(Game,Name).Text)){continue;}
            }catch(Exception Error)when(Error is IOException or InvalidDataException or UnauthorizedAccessException or RegexMatchTimeoutException){continue;}
            Found=Name;
            break;
        }
        this.ComponentSources[Type]=Found;
        return Found;
    }
    // ---- キー操作 ----

    private static Control? SectionHead(Expander Section)=>Find(Section);
    private static Control? Find(DependencyObject Root){
        for(var Index=0;Index<VisualTreeHelper.GetChildrenCount(Root);Index++){
            var Child=VisualTreeHelper.GetChild(Root,Index);
            if(Child is ToggleButton{Name:"ExpanderHeader"} Head){return Head;}
            if(Find(Child) is {} Found){return Found;}
        }
        return null;
    }
    private List<DetailLine> ShownLines()=>this.Lines.Where(Line=>{
        if(Line.Root.Visibility!=Visibility.Visible){return false;}
        for(var Up=Line.Parent;Up!=null;Up=Up.Parent){
            if(Up.Section is {IsExpanded:false}){return false;}
        }
        return true;
    }).ToList();

    private bool Land(DetailLine Line,int Cell){
        Cell=Math.Clamp(Cell,0,Line.Cells.Length-1);
        if(Line.Cells[Cell].Target() is not {} Target||!Target.Focus(FocusState.Keyboard)){return false;}
        this.Spot=(Line.Key,Cell);
        Line.Root.StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false});
        return true;
    }

    /// <summary>前にいた欄へ移る。今の物に同じ欄がなければ、同じ部品の見出しか、最初の部品へ移る。</summary>
    private bool FocusDetail(){
        if(this.ActiveNodeId==null){return false;}
        this.Docks.Show(DetailPane);
        this.UpdateLayout();
        var Shown=this.ShownLines();
        var Part=this.Spot.Key.Split('/')[0];
        if(Shown.FirstOrDefault(Line=>Line.Key==this.Spot.Key) is {} Same&&this.Land(Same,this.Spot.Cell)){return true;}
        var Head=Shown.FirstOrDefault(Line=>Line.Key==Part)??Shown.FirstOrDefault(Line=>Line.IsPart);
        return Head!=null&&this.Land(Head,0);
    }

    private (DetailLine Line,int Cell)? LineAt(DependencyObject? Source){
        for(;Source!=null&&Source!=this.ComponentView;Source=VisualTreeHelper.GetParent(Source)){
            foreach(var Line in this.Lines){
                var Cell=Array.FindIndex(Line.Cells,Cell=>Cell.Target()==Source);
                if(Cell>=0){return (Line,Cell);}
            }
        }
        return null;
    }
    private void DetailGotFocus(object Sender,RoutedEventArgs Args){
        if(this.LineAt(Args.OriginalSource as DependencyObject) is not {} At){return;}
        this.Spot=(At.Line.Key,At.Cell);
        this.DetailColumn=At.Cell;
    }

    private void DetailKeyDown(object Sender,KeyRoutedEventArgs Args){
        if(this.EndRename!=null||this.LineAt(Args.OriginalSource as DependencyObject) is not {} At){return;}
        Args.Handled=this.DetailKey(Args.Key,At.Line,At.Cell);
    }
    private bool DetailKey(VirtualKey Key,DetailLine Line,int Cell){
        var Edit=Line.Cells[Cell].Edit;
        var Target=Line.Cells[Cell].Target();
        var Back=KeyHeld(VirtualKey.Shift);
        if(Edit!=null){
            if(Edit.Editing&&Key==VirtualKey.Tab){
                this.EditNext(Edit,Back?-1:1);
                return true;
            }
            if(Edit.HandleKey(Key)){return true;}
            if(Edit.Editing){return false;}
        }
        if(Target is ComboBox{IsDropDownOpen:true}||KeyHeld(VirtualKey.Control)||KeyHeld(VirtualKey.Menu)){return false;}
        var Shown=this.ShownLines();
        var Index=Shown.IndexOf(Line);
        // 専用の欄の普通の入力欄では、文字の中の移動を優先する。
        var Typing=Edit==null&&Target is TextBox;
        bool Go(DetailLine To){
            var Column=this.DetailColumn;
            this.Land(To,Column);
            this.DetailColumn=Column;
            return true;
        }
        bool Step(int To){
            if(To>=0&&To<Shown.Count){return Go(Shown[To]);}
            if(To<0){this.EntityHead.Focus(FocusState.Keyboard);}
            return true;
        }
        switch(Key){
            case VirtualKey.Down:return Step(Index+1);
            case VirtualKey.Up:return Step(Index-1);
            case VirtualKey.Home when!Typing:return Step(0);
            case VirtualKey.End when!Typing:return Step(Shown.Count-1);
            case VirtualKey.Right when!Typing:
                if(Line.Section is {} Closed){
                    if(!Closed.IsExpanded){Closed.IsExpanded=true;}
                    else if(Index+1<Shown.Count&&Shown[Index+1].Parent==Line){this.Land(Shown[Index+1],0);}
                }else if(Cell+1<Line.Cells.Length){this.Land(Line,Cell+1);}
                return true;
            case VirtualKey.Left when!Typing:
                if(Line.Section is {IsExpanded:true} Open){Open.IsExpanded=false;}
                else if(Cell>0){this.Land(Line,Cell-1);}
                else if(Line.Parent!=null){this.Land(Line.Parent,0);}
                return true;
            case VirtualKey.Tab:{
                var Parts=Shown.Where(Item=>Item.IsPart).ToList();
                var Part=Line;
                while(Part.Parent!=null){Part=Part.Parent;}
                var Next=Parts.IndexOf(Part)+(Back?-1:1);
                if(Next>=0&&Next<Parts.Count){return this.Land(Parts[Next],0);}
                return Back&&this.FocusNodes();
            }
            case VirtualKey.Escape:return this.FocusNodes();
            case VirtualKey.Delete when!Typing&&Line.Reset!=null:
                Line.Reset();
                return true;
            case VirtualKey.Enter:
            case VirtualKey.F2:
                if(Typing){return false;}
                if(Line.Section is {} Section){
                    if(Key==VirtualKey.Enter){Section.IsExpanded=!Section.IsExpanded;}
                    else{this.Status.Text=T("部品と値の名前は C# で決まります。物の名前は一覧で F2 を押して変えます。","Component and value names are set in C#. To rename an object, press F2 in the list.","Los nombres de componentes y valores se definen en C#. Para renombrar un objeto, pulsa F2 en la lista.","部件和值的名称由 C# 决定。对象名称请在列表中按 F2 修改。","부품과 값의 이름은 C#에서 정합니다. 개체 이름은 목록에서 F2를 눌러 바꿉니다.");}
                }else if(Edit!=null){Edit.Begin();}
                else if(Target is ComboBox Choice){Choice.IsDropDownOpen=true;}
                else if(Target is CheckBox Check){Check.IsChecked=Check.IsChecked!=true;}
                else if(Target is Button Press){new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(Press).Invoke();}
                return true;
        }
        if(Edit!=null&&Edit.StartsWith(Key)){Edit.Begin();}
        return false;
    }
    /// <summary>次か前の入力欄の編集を続ける。</summary>
    private void EditNext(EditCell From,int Direction){
        From.Finish(Keep:true);
        var Cells=this.ShownLines().SelectMany(Line=>Line.Cells.Select((Cell,Index)=>(Line,Cell.Edit,Index))).Where(Item=>Item.Edit!=null).ToList();
        var Next=Cells.FindIndex(Item=>Item.Edit==From)+Direction;
        if(Next<0||Next>=Cells.Count){return;}
        this.Land(Cells[Next].Line,Cells[Next].Index);
        Cells[Next].Edit!.Begin();
    }
}
