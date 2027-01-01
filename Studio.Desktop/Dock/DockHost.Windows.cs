using Microsoft.UI.Xaml.Input;
using Windows.Foundation;

namespace AIGameEngine.Studio;

/// <summary>Studio の外へ出した窓を、並びに合わせて作り、動かし、閉じる。</summary>
public sealed partial class DockHost{
    private readonly List<DockWindow> Windows=[];
    private Window? Owner;
    private DockWindow? Front;
    private bool Ending;
    /// <summary>並びに入れていない間、別の場所に置いておく窓の中身。</summary>
    private readonly Dictionary<string,Panel> Parking=new(StringComparer.Ordinal);

    /// <summary>タブをつかんだか、切り離そうとしている。並びを見える所へ出すのに使う。</summary>
    internal event Action<string>? Grabbed;
    /// <summary>外へ出した窓ができた。キー操作などをつなぐ。</summary>
    internal event Action<DockWindow>? WindowMade;
    /// <summary>外へ出した窓を閉じる直前。借りている部品を戻す。</summary>
    internal event Action<DockWindow>? WindowLeaving;

    /// <summary>ふだんは今の親に置き、切り離したときだけ並びに入れる窓を加える。<see cref="Begin"/> より先に呼ぶ。</summary>
    internal void Park(FrameworkElement Content){
        var Pane=GetPane(Content)!;
        this.Contents.Add(Pane,Content);
        this.Parking.Add(Pane,(Panel)Content.Parent);
    }
    private bool IsParked(string Pane)=>this.Parking.ContainsKey(Pane)&&!this.Layout.Contains(Pane);

    /// <summary>Studio の窓を渡す。渡すまでは、外へ出す窓を作らない。</summary>
    internal void Attach(Window Window){
        this.Owner=Window;
        Window.Activated+=(_,Args)=>{
            this.InUse=Args.WindowActivationState!=WindowActivationState.Deactivated;
            if(this.InUse){this.Front=null;}
        };
        if(this.IsLoaded){this.Apply(this.Layout);}
    }
    /// <summary>利用者が Studio を使っている。コマンドから動かしている間は、ほかのアプリの前に出ない。</summary>
    private bool InUse;
    private void Raise(DockWindow? Window){
        if(this.InUse){Window?.BringToFront();}
    }
    internal void Touch(DockWindow? Window)=>this.Front=Window;
    /// <summary>作業中など、使えない間は外の窓も止める。</summary>
    internal void SetUsable(bool Usable){
        this.Usable=Usable;
        foreach(var Window in this.Windows){Window.Root.IsEnabled=Usable;}
    }
    private bool Usable=true;
    internal IEnumerable<FrameworkElement> OutsideRoots=>this.Windows.Select(static Window=>Window.Root);
    internal bool IsOutside(string Pane)=>this.Layout.FloatOf(Pane) is {Outside:true};
    /// <summary>この部品が載っている、外の窓。Studio の中にあれば null。</summary>
    internal DockWindow? WindowOf(FrameworkElement Item)=>this.Windows.FirstOrDefault(Window=>Within(Window.Root,Item));
    /// <summary>今使っている窓。入力先やダイアログの出し先を決める。</summary>
    internal XamlRoot? FrontRoot=>this.Front?.Root.XamlRoot??this.XamlRoot;
    /// <summary>Studio を閉じるときに、外の窓も閉じる。並びは残すので、次に開くと同じ場所に出る。</summary>
    internal void CloseWindows(){
        this.Ending=true;
        foreach(var Window in this.Windows.ToArray()){
            this.WindowLeaving?.Invoke(Window);
            Window.Close();
        }
        this.Windows.Clear();
    }

    /// <summary>独立した窓にする。<paramref name="Screen"/> は、画面の点の単位での題名の帯の場所。</summary>
    internal void Detach(string Pane,Point? Screen=null){
        if(this.Owner==null){return;}
        this.Before=this.Layout;
        var Content=this.Contents[Pane];
        var Scale=this.XamlRoot?.RasterizationScale??1;
        // 今の大きさのまま出す。隠れている窓には大きさがない。
        var Width=Content.ActualWidth>1?Content.ActualWidth:this.ActualWidth*.5;
        var Height=Content.ActualHeight>1?Content.ActualHeight:this.ActualHeight*.6;
        var At=Screen??DockWindow.ToScreen(this.Owner,this.PageRoot,this.TransformToVisual(null).TransformPoint(new(this.ActualWidth*.2,this.ActualHeight*.15)));
        this.Change(this.Layout.Float(Pane,Math.Round(At.X-60*Scale),Math.Round(At.Y-14*Scale),
            Math.Round(Math.Clamp(Width,360,2400)*Scale),Math.Round((Math.Clamp(Height,260,1600)+StripHeight)*Scale),Outside:true));
        this.Raise(this.Windows.FirstOrDefault(Window=>Window.Panes.Contains(Pane)));
    }
    private FrameworkElement PageRoot=>this.XamlRoot?.Content as FrameworkElement??this;

    /// <summary>並びにある外の窓だけを残し、中身を、それぞれの窓か Studio の中へ移す。</summary>
    private void SyncWindows(){
        if(this.Ending){return;}
        var Ready=this.Owner!=null&&this.IsLoaded;
        var Left=this.Windows.ToList();
        foreach(var Float in this.Layout.Floats.Where(static Float=>Float.Outside)){
            if(!Ready){break;}
            var Window=Left.FirstOrDefault(Item=>Item.Panes.Intersect(Float.Tabs.Panes).Any());
            if(Window==null){Window=this.Make(Float);}
            else{Left.Remove(Window);}
            Window.Show(Float.Tabs,this.BuildStrip(Float.Tabs,Floating:false),this.TitleOf(Float.Tabs.Active)+" · "+StudioPage.ProductName);
            foreach(var Pane in Float.Tabs.Panes){this.PutContent(Pane,Window.Area);}
        }
        foreach(var Pane in this.Contents.Keys){
            if(!Ready||!this.IsOutside(Pane)){this.PutContent(Pane,this.IsParked(Pane)?this.Parking[Pane]:this);}
        }
        foreach(var Window in Left){
            this.Windows.Remove(Window);
            if(this.Front==Window){this.Front=null;}
            this.WindowLeaving?.Invoke(Window);
            Window.Close();
        }
    }
    private void PutContent(string Pane,Panel Goal){
        var Content=this.Contents[Pane];
        var Here=(Panel)Content.Parent;
        if(Here==Goal){return;}
        Here.Children.Remove(Content);
        Goal.Children.Add(Content);
        DockWindow.Settle(Content,Goal.XamlRoot);
    }
    private DockWindow Make(DockFloat Float){
        DockWindow Made=null!;
        QuietWindow.Run(()=>Made=new DockWindow(Float,FileChooser.HandleOf(this.Owner)));
        this.Windows.Add(Made);
        Made.Root.IsEnabled=this.Usable;
        Made.Activated+=Window=>{
            this.InUse=true;
            this.Front=Window;
        };
        // 閉じる合図の中では窓を壊せないので、少し後で閉じる。
        Made.Closing+=Window=>this.DispatcherQueue.TryEnqueue(()=>{
            this.Before=this.Layout;
            this.Change(Window.Panes.Aggregate(this.Layout,static(Layout,Pane)=>Layout.Close(Pane)));
        });
        Made.Moved+=(Window,Area)=>{
            if(this.Ending||Window.Panes.Length==0||this.Layout.FloatOf(Window.Panes[0]) is not {Outside:true} Old){return;}
            if((Old.X,Old.Y,Old.Width,Old.Height)==(Area.X,Area.Y,Area.Width,Area.Height)){return;}
            this.Layout=this.Layout.MoveFloat(Window.Panes[0],Area.X,Area.Y,Area.Width,Area.Height);
            this.Settled?.Invoke();
        };
        this.WindowMade?.Invoke(Made);
        return Made;
    }

    // ---- 窓をまたいでつかむ ----

    /// <summary>ポインターの場所を、この並びの中の点にする。外の窓のタブをつかんでいるときは、画面の上の場所から求める。</summary>
    private Point PointOf(FrameworkElement Tab,PointerRoutedEventArgs Args){
        if(this.WindowOf(Tab) is not {} Window){return Args.GetCurrentPoint(this).Position;}
        return this.FromScreen(Window.ToScreen(Args.GetCurrentPoint(Window.Root).Position));
    }
    private Point FromScreen(Point Screen)=>this.PageRoot.TransformToVisual(this).TransformPoint(DockWindow.FromScreen(this.Owner,this.PageRoot,Screen));
    private Point ToScreen(Point At)=>DockWindow.ToScreen(this.Owner,this.PageRoot,this.TransformToVisual(this.PageRoot).TransformPoint(At));
    /// <summary>Studio の窓の上か。上段の帯の上で離しただけでは、外へは出さない。</summary>
    private bool Inside(Point At){
        var Page=this.PageRoot;
        var On=this.TransformToVisual(Page).TransformPoint(At);
        return On.X>=0&&On.Y>=0&&On.X<Page.ActualWidth&&On.Y<Page.ActualHeight;
    }
    /// <summary>この場所の上にある、外の窓。Studio より手前にあるので、先に調べる。</summary>
    private DockWindow? WindowUnder(Point At,string Pane){
        if(this.Owner==null||this.Windows.Count==0){return null;}
        var Screen=this.ToScreen(At);
        return this.Windows.LastOrDefault(Window=>!(Window.Panes is [var Only]&&Only==Pane)&&Window.Covers(Screen));
    }
    /// <summary>外の窓の上か、Studio の外で離した。外のことでなければ false。</summary>
    private bool DropOutside(string Pane,Point At){
        if(this.Owner==null){return false;}
        if(this.WindowUnder(At,Pane) is {} Window){
            var Beside=Window.Panes.First(Item=>Item!=Pane);
            if(Window.Panes.Contains(Pane)){return true;}
            this.Before=this.Layout;
            this.Change(this.Layout.Dock(Pane,Beside,DockSide.Center));
            return true;
        }
        if(this.Inside(At)){return false;}
        var Screen=this.ToScreen(At);
        // 1 つだけの外の窓は、離した場所へ動かす。作り直さない。
        if(this.Windows.FirstOrDefault(Item=>Item.Panes is [var Only]&&Only==Pane) is {} Alone){Alone.MoveTo((int)Screen.X-60,(int)Screen.Y-14);}
        else{this.Detach(Pane,Screen);}
        return true;
    }
}
