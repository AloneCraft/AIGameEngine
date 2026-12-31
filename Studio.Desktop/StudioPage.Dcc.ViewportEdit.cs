using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace AIGameEngine.Studio;

/// <summary>
/// 3D ビューポート直接編集（In-Viewport スカルプト・3D カーブ・17 ボーン操作）の UI 接続と 3D オーバーレイ投影。
/// </summary>
public sealed partial class StudioPage{
    private readonly DccViewportEditSession ViewportEdit=new();
    private bool ViewportEditDragging;

    internal bool IsViewportDirectEditing=>this.ViewportEdit.Mode!=DccViewportEditMode.None;

    private void StartViewportDirectEdit(DccViewportEditMode Mode){
        this.CloseSheets();
        this.SetCenter(Center.Scene);
        if(this.SceneGeometry is { } Scene){
            this.ViewportEdit.AnchorOrigin=Scene.Center+new Vector3(0f,0.6f,0f);
        }
        this.ViewportEdit.SetMode(Mode);
        this.SyncViewportEditUi();
        this.DrawViewportDirectEditOverlay();
        this.Status.Text=this.ViewportEdit.BuildSummary();
    }

    private void ExitViewportDirectEdit(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        this.ViewportEditDragging=false;
        this.ViewportEdit.SetMode(DccViewportEditMode.None);
        this.SyncViewportEditUi();
        this.DrawViewportDirectEditOverlay();
        this.Status.Text="3D ビューポート直接編集を終了しました";
    });

    private void SelectViewportEditSculpt(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.StartViewportDirectEdit(DccViewportEditMode.Sculpt));
    private void SelectViewportEditCurve(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.StartViewportDirectEdit(DccViewportEditMode.Curve3D));
    private void SelectViewportEditBone(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.StartViewportDirectEdit(DccViewportEditMode.BoneRig));

    private void ToggleViewportSculptSubtract(object Sender,RoutedEventArgs Args){
        this.ViewportEdit.SculptSubtract=this.ViewportSculptSubToggle.IsChecked==true;
        Ui.SetLabel(this.ViewportSculptSubToggle,this.ViewportEdit.SculptSubtract?"削る":"盛る");
        this.Status.Text=this.ViewportEdit.BuildSummary();
    }

    private void ResetViewportDirectEdit(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        this.ViewportEdit.ResetCurrentMode();
        this.DrawViewportDirectEditOverlay();
        this.Status.Text=this.ViewportEdit.BuildSummary();
    });

    private void SaveViewportDirectEditToScene(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.ViewportEdit.Mode==DccViewportEditMode.BoneRig){
            var Bones=this.ViewportEdit.GetBoneOverlays();
            this.RecordDccHistory("ViewportEdit","3D ボーン姿勢確定","Author",new Dictionary<string,string>{["Mode"]="BoneRig",["BoneCount"]=Bones.Count.ToString()});
            this.Status.Text=$"3D ボーン姿勢を確定しました · {Bones.Count} ボーン / 足接地 {(this.ViewportEdit.GroundFeet?"ON":"OFF")}";
            return;
        }
        var Mesh=this.ViewportEdit.BuildCurrentMesh();
        var Label=this.ViewportEdit.Mode==DccViewportEditMode.Curve3D?"ViewportCurve3D":"ViewportSculpt";
        this.SaveDccMeshToScene(Mesh,Label);
    });

    private void SyncViewportEditUi(){
        if(this.DccViewportEditBar==null){return;}
        var Active=this.IsViewportDirectEditing;
        this.DccViewportEditBar.Visibility=Active?Visibility.Visible:Visibility.Collapsed;
        this.ViewportEditSculptTab.IsChecked=this.ViewportEdit.Mode==DccViewportEditMode.Sculpt;
        this.ViewportEditCurveTab.IsChecked=this.ViewportEdit.Mode==DccViewportEditMode.Curve3D;
        this.ViewportEditBoneTab.IsChecked=this.ViewportEdit.Mode==DccViewportEditMode.BoneRig;
        this.ViewportSculptSubToggle.Visibility=this.ViewportEdit.Mode==DccViewportEditMode.Sculpt?Visibility.Visible:Visibility.Collapsed;
        this.ViewportEditSaveButton.Visibility=this.ViewportEdit.Mode!=DccViewportEditMode.None?Visibility.Visible:Visibility.Collapsed;
        this.ViewportEditInfoText.Text=Active?this.ViewportEdit.BuildSummary():"";
    }

    private bool TryBeginViewportDirectEdit(PointerRoutedEventArgs Args,Point Position){
        if(!this.IsViewportDirectEditing){return false;}
        var (Origin,Direction)=this.NavigationPreview.PointerRay(Position);
        var (_,Rotation)=this.NavigationPreview.ViewPose;
        var Forward=Vector3.Transform(Vector3.UnitZ,Rotation);
        if(!this.ViewportEdit.TryBeginPointer(Origin,Direction,Forward)){return false;}
        this.ViewportEditDragging=true;
        this.NavigationPreview.InputHost.CapturePointer(Args.Pointer);
        this.DrawViewportDirectEditOverlay();
        this.ViewportEditInfoText.Text=this.ViewportEdit.BuildSummary();
        this.Status.Text=this.ViewportEdit.BuildSummary();
        Args.Handled=true;
        return true;
    }

    private bool TryMoveViewportDirectEdit(PointerRoutedEventArgs Args,Point Position){
        if(!this.ViewportEditDragging||!this.IsViewportDirectEditing){return false;}
        var (Origin,Direction)=this.NavigationPreview.PointerRay(Position);
        if(this.ViewportEdit.TryMovePointer(Origin,Direction)){
            this.DrawViewportDirectEditOverlay();
            this.ViewportEditInfoText.Text=this.ViewportEdit.BuildSummary();
            this.Status.Text=this.ViewportEdit.BuildSummary();
        }
        Args.Handled=true;
        return true;
    }

    private bool TryEndViewportDirectEdit(PointerRoutedEventArgs Args){
        if(!this.ViewportEditDragging){return false;}
        this.ViewportEditDragging=false;
        this.ViewportEdit.EndPointer();
        this.NavigationPreview.InputHost.ReleasePointerCapture(Args.Pointer);
        this.DrawViewportDirectEditOverlay();
        Args.Handled=true;
        return true;
    }

    private void CancelViewportDirectEditDrag(){
        if(!this.ViewportEditDragging){return;}
        this.ViewportEditDragging=false;
        this.ViewportEdit.EndPointer();
    }

    internal void DrawViewportDirectEditOverlay(){
        if(this.DccViewportOverlay==null){return;}
        this.DccViewportOverlay.Children.Clear();
        if(!this.IsViewportDirectEditing){
            this.DccViewportOverlay.Visibility=Visibility.Collapsed;
            return;
        }
        this.DccViewportOverlay.Visibility=Visibility.Visible;

        var AccentBrush=Ui.Brush("UiViolet");
        var SoftBrush=Ui.Brush("UiVioletSoft");
        var HighlightBrush=new SolidColorBrush(ColorHelper.FromArgb(255,246,214,104));
        var BoneBrush=new SolidColorBrush(ColorHelper.FromArgb(255,112,214,162));
        var SubBrush=new SolidColorBrush(ColorHelper.FromArgb(255,240,120,120));

        if(this.ViewportEdit.Mode==DccViewportEditMode.Sculpt){
            // 基準球中心＋各スカルプトストロークを 3D 投影描画
            if(this.ProjectViewportPoint(this.ViewportEdit.AnchorOrigin) is { } CenterPt){
                AddRing(this.DccViewportOverlay,CenterPt,34,SoftBrush,1.5);
            }
            foreach(var Stroke in this.ViewportEdit.SculptStrokes){
                var World=this.ViewportEdit.AnchorOrigin+new Vector3(
                    Stroke.NormalizedCenter.X*2.4f-1.2f,
                    Stroke.NormalizedCenter.Y*2.4f-1.2f,
                    Stroke.NormalizedCenter.Z*2.4f-1.2f);
                if(this.ProjectViewportPoint(World) is { } Pt){
                    AddDot(this.DccViewportOverlay,Pt,10,Stroke.Subtract?SubBrush:AccentBrush);
                }
            }
            if(this.ViewportEdit.LastHitWorld is { } Hit&&this.ProjectViewportPoint(Hit) is { } HitPt){
                AddRing(this.DccViewportOverlay,HitPt,18,HighlightBrush,2);
            }
        }else if(this.ViewportEdit.Mode==DccViewportEditMode.Curve3D){
            var Points=this.ViewportEdit.CurveControlPoints;
            Point? Prev=null;
            for(var I=0;I<Points.Count;I++){
                var Pt=this.ProjectViewportPoint(Points[I]);
                if(Pt is { } Cur){
                    if(Prev is { } P){
                        AddLine(this.DccViewportOverlay,P,Cur,AccentBrush,2.5);
                    }
                    var IsSelected=I==this.ViewportEdit.SelectedCurveIndex;
                    AddDot(this.DccViewportOverlay,Cur,IsSelected?13:10,IsSelected?HighlightBrush:SoftBrush);
                }
                Prev=Pt;
            }
        }else if(this.ViewportEdit.Mode==DccViewportEditMode.BoneRig){
            foreach(var Bone in this.ViewportEdit.GetBoneOverlays()){
                var HeadPt=this.ProjectViewportPoint(Bone.Head);
                var TailPt=this.ProjectViewportPoint(Bone.Tail);
                if(HeadPt is { } A&&TailPt is { } B){
                    AddLine(this.DccViewportOverlay,A,B,Bone.Selected?HighlightBrush:BoneBrush,Bone.Selected?3.5:2.5);
                    AddDot(this.DccViewportOverlay,A,6,SoftBrush);
                    AddDot(this.DccViewportOverlay,B,Bone.Selected?11:8,Bone.Selected?HighlightBrush:AccentBrush);
                }
            }
        }
    }

    private Point? ProjectViewportPoint(Vector3 World){
        if(this.NavigationPreview.ProjectStagePoint(World.X,World.Y,World.Z) is { } Projected){
            return Projected;
        }
        // ヘッドレス等で ActualWidth が十分でない場合の安全な簡易投影フォールバック
        var W=this.DccViewportOverlay.ActualWidth;
        var H=this.DccViewportOverlay.ActualHeight;
        if(W<=0||H<=0){return null;}
        var Local=World-this.ViewportEdit.AnchorOrigin;
        var X=W*0.5+Local.X*120.0;
        var Y=H*0.5-Local.Y*120.0;
        return new Point(Math.Clamp(X,8,W-8),Math.Clamp(Y,8,H-8));
    }

    private static void AddLine(Canvas Host,Point A,Point B,Brush Stroke,double Thickness){
        Host.Children.Add(new Line{X1=A.X,Y1=A.Y,X2=B.X,Y2=B.Y,Stroke=Stroke,StrokeThickness=Thickness});
    }

    private static void AddDot(Canvas Host,Point At,double Size,Brush Fill){
        var Dot=new Ellipse{Width=Size,Height=Size,Fill=Fill,Stroke=Ui.Brush("UiVoid"),StrokeThickness=1.5};
        Canvas.SetLeft(Dot,At.X-Size*0.5);
        Canvas.SetTop(Dot,At.Y-Size*0.5);
        Host.Children.Add(Dot);
    }

    private static void AddRing(Canvas Host,Point At,double Size,Brush Stroke,double Thickness){
        var Ring=new Ellipse{Width=Size,Height=Size,Stroke=Stroke,StrokeThickness=Thickness};
        Canvas.SetLeft(Ring,At.X-Size*0.5);
        Canvas.SetTop(Ring,At.Y-Size*0.5);
        Host.Children.Add(Ring);
    }
}
