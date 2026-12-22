using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using AIGameEngine.Authoring;

namespace AIGameEngine.Studio;

public sealed partial class ViewportCheckPage:Page{
    private readonly CubeViewport Viewport;
    private ScenePreviewGeometry? WorkspaceGeometry;
    private Document? WorkspaceScene;
    private bool LastWebGpuInitializationFailed;
    internal event Action<string>? WorkspaceNodePicked;
    internal void ClearInput(){
        this.Viewport.ClearInput();
        this.CancelWorkspaceDrag();
    }
    internal void SetFlightKey(FlightKeys Key,bool Pressed){
        if(!this.DraggingWorkspaceAxis){this.Viewport.SetFlightKey(Key,Pressed);}
    }
    internal void TurnViewport(float X,float Y){
        if(!this.DraggingWorkspaceAxis){this.Viewport.Orbit(X*.006f,Y*.006f);}
    }
    internal void BeginPan(double X,double Y){
        var Origin=this.ViewportHost.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point());
        this.Viewport.BeginPan(new Windows.Foundation.Point(X-Origin.X,Y-Origin.Y));
    }
    internal void PanViewport(float X,float Y){
        if(!this.DraggingWorkspaceAxis){this.Viewport.Pan(X,Y);}
    }
    internal void AttachWorkspace(UIElement Pane){
        this.WorkspaceHost.Content=Pane;
        this.WorkspaceTab.Visibility=Visibility.Visible;
        this.WorkspaceTab.Click+=(_,_)=>this.ViewportTab.IsChecked=false;
    }
    internal void ShowWorkspaceScene(Document Doc,ScenePreviewGeometry Geometry,int SelectedIndex,bool OpenViewport){
        var Reframe=this.WorkspaceScene?.Path!=Doc.Path;
        this.WorkspaceGeometry=Geometry;
        this.WorkspaceScene=Doc;
        this.CurrentWorkspaceGizmo=null;
        this.WorkspaceSelection=SelectedIndex>=0?Geometry.Nodes[SelectedIndex]:null;
        this.WorkspaceGizmoMessage=null;
        this.Viewport.ShowScene(Geometry.Vertices,Geometry.Center,Geometry.Radius,Reframe,Geometry);
        this.Viewport.HighlightNode(SelectedIndex);
        if(OpenViewport){this.ViewportTab.IsChecked=true;}
        this.DrawWorkspaceGizmo();
        this.ShowStatus();
    }

    internal void PickWorkspaceNode(double X,double Y){
        if(this.WorkspaceGeometry is not { } Geometry){return;}
        var Origin=this.ViewportHost.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point());
        var Ray=this.Viewport.PointerRay(new Windows.Foundation.Point(X-Origin.X,Y-Origin.Y));
        var Selected=Geometry.Pick(Ray.Origin,Ray.Direction);
        this.WorkspaceSelection=Selected;
        this.Viewport.HighlightNode(Array.IndexOf(Geometry.Nodes,Selected));
        if(Selected!=null){this.WorkspaceNodePicked?.Invoke(Selected);}
        this.DrawWorkspaceGizmo();
    }
    internal bool ViewportOpen=>this.ViewportTab.IsChecked==true&&this.ViewportHost.IsLoaded;
    internal bool ContainsViewportPoint(double X,double Y){
        if(!this.ViewportOpen||this.TransformMode.IsDropDownOpen){return false;}
        var Origin=this.ViewportHost.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point());
        return X>=Origin.X&&X<Origin.X+this.ViewportHost.ActualWidth&&Y>=Origin.Y&&Y<Origin.Y+this.ViewportHost.ActualHeight;
    }

    public ViewportCheckPage(){
        this.InitializeComponent();
        this.Viewport=new CubeViewport{
            HorizontalAlignment=HorizontalAlignment.Stretch,
            VerticalAlignment=VerticalAlignment.Stretch,
            DrawMarks=this.DrawWorkspaceMarks,
        };
        AutomationProperties.SetName(this.Viewport.InputHost,"WebGPU 3D ビューポート");
        this.Viewport.RegisterPropertyChangedCallback(CubeViewport.IsWebGpuInitializedProperty,(_,_)=>{this.ShowStatus();this.DrawWorkspaceGizmo();});
        this.Viewport.ViewChanged+=this.DrawWorkspaceGizmo;
        this.ViewportHost.SizeChanged+=(_,_)=>this.DrawWorkspaceGizmo();
        this.ViewportSurface.Children.Add(this.Viewport.InputHost);
        this.ViewportTab.Checked+=this.ToggleViewport;
        this.ViewportTab.Unchecked+=this.ToggleViewport;
        this.ShowStatus();
    }

    private void ShowStatus(){
        var Initialized=this.Viewport.IsWebGpuInitialized;
        // Reattaching the canvas resets the property to null before the host reports a result.
        if(Initialized is { } Known){this.LastWebGpuInitializationFailed=!Known;}
        var Summary=this.WorkspaceGeometry is { } Geometry
            ?$"{this.WorkspaceScene?.Path} · {Geometry.Vertices.Length/ScenePreviewGeometry.VertexStride/3:N0} 三角形 · 未読み込みモデル {Geometry.MissingAssets}\n"
            :"";
        this.ViewportStatus.Text=this.ViewportTab.IsChecked!=true
            ?this.WorkspaceHost.Content==null?"3D ビューポートを閉じています":""
            :Initialized switch{
            true=>Summary+(this.WorkspaceGizmoMessage??"WASD で移動 · 右ドラッグで視点 · 中ドラッグで平行移動 · Q / E で昇降 · Shift で加速"),
            _ when this.LastWebGpuInitializationFailed=>"WebGPU 3D 描画を初期化できません。編集画面の表示には Skia を使用できます。",
            _=>"WebGPU を初期化しています…",
        };
    }

    private void ToggleViewport(object Sender,RoutedEventArgs Args){
        if(this.ViewportTab.IsChecked==true){
            this.WorkspaceHost.Visibility=Visibility.Collapsed;
            this.ViewportHost.Visibility=Visibility.Visible;
            this.ViewportSurface.Children.Add(this.Viewport.InputHost);
            this.Viewport.InputHost.Focus(FocusState.Programmatic);
        }else{
            this.CancelWorkspaceDrag();
            this.ViewportSurface.Children.Clear();
            if(this.WorkspaceHost.Content!=null){
                this.ViewportHost.Visibility=Visibility.Collapsed;
                this.WorkspaceHost.Visibility=Visibility.Visible;
            }
        }
        this.DrawWorkspaceGizmo();
        this.ShowStatus();
    }
}
