using System.Text.Json;
using AIGameEngine.Authoring;
using AIGameEngine.Editor;
using CSharpGameEngine.Contracts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using DrawingPoint=System.Drawing.Point;
using DrawingSize=System.Drawing.Size;

namespace AIGameEngine.Studio;

public sealed partial class ViewportCheckPage {
    private SceneGizmo? CurrentWorkspaceGizmo;
    private readonly ViewportTransformShortcut TransformShortcuts=new();
    private bool DraggingWorkspaceAxis;
    private string? WorkspaceSelection;
    private string? WorkspaceGizmoMessage;
    internal event Action<Document,string,string,JsonElement>? WorkspaceTransformChanged;

    private void DrawWorkspaceGizmo(){
        if(this.WorkspaceAxes==null){return;}
        var CanDraw=this.ViewportOpen&&this.WorkspaceGeometry!=null&&this.Viewport.IsWebGpuInitialized==true;
        this.TransformMode.Visibility=CanDraw?Visibility.Visible:Visibility.Collapsed;
        if(this.DraggingWorkspaceAxis){return;}
        SceneGizmoOverlay.Draw(this.WorkspaceAxes,CanDraw?this.RefreshWorkspaceGizmo():null);
    }

    private SceneGizmo? RefreshWorkspaceGizmo(){
        if(this.WorkspaceScene is not { } Doc||this.WorkspaceSelection==null
            ||this.ViewportHost.ActualWidth<=0||this.ViewportHost.ActualHeight<=0){return null;}
        var (Eye,Rotation)=this.Viewport.ViewPose;
        var Camera=new RenderPreviewCamera{
            Position=[Eye.X,Eye.Y,Eye.Z],Rotation=[Rotation.X,Rotation.Y,Rotation.Z,Rotation.W],
            FovYRadians=2*MathF.Atan(.5f),NearZ=CubeViewport.NearClipDepth,FarZ=CubeViewport.FarClipDepth,
        };
        var Size=new DrawingSize((int)this.ViewportHost.ActualWidth,(int)this.ViewportHost.ActualHeight);
        var Gizmo=this.CurrentWorkspaceGizmo??=new SceneGizmo(Doc,Size,Camera,RelativeToRoot:true);
        Gizmo.Select(this.WorkspaceSelection);
        Gizmo.SetView(Camera,Size);
        Gizmo.Mode=(this.TransformMode.SelectedItem as ComboBoxItem)?.Tag as string??"Position";
        return Gizmo;
    }

    private void ChangeTransformMode(object Sender,SelectionChangedEventArgs Args){
        this.CancelWorkspaceDrag();
        this.DrawWorkspaceGizmo();
    }

    internal bool ApplyWorkspaceTransformShortcut(Windows.System.VirtualKey Key){
        if(this.WorkspaceSelection==null||this.DraggingWorkspaceAxis||this.TransformShortcuts.Resolve(Key) is not { } Command){return false;}
        this.TransformMode.SelectedItem=this.TransformMode.Items.OfType<ComboBoxItem>().Single(Item=>Equals(Item.Tag,Command.Mode));
        return true;
    }

    internal bool BeginWorkspacePointer(double X,double Y){
        var Gizmo=this.RefreshWorkspaceGizmo();
        if(Gizmo!=null&&Gizmo.TryBeginAxis(this.GizmoPoint(X,Y))){
            // 軸を掴んでいる間は投影を固定する。
            this.Viewport.ClearInput();
            this.DraggingWorkspaceAxis=true;
            return true;
        }
        this.PickWorkspaceNode(X,Y);
        return false;
    }

    internal void EndWorkspacePointer(double X,double Y){
        if(!this.DraggingWorkspaceAxis||this.CurrentWorkspaceGizmo is not { } Gizmo||this.WorkspaceScene is not { } Doc){return;}
        this.DraggingWorkspaceAxis=false;
        try{
            if(Gizmo.PointerUp(this.GizmoPoint(X,Y)) is { } Edit){
                this.WorkspaceTransformChanged?.Invoke(Doc,Edit.Id,Edit.Member,Edit.Value);
                this.WorkspaceGizmoMessage="シーンに反映しました。ファイル画面から保存できます。";
            }
        }catch(Exception Error){this.WorkspaceGizmoMessage=Error.Message;}
        this.ShowStatus();
        this.DrawWorkspaceGizmo();
    }

    internal void CancelWorkspaceDrag()=>this.DraggingWorkspaceAxis=false;

    private DrawingPoint GizmoPoint(double X,double Y){
        var Origin=this.ViewportHost.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point());
        return new((int)(X-Origin.X),(int)(Y-Origin.Y));
    }
}
