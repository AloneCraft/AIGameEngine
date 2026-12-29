using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace AIGameEngine.Studio;

/// <summary>
/// DCC 統合の共通 UI 状態（<see cref="DccUiShellState"/>）と統合タイムライン（<see cref="DccSequenceAsset"/>）。
/// 選択中の対象に使える道具だけをシーン下端へ表示し、タイムラインでは固定ティックで拍とキーを評価する。
/// </summary>
public sealed partial class StudioPage {
    private readonly DccUiShellState DccShell=new();
    private readonly DccMusicMap TimelineMusic=new(){Title="StudioTimeline",Bpm=120,BeatsPerBar=4};
    private DccSequenceAsset TimelineSequence=CreateInitialSequence();
    private DispatcherQueueTimer? TimelineTimer;
    private long TimelineTick;
    private bool UpdatingTimelineSlider;

    private static DccSequenceAsset CreateInitialSequence()=>new(){
        SequenceId="studio-main-sequence",
        LengthTicks=180,
        ScalarTracks=[
            new DccScalarTrack{
                TargetPath="Camera.Fov",
                Keys=[new DccScalarKey(0,55.0),new DccScalarKey(90,42.0),new DccScalarKey(180,55.0)],
            },
            new DccScalarTrack{
                TargetPath="Sun.Intensity",
                Keys=[new DccScalarKey(0,1.0),new DccScalarKey(180,1.25)],
            },
        ],
        Notifies=[
            new DccMotionNotify(0,"SceneStart",""),
            new DccMotionNotify(60,"BeatAccent",""),
            new DccMotionNotify(120,"HighlightCue",""),
        ],
    };

    private bool DccCompactMode;

    private void InitializeDcc(){
        this.ViewportDock.SizeChanged+=(_,_)=>{
            var Compact=this.ViewportDock.ActualWidth is >0 and <560;
            if(Compact!=this.DccCompactMode){
                this.DccCompactMode=Compact;
                this.RebuildDccContextTools();
            }
        };
        this.UpdateDccContext(DccSelectionKind.SceneObject);
        this.RefreshTimelineView();
    }

    private void StopDcc(){
        this.TimelineTimer?.Stop();
        this.TimelineTimer=null;
    }

    private void UpdateDccContextFromTypes(IReadOnlyList<string> ComponentTypes){
        var Kind=DccSelectionKind.SceneObject;
        if(ComponentTypes.Any(static T=>T.Contains("Skeletal",StringComparison.Ordinal)||T.Contains("Locomotion",StringComparison.Ordinal)||T.Contains("Pose",StringComparison.Ordinal))){
            Kind=DccSelectionKind.RigMotion;
        }else if(ComponentTypes.Any(static T=>T.Contains("Audio",StringComparison.Ordinal))){
            Kind=DccSelectionKind.Audio;
        }else if(ComponentTypes.Any(static T=>T.Contains("Sprite",StringComparison.Ordinal)||T.Contains("Pixel",StringComparison.Ordinal))){
            Kind=DccSelectionKind.Pixel2D;
        }else if(ComponentTypes.Any(static T=>T.Contains("Material",StringComparison.Ordinal)||T.Contains("Light",StringComparison.Ordinal))){
            Kind=DccSelectionKind.Material;
        }else if(ComponentTypes.Any(static T=>T.Contains("Mesh",StringComparison.Ordinal)||T.Contains("Terrain",StringComparison.Ordinal))){
            Kind=DccSelectionKind.Geometry3D;
        }
        this.UpdateDccContext(Kind);
    }

    private void UpdateDccContext(DccSelectionKind Kind){
        this.DccShell.Select(Kind);
        this.DccCompactMode=this.ViewportDock?.ActualWidth is >0 and <560;
        this.RebuildDccContextTools();
    }

    private void RebuildDccContextTools(){
        if(this.DccContextTools==null){return;}
        this.DccContextTools.Children.Clear();
        // SceneObject の基本 3 道具（移動・回転・拡縮）は常設トグルと重複させない。
        if(this.DccShell.SelectionKind==DccSelectionKind.SceneObject){return;}
        foreach(var Tool in this.DccShell.GetVisibleTools().Take(3)){
            var Button=this.DccCompactMode
                ?Ui.IconButton(DccToolIcon(Tool.Id),Tool.Label,()=>this.RunDccCommand(Tool))
                :Ui.Button(DccToolIcon(Tool.Id),DccToolShortLabel(Tool.Id,Tool.Label),()=>this.RunDccCommand(Tool));
            AutomationProperties.SetName(Button,Tool.Label);
            ToolTipService.SetToolTip(Button,$"{Tool.Label}（選択連動ツール）");
            this.DccContextTools.Children.Add(Button);
        }
    }

    private static string DccToolShortLabel(string CommandId,string FullLabel)=>CommandId switch{
        "geo.sculpt"=>"粘土",
        "geo.curve"=>"カーブ",
        "geo.csg"=>"合体",
        "mat.layer-add"=>"材質層",
        "mat.open-graph"=>"材質図",
        "pixel.brush"=>"ドット筆",
        "pixel.fill"=>"塗る",
        "pixel.palette"=>"パレット",
        "rig.autorig"=>"自動リグ",
        "rig.preview-physics"=>"物理確認",
        "audio.piano-roll"=>"ピアノ",
        "audio.hum-to-music"=>"鼻歌作曲",
        "seq.add-key"=>"キー登録",
        "seq.export-video"=>"動画出力",
        _=>FullLabel,
    };

    private void RunDccCommand(DccToolCommand Tool){
        if(!this.DccShell.TryExecuteCommand(Tool.Id,out var Error)){
            this.Status.Text=Error;
            return;
        }
        if(Tool.Id=="seq.add-key"){
            this.SetCenter(Center.Timeline);
            this.AddTimelineKey(this.TimelineAddKeyButton,new RoutedEventArgs());
            return;
        }
        if(Tool.Id=="seq.export-video"){
            this.SetCenter(Center.Timeline);
            this.PreviewTimelineExport(this.TimelineExportButton,new RoutedEventArgs());
            return;
        }
        if(Tool.Id=="mat.open-graph"){
            this.SetCenter(Center.Code);
            this.Status.Text="コード・グラフを表示しました · "+Tool.Label;
            return;
        }
        this.Status.Text=$"道具を切り替えました · {Tool.Label}";
    }

    private static string DccToolIcon(string CommandId)=>CommandId switch{
        "scene.move"=>"move",
        "scene.rotate"=>"rotate",
        "scene.scale"=>"scale",
        "geo.sculpt"=>"brush",
        "geo.curve"=>"curve",
        "geo.csg"=>"cube",
        "mat.layer-add"=>"layers",
        "mat.open-graph"=>"flow",
        "pixel.brush"=>"brush",
        "pixel.fill"=>"fill",
        "pixel.palette"=>"palette",
        "rig.autorig"=>"rig",
        "rig.preview-physics"=>"motion",
        "audio.piano-roll"=>"sound",
        "audio.hum-to-music"=>"mic",
        "seq.add-key"=>"key",
        "seq.export-video"=>"video",
        _=>"sliders",
    };

    // ---- タイムライン画面 ----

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
        if(this.UpdatingTimelineSlider){return;}
        this.SetTimelineTick((long)Math.Round(Args.NewValue));
    }

    private void SetTimelineTick(long Tick){
        this.TimelineTick=Math.Clamp(Tick,0,this.TimelineSequence.LengthTicks);
        this.UpdatingTimelineSlider=true;
        try{this.TimelineScrubber.Value=this.TimelineTick;}finally{this.UpdatingTimelineSlider=false;}
        this.RefreshTimelineView();
    }

    private void AddTimelineKey(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var TargetName=this.EntityTitle.Text.Length>0?this.EntityTitle.Text:"Scene";
        var TrackPath=TargetName+".Weight";
        var Track=this.TimelineSequence.ScalarTracks.FirstOrDefault(T=>T.TargetPath==TrackPath);
        if(Track==null){
            Track=new DccScalarTrack{TargetPath=TrackPath};
            this.TimelineSequence.ScalarTracks.Add(Track);
        }
        var Value=Math.Round(Math.Sin(this.TimelineTick*0.05)*0.5+0.5,3);
        Track.Keys.RemoveAll(K=>K.Tick==this.TimelineTick);
        Track.Keys.Add(new DccScalarKey(this.TimelineTick,Value));
        Track.Keys.Sort(static (A,B)=>A.Tick.CompareTo(B.Tick));
        this.RefreshTimelineView();
        this.Status.Text=$"キーを登録しました · {TrackPath} @ {this.TimelineTick} tick";
    });

    private void PreviewTimelineExport(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Project=new DccLiveVideoProject{
            ProjectId=this.Game??"StudioPreview",
            Sequence=this.TimelineSequence,
            CameraCuts=[new DccCameraCut(0,this.TimelineSequence.LengthTicks,"MainCamera",50f)],
            BackgroundAudioPatch=new DccAudioPatch(DccWaveKind.Sine,220f,0.01f,0.05f,0.5f,0.05f,4000f,Loop:true,Seed:1u),
        };
        var Exported=DccVideoExporter.ExportDeterministic(Project,Fps:30,Width:16,Height:9,Language:"ja",Mode:DccVideoRenderMode.RealtimeGame);
        this.TimelineSummary.Text=$"決定論的書き出し確認 OK · {Exported.Frames.Count} フレーム / 音声 {Exported.MixedAudioPcm.Length:N0} サンプル / 同期ズレ {Exported.AudioVideoSyncDriftFrames:0.000} フレーム / ハッシュ {Exported.DeterministicHash[..12]}";
        this.Status.Text="タイムラインの決定論的書き出しを確認しました";
    });

    private void RefreshTimelineView(){
        if(this.TimelineTracks==null){return;}
        var Beat=DccMusicClock.EvaluateAtTick(this.TimelineMusic,this.TimelineTick);
        var Sample=DccUnifiedSequencer.EvaluateAtTick(this.TimelineSequence,this.TimelineTick);
        this.TimelineBeatText.Text=$"{this.TimelineTick} tick · {Beat.Bar+1}小節 {Beat.Beat+1}拍 · {this.TimelineMusic.Bpm} BPM";
        this.TimelineTickLabel.Text=$"{this.TimelineTick} / {this.TimelineSequence.LengthTicks}";
        this.TimelineTracks.Children.Clear();
        foreach(var Track in this.TimelineSequence.ScalarTracks){
            var Value=Sample.ScalarValues.TryGetValue(Track.TargetPath,out var Evaluated)?Evaluated:0.0;
            var Row=new Grid{Background=Ui.Brush("UiCell"),Padding=new Thickness(8,6),ColumnSpacing=8,MinHeight=UiScale.Row};
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            Row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            Row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            Row.Children.Add(Ui.Line("key",Track.TargetPath));
            var ValText=new TextBlock{Text=$"{Value:0.###}",Foreground=Ui.Brush("UiVioletSoft"),VerticalAlignment=VerticalAlignment.Center};
            Grid.SetColumn(ValText,1);
            var KeyCount=new TextBlock{Text=$"{Track.Keys.Count} キー",Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,VerticalAlignment=VerticalAlignment.Center};
            Grid.SetColumn(KeyCount,2);
            Row.Children.Add(ValText);
            Row.Children.Add(KeyCount);
            AutomationProperties.SetName(Row,$"トラック {Track.TargetPath}");
            this.TimelineTracks.Children.Add(Row);
        }
        var EventsText=this.TimelineSequence.Notifies.Count==0?"なし":string.Join(" / ",this.TimelineSequence.Notifies.Select(static E=>$"{E.Tick}t:{E.Name}"));
        var EventRow=new Grid{Background=Ui.Brush("UiCell"),Padding=new Thickness(8,6),ColumnSpacing=8,MinHeight=UiScale.Row};
        EventRow.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        EventRow.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        EventRow.Children.Add(Ui.Line("flag","合図イベント"));
        var EventDetail=new TextBlock{Text=EventsText,Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextTrimming=TextTrimming.CharacterEllipsis,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
        ToolTipService.SetToolTip(EventDetail,EventsText);
        Grid.SetColumn(EventDetail,1);
        EventRow.Children.Add(EventDetail);
        this.TimelineTracks.Children.Add(EventRow);
    }
}
