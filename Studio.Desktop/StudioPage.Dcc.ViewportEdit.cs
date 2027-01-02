using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using SkiaSharp;
using Windows.Foundation;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>直接編集の、種類ごとの名前と保存先。</summary>
internal sealed record DccViewportEditBars(DccRecipeBar Clay,DccRecipeBar Curve,DccRecipeBar Pose);

/// <summary>
/// 3D ビューポート直接編集（In-Viewport スカルプト・3D カーブ・17 ボーン操作）の UI 接続と 3D オーバーレイ投影。
/// </summary>
public sealed partial class StudioPage{
    private DccViewportEditSession ViewportEdit=>this.Dcc.ViewportEdit;
    private DccViewportEditBars ViewportBars=>this.Dcc.ViewportEditBars??=this.MakeViewportEditBars();
    private DccMeshData? ViewportEditMesh;
    private DccViewportEditSession? ViewportMeshOwner;
    private bool ViewportEditDragging;

    internal bool IsViewportDirectEditing=>this.ViewportEdit.Mode!=DccViewportEditMode.None;

    private void StartViewportDirectEdit(DccViewportEditMode Mode){
        _=this.CurrentGameDirectory();
        this.CloseSheets();
        this.SetCenter(Center.Scene);
        if(!this.ViewportEdit.HasEdits){this.ViewportEdit.AnchorOrigin=this.NewShapePlace();}
        this.ViewportEdit.SetMode(Mode);
        this.ShowViewportEdit();
    }

    /// <summary>新しく作る物は、シーンの中央に置く。中央が見えていなければ、見ている先に置く。</summary>
    private Vector3 NewShapePlace(){
        if(this.SceneGeometry is {} Scene){
            var Middle=Scene.Center+new Vector3(0f,0.6f,0f);
            if(this.NavigationPreview.ProjectStagePoint(Middle.X,Middle.Y,Middle.Z)!=null){return Middle;}
        }
        var (Position,Rotation)=this.NavigationPreview.ViewPose;
        return Position+Vector3.Transform(Vector3.UnitZ,Rotation)*4f;
    }

    private DccViewportEditBars MakeViewportEditBars(){
        void Report(string Text)=>this.Status.Text=Text;
        DccRecipeBar Shape(string Label,string Name,DccViewportEditMode Mode)=>new(Label,this.CurrentGameDirectory,DccShapeRecipe.Folder,DccShapeRecipe.Suffix,Name,
            Json=>this.OpenViewportShape(Json,Mode),()=>this.NewViewportEdit(Mode),Report){Width=UiScale.Size(210)};
        return new(
            Shape(T("粘土","Clay","Arcilla","黏土","점토"),"ViewportSculpt",DccViewportEditMode.Sculpt),
            Shape(T("カーブ","Curve","Curva","曲线","커브"),"ViewportCurve",DccViewportEditMode.Curve3D),
            new(T("姿勢","Pose","Pose","姿势","자세"),this.CurrentGameDirectory,DccPoseRecipe.Folder,DccPoseRecipe.Suffix,"ViewportPose",Json=>{
                this.ViewportEdit.Open(DccPoseRecipe.ReadJson(Json));
                this.ShowViewportEdit();
            },()=>this.NewViewportEdit(DccViewportEditMode.BoneRig),Report){Width=UiScale.Size(210)});
    }

    private DccRecipeBar ActiveViewportBar(){
        if(this.ViewportEdit.Mode==DccViewportEditMode.Curve3D){return this.ViewportBars.Curve;}
        if(this.ViewportEdit.Mode==DccViewportEditMode.BoneRig){return this.ViewportBars.Pose;}
        return this.ViewportBars.Clay;
    }

    /// <summary>保存した形を開く。シーンに置いてあれば、動かした先の場所で編集する。</summary>
    private void OpenViewportShape(string Json,DccViewportEditMode Mode){
        var Recipe=DccShapeRecipe.ReadJson(Json);
        if(Recipe.Kind==DccShapeKind.Curve&&Mode!=DccViewportEditMode.Curve3D){throw new InvalidOperationException(T($"「{Recipe.Name}」はカーブです。「3Dカーブ」に切り替えて開いてください。",$"“{Recipe.Name}” is a curve. Switch to “3D curve” and open it.",$"«{Recipe.Name}» es una curva. Cambia a «Curva 3D» y ábrela.",$"“{Recipe.Name}”是曲线。请切换到“3D 曲线”后打开。",$"“{Recipe.Name}”은(는) 커브입니다. “3D 커브”로 바꿔 여세요."));}
        if(Recipe.Kind==DccShapeKind.Sculpt&&Mode!=DccViewportEditMode.Sculpt){throw new InvalidOperationException(T($"「{Recipe.Name}」は粘土です。「粘土」に切り替えて開いてください。",$"“{Recipe.Name}” is clay. Switch to “Clay” and open it.",$"«{Recipe.Name}» es arcilla. Cambia a «Arcilla» y ábrela.",$"“{Recipe.Name}”是黏土。请切换到“黏土”后打开。",$"“{Recipe.Name}”은(는) 점토입니다. “점토”로 바꿔 여세요."));}
        this.ViewportEdit.Open(Recipe);
        if(this.Current is {} Doc&&IsScenePath(Doc.Path)&&SceneEditing.PlaceOf(this.SceneForEdit(),DccAssetBridge.ShapeModelPath(Recipe.Name)) is {} Place){
            this.ViewportEdit.AnchorOrigin=new((float)Place.R,(float)Place.U,(float)Place.F);
        }
        this.ShowViewportEdit();
    }

    private void NewViewportEdit(DccViewportEditMode Mode){
        this.ViewportEdit.SetMode(Mode);
        this.ViewportEdit.ResetCurrentMode();
        if(!this.ViewportEdit.HasEdits){this.ViewportEdit.AnchorOrigin=this.NewShapePlace();}
        this.ShowViewportEdit();
    }

    private void ShowViewportEdit(){
        this.ViewportEditMesh=null;
        this.SyncViewportEditUi();
        this.DrawViewportDirectEditOverlay();
        this.Status.Text=this.ViewportEdit.BuildSummary();
    }

    private void ViewportEdited(){
        this.ActiveViewportBar().MarkChanged();
        this.ViewportEditMesh=null;
        this.DrawViewportDirectEditOverlay();
        this.ViewportEditInfoText.Text=this.ViewportEdit.BuildSummary();
        this.Status.Text=this.ViewportEditInfoText.Text;
    }

    private void ExitViewportDirectEdit(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        this.ViewportEditDragging=false;
        this.ViewportEdit.SetMode(DccViewportEditMode.None);
        this.SyncViewportEditUi();
        this.DrawViewportDirectEditOverlay();
        this.Status.Text=T("直接編集を終えました。編集は、もう一度開くと続きから使えます。","Direct editing finished. Open it again to continue.","Edición directa terminada. Vuelve a abrirla para continuar.","已结束直接编辑。再次打开可继续编辑。","직접 편집을 마쳤습니다. 다시 열면 이어서 편집할 수 있습니다.");
    });

    private void SelectViewportEditSculpt(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.StartViewportDirectEdit(DccViewportEditMode.Sculpt));
    private void SelectViewportEditCurve(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.StartViewportDirectEdit(DccViewportEditMode.Curve3D));
    private void SelectViewportEditBone(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.StartViewportDirectEdit(DccViewportEditMode.BoneRig));

    private void ToggleViewportSculptSubtract(object Sender,RoutedEventArgs Args){
        this.ViewportEdit.SculptSubtract=this.ViewportSculptSubToggle.IsChecked==true;
        Ui.SetLabel(this.ViewportSculptSubToggle,this.ViewportEdit.SculptSubtract?T("削る","Carve","Tallar","削减","깎기"):T("盛る","Build up","Añadir","堆叠","쌓기"));
        this.Status.Text=this.ViewportEdit.BuildSummary();
    }

    private void UndoViewportDirectEdit(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.ViewportEdit.Mode==DccViewportEditMode.Curve3D){
            if(!this.ViewportEdit.RemoveCurvePoint()){throw new InvalidOperationException(T("管には 2 つの点が要ります。これ以上は消せません。","A tube needs 2 points. No more can be deleted.","Un tubo necesita 2 puntos. No se pueden borrar más.","管道需要 2 个点，无法继续删除。","관에는 점 2개가 필요합니다. 더 지울 수 없습니다."));}
        }else if(!this.ViewportEdit.UndoStrokes()){throw new InvalidOperationException(T("戻せる跡はありません。","No strokes left to undo.","No quedan trazos que deshacer.","没有可撤销的笔画。","되돌릴 획이 없습니다."));}
        this.ViewportEdited();
    });

    private void ResetViewportDirectEdit(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        this.ViewportEdit.ResetCurrentMode();
        this.ViewportEdited();
    });

    private void SaveViewportDirectEditToScene(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.ActiveViewportBar().Save(Name=>{
        if(this.ViewportEdit.Mode==DccViewportEditMode.BoneRig){
            var Pose=DccAssetBridge.SavePoseAsset(this.CurrentGameDirectory(),this.ViewportEdit.ToPose(Name));
            this.RefreshFilesIfOpen();
            this.RecordDccHistory("ViewportEdit",T("姿勢の保存: ","Save pose: ","Guardar pose: ","保存姿势：","자세 저장: ")+Name,"Author",new Dictionary<string,string>{["LastAsset"]=Pose.RelativePath});
            this.Status.Text=T($"姿勢を保存しました · {Pose.RelativePath}。続きから直せますが、ゲームの動きとしてはまだ使えません",$"Pose saved · {Pose.RelativePath}. You can keep editing it, but it can't be used as game motion yet",$"Pose guardada · {Pose.RelativePath}. Puedes seguir editándola, pero aún no sirve como animación del juego",$"姿势已保存 · {Pose.RelativePath}。可继续修改，但尚不能用作游戏动作",$"자세를 저장했습니다 · {Pose.RelativePath}. 이어서 고칠 수 있지만 아직 게임 동작으로는 쓸 수 없습니다");
            return;
        }
        var (Saved,Placed)=this.SaveShapeToScene(this.ViewportEdit.ToShape(Name));
        if(Placed){this.Status.Text=T($"保存し、編集した場所に当たり付きで置きました · {Saved.SidecarRelativePaths[0]}",$"Saved and placed with collision where you edited · {Saved.SidecarRelativePaths[0]}",$"Guardado y colocado con colisión donde lo editaste · {Saved.SidecarRelativePaths[0]}",$"已保存，并带碰撞体放在编辑位置 · {Saved.SidecarRelativePaths[0]}",$"저장하고 편집한 위치에 충돌 판정과 함께 놓았습니다 · {Saved.SidecarRelativePaths[0]}");}
        else{this.Status.Text=T($"保存しました。シーンを開いていないので、まだ置いていません · {Saved.SidecarRelativePaths[0]}",$"Saved. Not placed yet because no scene is open · {Saved.SidecarRelativePaths[0]}",$"Guardado. Aún sin colocar: no hay escena abierta · {Saved.SidecarRelativePaths[0]}",$"已保存。未打开场景，尚未放置 · {Saved.SidecarRelativePaths[0]}",$"저장했습니다. 씬이 열려 있지 않아 아직 놓지 않았습니다 · {Saved.SidecarRelativePaths[0]}");}
    }));

    private void SyncViewportEditUi(){
        if(this.DccViewportEditBar==null){return;}
        var Mode=this.ViewportEdit.Mode;
        var IsClay=Mode==DccViewportEditMode.Sculpt;
        this.DccViewportEditBar.Visibility=Visibility.Collapsed;
        this.ViewportEditOptions.Children.Clear();
        if(!this.IsViewportDirectEditing){return;}
        this.DccViewportEditBar.Visibility=Visibility.Visible;
        this.ViewportEditSculptTab.IsChecked=IsClay;
        this.ViewportEditCurveTab.IsChecked=Mode==DccViewportEditMode.Curve3D;
        this.ViewportEditBoneTab.IsChecked=Mode==DccViewportEditMode.BoneRig;
        this.ViewportSculptSubToggle.IsChecked=this.ViewportEdit.SculptSubtract;
        this.ViewportSculptSubToggle.Visibility=Visibility.Collapsed;
        this.ViewportEditUndoButton.Visibility=Visibility.Visible;
        var Options=this.ViewportEditOptions.Children;
        Options.Add(this.ActiveViewportBar());
        void Add(string Label,double Min,double Max,double Value,Action<float> Change){
            var Made=DccPaneParts.Slider(Label,Min,Max,Value,Next=>{
                Change(Next);
                this.ViewportEdited();
            });
            Made.Width=UiScale.Size(120);
            Options.Add(Made);
        }
        if(IsClay){
            this.ViewportSculptSubToggle.Visibility=Visibility.Visible;
            Ui.SetLabel(this.ViewportEditUndoButton,T("1 つ戻す","Undo one","Deshacer uno","撤销一步","하나 되돌리기"));
            Add(T("太さ (m)","Size (m)","Grosor (m)","粗细 (m)","굵기 (m)"),0.05,0.6,this.ViewportEdit.SculptRadius,Value=>this.ViewportEdit.SculptRadius=Value);
            Add(T("強さ","Strength","Fuerza","强度","세기"),0.05,1,this.ViewportEdit.SculptStrength,Value=>this.ViewportEdit.SculptStrength=Value);
        }else if(Mode==DccViewportEditMode.Curve3D){
            Ui.SetLabel(this.ViewportEditUndoButton,T("点を消す","Delete point","Borrar punto","删除点","점 지우기"));
            Add(T("管の太さ (m)","Tube thickness (m)","Grosor del tubo (m)","管道粗细 (m)","관 굵기 (m)"),0.03,0.5,this.ViewportEdit.CurveRadius,Value=>this.ViewportEdit.CurveRadius=Value);
        }else{
            this.ViewportEditUndoButton.Visibility=Visibility.Collapsed;
            Add(T("身長 (m)","Height (m)","Estatura (m)","身高 (m)","키 (m)"),0.5,3,this.ViewportEdit.CharHeight,Value=>this.ViewportEdit.CharHeight=Value);
            Options.Add(DccPaneParts.Check(T("足を床に付ける","Feet on floor","Pies al suelo","脚贴地面","발을 바닥에 붙이기"),this.ViewportEdit.GroundFeet,Value=>{
                this.ViewportEdit.GroundFeet=Value;
                this.ViewportEdited();
            }));
        }
        this.ViewportEditInfoText.Text=this.ViewportEdit.BuildSummary();
    }

    private bool TryBeginViewportDirectEdit(PointerRoutedEventArgs Args,Point Position){
        if(!this.IsViewportDirectEditing){return false;}
        var (Origin,Direction)=this.NavigationPreview.PointerRay(Position);
        var (_,Rotation)=this.NavigationPreview.ViewPose;
        var Forward=Vector3.Transform(Vector3.UnitZ,Rotation);
        if(!this.ViewportEdit.TryBeginPointer(Origin,Direction,Forward)){return false;}
        this.ViewportEditDragging=true;
        this.NavigationPreview.InputHost.CapturePointer(Args.Pointer);
        this.ViewportEdited();
        Args.Handled=true;
        return true;
    }

    private bool TryMoveViewportDirectEdit(PointerRoutedEventArgs Args,Point Position){
        if(!this.ViewportEditDragging||!this.IsViewportDirectEditing){return false;}
        var (Origin,Direction)=this.NavigationPreview.PointerRay(Position);
        if(this.ViewportEdit.TryMovePointer(Origin,Direction)){this.ViewportEdited();}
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
        //ゲームを替えると、編集中の物も替わる
        if(this.IsViewportDirectEditing!=(this.DccViewportEditBar.Visibility==Visibility.Visible)){this.SyncViewportEditUi();}
        if(!this.IsViewportDirectEditing){
            this.DccViewportOverlay.Visibility=Visibility.Collapsed;
            return;
        }
        this.DccViewportOverlay.Visibility=Visibility.Visible;

        var AccentBrush=Ui.Brush("UiViolet");
        var SoftBrush=Ui.Brush("UiVioletSoft");
        var HighlightBrush=new SolidColorBrush(ColorHelper.FromArgb(255,246,214,104));
        var BoneBrush=new SolidColorBrush(ColorHelper.FromArgb(255,112,214,162));

        if(this.ViewportEdit.Mode!=DccViewportEditMode.BoneRig){this.DrawViewportEditShape();}
        if(this.ViewportEdit.Mode==DccViewportEditMode.Sculpt){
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

    private Point? ProjectViewportPoint(Vector3 World)=>this.NavigationPreview.ProjectStagePoint(World.X,World.Y,World.Z);

    /// <summary>編集中の形を、シーンの絵の上に重ねる。手前の物には隠れない。</summary>
    private void DrawViewportEditShape(){
        if(this.ViewportEditMesh==null||this.ViewportMeshOwner!=this.ViewportEdit){
            this.ViewportMeshOwner=this.ViewportEdit;
            if(!DccRecipeBar.Attempt(Text=>this.Status.Text=Text,()=>this.ViewportEditMesh=this.ViewportEdit.BuildCurrentMesh())){return;}
        }
        var Mesh=this.ViewportEditMesh!;
        var Anchor=this.ViewportEdit.AnchorOrigin;
        var (Left,Top,Right,Bottom)=(double.MaxValue,double.MaxValue,double.MinValue,double.MinValue);
        foreach(var Position in Mesh.Positions){
            var World=Position+Anchor;
            if(this.NavigationPreview.ProjectBeyondStage(World.X,World.Y,World.Z) is not {At:var At}){continue;}
            (Left,Top,Right,Bottom)=(Math.Min(Left,At.X),Math.Min(Top,At.Y),Math.Max(Right,At.X),Math.Max(Bottom,At.Y));
        }
        //絵は、画面に見えている分だけ、画面の画素に合わせて作る
        var Raster=this.XamlRoot?.RasterizationScale??1;
        Left=Math.Floor(Math.Max(Left,0)*Raster)/Raster;
        Top=Math.Floor(Math.Max(Top,0)*Raster)/Raster;
        var Width=(int)Math.Ceiling((Math.Min(Right,this.NavigationPreview.ActualWidth)-Left)*Raster);
        var Height=(int)Math.Ceiling((Math.Min(Bottom,this.NavigationPreview.ActualHeight)-Top)*Raster);
        if(Width<=0||Height<=0){return;}
        using var Bitmap=new SKBitmap(new SKImageInfo(Width,Height,SKColorType.Bgra8888,SKAlphaType.Premul));
        DccMeshPicture.DrawSmooth(Bitmap,(float)Raster,Canvas=>{
            Canvas.Clear(SKColors.Transparent);
            var Forward=Vector3.Transform(Vector3.UnitZ,this.NavigationPreview.ViewPose.Rotation);
            DccMeshPicture.Draw(Canvas,Mesh,Anchor,Forward,World=>{
                if(this.NavigationPreview.ProjectBeyondStage(World.X,World.Y,World.Z) is not {} Seen){return null;}
                return (new SKPoint((float)(Seen.At.X-Left),(float)(Seen.At.Y-Top)),Seen.Depth);
            });
        });
        var Picture=new Image{Source=ToBitmap(Bitmap),Width=Width/Raster,Height=Height/Raster,Opacity=0.88};
        Canvas.SetLeft(Picture,Left);
        Canvas.SetTop(Picture,Top);
        this.DccViewportOverlay.Children.Add(Picture);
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
