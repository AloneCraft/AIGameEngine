using System.Text.Json;
using System.Numerics;
using Microsoft.UI.Xaml.Media;
using AIGameEngine.Authoring;
using AIGameEngine.Editor;
using AIGameEngine.Contracts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using DrawingPoint=System.Drawing.Point;
using DrawingSize=System.Drawing.Size;
namespace AIGameEngine.Studio;
public sealed partial class ViewportCheckPage{
    private SceneGizmo?CurrentWorkspaceGizmo;
    private readonly ViewportTransformShortcut TransformShortcuts=new();
    private bool DraggingWorkspaceAxis,FirstWorkspaceDragInput;
    private(DrawingPoint Point,bool Shift,long Tick)?PendingWorkspaceDrag;
    private Vector3 WorkspaceDragDelta,WorkspaceCameraDelta;
    private int WorkspaceDragFirst,WorkspaceDragEnd;
    private string?WorkspaceSelection;
    private string?WorkspaceGizmoMessage;
    internal event Action<Document,string,string,JsonElement>?WorkspaceTransformChanged;
    private void DrawWorkspaceGizmo(){
        if(this.WorkspaceAxes==null){return;}
        var CanDraw=this.ViewportOpen&&this.WorkspaceGeometry!=null&&this.Viewport.IsWebGpuInitialized==true;
        if(CanDraw){
            this.WorkspaceTransformTools.Visibility=Visibility.Visible;
        }else{
            this.WorkspaceTransformTools.Visibility=Visibility.Collapsed;
        }
        if(this.DraggingWorkspaceAxis){return;}
        SceneGizmo?選んだ値;
        if(CanDraw){
            選んだ値=this.RefreshWorkspaceGizmo();
        }else{
            選んだ値=null;
        }
        SceneGizmoOverlay.Draw(this.WorkspaceAxes,選んだ値);
    }
    private SceneGizmo?RefreshWorkspaceGizmo(){
        if(this.WorkspaceScene is not{}Doc||this.WorkspaceSelection==null
            ||this.ViewportHost.ActualWidth<=0||this.ViewportHost.ActualHeight<=0){return null;}
        var(Eye,Rotation)=this.Viewport.ViewPose;
        var Camera=new RenderPreviewCamera{
            Position=[Eye.X,Eye.Y,Eye.Z],Rotation=[Rotation.X,Rotation.Y,Rotation.Z,Rotation.W],
            FovYRadians=2*MathF.Atan(.5f),NearZ=CubeViewport.NearClipDepth,FarZ=CubeViewport.FarClipDepth,
        };
        var Size=new DrawingSize((int)this.ViewportHost.ActualWidth,(int)this.ViewportHost.ActualHeight);
        var Gizmo=this.CurrentWorkspaceGizmo??=new SceneGizmo(Doc,Size,Camera,RelativeToRoot:true);
        Gizmo.Select(this.WorkspaceSelection);
        Gizmo.SetView(Camera,Size);
        Gizmo.Mode=(this.TransformMode.SelectedItem as ComboBoxItem)?.Tag as string??"Position";
        Gizmo.LocalSpace=this.WorkspaceLocal.IsChecked==true;
        if(this.WorkspaceSnap.IsChecked==true&&this.WorkspaceSnapStep.SelectedItem is ComboBoxItem Item){
            Gizmo.RotationSnapDegrees=float.Parse((string)Item.Tag,System.Globalization.CultureInfo.InvariantCulture);
        }else{
            Gizmo.RotationSnapDegrees=0;
        }
        return Gizmo;
    }
    private void ChangeTransformMode(object Sender,RoutedEventArgs Args){
        this.CancelWorkspaceDrag();
        this.DrawWorkspaceGizmo();
    }
    internal bool ApplyWorkspaceTransformShortcut(Windows.System.VirtualKey Key){
        if(this.WorkspaceSelection==null||this.DraggingWorkspaceAxis||this.TransformShortcuts.Resolve(Key)is not{}Command){return false;}
        this.TransformMode.SelectedItem=this.TransformMode.Items.OfType<ComboBoxItem>().Single(Item=>Equals(Item.Tag,Command.Mode));
        return true;
    }
    internal bool BeginWorkspacePointer(double X,double Y,bool SelectOnMiss=true){
        var Gizmo=this.RefreshWorkspaceGizmo();
        if(Gizmo!=null&&Gizmo.TryBeginAxis(this.GizmoPoint(X,Y))){
            // 軸を掴んでいる間は投影を固定する。
            this.Viewport.ClearInput();
            this.DraggingWorkspaceAxis=true;
            this.FirstWorkspaceDragInput=true;
            this.WorkspaceDragDelta=this.WorkspaceCameraDelta=Vector3.Zero;
            (this.WorkspaceDragFirst,this.WorkspaceDragEnd)=Gizmo.NodeRange(this.WorkspaceScene!,this.WorkspaceGeometry!.Nodes);
            CompositionTarget.Rendering+=this.RenderWorkspaceDrag;
            return true;
        }
        if(SelectOnMiss){this.PickWorkspaceNode(X,Y);}
        return false;
    }
    internal void HoverWorkspacePointer(double X,double Y){
        if(this.CurrentWorkspaceGizmo is{}Gizmo&&this.ContainsViewportPoint(X,Y)){
            var Point=this.GizmoPoint(X,Y);
            if(Gizmo.UpdateLightHover(Point)|Gizmo.UpdateTransformHover(Point)){this.DrawWorkspaceGizmo();}
        }
    }
    internal void MoveWorkspacePointer(double X,double Y,bool Shift){
        if(!this.DraggingWorkspaceAxis){return;}
        this.PendingWorkspaceDrag=(this.GizmoPoint(X,Y),Shift,GizmoTiming.Log.Input());
        if(this.FirstWorkspaceDragInput){
            this.FirstWorkspaceDragInput=false;
            this.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.High,()=>this.RenderWorkspaceDrag(null,this));
        }
    }
    private void RenderWorkspaceDrag(object?Sender,object Args){
        if(this.PendingWorkspaceDrag is not{}Input||this.CurrentWorkspaceGizmo is not{}Gizmo){return;}
        this.PendingWorkspaceDrag=null;
        GizmoTiming.Log.Mark("frame",Input.Tick);
        var Preview=Gizmo.PointerMove(Input.Point);
        this.Viewport.PreviewSun(Gizmo.SunPreview?.TowardSun());
        GizmoTiming.Log.Mark("transform",Input.Tick);
        Vector3 Delta;
        if(Gizmo.Mode=="Position"){
            Delta=Preview.Translation;
        }else{
            Delta=Vector3.Zero;
        }
        if(Input.Shift){
            var Step=Delta-this.WorkspaceDragDelta;
            this.WorkspaceCameraDelta+=Step;
            this.Viewport.TranslateCamera(Step);
            Gizmo.DisplayOffset=-this.WorkspaceCameraDelta;
        }
        this.WorkspaceDragDelta=Delta;
        this.Viewport.PreviewTransform(this.WorkspaceDragFirst,this.WorkspaceDragEnd,Preview,Input.Tick);
        SceneGizmoOverlay.Draw(this.WorkspaceAxes,Gizmo);
        GizmoTiming.Log.Mark("overlay",Input.Tick);
    }
    private void StopWorkspaceDragFrames(){
        CompositionTarget.Rendering-=this.RenderWorkspaceDrag;
        this.PendingWorkspaceDrag=null;
        this.DraggingWorkspaceAxis=false;
    }
    internal void EndWorkspacePointer(double X,double Y,bool Shift){
        if(!this.DraggingWorkspaceAxis||this.CurrentWorkspaceGizmo is not{}Gizmo||this.WorkspaceScene is not{}Doc){return;}
        this.MoveWorkspacePointer(X,Y,Shift);
        this.RenderWorkspaceDrag(null,this);
        this.StopWorkspaceDragFrames();
        try{
            if(Gizmo.PointerUp(this.GizmoPoint(X,Y))is{}Edit){
                this.WorkspaceTransformChanged?.Invoke(Doc,Edit.Id,Edit.Member,Edit.Value);
                this.WorkspaceGizmoMessage="シーンに反映しました。ファイル画面から保存できます。";
            }
        }catch(Exception Error){this.WorkspaceGizmoMessage=Error.Message;}
        this.Viewport.PreviewTransform(0,0,Matrix4x4.Identity);
        this.Viewport.PreviewSun(null);
        this.ShowStatus();
        this.DrawWorkspaceGizmo();
    }
    internal void CancelWorkspaceDrag(){
        if(!this.DraggingWorkspaceAxis){return;}
        this.StopWorkspaceDragFrames();
        this.CurrentWorkspaceGizmo?.CancelDrag();
        this.Viewport.PreviewSun(null);
        this.Viewport.TranslateCamera(-this.WorkspaceCameraDelta);
        this.Viewport.PreviewTransform(0,0,Matrix4x4.Identity);
        this.DrawWorkspaceGizmo();
    }
    private DrawingPoint GizmoPoint(double X,double Y){
        var Origin=this.ViewportHost.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point());
        return new((int)(X-Origin.X),(int)(Y-Origin.Y));
    }
}
