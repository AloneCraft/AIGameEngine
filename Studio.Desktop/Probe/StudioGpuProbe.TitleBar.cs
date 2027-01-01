using System.Runtime.InteropServices;
using System.Text;
using AIGameEngine.Studio;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Automation.Peers;
using Windows.Foundation;
using Windows.System;

/// <summary>窓の上段の試験。つかむ場所と窓のボタンを OS に正しく伝えること、最大化、戻す、閉じるが動くこと。</summary>
internal sealed partial class StudioGpuProbe{
    private const int Client=1,Caption=2,MinimizeButton=8,MaximizeButton=9,TopEdge=12,CloseButton=20;
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern nint SendMessage(nint Window,uint Message,nint W,nint L);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetWindowText(nint Window,StringBuilder Text,int Size);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint Window,ref System.Drawing.Point At);
    private nint Handle=>(nint)Uno.UI.Xaml.WindowHelper.GetNativeWindow(this.Window!)!.GetType().GetProperty("Hwnd")!.GetValue(Uno.UI.Xaml.WindowHelper.GetNativeWindow(this.Window!))!;

    /// <summary>その場所を押したら何になるかを、OS と同じ聞き方で窓に聞く。</summary>
    private int Ask(FrameworkElement Part,double X=.5,double Y=.7){
        var At=Part.TransformToVisual(null).TransformPoint(new Point(Part.ActualWidth*X,Part.ActualHeight*Y));
        var Scale=this.Page.XamlRoot!.RasterizationScale;
        var Screen=new System.Drawing.Point((int)(At.X*Scale),(int)(At.Y*Scale));
        ClientToScreen(this.Handle,ref Screen);
        return (int)SendMessage(this.Handle,0x84,0,(nint)(((Screen.Y&0xffff)<<16)|(Screen.X&0xffff)));
    }
    private void RequireArea(string Name,int Expected,double X=.5,double Y=.7)=>
        Require(this.Ask(this.Find<FrameworkElement>(Name),X,Y)==Expected,$"{Name} の当たり判定が {Expected} ではなく {this.Ask(this.Find<FrameworkElement>(Name),X,Y)} です。");
    private void RequireTitle(string Expected){
        var Text=new StringBuilder(256);
        GetWindowText(this.Handle,Text,256);
        Require(Text.ToString()==Expected,"窓の題名が違います。 "+Text);
    }
    private void RequireAreas(){
        foreach(var Name in new[]{"AppMark","DragRoom"}){this.RequireArea(Name,Caption);}
        this.RequireArea("DragRoom",Caption,X:.02);
        this.RequireArea("DragRoom",Caption,X:.98);
        this.RequireArea("AppMark",Caption,Y:.95);
        var AtHome=this.Find<HomePane>("Home").Visibility==Visibility.Visible;
        foreach(var Name in new[]{"FileMenuButton","HelpMenuButton","GameButton","HomeTab"}){this.RequireArea(Name,Client,Y:.7);}
        foreach(var Name in AtHome?[]:new[]{"LevelTab","ViewportTab","RunGameButton"}){this.RequireArea(Name,Client,Y:.7);}
        this.RequireWindowButtons();
        this.RequireResizeGrip();
    }
    /// <summary>窓が「ここは何か」の問い合わせに、辺と角を広げて答える。最大化している間は、答えない。</summary>
    private void RequireResizeGrip(){
        var Handle=FileChooser.HandleOf(this.Window);
        var (At,Size)=(this.Window!.AppWindow.Position,this.Window.AppWindow.Size);
        var Maximized=((OverlappedPresenter)this.Window.AppWindow.Presenter).State==OverlappedPresenterState.Maximized;
        var Scale=this.Find<Grid>("Root").XamlRoot!.RasterizationScale;
        int Pixels(double Value)=>(int)Math.Round(Value*Scale);
        var (Middle,Edge,Corner)=(At.Y+Size.Height/2,Pixels(10),Pixels(20));
        foreach(var (X,Y,Expected) in new[]{(At.X+Edge,Middle,10),(At.X+Size.Width-1-Edge,Middle,11),(At.X+Size.Width/2,At.Y+Size.Height-1-Edge,15),
            (At.X+Corner,At.Y+Size.Height-1-Corner,16),(At.X+Size.Width-1-Corner,At.Y+Size.Height-1-Corner,17),(At.X+Pixels(16),Middle,1)}){
            var Answer=(int)SendMessage(Handle,0x0084,0,(nint)((Y<<16)|(X&0xFFFF)));
            Require((Answer is >=10 and <=17)==(!Maximized&&Expected!=1)&&(Maximized||Answer==Expected),$"窓の ({X},{Y}) の答えが {Answer} です。期待は {Expected} です。");
        }
    }
    private void RequireWindowButtons(){
        this.RequireArea("MinimizeWindowButton",MinimizeButton);
        this.RequireArea("MaximizeWindowButton",MaximizeButton);
        this.RequireArea("CloseWindowButton",CloseButton);
    }
    /// <summary>ポインターを当てて押す。別の物に隠れていれば届かない。</summary>
    private async Task ClickWindowButton(string Name){
        await this.MoveOver(Name);
        this.Mouse(Windows.UI.Input.Preview.Injection.InjectedInputMouseOptions.LeftDown);
        await Task.Delay(60);
        this.Mouse(Windows.UI.Input.Preview.Injection.InjectedInputMouseOptions.LeftUp);
        await Task.Delay(600);
    }
    private async Task CheckTitleBar(){
        var State=(OverlappedPresenter)this.Window!.AppWindow.Presenter;
        await Task.Delay(500);
        this.RequireTitle("AIGameEngine Studio");
        // ホームが出ていても、窓を動かし、閉じられること。
        Require(this.Find<HomePane>("Home").Visibility==Visibility.Visible,"ホームが出ません。");
        this.RequireAreas();
        // ホームが出ている間も、窓のボタンは押せる。
        await this.ClickWindowButton("MaximizeWindowButton");
        Require(State.State==OverlappedPresenterState.Maximized,"ホームが出ていると、最大化できません。");
        await this.ClickWindowButton("MaximizeWindowButton");
        using(await this.Capture("title-start",this.Page)){}
        Require(this.Find<FrameworkElement>("AppMark").ActualHeight-this.Find<FrameworkElement>("MenuBar").ActualHeight is >15 and <21,"印の高さが、2 段の高さと違います。");
        await this.OpenDemo();
        await Task.Delay(1500);
        var Focused=Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(this.Page.XamlRoot!) as DependencyObject;
        while(Focused!=null&&Focused!=this.Find<ListView>("Nodes")){Focused=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(Focused);}
        Require(Focused!=null,"ゲームを開いた後、入力先がシーン階層へ移りません。");
        this.RequireTitle(DemoName+" - AIGameEngine Studio");
        this.RequireAreas();
        this.RequireArea("DragRoom",TopEdge,Y:.05);
        using(await this.Capture("title-normal",this.Page)){}

        new ButtonAutomationPeer(this.Find<Button>("FileMenuButton")).Invoke();
        await Task.Delay(400);
        this.RequireArea("DragRoom",Client);
        using(await this.Capture("title-menu",this.Page)){}
        await this.MoveOver("DisplayMenuButton");
        Require(this.Find<StackPanel>("DisplayMenu").Visibility==Visibility.Visible&&this.Find<StackPanel>("FileMenu").Visibility==Visibility.Collapsed,"隣の名前に重ねても、メニューが替わりません。");
        typeof(StudioPage).GetMethod("CloseMenus",Hidden)!.Invoke(this.Page,null);
        this.RequireAreas();

        await this.ClickWindowButton("MaximizeWindowButton");
        Require(State.State==OverlappedPresenterState.Maximized&&Ui.GetIcon(this.Find<Button>("MaximizeWindowButton"))=="restore","最大化しません。");
        this.RequireAreas();
        using(await this.Capture("title-maximized",this.Page)){}
        await this.ClickWindowButton("MaximizeWindowButton");
        Require(State.State==OverlappedPresenterState.Restored&&Ui.GetIcon(this.Find<Button>("MaximizeWindowButton"))=="maximize","元の大きさに戻りません。");
        // つかむ場所のダブルクリック。
        foreach(var Expected in new[]{OverlappedPresenterState.Maximized,OverlappedPresenterState.Restored}){
            SendMessage(this.Handle,0xA3,Caption,0);
            await Task.Delay(600);
            Require(State.State==Expected,"ダブルクリックで "+Expected+" になりません。");
        }
        await this.ClickWindowButton("MinimizeWindowButton");
        Require(State.State==OverlappedPresenterState.Minimized,"最小化しません。");
        State.Restore();
        await Task.Delay(600);
        this.RequireAreas();

        // 文字を大きくし、窓を狭くしても、窓のボタンは残る。
        for(var Step=0;Step<5;Step++){typeof(StudioPage).GetMethod("GrowText",Hidden)!.Invoke(this.Page,[this.Page,new RoutedEventArgs()]);}
        this.Window.AppWindow.Resize(new Windows.Graphics.SizeInt32{Width=900,Height=640});
        await Task.Delay(700);
        this.RequireWindowButtons();
        this.RequireArea("AppMark",Caption);
        using(await this.Capture("title-large-narrow",this.Page)){}
        Console.WriteLine("窓の上段を確認しました。最後に、閉じるボタンで終わります。 "+Output);
        var Closed=false;
        this.Window.Closed+=(_,_)=>Closed=true;
        await this.ClickWindowButton("CloseWindowButton");
        Require(Closed,"閉じるボタンで窓が閉じません。");
    }
    private async Task MoveOver(string Name){
        this.Injector??=Windows.UI.Input.Preview.Injection.InputInjector.TryCreate()!;
        var Part=this.Find<FrameworkElement>(Name);
        var To=Part.TransformToVisual(null).TransformPoint(new Point(Part.ActualWidth/2,Part.ActualHeight*.7));
        this.Injector.InjectMouseInput([new Windows.UI.Input.Preview.Injection.InjectedInputMouseInfo{
            MouseOptions=Windows.UI.Input.Preview.Injection.InjectedInputMouseOptions.Move,DeltaX=(int)(To.X-this.Pointer.X),DeltaY=(int)(To.Y-this.Pointer.Y)}]);
        this.Pointer=new(this.Pointer.X+(int)(To.X-this.Pointer.X),this.Pointer.Y+(int)(To.Y-this.Pointer.Y));
        await Task.Delay(300);
    }
}
