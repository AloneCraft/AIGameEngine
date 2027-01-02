using AIGameEngine.Authoring;
using AIGameEngine.Editor;
using AIGameEngine.Contracts;
using System.Globalization;
using System.Text.Json;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using DrawingPoint=System.Drawing.Point;
using DrawingSize=System.Drawing.Size;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private string GizmoMode="Position";
    private SceneGizmo? DragGizmo;
    private System.Numerics.Vector2 GizmoVirtualDelta;
    private Point GizmoStartPosition;
    /// <summary>軸か数値をドラッグしている間は真。値を合わせる邪魔をしないように、動きを止める。</summary>
    private bool EditingByDrag=>this.DragGizmo!=null||this.SunDragging||this.SunByKey||NumberCell.AnyDragging;
    private SceneGizmo? ViewGizmo;
    private bool UnlinkedLight=>this.ActiveNodeId is {} Id&&this.SceneGeometry is {} Scene&&Scene.SkySun!=Id&&Scene.Lights.Contains(Id);
    private Document? GizmoDocument;

    private void SetGizmoMode(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        this.SelectTool((string)((FrameworkElement)Sender).Tag);
    });
    private void SelectTool(string Mode){
        this.GizmoMode=Mode;
        this.RestartCue();
        foreach(var Tool in new[]{this.MoveTool,this.RotateTool,this.ScaleTool}){
            Tool.IsChecked=(string)Tool.Tag==Mode;
            if(Tool.IsChecked==true){this.Status.Text=Ui.GetLabel(Tool)+T(" · 軸をドラッグ"," · drag an axis"," · arrastra un eje"," · 拖动轴"," · 축을 드래그");}
        }
        this.DrawGizmo();
    }

    /// <summary>つかむ印を出すシーン。時刻の値を見せている間は、見えている場所に出す。</summary>
    private Document? GizmoScene{
        get{
            if(this.TimelineInScene is {} Shown&&this.TimelineGizmoScene!=null&&this.ViewportDocument?.Text==Shown.Base){return this.TimelineGizmoScene;}
            return this.ViewportDocument;
        }
    }

    private SceneGizmo? CreateGizmo(Document? Document,string? Id=null){
        if(Document==null||(Id??this.ActiveNodeId)==null||this.NavigationPreview.ActualWidth<=0||this.NavigationPreview.ActualHeight<=0){return null;}
        var (Eye,Rotation)=this.NavigationPreview.ViewPose;
        var Camera=new RenderPreviewCamera{
            Position=[Eye.X,Eye.Y,Eye.Z],Rotation=[Rotation.X,Rotation.Y,Rotation.Z,Rotation.W],
            FovYRadians=this.NavigationPreview.Lens.FovY,NearZ=.04f,FarZ=10000,
        };
        var Size=new DrawingSize((int)this.NavigationPreview.ActualWidth,(int)this.NavigationPreview.ActualHeight);
        if(this.ViewGizmo==null||this.GizmoDocument!=Document){
            this.ViewGizmo=new SceneGizmo(Document,Size,Camera);
            this.GizmoDocument=Document;
        }
        this.ViewGizmo.SetView(Camera,Size,this.NavigationPreview.Lens.Height);
        if(this.ViewGizmo!=this.DragGizmo){
            this.ViewGizmo.Mode=this.GizmoMode;
            // 平行光源の場所と大きさには意味がない。空と連動しないときは、向きだけを変えられるようにする。
            if(this.UnlinkedLight){this.ViewGizmo.Mode="Rotation";}
            this.ViewGizmo.ViewSpace=!this.UnlinkedLight&&KeyHeld(Windows.System.VirtualKey.Shift)&&KeyHeld(Windows.System.VirtualKey.Control);
            this.ViewGizmo.Select(this.ActiveNodeId);
        }
        return this.ViewGizmo;
    }

    private void DrawGizmo(){
        this.DrawPhysicsOverlay();
        this.DrawViewportDirectEditOverlay();
        this.LabelGizmo();
        this.NavigationPreview.Invalidate();
    }
    /// <summary>いま見せるギズモ。3D 画面を出せないときと、シーンの文字を読めない間は null。</summary>
    private SceneGizmo? ShownGizmo(){
        if(!this.ShowsGizmo||this.SceneGeometry==null||this.NavigationPreview.IsWebGpuInitialized!=true){return null;}
        try{return this.CreateGizmo(this.GizmoScene) is {Selection:not null} Gizmo?Gizmo:null;}
        catch(Exception Error)when(Error is JsonException or InvalidOperationException or FormatException){return null;}
    }
    private void LabelGizmo(){
        SceneGizmoOverlay.Label(this.GizmoCanvas,this.ShownGizmo(),At=>this.NavigationPreview.ProjectStagePoint(At.X,At.Y,At.Z));
        this.LabelSun();
    }
    private void DrawSceneMarks(SceneMarks Marks){
        if(this.ShownGizmo() is {} Gizmo){
            if(this.UnlinkedLight){DrawLightArrow(Marks,Gizmo);}
            SceneGizmoOverlay.Draw(Marks,Gizmo);
        }
        this.DrawSun(Marks);
    }

    private static DrawingPoint GizmoPoint(Point At)=>new((int)Math.Round(At.X),(int)Math.Round(At.Y));
    /// <summary>ドラッグ中は結果をその場で見せる。それ以外は、つかめる軸を黄色にする。</summary>
    private void MoveGizmo(object Sender,PointerRoutedEventArgs Args){
        var Place=Args.GetCurrentPoint(this.NavigationPreview).Position;
        if(this.TryMoveViewportDirectEdit(Args,Place)){return;}
        if(this.MoveSun(Place)){return;}
        var At=GizmoPoint(Place);
        if(this.DragGizmo is not {} Gizmo){
            if(this.ShownGizmo()?.PointAt(At)==true){this.NavigationPreview.Invalidate();}
            return;
        }
        Args.Handled=true;
        var (LockDx,LockDy,UsedLock)=this.NavigationPreview.ConsumeCursorLockDelta(this);
        if(UsedLock){
            if(LockDx==0&&LockDy==0){return;}
            this.GizmoVirtualDelta+=new System.Numerics.Vector2(LockDx,LockDy);
        }else{
            this.GizmoVirtualDelta=new System.Numerics.Vector2((float)(Place.X-this.GizmoStartPosition.X),(float)(Place.Y-this.GizmoStartPosition.Y));
        }
        Gizmo.PointerMoveInfinite(this.GizmoVirtualDelta);
        var Change=Gizmo.Edit();
        this.DragValue=Change is {} Dragged?Gizmo.Override(Dragged.Id,Dragged.Member,Dragged.Value):null;
        this.SyncDragTransformToGame(this.DragValue);
        this.NavigationPreview.Preview(Gizmo.Moved());
        this.LabelGizmo();
        if(Change is {} Edit){this.Status.Text=DescribeEdit(Gizmo,Edit.Value);}
    }
    private static string DescribeEdit(SceneGizmo Gizmo,JsonElement Value){
        var Axis=Gizmo.Active is >=0 and <10?SceneGizmo.AxisNames[Gizmo.Active]:"";
        if(Gizmo.Mode=="Rotation"){
            if(Gizmo.Active is >=3 and <=5){
                var P=SceneGizmo.Planes[Gizmo.Active-3];
                return $"{Gizmo.SelectionName} · {Axis} "
                    +$"{SceneGizmoOverlay.Names[P.A]}:{(Gizmo.Turned*180/MathF.PI).ToString("+0.0;-0.0;0.0",CultureInfo.InvariantCulture)}° "
                    +$"{SceneGizmoOverlay.Names[P.B]}:{(Gizmo.Turned2*180/MathF.PI).ToString("+0.0;-0.0;0.0",CultureInfo.InvariantCulture)}°";
            }
            return T($"{Gizmo.SelectionName} · {Axis} の軸で ",$"{Gizmo.SelectionName} · on {Axis} axis: ",$"{Gizmo.SelectionName} · eje {Axis}: ",$"{Gizmo.SelectionName} · 沿 {Axis} 轴 ",$"{Gizmo.SelectionName} · {Axis}축으로 ")+(Gizmo.Turned*180/MathF.PI).ToString("+0.0;-0.0;0.0",CultureInfo.InvariantCulture)+"°";
        }
        var Kind=Gizmo.Mode=="Scale"?T("拡縮","Scale","Escala","缩放","크기"):T("位置","Position","Posición","位置","위치");
        if(Gizmo.Active==6&&Gizmo.Mode=="Scale"){return T($"{Gizmo.SelectionName} · {Kind} 全方向 {Value.GetProperty("R")}",$"{Gizmo.SelectionName} · {Kind} all directions {Value.GetProperty("R")}",$"{Gizmo.SelectionName} · {Kind} en todo {Value.GetProperty("R")}",$"{Gizmo.SelectionName} · {Kind} 全方向 {Value.GetProperty("R")}",$"{Gizmo.SelectionName} · {Kind} 전체 방향 {Value.GetProperty("R")}");}
        if(Gizmo.Active is >=3 and <=5){
            var P=SceneGizmo.Planes[Gizmo.Active-3];
            var Na=SceneGizmoOverlay.Names[P.A];
            var Nb=SceneGizmoOverlay.Names[P.B];
            return $"{Gizmo.SelectionName} · {Kind} {Axis} {Na}:{Value.GetProperty(Na)} {Nb}:{Value.GetProperty(Nb)}";
        }
        if(Gizmo.Active is >=6 and <=8){
            return $"{Gizmo.SelectionName} · {Kind} {Axis} R:{Value.GetProperty("R")} U:{Value.GetProperty("U")} F:{Value.GetProperty("F")}";
        }
        return Value.TryGetProperty(Axis,out var Prop)
            ?$"{Gizmo.SelectionName} · {Kind} {Axis} {Prop}"
            :$"{Gizmo.SelectionName} · {Kind} R:{Value.GetProperty("R")} U:{Value.GetProperty("U")} F:{Value.GetProperty("F")}";
    }
    private void CancelGizmoDrag(){
        if(this.DragGizmo is not {} Gizmo){return;}
        this.DragGizmo=null;
        this.DragValue=null;
        this.GizmoVirtualDelta=default;
        this.NavigationPreview.EndCursorLock(this);
        Gizmo.Cancel();
        this.NavigationPreview.Preview(null);
        this.FinishGizmoDrag();
    }
    private void FinishGizmoDrag(){
        this.NavigationPreview.Adjusting=this.EditingByDrag;
        this.CueFrom=UiMotion.Now;
        this.DrawGizmo();
    }

    private bool BeginGizmoDrag(PointerRoutedEventArgs Args,Point Position){
        try{
            var Gizmo=this.ShownGizmo();
            if(Gizmo==null||!Gizmo.TryBeginAxis(GizmoPoint(Position))||
                !this.NavigationPreview.InputHost.CapturePointer(Args.Pointer)){return false;}
            this.DragGizmo=Gizmo;
            this.GizmoStartPosition=Position;
            this.GizmoVirtualDelta=default;
            this.NavigationPreview.BeginCursorLock(this);
            this.NavigationPreview.Adjusting=true;
            this.LabelGizmo();
            Args.Handled=true;
            return true;
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);return false;}
    }

    private void EndGizmoDrag(object Sender,PointerRoutedEventArgs Args){
        if(this.TryEndViewportDirectEdit(Args)){return;}
        if(this.EndSunDrag(Args)||this.DragGizmo is not {} Gizmo){return;}
        var (LockDx,LockDy,UsedLock)=this.NavigationPreview.ConsumeCursorLockDelta(this);
        if(UsedLock){
            this.GizmoVirtualDelta+=new System.Numerics.Vector2(LockDx,LockDy);
        }else{
            var EndPos=Args.GetCurrentPoint(this.NavigationPreview).Position;
            this.GizmoVirtualDelta=new System.Numerics.Vector2((float)(EndPos.X-this.GizmoStartPosition.X),(float)(EndPos.Y-this.GizmoStartPosition.Y));
        }
        var TotalDrag=this.GizmoVirtualDelta;
        this.GizmoVirtualDelta=default;
        this.DragGizmo=null;
        this.DragValue=null;
        this.NavigationPreview.EndCursorLock(this);
        this.NavigationPreview.InputHost.ReleasePointerCapture(Args.Pointer);
        Args.Handled=true;
        var (Before,Held)=(this.ViewportDocument,false);
        this.Command(Sender,()=>{
            // PointerUp 内の Cancel() で Active / Amount が消える前に、操作内容の文字を確定させる。
            Gizmo.PointerMoveInfinite(TotalDrag);
            var Current=Gizmo.Edit();
            var Detail=Current is {} Preview?DescribeEdit(Gizmo,Preview.Value):"";
            var (Icon,Verb)=Gizmo.Mode switch{
                "Rotation"=>("rotate",T("回転","Rotate","Rotar","旋转","회전")),
                "Scale"=>("scale",T("拡縮","Scale","Escalar","缩放","크기")),
                _=>("move",T("移動","Move","Mover","移动","이동")),
            };
            Gizmo.Cancel();
            if(Current is not {} Edit){return;}
            Held=this.FinishTransform(Edit.Id,Edit.Member,Edit.Value,Icon,T($"{Gizmo.SelectionName} を{Verb}",$"{Verb} {Gizmo.SelectionName}",$"{Verb} {Gizmo.SelectionName}",$"{Verb} {Gizmo.SelectionName}",$"{Gizmo.SelectionName} {Verb}"),Detail);
        });
        // 新しい形を読み込むときは、届くまで動かした見た目を保つ。値が変わらなかったときは元へ戻す。
        if(!Held&&this.ViewportDocument==Before){this.NavigationPreview.Preview(null);}
        this.FinishGizmoDrag();
    }

    /// <summary>軸のドラッグで決めた値を、シーンに入れる。タイムラインで動かしている項目なら、キーにする前の仮の値にする。</summary>
    /// <returns>仮の値にしたら真。シーンは変わっていない。</returns>
    internal bool FinishTransform(string Id,string Member,JsonElement Value,string Icon,string Title,string Detail){
        if(this.KeepAsDraft(Id,Member,Value)){return true;}
        var Scene=this.SceneForEdit();
        this.ShowSceneEdit(Scene,SceneEditing.SetTransform(Scene,Id,Member,Value),Id,Icon,Title,Detail);
        return false;
    }
}
