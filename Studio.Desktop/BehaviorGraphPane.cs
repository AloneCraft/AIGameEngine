using AIGameEngine.Authoring;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace AIGameEngine.Studio;

/// <summary>
/// 行動のグラフを、カードと線で見せて編集する。C# の読み書きの決まりは <see cref="BehaviorGraphEditing"/> が持つので、ここは見せ方と入力だけ。
/// </summary>
internal sealed partial class BehaviorGraphPane:UserControl{
    private const string Loose="（つながない）";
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
        internal readonly Border Frame=new(){BorderThickness=new Thickness(1),Padding=new Thickness(8,6)};
        internal readonly TextBlock Running=new(){Text="実行中",Foreground=Ui.Brush("UiWarn"),Visibility=Visibility.Collapsed};
        internal string Label="";
        internal Ellipse? Port;
    }

    private readonly ComboBox Graphs=new(){MinWidth=160},Entities=new(){MinWidth=110,Visibility=Visibility.Collapsed};
    private readonly StackPanel Side=new(){Spacing=UiScale.Gap};
    private readonly Canvas Board=new(){Background=Ui.Brush("UiVoid"),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
    private readonly ScrollViewer View;
    private readonly ColumnDefinition SideColumn=new();
    private readonly TextBlock Message=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(6,4)};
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
        AutomationProperties.SetName(this.Graphs,"編集するグラフ");
        AutomationProperties.SetName(this.Entities,"動きを見る物");
        AutomationProperties.SetName(this.Board,"行動のグラフ");
        ToolTipService.SetToolTip(this.Entities,"動きを見る物");
        AutomationProperties.SetName(this.Message,"グラフの知らせ");
        AutomationProperties.SetLiveSetting(this.Message,Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        this.UndoButton=Ui.IconButton("undo","元に戻す（Ctrl+Z）",()=>this.Run(static Editing=>Editing.Undo()));
        this.RedoButton=Ui.IconButton("redo","やり直す（Ctrl+Y）",()=>this.Run(static Editing=>Editing.Redo()));

        // 12 個のノード種類をカテゴリ別のフラットメニューに集約し、2 段目パレットをなくしてキャンバスを広げる。
        var Menu=new StackPanel{Spacing=UiScale.Gap,MinWidth=UiScale.Size(220)};
        this.AddNodeFlyout=Ui.Flyout(Menu);
        void AddCategory(string Title,params string[] Words){
            if(Menu.Children.Count>0){Menu.Children.Add(Ui.Divider());}
            Menu.Children.Add(new TextBlock{Text=Title,Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,Margin=new Thickness(6,2)});
            foreach(var Shape in BehaviorNodeShape.All.Where(S=>Words.Contains(S.Word))){
                var Item=Ui.Button(Icons[Shape.Word],Shape.Label,()=>{
                    this.AddNodeFlyout.Hide();
                    this.Add(Shape);
                });
                Item.Style=Ui.Style("UiMenuItem");
                AutomationProperties.SetName(Item,"足す "+Shape.Label);
                ToolTipService.SetToolTip(Item,$"{Shape.Label}（{Shape.Word}）を足す。選んだノードの下につなぐ");
                Menu.Children.Add(Item);
            }
        }
        AddCategory("制御","Sequence","Selector","Parallel");
        AddCategory("条件・装飾","Condition","Repeat","Invert","Cooldown","Timeout");
        AddCategory("行動・値","Do","Wait","Set","Graph");

        this.AddNodeButton=Ui.PrimaryButton("plus","ノードを足す");
        AutomationProperties.SetName(this.AddNodeButton,"ノードを足す");
        ToolTipService.SetToolTip(this.AddNodeButton,"選んだノードの下に新しいノードを追加");
        this.AddNodeButton.Click+=(_,_)=>this.AddNodeFlyout.ShowAt(this.AddNodeButton);

        var Top=new Grid{ColumnSpacing=UiScale.Gap,Background=Ui.Brush("UiPanel"),Padding=new Thickness(4)};
        Put(Top,this.Graphs,GridLength.Auto);
        Put(Top,this.AddNodeButton,GridLength.Auto);
        Put(Top,this.UndoButton,GridLength.Auto);
        Put(Top,this.RedoButton,GridLength.Auto);
        Put(Top,this.Entities,GridLength.Auto);
        this.View=new(){Content=this.Board,HorizontalScrollMode=ScrollMode.Enabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var Middle=new Grid{ColumnSpacing=UiScale.Gap};
        Put(Middle,this.View,new(1,GridUnitType.Star));
        Middle.ColumnDefinitions.Add(this.SideColumn);
        var SideView=new ScrollViewer{Content=this.Side,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=Ui.Brush("UiPanel"),Padding=new Thickness(6)};
        Grid.SetColumn(SideView,1);
        Middle.Children.Add(SideView);
        var All=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        foreach(var Height in new[]{GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto}){All.RowDefinitions.Add(new(){Height=Height});}
        var MessageBar=new Border{Background=Ui.Brush("UiPanel"),Child=this.Message};
        foreach(var (Part,Row) in new (FrameworkElement,int)[]{(Top,0),(Middle,1),(MessageBar,2)}){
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
        if(this.Editing is not { } Editing){return false;}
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
                this.Say($"「{Shape.Label}」に要る値を、右の欄に書いてください。");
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
            if(this.Cards.GetValueOrDefault(this.Selected??BehaviorGraphView.RootName) is { } Found){Found.Focus(FocusState.Programmatic);}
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
        if(Node.Shape is not { } Shape){return "読めない書き方";}
        string Value(string Key)=>Node.Values.GetValueOrDefault(Key,"");
        return Shape.Label+Shape.Word switch{
            "Set"=>$" {Value(BehaviorNodeShape.TargetKey)}={Value("Value")}",
            _=>string.Concat(Shape.Values.Where(static Item=>Item.Key!=BehaviorNodeShape.StartKey).Select(Item=>Value(Item.Key)).Where(static Text=>Text.Length>0).Select(static Text=>" "+Text[(Text.StartsWith("Behavior",StringComparison.Ordinal)?Text.IndexOf('.')+1:0)..])),
        };
    }
    private Card MakeCard(BehaviorNodeView Node){
        var Item=new Card(Node.Name){IsTabStop=true,Width=CardWidth,Height=CardHeight,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        var When=Node.Values.GetValueOrDefault(BehaviorNodeShape.WhenKey,"");
        Item.Label=$"ノード {Node.Name} {Summary(Node)}{(When.Length>0?" 条件 "+When:"")}{string.Concat(Node.Problems.Select(static Problem=>(Problem.IsWarning?" 注意: ":" 間違い: ")+Problem.Text))}";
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
        if(When.Length>0){Foot.Children.Add(Line("条件 "+When,Quiet:true));}
        Foot.Children.Add(In(Item.Running,1));
        Rows.Children.Add(InRow(Foot,2));
        Item.Frame.Child=Rows;
        var Layer=new Grid();
        Layer.Children.Add(Item.Frame);
        if(Node.Shape?.Children is BehaviorChildren.One or BehaviorChildren.Many){
            Item.Port=new(){Width=12,Height=12,Fill=Ui.Brush("UiVioletSoft"),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Bottom,Margin=new(0,0,0,-6)};
            ToolTipService.SetToolTip(Item.Port,"ここから、子にするノードへ引く");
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
                var Chosen=this.Selected is { } Name&&(Name==Node.Name||Name==Node.Children[Order]);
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
        if(this.Now is not { } Graph){return;}
        if(this.Asking is { } Shape){
            this.ShowAsking(Shape);
            return;
        }
        if(Graph.Find(this.Selected??"") is not { } Node){
            this.Head("flow",Graph.Name);
            this.ShowProblems(Graph.Problems);
            foreach(var Part in Graph.Parts){this.Side.Children.Add(Ui.Line("cs",$"{Part.Name}：{Part.Type}",Part.Writes?"読み書き":"読む"));}
            this.Side.Children.Add(Ui.Text("ノードを選ぶと、値を変えられます。下の丸から別のノードへ引くと、つながります。",Quiet:true));
            return;
        }
        this.Head(Icons.GetValueOrDefault(Node.Word,"error"),Node.Shape is { } Known?$"{Known.Label}（{Known.Word}）":"読めない書き方");
        this.ShowProblems(Node.Problems);
        var IsRoot=Node.Name==BehaviorGraphView.RootName;
        if(!IsRoot){
            this.Text("名前","Name",Node.Name,"",New=>{
                if(this.Run(Editing=>Editing.Rename(Graph.FullName,Node.Name,New))){this.Select(New);}
            });
            this.ShowParent(Graph,Node);
        }
        if(Node.Shape is { } Found){
            foreach(var Value in Found.Values.Concat(BehaviorNodeShape.When)){
                // 変わった時の決まりは、条件がある時だけ意味がある。
                if(Value.Key==BehaviorNodeShape.AbortKey&&Node.Values.GetValueOrDefault(BehaviorNodeShape.WhenKey,"").Length==0){continue;}
                this.Value(Value,Node.Values.GetValueOrDefault(Value.Key,""),New=>this.Run(Editing=>Editing.SetValue(Graph.FullName,Node.Name,Value.Key,New)));
            }
        }
        if(Node.FormerNames.Count>0){this.Side.Children.Add(Ui.Text("前の名前："+string.Join("、",Node.FormerNames),Quiet:true));}
        this.Side.Children.Add(Named(Ui.Button("code",$"コードを見る（{Node.Line} 行目）",()=>this.CodeWanted?.Invoke(Node)),"Code"));
        if(!IsRoot){this.Side.Children.Add(Named(Ui.Button("trash","消す",this.DeleteSelected),"Delete"));}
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
        this.Choose("親","Parent",Choices,Parent?.Name??Loose,New=>this.Run(Editing=>{
            if(New==Loose){Editing.Disconnect(Graph.FullName,Node.Name);}else{Editing.Connect(Graph.FullName,New,Node.Name);}
        }));
        if(Parent is null||Parent.Children.Count<2){return;}
        var Index=Parent.Children.ToList().IndexOf(Node.Name);
        var Row=new Grid{ColumnSpacing=UiScale.Gap};
        foreach(var (Icon,Label,To) in new[]{("back","先に行う",Index-1),("forward","後に行う",Index+1)}){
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
        if(this.Candidates(Shape.Key) is { Count:>0 } Types){
            this.Choose(Shape.Label,Shape.Key,Types.Contains(Now)||Now.Length==0?[..Types]:[Now,..Types],Now,Write);
            return;
        }
        this.Text(Shape.Label,Shape.Key,Now,Shape.Default switch{ null=>"必ず書く",""=>"なし",{ } Default=>"既定 "+Default },Write);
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
        this.Head(Icons[Shape.Word],Shape.Label+"を足す");
        var Values=Shape.Values.Where(static Item=>Item.Default is null).ToDictionary(static Item=>Item.Key,static Item=>FirstValues.GetValueOrDefault(Item.Key,""));
        foreach(var Value in Shape.Values.Where(static Item=>Item.Default is null)){this.Value(Value,Values[Value.Key],New=>Values[Value.Key]=New);}
        if(Shape.Word=="Do"){this.Side.Children.Add(Ui.Text("行動の部品は、IBehaviorAction を付けた struct です。まだ無ければ、先に C# で作ってください。",Quiet:true));}
        var Add=Named(Ui.Button("plus","足す",()=>{
            this.Commit();
            this.Add(Shape,Values);
        }),"Add");
        this.Side.Children.Add(Add);
        this.Side.Children.Add(Named(Ui.Button("close","やめる",()=>{
            this.Asking=null;
            this.Say("");
            this.ShowSide();
        }),"Cancel"));
        this.Fields.FirstOrDefault()?.Box.Focus(FocusState.Programmatic);
    }

    // ---- キー ----

    private static bool Held(VirtualKey Key)=>(InputKeyboardSource.GetKeyStateForCurrentThread(Key)&CoreVirtualKeyStates.Down)!=0;
    /// <summary>文字を書いている間は、その欄に任せる。</summary>
    private bool Press(VirtualKey Key,bool Writing){
        if(Writing||this.Editing is null){return false;}
        if(Held(VirtualKey.Control)){
            switch(Key){
                case VirtualKey.Z:return this.Run(Editing=>{if(Held(VirtualKey.Shift)){Editing.Redo();}else{Editing.Undo();}})||true;
                case VirtualKey.Y:return this.Run(static Editing=>Editing.Redo())||true;
                default:return false;
            }
        }
        switch(Key){
            case VirtualKey.Delete when this.Selected is not null:this.DeleteSelected();return true;
            case VirtualKey.F2 when this.Fields.Count>0:
                this.Fields[0].Box.Focus(FocusState.Keyboard);
                this.Fields[0].Box.SelectAll();
                return true;
            case VirtualKey.Escape when this.Drag is not null:this.CancelDrag();return true;
            case VirtualKey.Up or VirtualKey.Down or VirtualKey.Left or VirtualKey.Right when this.Focused=="card":return this.Walk(Key);
            default:return false;
        }
    }
    /// <summary>上は親、下は最初の子、左右は隣の兄弟へ移る。つないでいないノードと始まりは、横に並ぶ。</summary>
    private bool Walk(VirtualKey Key){
        if(this.Now is not { } Graph||this.Selected is not { } Name){return false;}
        var Parent=Graph.ParentOf(Name);
        if(Key is VirtualKey.Up or VirtualKey.Down){
            var Next=Key==VirtualKey.Up?Parent?.Name:Graph.Find(Name)?.Children.FirstOrDefault(this.Cards.ContainsKey);
            if(Next is not null){this.Select(Next,Focus:true);}
            return true;
        }
        var Row=(Parent?.Children??Graph.Nodes.Where(Item=>Graph.ParentOf(Item.Name) is null).Select(static Item=>Item.Name)).Where(this.Cards.ContainsKey).Distinct().ToList();
        var Index=Row.IndexOf(Name)+(Key==VirtualKey.Left?-1:1);
        if(Index>=0&&Index<Row.Count){this.Select(Row[Index],Focus:true);}
        return true;
    }
    private void DeleteSelected(){
        if(this.Now is not { } Graph||this.Selected is not { } Name){return;}
        var Next=Graph.ParentOf(Name)?.Name;
        this.Fields.Clear();
        if(this.Run(Editing=>Editing.Delete(Graph.FullName,Name))){this.Select(Next,Focus:true);}
    }

    // ---- 引く ----

    private void BeginDrag(Card Item,PointerRoutedEventArgs Args){
        var At=Args.GetCurrentPoint(this.Board);
        if(!At.Properties.IsLeftButtonPressed){return;}
        Args.Handled=true;
        this.Select(Item.Node);
        // 書きかけの欄を確定すると、カードを作り直していることがある。
        if(!this.Cards.TryGetValue(Item.Node,out var Now)){return;}
        Now.Focus(FocusState.Pointer);
        var Linking=Now.Port is not null&&Math.Abs(At.Position.X-(Canvas.GetLeft(Now)+CardWidth/2))<=10&&At.Position.Y>=Canvas.GetTop(Now)+CardHeight-10;
        this.Drag=(Now,At.Position,Linking,Held(VirtualKey.Shift));
        this.Dragged=false;
        Now.CapturePointer(Args.Pointer);
    }
    /// <summary>引いた後の場所。下のノードも一緒に動かす。Shift を押していれば、自分だけ動かす。</summary>
    private Dictionary<string,BehaviorPlace> Dropped(Point At){
        var (Item,From,_,Alone)=this.Drag!.Value;
        var Old=this.Places[Item.Node];
        static int Snap(double Value)=>(int)Math.Round(Value/Grid_)*Grid_;
        var (X,Y)=(Snap(Old.X+(At.X-From.X)/UiScale.Factor)-Old.X,Snap(Old.Y+(At.Y-From.Y)/UiScale.Factor)-Old.Y);
        var Moving=Family(this.Now!,Item.Node).Where(this.Places.ContainsKey).ToArray();
        return Moving.ToDictionary(static Name=>Name,Name=>Alone&&Name!=Item.Node?this.Places[Name]:new BehaviorPlace(this.Places[Name].X+X,this.Places[Name].Y+Y));
    }
    private void MoveDrag(PointerRoutedEventArgs Args){
        if(this.Drag is not { } Drag){return;}
        var At=Args.GetCurrentPoint(this.Board).Position;
        if(!this.Dragged&&Math.Abs(At.X-Drag.From.X)+Math.Abs(At.Y-Drag.From.Y)<DragStart){return;}
        this.Dragged=true;
        Args.Handled=true;
        if(Drag.Linking){
            if(this.Wire is null){
                this.Wire=new(){Stroke=Ui.Brush("UiVioletSoft"),StrokeThickness=2,IsHitTestVisible=false,X1=Canvas.GetLeft(Drag.Card)+CardWidth/2,Y1=Canvas.GetTop(Drag.Card)+CardHeight};
                this.Board.Children.Add(this.Wire);
            }
            (this.Wire.X2,this.Wire.Y2)=(At.X,At.Y);
            return;
        }
        var Next=new Dictionary<string,BehaviorPlace>(this.Places);
        foreach(var (Name,Place) in this.Dropped(At)){Next[Name]=Place;}
        this.DrawWires(Next);
        this.Place(Next);
    }
    private void EndDrag(PointerRoutedEventArgs Args){
        if(this.Drag is not { } Drag){return;}
        var At=Args.GetCurrentPoint(this.Board).Position;
        var Moves=this.Dragged&&!Drag.Linking?this.Dropped(At):null;
        var Dragged=this.Dragged;
        this.Drag=null;
        this.ClearDrag();
        Drag.Card.ReleasePointerCapture(Args.Pointer);
        Args.Handled=true;
        if(!Dragged){return;}
        if(Moves is not null){
            this.Run(Editing=>Editing.Move(this.Graph!,Moves));
            return;
        }
        var Target=this.Cards.Values.LastOrDefault(Item=>At.X>=Canvas.GetLeft(Item)&&At.X<Canvas.GetLeft(Item)+CardWidth&&At.Y>=Canvas.GetTop(Item)&&At.Y<Canvas.GetTop(Item)+CardHeight);
        if(Target is null){this.Say("つなぐ相手のノードの上で離してください。");return;}
        this.Run(Editing=>Editing.Connect(this.Graph!,Drag.Card.Node,Target.Node));
    }
    private void CancelDrag(){
        if(this.Drag is null){return;}
        this.Drag=null;
        this.ClearDrag();
        this.DrawWires(this.Places);
        this.Place(this.Places);
    }
    private void ClearDrag(){
        this.Dragged=false;
        if(this.Wire is not null){this.Board.Children.Remove(this.Wire);}
        this.Wire=null;
    }

    // ---- 実行中のノード ----

    /// <summary>動いているゲームの様子を見せる。空なら、印を消す。</summary>
    internal void ShowRunning(IReadOnlyList<BehaviorWatched> Watched){
        this.Watched=Watched;
        this.MarkRunning();
    }
    private void MarkRunning(){
        var Mine=this.Watched.Where(Item=>Item.Graph==this.Graph).ToArray();
        var Names=Mine.Select(static Item=>Item.Entity).ToArray();
        this.Filling=true;
        if(!Names.SequenceEqual(this.Entities.ItemsSource as string[]??[])){this.Entities.ItemsSource=Names;}
        // 見ていた物が消えたら、残っている最初の物を見る。
        if(!Names.Contains(this.Entity)){this.Entity=Names.FirstOrDefault();}
        this.Entities.SelectedItem=this.Entity;
        this.Entities.Visibility=Names.Length==0?Visibility.Collapsed:Visibility.Visible;
        this.Filling=false;
        var Running=Mine.FirstOrDefault(Item=>Item.Entity==this.Entity)?.Running.ToHashSet()??[];
        var Graph=this.Now;
        foreach(var (Name,Item) in this.Cards){
            var IsRunning=Running.Contains(Name);
            var Wrong=Graph?.Find(Name)?.HasError==true;
            Item.Running.Visibility=IsRunning?Visibility.Visible:Visibility.Collapsed;
            Item.Frame.Background=Ui.Brush(Name==this.Selected?"UiVioletDim":"UiCell");
            Item.Frame.BorderBrush=Ui.Brush(IsRunning?"UiWarn":Wrong?"UiError":Name==this.Selected?"UiViolet":"UiHover");
            Item.Frame.BorderThickness=new Thickness(IsRunning?2:1);
            AutomationProperties.SetName(Item,Item.Label+(IsRunning?" 実行中":""));
        }
    }
}
