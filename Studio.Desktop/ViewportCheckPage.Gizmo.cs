using System.Text.Json;
using AIGameEngine.Authoring;
using AIGameEngine.Editor;
using AIGameEngine.Contracts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using DrawingPoint=System.Drawing.Point;
using DrawingSize=System.Drawing.Size;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

public sealed partial class ViewportCheckPage{
    private SceneGizmo? CurrentWorkspaceGizmo;
    private bool DraggingWorkspaceAxis;
    private string? WorkspaceSelection;
    private string? WorkspaceGizmoMessage;
    internal event Action<Document,string,string,JsonElement>? WorkspaceTransformChanged;

    private void DrawWorkspaceGizmo(){
        if(this.WorkspaceAxes==null){return;}
        var CanDraw=this.ViewportOpen&&this.WorkspaceGeometry!=null&&this.Viewport.IsWebGpuInitialized==true;
        this.TransformMode.Visibility=CanDraw?Visibility.Visible:Visibility.Collapsed;
        SceneGizmoOverlay.Label(this.WorkspaceAxes,CanDraw?this.RefreshWorkspaceGizmo():null,At=>this.Viewport.ProjectStagePoint(At.X,At.Y,At.Z));
        this.Viewport.Invalidate();
    }
    private void DrawWorkspaceMarks(SceneMarks Marks){
        if(this.WorkspaceGeometry!=null&&this.RefreshWorkspaceGizmo() is {Selection:not null} Gizmo){SceneGizmoOverlay.Draw(Marks,Gizmo);}
    }

    private SceneGizmo? RefreshWorkspaceGizmo(){
        if(this.WorkspaceScene is not {} Doc||this.WorkspaceSelection==null
            ||this.ViewportHost.ActualWidth<=0||this.ViewportHost.ActualHeight<=0){return null;}
        var (Eye,Rotation)=this.Viewport.ViewPose;
        var Camera=new RenderPreviewCamera{
            Position=[Eye.X,Eye.Y,Eye.Z],Rotation=[Rotation.X,Rotation.Y,Rotation.Z,Rotation.W],
            FovYRadians=2*MathF.Atan(.5f),NearZ=.04f,FarZ=10000,
        };
        var Size=new DrawingSize((int)this.ViewportHost.ActualWidth,(int)this.ViewportHost.ActualHeight);
        var Gizmo=this.CurrentWorkspaceGizmo??=new SceneGizmo(Doc,Size,Camera);
        Gizmo.SetView(Camera,Size);
        if(this.DraggingWorkspaceAxis){return Gizmo;}
        Gizmo.Select(this.WorkspaceSelection);
        Gizmo.Mode=(this.TransformMode.SelectedItem as ComboBoxItem)?.Tag as string??"Position";
        return Gizmo;
    }

    private void ChangeTransformMode(object Sender,SelectionChangedEventArgs Args){
        this.CancelWorkspaceDrag();
        this.DrawWorkspaceGizmo();
    }

    internal bool BeginWorkspacePointer(double X,double Y){
        var Gizmo=this.RefreshWorkspaceGizmo();
        if(Gizmo!=null&&Gizmo.TryBeginAxis(this.GizmoPoint(X,Y))){
            // 軸を掴んでいる間は投影を固定する。
            this.Viewport.ClearInput();
            this.DraggingWorkspaceAxis=true;
            this.Viewport.Adjusting=true;
            return true;
        }
        this.PickWorkspaceNode(X,Y);
        return false;
    }

    /// <summary>ドラッグ中は結果をその場で見せる。それ以外は、つかめる軸を黄色にする。</summary>
    internal void MoveWorkspacePointer(double X,double Y){
        if(!this.DraggingWorkspaceAxis){
            if(this.ViewportOpen&&this.RefreshWorkspaceGizmo()?.PointAt(this.GizmoPoint(X,Y))==true){this.Viewport.Invalidate();}
            return;
        }
        if(this.CurrentWorkspaceGizmo is not {} Gizmo){return;}
        Gizmo.PointerMove(this.GizmoPoint(X,Y));
        this.Viewport.Preview(Gizmo.Moved());
        this.DrawWorkspaceGizmo();
    }

    internal void EndWorkspacePointer(double X,double Y){
        if(!this.DraggingWorkspaceAxis||this.CurrentWorkspaceGizmo is not {} Gizmo||this.WorkspaceScene is not {} Doc){return;}
        this.DraggingWorkspaceAxis=false;
        this.Viewport.Adjusting=false;
        try{
            if(Gizmo.PointerUp(this.GizmoPoint(X,Y)) is not {} Edit){
                this.Viewport.Preview(null);
            }else{
                this.WorkspaceTransformChanged?.Invoke(Doc,Edit.Id,Edit.Member,Edit.Value);
                this.WorkspaceGizmoMessage=T("シーンに反映しました。ファイル画面から保存できます。","Applied to the scene. You can save it from the Files screen.","Aplicado a la escena. Puede guardarlo desde la pantalla de archivos.","已应用到场景。可从文件画面保存。","씬에 반영했습니다. 파일 화면에서 저장할 수 있습니다.");
            }
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.Viewport.Preview(null);
            this.WorkspaceGizmoMessage=Error.Message;
        }
        this.ShowStatus();
        this.DrawWorkspaceGizmo();
    }

    internal void CancelWorkspaceDrag(){
        if(!this.DraggingWorkspaceAxis){return;}
        this.DraggingWorkspaceAxis=false;
        this.CurrentWorkspaceGizmo?.Cancel();
        this.Viewport.Adjusting=false;
        this.Viewport.Preview(null);
        this.DrawWorkspaceGizmo();
    }

    private DrawingPoint GizmoPoint(double X,double Y){
        var Origin=this.ViewportHost.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point());
        return new((int)(X-Origin.X),(int)(Y-Origin.Y));
    }
}
