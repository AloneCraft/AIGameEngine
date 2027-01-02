using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls.Primitives;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>タイムラインの画面。演出を開き、時刻を動かし、保存してシーンに置く。</summary>
public sealed partial class StudioPage{
    private DispatcherQueueTimer? TimelineTimer;
    private long TimelineTick;
    private bool ShowingTimeline;

    private static string SecondsText(long Tick)=>T($"{Tick/(double)DccTimelineDocument.TickRate:0.00} 秒",$"{Tick/(double)DccTimelineDocument.TickRate:0.00} s",$"{Tick/(double)DccTimelineDocument.TickRate:0.00} s",$"{Tick/(double)DccTimelineDocument.TickRate:0.00} 秒",$"{Tick/(double)DccTimelineDocument.TickRate:0.00}초");

    /// <summary>今のゲームの演出を、最初から画面に並べる。ゲームを替えたとき、開いたとき、置き換えたときに呼ぶ。</summary>
    private void ShowTimelineDocument(){
        this.TimelineTick=0;
        this.TimelineSelection=null;
        this.DropDrafts();
        if(this.Dcc.TimelineBar==null){
            this.Dcc.TimelineBar=new DccRecipeBar(T("演出","Sequence","Secuencia","演出","연출"),this.CurrentGameDirectory,DccTimelineDocument.Folder,DccTimelineDocument.Suffix,T("演出","Sequence","Secuencia","演出","연출"),
                this.OpenTimeline,()=>this.ReplaceTimeline(new()),Text=>this.Status.Text=Text);
        }
        this.TimelineNameHost.Child=this.Dcc.TimelineBar;
        this.ShowTimelineSize();
        this.RefreshTimelineView();
    }

    private void OpenTimeline(string Json){
        this.ReplaceTimeline(DccTimelineDocument.ReadJson(Json));
        this.RecordDccHistory("Timeline",T($"演出を開く: {this.TimelineSequence.SequenceId}",$"Open sequence: {this.TimelineSequence.SequenceId}",$"Abrir secuencia: {this.TimelineSequence.SequenceId}",$"打开演出：{this.TimelineSequence.SequenceId}",$"연출 열기: {this.TimelineSequence.SequenceId}"));
    }

    /// <summary>保存してある中身か、空の演出に替える。</summary>
    private void ReplaceTimeline(DccTimelineDocument Next){
        this.Dcc.Timeline=Next;
        this.ChosenPlayer=null;
        this.Dcc.TimelineKept=Next.ToJson();
        this.Dcc.TimelineBar?.MarkKept();
        this.ShowTimelineDocument();
        this.ShowTimelineInScene();
        this.ShowUnsaved();
    }

    private void StopTimeline(){
        this.TimelineTimer?.Stop();
        this.TimelineTimer=null;
        this.VideoStop?.Cancel();
    }

    private void ShowTimeline(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        this.DccShell.SwitchTab(DccMainTab.Timeline);
        this.SetCenter(Center.Timeline);
        this.RefreshTimelineView();
    });

    private void ToggleTimelinePlayback(object Sender,RoutedEventArgs Args){
        if(this.TimelinePlayToggle.IsChecked==true){
            Ui.SetLabel(this.TimelinePlayToggle,T("停止","Stop","Detener","停止","정지"));
            if(this.TimelineTimer==null){
                this.TimelineTimer=this.DispatcherQueue.CreateTimer();
                this.TimelineTimer.Interval=TimeSpan.FromMilliseconds(33);
                this.TimelineTimer.Tick+=(_,_)=>{
                    var Next=this.TimelineTick+2;
                    if(Next>this.TimelineSequence.LengthTicks){Next=0;}
                    this.SetTimelineTick(Next);
                };
            }
            this.TimelineTimer.Start();
        }else{
            Ui.SetLabel(this.TimelinePlayToggle,T("再生","Play back","Reproducir","播放","재생"));
            this.TimelineTimer?.Stop();
        }
    }

    private void RewindTimeline(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        this.TimelineTimer?.Stop();
        this.TimelinePlayToggle.IsChecked=false;
        Ui.SetLabel(this.TimelinePlayToggle,T("再生","Play back","Reproducir","播放","재생"));
        this.SetTimelineTick(0);
    });

    private void TimelineScrubberChanged(object Sender,RangeBaseValueChangedEventArgs Args){
        if(this.ShowingTimeline){return;}
        this.SetTimelineTick((long)Math.Round(Args.NewValue));
    }

    private void TimelineLengthChanged(NumberBox Sender,NumberBoxValueChangedEventArgs Args){
        if(this.ShowingTimeline||double.IsNaN(Args.NewValue)){return;}
        DccRecipeBar.Attempt(Text=>this.Status.Text=Text,()=>{
            var Outside=DccTimelineEdits.SetLength(this.Timeline,Math.Max(1,(long)Math.Round(Args.NewValue*DccTimelineDocument.TickRate)));
            this.TimelineTick=Math.Min(this.TimelineTick,this.TimelineSequence.LengthTicks);
            this.TimelineEdited(T("長さを変更","Change length","Cambiar duración","更改时长","길이 변경"));
            this.TimelineSummary.Text=T($"長さを {SecondsText(this.TimelineSequence.LengthTicks)} にしました。",$"Length set to {SecondsText(this.TimelineSequence.LengthTicks)}.",$"Duración ajustada a {SecondsText(this.TimelineSequence.LengthTicks)}.",$"时长已设为 {SecondsText(this.TimelineSequence.LengthTicks)}。",$"길이를 {SecondsText(this.TimelineSequence.LengthTicks)}(으)로 했습니다.");
            if(Outside>0){this.TimelineSummary.Text+=T($"終わりより後ろに {Outside} 個の物があり、流れません。消していないので、長くすると戻ります。",$" {Outside} items are past the end and will not play. They are not deleted; lengthen to restore them.",$" Hay {Outside} elementos tras el final que no se reproducen. No se borraron; alarga para recuperarlos.",$"结束之后有 {Outside} 个项目不会播放。它们未被删除，延长后即可恢复。",$" 끝 뒤에 {Outside}개 항목이 있어 재생되지 않습니다. 지우지 않았으므로 늘리면 돌아옵니다.");}
        });
    }

    private void SetTimelineTick(long Tick){
        var Next=Math.Clamp(Tick,0,this.TimelineSequence.LengthTicks);
        if(Next!=this.TimelineTick){
            this.TimelineTick=Next;
            if(this.DropDrafts()){this.Status.Text=T("◇ を押していない変更は消えました。","Changes not keyed with ◇ were discarded.","Se perdieron los cambios no registrados con ◇.","未按 ◇ 记录的更改已丢失。","◇를 누르지 않은 변경은 사라졌습니다.");}
        }
        this.ShowTimelineTime();
        this.RedrawVisualTimeline();
        this.ShowTimelineInScene();
    }

    /// <summary>編集した後に呼ぶ。履歴に残し、保存していない印を付け、画面に出し直す。</summary>
    private void TimelineEdited(string What){
        this.RecordDccHistory("Timeline",What);
        this.TimelineEditorStale=true;
        this.RefreshTimelineView();
        this.ShowTimelineInScene();
        this.ShowUnsaved();
    }

    private void ShowTimelineTime(){
        this.ShowingTimeline=true;
        try{
            this.TimelineScrubber.Maximum=Math.Max(1,this.TimelineSequence.LengthTicks);
            this.TimelineScrubber.Value=this.TimelineTick;
        }finally{this.ShowingTimeline=false;}
        this.TimelineTickLabel.Text=SecondsText(this.TimelineTick);
        this.ShowTimelineValues();
    }

    private void RefreshTimelineView(){
        if(this.TimelineTracks==null){return;}
        this.ShowingTimeline=true;
        try{this.TimelineLengthBox.Value=Math.Round(this.Timeline.LengthSeconds,3);}finally{this.ShowingTimeline=false;}
        this.RefreshTimelineRows();
        this.ShowTimelineTime();
        this.ShowTimelineSelection();
        this.RedrawVisualTimeline();
    }

    /// <summary>開いているシーンの今の文。開いていなければ null。</summary>
    private string? ReadOpenScene(){
        if(this.Game==null){return null;}
        if(this.Current is {} Doc&&IsScenePath(Doc.Path)){
            this.FlushInspector();
            return this.Code.Text;
        }
        if(this.OpenScenePath is not {} ScenePath){return null;}
        return this.Workspace.Read(this.Game,ScenePath).Text;
    }

    private string RequireOpenScene()=>this.ReadOpenScene()??throw new InvalidOperationException(T("先にシーンを開いてください。","Open a scene first.","Abre primero una escena.","请先打开场景。","먼저 씬을 여세요."));

    /// <summary>新しいカメラは、今の 3D 画面の視点に置く。</summary>
    private SceneCameraPose CurrentViewPose(){
        var (Position,Rotation)=this.NavigationPreview.ViewPose;
        return new(Position,DccTimelineScene.TurnOf(Rotation),50f);
    }

    private void SaveTimelineAsset(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.Timeline.IsEmpty&&this.Timeline.Roles.Count==0&&this.OpenTimelineAsset==null){
            throw new InvalidOperationException(T("まだ何も入っていません。アウトライナーから、動かす物をタイムラインへ落としてください。","The timeline is empty. Drag the object to animate from the Outliner onto it.","Aún está vacía. Arrastra desde el esquema a la línea de tiempo el objeto que quieras animar.","还没有任何内容。请从大纲把要移动的对象拖到时间轴。","아직 아무것도 없습니다. 아웃라이너에서 움직일 오브젝트를 타임라인에 끌어다 놓으세요."));
        }
        this.SaveTimeline();
    });

    /// <param name="KeepsChoice">選んでいる物を変えず、置き方が変わらなければシーンも触らない。</param>
    /// <returns>保存できたか。</returns>
    private bool SaveTimeline(bool KeepsChoice=false){
        var Saved=this.Dcc.TimelineBar!.Save(Name=>{
            this.Timeline.Rename(Name);
            this.PlacingTimeline=true;
            try{this.TimelineSummary.Text=this.WriteTimeline(this.Timeline,KeepsChoice);}finally{this.PlacingTimeline=false;}
            this.Dcc.TimelineKept=this.Timeline.ToJson();
            this.RecordDccHistory("Timeline",T("演出を保存: ","Save sequence: ","Guardar secuencia: ","保存演出：","연출 저장: ")+Name);
            this.Status.Text=T("演出を保存しました · ","Sequence saved · ","Secuencia guardada · ","演出已保存 · ","연출을 저장했습니다 · ")+Name;
        });
        this.ShowUnsaved();
        return Saved;
    }

    /// <summary>演出を保存し、シーンを開いていれば置く。したことと、動かない物の理由を返す。</summary>
    private string WriteTimeline(DccTimelineDocument Document,bool KeepsChoice){
        var Directory=this.CurrentGameDirectory();
        this.RenewTimeline(Document);
        var Saved=DccAssetBridge.SaveTimelineAsset(Directory,Document);
        var Notes=Saved.Notes;
        string Where;
        try{
            (string Text,string Id) Put(Document Scene){
                var Result=DccTimelineScene.Place(Scene,Directory,Document,Saved,this.CurrentViewPose(),this.Workspace.EngineRoot,this.TimelinePlayerIn(Scene.Text)??this.ChosenPlayer);
                (Notes,this.ChosenPlayer)=(Result.Notes,Result.Id);
                return (Result.Text,Result.Id);
            }
            var Title=T($"演出「{Document.Sequence.SequenceId}」",$"Sequence \"{Document.Sequence.SequenceId}\"",$"Secuencia \"{Document.Sequence.SequenceId}\"",$"演出“{Document.Sequence.SequenceId}”",$"연출 \"{Document.Sequence.SequenceId}\"");
            bool Placed;
            if(KeepsChoice){Placed=this.PlaceTimelineQuietly(Put,Title,Saved.RuntimePath);}
            else{Placed=this.PlaceInOpenScene(Title,Saved.RuntimePath,Put);}
            Where=T("シーンを開いていないため、置いていません。","Not placed because no scene is open.","No se colocó porque no hay escena abierta.","未打开场景，因此未放置。","씬을 열지 않아 배치하지 않았습니다.");
            if(Placed){Where=T("シーンに置きました。Ctrl+S でシーンも保存してください。","Placed in the scene. Press Ctrl+S to save the scene too.","Colocado en la escena. Guarda la escena con Ctrl+S.","已放入场景。请按 Ctrl+S 同时保存场景。","씬에 배치했습니다. Ctrl+S로 씬도 저장하세요.");}
        }catch(Exception Error)when(Error is InvalidOperationException or InvalidDataException or System.Text.Json.JsonException){
            Where=T("シーンには置けませんでした。","Could not place it in the scene. ","No se pudo colocar en la escena. ","无法放入场景。","씬에 배치하지 못했습니다. ")+Error.Message;
        }
        return Joined(T($"保存しました · {Saved.Saved.RelativePath} · {Where}",$"Saved · {Saved.Saved.RelativePath} · {Where}",$"Guardado · {Saved.Saved.RelativePath} · {Where}",$"已保存 · {Saved.Saved.RelativePath} · {Where}",$"저장했습니다 · {Saved.Saved.RelativePath} · {Where}"),Notes);
    }

    /// <summary>古いファイルを今の形にしてから書く。書きかけで読めないシーンなら、手本の向きは次の保存で覚える。</summary>
    private void RenewTimeline(DccTimelineDocument Document){
        var Scene=this.PeekScene()?.Text;
        try{DccTimelineCast.Renew(Document,Scene,this.TimelinePlayerIn(Scene));}
        catch(Exception Error)when(Error is InvalidDataException or InvalidOperationException){DccTimelineCast.Renew(Document,null,null);}
    }

    private static string Joined(string Text,IReadOnlyList<string> Notes){
        if(Notes.Count==0){return Text;}
        return Text+"\n"+string.Join("\n",Notes);
    }
}
