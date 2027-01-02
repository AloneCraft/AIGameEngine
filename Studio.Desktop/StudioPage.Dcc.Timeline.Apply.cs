using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.Studio;

/// <summary>会話、実写演技、カメラワークの画面と、タイムラインやシーンとのつなぎ。</summary>
public sealed partial class StudioPage{
    private DccCapturePane CreateCapturePane(){
        var Mine=this.Dcc;
        return new(this.CurrentGameDirectory,this.ReadOpenScene,()=>Mine.Timeline,()=>this.TimelineTick,this.TimelinePlayerIn,this.ShowAppliedTimeline,this.ApplyDialogueToTimeline,Text=>this.Status.Text=Text,()=>this.DccFilesWritten("実写演技・会話の保存"));
    }

    private void ShowAppliedTimeline(string What,string Summary){
        this.TimelineSelection=null;
        this.TimelineEdited(What);
        this.CloseSheets();
        this.SetCenter(Center.Timeline);
        this.TimelineSummary.Text=Summary+" · まだ保存していません。「保存して置く」で、ゲームで流れるようになります。";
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
        this.ShowAppliedTimeline("会話から演出を作成: "+Name,Cutscene.Summary);
    }

    /// <summary>カメラワークを保存し、シーンを開いていれば、ゲームで流れる演出として置く。</summary>
    private (DccSavedAssetResult Saved,string Where) SaveCameraToScene(DccCinematicCameraRecipe Recipe){
        var Directory=this.CurrentGameDirectory();
        DccSavedAssetResult? Saved=null;
        IReadOnlyList<string> Notes=[];
        var Where="シーンに置きました。Ctrl+S でシーンも保存してください。";
        if(!this.PlaceInOpenScene($"カメラワーク「{Recipe.Name}」",DccCinematicCameraRecipe.Folder,Scene=>{
            var (Written,Placed)=DccAssetBridge.PlaceCinematicCamera(Directory,Recipe,Scene);
            (Saved,Notes)=(Written,Placed.Notes);
            return (Placed.Text,Placed.Id);
        })){
            Saved=DccAssetBridge.SaveCinematicCameraAsset(Directory,Recipe);
            Where="シーンを開いていないため、編集データだけを保存しました。";
        }
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Camera",$"カメラワーク保存: {Recipe.Name}","Author",new Dictionary<string,string>{["LastAsset"]=Saved!.RelativePath});
        return (Saved,Joined(Where,Notes));
    }
}
