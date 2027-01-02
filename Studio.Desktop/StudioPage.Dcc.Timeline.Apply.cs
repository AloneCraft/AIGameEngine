using AIGameEngine.Authoring.Dcc;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>会話、実写演技、カメラワークの画面と、タイムラインやシーンとのつなぎ。</summary>
public sealed partial class StudioPage{
    private DccCapturePane CreateCapturePane(){
        var Mine=this.Dcc;
        return new(this.CurrentGameDirectory,this.ReadOpenScene,()=>Mine.Timeline,()=>this.TimelineTick,this.TimelinePlayerIn,this.ShowAppliedTimeline,this.ApplyDialogueToTimeline,Text=>this.Status.Text=Text,()=>this.DccFilesWritten(T("実写演技・会話の保存","Save performance/dialogue capture","Guardar actuación/diálogo","保存实拍表演·对话","실제 연기·대화 저장")));
    }

    private void ShowAppliedTimeline(string What,string Summary){
        this.TimelineSelection=null;
        this.TimelineEdited(What);
        this.CloseSheets();
        this.SetCenter(Center.Timeline);
        this.TimelineSummary.Text=Summary+T(" · まだ保存していません。「保存して置く」で、ゲームで流れるようになります。"," · Not saved yet. “Save and place” makes it play in the game."," · Sin guardar aún. Con «Guardar y colocar» se reproducirá en el juego."," · 尚未保存。用“保存并放置”后即可在游戏中播放。"," · 아직 저장하지 않았습니다. “저장하고 놓기”를 하면 게임에서 재생됩니다.");
    }

    /// <summary>会話から作った演出に替える。ファイルには書かず、まだ使っていない名前を付ける。</summary>
    private void ApplyDialogueToTimeline(DccDialogueCutsceneResult Cutscene){
        var Name=DccRecipeFiles.FreeName(this.CurrentGameDirectory(),DccTimelineDocument.Folder,DccTimelineDocument.Suffix,Cutscene.Sequence.SequenceId);
        Cutscene.Document.Rename(Name);
        (Cutscene.Document.VideoWidth,Cutscene.Document.VideoHeight)=(this.Timeline.VideoWidth,this.Timeline.VideoHeight);
        this.Dcc.Timeline=Cutscene.Document;
        this.ChosenPlayer=null;
        this.ShowTimelineDocument();
        this.Dcc.TimelineBar!.StartAs(Name);
        this.ShowAppliedTimeline(T("会話から演出を作成: ","Created a sequence from dialogue: ","Secuencia creada a partir del diálogo: ","根据对话生成演出：","대화로 연출 생성: ")+Name,Cutscene.Summary);
    }

    /// <summary>カメラワークを保存し、シーンを開いていれば、ゲームで流れる演出として置く。</summary>
    private (DccSavedAssetResult Saved,string Where) SaveCameraToScene(DccCinematicCameraRecipe Recipe){
        var Directory=this.CurrentGameDirectory();
        DccSavedAssetResult? Saved=null;
        IReadOnlyList<string> Notes=[];
        var Where=T("シーンに置きました。Ctrl+S でシーンも保存してください。","Placed in the scene. Save the scene too with Ctrl+S.","Colocado en la escena. Guarda también la escena con Ctrl+S.","已放入场景。请用 Ctrl+S 保存场景。","씬에 놓았습니다. Ctrl+S로 씬도 저장하세요.");
        if(!this.PlaceInOpenScene(T($"カメラワーク「{Recipe.Name}」",$"Camera work “{Recipe.Name}”",$"Cámara «{Recipe.Name}»",$"运镜“{Recipe.Name}”",$"카메라워크 “{Recipe.Name}”"),DccCinematicCameraRecipe.Folder,Scene=>{
            var (Written,Placed)=DccAssetBridge.PlaceCinematicCamera(Directory,Recipe,Scene);
            (Saved,Notes)=(Written,Placed.Notes);
            return (Placed.Text,Placed.Id);
        })){
            Saved=DccAssetBridge.SaveCinematicCameraAsset(Directory,Recipe);
            Where=T("シーンを開いていないため、編集データだけを保存しました。","Only the editing data was saved because no scene is open.","Solo se guardaron los datos de edición: no hay escena abierta.","未打开场景，仅保存了编辑数据。","씬이 열려 있지 않아 편집 데이터만 저장했습니다.");
        }
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Camera",T($"カメラワーク保存: {Recipe.Name}",$"Save camera work: {Recipe.Name}",$"Guardar trabajo de cámara: {Recipe.Name}",$"保存运镜：{Recipe.Name}",$"카메라 워크 저장: {Recipe.Name}"),"Author",new Dictionary<string,string>{["LastAsset"]=Saved!.RelativePath});
        return (Saved,Joined(Where,Notes));
    }
}
