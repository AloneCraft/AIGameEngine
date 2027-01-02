using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>タブの並び、境、浮いた窓の角と、それらをつかんで動かす操作。</summary>
public sealed partial class DockHost{
    private const double GripSize=12,DragStart=6;
    private Canvas? Overlay;
    private Border? Preview,Ghost;
    private readonly List<(DockTarget Target,Border Mark)> Marks=[];
    private string? Pressed,Dragged;
    private Point PressedAt;

    private Grid BuildStrip(DockTabs Tabs,bool Floating){
        var Strip=new Grid{Background=Ui.Brush("UiVoid")};
        var Row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=1};
        foreach(var Pane in Tabs.Panes){
            var Tab=this.BuildTab(Pane,Tabs.Active==Pane);
            this.Tabs[Pane]=Tab;
            Row.Children.Add(Tab);
        }
        var Scroller=new ScrollViewer{Content=Row,HorizontalScrollMode=ScrollMode.Auto,VerticalScrollMode=ScrollMode.Disabled,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
        Strip.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Strip.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Strip.Children.Add(Scroller);
        this.KeepActiveVisible(Strip,Scroller,Row,Tabs);
        if(Floating){this.MoveWith(Strip,Tabs.Active);}
        return Strip;
    }
    /// <summary>タブが入りきらないときも、手前のタブを見える所に出す。隠れたタブは、ホイールか右端の一覧で選ぶ。</summary>
    private void KeepActiveVisible(Grid Strip,ScrollViewer Scroller,StackPanel Row,DockTabs Tabs){
        Button? More=null;
        More=Ui.IconButton("down",T("タブの一覧","Tab list","Lista de pestañas","标签页列表","탭 목록"),()=>{
            var Menu=new MenuFlyout();
            foreach(var Pane in Tabs.Panes){
                var Item=new ToggleMenuFlyoutItem{Text=this.TitleOf(Pane),IsChecked=Pane==Tabs.Active};
                Item.Click+=(_,_)=>this.Show(Pane);
                Menu.Items.Add(Item);
            }
            Menu.ShowAt(More!);
        });
        More.Visibility=Visibility.Collapsed;
        Grid.SetColumn(More,1);
        Strip.Children.Add(More);
        void Fit(){
            // 一覧のボタンの幅も含めて比べる。ボタンの出し入れで、判断が行き来しないようにする。
            var IsFull=Row.ActualWidth>Strip.ActualWidth+0.5;
            More.Visibility=IsFull?Visibility.Visible:Visibility.Collapsed;
            if(!IsFull||!this.Tabs.TryGetValue(Tabs.Active,out var Tab)||Tab.Parent!=Row){return;}
            var Left=Tab.TransformToVisual(Row).TransformPoint(new()).X;
            var Right=Left+Tab.ActualWidth;
            var Shown=Scroller.HorizontalOffset;
            if(Right>Shown+Scroller.ActualWidth){Shown=Right-Scroller.ActualWidth;}
            if(Left<Shown){Shown=Left;}
            Scroller.ChangeView(Shown,null,null,disableAnimation:true);
        }
        Row.SizeChanged+=(_,_)=>Fit();
        Scroller.SizeChanged+=(_,_)=>Fit();
        Scroller.PointerWheelChanged+=(_,Args)=>{
            Args.Handled=true;
            Scroller.ChangeView(Scroller.HorizontalOffset-Args.GetCurrentPoint(Scroller).Properties.MouseWheelDelta,null,null,disableAnimation:true);
        };
    }

    private ToggleButton BuildTab(string Pane,bool Active){
        var Title=this.TitleOf(Pane);
        var Tab=new ToggleButton{Style=Ui.Style("UiDockTab"),IsChecked=Active,Name=GetTab(this.Contents[Pane])??""};
        AutomationProperties.SetName(Tab,Title);
        var Line=Ui.Enlarge(Ui.Line(this.IconOf(Pane),Title));
        var Close=Ui.IconButton("close",Title+T("を閉じる","Close {0}","Cerrar {0}","关闭{0}","{0} 닫기"),()=>this.Hide(Pane));
        Close.Style=Ui.Style("UiTabClose");
        Close.IsTabStop=false;
        Close.Opacity=Active?1:0;
        Grid.SetColumn(Close,Line.ColumnDefinitions.Count);
        Line.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Line.Children.Add(Close);
        Tab.Content=Line;
        Tab.PointerEntered+=(_,_)=>Close.Opacity=1;
        Tab.PointerExited+=(_,_)=>Close.Opacity=Active?1:0;
        Tab.Click+=(_,_)=>{
            // 手前のタブを押しても、選んだままにする。
            Tab.IsChecked=true;
            if(this.IsShown(Pane)){return;}
            this.Show(Pane);
            // タブは作り直されるので、入力先を新しいタブへ引き継ぐ。
            FocusTab(this.Tabs[Pane]);
        };
        Tab.DoubleTapped+=(_,Args)=>{
            Args.Handled=true;
            if(this.Layout.FloatOf(Pane)==null){this.ToggleAlone(Pane);}
        };
        this.MakeGrabbable(Tab,Pane,Close);
        return Tab;
    }
    /// <summary>タブを右クリックのメニューと、つかむ操作につなぐ。<paramref name="Close"/> は、つかむ場所から除く部品。</summary>
    internal void MakeGrabbable(ToggleButton Tab,string Pane,FrameworkElement? Close=null){
        Tab.RightTapped+=(_,Args)=>{
            Args.Handled=true;
            this.TabMenu(Pane).ShowAt(Tab,Args.GetPosition(Tab));
        };
        // ボタンが先に処理を済ませるので、済んだ後でも受け取る。
        Tab.AddHandler(PointerPressedEvent,new PointerEventHandler((_,Args)=>{
            if(!Args.GetCurrentPoint(this).Properties.IsLeftButtonPressed||Close!=null&&Within(Close,Args.OriginalSource as DependencyObject)){return;}
            (this.Pressed,this.PressedAt)=(Pane,this.PointOf(Tab,Args));
        }),true);
        Tab.AddHandler(PointerMovedEvent,new PointerEventHandler((_,Args)=>this.MoveTab(Tab,Pane,Args)),true);
        Tab.AddHandler(PointerReleasedEvent,new PointerEventHandler((_,Args)=>this.DropTab(this.PointOf(Tab,Args))),true);
        Tab.PointerCaptureLost+=(_,Args)=>{
            // 離したときの処理が先に済んでいなければ、途中でやめる。
            if(!Args.GetCurrentPoint(this).Properties.IsLeftButtonPressed){return;}
            this.EndTabDrag();
        };
    }
    private static bool Within(DependencyObject Area,DependencyObject? Item){
        for(;Item!=null;Item=VisualTreeHelper.GetParent(Item)){
            if(Item==Area){return true;}
        }
        return false;
    }

    private MenuFlyout TabMenu(string Pane){
        var Menu=new MenuFlyout();
        void Add(string Text,Action Run){
            var Item=new MenuFlyoutItem{Text=Text};
            Item.Click+=(_,_)=>Run();
            Menu.Items.Add(Item);
        }
        if(this.Layout.Contains(Pane)){Add(T("閉じる","Close","Cerrar","关闭","닫기"),()=>this.Hide(Pane));}
        if(this.IsParked(Pane)){
            Add(T("切り離して浮かせる","Float","Desacoplar","分离为浮动","분리해 띄우기"),()=>{
                this.Grabbed?.Invoke(Pane);
                this.FloatAt(Pane,new(this.ActualWidth/2,this.ActualHeight/3));
            });
        }else if(this.Layout.FloatOf(Pane)==null){
            Add(this.IsAlone?T("元の並びに戻す","Restore layout","Restaurar disposición","恢复原布局","원래 배치로"):T("この場所だけを広げる","Maximize this area","Ampliar esta zona","仅展开此处","이 영역만 펼치기"),()=>this.ToggleAlone(Pane));
            Add(T("切り離して浮かせる","Float","Desacoplar","分离为浮动","분리해 띄우기"),()=>this.FloatAt(Pane,new(this.ActualWidth/2,this.ActualHeight/3)));
        }else{Add(T("元の場所へ戻す","Return to place","Devolver a su sitio","放回原处","원래 자리로"),()=>this.Return(Pane));}
        if(this.Owner!=null&&!this.IsOutside(Pane)){
            Add(T("独立した窓にする","Open in separate window","Abrir en otra ventana","独立窗口","별도 창으로"),()=>{
                this.Grabbed?.Invoke(Pane);
                this.Detach(Pane);
            });
        }
        return Menu;
    }
    private void Return(string Pane){
        var Closed=this.Layout.Close(Pane);
        if(this.Parking.ContainsKey(Pane)){this.Change(Closed);return;}
        this.Change(Closed.Open(Pane,this.Guide));
    }
    private void FloatAt(string Pane,Point At){
        this.Before=this.Layout;
        var (Width,Height)=(Math.Clamp(this.ActualWidth*.3,280,640),Math.Clamp(this.ActualHeight*.5,220,560));
        this.Change(this.Layout.Float(Pane,Math.Clamp(At.X-UiScale.Size(60),0,Math.Max(0,this.ActualWidth-Width)),Math.Clamp(At.Y-StripHeight/2,0,Math.Max(0,this.ActualHeight-Height)),Width,Height));
    }

    // ---- タブをつかむ ----

    private void MoveTab(ToggleButton Tab,string Pane,PointerRoutedEventArgs Args){
        if(this.Pressed!=Pane){return;}
        var At=this.PointOf(Tab,Args);
        if(this.Dragged==null){
            if(Math.Abs(At.X-this.PressedAt.X)+Math.Abs(At.Y-this.PressedAt.Y)<DragStart){return;}
            Tab.CapturePointer(Args.Pointer);
            this.BeginTabDrag(Pane);
        }
        this.ShowTargets(At);
        Args.Handled=true;
    }
    private void BeginTabDrag(string Pane){
        this.Grabbed?.Invoke(Pane);
        this.Dragged=Pane;
        this.Overlay=new Canvas{IsHitTestVisible=false};
        Canvas.SetZIndex(this.Overlay,OverlayLayer);
        this.Preview=new Border{Background=Ui.Brush("UiViolet"),Opacity=.35,Visibility=Visibility.Collapsed};
        this.Ghost=new Border{Background=Ui.Brush("UiCell"),BorderBrush=Ui.Brush("UiViolet"),BorderThickness=new Thickness(1),Padding=new Thickness(8,4,8,4),
            Child=Ui.Line(this.IconOf(Pane),this.TitleOf(Pane))};
        this.Overlay.Children.Add(this.Preview);
        this.Overlay.Children.Add(this.Ghost);
        this.Children.Add(this.Overlay);
    }
    /// <summary>離せる場所の目印を出し、今の場所で離したときの大きさを塗って見せる。</summary>
    private void ShowTargets(Point At){
        if(this.Overlay is not {} Layer||this.Dragged is not {} Pane){return;}
        // 外の窓の上では、その窓のタブに加わる。Studio の中の目印は出さない。
        var Targets=this.WindowUnder(At,Pane)==null?this.Arrangement.Targets(Pane,At.X,At.Y,this.ActualWidth,this.ActualHeight):[];
        if(!Targets.SequenceEqual(this.Marks.Select(static Item=>Item.Target))){
            foreach(var (_,Old) in this.Marks){Layer.Children.Remove(Old);}
            this.Marks.Clear();
            foreach(var Target in Targets){
                var Mark=new Border{Background=Ui.Brush("UiCell"),BorderBrush=Ui.Brush("UiVioletSoft"),BorderThickness=new Thickness(1),
                    Child=new UiIcon(Target.Side switch{DockSide.Left=>"dockleft",DockSide.Right=>"dockright",DockSide.Top=>"docktop",DockSide.Bottom=>"dockbottom",_=>"docktab"}){HorizontalAlignment=HorizontalAlignment.Center}};
                Put(Mark,Target.Mark);
                Layer.Children.Insert(1,Mark);
                this.Marks.Add((Target,Mark));
            }
        }
        var Chosen=this.DropAt(At);
        foreach(var (Target,Mark) in this.Marks){Mark.Background=Ui.Brush(Target==Chosen?"UiViolet":"UiCell");}
        this.Preview!.Visibility=Chosen==null?Visibility.Collapsed:Visibility.Visible;
        if(Chosen!=null){Put(this.Preview,Chosen.Preview);}
        Canvas.SetLeft(this.Ghost!,At.X+12);
        Canvas.SetTop(this.Ghost!,At.Y+12);
        static void Put(Border Item,DockArea Area){
            Canvas.SetLeft(Item,Area.X);
            Canvas.SetTop(Item,Area.Y);
            (Item.Width,Item.Height)=(Area.Width,Area.Height);
        }
    }
    /// <summary>今出している目印の中心。画面の検査で、離す場所を決めるために使う。</summary>
    internal Point TargetMark(DockSide Side){
        var Area=this.Marks.First(Item=>Item.Target.Side==Side&&Item.Target.Beside!=null).Target.Mark;
        return this.TransformToVisual(null).TransformPoint(new(Area.X+Area.Width/2,Area.Y+Area.Height/2));
    }
    private DockTarget? DropAt(Point At)=>this.WindowUnder(At,this.Dragged!)!=null?null:this.Arrangement.Drop(this.Dragged!,At.X,At.Y,this.ActualWidth,this.ActualHeight,StripHeight);
    private void DropTab(Point At){
        var Pane=this.Dragged;
        var Target=Pane==null?null:this.DropAt(At);
        // 1 つだけの窓を、自分のタブの並びの上で離したときは、動かさない。
        var Stays=Pane!=null&&this.Arrangement.PlaceAt(At.X,At.Y) is {} Over&&Over.Tabs.Panes is [var Only]&&Only==Pane&&At.Y<Over.Area.Y+StripHeight;
        this.EndTabDrag();
        if(Pane==null||Stays){return;}
        // 離した後にボタンの Click が届くので、並びを作り直すのは、その後にする。
        this.DispatcherQueue.TryEnqueue(()=>{
            if(Target==null){
                if(!this.DropOutside(Pane,At)){this.FloatAt(Pane,At);}
                return;
            }
            this.Before=this.Layout;
            if(Target.Beside is not {} Beside){this.Change(this.Layout.DockEdge(Pane,Target.Side));return;}
            var Next=this.Layout;
            if(Target.Side!=DockSide.Center||!Next.GroupOf(Beside)!.Panes.Contains(Pane)){Next=Next.Dock(Pane,Beside,Target.Side);}
            if(Target.Side==DockSide.Center){Next=Next.Reorder(Pane,this.IndexAt(Pane,Beside,At.X)).Activate(Pane);}
            this.Change(Next);
        });
    }
    /// <summary>離した場所の左にあるタブの数。</summary>
    private int IndexAt(string Pane,string Beside,double X)=>this.Layout.GroupOf(Beside)!.Panes
        .Count(Item=>Item!=Pane&&this.Tabs[Item].TransformToVisual(this).TransformPoint(new(this.Tabs[Item].ActualWidth/2,0)).X<X);
    private void EndTabDrag(){
        this.Pressed=null;
        this.Dragged=null;
        this.Marks.Clear();
        if(this.Overlay is {} Layer){this.Children.Remove(Layer);}
        this.Overlay=null;
    }

    // ---- 境と、浮いた窓 ----

    private DockBar BuildBar(DockDivider Divider){
        var Bar=new DockBar(Divider.Columns?InputSystemCursorShape.SizeWestEast:InputSystemCursorShape.SizeNorthSouth);
        var From=this.Layout;
        this.DragWith(Bar,()=>From=this.Layout,(X,Y)=>{
            // 今の長さは、つかんだ後に窓の大きさが変わっても合うように、その都度読む。
            var Length=this.Arrangement.Dividers.First(Item=>Item.Index==Divider.Index&&Item.Path.SequenceEqual(Divider.Path)).Length;
            if(Length<=0){return;}
            this.Layout=From.Resize(Divider.Path,Divider.Index,(Divider.Columns?X:Y)/Length);
            this.InvalidateMeasure();
        });
        return Bar;
    }
    private DockBar BuildGrip(string Pane){
        var Grip=new DockBar(InputSystemCursorShape.SizeNorthwestSoutheast);
        DockFloat From=this.Layout.FloatOf(Pane)!;
        this.DragWith(Grip,()=>From=this.Layout.FloatOf(Pane)!,(X,Y)=>this.PutFloat(Pane,From.X,From.Y,From.Width+X,From.Height+Y));
        return Grip;
    }
    private void MoveWith(Grid Strip,string Pane){
        DockFloat From=this.Layout.FloatOf(Pane)!;
        this.DragWith(Strip,()=>From=this.Layout.FloatOf(Pane)!,(X,Y)=>this.PutFloat(Pane,From.X+X,From.Y+Y,From.Width,From.Height));
    }
    private void PutFloat(string Pane,double X,double Y,double Width,double Height){
        Width=Math.Clamp(Width,DockArrangement.LeastWidth,Math.Max(DockArrangement.LeastWidth,this.ActualWidth));
        Height=Math.Clamp(Height,DockArrangement.LeastHeight,Math.Max(DockArrangement.LeastHeight,this.ActualHeight));
        X=Math.Clamp(X,0,Math.Max(0,this.ActualWidth-Width));
        Y=Math.Clamp(Y,0,Math.Max(0,this.ActualHeight-Height));
        // つかんでいる間は順番を変えない。部品の並びとずれるため。
        this.Layout=this.Layout with{Floats=this.Layout.Floats.Select(Float=>Float.Tabs.Panes.Contains(Pane)?Float with{X=X,Y=Y,Width=Width,Height=Height}:Float).ToArray()};
        this.InvalidateMeasure();
    }
    private void DragWith(FrameworkElement Item,Action Start,Action<double,double> Move){
        Point? From=null;
        Item.PointerPressed+=(_,Args)=>{
            if(!Args.GetCurrentPoint(this).Properties.IsLeftButtonPressed||!Item.CapturePointer(Args.Pointer)){return;}
            From=Args.GetCurrentPoint(this).Position;
            Start();
            Args.Handled=true;
        };
        Item.PointerMoved+=(_,Args)=>{
            if(From is not {} Began){return;}
            var At=Args.GetCurrentPoint(this).Position;
            Move(At.X-Began.X,At.Y-Began.Y);
        };
        Item.PointerReleased+=(_,Args)=>Item.ReleasePointerCapture(Args.Pointer);
        Item.PointerCaptureLost+=(_,_)=>{
            if(From==null){return;}
            From=null;
            this.Settled?.Invoke();
        };
    }
}
