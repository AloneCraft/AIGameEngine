using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// OS の題名の帯の代わりにする上段。「AI」の印とメニューの右の空きをつかむと窓が動き、右端に窓のボタンを置く。
/// 当たり判定だけを OS に伝えるので、画面の端への吸着やダブルクリックでの最大化は、OS の動きのまま使える。
/// </summary>
public sealed partial class StudioPage{
    internal const string ProductName="AIGameEngine Studio";
    // 窓の上端の 12px は、窓の大きさを変える場所（WindowResizeGrip）に使う。残りを押せるように、1 段目はほかの行より高くする。
    private const double LeastTitleHeight=34;
    private static readonly SolidColorBrush CloseHover=new(Windows.UI.Color.FromArgb(255,196,43,28));
    private Window? OwnWindow;
    //閉じる相手。題名の帯を自前にしない OS でも入れる。
    private Window? HostWindow;

    private (Button Title,StackPanel Menu)[] BarMenus=>[(this.FileMenuButton,this.FileMenu),(this.EditMenuButton,this.EditMenu),(this.WindowMenuButton,this.WindowMenu),
        (this.DisplayMenuButton,this.DisplayMenu),(this.ToolMenuButton,this.ToolMenu),(this.HelpMenuButton,this.HelpMenu)];
    private StackPanel[] Menus=>[..this.BarMenus.Select(Bar=>Bar.Menu),..this.ButtonMenus.Select(Item=>Item.Menu)];
    /// <summary>道具の列などのボタンから開くメニュー。</summary>
    private (Button Opener,StackPanel Menu)[] ButtonMenus=>[(this.LanguageButton,this.LanguageMenu),(this.TargetButton,this.TargetMenu),(this.SceneAddButton,this.SceneAddMenu),(this.SceneMoreButton,this.SceneMoreMenu),(this.CodeMenuButton,this.CodeMenu),
        (this.CameraButton,this.CameraMenu),(this.SpeedButton,this.SpeedMenu),(this.ShadingButton,this.ShadingMenu),(this.ShowButton,this.ShowMenuPanel),
        (this.ScalabilityButton,this.ScalabilityMenu),(this.ViewMoreButton,this.ViewMenu),(this.LayoutButton,this.LayoutMenu)];

    /// <summary>窓を画面に出す前に呼ぶ。Windows 以外では OS の帯を残し、窓のボタンは出さない。</summary>
    public void AttachWindow(Window Window){
        Window.Title=ProductName;
        this.HostWindow=Window;
        this.Docks.Attach(Window);
        if(!OperatingSystem.IsWindows()||!AppWindowTitleBar.IsCustomizationSupported()){return;}
        this.OwnWindow=Window;
        Window.ExtendsContentIntoTitleBar=true;
        // 高さをなしにすると、Uno が描く窓のボタンが消える。
        Window.AppWindow.TitleBar.PreferredHeightOption=TitleBarHeightOption.Collapsed;
        this.WindowButtons.Visibility=Visibility.Visible;
        this.ApplyTitleScale();
        foreach(var Part in new FrameworkElement[]{this.AppMark,this.DragRoom,this.WindowButtons}){Part.SizeChanged+=(_,_)=>this.UpdateWindowAreas();}
        this.SizeChanged+=(_,_)=>this.ShowWindowState();
        this.Loaded+=(_,_)=>{
            // Uno は窓を作るときに題名とアイコンを自分の物へ替えるので、作られた後で決め直す。
            this.ShowWindowTitle();
            WindowResizeGrip.Attach(FileChooser.HandleOf(Window));
            var Icon=Path.Combine(AppContext.BaseDirectory,"Assets","AppIcon.png");
            if(File.Exists(Icon)){Window.AppWindow.SetIcon(Icon);}
            this.XamlRoot!.Changed+=(_,_)=>this.UpdateWindowAreas();
            this.ShowWindowState();
        };
        Window.Activated+=this.DimTitle;
        this.CloseWindowButton.PointerEntered+=(_,_)=>this.CloseWindowButton.Background=CloseHover;
        this.CloseWindowButton.PointerExited+=(_,_)=>this.CloseWindowButton.Background=Ui.Brush("UiVoid");
    }

    private void DimTitle(object Sender,WindowActivatedEventArgs Args){
        var Shown=Args.WindowActivationState==WindowActivationState.Deactivated?.55:1;
        foreach(var Part in new FrameworkElement[]{this.AppMark,this.MenuBar,this.LanguageButton,this.GameButton,this.WindowButtons}){Part.Opacity=Shown;}
    }
    /// <summary>画面を作り直す前に、古い画面を窓から外す。</summary>
    internal void DetachWindow(){
        if(this.OwnWindow is {} Window){Window.Activated-=this.DimTitle;}
        this.OwnWindow=null;
        this.HostWindow=null;
    }

    private void ApplyTitleScale(){
        var Height=Math.Max(LeastTitleHeight,UiScale.Size(LeastTitleHeight));
        this.TitleRow.Height=new GridLength(Height);
        this.AppMark.Width=Height+UiScale.Gap+UiScale.Row;
        this.AppMark.Height=this.AppMark.Width;
        this.WindowButtons.Height=Height;
        foreach(var Item in this.WindowButtons.Children.Cast<Button>()){Item.Width=UiScale.Size(44);}
        if(this.OwnWindow!=null){this.WindowButtonsRoom.Width=UiScale.Size(44)*this.WindowButtons.Children.Count+UiScale.Gap;}
        this.GameButton.MaxWidth=UiScale.Size(340);
    }

    /// <summary>つかめる場所と窓のボタンの場所を、画面の点の単位で OS に伝える。</summary>
    private void UpdateWindowAreas(){
        if(this.OwnWindow is not {} Window||!this.IsLoaded||this.XamlRoot is not {} Root){return;}
        RectInt32 Area(FrameworkElement Part){
            var At=Part.TransformToVisual(null).TransformBounds(new Rect(0,0,Part.ActualWidth,Part.ActualHeight));
            var Scale=Root.RasterizationScale;
            var (Left,Top)=((int)Math.Round(At.Left*Scale),(int)Math.Round(At.Top*Scale));
            return new(Left,Top,(int)Math.Round(At.Right*Scale)-Left,(int)Math.Round(At.Bottom*Scale)-Top);
        }
        var Areas=InputNonClientPointerSource.GetForWindowId(Window.AppWindow.Id);
        // メニューを開いている間は、外を押すと閉じるように、窓の移動を止める。
        var MenuOpen=this.MenuLayer.Visibility==Visibility.Visible;
        Areas.SetRegionRects(NonClientRegionKind.Caption,MenuOpen?[]:[Area(this.AppMark),Area(this.DragRoom)]);
        Areas.SetRegionRects(NonClientRegionKind.Minimize,[Area(this.MinimizeWindowButton)]);
        Areas.SetRegionRects(NonClientRegionKind.Maximize,[Area(this.MaximizeWindowButton)]);
        Areas.SetRegionRects(NonClientRegionKind.Close,[Area(this.CloseWindowButton)]);
    }

    private OverlappedPresenter? WindowPresenter=>this.OwnWindow?.AppWindow.Presenter as OverlappedPresenter;
    private bool Maximized=>this.WindowPresenter?.State==OverlappedPresenterState.Maximized;
    private void ShowWindowState(){
        Ui.SetIcon(this.MaximizeWindowButton,this.Maximized?"restore":"maximize");
        var Name=this.Maximized?T("元の大きさに戻す","Restore size","Restaurar tamaño","还原大小","원래 크기로"):T("最大化","Maximize","Maximizar","最大化","최대화");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this.MaximizeWindowButton,Name);
        ToolTipService.SetToolTip(this.MaximizeWindowButton,Name);
        this.UpdateWindowAreas();
    }
    private void ShowWindowTitle(){
        if(this.OwnWindow==null){return;}
        this.OwnWindow.Title=this.Game==null?ProductName:this.Game+" - "+ProductName;
    }
    private void MinimizeWindow(object Sender,RoutedEventArgs Args)=>this.WindowPresenter?.Minimize();
    private void MaximizeWindow(object Sender,RoutedEventArgs Args){
        if(this.Maximized){this.WindowPresenter?.Restore();}
        else{this.WindowPresenter?.Maximize();}
    }
    /// <summary>保存できないときは閉じない。画面から閉じるときは、窓の「閉じる前」の知らせが来ない。</summary>
    private void CloseWindow(object Sender,RoutedEventArgs Args){
        if(this.ConfirmClose()){this.CloseHost();}
    }

    // ---- メニューの並び ----

    private void OpenBarMenu(object Sender,RoutedEventArgs Args){
        var (Title,Menu)=this.BarMenus.Single(Bar=>Bar.Title==Sender);
        this.ShowMenu(Menu,Title);
        Title.Background=Ui.Brush("UiVioletDim");
    }
    /// <summary>1 つ開いた後は、隣の名前に重ねるだけで開くものが替わる。</summary>
    private void MenuLayerMoved(object Sender,PointerRoutedEventArgs Args){
        if(this.OpenBar<0){return;}
        foreach(var (Title,Menu) in this.BarMenus){
            var At=Args.GetCurrentPoint(Title).Position;
            if(Menu.Visibility!=Visibility.Visible&&At.X>=0&&At.Y>=0&&At.X<Title.ActualWidth&&At.Y<Title.ActualHeight){
                this.OpenBarMenu(Title,Args);
                return;
            }
        }
    }
    private int OpenBar=>Array.FindIndex(this.BarMenus,Bar=>Bar.Menu.Visibility==Visibility.Visible);
    private bool MoveBarMenu(int Direction){
        var (Index,Bars)=(this.OpenBar,this.BarMenus);
        if(Index<0){return false;}
        this.OpenBarMenu(Bars[(Index+Direction+Bars.Length)%Bars.Length].Title,new RoutedEventArgs());
        return true;
    }
}
