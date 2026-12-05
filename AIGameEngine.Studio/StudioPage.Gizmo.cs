using System.Numerics;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using AIGameEngine.Authoring;
using AIGameEngine.Editor;
using AIGameEngine.Contracts;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using DrawingPoint=System.Drawing.Point;
using DrawingSize=System.Drawing.Size;
namespace AIGameEngine.Studio;
public sealed partial class StudioPage{
    private string GizmoMode="Position";
    private SceneGizmo?DragGizmo;
    private Microsoft.UI.Xaml.Input.Pointer?GizmoPointer;
    private int DragFirst,DragEnd;
    private DrawingPoint?PendingGizmoPoint;
    private bool PendingGizmoShift,FirstGizmoInput;
    private long PendingGizmoInputTick;
    private Vector3 PreviousDragDelta,CameraDragDelta;
    private SceneGizmo?ViewGizmo;
    private Document?GizmoDocument;
    private DrawingPoint?LastViewportPointer;
    private bool SolarShortcut;
    private void AddSunAndSky(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Scene=this.SceneForEdit();
        var(Text,Id)=SceneEditing.AddSunAndSky(Scene,this.ActiveNodeId);
        if(Text!=Scene.Text){this.ShowSceneEdit(Scene,Text,Id);}else if(this.Nodes.Items.OfType<Grid>().FirstOrDefault(Row=>Row.Tag is SceneEntry Node&&Node.Id==Id)is{}Row){
            this.Nodes.SelectedItem=Row;
        }
    });
    private bool BeginSolarShortcut(){
        if(this.SolarShortcut){return true;}
        if(this.DragGizmo!=null||this.LastViewportPointer is not{}Point
            ||this.CreateGizmo(this.ViewportDocument)is not{}Gizmo||!Gizmo.BeginSolarShortcut(Point)){return false;}
        this.DragGizmo=Gizmo;
        this.SolarShortcut=true;
        this.DragFirst=this.DragEnd=0;
        this.PreviousDragDelta=this.CameraDragDelta=Vector3.Zero;
        this.FirstGizmoInput=false;
        CompositionTarget.Rendering+=this.RenderGizmoDrag;
        return true;
    }
    private void FinishSolarShortcut(){
        if(!this.SolarShortcut||this.DragGizmo is not{}Gizmo){return;}
        this.RenderGizmoDrag(null,this);
        this.StopGizmoFrames();
        this.DragGizmo=null;
        this.SolarShortcut=false;
        this.CompleteGizmoEdit(this,Gizmo,this.LastViewportPointer.GetValueOrDefault());
    }
    private void SetGizmoMode(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Button=(ToggleButton)Sender;
        this.SetGizmoMode((string)Button.Tag,Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(Button));
    });
    private void SetGizmoMode(string Mode,string Label){
        this.CancelGizmoDrag();
        this.GizmoMode=Mode;
        this.MoveTool.IsChecked=Mode=="Position";
        this.RotateTool.IsChecked=Mode=="Rotation";
        this.ScaleTool.IsChecked=Mode=="Scale";
        this.Status.Text=Label+" · 軸をドラッグ";
        this.DrawGizmo();
    }
    private SceneGizmo?CreateGizmo(Document?Document){
        if(Document==null||this.ActiveNodeId==null||this.NavigationPreview.ActualWidth<=0||this.NavigationPreview.ActualHeight<=0){return null;}
        var(Eye,Rotation)=this.NavigationPreview.ViewPose;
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
            this.ViewGizmo.LocalSpace=this.GizmoLocalSpace.IsChecked==true;
            if(this.GizmoSnap.IsChecked==true&&this.GizmoSnapStep.SelectedItem is ComboBoxItem Item){
                this.ViewGizmo.RotationSnapDegrees=float.Parse((string)Item.Tag,System.Globalization.CultureInfo.InvariantCulture);
            }else{
                this.ViewGizmo.RotationSnapDegrees=0;
            }
            this.ViewGizmo.Select(this.ActiveNodeId);
        }
        return this.ViewGizmo;
    }
    private void DrawGizmo(){
        this.DrawPhysicsOverlay();
        SceneGizmo?Gizmo;
        if(this.SceneGeometry==null||this.NavigationPreview.IsWebGpuInitialized!=true){
            Gizmo=null;
        }else{
            Gizmo=this.CreateGizmo(this.ViewportDocument);
        }
        SceneGizmoOverlay.Draw(this.GizmoCanvas,Gizmo);
        this.FrameSelectionButton.IsEnabled=Gizmo?.SelectedPosition!=null;
        this.SelectionTools.Visibility=VisibleWhen(this.SceneGeometry!=null);
    }
    private void FrameSelection(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.ViewGizmo?.SelectedPosition is not{}Position||this.SceneGeometry is not{}Scene){return;}
        var Radius=Math.Clamp(Scene.Radius*.12f,.75f,8);
        this.NavigationPreview.FrameScene(Position,Radius);
    });
    private void FrameScene(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.SceneGeometry is{Vertices.Length:>0}Scene){this.NavigationPreview.FrameScene(Scene.Center,Scene.Radius);}
    });
    private bool BeginGizmoDrag(PointerRoutedEventArgs Args,Point Position){
        try{
            var Gizmo=this.CreateGizmo(this.ViewportDocument);
            if(Gizmo==null||this.ViewportDocument is not{}Scene||this.SceneGeometry is not{}Geometry
                ||Gizmo.Selection is not{}Id
                ||!Gizmo.TryBeginAxis(new DrawingPoint((int)Position.X,(int)Position.Y))){return false;}
            if(!this.NavigationPreview.InputHost.CapturePointer(Args.Pointer)){Gizmo.CancelDrag();return false;}
            this.GizmoPointer=Args.Pointer;
            this.DragGizmo=Gizmo;
            this.PreviousDragDelta=this.CameraDragDelta=Vector3.Zero;
            this.FirstGizmoInput=true;
            CompositionTarget.Rendering+=this.RenderGizmoDrag;
            (this.DragFirst,this.DragEnd)=Gizmo.NodeRange(Scene,Geometry.Nodes);
            this.DrawGizmo();
            Args.Handled=true;
            return true;
        }catch(Exception Error){this.ShowError(Error);return false;}
    }
    private void MoveGizmoDrag(object Sender,PointerRoutedEventArgs Args){
        var Point=Args.GetCurrentPoint(this.NavigationPreview.InputHost).Position;
        var Position=new DrawingPoint((int)Point.X,(int)Point.Y);
        this.LastViewportPointer=Position;
        if(this.DragGizmo==null){
            if(this.ViewGizmo is{}View&&(View.UpdateLightHover(Position)|View.UpdateTransformHover(Position))){this.DrawGizmo();}
            return;
        }
        if(!this.SolarShortcut&&Args.Pointer.PointerId!=this.GizmoPointer?.PointerId){return;}
        this.PendingGizmoInputTick=GizmoTiming.Log.Input();
        this.PendingGizmoPoint=Position;
        this.PendingGizmoShift=(Args.KeyModifiers&VirtualKeyModifiers.Shift)!=0;
        if(this.FirstGizmoInput){
            this.FirstGizmoInput=false;
            var Drag=this.GizmoPointer;
            this.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.High,()=>{
                if(ReferenceEquals(this.GizmoPointer,Drag)){this.RenderGizmoDrag(null,this);}
            });
        }
        Args.Handled=true;
    }
    private void GizmoSettingsChanged(object Sender,RoutedEventArgs Args){
        if(this.GizmoCanvas==null){return;}
        this.CancelGizmoDrag();
        this.DrawGizmo();
    }
    private void RenderGizmoDrag(object?Sender,object Args){
        if(this.PendingGizmoPoint is not{}Point||this.DragGizmo is not{}Gizmo){return;}
        this.PendingGizmoPoint=null;
        GizmoTiming.Log.Mark("frame",this.PendingGizmoInputTick);
        var Preview=Gizmo.PointerMove(Point);
        this.NavigationPreview.PreviewSun(Gizmo.SunPreview?.TowardSun());
        GizmoTiming.Log.Mark("transform",this.PendingGizmoInputTick);
        Vector3 Delta;
        if(Gizmo.Mode=="Position"){
            Delta=Preview.Translation;
        }else{
            Delta=Vector3.Zero;
        }
        if(this.PendingGizmoShift){
            var Step=Delta-this.PreviousDragDelta;
            this.CameraDragDelta+=Step;
            this.NavigationPreview.TranslateCamera(Step);
            Gizmo.DisplayOffset=-this.CameraDragDelta;
        }
        this.PreviousDragDelta=Delta;
        this.NavigationPreview.PreviewTransform(this.DragFirst,this.DragEnd,Preview,this.PendingGizmoInputTick);
        SceneGizmoOverlay.Draw(this.GizmoCanvas,Gizmo);
        GizmoTiming.Log.Mark("overlay",this.PendingGizmoInputTick);
    }
    private void StopGizmoFrames(){
        CompositionTarget.Rendering-=this.RenderGizmoDrag;
        this.PendingGizmoPoint=null;
    }
    private bool CancelGizmoDrag(){
        if(this.DragGizmo is not{}Gizmo){return false;}
        this.DragGizmo=null;
        this.SolarShortcut=false;
        var Pointer=this.GizmoPointer;
        this.GizmoPointer=null;
        this.StopGizmoFrames();
        this.NavigationPreview.TranslateCamera(-this.CameraDragDelta);
        Gizmo.CancelDrag();
        this.NavigationPreview.PreviewSun(null);
        this.NavigationPreview.PreviewTransform(0,0,System.Numerics.Matrix4x4.Identity);
        if(Pointer!=null){this.NavigationPreview.InputHost.ReleasePointerCapture(Pointer);}
        this.DrawGizmo();
        return true;
    }
    private void EndGizmoDrag(object Sender,PointerRoutedEventArgs Args){
        if(this.DragGizmo is not{}Gizmo||Args.Pointer.PointerId!=this.GizmoPointer?.PointerId){return;}
        var Point=Args.GetCurrentPoint(this.NavigationPreview.InputHost).Position;
        this.PendingGizmoInputTick=GizmoTiming.Log.Input();
        this.PendingGizmoPoint=new((int)Point.X,(int)Point.Y);
        this.PendingGizmoShift=(Args.KeyModifiers&VirtualKeyModifiers.Shift)!=0;
        this.RenderGizmoDrag(null,Args);
        this.StopGizmoFrames();
        this.DragGizmo=null;
        this.GizmoPointer=null;
        this.NavigationPreview.InputHost.ReleasePointerCapture(Args.Pointer);
        Args.Handled=true;
        this.CompleteGizmoEdit(Sender,Gizmo,new DrawingPoint((int)Point.X,(int)Point.Y));
    }
    private void CompleteGizmoEdit(object Sender,SceneGizmo Gizmo,DrawingPoint Point){
        var Committed=false;
        this.Command(Sender,()=>{
            if(Gizmo.PointerUp(Point)is not{}Edit){return;}
            var Scene=this.SceneForEdit();
            this.ShowSceneEdit(Scene,SceneGizmo.ApplyEdit(Scene,Edit.Id,Edit.Member,Edit.Value),Edit.Id);
            Committed=true;
        });
        if(!Committed){
            this.NavigationPreview.PreviewSun(null);
            this.NavigationPreview.PreviewTransform(0,0,System.Numerics.Matrix4x4.Identity);
            this.DrawGizmo();
        }
    }
}
