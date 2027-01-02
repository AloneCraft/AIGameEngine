using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace AIGameEngine.Studio;

/// <summary>タイムラインの画面。演出を開き、時刻を動かし、保存してシーンに置く。</summary>
public sealed partial class StudioPage{
    private DispatcherQueueTimer? TimelineTimer;
    private long TimelineTick;
    private bool ShowingTimeline;

    private static string SecondsText(long Tick)=>$"{Tick/(double)DccTimelineDocument.TickRate:0.00} 秒";

    /// <summary>今のゲームの演出を、最初から画面に並べる。ゲームを替えたとき、開いたとき、置き換えたときに呼ぶ。</summary>
    private void ShowTimelineDocument(){
        this.TimelineTick=0;
        this.TimelineSelection=null;
        this.DropDrafts();
        if(this.Dcc.TimelineBar==null){
            this.Dcc.TimelineBar=new DccRecipeBar("演出",this.CurrentGameDirectory,DccTimelineDocument.Folder,DccTimelineDocument.Suffix,"演出",
                this.OpenTimeline,()=>this.ReplaceTimeline(new()),Text=>this.Status.Text=Text);
        }
        this.TimelineNameHost.Child=this.Dcc.TimelineBar;
        this.ShowTimelineSize();
        this.RefreshTimelineView();
    }

    private void OpenTimeline(string Json){
        this.ReplaceTimeline(DccTimelineDocument.ReadJson(Json));
        this.RecordDccHistory("Timeline",$"演出を開く: {this.TimelineSequence.SequenceId}");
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
            Ui.SetLabel(this.TimelinePlayToggle,"停止");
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
            Ui.SetLabel(this.TimelinePlayToggle,"再生");
            this.TimelineTimer?.Stop();
        }
    }

    private void RewindTimeline(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        this.TimelineTimer?.Stop();
        this.TimelinePlayToggle.IsChecked=false;
        Ui.SetLabel(this.TimelinePlayToggle,"再生");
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
            this.TimelineEdited("長さを変更");
            this.TimelineSummary.Text=$"長さを {SecondsText(this.TimelineSequence.LengthTicks)} にしました。";
            if(Outside>0){this.TimelineSummary.Text+=$"終わりより後ろに {Outside} 個の物があり、流れません。消していないので、長くすると戻ります。";}
        });
    }

    private void SetTimelineTick(long Tick){
        var Next=Math.Clamp(Tick,0,this.TimelineSequence.LengthTicks);
        if(Next!=this.TimelineTick){
            this.TimelineTick=Next;
            if(this.DropDrafts()){this.Status.Text="◇ を押していない変更は消えました。";}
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

    private string RequireOpenScene()=>this.ReadOpenScene()??throw new InvalidOperationException("先にシーンを開いてください。");

    /// <summary>新しいカメラは、今の 3D 画面の視点に置く。</summary>
    private SceneCameraPose CurrentViewPose(){
        var (Position,Rotation)=this.NavigationPreview.ViewPose;
        return new(Position,DccTimelineScene.TurnOf(Rotation),50f);
    }

    private void SaveTimelineAsset(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.Timeline.IsEmpty&&this.Timeline.Roles.Count==0&&this.OpenTimelineAsset==null){
            throw new InvalidOperationException("まだ何も入っていません。アウトライナーから、動かす物をタイムラインへ落としてください。");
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
            this.RecordDccHistory("Timeline","演出を保存: "+Name);
            this.Status.Text="演出を保存しました · "+Name;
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
            var Title=$"演出「{Document.Sequence.SequenceId}」";
            bool Placed;
            if(KeepsChoice){Placed=this.PlaceTimelineQuietly(Put,Title,Saved.RuntimePath);}
            else{Placed=this.PlaceInOpenScene(Title,Saved.RuntimePath,Put);}
            Where="シーンを開いていないため、置いていません。";
            if(Placed){Where="シーンに置きました。Ctrl+S でシーンも保存してください。";}
        }catch(Exception Error)when(Error is InvalidOperationException or InvalidDataException or System.Text.Json.JsonException){
            Where="シーンには置けませんでした。"+Error.Message;
        }
        return Joined($"保存しました · {Saved.Saved.RelativePath} · {Where}",Notes);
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
