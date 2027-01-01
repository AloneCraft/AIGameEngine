using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Input.Preview.Injection;

/// <summary>窓の並びと、コンテンツブラウザ、目玉、表示の切り替えの試験。</summary>
internal sealed partial class StudioUiProbe{
    private bool Shows(string Name)=>this.Find<FrameworkElement>(Name).Visibility==Visibility.Visible;
    private async Task CheckDocks(){
        // ホームとレベルは、上段のタブを押して行き来する。
        await this.PressMouse("HomeTab");
        Require(this.Shows("Home")&&!this.Shows("LevelArea"),"ホームのタブを押しても、ホームが出ません。");
        await this.Picture("home");
        await this.PressMouse("LevelTab");
        Require(!this.Shows("Home")&&this.Shows("LevelArea"),"レベルのタブを押しても、レベルに戻りません。");

        // コンテンツブラウザは、Ctrl+Space を押すたびに出し入れする。ほかの窓は消えない。
        this.Page.ShowPane("content");
        await Task.Delay(60);
        Require(this.Shows("ContentDock")&&this.Find<ToggleButton>("ContentToggle").IsChecked==true,"コンテンツブラウザが出ません。");
        this.Find<ListView>("Nodes").Focus(FocusState.Programmatic);
        await this.Press(VirtualKey.Space,VirtualKey.Control);
        Require(!this.Shows("ContentDock")&&this.Find<ToggleButton>("ContentToggle").IsChecked!=true,"Ctrl+Space でコンテンツブラウザが隠れません。");
        Require(this.Shows("ViewportDock")&&this.Shows("SceneDock")&&this.Shows("ComponentView"),"コンテンツブラウザを隠すと、ほかの窓も消えます。");
        await this.Picture("content-hidden");
        await this.Press(VirtualKey.Space,VirtualKey.Control);
        Require(this.Shows("ContentDock"),"Ctrl+Space でコンテンツブラウザが戻りません。");
        await this.Picture("content");
        await this.CheckContentRename();

        // 窓は、タブの × で閉じ、「ウィンドウ」メニューから戻せる。
        var Close=AssetReferenceProbe.Descendants(this.Find<DockHost>("Docks")).OfType<Button>()
            .Single(static Item=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(Item)=="アウトライナーを閉じる");
        ((IInvokeProvider)new ButtonAutomationPeer(Close)).Invoke();
        await Task.Delay(60);
        Require(!this.Shows("SceneDock"),"タブの × で窓が閉じません。");
        var Item=this.Find<StackPanel>("PaneChecks").Children.OfType<CheckBox>()
            .Single(static Item=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(Item)=="アウトライナー");
        ((IToggleProvider)new CheckBoxAutomationPeer(Item)).Toggle();
        await Task.Delay(60);
        Require(this.Shows("SceneDock"),"「ウィンドウ」メニューから窓を戻せません。");
        var (Tree,Detail)=(this.Place("SceneDock"),this.Place("ComponentView"));
        Require(Tree.Left>this.Place("ViewportDock").Right-1&&Tree.Bottom<=Detail.Top+40,"アウトライナーが、右の上に戻りません。");
        await this.CheckDockDrag();
    }
    /// <summary>タブをつかんで、浮かせる、付ける、やめる。3D 画面の窓は、動かしても作り直さない。</summary>
    private async Task CheckDockDrag(){
        var Host=this.Find<DockHost>("Docks");
        Rect Tab(string Name)=>this.Place(AssetReferenceProbe.Descendants(Host).OfType<ToggleButton>().Single(Item=>Item.Name==Name));
        static Point Middle(Rect Area)=>new(Area.Left+Area.Width/2,Area.Top+Area.Height/2);
        // タブの左の方をつかむ。右端には × がある。
        static Point Handle(Rect Area)=>new(Area.Left+16,Area.Top+Area.Height/2);
        var (View,Seen)=(this.Find<FrameworkElement>("ViewportDock"),0);
        View.Unloaded+=(_,_)=>Seen++;
        var First=Host.Layout;
        var Center=Middle(this.Place("ViewportDock"));

        // 途中で Esc を押すと、並びは変わらない。
        await this.Hold(Handle(Tab("OutlinerTab")),Center);
        await this.Picture("dock-drag");
        await this.Press(VirtualKey.Escape);
        await this.Release();
        Require(Host.Layout==First,"タブのドラッグを Esc でやめても、並びが変わります。");

        // 何もない所で離すと浮き、中は見えたまま使える。
        await this.Hold(Handle(Tab("OutlinerTab")),new(Center.X-180,Center.Y-110));
        await this.Release();
        Require(Host.Layout.FloatOf("outliner")!=null&&this.Shows("SceneDock"),"タブを何もない所で離しても、窓が浮きません。");
        var Focused=Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(this.Page.XamlRoot!) as FrameworkElement;
        Require(Focused?.Name=="OutlinerTab","窓を動かすと、入力先がほかの部品へ飛びます。 "+Focused?.GetType().Name+" "+Focused?.Name);
        await Task.Delay(300);
        await this.Picture("dock-float");

        // 浮いた窓のタブを、3D 画面の左の目印で離すと、左に付く。
        await this.Hold(Handle(Tab("OutlinerTab")),Center);
        var Left=Host.TargetMark(DockSide.Left);
        await this.MoveTo(Left);
        await this.Picture("dock-target");
        await this.Release();
        Require(Host.Layout.FloatOf("outliner")==null&&this.Place("SceneDock").Right<=this.Place("ViewportDock").Left+1,"目印で離しても、3D 画面の左に付きません。");
        await Task.Delay(100);

        // 3D 画面そのものも動かせる。
        await this.Hold(Handle(Tab("ViewportTab")),Middle(this.Place("ComponentView")));
        await this.MoveTo(Host.TargetMark(DockSide.Top));
        await this.Release();
        Require(this.Place("ViewportDock").Bottom<=this.Place("ComponentView").Top+1&&this.Shows("ViewportDock"),"3D 画面の窓を、詳細の上へ移せません。");
        Require(Seen==0,"窓を動かすと、3D 画面が作り直されます。");
        foreach(var Name in new[]{"MoveTool","ScaleTool","CameraButton","MaximizeViewButton"}){
            var (Button,Area)=(this.Place(Name),this.Place("ViewportDock"));
            Require(Button.Left>=Area.Left&&Button.Right<=Area.Right+1,"3D 画面を細くすると、道具が切れます。 "+Name);
        }
        await this.Picture("dock-viewport");
        this.Page.UsePreset("standard");
        await Task.Delay(60);
        Require(this.Place("SceneDock").Left>this.Place("ViewportDock").Right-1,"窓の並びを初めに戻せません。");
    }
    private (int X,int Y) MouseAt;
    private void MoveMouse(Point At){
        var (X,Y)=((int)Math.Round(At.X),(int)Math.Round(At.Y));
        this.Injector.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.Move,DeltaX=X-this.MouseAt.X,DeltaY=Y-this.MouseAt.Y}]);
        this.MouseAt=(X,Y);
    }
    private async Task MoveTo(Point To){
        var From=this.MouseAt;
        for(var Step=1;Step<=4;Step++){this.MoveMouse(new(From.X+(To.X-From.X)*Step/4,From.Y+(To.Y-From.Y)*Step/4));}
        await Task.Delay(60);
    }
    private async Task PressMouse(string Name){
        var Area=this.Place(Name);
        var At=new Point(Area.Left+Area.Width/2,Area.Top+Area.Height/2);
        await this.Hold(At,At);
        await this.Release();
        await Task.Delay(300);
    }
    private async Task Hold(Point From,Point To){
        this.MoveMouse(From);
        this.Injector.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.LeftDown}]);
        await this.MoveTo(To);
    }
    private async Task Release(){
        this.Injector.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.LeftUp}]);
        await Task.Delay(100);
    }
    private Rect Place(string Name)=>this.Place(this.Find<FrameworkElement>(Name));
    private Rect Place(FrameworkElement Item)=>Item.TransformToVisual(this.Page).TransformBounds(new(0,0,Item.ActualWidth,Item.ActualHeight));
}
