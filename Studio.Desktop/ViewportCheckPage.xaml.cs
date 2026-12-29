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

    private readonly AIGameEngine.Authoring.Dcc.DccMusicMap BrowserMusic=new(){Title="BrowserTimeline",Bpm=120,BeatsPerBar=4};
    private readonly AIGameEngine.Authoring.Dcc.DccSequenceAsset BrowserSequence=new(){
        SequenceId="browser-sequence",
        LengthTicks=180,
        ScalarTracks=[
            new(){TargetPath="Camera.Fov",Keys=[new(0,55.0),new(90,42.0),new(180,55.0)]},
            new(){TargetPath="Sun.Intensity",Keys=[new(0,1.0),new(180,1.25)]},
        ]
    };

    private void OpenTimelineTab(object Sender,RoutedEventArgs Args){
        this.TimelineTab.IsChecked=true;
        this.ViewportTab.IsChecked=false;
        this.WorkspaceHost.Visibility=Visibility.Collapsed;
        this.ViewportHost.Visibility=Visibility.Collapsed;
        this.TimelineHost.Visibility=Visibility.Visible;
        this.UpdateBrowserTimeline(this.BrowserTimelineSlider.Value);
        this.ShowStatus();
    }

    private void BrowserTimelineChanged(object Sender,Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs Args)=>
        this.UpdateBrowserTimeline(Args.NewValue);

    private void UpdateBrowserTimeline(double RawTick){
        var Tick=(long)Math.Round(Math.Clamp(RawTick,0,this.BrowserSequence.LengthTicks));
        var Beat=AIGameEngine.Authoring.Dcc.DccMusicClock.EvaluateAtTick(this.BrowserMusic,Tick);
        var Sample=AIGameEngine.Authoring.Dcc.DccUnifiedSequencer.EvaluateAtTick(this.BrowserSequence,Tick);
        var Fov=Sample.ScalarValues.TryGetValue("Camera.Fov",out var RawFov)?(float)RawFov:55f;
        var Sun=Sample.ScalarValues.TryGetValue("Sun.Intensity",out var RawSun)?(float)RawSun:1f;
        this.Viewport.ApplyTimelinePreview(Fov,Sun);
        this.BrowserTimelineBeat.Text=$"{Tick} tick · {Beat.Bar+1}小節 {Beat.Beat+1}拍 · {this.BrowserMusic.Bpm} BPM · FOV {Fov:0.#}° · 太陽 {Sun:0.00}x";
    }

    private void CheckBrowserMaterial(object Sender,RoutedEventArgs Args){
        var Recipe=new AIGameEngine.Authoring.Dcc.DccMaterialRecipe{
            Name="BrowserLayeredSurface",
            ToonSteps=3,
            Layers=[
                new("Base",new System.Numerics.Vector3(0.32f,0.34f,0.40f),0.35f,0.85f,System.Numerics.Vector3.Zero,AIGameEngine.Authoring.Dcc.DccMaskSource.Uniform,1f),
                new("Moss",new System.Numerics.Vector3(0.20f,0.52f,0.24f),0.85f,0.0f,System.Numerics.Vector3.Zero,AIGameEngine.Authoring.Dcc.DccMaskSource.UpNormal,0.55f),
            ]
        };
        var Compiled=AIGameEngine.Authoring.Dcc.DccMaterialCompiler.Compile(Recipe);
        this.BrowserDccOutput.Text=$"// StructureHash: {Compiled.StructureHash[..16]}\n{Compiled.Wgsl}";
        this.ViewportStatus.Text=$"材質 WGSL を生成しました · {Recipe.Name} ({Compiled.StructureHash[..12]})";
    }

    private void ToggleViewport(object Sender,RoutedEventArgs Args){
        if(this.ViewportTab.IsChecked==true){
            this.TimelineTab.IsChecked=false;
            this.TimelineHost.Visibility=Visibility.Collapsed;
            this.WorkspaceHost.Visibility=Visibility.Collapsed;
            this.ViewportHost.Visibility=Visibility.Visible;
            if(this.ViewportSurface.Children.Count==0){this.ViewportSurface.Children.Add(this.Viewport.InputHost);}
            this.Viewport.InputHost.Focus(FocusState.Programmatic);
        }else if(this.TimelineTab.IsChecked!=true){
            this.CancelWorkspaceDrag();
            this.ViewportSurface.Children.Clear();
            this.TimelineHost.Visibility=Visibility.Collapsed;
            if(this.WorkspaceHost.Content!=null){
                this.ViewportHost.Visibility=Visibility.Collapsed;
                this.WorkspaceHost.Visibility=Visibility.Visible;
            }
        }
        this.DrawWorkspaceGizmo();
        this.ShowStatus();
    }
}
