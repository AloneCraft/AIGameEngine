using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using static AIGameEngine.Contracts.UiText;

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
        if(this.Timeline.IsEmpty){throw new InvalidOperationException(T("まだ何も入っていません。","Nothing has been added yet.","Aún no hay nada.","还没有任何内容。","아직 아무것도 없습니다."));}
        var Runtime=DccTimelineRuntime.Export(this.Timeline);
        var Audio=DccTimelineAudio.Collect(this.Timeline,this.CurrentGameDirectory());
        List<string> Problems=[..Runtime.Skipped,..Audio.Problems];
        DccTimelineMoment.FeelCues(this.TimelineSequence,this.CurrentGameDirectory(),Problems);
        if(this.ReadOpenScene() is {} Scene){
            var Player=this.TimelinePlayerIn(Scene);
            var Known=DccTimelineScene.Targets(Scene,Player);
            foreach(var Name in Runtime.Targets.Except(Runtime.Cameras)){
                if(DccTimelineScene.PlaceOf(Scene,Name,Player)==null){Problems.Add(T($"「{Name}」の相手がシーンにいないため、動きません",$"“{Name}” has no actor in the scene, so it will not move",$"«{Name}» no tiene actor en la escena y no se moverá",$"场景中没有“{Name}”的对象，不会移动",$"‘{Name}’의 상대가 씬에 없어 움직이지 않습니다"));}
            }
            foreach(var Name in Runtime.Cameras){
                if(!Known.Any(Target=>Target.IsCamera&&Target.Name==Name)){Problems.Add(T($"カメラ「{Name}」はまだシーンにありません。「保存して置く」で置きます",$"Camera “{Name}” is not in the scene yet. “Save & place” will add it",$"La cámara «{Name}» aún no está en la escena. Se colocará con «Guardar y colocar»",$"相机“{Name}”还不在场景中。用“保存并放置”放入",$"카메라 ‘{Name}’은(는) 아직 씬에 없습니다. ‘저장 후 배치’로 놓습니다"));}
            }
        }else{
            Problems.Add(T("シーンを開いていないため、動かす物があるかは調べていません","No scene is open, so target objects were not checked","No hay escena abierta; no se comprobaron los objetos","未打开场景，未检查是否有要移动的物体","씬이 열려 있지 않아 움직일 물체를 확인하지 않았습니다"));
        }
        var Text=T($"長さ {SecondsText(this.TimelineSequence.LengthTicks)} · 動画にすると {DccTimelineVideo.FrameCount(this.Timeline,VideoFps)} 枚 · カット {this.Timeline.CameraCuts.Count} · 音 {Audio.SoundCount} · 字幕 {DccTimelineSubtitles.Read(this.TimelineSequence).Count}",$"Length {SecondsText(this.TimelineSequence.LengthTicks)} · {DccTimelineVideo.FrameCount(this.Timeline,VideoFps)} frames as video · cuts {this.Timeline.CameraCuts.Count} · sounds {Audio.SoundCount} · subtitles {DccTimelineSubtitles.Read(this.TimelineSequence).Count}",$"Duración {SecondsText(this.TimelineSequence.LengthTicks)} · {DccTimelineVideo.FrameCount(this.Timeline,VideoFps)} fotogramas en vídeo · cortes {this.Timeline.CameraCuts.Count} · sonidos {Audio.SoundCount} · subtítulos {DccTimelineSubtitles.Read(this.TimelineSequence).Count}",$"时长 {SecondsText(this.TimelineSequence.LengthTicks)} · 视频共 {DccTimelineVideo.FrameCount(this.Timeline,VideoFps)} 帧 · 剪辑 {this.Timeline.CameraCuts.Count} · 声音 {Audio.SoundCount} · 字幕 {DccTimelineSubtitles.Read(this.TimelineSequence).Count}",$"길이 {SecondsText(this.TimelineSequence.LengthTicks)} · 영상으로 {DccTimelineVideo.FrameCount(this.Timeline,VideoFps)}장 · 컷 {this.Timeline.CameraCuts.Count} · 소리 {Audio.SoundCount} · 자막 {DccTimelineSubtitles.Read(this.TimelineSequence).Count}");
        if(Problems.Count==0){Text+=T(" · 足りない物はありません。"," · Nothing is missing."," · No falta nada."," · 没有缺少的内容。"," · 빠진 것이 없습니다.");}
        else{Text+=T($" · 気になる所 {Problems.Count} 件",$" · {Problems.Count} issues",$" · {Problems.Count} avisos",$" · {Problems.Count} 处需注意",$" · 확인할 곳 {Problems.Count}건");}
        this.TimelineSummary.Text=Joined(Text,Problems);
        this.Status.Text=T("演出を確かめました","Checked the sequence","Secuencia comprobada","已检查演出","연출을 확인했습니다");
    });

    private void WriteTimelineVideoFiles(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.VideoStop is {} Running){
            Running.Cancel();
            this.TimelineSummary.Text=T("動画の書き出しをやめています…","Canceling video export…","Cancelando la exportación de vídeo…","正在取消视频导出…","영상 내보내기를 취소하는 중…");
            return;
        }
        this.WriteTimelineVideo();
    });

    /// <summary>開いているシーンを、今の編集のまま、時刻どおりに描いて書き出す。描けないときは、代わりの絵を作らずに理由を出す。</summary>
    private async void WriteTimelineVideo(){
        if(this.VideoStop!=null){return;}
        using var Stop=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        this.VideoStop=Stop;
        Ui.SetLabel(this.TimelineWriteFilesButton,T("やめる","Cancel","Cancelar","取消","취소"));
        try{
            if(!OperatingSystem.IsWindows()){throw new PlatformNotSupportedException(T("動画の書き出しは、Windows 版の Studio で使えます。","Video export is available in the Windows version of Studio.","La exportación de vídeo está disponible en Studio para Windows.","视频导出可在 Windows 版 Studio 中使用。","영상 내보내기는 Windows판 Studio에서 쓸 수 있습니다."));}
            if(this.Timeline.IsEmpty){throw new InvalidOperationException(T("まだ何も入っていません。キー、カット、合図、音のどれかを足してください。","Nothing has been added yet. Add a key, cut, signal or sound.","Aún no hay nada. Añada una clave, corte, señal o sonido.","还没有任何内容。请添加关键帧、剪辑、信号或声音。","아직 아무것도 없습니다. 키, 컷, 신호, 소리 중 하나를 추가하세요."));}
            var (Game,Scene,Document)=(this.Game!,this.RequireOpenScene(),DccTimelineDocument.ReadJson(this.Timeline.ToJson()));
            var (ScenePath,Player)=(this.Current?.Path,this.TimelinePlayerIn(Scene));
            if(ScenePath==null||!IsScenePath(ScenePath)){ScenePath=this.OpenScenePath!;}
            var Directory=this.CurrentGameDirectory();
            var (Position,Rotation)=this.NavigationPreview.ViewPose;
            var Usual=(Position,Rotation,this.NavigationPreview.Lens.FovY*180f/MathF.PI);
            this.TimelineSummary.Text=T("動画のために、ゲームを用意しています…","Preparing the game for video…","Preparando el juego para el vídeo…","正在为视频准备游戏…","영상을 위해 게임을 준비 중…");
            var Version=await this.LatestVersion(Game,new(){[ScenePath]=DccTimelineVideo.Prepare(Document,Scene)},Stop.Token);
            var Output=Path.Combine(Directory,"Exports",$"{DccAssetBridge.SanitizeFileStem(Document.Sequence.SequenceId,"timeline")}_{DateTime.Now:yyyyMMdd_HHmmss}");
            var Count=DccTimelineVideo.FrameCount(Document,VideoFps);
            this.TimelineSummary.Text=T($"動画を描いています… 0 / {Count} 枚",$"Rendering video… 0 / {Count} frames",$"Renderizando vídeo… 0 / {Count}",$"正在渲染视频… 0 / {Count} 帧",$"영상 그리는 중… 0 / {Count}장");
            var Written=await Task.Run(()=>{
                using var Renderer=new TimelineFrameRenderer(ViewHost,new(Version,SceneName(Scene)),Text=>SceneComposition.Expand(Text,Directory),Usual,Stop.Token);
                return DccTimelineVideo.Write(Document,Scene,Directory,Output,VideoFps,Renderer.Render,
                    Done=>this.DispatcherQueue.TryEnqueue(()=>{if(this.VideoStop==Stop){this.TimelineSummary.Text=T($"動画を描いています… {Done} / {Count} 枚",$"Rendering video… {Done} / {Count} frames",$"Renderizando vídeo… {Done} / {Count}",$"正在渲染视频… {Done} / {Count} 帧",$"영상 그리는 중… {Done} / {Count}장");}}),Stop.Token,PlayerId:Player);
            });
            this.VideoStop=null;
            var Mp4=T("MP4 も作りました","MP4 also created","También se creó el MP4","同时生成了 MP4","MP4도 만들었습니다");
            if(Written.Mp4Path==null){Mp4=T("MP4 は作れませんでした。","Could not create MP4. ","No se pudo crear el MP4. ","未能生成 MP4。","MP4를 만들지 못했습니다. ")+Written.Mp4Problem;}
            this.TimelineSummary.Text=Joined(T($"書き出しました · {Document.VideoWidth}×{Document.VideoHeight} の PNG {Written.FramePngPaths.Count} 枚と音 audio.wav · {Mp4} · {Written.OutputDirectory}",$"Exported · {Document.VideoWidth}×{Document.VideoHeight}: {Written.FramePngPaths.Count} PNG frames and audio.wav · {Mp4} · {Written.OutputDirectory}",$"Exportado · {Document.VideoWidth}×{Document.VideoHeight}: {Written.FramePngPaths.Count} PNG y audio.wav · {Mp4} · {Written.OutputDirectory}",$"已导出 · {Document.VideoWidth}×{Document.VideoHeight} 的 PNG {Written.FramePngPaths.Count} 张和 audio.wav · {Mp4} · {Written.OutputDirectory}",$"내보냈습니다 · {Document.VideoWidth}×{Document.VideoHeight} PNG {Written.FramePngPaths.Count}장과 audio.wav · {Mp4} · {Written.OutputDirectory}"),Written.Notes??[]);
            this.Status.Text=T("動画を書き出しました · ","Exported video · ","Vídeo exportado · ","已导出视频 · ","영상을 내보냈습니다 · ")+Document.Sequence.SequenceId;
        }catch(OperationCanceledException)when(Stop.IsCancellationRequested){
            if(!this.Lifetime.IsCancellationRequested){this.TimelineSummary.Text=T("動画の書き出しをやめました。書きかけの絵は消しました。","Video export canceled. Partial frames were deleted.","Exportación cancelada. Se borraron las imágenes parciales.","已取消视频导出，并删除了未完成的图片。","영상 내보내기를 취소했습니다. 쓰다 만 그림은 지웠습니다.");}
        }catch(GameBuildException Error){
            this.ExplainBuildError(Error);
            this.TimelineSummary.Text=T("ゲームをビルドできないため、動画を描けません。理由はログにあります。","The game can't be built, so the video can't be rendered. See the log.","El juego no compila; no se puede renderizar el vídeo. Vea el registro.","游戏无法构建，不能渲染视频。原因见日志。","게임을 빌드할 수 없어 영상을 그릴 수 없습니다. 이유는 로그에 있습니다.");
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.TimelineSummary.Text=T("動画を書き出せませんでした。","Could not export the video. ","No se pudo exportar el vídeo. ","未能导出视频。","영상을 내보내지 못했습니다. ")+Error.Message;
            this.ShowError(Error);
        }finally{
            this.VideoStop=null;
            Ui.SetLabel(this.TimelineWriteFilesButton,T("動画","Video","Vídeo","视频","영상"));
        }
    }
}
