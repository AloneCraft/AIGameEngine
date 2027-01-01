using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Windows.Foundation;
using Windows.Graphics;

namespace AIGameEngine.Studio;

/// <summary>Studio の外へ出した窓 1 つ。上にタブの並び、下に窓の中身を置く。</summary>
internal sealed partial class DockWindow{
    private const int OwnerSlot=-8,NearestMonitor=2,DarkTitle=20;
    private readonly StudioTheme Theme=new();
    private readonly Grid Frame=new();
    private readonly Window Window;
    private readonly DispatcherQueueTimer Rest;
    private FrameworkElement? Strip;
    private bool Closed;

    /// <summary>窓の中身の一番外側。キー操作などを受け取る。</summary>
    internal ContentControl Root{get;}
    /// <summary>重ねて出すメニューなどを載せる場所。</summary>
    internal Grid Cover=>this.Frame;
    /// <summary>窓の中身を置く場所。</summary>
    internal Grid Area{get;}=new();
    internal string[] Panes{get;private set;}=[];
    /// <summary>利用者が × で閉じようとした。</summary>
    internal event Action<DockWindow>? Closing;
    /// <summary>場所か大きさが変わり、落ち着いた。</summary>
    internal event Action<DockWindow,RectInt32>? Moved;
    internal event Action<DockWindow>? Activated;

    internal DockWindow(DockFloat Float,nint Owner){
        this.Root=new ContentControl{Content=this.Frame,IsTabStop=false,RequestedTheme=ElementTheme.Dark,Background=Ui.Brush("UiVoid"),Foreground=Ui.Brush("UiInk"),
            HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        this.Root.Resources.MergedDictionaries.Add(this.Theme);
        this.Frame.Background=Ui.Brush("UiVoid");
        this.Frame.RowDefinitions.Add(new(){Height=GridLength.Auto});
        this.Frame.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Grid.SetRow(this.Area,1);
        this.Frame.Children.Add(this.Area);
        this.Window=new Window{Content=this.Root};
        this.MoveTo(Float);
        this.Rest=this.Frame.DispatcherQueue.CreateTimer();
        this.Rest.Interval=TimeSpan.FromMilliseconds(300);
        this.Rest.IsRepeating=false;
        this.Rest.Tick+=(_,_)=>this.Report();
        this.Window.AppWindow.Changed+=(_,Args)=>{
            if(Args.DidPositionChange||Args.DidSizeChange){this.Rest.Stop();this.Rest.Start();}
        };
        this.Window.AppWindow.Closing+=(_,Args)=>{
            if(this.Closed){return;}
            Args.Cancel=true;
            this.Closing?.Invoke(this);
        };
        this.Window.Activated+=(_,Args)=>{
            if(Args.WindowActivationState!=WindowActivationState.Deactivated){this.Activated?.Invoke(this);}
        };
        // 前に出すのは、利用者が切り離したときだけにする。
        this.Window.AppWindow.Show(false);
        this.Handle=FileChooser.HandleOf(this.Window);
        var Icon=Path.Combine(AppContext.BaseDirectory,"Assets","AppIcon.png");
        // Uno は窓を作るときにアイコンを自分の物へ替えるので、作られた後で決め直す。
        this.Root.Loaded+=(_,_)=>{
            if(this.Handle!=0&&File.Exists(Icon)){this.Window.AppWindow.SetIcon(Icon);}
        };
        // Studio の後ろに隠れないように、Studio を親にする。
        if(this.Handle!=0&&Owner!=0){SetWindowLongPtr(this.Handle,OwnerSlot,Owner);}
        if(this.Handle!=0){
            var Dark=1;
            DwmSetWindowAttribute(this.Handle,DarkTitle,ref Dark,sizeof(int));
        }
    }
    private nint Handle{get;}

    internal void Show(DockTabs Tabs,FrameworkElement Strip,string Title){
        this.Panes=Tabs.Panes;
        if(this.Strip!=null){this.Frame.Children.Remove(this.Strip);}
        this.Strip=Strip;
        this.Frame.Children.Insert(0,Strip);
        Settle(Strip,this.Root.XamlRoot);
        this.Window.Title=Title;
    }
    internal void BringToFront()=>this.Window.Activate();
    internal void Close(){
        if(this.Closed){return;}
        this.Closed=true;
        this.Rest.Stop();
        this.Window.Close();
    }
    internal void ApplyScale(){
        this.Theme.ApplyScale();
        this.Root.RequestedTheme=ElementTheme.Light;
        this.Root.RequestedTheme=ElementTheme.Dark;
    }

    private RectInt32 Bounds{
        get{
            var (At,Size)=(this.Window.AppWindow.Position,this.Window.AppWindow.Size);
            return new(At.X,At.Y,Size.Width,Size.Height);
        }
    }
    private void Place(RectInt32 Area){
        this.Window.AppWindow.Move(new(Area.X,Area.Y));
        this.Window.AppWindow.Resize(new(Area.Width,Area.Height));
    }
    internal void MoveTo(DockFloat Float)=>this.Place(OnScreen(new((int)Float.X,(int)Float.Y,(int)Float.Width,(int)Float.Height)));
    internal void MoveTo(int X,int Y)=>this.Window.AppWindow.Move(new(X,Y));
    private void Report(){
        // 最小化や最大化の間の大きさは、次に開くときに使わない。
        if(this.Closed||this.Window.AppWindow.Presenter is OverlappedPresenter{State:not OverlappedPresenterState.Restored}){return;}
        this.Moved?.Invoke(this,this.Bounds);
    }

    /// <summary>
    /// 部品は、初めに載った窓を覚え続ける。別の窓へ移した後で覚え直させないと、一覧やメニューが元の窓に開く。
    /// </summary>
    internal static void Settle(DependencyObject Item,XamlRoot? Screen){
        if(Screen==null){return;}
        if(Item is UIElement Part){
            Part.XamlRoot=Screen;
            if(Part.ContextFlyout is {} Menu){Menu.XamlRoot=Screen;}
        }
        if(Item is Button{Flyout:{} Opened}){Opened.XamlRoot=Screen;}
        if(ToolTipService.GetToolTip(Item) is ToolTip Tip){Tip.XamlRoot=Screen;}
        for(var Index=0;Index<VisualTreeHelper.GetChildrenCount(Item);Index++){Settle(VisualTreeHelper.GetChild(Item,Index),Screen);}
    }

    /// <summary>窓の中の点を、画面の点の単位にする。</summary>
    internal Point ToScreen(Point At)=>ToScreen(this.Window,this.Root,At);
    internal static Point ToScreen(Window? Window,FrameworkElement Root,Point At){
        var Scale=Root.XamlRoot?.RasterizationScale??1;
        var Corner=CornerOf(Window);
        return new(Corner.X+At.X*Scale,Corner.Y+At.Y*Scale);
    }
    internal static Point FromScreen(Window? Window,FrameworkElement Root,Point At){
        var Scale=Root.XamlRoot?.RasterizationScale??1;
        var Corner=CornerOf(Window);
        return new((At.X-Corner.X)/Scale,(At.Y-Corner.Y)/Scale);
    }
    /// <summary>画面の点の単位で、この窓の中身の上か。</summary>
    internal bool Covers(Point Screen){
        var At=FromScreen(this.Window,this.Root,Screen);
        return At.X>=0&&At.Y>=0&&At.X<this.Root.ActualWidth&&At.Y<this.Root.ActualHeight;
    }
    private static Point CornerOf(Window? Window){
        if(Window==null){return default;}
        var Corner=new Dot();
        if(FileChooser.HandleOf(Window) is not 0 and var Found&&ClientToScreen(Found,ref Corner)){return new(Corner.X,Corner.Y);}
        var At=Window.AppWindow.Position;
        return new(At.X,At.Y);
    }

    /// <summary>外した画面の上にあった窓は、今ある画面の中へ入れる。題名の帯をつかめれば、はみ出していてもよい。</summary>
    private static RectInt32 OnScreen(RectInt32 Area){
        if(!OperatingSystem.IsWindows()){return Area;}
        var Wanted=new Box{Left=Area.X,Top=Area.Y,Right=Area.X+Area.Width,Bottom=Area.Y+Area.Height};
        var Info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
        if(!GetMonitorInfo(MonitorFromRect(ref Wanted,NearestMonitor),ref Info)){return Area;}
        var Work=Info.Work;
        var (Width,Height)=(Math.Min(Area.Width,Work.Right-Work.Left),Math.Min(Area.Height,Work.Bottom-Work.Top));
        return new(Math.Clamp(Area.X,Work.Left,Work.Right-Width),Math.Clamp(Area.Y,Work.Top,Work.Bottom-Height),Width,Height);
    }

    [StructLayout(LayoutKind.Sequential)]private struct Dot{internal int X,Y;}
    [StructLayout(LayoutKind.Sequential)]private struct Box{internal int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]private struct MonitorInfo{internal int Size;internal Box Whole,Work;internal int Flags;}
    [LibraryImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static partial bool ClientToScreen(nint Window,ref Dot At);
    [LibraryImport("user32.dll",EntryPoint="SetWindowLongPtrW")]private static partial nint SetWindowLongPtr(nint Window,int Slot,nint Value);
    [LibraryImport("dwmapi.dll")]private static partial int DwmSetWindowAttribute(nint Window,int Name,ref int Value,int Size);
    [LibraryImport("user32.dll")]private static partial nint MonitorFromRect(ref Box Area,int Missing);
    [LibraryImport("user32.dll",EntryPoint="GetMonitorInfoW")][return:MarshalAs(UnmanagedType.Bool)]private static partial bool GetMonitorInfo(nint Monitor,ref MonitorInfo Info);
}
