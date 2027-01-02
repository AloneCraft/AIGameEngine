using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>3D 画面にだけ重ねる、空・霧・露出と手触り。シーンの文は変えない。</summary>
public sealed partial class StudioPage{
    /// <summary>道具の画面で選んでいる見た目。画面を閉じると消える。</summary>
    private SceneEnvironment? ToolLook;
    /// <summary>タイムラインの今の時点の見た目。</summary>
    private SceneEnvironment? TimelineLook;
    private (string Source,SceneEnvironment Look,string Text,bool Reshaped)? AppliedLook;
    private bool LookWorking;
    private Border? FlashCover;

    private SceneEnvironment? WantedLook=>this.TimelineLook??this.ToolLook;

    private void ShowToolLook(SceneEnvironment? Look){
        if(this.ToolLook==Look){return;}
        this.ToolLook=Look;
        this.ApplyLook();
    }
    private void ShowTimelineLook(SceneEnvironment? Look){
        if(this.TimelineLook==Look){return;}
        this.TimelineLook=Look;
        this.ApplyLook();
    }
    /// <summary>「ゲームと同じ表示」に渡す文。シーンにない部品が要るときは、元の文のままにする。</summary>
    private string WithLook(string Expanded)=>
        this.AppliedLook is {Reshaped:false} Applied&&Applied.Source==Expanded?Applied.Text:Expanded;
    private string LookNotice()=>
        this.AppliedLook is {Reshaped:true}?T("この見た目は、まだシーンにない部品を使うので、軽い表示で出します。シーンに保存すると、ゲームと同じ表示になります。","This look uses parts not yet in the scene, so it is shown in light mode. Save it to the scene to see it as in the game.","Este aspecto usa partes que aún no están en la escena; se muestra en vista ligera. Guárdalo en la escena para verlo como en el juego.","此外观使用了场景中尚无的部件，以轻量显示呈现。保存到场景后即与游戏显示一致。","이 외형은 아직 씬에 없는 부품을 사용하므로 가벼운 표시로 보여 줍니다. 씬에 저장하면 게임과 같게 표시됩니다."):"";

    /// <summary>つまみを動かす間に続けて呼ばれても、途中の分は飛ばし、最後の分を必ず出す。</summary>
    private async void ApplyLook(){
        if(this.LookWorking){return;}
        this.LookWorking=true;
        try{
            while(!this.Lifetime.IsCancellationRequested){
                if(this.WantedLook is not {} Look||this.ViewportDocument is not {} Scene){
                    if(this.AppliedLook!=null){this.EndLook();}
                    return;
                }
                var Source=this.TimelineSceneFor(Scene.Text)??this.ExpandScene(Scene.Text);
                if(this.AppliedLook is {} Done&&Done.Look==Look&&Done.Source==Source){return;}
                var (Text,Lights,Reshaped)=await Task.Run(()=>{
                    var Changed=SceneEditing.SetEnvironment(Scene with{Text=Source},Look).Text;
                    return (Changed,DccLookdevScene.Lights(Changed,Look.Sun!=null,this.Lifetime.Token),SceneShape.Of(Changed)!=SceneShape.Of(Source));
                },this.Lifetime.Token);
                if(this.WantedLook==null){continue;}
                this.AppliedLook=(Source,Look,Text,Reshaped);
                this.NavigationPreview.ShowLook(Lights);
                this.ShowViewState();
            }
        }catch(OperationCanceledException){}
        catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.EndLook();
            this.Status.Text=T("3D 画面に見た目を出せません。","Cannot show the look in the 3D view. ","No se puede mostrar el aspecto en la vista 3D. ","无法在 3D 画面中显示外观。","3D 화면에 외형을 표시할 수 없습니다. ")+Error.Message;
        }finally{this.LookWorking=false;}
    }
    private void EndLook(){
        this.AppliedLook=null;
        this.NavigationPreview.ShowLook(null);
        this.ShowViewState();
    }

    /// <summary>手触りの揺れと光りを、3D 画面に出す。</summary>
    private void ShowFeel(DccGameFeelMoment? Moment){
        this.NavigationPreview.Shake=Moment==null?Vector2.Zero:new(Moment.ShakeX,Moment.ShakeY);
        var Flash=Moment?.Flash??0;
        if(Flash<=0){
            if(this.FlashCover is {} Shown){Shown.Visibility=Visibility.Collapsed;}
            return;
        }
        if(this.FlashCover==null){
            if(this.MainViewport.Parent is not Panel Around){return;}
            this.FlashCover=new Border{Background=new SolidColorBrush(Microsoft.UI.Colors.White),IsHitTestVisible=false};
            Around.Children.Insert(Around.Children.IndexOf(this.MainViewport)+1,this.FlashCover);
        }
        this.FlashCover.Opacity=Flash;
        this.FlashCover.Visibility=Visibility.Visible;
    }
}
