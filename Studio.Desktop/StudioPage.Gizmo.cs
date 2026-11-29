using AIGameEngine.Authoring;
using AIGameEngine.Editor;
using CSharpGameEngine.Contracts;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using DrawingPoint=System.Drawing.Point;
using DrawingSize=System.Drawing.Size;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage {
    private string GizmoMode="Position";
    private SceneGizmo? DragGizmo;
    private SceneGizmo? ViewGizmo;
    private Document? GizmoDocument;

    private void SetGizmoMode(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Button=(ToggleButton)Sender;
        this.SetGizmoMode((string)Button.Tag,(string)Button.Content);
    });

    private void SetGizmoMode(string Mode,string Label){
        this.GizmoMode=Mode;
        this.MoveTool.IsChecked=Mode=="Position";
        this.RotateTool.IsChecked=Mode=="Rotation";
        this.ScaleTool.IsChecked=Mode=="Scale";
        this.Status.Text=Label+" · 軸をドラッグ";
        this.DrawGizmo();
    }

    private SceneGizmo? CreateGizmo(Document? Document){
        if(Document==null||this.ActiveNodeId==null||this.NavigationPreview.ActualWidth<=0||this.NavigationPreview.ActualHeight<=0){return null;}
        var (Eye,Rotation)=this.NavigationPreview.ViewPose;
        var Camera=new RenderPreviewCamera{
            Position=[Eye.X,Eye.Y,Eye.Z],Rotation=[Rotation.X,Rotation.Y,Rotation.Z,Rotation.W],
            FovYRadians=2*MathF.Atan(.5f),NearZ=CubeViewport.NearClipDepth,FarZ=CubeViewport.FarClipDepth,
        };
        var Size=new DrawingSize((int)this.NavigationPreview.ActualWidth,(int)this.NavigationPreview.ActualHeight);
        if(this.ViewGizmo==null||this.GizmoDocument!=Document){
            this.ViewGizmo=new SceneGizmo(Document,Size,Camera,RelativeToRoot:true);
            this.GizmoDocument=Document;
        }
        if(this.ViewGizmo!=this.DragGizmo){
            this.ViewGizmo.SetView(Camera,Size);
            this.ViewGizmo.Mode=this.GizmoMode;
            this.ViewGizmo.Select(this.ActiveNodeId);
        }
        return this.ViewGizmo;
    }

    private void DrawGizmo(){
        this.DrawPhysicsOverlay();
        var Gizmo=this.SceneGeometry==null||this.NavigationPreview.IsWebGpuInitialized!=true?null:this.CreateGizmo(this.ViewportDocument);
        SceneGizmoOverlay.Draw(this.GizmoCanvas,Gizmo);
        this.FrameSelectionButton.IsEnabled=Gizmo?.SelectedPosition!=null;
        var Width=this.ViewportDock.ActualWidth;
        var Height=this.ViewportDock.ActualHeight;
        var Anchor=Gizmo?.ScreenAxis(0)?.A;
        var Show=Anchor is { } Origin&&Origin.X>=0&&Origin.X<=Width&&Origin.Y>=0&&Origin.Y<=Height;
        this.SelectionTools.Visibility=VisibleWhen(Show);
        if(!Show){return;}
        this.SelectionTools.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        var Size=this.SelectionTools.DesiredSize;
        var X=Math.Clamp(Anchor!.Value.X-Size.Width*.5,0,Math.Max(0,Width-Size.Width));
        var Y=Anchor.Value.Y-Size.Height-14;
        if(Y<4){Y=Anchor.Value.Y+14;}
        Canvas.SetLeft(this.SelectionTools,X);
        Canvas.SetTop(this.SelectionTools,Math.Clamp(Y,0,Math.Max(0,Height-Size.Height)));
    }

    private void FrameSelection(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.ViewGizmo?.SelectedPosition is not { } Position||this.SceneGeometry is not { } Scene){return;}
        var Radius=Math.Clamp(Scene.Radius*.12f,.75f,8);
        this.NavigationPreview.FrameScene(Position,Radius);
    });

    private void FrameScene(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.SceneGeometry is { Vertices.Length:>0 } Scene){this.NavigationPreview.FrameScene(Scene.Center,Scene.Radius);}
    });

    private bool BeginGizmoDrag(PointerRoutedEventArgs Args,Point Position){
        try{
            var Gizmo=this.CreateGizmo(this.ViewportDocument);
            if(Gizmo==null||!Gizmo.TryBeginAxis(new DrawingPoint((int)Position.X,(int)Position.Y))||
                !this.NavigationPreview.InputHost.CapturePointer(Args.Pointer)){return false;}
            this.DragGizmo=Gizmo;
            Args.Handled=true;
            return true;
        }catch(Exception Error){this.ShowError(Error);return false;}
    }

    private void EndGizmoDrag(object Sender,PointerRoutedEventArgs Args){
        if(this.DragGizmo is not { } Gizmo){return;}
        this.DragGizmo=null;
        this.NavigationPreview.InputHost.ReleasePointerCapture(Args.Pointer);
        Args.Handled=true;
        var Point=Args.GetCurrentPoint(this.NavigationPreview).Position;
        this.Command(Sender,()=>{
            if(Gizmo.PointerUp(new DrawingPoint((int)Point.X,(int)Point.Y)) is not { } Edit){return;}
            var Scene=this.SceneForEdit();
            this.ShowSceneEdit(Scene,SceneEditing.SetTransform(Scene,Edit.Id,Edit.Member,Edit.Value),Edit.Id);
        });
    }
}
