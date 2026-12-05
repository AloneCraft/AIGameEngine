using AIGameEngine.Authoring;
namespace AIGameEngine.Studio;
public sealed partial class StudioPage{
    private readonly SceneEditHistory SceneHistory=new();
    private void SetSceneHistoryScope(string?Path){
        string?シーンのパス=null;
        if(Path is not null&&IsScenePath(Path)){
            シーンのパス=Path;
        }
        this.SceneHistory.Open(this.Game,シーンのパス);
    }
    private void RecordSceneEdit(Document Before,string After,string?Selection){
        this.SetSceneHistoryScope(Before.Path);
        this.SceneHistory.Record(Before.Text,After,this.ActiveNodeId,Selection);
    }
    private void UpdateDocumentState(){
        this.UpdateWorkTab();
        var Scene=this.Current is{}Doc&&IsScenePath(Doc.Path);
        this.UndoSceneButton.IsEnabled=Scene&&(this.InspectorDirty||this.SceneHistory.CanUndo(this.Code.Text));
        this.RedoSceneButton.IsEnabled=Scene&&!this.InspectorDirty&&this.SceneHistory.CanRedo(this.Code.Text);
    }
    private void UndoSceneEdit(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.ReplaySceneEdit(false));
    private void RedoSceneEdit(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.ReplaySceneEdit(true));
    private void ReplaySceneEdit(bool Redo){
        if(this.Current is not{}Scene||!IsScenePath(Scene.Path)){return;}
        this.FlushInspector();
        if(this.SceneHistory.Move(this.Code.Text,Redo)is not{}Draft){this.UpdateDocumentState();return;}
        this.ShowSceneDraft(Scene,Draft.Text,Draft.Selection);
        if(Redo){
            this.Status.Text="シーン編集をやり直しました";
        }else{
            this.Status.Text="シーン編集を元に戻しました";
        }
    }
}
