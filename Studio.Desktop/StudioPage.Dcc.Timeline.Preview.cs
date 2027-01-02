using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Runtime.Behaviour;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>その時刻の値を 3D 画面に見せる。シーンの値は変えない。</summary>
public sealed partial class StudioPage{
    /// <summary>今見せている物。<c>Base</c> は元のシーンの文、<c>Applied</c> は時刻の値を入れた文、<c>Expanded</c> はそれを展開した文。</summary>
    private (string Base,string Applied,string Expanded)? TimelineInScene;
    private Document? TimelineGizmoScene;
    private bool TimelineShowing,TimelineShowAgain;
    /// <summary>カットのカメラで見る前の視点。</summary>
    private (Vector3 Position,float Yaw,float Pitch)? ViewBeforeCut;

    private void ToggleTimelineSync(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.TimelineCameraToggle.IsChecked==true&&this.Timeline.CameraCuts.Count==0){
            this.TimelineCameraToggle.IsChecked=false;
            throw new InvalidOperationException(T("カットがありません。「カット」でカメラを足してください。","There are no cuts. Add a camera with “Cut”.","No hay planos. Añade una cámara con «Plano».","没有镜头。请用“镜头”添加相机。","컷이 없습니다. “컷”에서 카메라를 추가하세요."));
        }
        this.ShowTimelineInScene();
    });

    /// <summary>ゲームと同じ表示に渡す文。タイムラインの値を見せていなければ null。</summary>
    private string? TimelineSceneFor(string Scene){
        if(this.TimelineInScene is {} Shown&&Shown.Base==Scene){return Shown.Expanded;}
        return null;
    }

    /// <summary>3D 画面に出ている値のシーン。時刻の値を見せていなければ null。シーンを直した後は、直した値を使うので null になる。</summary>
    private string? ShownSceneText(){
        if(this.TimelineInScene is {} Shown&&this.ReadOpenScene()==Shown.Base){return Shown.Applied;}
        return null;
    }

    /// <summary>3D 画面を今の時刻に合わせる。続けて呼ばれたら、動いている処理の後に最後の時刻だけを行う。</summary>
    private async void ShowTimelineInScene(){
        this.TimelineShowAgain=true;
        if(this.TimelineShowing){return;}
        this.TimelineShowing=true;
        try{
            while(this.TimelineShowAgain){
                this.TimelineShowAgain=false;
                await this.ShowTimelineOnce();
            }
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.ClearTimelineInScene();
            this.Status.Text=T("3D 画面に時刻の値を出せません。","Can't apply the values at this time to the 3D view.","No se pueden aplicar los valores de este instante a la vista 3D.","无法在 3D 画面显示该时刻的值。","3D 화면에 그 시각의 값을 보일 수 없습니다.")+Error.Message;
        }finally{this.TimelineShowing=false;}
    }

    private async Task ShowTimelineOnce(){
        if(this.TimelineSyncToggle.IsChecked!=true||this.Timeline.IsEmpty||this.ViewportDocument is not {} Scene||this.Game is not {} Name){
            this.ClearTimelineInScene();
            return;
        }
        var Directory=this.Workspace.GameDirectory(Name);
        var Assets=this.Workspace.TemplateAssetDirectory(Name);
        // 裏で計算する間に編集されてもよいように、写しを使う。まだキーにしていない値は、写しだけに入れる。
        var Shown=this.TimelineWith(this.GatherDrafts(Scene),Scene.Text);
        this.ShowTimelineValues();
        var (Json,Tick,Edited)=(DccTimelineRuntime.Export(Shown).Json,this.TimelineTick,DccTimelineDocument.ReadJson(Shown.ToJson()).Sequence);
        var Player=this.TimelinePlayerIn(Scene.Text);
        // ゲームと同じ表示が出ている間は、軽い表示の形を作らない。
        var Light=this.RunningView==null||this.ViewHidden;
        var (Moment,Expanded,Geometry)=await Task.Run(()=>{
            var Now=DccTimelineMoment.At(Scene.Text,Edited,SequenceAsset.Parse(Json),DccTimelineMoment.FeelCues(Edited,Directory),Tick,Player);
            var Whole=SceneComposition.Expand(Now.SceneText,Directory);
            ScenePreviewGeometry? Shape=null;
            if(Light){Shape=ScenePreviewGeometry.Read(Whole,Directory,Assets,this.Lifetime.Token);}
            return (Now,Whole,Shape);
        });
        // 待つ間にシーンを直したか、ゲームを替えた。直した値を見せるため、時刻の値は出さない。
        if(this.ViewportDocument!=Scene){return;}
        this.TimelineInScene=(Scene.Text,Moment.SceneText,Expanded);
        this.TimelineGizmoScene=Scene with{Text=Moment.SceneText};
        if(Geometry!=null){this.NavigationPreview.ShowScene(Geometry,false);}
        else if(this.DragGizmo==null){this.NavigationPreview.Preview(null);}
        this.LookThroughCut(Moment.Camera);
        this.ShowTimelineLook(DccLookdevScene.Timeline(Moment.Values));
        this.ApplyLook();
        this.ShowFeel(Moment.Feel);
        this.DrawGizmo();
    }

    /// <summary>シーンを直した後に、時刻の値をもう一度重ねる。タイムラインを見せていなければ、直した値のままにする。</summary>
    private void ShowTimelineAfterEdit(){
        if(this.TimelineSyncToggle.IsChecked==true&&!this.Timeline.IsEmpty&&this.Docks.IsShown(TimelinePane)){this.ShowTimelineInScene();}
    }

    private void LookThroughCut((Vector3 Position,Quaternion Rotation,float FovDegrees)? Camera){
        if(this.TimelineCameraToggle.IsChecked!=true||Camera is not {} Eye){
            this.LeaveCut();
            return;
        }
        var Forward=Vector3.Transform(Vector3.UnitZ,Eye.Rotation);
        var Before=this.NavigationPreview.LookFrom(Eye.Position,MathF.Atan2(Forward.X,Forward.Z),-MathF.Asin(Math.Clamp(Forward.Y,-1f,1f)));
        this.ViewBeforeCut??=Before;
        this.NavigationPreview.ApplyTimelinePreview(Eye.FovDegrees,null);
    }

    private void LeaveCut(){
        if(this.ViewBeforeCut is not {} Back){return;}
        this.ViewBeforeCut=null;
        this.NavigationPreview.LookFrom(Back.Position,Back.Yaw,Back.Pitch);
        this.NavigationPreview.ResetTimelinePreview();
    }

    private void ClearTimelineInScene(){
        this.LeaveCut();
        this.ShowFeel(null);
        this.ShowTimelineLook(null);
        if(this.TimelineInScene==null){return;}
        this.TimelineInScene=null;
        this.TimelineGizmoScene=null;
        this.ApplyLook();
        if(this.SceneGeometry!=null){this.NavigationPreview.ShowScene(this.SceneGeometry,false);}
        this.NavigationPreview.Invalidate();
    }
}
