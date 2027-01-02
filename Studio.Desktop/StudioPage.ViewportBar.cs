using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// ビューポートのツールバー。カメラの種類、速さ、見え方、表示する物、細かさ、画面の並びを決める。
/// ここで変える設定は画面だけのもので、シーンには保存しない。
/// </summary>
public sealed partial class StudioPage{
    private static (ViewKind Kind,string Icon,string Label)[] CameraNames=>[
        (ViewKind.Perspective,"camera",T("パースペクティブ","Perspective","Perspectiva","透视","원근")),(ViewKind.Top,"down",T("上","Top","Arriba","顶","위")),(ViewKind.Bottom,"sdk",T("下","Bottom","Abajo","底","아래")),
        (ViewKind.Left,"forward",T("左","Left","Izquierda","左","왼쪽")),(ViewKind.Right,"back",T("右","Right","Derecha","右","오른쪽")),(ViewKind.Front,"person",T("前","Front","Frente","前","앞")),(ViewKind.Back,"user",T("後ろ","Back","Atrás","后","뒤")),
    ];
    private static (ViewShading Shading,string Icon,string Label)[] ShadingNames=>[
        (ViewShading.Lit,"lit",T("ライティングあり","Lit","Con iluminación","带光照","라이팅 적용")),(ViewShading.Unlit,"bulb",T("ライティングなし","Unlit","Sin iluminación","无光照","라이팅 없음")),(ViewShading.Wire,"wire",T("ワイヤーフレーム","Wireframe","Malla alámbrica","线框","와이어프레임")),
        (ViewShading.LightOnly,"light",T("ライティングのみ","Lighting only","Solo iluminación","仅光照","라이팅만")),(ViewShading.Normal,"move",T("ワールド法線","World normals","Normales del mundo","世界法线","월드 노멀")),(ViewShading.Depth,"layers",T("シーンの深度","Scene depth","Profundidad de escena","场景深度","씬 깊이")),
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
        foreach(var Speed in SpeedSteps){this.SpeedItems[Speed]=this.AddChoice(this.SpeedMenu,"speed",T($"{Speed} 倍",$"{Speed}×",$"{Speed}×",$"{Speed} 倍",$"{Speed}배"),()=>this.SetCameraSpeed(Speed));}
        this.SpeedMenu.Children.Add(new TextBlock{Text=T("右ドラッグの間にホイールを回しても変わります。","You can also turn the wheel while right-dragging.","También puedes girar la rueda mientras arrastras con el botón derecho.","右键拖动时滚动滚轮也可以改变。","우클릭 드래그 중에 휠을 돌려도 바뀝니다."),Margin=new Thickness(1),MaxWidth=UiScale.Size(236),
            TextWrapping=TextWrapping.Wrap,Foreground=Ui.Brush("UiSub")});
        foreach(var Percent in DetailSteps){
            this.DetailItems[Percent]=this.AddChoice(this.ResolutionChoices,"size",Percent+"%",()=>{
                View.Detail=Percent/100f;
                foreach(var Other in View.Followers){Other.Detail=View.Detail;}
                this.ShowViewButtons();
            });
        }
        this.AddFlag("sky",T("空","Sky","Cielo","天空","하늘"),()=>View.ShowsSky,On=>EachView(Item=>Item.ShowsSky=On));
        this.AddFlag("bulb",T("影","Shadows","Sombras","阴影","그림자"),()=>View.ShowsShadows,On=>EachView(Item=>Item.ShowsShadows=On));
        this.AddFlag("target",T("選んだ物の枠","Selection outline","Contorno de selección","所选对象轮廓","선택 항목 테두리"),()=>View.ShowsOutline,On=>EachView(Item=>Item.ShowsOutline=On));
        this.AddFlag("move",T("移動・回転・拡縮のつまみ","Move / rotate / scale gizmo","Manipulador de mover, rotar y escalar","移动·旋转·缩放控制柄","이동·회전·크기 조절 핸들"),()=>this.ShowsGizmo,On=>{
            this.ShowsGizmo=On;
            this.DrawGizmo();
        });
        foreach(var (Count,Icon,Label) in new[]{(1,"maximize",T("1 画面","1 view","1 vista","1 画面","1 화면")),(2,"panel",T("2 画面（左右）","2 views (side by side)","2 vistas (lado a lado)","2 画面（左右）","2 화면 (좌우)")),(4,"quad",T("4 画面","4 views","4 vistas","4 画面","4 화면"))}){
            this.LayoutItems[Count]=this.AddChoice(this.LayoutMenu,Icon,Label,()=>this.SetViewCount(Count));
        }
        View.Speed=StudioSettings.CameraSpeed;
        View.SpeedTurned+=Step=>{
            var At=0;
            for(var Index=1;Index<SpeedSteps.Length;Index++){
                if(MathF.Abs(SpeedSteps[Index]-View.Speed)<MathF.Abs(SpeedSteps[At]-View.Speed)){At=Index;}
            }
            this.SetCameraSpeed(SpeedSteps[Math.Clamp(At+Step,0,SpeedSteps.Length-1)]);
            this.Status.Text=T($"カメラの速さ {View.Speed} 倍",$"Camera speed {View.Speed}×",$"Velocidad de cámara {View.Speed}×",$"相机速度 {View.Speed} 倍",$"카메라 속도 {View.Speed}배");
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
        Show(this.CameraButton,Camera.Icon,Camera.Label,Wide,T($"カメラの種類：{Camera.Label}",$"Camera type: {Camera.Label}",$"Tipo de cámara: {Camera.Label}",$"相机类型：{Camera.Label}",$"카메라 종류: {Camera.Label}"));
        Show(this.ShadingButton,Shading.Icon,Shading.Label,Wide,T($"見え方：{Shading.Label}",$"View mode: {Shading.Label}",$"Modo de vista: {Shading.Label}",$"显示方式：{Shading.Label}",$"보기 방식: {Shading.Label}"));
        Show(this.SpeedButton,"speed",View.Speed.ToString("0.##"),!Narrow,T($"カメラの速さ：{View.Speed} 倍",$"Camera speed: {View.Speed}×",$"Velocidad de cámara: {View.Speed}×",$"相机速度：{View.Speed} 倍",$"카메라 속도: {View.Speed}배"));
        foreach(var (Kind,Item) in this.CameraItems){Item.IsChecked=Kind==View.Kind;}
        foreach(var (Mode,Item) in this.ShadingItems){Item.IsChecked=Mode==View.Shading;}
        foreach(var (Speed,Item) in this.SpeedItems){Item.IsChecked=Speed==View.Speed;}
        foreach(var (Percent,Item) in this.DetailItems){Item.IsChecked=Percent==(int)MathF.Round(View.Detail*100);}
        foreach(var (Count,Item) in this.LayoutItems){Item.IsChecked=Count==this.ViewCount;}
        foreach(var (Item,Shown,_) in this.FlagItems){Item.IsChecked=Shown();}
        this.FieldOfView.IsEnabled=View.Kind==ViewKind.Perspective;
        var Large=this.ViewCount>1?false:this.Docks.IsAlone||this.LastViewCount>1;
        Ui.SetIcon(this.MaximizeViewButton,Large?"restore":"maximize");
        ToolTipService.SetToolTip(this.MaximizeViewButton,Large?T("元の並びに戻す","Restore layout","Restaurar disposición","恢复原布局","원래 배치로"):T("ビューポートを最大化","Maximize viewport","Maximizar la vista","最大化视口","뷰포트 최대화"));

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
        if(View.Kind!=ViewKind.Perspective){return T("パースペクティブ以外のカメラでは、軽い表示にします。","Non-perspective cameras use the light view.","Las cámaras sin perspectiva usan la vista ligera.","透视以外的相机使用轻量显示。","원근 이외의 카메라는 가벼운 표시를 씁니다.");}
        if(View.Shading!=ViewShading.Lit){return T("このビューモードでは、軽い表示にします。","This view mode uses the light view.","Este modo de vista usa la vista ligera.","此视图模式使用轻量显示。","이 뷰 모드는 가벼운 표시를 씁니다.");}
        if(!View.ShowsSky||!View.ShowsShadows){return T("空か影を消している間は、軽い表示にします。","The light view is used while sky or shadows are hidden.","Se usa la vista ligera mientras el cielo o las sombras están ocultos.","关闭天空或阴影时使用轻量显示。","하늘이나 그림자를 끈 동안은 가벼운 표시를 씁니다.");}
        if(this.HiddenIds.Count>0){return T("隠した物がある間は、軽い表示にします。","The light view is used while objects are hidden.","Se usa la vista ligera mientras haya objetos ocultos.","有隐藏对象时使用轻量显示。","숨긴 오브젝트가 있는 동안은 가벼운 표시를 씁니다.");}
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
            this.Status.Text=T("名前を変える物をアウトライナーか 3D 画面で選んでください。","Select the object to rename in the Outliner or 3D view.","Selecciona en el esquema o la vista 3D el objeto a renombrar.","请在大纲或 3D 视图中选择要重命名的对象。","이름을 바꿀 오브젝트를 아웃라이너나 3D 화면에서 선택하세요.");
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
        this.StatsText.Text=T("測っています…","Measuring…","Midiendo…","测量中…","측정 중…");
        this.StatsTimer.Start();
    }
    /// <summary>この 1 秒の結果を書く。3D 画面は、変わったときだけ描くので、止まっている間は 0 枚になる。</summary>
    private void ShowStats(){
        if(!this.ViewportVisible){return;}
        var (Frames,Milliseconds,Width,Height)=this.NavigationPreview.TakeStats();
        var Text=Frames==0?T("変化がないので、描いていません","Not drawing: nothing changed","Sin cambios: no se dibuja","没有变化，未绘制","변화가 없어 그리지 않습니다"):T($"画面 {Frames} 枚/秒 · 準備 {Milliseconds:0.0} ms",$"Screen {Frames} fps · setup {Milliseconds:0.0} ms",$"Pantalla {Frames} fps · preparación {Milliseconds:0.0} ms",$"画面 {Frames} 帧/秒 · 准备 {Milliseconds:0.0} ms",$"화면 {Frames} fps · 준비 {Milliseconds:0.0} ms");
        if(this.NavigationPreview.ShowsPicture&&this.RunningView is {} View){
            Text+=T($"\nゲームの絵 {Math.Max(0,View.Pictures-this.PicturesSeen)} 枚/秒",$"\nGame image {Math.Max(0,View.Pictures-this.PicturesSeen)} fps",$"\nImagen del juego {Math.Max(0,View.Pictures-this.PicturesSeen)} fps",$"\n游戏画面 {Math.Max(0,View.Pictures-this.PicturesSeen)} 帧/秒",$"\n게임 화면 {Math.Max(0,View.Pictures-this.PicturesSeen)} fps");
            this.PicturesSeen=View.Pictures;
        }
        Text+=T($"\n{Width} × {Height} 画素",$"\n{Width} × {Height} pixels",$"\n{Width} × {Height} píxeles",$"\n{Width} × {Height} 像素",$"\n{Width} × {Height} 픽셀");
        if(this.SceneGeometry is {} Scene){Text+=T($" · 物 {Scene.Instances.Length} · 三角形 {Scene.TriangleCount:N0}",$" · objects {Scene.Instances.Length} · triangles {Scene.TriangleCount:N0}",$" · objetos {Scene.Instances.Length} · triángulos {Scene.TriangleCount:N0}",$" · 对象 {Scene.Instances.Length} · 三角形 {Scene.TriangleCount:N0}",$" · 오브젝트 {Scene.Instances.Length} · 삼각형 {Scene.TriangleCount:N0}");}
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
        AutomationProperties.SetName(Added.InputHost,T($"シーンビューポート（{Name.Label}）",$"Scene viewport ({Name.Label})",$"Vista de escena ({Name.Label})",$"场景视口（{Name.Label}）",$"씬 뷰포트 ({Name.Label})"));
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
