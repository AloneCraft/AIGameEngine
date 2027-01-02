using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private (DccSavedAssetResult Saved,bool Placed) SaveDccMusic(DccMusicMap Map,DccRenderedMusic Music,bool Place){
        var GameDirectory=this.CurrentGameDirectory();
        var Saved=DccAssetBridge.SaveMusicAsset(GameDirectory,Map,Music.MonoPcm,Music.SampleRate);
        if(Place){DccAssetBridge.WriteSharedSource(GameDirectory,DccMusicScene.SourcePath,DccMusicScene.SourceCode());}
        this.RefreshFilesIfOpen();
        var Wav=Saved.SidecarRelativePaths[0];
        var Placed=Place&&this.PlaceInOpenScene(Map.Title,Wav,Scene=>DccMusicScene.Place(Scene,Map.Title,Wav));
        this.RecordDccHistory("Audio",T($"音楽保存: {Map.Title}",$"Save music: {Map.Title}",$"Guardar música: {Map.Title}",$"保存音乐：{Map.Title}",$"음악 저장: {Map.Title}"),"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath,["Bpm"]=Map.Bpm.ToString()});
        return (Saved,Placed);
    }

    private (DccSavedAssetResult Saved,bool Placed) SaveDccAdaptiveAudio(DccAdaptiveAudioRecipe Recipe,DccAdaptiveLayers Layers,bool Place){
        var Saved=DccAssetBridge.SaveAdaptiveAudioAsset(this.CurrentGameDirectory(),Recipe,Layers);
        this.RefreshFilesIfOpen();
        var Placed=Place&&this.PlaceInOpenScene(Recipe.Name,Saved.SidecarRelativePaths[0],Scene=>DccMusicScene.Place(Scene,Recipe,Saved.SidecarRelativePaths));
        this.RecordDccHistory("Audio",T($"動的音響保存: {Recipe.Name} ({Recipe.State}/{Recipe.ReverbSpace})",$"Save dynamic audio: {Recipe.Name} ({Recipe.State}/{Recipe.ReverbSpace})",$"Guardar audio dinámico: {Recipe.Name} ({Recipe.State}/{Recipe.ReverbSpace})",$"保存动态音频：{Recipe.Name} ({Recipe.State}/{Recipe.ReverbSpace})",$"동적 음향 저장: {Recipe.Name} ({Recipe.State}/{Recipe.ReverbSpace})"),"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return (Saved,Placed);
    }

    /// <summary>ファイルを 1 つ選ぶ。やめたら null。</summary>
    private async Task<string?> PickDccFile(string Title,string Patterns){
        if(OperatingSystem.IsWindows()){return (await FileChooser.Pick(this.HostWindow,Title,Patterns)).FirstOrDefault();}
        var Box=new TextBox{Header=T(Title+"のパス（"+Patterns+"）",Title+" path ("+Patterns+")","Ruta de "+Title+" ("+Patterns+")",Title+"的路径（"+Patterns+"）",Title+" 경로("+Patterns+")")};
        var Dialog=new UiDialog{XamlRoot=this.DialogRoot,Title=Title,Content=Box,PrimaryButtonText=T("選ぶ","Choose","Elegir","选择","선택"),CloseButtonText=T("戻る","Back","Volver","返回","뒤로")};
        if(await Dialog.ShowAsync()!=ContentDialogResult.Primary||Box.Text.Trim().Length==0){return null;}
        return Box.Text.Trim().Trim('"');
    }
}

/// <summary>楽譜を書いて曲にする画面と、場面で変わる曲を作る画面。</summary>
internal sealed partial class DccAudioPane:UserControl{
    private const int VisibleBars=4;
    private static (string Label,int Sixteenths)[] Lengths=>[(T("16 分音符","16th note","Semicorchea","16 分音符","16분음표"),1),(T("8 分音符","8th note","Corchea","8 分音符","8분음표"),2),(T("4 分音符","Quarter note","Negra","4 分音符","4분음표"),4),(T("2 分音符","Half note","Blanca","2 分音符","2분음표"),8),(T("全音符","Whole note","Redonda","全音符","온음표"),16)];
    private static (string Label,DccWaveKind Wave)[] Timbres=>[(T("やわらかい音","Soft tone","Sonido suave","柔和音色","부드러운 음"),DccWaveKind.Triangle),(T("丸い音","Round tone","Sonido redondo","圆润音色","둥근 음"),DccWaveKind.Sine),(T("電子音","Electronic tone","Sonido electrónico","电子音","전자음"),DccWaveKind.Square),(T("鋭い音","Sharp tone","Sonido agudo","尖锐音色","날카로운 음"),DccWaveKind.Saw)];

    private readonly Func<string> GameDirectory;
    private readonly Func<string> ExportRoot;
    private readonly Action<string> Notify;
    private readonly Func<DccMusicMap,DccRenderedMusic,bool,(DccSavedAssetResult Saved,bool Placed)> SaveMusic;
    private readonly Func<DccAdaptiveAudioRecipe,DccAdaptiveLayers,bool,(DccSavedAssetResult Saved,bool Placed)> SaveAdaptive;
    private readonly Func<string,string,Task<string?>> PickFile;

    private DccMusicMap Map=NewSong();
    private DccRenderedMusic? Rendered;
    private int FirstBar;
    private int NoteLength=4;
    private bool ShowingLoaded;

    private readonly DccRecipeBar SongBar;
    private readonly ToggleButton AdaptiveTab,ListenToggle;
    private readonly Button HumButton;
    private readonly Image RollImage=new(){Stretch=Stretch.Fill};
    private readonly Border RollHost;
    private readonly NumberBox BpmBox,BarsBox;
    private readonly ComboBox TimbreBox;
    private readonly Slider BrightnessSlider;
    private readonly TextBlock BarText=new(){Foreground=Ui.Brush("UiSub"),VerticalAlignment=VerticalAlignment.Center};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};
    private readonly StackPanel SongPanel=new(){Spacing=UiScale.Gap};
    private DispatcherQueueTimer? ListenTimer;
    private DateTime ListenUntil;
    private XamlRoot? WatchedRoot;

    internal DccAudioPane(
        Func<string> GameDirectory,
        Func<string> ExportRoot,
        Action<string> Notify,
        Func<DccMusicMap,DccRenderedMusic,bool,(DccSavedAssetResult Saved,bool Placed)> SaveMusic,
        Func<DccAdaptiveAudioRecipe,DccAdaptiveLayers,bool,(DccSavedAssetResult Saved,bool Placed)> SaveAdaptive,
        Func<string,string,Task<string?>> PickFile){
        this.GameDirectory=GameDirectory;
        this.ExportRoot=ExportRoot;
        this.Notify=Notify;
        this.SaveMusic=SaveMusic;
        this.SaveAdaptive=SaveAdaptive;
        this.PickFile=PickFile;

        this.AdaptiveTab=DccPaneParts.Toggle("layers",T("動的BGM・空間音響","Adaptive music / spatial audio","Música dinámica / audio 3D","动态音乐·空间音效","동적 BGM·공간 음향"),()=>this.SetAdaptiveMode(this.AdaptiveTab!.IsChecked==true));
        this.ListenToggle=DccPaneParts.Toggle("run",T("聞く","Listen","Escuchar","试听","듣기"),()=>{
            if(StudioAudio.IsPreviewing){this.StopListening();}else if(!DccRecipeBar.Attempt(this.Report,this.Listen)){this.StopListening();}
        });
        this.HumButton=Ui.Button("mic",T("鼻歌から作曲","Compose by humming","Componer tarareando","哼唱作曲","흥얼거려 작곡"),this.AskHumming);
        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        foreach(var Item in new FrameworkElement[]{
            this.AdaptiveTab,this.ListenToggle,this.HumButton,
            Ui.Button("ok",T("音の検査","Check sound","Revisar audio","音频检查","소리 검사"),()=>DccRecipeBar.Attempt(this.Report,this.InspectSound)),
            Ui.Button("export",T("WAV 出力","Export WAV","Exportar WAV","导出 WAV","WAV 내보내기"),()=>DccRecipeBar.Attempt(this.Report,this.ExportWav)),
            Ui.Button("save",T("保存","Save","Guardar","保存","저장"),()=>this.Save(Place:false)),
            Ui.PrimaryButton("save",T("保存＋シーンに置く","Save + place","Guardar + colocar","保存并放置","저장+씬 배치"),()=>this.Save(Place:true))
        }){TopBar.Children.Add(Item);}

        this.BpmBox=MakeNumber(T("速さ（BPM）","Tempo (BPM)","Tempo (BPM)","速度（BPM）","빠르기(BPM)"),40,220,this.Map.Bpm,5,Value=>{
            this.Map.Bpm=Value;
            this.SongChanged();
        });
        this.BarsBox=MakeNumber(T("長さ（小節）","Length (bars)","Duración (compases)","长度（小节）","길이(마디)"),1,64,DccMusicRenderer.BarCount(this.Map),1,this.SetBars);
        this.SongBar=new DccRecipeBar(T("曲","Song","Canción","曲子","곡"),GameDirectory,"Assets/Audio",".music.json",this.Map.Title,Json=>this.ShowSong(DccMusicMap.ReadJson(Json)),()=>this.ShowSong(NewSong()),Notify);
        this.TimbreBox=DccPaneParts.Choices(T("音色","Tone","Timbre","音色","음색"),Timbres.Select(static Entry=>Entry.Label),Index=>{
            if(this.ShowingLoaded){return;}
            this.Map.Wave=Timbres[Index].Wave;
            this.SongChanged();
        });
        var LengthBox=DccPaneParts.Choices(T("置く音符の長さ","Note length","Duración de nota","放置音符的时值","놓을 음표 길이"),Lengths.Select(static Entry=>Entry.Label),Index=>this.NoteLength=Lengths[Index].Sixteenths);
        LengthBox.SelectedIndex=2;
        this.SongPanel.Children.Add(Ui.Line("sound",T("曲","Song","Canción","曲子","곡")));
        this.SongPanel.Children.Add(this.SongBar);
        this.SongPanel.Children.Add(this.BpmBox);
        this.SongPanel.Children.Add(this.BarsBox);
        this.SongPanel.Children.Add(DccPaneParts.Note(T("置く音符の長さ","Note length","Duración de nota","放置音符的时值","놓을 음표 길이")));
        this.SongPanel.Children.Add(LengthBox);
        this.SongPanel.Children.Add(DccPaneParts.Note(T("音色","Tone","Timbre","音色","음색")));
        this.SongPanel.Children.Add(this.TimbreBox);
        this.SongPanel.Children.Add(DccPaneParts.Slider(T("音の明るさ（Hz）","Brightness (Hz)","Brillo (Hz)","音色亮度（Hz）","소리 밝기(Hz)"),600,9000,this.Map.BrightnessHz,Value=>{
            if(this.ShowingLoaded){return;}
            this.Map.BrightnessHz=(float)Value;
            this.SongChanged();
        },out this.BrightnessSlider));
        var Pages=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        Pages.Children.Add(Ui.IconButton("minus",T("前の小節","Previous bars","Compás anterior","上一小节","이전 마디"),()=>this.TurnPage(-VisibleBars)));
        Pages.Children.Add(Ui.IconButton("plus",T("次の小節","Next bars","Compás siguiente","下一小节","다음 마디"),()=>this.TurnPage(VisibleBars)));
        Pages.Children.Add(this.BarText);
        this.SongPanel.Children.Add(Pages);
        this.SongPanel.Children.Add(DccPaneParts.Note(T("空いたマスを押すと音符を置き、音符を押すと消します。黒い行は、ピアノの黒い鍵盤の音です。","Click an empty cell to add a note, click a note to delete it. Dark rows are the black piano keys.","Pulse una casilla vacía para poner una nota y una nota para borrarla. Las filas oscuras son teclas negras.","点击空格放置音符，点击音符删除。深色行是钢琴黑键。","빈 칸을 누르면 음표를 놓고, 음표를 누르면 지웁니다. 검은 줄은 피아노의 검은 건반입니다.")));

        this.RollHost=new Border{Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.RollImage};
        AutomationProperties.SetName(this.RollHost,T("ピアノロールグリッド","Piano roll grid","Cuadrícula del piano roll","钢琴卷帘网格","피아노 롤 격자"));
        this.RollHost.PointerPressed+=this.OnRollPressed;
        // 絵は画面の画素数で描くので、置かれた大きさか拡大率が変わったら描き直す。
        this.RollHost.SizeChanged+=(_,_)=>this.Redraw();
        this.RollImage.SizeChanged+=(_,_)=>this.Redraw();
        this.Loaded+=(_,_)=>{
            this.Redraw();
            if(this.XamlRoot is not {} Screen||this.WatchedRoot==Screen){return;}
            this.WatchedRoot=Screen;
            var Raster=Screen.RasterizationScale;
            Screen.Changed+=(Root,_)=>{
                if(Raster==Root.RasterizationScale){return;}
                Raster=Root.RasterizationScale;
                this.Redraw();
            };
        };

        this.BuildAdaptivePanel();
        var Options=new StackPanel();
        Options.Children.Add(this.SongPanel);
        Options.Children.Add(this.AdaptivePanel);
        this.Content=DccPaneParts.Arrange(TopBar,this.RollHost,Options,this.SummaryText);
        this.ShowSong(this.Map);
    }

    private bool Adaptive=>this.AdaptiveTab.IsChecked==true;

    internal void SetAdaptiveMode(bool Enabled){
        this.StopListening();
        this.AdaptiveTab.IsChecked=Enabled;
        this.SongPanel.Visibility=Enabled?Visibility.Collapsed:Visibility.Visible;
        this.AdaptivePanel.Visibility=Enabled?Visibility.Visible:Visibility.Collapsed;
        this.HumButton.IsEnabled=!Enabled;
        if(Enabled){this.RefreshSongs();}
        this.Redraw();
    }

    internal void SetMode(bool Humming){
        if(Humming){this.SummaryText.Text=T("「鼻歌から作曲」を押し、歌って録音するか、録音した WAV を選ぶと、楽譜になります。","Press “Compose by humming”, then record your voice or choose a recorded WAV to turn it into notes.","Pulse «Componer tarareando» y grabe o elija un WAV para convertirlo en partitura.","点击“哼唱作曲”，录音或选择已录的 WAV，即可生成乐谱。","‘흥얼거려 작곡’을 누르고 녹음하거나 녹음한 WAV를 고르면 악보가 됩니다.");}
    }

    private static DccMusicMap NewSong()=>new(){
        Title="MainTheme",
        Sections=[new("Explore",0,1,["Lead"])],
        Notes=[new(60,0,4,0.85f),new(64,4,4,0.80f),new(67,8,4,0.90f),new(72,12,4,0.85f)]
    };

    private void Report(string Text){
        this.SummaryText.Text=Text;
        this.Notify(Text);
    }

    private static NumberBox MakeNumber(string Label,int Minimum,int Maximum,int Value,int Step,Action<int> Changed){
        var Box=new NumberBox{Header=Label,Minimum=Minimum,Maximum=Maximum,Value=Value,SmallChange=Step,SpinButtonPlacementMode=NumberBoxSpinButtonPlacementMode.Compact};
        AutomationProperties.SetName(Box,Label);
        Box.ValueChanged+=(_,Args)=>{
            if(double.IsNaN(Args.NewValue)){Box.Value=Args.OldValue;}
            else if(Args.NewValue!=Args.OldValue){Changed((int)Math.Clamp(Args.NewValue,Minimum,Maximum));}
        };
        return Box;
    }

    // ---- 楽譜 ----

    private void ShowSong(DccMusicMap Next){
        this.Map=Next;
        this.Rendered=null;
        this.FirstBar=0;
        this.ShowingLoaded=true;
        try{
            this.BpmBox.Value=Next.Bpm;
            this.BarsBox.Value=DccMusicRenderer.BarCount(Next);
            this.TimbreBox.SelectedIndex=Array.FindIndex(Timbres,Entry=>Entry.Wave==Next.Wave);
            this.BrightnessSlider.Value=Next.BrightnessHz;
        }finally{this.ShowingLoaded=false;}
        this.Redraw();
    }

    private void SongChanged(){
        if(this.ShowingLoaded){return;}
        this.Rendered=null;
        this.SongBar.MarkChanged();
        this.Redraw();
    }

    private void SetBars(int Bars){
        if(this.ShowingLoaded){return;}
        this.Map.BarCount=Bars;
        var Actual=DccMusicRenderer.BarCount(this.Map);
        this.SongChanged();
        if(Actual>Bars){
            this.ShowingLoaded=true;
            try{this.BarsBox.Value=Actual;}finally{this.ShowingLoaded=false;}
            this.Report(T($"{Actual} 小節目まで音符があります。短くするには、後ろの音符を先に消してください。",$"There are notes up to bar {Actual}. Delete the later notes before shortening.",$"Hay notas hasta el compás {Actual}. Borre las posteriores antes de acortar.",$"音符延续到第 {Actual} 小节。要缩短请先删除后面的音符。",$"{Actual}마디까지 음표가 있습니다. 줄이려면 뒤의 음표를 먼저 지우세요."));
        }
        this.TurnPage(0);
    }

    private void TurnPage(int Bars){
        var Count=DccMusicRenderer.BarCount(this.Map);
        this.FirstBar=Math.Clamp(this.FirstBar+Bars,0,(Count-1)/VisibleBars*VisibleBars);
        this.Redraw();
    }

    private DccPianoRollLayout CurrentLayout(){
        var PerBar=DccMusicRenderer.SixteenthsPerBar(this.Map);
        var Bars=Math.Clamp(DccMusicRenderer.BarCount(this.Map)-this.FirstBar,1,VisibleBars);
        return DccPianoRollLayout.For(this.Map,this.RollHost.ActualWidth-2,this.RollHost.ActualHeight-2,this.FirstBar*PerBar,Bars*PerBar);
    }

    private void OnRollPressed(object Sender,PointerRoutedEventArgs Args){
        if(this.Adaptive){return;}
        var Point=Args.GetCurrentPoint(this.RollHost).Position;
        // 枠の 1px の内側が絵。
        if(!this.CurrentLayout().TryCellAt(Point.X-1,Point.Y-1,out var Midi,out var Step)){return;}
        DccPianoRollEditing.Toggle(this.Map,Midi,Step,this.NoteLength);
        this.SongChanged();
    }

    private DccRenderedMusic CurrentMusic()=>this.Rendered??=DccMusicRenderer.Render(this.Map);

    // ---- 鼻歌 ----

    private void AskHumming(){
        var Seconds=8.0;
        var Panel=new StackPanel{Spacing=UiScale.Gap,MaxWidth=UiScale.Size(300)};
        var Popup=Ui.Flyout(Panel);
        Panel.Children.Add(DccPaneParts.Note(T("速さは、今の BPM に合わせて楽譜にします。録音は楽譜にしたら捨てます。","Notes follow the current BPM. The recording is discarded after transcription.","La partitura sigue el BPM actual. La grabación se descarta después.","按当前 BPM 生成乐谱。生成后录音即丢弃。","지금 BPM에 맞춰 악보를 만듭니다. 녹음은 악보로 만든 뒤 버립니다.")));
        Panel.Children.Add(DccPaneParts.Slider(T("録音の長さ（秒）","Recording length (s)","Duración de grabación (s)","录音时长（秒）","녹음 길이(초)"),3,15,Seconds,Value=>Seconds=Value,out _));
        Panel.Children.Add(Ui.Button("mic",T("マイクで録音する","Record with mic","Grabar con micrófono","用麦克风录音","마이크로 녹음"),()=>{
            Popup.Hide();
            this.Hum(async()=>{
                this.Report(T($"録音しています。{Seconds:0} 秒間、歌ってください。",$"Recording. Sing for {Seconds:0} seconds.",$"Grabando. Cante durante {Seconds:0} segundos.",$"正在录音。请哼唱 {Seconds:0} 秒。",$"녹음 중입니다. {Seconds:0}초 동안 노래하세요."));
                return await Task.Run(()=>{
                    var Devices=DccMediaDeviceDiscovery.Probe();
                    if(!Devices.HasFfmpeg){throw new InvalidOperationException(T("録音には ffmpeg が必要です。入れていないときは、録音した WAV を選んでください。","Recording requires ffmpeg. Without it, choose a recorded WAV.","Para grabar se necesita ffmpeg. Si no lo tiene, elija un WAV grabado.","录音需要 ffmpeg。未安装时请选择已录的 WAV。","녹음에는 ffmpeg가 필요합니다. 없으면 녹음한 WAV를 고르세요."));}
                    var Microphone=Devices.Devices.FirstOrDefault(static Device=>Device.Kind=="Microphone")??throw new InvalidOperationException(T("マイクが見つかりません。録音した WAV を選んでください。","No microphone found. Choose a recorded WAV.","No se encontró micrófono. Elija un WAV grabado.","未找到麦克风。请选择已录的 WAV。","마이크를 찾을 수 없습니다. 녹음한 WAV를 고르세요."));
                    return DccVideoFrameExtractor.CaptureFromMicrophoneDevice(Microphone,Seconds);
                });
            });
        }));
        Panel.Children.Add(Ui.Button("folder",T("WAV を選ぶ","Choose WAV","Elegir WAV","选择 WAV","WAV 선택"),()=>{
            Popup.Hide();
            this.Hum(async()=>{
                if(await this.PickFile(T("鼻歌の録音","Humming recording","Grabación de tarareo","哼唱录音","흥얼거림 녹음"),"*.wav") is not {} Chosen){return null;}
                return await Task.Run(()=>DccVideoFileWriter.ReadWavMono16(Chosen));
            });
        }));
        Popup.ShowAt(this.HumButton);
    }

    private async void Hum(Func<Task<(float[] MonoPcm,int SampleRate)?>> Input){
        this.HumButton.IsEnabled=false;
        try{
            if(await Input() is not {} Sound){return;}
            var Bpm=this.Map.Bpm;
            var Heard=await Task.Run(()=>DccHummingTranscriber.TranscribeHummingToMusicMap("",Sound.MonoPcm,Sound.SampleRate,Bpm));
            if(this.Map.Notes.Count==0){
                this.UseHumming(Heard);
                return;
            }
            this.Report(T($"{Heard.Notes.Count} 個の音符を聞き取りました。今の音符と置き換えるか、選んでください。",$"Heard {Heard.Notes.Count} notes. Choose whether to replace the current notes.",$"Se reconocieron {Heard.Notes.Count} notas. Elija si reemplazar las actuales.",$"识别出 {Heard.Notes.Count} 个音符。请选择是否替换现有音符。",$"음표 {Heard.Notes.Count}개를 알아들었습니다. 지금 음표와 바꿀지 선택하세요."));
            var Panel=new StackPanel{Spacing=UiScale.Gap,MaxWidth=UiScale.Size(300)};
            var Popup=Ui.Flyout(Panel);
            Panel.Children.Add(DccPaneParts.Note(T($"今の曲の {this.Map.Notes.Count} 個の音符を消して、聞き取った {Heard.Notes.Count} 個に置き換えます。",$"Deletes the {this.Map.Notes.Count} notes in this song and replaces them with the {Heard.Notes.Count} heard.",$"Borra las {this.Map.Notes.Count} notas de la canción y las reemplaza por las {Heard.Notes.Count} reconocidas.",$"将删除曲子中的 {this.Map.Notes.Count} 个音符，换成识别出的 {Heard.Notes.Count} 个。",$"지금 곡의 음표 {this.Map.Notes.Count}개를 지우고 알아들은 {Heard.Notes.Count}개로 바꿉니다.")));
            Panel.Children.Add(Ui.Button("check",T("置き換える","Replace","Reemplazar","替换","바꾸기"),()=>{
                Popup.Hide();
                this.UseHumming(Heard);
            }));
            Panel.Children.Add(Ui.Button("close",T("今の曲を残す","Keep current song","Conservar la canción","保留现有曲子","지금 곡 유지"),Popup.Hide));
            Popup.ShowAt(this.HumButton);
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.Report(Error.Message);
        }finally{this.HumButton.IsEnabled=!this.Adaptive;}
    }

    private void UseHumming(DccMusicMap Heard){
        var Next=DccMusicMap.ReadJson(this.Map.ToJson());
        Next.Notes=Heard.Notes;
        Next.Sections=Heard.Sections;
        Next.BarCount=Heard.BarCount;
        this.ShowSong(Next);
        this.SongBar.MarkChanged();
        this.Report(T($"鼻歌を {Heard.Notes.Count} 個の音符にしました。「聞く」で確かめられます。",$"Turned your humming into {Heard.Notes.Count} notes. Use “Listen” to check.",$"Tarareo convertido en {Heard.Notes.Count} notas. Compruébelo con «Escuchar».",$"已将哼唱转为 {Heard.Notes.Count} 个音符。可用“试听”确认。",$"흥얼거림을 음표 {Heard.Notes.Count}개로 만들었습니다. ‘듣기’로 확인하세요."));
    }

    // ---- 聞く、調べる、書き出す、保存する ----

    private (float[] Pcm,int SampleRate) CurrentSound(){
        if(this.Adaptive){
            var Mixed=DccAdaptiveAudioEngine.Mix(this.Recipe,this.CurrentLayers());
            return (Mixed.MonoPcm,Mixed.SampleRate);
        }
        var Music=this.CurrentMusic();
        return (Music.MonoPcm,Music.SampleRate);
    }

    private void Listen(){
        var (Pcm,SampleRate)=this.CurrentSound();
        StudioAudio.Preview(Pcm,SampleRate,Loop:true);
        this.ListenUntil=DateTime.UtcNow.AddSeconds(Math.Max(60,Pcm.Length*2.0/SampleRate));
        this.ListenToggle.IsChecked=true;
        Ui.SetIcon(this.ListenToggle,"stop");
        Ui.SetLabel(this.ListenToggle,T("止める","Stop","Detener","停止","멈추기"));
        if(this.ListenTimer==null){
            this.ListenTimer=this.DispatcherQueue.CreateTimer();
            this.ListenTimer.Interval=TimeSpan.FromMilliseconds(200);
            // 画面を閉じたら止める。鳴らしたまま忘れても、しばらくで止まる。
            this.ListenTimer.Tick+=(_,_)=>{if(!DccPaneParts.IsShown(this)||DateTime.UtcNow>this.ListenUntil){this.StopListening();}};
        }
        this.ListenTimer.Start();
    }

    private void StopListening(){
        this.ListenTimer?.Stop();
        StudioAudio.StopPreview();
        this.ListenToggle.IsChecked=false;
        Ui.SetIcon(this.ListenToggle,"run");
        Ui.SetLabel(this.ListenToggle,T("聞く","Listen","Escuchar","试听","듣기"));
    }

    private void InspectSound(){
        DccAiEarReport Report;
        if(this.Adaptive){Report=DccAdaptiveAudioEngine.Mix(this.Recipe,this.CurrentLayers()).AiEarReport;}
        else{Report=this.CurrentMusic().Report;}
        var Verdict=Report.Passed?T("合格","passed","correcto","合格","합격"):T("要調整","needs adjustment","requiere ajuste","需调整","조정 필요");
        var Clipping=Report.HasClipping?T("あり","yes","sí","有","있음"):T("なし","no","no","无","없음");
        this.Report(T($"音の検査 {Verdict} · いちばん大きい所 {Report.PeakAmplitude:0.00} / 平均の大きさ {Report.EstimatedLoudnessLufs:0.0} LUFS / 音割れ {Clipping} / くり返しのつなぎ目 {Report.LoopSeamDelta:0.000}",$"Sound check {Verdict} · peak {Report.PeakAmplitude:0.00} / loudness {Report.EstimatedLoudnessLufs:0.0} LUFS / clipping {Clipping} / loop seam {Report.LoopSeamDelta:0.000}",$"Revisión de audio {Verdict} · pico {Report.PeakAmplitude:0.00} / sonoridad {Report.EstimatedLoudnessLufs:0.0} LUFS / saturación {Clipping} / unión del bucle {Report.LoopSeamDelta:0.000}",$"音频检查 {Verdict} · 峰值 {Report.PeakAmplitude:0.00} / 平均响度 {Report.EstimatedLoudnessLufs:0.0} LUFS / 爆音 {Clipping} / 循环接缝 {Report.LoopSeamDelta:0.000}",$"소리 검사 {Verdict} · 최대 {Report.PeakAmplitude:0.00} / 평균 음량 {Report.EstimatedLoudnessLufs:0.0} LUFS / 클리핑 {Clipping} / 반복 이음매 {Report.LoopSeamDelta:0.000}"));
    }

    private void ExportWav(){
        var (Pcm,SampleRate)=this.CurrentSound();
        var Name=this.Adaptive?this.AdaptiveBar.AssetName:this.SongBar.AssetName;
        var Target=Path.Combine(this.ExportRoot(),$"{DccAssetBridge.SanitizeFileStem(Name,"music")}_{DateTime.Now:yyyyMMdd_HHmmss}.wav");
        DccVideoFileWriter.WriteWavMono16(Target,Pcm,SampleRate);
        this.Report(T($"WAV を書き出しました · {Target}（{(double)Pcm.Length/SampleRate:0.0} 秒）",$"Exported WAV · {Target} ({(double)Pcm.Length/SampleRate:0.0} s)",$"WAV exportado · {Target} ({(double)Pcm.Length/SampleRate:0.0} s)",$"已导出 WAV · {Target}（{(double)Pcm.Length/SampleRate:0.0} 秒）",$"WAV를 내보냈습니다 · {Target}({(double)Pcm.Length/SampleRate:0.0}초)"));
    }

    private void Save(bool Place){
        if(this.Adaptive){
            this.AdaptiveBar.Save(Name=>{
                this.Recipe.Name=Name;
                this.Report(DccPaneParts.SavedText(this.SaveAdaptive(this.Recipe,this.CurrentLayers(),Place),Place));
            });
            return;
        }
        this.SongBar.Save(Name=>{
            this.Map.Title=Name;
            this.Report(DccPaneParts.SavedText(this.SaveMusic(this.Map,this.CurrentMusic(),Place),Place));
        });
    }
}
