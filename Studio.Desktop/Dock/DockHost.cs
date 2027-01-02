using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;

namespace AIGameEngine.Studio;

/// <summary>
/// 窓を並べる場所。タブをつかむと、ほかの窓の横・タブの中・全体の端へ付けたり、切り離して浮かせたりできる。
/// この中で動かす間は、窓はいつもこの場所の直接の子のまま、位置と表示だけを変える。親を替えると 3D 画面が作り直されるため、入れ替えない。
/// 独立した窓にしたときだけ、<see cref="DockWindow"/> へ移す。
/// </summary>
public sealed partial class DockHost:Panel{
    /// <summary>窓を区別する名前。配置の保存に使うので、後から変えない。</summary>
    public static readonly DependencyProperty PaneProperty=Register("Pane");
    public static readonly DependencyProperty TitleProperty=Register("Title");
    public static readonly DependencyProperty IconProperty=Register("Icon");
    /// <summary>この窓のタブに付ける部品の名前。</summary>
    public static readonly DependencyProperty TabProperty=Register("Tab");

    private const double Gap=4;
    private const int FloatLayer=100,LayersPerFloat=10,OverlayLayer=10000;
    private static double StripHeight=>UiScale.Tab;

    private readonly Dictionary<string,FrameworkElement> Contents=new(StringComparer.Ordinal);
    private readonly Dictionary<string,ToggleButton> Tabs=new(StringComparer.Ordinal);
    private readonly List<Grid> Strips=[];
    private readonly List<Border?> Frames=[];
    private readonly List<DockBar?> Grips=[];
    private readonly List<DockBar> Bars=[];
    private DockLayout Full=new(null,[]),Guide=new(null,[]);
    /// <summary>窓を閉じる前の配置。開き直すときに、同じ場所へ戻すために使う。</summary>
    private DockLayout Before=new(null,[]);
    private DockArrangement Arrangement=new([],[]);
    private string? Alone;

    /// <summary>見えている窓が変わった。</summary>
    internal event Action? Changed;
    /// <summary>配置が決まった。つかんでいる途中には出さない。</summary>
    internal event Action? Settled;

    internal DockLayout Layout{get;private set;}=new(null,[]);
    internal bool IsAlone=>this.Alone!=null;
    internal IEnumerable<string> PaneNames=>this.Contents.Keys;

    public DockHost(){
        this.PreviewKeyDown+=this.StopDrag;
        // 外に出しておいた窓は、Studio の窓が画面に載ってから作る。
        this.Loaded+=(_,_)=>{
            if(this.Windows.Count==0&&this.Layout.Floats.Any(static Float=>Float.Outside)){this.Apply(this.Layout);}
        };
    }
    internal void StopDrag(object Sender,KeyRoutedEventArgs Args){
        if(Args.Key!=VirtualKey.Escape||this.Dragged==null){return;}
        this.EndTabDrag();
        Args.Handled=true;
    }

    private static DependencyProperty Register(string Name)=>DependencyProperty.RegisterAttached(Name,typeof(string),typeof(DockHost),new PropertyMetadata(null));
    public static string? GetPane(DependencyObject Target)=>(string?)Target.GetValue(PaneProperty);
    public static void SetPane(DependencyObject Target,string? Value)=>Target.SetValue(PaneProperty,Value);
    public static string? GetTitle(DependencyObject Target)=>(string?)Target.GetValue(TitleProperty);
    public static void SetTitle(DependencyObject Target,string? Value)=>Target.SetValue(TitleProperty,Value);
    public static string? GetIcon(DependencyObject Target)=>(string?)Target.GetValue(IconProperty);
    public static void SetIcon(DependencyObject Target,string? Value)=>Target.SetValue(IconProperty,Value);
    public static string? GetTab(DependencyObject Target)=>(string?)Target.GetValue(TabProperty);
    public static void SetTab(DependencyObject Target,string? Value)=>Target.SetValue(TabProperty,Value);

    internal string TitleOf(string Pane)=>GetTitle(this.Contents[Pane])!;
    internal string IconOf(string Pane)=>GetIcon(this.Contents[Pane])!;
    /// <summary>いま見えている窓の中身。画面に並んでいる順。</summary>
    internal IEnumerable<FrameworkElement> ShownContents=>this.Arrangement.Places.Select(Place=>this.Contents[Place.Tabs.Active]);
    internal FrameworkElement ContentOf(string Pane)=>this.Contents[Pane];

    /// <summary>XAML で置いた子を窓として並べる。<paramref name="Saved"/> の知らない窓は除く。</summary>
    /// <param name="Full">すべての窓の場所がある並び。ほかの並びにない窓は、これに合わせて開く。</param>
    /// <param name="Guide">選んでいる並びで、閉じている窓をどこに開くか。</param>
    internal void Begin(DockLayout First,DockLayout? Saved,DockLayout Full,DockLayout Guide){
        foreach(var Child in this.Children.OfType<FrameworkElement>()){this.Contents.Add(GetPane(Child)!,Child);}
        this.Full=Full;
        this.Guide=Guide;
        this.Before=Guide;
        this.Apply(Saved?.Keep(this.Contents.Keys.ToHashSet(StringComparer.Ordinal)) is {Root:not null} Kept?Kept:First);
    }

    /// <summary>窓が開いていて、手前に見えている。</summary>
    internal bool IsShown(string Pane)=>this.Layout.IsShown(Pane)
        &&(this.Alone==null||this.Layout.FloatOf(Pane)!=null||this.Layout.GroupOf(Pane)==this.Layout.GroupOf(this.Alone));
    /// <summary>窓を開いて手前に出す。別の窓だけを広げている間なら、元の並びに戻す。</summary>
    internal void Show(string Pane){
        if(this.IsShown(Pane)){
            this.Raise(this.Windows.FirstOrDefault(Window=>Window.Panes.Contains(Pane)));
            return;
        }
        var Next=this.Layout.Contains(Pane)?this.Layout.Activate(Pane):this.Layout.Open(Pane,this.PlanFor(Pane));
        if(this.Alone!=null&&Next.GroupOf(Pane)?.Panes.Contains(this.Alone)!=true){this.Alone=null;}
        this.Change(Next);
    }
    /// <summary>閉じている窓を、どの並びに合わせて開くか。閉じる前の場所、選んだ並び、すべての窓がある並びの順に探す。</summary>
    private DockLayout PlanFor(string Pane)=>new[]{this.Before,this.Guide}.FirstOrDefault(Plan=>Plan.Contains(Pane))??this.Full;
    internal void Hide(string Pane){
        if(!this.Layout.Contains(Pane)){return;}
        this.Before=this.Layout;
        this.Change(this.Layout.Close(Pane));
    }
    internal void Toggle(string Pane){
        if(this.IsShown(Pane)){this.Hide(Pane);}else{this.Show(Pane);}
    }
    /// <summary>窓のある場所だけを全体に広げる。もう一度呼ぶと、元の並びに戻す。</summary>
    internal void ToggleAlone(string Pane){
        this.Alone=this.Alone==null?Pane:null;
        this.Apply(this.Layout.Activate(Pane));
    }
    /// <summary>文字の大きさが変わったときに、タブを作り直す。</summary>
    internal void Refresh(){
        foreach(var Window in this.Windows){Window.ApplyScale();}
        this.Apply(this.Layout);
    }
    /// <summary>並びをまとめて替える。窓の中身は、見えなくなっても残す。</summary>
    /// <param name="Guide">この並びにない窓を、どこに開くか。</param>
    internal void Use(DockLayout Next,DockLayout Guide){
        this.Alone=null;
        this.Guide=Guide;
        this.Before=Guide;
        this.Change(Next.Keep(this.Contents.Keys.ToHashSet(StringComparer.Ordinal)));
        // 前から外に出ていた窓は作り直さないので、場所だけを合わせる。
        foreach(var Float in this.Layout.Floats.Where(static Float=>Float.Outside)){
            this.Windows.FirstOrDefault(Window=>Window.Panes.Contains(Float.Tabs.Active))?.MoveTo(Float);
        }
    }
    /// <summary>窓を、別の窓の隣か、同じ組のタブへ移す。</summary>
    internal void Place(string Pane,string Beside,DockSide Side)=>this.Change(this.Layout.Dock(Pane,Beside,Side));
    /// <summary>窓のある場所の幅。開いていないか、浮いていれば 0。</summary>
    internal double WidthOf(string Pane)=>this.Arrangement.Places.FirstOrDefault(Place=>!Place.Floating&&Place.Tabs.Panes.Contains(Pane))?.Area.Width??0;
    internal bool HasOutside=>this.Layout.Floats.Any(static Float=>Float.Outside);
    /// <summary>外へ出した窓を、すべて Studio の中へ戻す。</summary>
    internal void BringIn()=>this.Change(this.Layout.BringIn(this.Guide,this.Full));
    private void Change(DockLayout Next){
        this.Apply(Next);
        this.Settled?.Invoke();
    }

    /// <summary>タブの並びと境を作り直し、窓の見え隠れを合わせる。</summary>
    private void Apply(DockLayout Next){
        this.Layout=Next;
        // タブは作り直すので、入力先を新しいタブへ引き継ぐ。放っておくと、画面の先頭へ飛ぶ。
        var Focused=this.IsLoaded?this.Tabs.FirstOrDefault(Item=>Item.Value.FocusState!=FocusState.Unfocused).Key:null;
        if(this.Alone is {} Only&&(!Next.Contains(Only)||Next.FloatOf(Only)!=null)){this.Alone=null;}
        foreach(var Old in new IEnumerable<FrameworkElement?>[]{this.Strips,this.Frames,this.Grips,this.Bars}.SelectMany(static Items=>Items).OfType<FrameworkElement>().ToArray()){
            this.Children.Remove(Old);
        }
        this.Strips.Clear();this.Frames.Clear();this.Grips.Clear();this.Bars.Clear();this.Tabs.Clear();
        this.Arrangement=this.Arrange(this.ActualWidth,this.ActualHeight);
        var Layer=FloatLayer;
        foreach(var Place in this.Arrangement.Places){
            var Strip=this.BuildStrip(Place.Tabs,Place.Floating);
            this.Strips.Add(Strip);
            var Frame=Place.Floating?new Border{Background=Ui.Brush("UiPanel"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1)}:null;
            var Grip=Place.Floating?this.BuildGrip(Place.Tabs.Active):null;
            this.Frames.Add(Frame);
            this.Grips.Add(Grip);
            if(Frame!=null){this.Children.Add(Frame);}
            this.Children.Add(Strip);
            if(Grip!=null){this.Children.Add(Grip);}
            foreach(var Pane in Place.Tabs.Panes){Canvas.SetZIndex(this.Contents[Pane],Place.Floating?Layer+1:0);}
            if(!Place.Floating){continue;}
            Canvas.SetZIndex(Frame!,Layer);
            Canvas.SetZIndex(Strip,Layer+1);
            Canvas.SetZIndex(Grip!,Layer+2);
            Layer+=LayersPerFloat;
        }
        foreach(var Divider in this.Arrangement.Dividers){
            var Bar=this.BuildBar(Divider);
            this.Bars.Add(Bar);
            this.Children.Add(Bar);
        }
        this.SyncWindows();
        foreach(var (Pane,Content) in this.Contents){
            if(this.IsParked(Pane)){continue;}
            Content.Visibility=this.IsShown(Pane)?Visibility.Visible:Visibility.Collapsed;
        }
        this.InvalidateMeasure();
        if(Focused!=null){
            // 閉じた窓のタブにいたときは、残っている先頭のタブへ移る。
            if(!this.Tabs.TryGetValue(Focused,out var Heir)){Heir=this.Tabs.Values.FirstOrDefault();}
            if(Heir!=null){FocusTab(Heir);}
        }
        this.Changed?.Invoke();
    }

    /// <summary>作り直したばかりのタブは、画面に載るまで入力先にできない。</summary>
    private static void FocusTab(Control Tab){
        if(Tab.IsLoaded){Tab.Focus(FocusState.Programmatic);return;}
        Tab.Loaded+=Ready;
        void Ready(object Sender,RoutedEventArgs Args){
            Tab.Loaded-=Ready;
            Tab.Focus(FocusState.Programmatic);
        }
    }

    // ---- 場所 ----

    private DockArrangement Arrange(double Width,double Height)=>DockArrangement.Of(this.Layout,Width,Height,Gap,this.Alone);
    protected override Size MeasureOverride(Size Available){
        var Size=new Size(double.IsFinite(Available.Width)?Available.Width:0,double.IsFinite(Available.Height)?Available.Height:0);
        this.Place(this.Arrange(Size.Width,Size.Height),static(Item,Area)=>Item.Measure(new(Area.Width,Area.Height)));
        this.Overlay?.Measure(Size);
        return Size;
    }
    protected override Size ArrangeOverride(Size Final){
        this.Arrangement=this.Arrange(Final.Width,Final.Height);
        this.Place(this.Arrangement,static(Item,Area)=>Item.Arrange(Area));
        this.Overlay?.Arrange(new(0,0,Final.Width,Final.Height));
        return Final;
    }
    private void Place(DockArrangement Made,Action<FrameworkElement,Rect> Put){
        // 部品は、並びを決めたときと同じ順で持っている。
        for(var Index=0;Index<Made.Places.Length;Index++){
            var (Tabs,Area,Floating)=Made.Places[Index];
            var Edge=Floating?1:0;
            var Inside=new Rect(Area.X+Edge,Area.Y+Edge,Math.Max(0,Area.Width-Edge*2),Math.Max(0,Area.Height-Edge*2));
            var Strip=Math.Min(StripHeight,Inside.Height);
            if(this.Frames[Index] is {} Frame){Put(Frame,new(Area.X,Area.Y,Area.Width,Area.Height));}
            Put(this.Strips[Index],new(Inside.X,Inside.Y,Inside.Width,Strip));
            Put(this.Contents[Tabs.Active],new(Inside.X,Inside.Y+Strip,Inside.Width,Inside.Height-Strip));
            if(this.Grips[Index] is {} Grip){Put(Grip,new(Math.Max(0,Area.Right-GripSize),Math.Max(0,Area.Bottom-GripSize),GripSize,GripSize));}
        }
        for(var Index=0;Index<Made.Dividers.Length;Index++){
            var Area=Made.Dividers[Index].Area;
            Put(this.Bars[Index],new(Area.X,Area.Y,Math.Max(0,Area.Width),Math.Max(0,Area.Height)));
        }
    }
}

/// <summary>つかんで動かす細い部品。上に来たときのポインターの形を変える。</summary>
internal sealed partial class DockBar:Grid{
    internal DockBar(InputSystemCursorShape Shape){
        this.Background=Ui.Brush("UiVoid");
        this.ProtectedCursor=InputSystemCursor.Create(Shape);
        this.PointerEntered+=(_,_)=>this.Background=Ui.Brush("UiViolet");
        this.PointerExited+=(_,_)=>{
            if(this.PointerCaptures is not {Count:>0}){this.Background=Ui.Brush("UiVoid");}
        };
        this.PointerCaptureLost+=(_,_)=>this.Background=Ui.Brush("UiVoid");
    }
}
