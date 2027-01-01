using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;

namespace AIGameEngine.Studio;

/// <summary>
/// ビューポートのツールバー。カメラの種類、速さ、見え方、表示する物、細かさ、画面の並びを決める。
/// ここで変える設定は画面だけのもので、シーンには保存しない。
/// </summary>
public sealed partial class StudioPage{
    private static readonly (ViewKind Kind,string Icon,string Label)[] CameraNames=[
        (ViewKind.Perspective,"camera","パースペクティブ"),(ViewKind.Top,"down","上"),(ViewKind.Bottom,"sdk","下"),
        (ViewKind.Left,"forward","左"),(ViewKind.Right,"back","右"),(ViewKind.Front,"person","前"),(ViewKind.Back,"user","後ろ"),
    ];
    private static readonly (ViewShading Shading,string Icon,string Label)[] ShadingNames=[
        (ViewShading.Lit,"lit","ライティングあり"),(ViewShading.Unlit,"bulb","ライティングなし"),(ViewShading.Wire,"wire","ワイヤーフレーム"),
        (ViewShading.LightOnly,"light","ライティングのみ"),(ViewShading.Normal,"move","ワールド法線"),(ViewShading.Depth,"layers","シーンの深度"),
    ];
    private static readonly float[] SpeedSteps=[.1f,.25f,.5f,1,2,4,8,16];
    private static readonly int[] DetailSteps=[50,75,100,150,200];
    private const double UsualFov=53;

    private readonly Dictionary<ViewKind,CheckBox> CameraItems=[];
    private readonly Dictionary<ViewShading,CheckBox> ShadingItems=[];
    private readonly Dictionary<float,CheckBox> SpeedItems=[];
    private readonly Dictionary<int,CheckBox> DetailItems=[],LayoutItems=[];
    private readonly List<(CheckBox Item,Func<bool> Shown,Action<bool> Set)> FlagItems=[];
    private bool ShowsGizmo=true;
    private DispatcherTimer? StatsTimer;
    private readonly TextBlock StatsText=new(){Foreground=Ui.Tint("#D8D2E8")};
    private readonly Border StatsArea=new(){Background=Ui.Tint("#17151D"),Opacity=.85,Padding=new Thickness(6,3,6,3),Margin=new Thickness(1),
        HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,IsHitTestVisible=false,Visibility=Visibility.Collapsed};
    private long PicturesSeen;

    private void InitializeViewportBar(){
        var View=this.NavigationPreview;
        foreach(var (Kind,Icon,Label) in CameraNames){
            this.CameraItems[Kind]=this.AddChoice(this.CameraKinds,Icon,Label,()=>{
                View.SetKind(Kind);
                this.ViewChosen();
            });
        }
        foreach(var (Shading,Icon,Label) in ShadingNames){
            this.ShadingItems[Shading]=this.AddChoice(this.ShadingMenu,Icon,Label,()=>{
                View.Shading=Shading;
                foreach(var Other in View.Followers){Other.Shading=Shading;}
                this.ViewChosen();
            });
        }
        foreach(var Speed in SpeedSteps){this.SpeedItems[Speed]=this.AddChoice(this.SpeedMenu,"speed",Speed+" 倍",()=>this.SetCameraSpeed(Speed));}
        this.SpeedMenu.Children.Add(new TextBlock{Text="右ドラッグの間にホイールを回しても変わります。",Margin=new Thickness(1),MaxWidth=UiScale.Size(236),
            TextWrapping=TextWrapping.Wrap,Foreground=Ui.Brush("UiSub")});
        foreach(var Percent in DetailSteps){
            this.DetailItems[Percent]=this.AddChoice(this.ResolutionChoices,"size",Percent+"%",()=>{
                View.Detail=Percent/100f;
                foreach(var Other in View.Followers){Other.Detail=View.Detail;}
                this.ShowViewButtons();
            });
        }
        this.AddFlag("sky","空",()=>View.ShowsSky,On=>EachView(Item=>Item.ShowsSky=On));
        this.AddFlag("bulb","影",()=>View.ShowsShadows,On=>EachView(Item=>Item.ShowsShadows=On));
        this.AddFlag("target","選んだ物の枠",()=>View.ShowsOutline,On=>EachView(Item=>Item.ShowsOutline=On));
        this.AddFlag("move","移動・回転・拡縮のつまみ",()=>this.ShowsGizmo,On=>{
            this.ShowsGizmo=On;
            this.DrawGizmo();
        });
        foreach(var (Count,Icon,Label) in new[]{(1,"maximize","1 画面"),(2,"panel","2 画面（左右）"),(4,"quad","4 画面")}){
            this.LayoutItems[Count]=this.AddChoice(this.LayoutMenu,Icon,Label,()=>this.SetViewCount(Count));
        }
        View.Speed=StudioSettings.CameraSpeed;
        View.SpeedTurned+=Step=>{
            var At=0;
            for(var Index=1;Index<SpeedSteps.Length;Index++){
                if(MathF.Abs(SpeedSteps[Index]-View.Speed)<MathF.Abs(SpeedSteps[At]-View.Speed)){At=Index;}
            }
            this.SetCameraSpeed(SpeedSteps[Math.Clamp(At+Step,0,SpeedSteps.Length-1)]);
            this.Status.Text="カメラの速さ "+View.Speed+" 倍";
        };
        this.FieldOfView.ValueChanged+=(_,Args)=>{
            this.FieldOfViewText.Text=Args.NewValue+"°";
            View.SetFov(Args.NewValue==UsualFov?ViewLens.Usual.FovY*180/MathF.PI:(float)Args.NewValue);
        };
        this.FieldOfViewText.Text=this.FieldOfView.Value+"°";
        this.StatsArea.Child=this.StatsText;
        this.ViewportArea.Children.Add(this.StatsArea);
        this.ViewportDock.SizeChanged+=(_,_)=>this.ShowViewButtons();
        this.ShowViewButtons();

        void EachView(Action<CubeViewport> Change){
            Change(View);
            foreach(var Other in View.Followers){Change(Other);}
        }
    }

    private CheckBox AddChoice(StackPanel Menu,string Icon,string Label,Action Choose){
        var Item=new CheckBox();
        Ui.SetIcon(Item,Icon);
        Ui.SetLabel(Item,Label);
        Item.Click+=(_,_)=>{
            Choose();
            this.ShowViewButtons();
            this.CloseMenus();
        };
        Menu.Children.Add(Item);
        return Item;
    }
    private void AddFlag(string Icon,string Label,Func<bool> Shown,Action<bool> Set){
        var Item=new CheckBox();
        Ui.SetIcon(Item,Icon);
        Ui.SetLabel(Item,Label);
        Item.Click+=(_,_)=>{
            Set(Item.IsChecked==true);
            this.ViewChosen();
        };
        this.ShowFlags.Children.Add(Item);
        this.FlagItems.Add((Item,Shown,Set));
    }

    /// <summary>いまの設定を、ボタンの文字とメニューの印に出す。幅が狭いときは、アイコンだけにする。もっと狭いときは、見え方の操作を 2 段目へ移す。</summary>
    private void ShowViewButtons(){
        var View=this.NavigationPreview;
        var Wide=this.ViewportDock.ActualWidth<=0||this.ViewportDock.ActualWidth>=UiScale.Size(820);
        var Narrow=this.ViewportDock.ActualWidth>0&&this.ViewportDock.ActualWidth<UiScale.Size(480);
        this.PlaceViewTools(Narrow);
        var Camera=CameraNames.First(Item=>Item.Kind==View.Kind);
        var Shading=ShadingNames.First(Item=>Item.Shading==View.Shading);
        Show(this.CameraButton,Camera.Icon,Camera.Label,Wide,"カメラの種類："+Camera.Label);
        Show(this.ShadingButton,Shading.Icon,Shading.Label,Wide,"見え方："+Shading.Label);
        Show(this.SpeedButton,"speed",View.Speed.ToString("0.##"),!Narrow,"カメラの速さ："+View.Speed+" 倍");
        foreach(var (Kind,Item) in this.CameraItems){Item.IsChecked=Kind==View.Kind;}
        foreach(var (Mode,Item) in this.ShadingItems){Item.IsChecked=Mode==View.Shading;}
        foreach(var (Speed,Item) in this.SpeedItems){Item.IsChecked=Speed==View.Speed;}
        foreach(var (Percent,Item) in this.DetailItems){Item.IsChecked=Percent==(int)MathF.Round(View.Detail*100);}
        foreach(var (Count,Item) in this.LayoutItems){Item.IsChecked=Count==this.ViewCount;}
        foreach(var (Item,Shown,_) in this.FlagItems){Item.IsChecked=Shown();}
        this.FieldOfView.IsEnabled=View.Kind==ViewKind.Perspective;
        var Large=this.ViewCount>1?false:this.Docks.IsAlone||this.LastViewCount>1;
        Ui.SetIcon(this.MaximizeViewButton,Large?"restore":"maximize");
        ToolTipService.SetToolTip(this.MaximizeViewButton,Large?"元の並びに戻す":"ビューポートを最大化");

        static void Show(Button Target,string Icon,string Label,bool Wide,string Name){
            Ui.SetIcon(Target,Icon);
            Ui.SetLabel(Target,Wide?Label:null);
            AutomationProperties.SetName(Target,Name);
        }
    }
    private bool ViewToolsBelow;
    private void PlaceViewTools(bool Below){
        if(this.ViewToolsBelow==Below){return;}
        this.ViewToolsBelow=Below;
        string? Note="▾";
        if(Below){
            Note=null;
            Grid.SetRow(this.ViewToolsArea,1);
            Grid.SetColumn(this.ViewToolsArea,0);
            Grid.SetColumnSpan(this.ViewToolsArea,2);
        }else{
            Grid.SetRow(this.ViewToolsArea,0);
            Grid.SetColumn(this.ViewToolsArea,1);
            Grid.SetColumnSpan(this.ViewToolsArea,1);
        }
        foreach(var Item in new[]{this.CameraButton,this.SpeedButton,this.ShadingButton,this.ShowButton,this.ScalabilityButton,this.ViewMoreButton}){Ui.SetNote(Item,Note);}
    }
    /// <summary>ゲームと同じ表示では出せない見え方を選んでいる理由。なければ空。</summary>
    private string LightViewReason(){
        var View=this.NavigationPreview;
        if(View.Kind!=ViewKind.Perspective){return "パースペクティブ以外のカメラでは、軽い表示にします。";}
        if(View.Shading!=ViewShading.Lit){return "このビューモードでは、軽い表示にします。";}
        if(!View.ShowsSky||!View.ShowsShadows){return "空か影を消している間は、軽い表示にします。";}
        if(this.HiddenIds.Count>0){return "隠した物がある間は、軽い表示にします。";}
        return this.LookNotice();
    }
    private void ViewChosen(){
        this.ShowViewButtons();
        this.ShowViewState();
        this.NavigationPreview.Invalidate();
    }
    private void SetCameraSpeed(float Speed){
        this.NavigationPreview.Speed=Speed;
        foreach(var Other in this.NavigationPreview.Followers){Other.Speed=Speed;}
        this.SaveView(()=>StudioSettings.CameraSpeed=Speed);
        this.ShowViewButtons();
    }

    // ---- メニューを開く ----

    private void OpenCameraMenu(object Sender,RoutedEventArgs Args)=>this.ShowMenu(this.CameraMenu,this.CameraButton);
    private void OpenSpeedMenu(object Sender,RoutedEventArgs Args)=>this.ShowMenu(this.SpeedMenu,this.SpeedButton);
    private void OpenShadingMenu(object Sender,RoutedEventArgs Args)=>this.ShowMenu(this.ShadingMenu,this.ShadingButton);
    private void OpenShowMenu(object Sender,RoutedEventArgs Args)=>this.ShowMenu(this.ShowMenuPanel,this.ShowButton);
    private void OpenScalabilityMenu(object Sender,RoutedEventArgs Args)=>this.ShowMenu(this.ScalabilityMenu,this.ScalabilityButton);
    private void OpenLayoutMenu(object Sender,RoutedEventArgs Args)=>this.ShowMenu(this.LayoutMenu,this.LayoutButton);
    private void OpenViewMenu(object Sender,RoutedEventArgs Args){
        this.HintToggle.IsChecked=this.ViewportHintArea.Visibility==Visibility.Visible;
        this.ShowMenu(this.ViewMenu,this.ViewMoreButton);
    }

    // ---- メニューの操作 ----

    private void FocusFromMenu(object Sender,RoutedEventArgs Args)=>this.FocusSelectedNode();
    private void ResetCamera(object Sender,RoutedEventArgs Args){
        this.FieldOfView.Value=UsualFov;
        this.NavigationPreview.FrameScene();
    }
    private void ResetShowFlags(object Sender,RoutedEventArgs Args){
        foreach(var (_,_,Set) in this.FlagItems){Set(true);}
        this.ShowAllNodes();
        this.ViewChosen();
    }
    private void ToggleHint(object Sender,RoutedEventArgs Args)=>
        this.ViewportHintArea.Visibility=this.HintToggle.IsChecked==true?Visibility.Visible:Visibility.Collapsed;
    private void UndoFromMenu(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.UndoSceneEdit());
    private void RedoFromMenu(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.RedoSceneEdit());
    private void RenameFromMenu(object Sender,RoutedEventArgs Args){
        if(this.ActiveNodeId==null){
            this.Status.Text="名前を変える物をアウトライナーか 3D 画面で選んでください。";
            return;
        }
        this.ShowPane(OutlinerPane);
        this.RenameNode(InDetail:false);
    }

    // ---- 速さの表示 ----

    private void ToggleViewStats(object Sender,RoutedEventArgs Args){
        var On=this.ViewStatsToggle.IsChecked==true;
        this.StatsArea.Visibility=On?Visibility.Visible:Visibility.Collapsed;
        if(!On){
            this.StatsTimer?.Stop();
            return;
        }
        if(this.StatsTimer==null){
            this.StatsTimer=new(){Interval=TimeSpan.FromSeconds(1)};
            this.StatsTimer.Tick+=(_,_)=>this.ShowStats();
        }
        this.NavigationPreview.TakeStats();
        this.PicturesSeen=this.RunningView?.Pictures??0;
        this.StatsText.Text="測っています…";
        this.StatsTimer.Start();
    }
    /// <summary>この 1 秒の結果を書く。3D 画面は、変わったときだけ描くので、止まっている間は 0 枚になる。</summary>
    private void ShowStats(){
        if(!this.ViewportVisible){return;}
        var (Frames,Milliseconds,Width,Height)=this.NavigationPreview.TakeStats();
        var Text=Frames==0?"変化がないので、描いていません":$"画面 {Frames} 枚/秒 · 準備 {Milliseconds:0.0} ms";
        if(this.NavigationPreview.ShowsPicture&&this.RunningView is {} View){
            Text+=$"\nゲームの絵 {Math.Max(0,View.Pictures-this.PicturesSeen)} 枚/秒";
            this.PicturesSeen=View.Pictures;
        }
        Text+=$"\n{Width} × {Height} 画素";
        if(this.SceneGeometry is {} Scene){Text+=$" · 物 {Scene.Instances.Length} · 三角形 {Scene.TriangleCount:N0}";}
        this.StatsText.Text=Text;
    }

    // ---- 画面の並び ----

    private int ViewCount=1,LastViewCount=1;
    private readonly List<(CubeViewport View,Grid Cell)> ExtraViews=[];

    /// <summary>1 画面だけを広げる、元の並びに戻す。</summary>
    private void ToggleViewportSize(object Sender,RoutedEventArgs Args){
        if(this.ViewCount>1){
            var Before=this.ViewCount;
            this.SetViewCount(1);
            this.LastViewCount=Before;
        }else if(this.LastViewCount>1){this.SetViewCount(this.LastViewCount);}
        else{this.Docks.ToggleAlone(ViewportPane);}
        this.ShowViewButtons();
    }
    /// <summary>左上は編集する画面のまま、上・前・左から見た画面を足す。足した画面でも、物を選べる。</summary>
    private void SetViewCount(int Count){
        this.LastViewCount=1;
        if(Count==this.ViewCount){return;}
        this.ViewCount=Count;
        while(this.ExtraViews.Count>0){this.RemoveView();}
        this.ViewportCells.ColumnDefinitions.Clear();
        this.ViewportCells.RowDefinitions.Clear();
        for(var Index=0;Index<Math.Min(Count,2);Index++){this.ViewportCells.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});}
        for(var Index=0;Index<(Count+1)/2;Index++){this.ViewportCells.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});}
        var Kinds=new[]{ViewKind.Top,ViewKind.Front,ViewKind.Left};
        for(var Index=1;Index<Count;Index++){this.AddView(Kinds[Index-1],Index%2,Index/2);}
        this.ShowViewButtons();
    }
    private void AddView(ViewKind Kind,int Column,int Row){
        var Main=this.NavigationPreview;
        var Added=new CubeViewport{Animate=false};
        Added.SetKind(Kind);
        (Added.Shading,Added.Detail,Added.Speed)=(Main.Shading,Main.Detail,Main.Speed);
        (Added.ShowsSky,Added.ShowsShadows,Added.ShowsOutline)=(Main.ShowsSky,Main.ShowsShadows,Main.ShowsOutline);
        Added.ShowScene(this.SceneGeometry,true);
        Added.HideNodes(this.HiddenIndexes());
        if(this.SceneGeometry is {} Scene&&this.ActiveNodeId is {} Id){Added.HighlightNode(Array.IndexOf(Scene.Nodes,Id));}
        var Name=CameraNames.First(Item=>Item.Kind==Kind);
        AutomationProperties.SetName(Added.InputHost,"シーンビューポート（"+Name.Label+"）");
        Added.InputHost.PointerPressed+=(_,Args)=>this.PickInView(Added,Args);
        var Label=new Border{Background=Ui.Tint("#17151D"),Opacity=.85,Padding=new Thickness(6,3,6,3),Margin=new Thickness(1),IsHitTestVisible=false,
            HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,Child=new TextBlock{Text=Name.Label,Foreground=Ui.Tint("#D8D2E8")}};
        var Cell=new Grid{Background=Ui.Brush("UiPanel")};
        Cell.Children.Add(Label);
        Grid.SetColumn(Cell,Column);
        Grid.SetRow(Cell,Row);
        this.ViewportCells.Children.Add(Cell);
        this.ExtraViews.Add((Added,Cell));
        Main.Followers.Add(Added);
        this.SyncExtraViews(this.ViewportVisible);
    }
    private void RemoveView(){
        var (View,Cell)=this.ExtraViews[^1];
        this.ExtraViews.RemoveAt(this.ExtraViews.Count-1);
        this.NavigationPreview.Followers.Remove(View);
        Cell.Children.Clear();
        this.ViewportCells.Children.Remove(Cell);
    }
    /// <summary>足した画面も、見えている間だけ置いて描く。</summary>
    private void SyncExtraViews(bool Shown){
        foreach(var (View,Cell) in this.ExtraViews){
            var Placed=Cell.Children.Contains(View.InputHost);
            if(Shown&&!Placed){
                Cell.Children.Insert(0,View.InputHost);
                DockWindow.Settle(View.InputHost,Cell.XamlRoot);
            }
            if(!Shown&&Placed){Cell.Children.Remove(View.InputHost);}
        }
    }
    private void PickInView(CubeViewport View,PointerRoutedEventArgs Args){
        var Point=Args.GetCurrentPoint(View);
        if(!Point.Properties.IsLeftButtonPressed){return;}
        if(View.PickNode(Point.Position) is {} Id){this.SelectNode(Id);}
        else{this.ClearSelection();}
        View.InputHost.Focus(FocusState.Pointer);
    }
}
