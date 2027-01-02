using AIGameEngine.Authoring;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 行動のグラフを、カードと線で見せて編集する。C# の読み書きの決まりは <see cref="BehaviorGraphEditing"/> が持つので、ここは見せ方と入力だけ。
/// </summary>
internal sealed partial class BehaviorGraphPane:UserControl{
    private static string Loose=>T("（つながない）","(not connected)","(sin conectar)","（不连接）","(연결 안 함)");
    private const double Margin_=40,DragStart=4;
    private const int Grid_=10;
    private static readonly Dictionary<string,string> Icons=new(){
        ["Sequence"]="forward",["Selector"]="flow",["Parallel"]="menu",["Repeat"]="reload",["Invert"]="rotate",["Cooldown"]="clock",["Timeout"]="clock",
        ["Condition"]="help",["Wait"]="clock",["Set"]="edit",["Do"]="run",["Graph"]="link",
    };
    /// <summary>足した時に入れておく値。ここに無い、必ず書く値は、足す前に尋ねる。</summary>
    private static readonly Dictionary<string,string> FirstValues=new(){["Seconds"]="1",[BehaviorNodeShape.ConditionKey]="true"};

    /// <summary>右の欄にある、書き込める文字 1 つ。</summary>
    private sealed class Field(TextBox Box,string Shown,Action<string> Write){
        internal readonly TextBox Box=Box;
        internal string Shown=Shown;
        internal void Commit(){
            var Now=this.Box.Text.Trim();
            if(Now==this.Shown){return;}
            this.Shown=Now;
            Write(Now);
        }
    }
    private sealed class Card(string Node):ContentControl{
        internal readonly string Node=Node;
        internal readonly Border Frame=new(){BorderThickness=new Thickness(1),Padding=new Thickness(1)};
        internal readonly TextBlock Running=new(){Text=T("実行中","Running","En curso","运行中","실행 중"),Foreground=Ui.Brush("UiWarn"),Visibility=Visibility.Collapsed};
        internal string Label="";
        internal Ellipse? Port;
    }

    private readonly ComboBox Graphs=new(){MinWidth=160},Entities=new(){MinWidth=110,Visibility=Visibility.Collapsed};
    private readonly StackPanel Side=new(){Spacing=UiScale.Gap};
    private readonly Canvas Board=new(){Background=Ui.Brush("UiVoid"),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
    private readonly ScrollViewer View;
    private readonly ColumnDefinition SideColumn=new();
    private readonly TextBlock Message=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(1)};
    private readonly Button AddNodeButton,UndoButton,RedoButton;
    private readonly Flyout AddNodeFlyout;
    private readonly List<Field> Fields=[];
    private readonly Dictionary<string,Card> Cards=[];
    private IReadOnlyDictionary<string,BehaviorPlace> Places=new Dictionary<string,BehaviorPlace>();
    private IReadOnlyList<BehaviorWatched> Watched=[];
    private string? Entity;
    private (int X,int Y) Origin;
    private bool Filling;
    /// <summary>足す前に、値を尋ねている種類。</summary>
    private BehaviorNodeShape? Asking;
    private (Card Card,Point From,bool Linking,bool Alone)? Drag;
    private bool Dragged;
    private Line? Wire;

    internal BehaviorGraphEditing? Editing{get;private set;}
    internal string? Graph{get;private set;}
    internal string? Selected{get;private set;}
    /// <summary>C# か、場所が変わった。</summary>
    internal event Action? Edited;
    /// <summary>ノードの宣言を、コードで見せる。</summary>
    internal event Action<BehaviorNodeView>? CodeWanted;
    /// <summary>行動の部品と、グラフの候補を探す。</summary>
    internal Func<BehaviorTypeNames> FindTypes=static()=>new([],[]);

    internal BehaviorGraphPane(){
        AutomationProperties.SetName(this.Graphs,T("編集するグラフ","Graph to edit","Grafo a editar","要编辑的图","편집할 그래프"));
        AutomationProperties.SetName(this.Entities,T("動きを見る物","Object to watch","Objeto observado","观察对象","동작을 볼 물체"));
        AutomationProperties.SetName(this.Board,T("行動のグラフ","Behavior graph","Grafo de comportamiento","行为图","행동 그래프"));
        ToolTipService.SetToolTip(this.Entities,T("動きを見る物","Object to watch","Objeto observado","观察对象","동작을 볼 물체"));
        AutomationProperties.SetName(this.Message,T("グラフの知らせ","Graph message","Aviso del grafo","图的提示","그래프 알림"));
        AutomationProperties.SetLiveSetting(this.Message,Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        this.UndoButton=Ui.IconButton("undo",T("元に戻す（Ctrl+Z）","Undo (Ctrl+Z)","Deshacer (Ctrl+Z)","撤销（Ctrl+Z）","실행 취소(Ctrl+Z)"),()=>this.Run(static Editing=>Editing.Undo()));
        this.RedoButton=Ui.IconButton("redo",T("やり直す（Ctrl+Y）","Redo (Ctrl+Y)","Rehacer (Ctrl+Y)","重做（Ctrl+Y）","다시 실행(Ctrl+Y)"),()=>this.Run(static Editing=>Editing.Redo()));

        // 12 個のノード種類をカテゴリ別のフラットメニューに集約し、2 段目パレットをなくしてキャンバスを広げる。
        var Menu=new StackPanel{Spacing=UiScale.Gap,MinWidth=UiScale.Size(220)};
        this.AddNodeFlyout=Ui.Flyout(Menu);
        void AddCategory(string Title,params string[] Words){
            if(Menu.Children.Count>0){Menu.Children.Add(Ui.Divider());}
            Menu.Children.Add(new TextBlock{Text=Title,Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,Margin=new Thickness(1)});
            foreach(var Shape in BehaviorNodeShape.All.Where(S=>Words.Contains(S.Word))){
                var Item=Ui.Button(Icons[Shape.Word],Shape.Label,()=>{
                    this.AddNodeFlyout.Hide();
                    this.Add(Shape);
                });
                Item.Style=Ui.Style("UiMenuItem");
                AutomationProperties.SetName(Item,T("足す ","Add ","Añadir ","添加 ","추가: ")+Shape.Label);
                ToolTipService.SetToolTip(Item,T($"{Shape.Label}（{Shape.Word}）を足す。選んだノードの下につなぐ",$"Add {Shape.Label} ({Shape.Word}) under the selected node",$"Añadir {Shape.Label} ({Shape.Word}) bajo el nodo seleccionado",$"添加{Shape.Label}（{Shape.Word}），连接到所选节点下",$"{Shape.Label}({Shape.Word}) 추가. 선택한 노드 아래에 연결"));
                Menu.Children.Add(Item);
            }
        }
        AddCategory(T("制御","Control","Control","控制","제어"),"Sequence","Selector","Parallel");
        AddCategory(T("条件・装飾","Conditions / decorators","Condiciones / decoradores","条件·装饰","조건·장식"),"Condition","Repeat","Invert","Cooldown","Timeout");
        AddCategory(T("行動・値","Actions / values","Acciones / valores","行动·值","행동·값"),"Do","Wait","Set","Graph");

        this.AddNodeButton=Ui.PrimaryButton("plus",T("ノードを足す","Add node","Añadir nodo","添加节点","노드 추가"));
        AutomationProperties.SetName(this.AddNodeButton,T("ノードを足す","Add node","Añadir nodo","添加节点","노드 추가"));
        ToolTipService.SetToolTip(this.AddNodeButton,T("選んだノードの下に新しいノードを追加","Add a new node under the selected node","Añadir un nodo bajo el seleccionado","在所选节点下添加新节点","선택한 노드 아래에 새 노드 추가"));
        this.AddNodeButton.Click+=(_,_)=>this.AddNodeFlyout.ShowAt(this.AddNodeButton);

        var Top=new Grid{ColumnSpacing=UiScale.Gap,Background=Ui.Brush("UiPanel"),Padding=new Thickness(1)};
        Put(Top,this.Graphs,GridLength.Auto);
        Put(Top,this.AddNodeButton,GridLength.Auto);
        Put(Top,this.UndoButton,GridLength.Auto);
        Put(Top,this.RedoButton,GridLength.Auto);
        Put(Top,this.Entities,GridLength.Auto);
        this.View=new(){Content=this.Board,HorizontalScrollMode=ScrollMode.Enabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var Middle=new Grid{ColumnSpacing=UiScale.Gap};
        Put(Middle,this.View,new(1,GridUnitType.Star));
        Middle.ColumnDefinitions.Add(this.SideColumn);
        var SideView=new ScrollViewer{Content=this.Side,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=Ui.Brush("UiPanel"),Padding=new Thickness(1)};
        Grid.SetColumn(SideView,1);
        Middle.Children.Add(SideView);
        var All=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        foreach(var Height in new[]{GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto}){All.RowDefinitions.Add(new(){Height=Height});}
        var MessageBar=new Border{Background=Ui.Brush("UiPanel"),Child=this.Message};
        foreach(var (Part,Row) in new(FrameworkElement,int)[]{(Top,0),(Middle,1),(MessageBar,2)}){
            Grid.SetRow(Part,Row);
            All.Children.Add(Part);
        }
        this.Content=All;
        this.Graphs.SelectionChanged+=(_,_)=>{
            if(this.Filling||this.Graphs.SelectedItem is not string Name){return;}
            this.Commit();
            (this.Graph,this.Selected,this.Entity)=(Name,null,null);
            this.Show();
        };
        this.Entities.SelectionChanged+=(_,_)=>{
            if(this.Filling){return;}
            this.Entity=this.Entities.SelectedItem as string;
            this.MarkRunning();
        };
        this.Board.PointerPressed+=(_,Args)=>{
            if(ReferenceEquals(Args.OriginalSource,this.Board)){this.Select(null);}
        };
        // 空いている所も、押すと選択を外せるようにする。
        this.View.SizeChanged+=(_,Args)=>(this.Board.MinWidth,this.Board.MinHeight)=(Args.NewSize.Width,Args.NewSize.Height);
        this.KeyDown+=(_,Args)=>Args.Handled=this.Press(Args.Key,Args.OriginalSource is TextBox or ComboBox or ComboBoxItem)||Args.Handled;
        UiScale.Changed+=this.Show;
        static void Put(Grid To,FrameworkElement Item,GridLength Width){
            Grid.SetColumn(Item,To.ColumnDefinitions.Count);
            To.ColumnDefinitions.Add(new(){Width=Width});
            To.Children.Add(Item);
        }
    }
    internal void Detach()=>UiScale.Changed-=this.Show;

    // ---- 開く、書き換える ----

    /// <summary>別のファイルを開くか、閉じる。</summary>
    internal void Open(BehaviorGraphEditing? Editing){
        this.Fields.Clear();
        (this.Editing,this.Selected,this.Asking,this.Entity)=(Editing,null,null,null);
        if(Editing?.Graphs.Any(Item=>Item.FullName==this.Graph)!=true){this.Graph=Editing?.Graphs.FirstOrDefault()?.FullName;}
        this.Say("");
        this.Show();
    }
    /// <summary>書いている途中の欄を確定する。</summary>
    internal void Commit(){
        // 名前の欄は先頭にある。先に名前を変えると、残りの欄が前の名前のノードを探してしまうので、後ろから確定する。
        for(var (Items,Index)=(this.Fields.ToArray(),this.Fields.Count-1);Index>=0;Index--){Items[Index].Commit();}
    }
    /// <summary>グラフの操作を 1 つ行う。できなければ、何も変えずに理由を出す。</summary>
    private bool Run(Action<BehaviorGraphEditing> Work){
        if(this.Editing is not {} Editing){return false;}
        try{
            Work(Editing);
        }catch(Exception Error)when(Error is ArgumentException or InvalidOperationException){
            this.Say(Error.Message,Wrong:true);
            return false;
        }
        this.Say("");
        this.Show();
        this.Edited?.Invoke();
        return true;
    }
    private void Say(string Text,bool Wrong=false){
        this.Message.Text=Text;
        this.Message.Foreground=Ui.Brush(Wrong?"UiError":"UiSub");
        this.Message.Visibility=Text.Length==0?Visibility.Collapsed:Visibility.Visible;
    }
    private BehaviorGraphView? Now=>this.Editing?.Graphs.FirstOrDefault(Item=>Item.FullName==this.Graph);

    private void Add(BehaviorNodeShape Shape){
        this.Commit();
        if(this.Graph is null){return;}
        var Values=new Dictionary<string,string>();
        foreach(var Value in Shape.Values.Where(static Item=>Item.Default is null)){
            var First=FirstValues.GetValueOrDefault(Value.Key)??this.Candidates(Value.Key).FirstOrDefault();
            if(First is null){
                this.Asking=Shape;
                this.ShowSide();
                this.Say(T($"「{Shape.Label}」に要る値を、右の欄に書いてください。",$"Enter the values “{Shape.Label}” needs in the right panel.",$"Escriba a la derecha los valores que necesita «{Shape.Label}».",$"请在右侧栏填写“{Shape.Label}”所需的值。",$"‘{Shape.Label}’에 필요한 값을 오른쪽 칸에 입력하세요."));
                return;
            }
            Values[Value.Key]=First;
        }
        this.Add(Shape,Values);
    }
    private bool Add(BehaviorNodeShape Shape,Dictionary<string,string> Values){
        var Parent=this.Now?.Find(this.Selected??"");
        // 選んだノードに空きがなければ、つながずに足す。
        var Under=Parent is not null&&(Parent.Shape?.Children==BehaviorChildren.Many||Parent.Shape?.Children==BehaviorChildren.One&&Parent.Children.Count==0)?Parent.Name:null;
        string? Made=null;
        if(!this.Run(Editing=>Made=Editing.AddNode(this.Graph!,Shape.Word,Values,Under))){return false;}
        this.Asking=null;
        this.Select(Made,Focus:true);
        return true;
    }
    private IReadOnlyList<string> Candidates(string Key)=>Key switch{
        BehaviorNodeShape.ActionKey=>this.FindTypes().Actions,
        BehaviorNodeShape.GraphKey=>[..this.FindTypes().Graphs.Where(Name=>Name!=this.Now?.Name)],
        _=>[],
    };

    // ---- 見せる ----

    internal void Show(){
        var Focused=this.Focused;
        var Graph=this.Now;
        this.Filling=true;
        var Names=this.Editing?.Graphs.Select(static Item=>Item.FullName).ToArray()??[];
        if(!Names.SequenceEqual(this.Graphs.ItemsSource as string[]??[])){this.Graphs.ItemsSource=Names;}
        this.Graphs.SelectedItem=this.Graph;
        this.Filling=false;
        this.UndoButton.IsEnabled=this.Editing?.CanUndo==true;
        this.RedoButton.IsEnabled=this.Editing?.CanRedo==true;
        this.SideColumn.Width=new(UiScale.Size(230));
        if(Graph?.Find(this.Selected??"") is null){this.Selected=null;}
        this.Places=Graph is null?new Dictionary<string,BehaviorPlace>():this.Editing!.Places(Graph.FullName);
        this.Origin=this.Places.Count==0?default:(this.Places.Values.Min(static Item=>Item.X),this.Places.Values.Min(static Item=>Item.Y));
        this.Board.Children.Clear();
        this.Cards.Clear();
        foreach(var Node in Graph?.Nodes??[]){
            // 書き間違いで同じ名前が 2 つある時は、先の方だけを見せる。理由は、そのノードに出る。
            if(!this.Cards.ContainsKey(Node.Name)){this.Cards.Add(Node.Name,this.MakeCard(Node));}
        }
        this.DrawWires(this.Places);
        foreach(var Item in this.Cards.Values){this.Board.Children.Add(Item);}
        this.Place(this.Places);
        this.ShowSide();
        this.MarkRunning();
        this.Restore(Focused);
    }
    private string? Focused{
        get{
            if(this.XamlRoot is null){return null;}
            for(var Item=FocusManager.GetFocusedElement(this.XamlRoot) as DependencyObject;Item is not null&&Item!=this;Item=VisualTreeHelper.GetParent(Item)){
                if(Item is Card){return "card";}
                if(Item is FrameworkElement{Tag:string Key}){return Key;}
            }
            return null;
        }
    }
    /// <summary>作り直した後も、同じ欄から操作を続けられるようにする。</summary>
    private void Restore(string? Key){
        if(Key is null){return;}
        if(Key=="card"){
            if(this.Cards.GetValueOrDefault(this.Selected??BehaviorGraphView.RootName) is {} Found){Found.Focus(FocusState.Programmatic);}
            return;
        }
        this.Side.Children.OfType<FrameworkElement>().SelectMany(static Item=>Item is Panel Row?Row.Children.OfType<FrameworkElement>().Prepend(Item):[Item])
            .OfType<Control>().FirstOrDefault(Item=>Item.Tag as string==Key)?.Focus(FocusState.Programmatic);
    }
    private static double CardWidth=>UiScale.Size(160);
    private static double CardHeight=>UiScale.Row*3+8;
    private Point At(BehaviorPlace Place)=>new((Place.X-this.Origin.X)*UiScale.Factor+Margin_,(Place.Y-this.Origin.Y)*UiScale.Factor+Margin_);
    private void Place(IReadOnlyDictionary<string,BehaviorPlace> Places){
        var (Right,Bottom)=(0.0,0.0);
        foreach(var (Name,Item) in this.Cards){
            var Point=this.At(Places[Name]);
            Canvas.SetLeft(Item,Point.X);
            Canvas.SetTop(Item,Point.Y);
            (Right,Bottom)=(Math.Max(Right,Point.X+CardWidth),Math.Max(Bottom,Point.Y+CardHeight));
        }
        (this.Board.Width,this.Board.Height)=(Right+Margin_,Bottom+Margin_);
    }
    private static string Summary(BehaviorNodeView Node){
        if(Node.Shape is not {} Shape){return T("読めない書き方","Unreadable syntax","Sintaxis ilegible","无法读取的写法","읽을 수 없는 문법");}
        string Value(string Key)=>Node.Values.GetValueOrDefault(Key,"");
        return Shape.Label+Shape.Word switch{
            "Set"=>$" {Value(BehaviorNodeShape.TargetKey)}={Value("Value")}",
            _=>string.Concat(Shape.Values.Where(static Item=>Item.Key!=BehaviorNodeShape.StartKey).Select(Item=>Value(Item.Key)).Where(static Text=>Text.Length>0).Select(static Text=>" "+Text[(Text.StartsWith("Behavior",StringComparison.Ordinal)?Text.IndexOf('.')+1:0)..])),
        };
    }
    private Card MakeCard(BehaviorNodeView Node){
        var Item=new Card(Node.Name){IsTabStop=true,Width=CardWidth,Height=CardHeight,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        var When=Node.Values.GetValueOrDefault(BehaviorNodeShape.WhenKey,"");
        var Condition=When.Length>0?T(" 条件 "," Condition "," Condición "," 条件 "," 조건 ")+When:"";
        var Problems=string.Concat(Node.Problems.Select(static Problem=>(Problem.IsWarning?T(" 注意: "," Warning: "," Aviso: "," 注意: "," 주의: "):T(" 間違い: "," Error: "," Error: "," 错误: "," 오류: "))+Problem.Text));
        Item.Label=T($"ノード {Node.Name} {Summary(Node)}{Condition}{Problems}",$"Node {Node.Name} {Summary(Node)}{Condition}{Problems}",$"Nodo {Node.Name} {Summary(Node)}{Condition}{Problems}",$"节点 {Node.Name} {Summary(Node)}{Condition}{Problems}",$"노드 {Node.Name} {Summary(Node)}{Condition}{Problems}");
        AutomationProperties.SetName(Item,Item.Label);
        var Rows=new Grid();
        for(var Row=0;Row<3;Row++){Rows.RowDefinitions.Add(new(){Height=new(1,GridUnitType.Star)});}
        var Head=new Grid{ColumnSpacing=UiScale.Gap};
        foreach(var Width in new[]{GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto}){Head.ColumnDefinitions.Add(new(){Width=Width});}
        Head.Children.Add(new UiIcon(Icons.GetValueOrDefault(Node.Word,"error")));
        Head.Children.Add(In(Line(Node.Name),1));
        if(Node.Problems.Count>0){
            var Mark=new UiIcon(Node.HasError?"error":"info"){Foreground=Ui.Brush(Node.HasError?"UiError":"UiWarn")};
            ToolTipService.SetToolTip(Mark,string.Join("\n",Node.Problems.Select(static Problem=>Problem.Text)));
            Head.Children.Add(In(Mark,2));
        }
        Rows.Children.Add(Head);
        Rows.Children.Add(InRow(Line(Summary(Node),Quiet:true),1));
        var Foot=new Grid{ColumnSpacing=UiScale.Gap};
        foreach(var Width in new[]{new GridLength(1,GridUnitType.Star),GridLength.Auto}){Foot.ColumnDefinitions.Add(new(){Width=Width});}
        if(When.Length>0){Foot.Children.Add(Line(T("条件 ","Condition ","Condición ","条件 ","조건 ")+When,Quiet:true));}
        Foot.Children.Add(In(Item.Running,1));
        Rows.Children.Add(InRow(Foot,2));
        Item.Frame.Child=Rows;
        var Layer=new Grid();
        Layer.Children.Add(Item.Frame);
        if(Node.Shape?.Children is BehaviorChildren.One or BehaviorChildren.Many){
            Item.Port=new(){Width=12,Height=12,Fill=Ui.Brush("UiVioletSoft"),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Bottom,Margin=new(0,0,0,-6)};
            ToolTipService.SetToolTip(Item.Port,T("ここから、子にするノードへ引く","Drag from here to a node to make it a child","Arrastre desde aquí a un nodo para hacerlo hijo","从此处拖到节点使其成为子节点","여기서 끌어 자식으로 할 노드에 연결"));
            Layer.Children.Add(Item.Port);
        }
        Item.Content=Layer;
        Item.PointerPressed+=(_,Args)=>this.BeginDrag(Item,Args);
        Item.PointerMoved+=(_,Args)=>this.MoveDrag(Args);
        Item.PointerReleased+=(_,Args)=>this.EndDrag(Args);
        Item.PointerCaptureLost+=(_,_)=>this.CancelDrag();
        Item.GotFocus+=(_,_)=>{
            if(this.Selected!=Item.Node){this.Select(Item.Node);}
        };
        return Item;
        static TextBlock Line(string Text,bool Quiet=false){
            var Made=new TextBlock{Text=Text.ReplaceLineEndings(" "),TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.NoWrap,VerticalAlignment=VerticalAlignment.Center};
            if(Quiet){Made.Foreground=Ui.Brush("UiSub");}
            return Made;
        }
        static FrameworkElement In(FrameworkElement Part,int Column){Grid.SetColumn(Part,Column);return Part;}
        static FrameworkElement InRow(FrameworkElement Part,int Row){Grid.SetRow(Part,Row);return Part;}
    }
    private void DrawWires(IReadOnlyDictionary<string,BehaviorPlace> Places){
        foreach(var Old in this.Board.Children.Where(static Item=>Item is Microsoft.UI.Xaml.Shapes.Path or TextBlock).ToArray()){this.Board.Children.Remove(Old);}
        var Index=0;
        foreach(var Node in this.Now?.Nodes??[]){
            for(var Order=0;Order<Node.Children.Count;Order++){
                if(!Places.TryGetValue(Node.Children[Order],out var Child)||!Places.TryGetValue(Node.Name,out var Parent)){continue;}
                var (From,To)=(this.At(Parent),this.At(Child));
                From=new(From.X+CardWidth/2,From.Y+CardHeight);
                To=new(To.X+CardWidth/2,To.Y);
                var Bend=Math.Max(20,Math.Abs(To.Y-From.Y)/2);
                var Figure=new PathFigure{StartPoint=From};
                Figure.Segments.Add(new BezierSegment{Point1=new(From.X,From.Y+Bend),Point2=new(To.X,To.Y-Bend),Point3=To});
                var Shape=new PathGeometry();
                Shape.Figures.Add(Figure);
                var Chosen=this.Selected is {} Name&&(Name==Node.Name||Name==Node.Children[Order]);
                this.Board.Children.Insert(Index++,new Microsoft.UI.Xaml.Shapes.Path{Data=Shape,Stroke=Ui.Brush(Chosen?"UiVioletSoft":"UiSub"),StrokeThickness=Chosen?2:1.5,IsHitTestVisible=false,Tag=(Node.Name,Node.Children[Order])});
                if(Node.Children.Count<2){continue;}
                // 行う順番。
                var Number=new TextBlock{Text=(Order+1).ToString(System.Globalization.CultureInfo.InvariantCulture),Foreground=Ui.Brush("UiSub"),IsHitTestVisible=false};
                Canvas.SetLeft(Number,To.X+4);
                Canvas.SetTop(Number,To.Y-UiScale.Row-2);
                this.Board.Children.Insert(Index++,Number);
            }
        }
    }

    // ---- 選ぶ ----

    internal void Select(string? Name,bool Focus=false){
        this.Commit();
        if(Name is not null&&!this.Cards.ContainsKey(Name)){Name=null;}
        if(Name!=this.Selected||this.Asking is not null){
            (this.Selected,this.Asking)=(Name,null);
            this.DrawWires(this.Places);
            this.MarkRunning();
            this.ShowSide();
        }
        if(Name is null||!Focus){return;}
        this.Cards[Name].Focus(FocusState.Programmatic);
        this.Cards[Name].StartBringIntoView();
    }

    // ---- 右の欄 ----

    private void ShowSide(){
        this.Side.Children.Clear();
        this.Fields.Clear();
        if(this.Now is not {} Graph){return;}
        if(this.Asking is {} Shape){
            this.ShowAsking(Shape);
            return;
        }
        if(Graph.Find(this.Selected??"") is not {} Node){
            this.Head("flow",Graph.Name);
            this.ShowProblems(Graph.Problems);
            foreach(var Part in Graph.Parts){this.Side.Children.Add(Ui.Line("cs",T($"{Part.Name}：{Part.Type}",$"{Part.Name}: {Part.Type}",$"{Part.Name}: {Part.Type}",$"{Part.Name}：{Part.Type}",$"{Part.Name}: {Part.Type}"),Part.Writes?T("読み書き","Read/write","Lee y escribe","读写","읽기/쓰기"):T("読む","Read","Lee","读","읽기")));}
            this.Side.Children.Add(Ui.Text(T("ノードを選ぶと、値を変えられます。下の丸から別のノードへ引くと、つながります。","Select a node to change its values. Drag from the bottom circle to another node to connect.","Seleccione un nodo para cambiar valores. Arrastre del círculo inferior a otro nodo para conectar.","选择节点可修改值。从下方圆点拖到其他节点即可连接。","노드를 선택하면 값을 바꿀 수 있습니다. 아래 원에서 다른 노드로 끌면 연결됩니다."),Quiet:true));
            return;
        }
        this.Head(Icons.GetValueOrDefault(Node.Word,"error"),Node.Shape is {} Known?T($"{Known.Label}（{Known.Word}）",$"{Known.Label} ({Known.Word})",$"{Known.Label} ({Known.Word})",$"{Known.Label}（{Known.Word}）",$"{Known.Label}({Known.Word})"):T("読めない書き方","Unreadable syntax","Sintaxis ilegible","无法读取的写法","읽을 수 없는 문법"));
        this.ShowProblems(Node.Problems);
        var IsRoot=Node.Name==BehaviorGraphView.RootName;
        if(!IsRoot){
            this.Text(T("名前","Name","Nombre","名称","이름"),"Name",Node.Name,"",New=>{
                if(this.Run(Editing=>Editing.Rename(Graph.FullName,Node.Name,New))){this.Select(New);}
            });
            this.ShowParent(Graph,Node);
        }
        if(Node.Shape is {} Found){
            foreach(var Value in Found.Values.Concat(BehaviorNodeShape.When)){
                // 変わった時の決まりは、条件がある時だけ意味がある。
                if(Value.Key==BehaviorNodeShape.AbortKey&&Node.Values.GetValueOrDefault(BehaviorNodeShape.WhenKey,"").Length==0){continue;}
                this.Value(Value,Node.Values.GetValueOrDefault(Value.Key,""),New=>this.Run(Editing=>Editing.SetValue(Graph.FullName,Node.Name,Value.Key,New)));
            }
        }
        if(Node.FormerNames.Count>0){this.Side.Children.Add(Ui.Text(T("前の名前：","Former names: ","Nombres anteriores: ","曾用名：","이전 이름: ")+string.Join(T("、",", ",", ","、",", "),Node.FormerNames),Quiet:true));}
        this.Side.Children.Add(Named(Ui.Button("code",T($"コードを見る（{Node.Line} 行目）",$"View code (line {Node.Line})",$"Ver código (línea {Node.Line})",$"查看代码（第 {Node.Line} 行）",$"코드 보기({Node.Line}행)"),()=>this.CodeWanted?.Invoke(Node)),"Code"));
        if(!IsRoot){this.Side.Children.Add(Named(Ui.Button("trash",T("消す","Delete","Borrar","删除","삭제"),this.DeleteSelected),"Delete"));}
    }
    private static T Named<T>(T Item,string Key) where T:FrameworkElement{
        Item.Tag=Key;
        Item.HorizontalAlignment=HorizontalAlignment.Stretch;
        return Item;
    }
    private void Head(string Icon,string Text)=>this.Side.Children.Add(Ui.Line(Icon,Text));
    private void ShowProblems(IReadOnlyList<BehaviorProblem> Problems){
        foreach(var Problem in Problems){
            var Row=new Grid{ColumnSpacing=UiScale.Gap};
            Row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            Row.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
            Row.Children.Add(new UiIcon(Problem.IsWarning?"info":"error"){Foreground=Ui.Brush(Problem.IsWarning?"UiWarn":"UiError"),VerticalAlignment=VerticalAlignment.Top});
            var Reason=Ui.Text(Problem.Text);
            Reason.Foreground=Ui.Brush(Problem.IsWarning?"UiWarn":"UiError");
            Grid.SetColumn(Reason,1);
            Row.Children.Add(Reason);
            this.Side.Children.Add(Row);
        }
    }
    private void ShowParent(BehaviorGraphView Graph,BehaviorNodeView Node){
        var Parent=Graph.ParentOf(Node.Name);
        var Below=Family(Graph,Node.Name);
        var Choices=Graph.Nodes.Where(Item=>Item.Shape?.Children is BehaviorChildren.One or BehaviorChildren.Many&&!Below.Contains(Item.Name)).Select(static Item=>Item.Name).Prepend(Loose).ToArray();
        this.Choose(T("親","Parent","Padre","父节点","부모"),"Parent",Choices,Parent?.Name??Loose,New=>this.Run(Editing=>{
            if(New==Loose){Editing.Disconnect(Graph.FullName,Node.Name);}else{Editing.Connect(Graph.FullName,New,Node.Name);}
        }));
        if(Parent is null||Parent.Children.Count<2){return;}
        var Index=Parent.Children.ToList().IndexOf(Node.Name);
        var Row=new Grid{ColumnSpacing=UiScale.Gap};
        foreach(var (Icon,Label,To) in new[]{("back",T("先に行う","Run earlier","Antes","提前执行","먼저 실행"),Index-1),("forward",T("後に行う","Run later","Después","延后执行","나중에 실행"),Index+1)}){
            var Button=Named(Ui.Button(Icon,Label,()=>this.Run(Editing=>Editing.MoveChild(Graph.FullName,Node.Name,To))),Label);
            Button.IsEnabled=To>=0&&To<Parent.Children.Count;
            Grid.SetColumn(Button,Row.ColumnDefinitions.Count);
            Row.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
            Row.Children.Add(Button);
        }
        this.Side.Children.Add(Row);
    }
    /// <summary>自分と、その下にある全部。</summary>
    private static HashSet<string> Family(BehaviorGraphView Graph,string Name){
        HashSet<string> Found=[];
        Stack<string> Rest=new([Name]);
        while(Rest.TryPop(out var Next)){
            if(!Found.Add(Next)){continue;}
            foreach(var Child in Graph.Find(Next)?.Children??[]){Rest.Push(Child);}
        }
        return Found;
    }
    private void Value(BehaviorValueShape Shape,string Now,Action<string> Write){
        if(Shape.Choices.Length>0){
            this.Choose(Shape.Label,Shape.Key,Now.Length==0||Shape.Choices.Contains(Now)?Shape.Choices:[Now,..Shape.Choices],Now.Length==0?Shape.Default!:Now,Write);
            return;
        }
        if(this.Candidates(Shape.Key) is {Count:>0} Types){
            this.Choose(Shape.Label,Shape.Key,Types.Contains(Now)||Now.Length==0?[..Types]:[Now,..Types],Now,Write);
            return;
        }
        this.Text(Shape.Label,Shape.Key,Now,Shape.Default switch{null=>T("必ず書く","Required","Obligatorio","必填","필수"),""=>T("なし","None","Ninguno","无","없음"),{} Default=>T("既定 ","Default ","Por defecto ","默认 ","기본 ")+Default},Write);
    }
    private void Text(string Label,string Key,string Now,string Hint,Action<string> Write){
        var Box=Named(new TextBox{Text=Now,PlaceholderText=Hint,AcceptsReturn=false,IsSpellCheckEnabled=false},Key);
        AutomationProperties.SetName(Box,Label);
        var Item=new Field(Box,Now,Write);
        this.Fields.Add(Item);
        Box.KeyDown+=(_,Args)=>{
            if(Args.Key!=VirtualKey.Enter){return;}
            Args.Handled=true;
            Item.Commit();
        };
        // 次に選んだ所が決まってから書く。先に書くと、欄を作り直して、選んだ所を失う。
        Box.LostFocus+=(_,_)=>this.DispatcherQueue.TryEnqueue(Item.Commit);
        this.Side.Children.Add(Ui.Text(Label,Quiet:true));
        this.Side.Children.Add(Box);
    }
    private void Choose(string Label,string Key,string[] Choices,string Now,Action<string> Write){
        var Box=Named(new ComboBox{ItemsSource=Choices,SelectedItem=Now},Key);
        AutomationProperties.SetName(Box,Label);
        Box.SelectionChanged+=(_,_)=>{
            if(Box.SelectedItem is not string New||New==Now){return;}
            Now=New;
            // 一覧が閉じてから、欄を作り直す。
            this.DispatcherQueue.TryEnqueue(()=>{
                this.Commit();
                Write(New);
                this.ShowSide();
            });
        };
        this.Side.Children.Add(Ui.Text(Label,Quiet:true));
        this.Side.Children.Add(Box);
    }
    /// <summary>足す前に、要る値を尋ねる。</summary>
    private void ShowAsking(BehaviorNodeShape Shape){
        this.Head(Icons[Shape.Word],Shape.Label+T("を足す","Add {0}","Añadir {0}","添加{0}","{0} 추가"));
        var Values=Shape.Values.Where(static Item=>Item.Default is null).ToDictionary(static Item=>Item.Key,static Item=>FirstValues.GetValueOrDefault(Item.Key,""));
        foreach(var Value in Shape.Values.Where(static Item=>Item.Default is null)){this.Value(Value,Values[Value.Key],New=>Values[Value.Key]=New);}
        if(Shape.Word=="Do"){this.Side.Children.Add(Ui.Text(T("行動の部品は、IBehaviorAction を付けた struct です。まだ無ければ、先に C# で作ってください。","An action component is a struct with IBehaviorAction. If you don't have one yet, write it in C# first.","Un componente de acción es un struct con IBehaviorAction. Si no existe, créelo antes en C#.","行动组件是带 IBehaviorAction 的 struct。如果还没有，请先用 C# 编写。","행동 부품은 IBehaviorAction을 붙인 struct입니다. 없으면 먼저 C#으로 만드세요."),Quiet:true));}
        var Add=Named(Ui.Button("plus",T("足す","Add","Añadir","添加","추가"),()=>{
            this.Commit();
            this.Add(Shape,Values);
        }),"Add");
        this.Side.Children.Add(Add);
        this.Side.Children.Add(Named(Ui.Button("close",T("やめる","Cancel","Cancelar","取消","취소"),()=>{
            this.Asking=null;
            this.Say("");
            this.ShowSide();
        }),"Cancel"));
        this.Fields.FirstOrDefault()?.Box.Focus(FocusState.Programmatic);
    }
}
