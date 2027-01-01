using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace AIGameEngine.Studio;

/// <summary>タイムラインの画面。演出を開き、時刻を動かし、保存してシーンに置く。</summary>
public sealed partial class StudioPage{
    private DispatcherQueueTimer? TimelineTimer;
    private long TimelineTick;
    private bool ShowingTimeline;
    /// <summary>時刻だけが変わったときに書き換える、トラックの今の値。</summary>
    private readonly List<(string Track,TextBlock Value)> TimelineValues=[];

    private static string SecondsText(long Tick)=>$"{Tick/(double)DccTimelineDocument.TickRate:0.00} 秒";

    /// <summary>今のゲームの演出を、最初から画面に並べる。ゲームを替えたとき、開いたとき、置き換えたときに呼ぶ。</summary>
    private void ShowTimelineDocument(){
        this.TimelineTick=0;
        this.TimelineSelection=null;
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
        this.Dcc.TimelineKept=Next.ToJson();
        this.ShowTimelineDocument();
        this.ShowTimelineInScene();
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
        this.TimelineTick=Math.Clamp(Tick,0,this.TimelineSequence.LengthTicks);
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
    }

    private void ShowTimelineTime(){
        this.ShowingTimeline=true;
        try{
            this.TimelineScrubber.Maximum=Math.Max(1,this.TimelineSequence.LengthTicks);
            this.TimelineScrubber.Value=this.TimelineTick;
        }finally{this.ShowingTimeline=false;}
        this.TimelineTickLabel.Text=SecondsText(this.TimelineTick);
        var Sample=DccUnifiedSequencer.EvaluateAtTick(this.TimelineSequence,this.TimelineTick);
        foreach(var (Track,Value) in this.TimelineValues){
            var Text="";
            if(Sample.ScalarValues.TryGetValue(Track,out var Now)){Text=Now.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture);}
            Value.Text=Text;
        }
    }

    private void RefreshTimelineView(){
        if(this.TimelineTracks==null){return;}
        this.ShowingTimeline=true;
        try{this.TimelineLengthBox.Value=Math.Round(this.Timeline.LengthSeconds,3);}finally{this.ShowingTimeline=false;}
        this.TimelineTracks.Children.Clear();
        this.TimelineValues.Clear();
        foreach(var Track in this.TimelineSequence.ScalarTracks){this.TimelineTracks.Children.Add(this.TimelineRow(Track));}
        this.ShowTimelineTime();
        this.ShowTimelineSelection();
        this.RedrawVisualTimeline();
    }

    private Grid TimelineRow(DccScalarTrack Track){
        var Row=new Grid{Background=Ui.Brush("UiCell"),Padding=new Thickness(1),ColumnSpacing=2,MinHeight=UiScale.ListRow};
        Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        for(var Index=0;Index<3;Index++){Row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});}
        Row.Children.Add(Ui.Line("key",TrackLabel(Track.TargetPath)));
        var Value=new TextBlock{Foreground=Ui.Brush("UiVioletSoft"),VerticalAlignment=VerticalAlignment.Center};
        this.TimelineValues.Add((Track.TargetPath,Value));
        var First=Ui.Button("sliders",$"{Track.Keys.Count} キー",()=>{
            var Index=this.TimelineSequence.ScalarTracks.IndexOf(Track);
            if(Track.Keys.Count>0){this.SelectInTimeline(new(TimelineItemKind.Key,Index,0));}
        });
        var Delete=Ui.IconButton("trash",TrackLabel(Track.TargetPath)+" のキーを全部消す");
        Delete.Click+=(_,_)=>DccAsk.Show(Delete,$"「{TrackLabel(Track.TargetPath)}」の {Track.Keys.Count} 個のキーを消します。","消す",Text=>this.Status.Text=Text,()=>{
            this.TimelineSequence.ScalarTracks.Remove(Track);
            this.TimelineSelection=null;
            this.TimelineEdited("トラックを削除: "+Track.TargetPath);
        });
        Grid.SetColumn(Value,1);
        Grid.SetColumn(First,2);
        Grid.SetColumn(Delete,3);
        Row.Children.Add(Value);
        Row.Children.Add(First);
        Row.Children.Add(Delete);
        AutomationProperties.SetName(Row,"トラック "+Track.TargetPath);
        ToolTipService.SetToolTip(Row,Track.TargetPath);
        return Row;
    }

    /// <summary>「木箱.Position.U」を「木箱 位置 U」と書く。ゲームで動かせない名前は、そのまま出す。</summary>
    private static string TrackLabel(string TargetPath){
        if(!DccTimelineRuntime.TryParse(TargetPath,out var Node,out var Item,out var Axis)){return TargetPath+"（ゲームでは動きません）";}
        var Known=DccTimelineRuntime.Items.First(Entry=>Entry.Id==Item);
        var Text=Node+" "+Known.Label;
        if(Known.Axes.Count>0){Text+=" "+Known.Axes[Axis];}
        return Text;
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

    private void SaveTimelineAsset(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.SaveTimeline());

    /// <returns>保存できたか。</returns>
    private bool SaveTimeline()=>this.Dcc.TimelineBar!.Save(Name=>{
        if(this.Timeline.IsEmpty){throw new InvalidOperationException("まだ何も入っていません。キー、カット、合図、音のどれかを足してください。");}
        this.Timeline.Rename(Name);
        this.TimelineSummary.Text=this.WriteTimeline(this.Timeline);
        this.Dcc.TimelineKept=this.Timeline.ToJson();
        this.RecordDccHistory("Timeline","演出を保存: "+Name);
        this.Status.Text="演出を保存しました · "+Name;
    });

    /// <summary>演出を保存し、シーンを開いていれば置く。したことと、動かない物の理由を返す。</summary>
    private string WriteTimeline(DccTimelineDocument Document){
        var Directory=this.CurrentGameDirectory();
        var Saved=DccAssetBridge.SaveTimelineAsset(Directory,Document);
        var Notes=Saved.Notes;
        string Where;
        try{
            var Placed=this.PlaceInOpenScene($"演出「{Document.Sequence.SequenceId}」",Saved.RuntimePath,Scene=>{
                var Result=DccTimelineScene.Place(Scene,Directory,Document,Saved,this.CurrentViewPose(),this.Workspace.EngineRoot);
                Notes=Result.Notes;
                return (Result.Text,Result.Id);
            });
            Where="シーンを開いていないため、置いていません。";
            if(Placed){Where="シーンに置きました。Ctrl+S でシーンも保存してください。";}
        }catch(Exception Error)when(Error is InvalidOperationException or InvalidDataException or System.Text.Json.JsonException){
            Where="シーンには置けませんでした。"+Error.Message;
        }
        return Joined($"保存しました · {Saved.Saved.RelativePath} · {Where}",Notes);
    }

    private static string Joined(string Text,IReadOnlyList<string> Notes){
        if(Notes.Count==0){return Text;}
        return Text+"\n"+string.Join("\n",Notes);
    }
}
