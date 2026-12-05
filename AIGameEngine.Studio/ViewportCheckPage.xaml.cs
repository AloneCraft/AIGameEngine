using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using AIGameEngine.Authoring;
namespace AIGameEngine.Studio;
public sealed partial class ViewportCheckPage:Page{
    private readonly CubeViewport Viewport;
    private ScenePreviewGeometry?WorkspaceGeometry;
    private Document?WorkspaceScene;
    private bool LastWebGpuInitializationFailed;
    internal event Action<Document,string?,Vector3>?WorkspaceNodePicked;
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
    private Action?OpenWorkspaceViewport;
    private Action<string>?WorkspaceViewportStatus;
    internal void AttachWorkspace(UIElement Pane,Action<UIElement,UIElement,Action<bool>,Action>AttachViewport,
        Action OpenViewport,Action<string>SetStatus){
        this.OpenWorkspaceViewport=OpenViewport;
        this.WorkspaceViewportStatus=SetStatus;
        this.ProbeLayout.Padding=new Thickness(0);
        this.ProbeLayout.RowSpacing=0;
        this.ProbeLayout.Children.Remove(this.ViewportHost);
        this.ProbeTools.Children.Remove(this.WorkspaceTransformTools);
        this.ProbeTitle.Visibility=Visibility.Collapsed;
        this.ProbeTools.Visibility=Visibility.Collapsed;
        this.ViewportStatus.Visibility=Visibility.Collapsed;
        this.WorkspaceHost.Content=Pane;
        Grid.SetRow(this.WorkspaceHost,0);
        Grid.SetRowSpan(this.WorkspaceHost,4);
        this.WorkspaceHost.Visibility=Visibility.Visible;
        AttachViewport(this.ViewportHost,this.WorkspaceTransformTools,Visible=>this.ViewportTab.IsChecked=Visible,this.FrameWorkspace);
        this.ShowStatus();
    }
    private void FrameWorkspace(){
        if(this.WorkspaceGeometry is{Vertices.Length:>0}Geometry){
            this.Viewport.FrameScene(Geometry.Center,Geometry.Radius);
        }
    }
    internal void ShowWorkspaceScene(Document Doc,ScenePreviewGeometry Geometry,int SelectedIndex,bool OpenViewport){
        var Reframe=this.WorkspaceScene?.Path!=Doc.Path;
        this.WorkspaceGeometry=Geometry;
        this.WorkspaceScene=Doc;
        this.CurrentWorkspaceGizmo=null;
        if(SelectedIndex>=0){
            this.WorkspaceSelection=Geometry.Nodes[SelectedIndex];
        }else{
            this.WorkspaceSelection=null;
        }
        this.WorkspaceGizmoMessage=null;
        this.Viewport.ShowScene(Geometry.Vertices,Geometry.Center,Geometry.Radius,Reframe,Geometry);
        this.Viewport.HighlightNode(SelectedIndex);
        if(OpenViewport){
            if(this.OpenWorkspaceViewport is{}Open){Open();}else{this.ViewportTab.IsChecked=true;}
        }
        this.DrawWorkspaceGizmo();
        this.ShowStatus();
    }
    internal void PickWorkspaceNode(double X,double Y){
        if(this.WorkspaceGeometry is not{}Geometry||this.WorkspaceScene is not{}Scene){return;}
        var Origin=this.ViewportHost.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point());
        var Ray=this.Viewport.PointerRay(new Windows.Foundation.Point(X-Origin.X,Y-Origin.Y));
        var Hit=Geometry.PickHit(Ray.Origin,Ray.Direction,Ray.Near,Ray.Far);
        this.SelectWorkspaceNode(Hit?.Id);
        Vector3 当たった位置=default;
        if(Hit is{}Found){
            当たった位置=Ray.Origin+Found.Distance*Ray.Direction;
        }
        this.WorkspaceNodePicked?.Invoke(Scene,Hit?.Id,当たった位置);
    }
    internal void SelectWorkspaceNode(string?Id){
        if(this.WorkspaceGeometry is not{}Geometry||Id==this.WorkspaceSelection){return;}
        this.WorkspaceSelection=Id;
        this.Viewport.HighlightNode(Array.IndexOf(Geometry.Nodes,Id));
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
        if(Initialized is{}Known){this.LastWebGpuInitializationFailed=!Known;}
        string Summary;
        if(this.WorkspaceGeometry is{}Geometry){
            Summary=$"{this.WorkspaceScene?.Path} · {Geometry.Vertices.Length/ScenePreviewGeometry.VertexStride/3:N0} 三角形 · 未読み込みモデル {Geometry.MissingAssets}\n";
        }else{
            Summary="";
        }
        if(this.ViewportTab.IsChecked!=true){
            if(this.WorkspaceHost.Content==null){
                this.ViewportStatus.Text="3D ビューポートを閉じています";
            }else{
                this.ViewportStatus.Text="";
            }
        }else{
            this.ViewportStatus.Text=Initialized switch{
            true=>Summary+(this.WorkspaceGizmoMessage??"WASD で移動 · 右ドラッグ／タッチドラッグで視点 · タップで選択 · Q / E で昇降 · Shift で加速"),
            _ when this.LastWebGpuInitializationFailed=>"WebGPU 3D 描画を初期化できません。編集画面の表示には Skia を使用できます。",
            _=>"WebGPU を初期化しています…",
        };
        }
        this.WorkspaceViewportStatus?.Invoke(this.ViewportStatus.Text);
    }
    private void ToggleViewport(object Sender,RoutedEventArgs Args){
        if(this.ViewportTab.IsChecked==true){
            this.ViewportHost.Visibility=Visibility.Visible;
            if(this.ViewportSurface.Children.Count==0){this.ViewportSurface.Children.Add(this.Viewport.InputHost);}
            this.Viewport.InputHost.Focus(FocusState.Programmatic);
        }else{
            this.CancelWorkspaceDrag();
            this.ViewportSurface.Children.Clear();
            if(this.WorkspaceHost.Content!=null){
                this.ViewportHost.Visibility=Visibility.Collapsed;
            }
        }
        this.DrawWorkspaceGizmo();
        this.ShowStatus();
    }
}
