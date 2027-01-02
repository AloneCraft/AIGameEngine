using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.Studio;

/// <summary>演出の確認と、動画の書き出し。</summary>
public sealed partial class StudioPage{
    private const int VideoFps=30;
    private static readonly (string Label,int Width,int Height)[] VideoSizes=[("640×360",640,360),("1280×720",1280,720),("1920×1080",1920,1080)];
    private CancellationTokenSource? VideoStop;

    private void ShowTimelineSize(){
        this.ShowingTimeline=true;
        try{this.TimelineSizeBox.SelectedIndex=Array.FindIndex(VideoSizes,Size=>Size.Width==this.Timeline.VideoWidth&&Size.Height==this.Timeline.VideoHeight);}
        finally{this.ShowingTimeline=false;}
    }

    private void TimelineSizeChanged(object Sender,SelectionChangedEventArgs Args){
        if(this.ShowingTimeline||this.TimelineSizeBox.SelectedIndex<0){return;}
        (_,this.Timeline.VideoWidth,this.Timeline.VideoHeight)=VideoSizes[this.TimelineSizeBox.SelectedIndex];
        this.Dcc.TimelineBar?.MarkChanged();
    }

    /// <summary>描かずに、足りない物とゲームで動かない物を調べる。</summary>
    private void CheckTimeline(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.Timeline.IsEmpty){throw new InvalidOperationException("まだ何も入っていません。");}
        var Runtime=DccTimelineRuntime.Export(this.Timeline);
        var Audio=DccTimelineAudio.Collect(this.Timeline,this.CurrentGameDirectory());
        List<string> Problems=[..Runtime.Skipped,..Audio.Problems];
        DccTimelineMoment.FeelCues(this.TimelineSequence,this.CurrentGameDirectory(),Problems);
        if(this.ReadOpenScene() is {} Scene){
            var Player=this.TimelinePlayerIn(Scene);
            var Known=DccTimelineScene.Targets(Scene,Player);
            foreach(var Name in Runtime.Targets.Except(Runtime.Cameras)){
                if(DccTimelineScene.PlaceOf(Scene,Name,Player)==null){Problems.Add($"「{Name}」の相手がシーンにいないため、動きません");}
            }
            foreach(var Name in Runtime.Cameras){
                if(!Known.Any(Target=>Target.IsCamera&&Target.Name==Name)){Problems.Add($"カメラ「{Name}」はまだシーンにありません。「保存して置く」で置きます");}
            }
        }else{
            Problems.Add("シーンを開いていないため、動かす物があるかは調べていません");
        }
        var Text=$"長さ {SecondsText(this.TimelineSequence.LengthTicks)} · 動画にすると {DccTimelineVideo.FrameCount(this.Timeline,VideoFps)} 枚 · カット {this.Timeline.CameraCuts.Count} · 音 {Audio.SoundCount} · 字幕 {DccTimelineSubtitles.Read(this.TimelineSequence).Count}";
        if(Problems.Count==0){Text+=" · 足りない物はありません。";}
        else{Text+=$" · 気になる所 {Problems.Count} 件";}
        this.TimelineSummary.Text=Joined(Text,Problems);
        this.Status.Text="演出を確かめました";
    });

    private void WriteTimelineVideoFiles(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.VideoStop is {} Running){
            Running.Cancel();
            this.TimelineSummary.Text="動画の書き出しをやめています…";
            return;
        }
        this.WriteTimelineVideo();
    });

    /// <summary>開いているシーンを、今の編集のまま、時刻どおりに描いて書き出す。描けないときは、代わりの絵を作らずに理由を出す。</summary>
    private async void WriteTimelineVideo(){
        if(this.VideoStop!=null){return;}
        using var Stop=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        this.VideoStop=Stop;
        Ui.SetLabel(this.TimelineWriteFilesButton,"やめる");
        try{
            if(!OperatingSystem.IsWindows()){throw new PlatformNotSupportedException("動画の書き出しは、Windows 版の Studio で使えます。");}
            if(this.Timeline.IsEmpty){throw new InvalidOperationException("まだ何も入っていません。キー、カット、合図、音のどれかを足してください。");}
            var (Game,Scene,Document)=(this.Game!,this.RequireOpenScene(),DccTimelineDocument.ReadJson(this.Timeline.ToJson()));
            var (ScenePath,Player)=(this.Current?.Path,this.TimelinePlayerIn(Scene));
            if(ScenePath==null||!IsScenePath(ScenePath)){ScenePath=this.OpenScenePath!;}
            var Directory=this.CurrentGameDirectory();
            var (Position,Rotation)=this.NavigationPreview.ViewPose;
            var Usual=(Position,Rotation,this.NavigationPreview.Lens.FovY*180f/MathF.PI);
            this.TimelineSummary.Text="動画のために、ゲームを用意しています…";
            var Version=await this.LatestVersion(Game,new(){[ScenePath]=DccTimelineVideo.Prepare(Document,Scene)},Stop.Token);
            var Output=Path.Combine(Directory,"Exports",$"{DccAssetBridge.SanitizeFileStem(Document.Sequence.SequenceId,"timeline")}_{DateTime.Now:yyyyMMdd_HHmmss}");
            var Count=DccTimelineVideo.FrameCount(Document,VideoFps);
            this.TimelineSummary.Text=$"動画を描いています… 0 / {Count} 枚";
            var Written=await Task.Run(()=>{
                using var Renderer=new TimelineFrameRenderer(ViewHost,new(Version,SceneName(Scene)),Text=>SceneComposition.Expand(Text,Directory),Usual,Stop.Token);
                return DccTimelineVideo.Write(Document,Scene,Directory,Output,VideoFps,Renderer.Render,
                    Done=>this.DispatcherQueue.TryEnqueue(()=>{if(this.VideoStop==Stop){this.TimelineSummary.Text=$"動画を描いています… {Done} / {Count} 枚";}}),Stop.Token,PlayerId:Player);
            });
            this.VideoStop=null;
            var Mp4="MP4 も作りました";
            if(Written.Mp4Path==null){Mp4="MP4 は作れませんでした。"+Written.Mp4Problem;}
            this.TimelineSummary.Text=Joined($"書き出しました · {Document.VideoWidth}×{Document.VideoHeight} の PNG {Written.FramePngPaths.Count} 枚と音 audio.wav · {Mp4} · {Written.OutputDirectory}",Written.Notes??[]);
            this.Status.Text="動画を書き出しました · "+Document.Sequence.SequenceId;
        }catch(OperationCanceledException)when(Stop.IsCancellationRequested){
            if(!this.Lifetime.IsCancellationRequested){this.TimelineSummary.Text="動画の書き出しをやめました。書きかけの絵は消しました。";}
        }catch(GameBuildException Error){
            this.ExplainBuildError(Error);
            this.TimelineSummary.Text="ゲームをビルドできないため、動画を描けません。理由はログにあります。";
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.TimelineSummary.Text="動画を書き出せませんでした。"+Error.Message;
            this.ShowError(Error);
        }finally{
            this.VideoStop=null;
            Ui.SetLabel(this.TimelineWriteFilesButton,"動画");
        }
    }
}
