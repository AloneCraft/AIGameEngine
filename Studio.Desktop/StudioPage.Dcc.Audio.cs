using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private (DccSavedAssetResult Saved,bool Placed) SaveDccMusic(DccMusicMap Map,DccRenderedMusic Music,bool Place){
        var GameDirectory=this.CurrentGameDirectory();
        var Saved=DccAssetBridge.SaveMusicAsset(GameDirectory,Map,Music.MonoPcm,Music.SampleRate);
        if(Place){DccAssetBridge.WriteSharedSource(GameDirectory,DccMusicScene.SourcePath,DccMusicScene.SourceCode());}
        this.RefreshFilesIfOpen();
        var Wav=Saved.SidecarRelativePaths[0];
        var Placed=Place&&this.PlaceInOpenScene(Map.Title,Wav,Scene=>DccMusicScene.Place(Scene,Map.Title,Wav));
        this.RecordDccHistory("Audio",$"音楽保存: {Map.Title}","Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath,["Bpm"]=Map.Bpm.ToString()});
        return (Saved,Placed);
    }

    private (DccSavedAssetResult Saved,bool Placed) SaveDccAdaptiveAudio(DccAdaptiveAudioRecipe Recipe,DccAdaptiveLayers Layers,bool Place){
        var Saved=DccAssetBridge.SaveAdaptiveAudioAsset(this.CurrentGameDirectory(),Recipe,Layers);
        this.RefreshFilesIfOpen();
        var Placed=Place&&this.PlaceInOpenScene(Recipe.Name,Saved.SidecarRelativePaths[0],Scene=>DccMusicScene.Place(Scene,Recipe,Saved.SidecarRelativePaths));
        this.RecordDccHistory("Audio",$"動的音響保存: {Recipe.Name} ({Recipe.State}/{Recipe.ReverbSpace})","Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return (Saved,Placed);
    }

    /// <summary>ファイルを 1 つ選ぶ。やめたら null。</summary>
    private async Task<string?> PickDccFile(string Title,string Patterns){
        if(OperatingSystem.IsWindows()){return (await FileChooser.Pick(this.HostWindow,Title,Patterns)).FirstOrDefault();}
        var Box=new TextBox{Header=Title+"のパス（"+Patterns+"）"};
        var Dialog=new UiDialog{XamlRoot=this.DialogRoot,Title=Title,Content=Box,PrimaryButtonText="選ぶ",CloseButtonText="戻る"};
        if(await Dialog.ShowAsync()!=ContentDialogResult.Primary||Box.Text.Trim().Length==0){return null;}
        return Box.Text.Trim().Trim('"');
    }
}

/// <summary>楽譜を書いて曲にする画面と、場面で変わる曲を作る画面。</summary>
internal sealed partial class DccAudioPane:UserControl{
    private const int VisibleBars=4;
    private static readonly (string Label,int Sixteenths)[] Lengths=[("16 分音符",1),("8 分音符",2),("4 分音符",4),("2 分音符",8),("全音符",16)];
    private static readonly (string Label,DccWaveKind Wave)[] Timbres=[("やわらかい音",DccWaveKind.Triangle),("丸い音",DccWaveKind.Sine),("電子音",DccWaveKind.Square),("鋭い音",DccWaveKind.Saw)];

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

        this.AdaptiveTab=DccPaneParts.Toggle("layers","動的BGM・空間音響",()=>this.SetAdaptiveMode(this.AdaptiveTab!.IsChecked==true));
        this.ListenToggle=DccPaneParts.Toggle("run","聞く",()=>{
            if(StudioAudio.IsPreviewing){this.StopListening();}else if(!DccRecipeBar.Attempt(this.Report,this.Listen)){this.StopListening();}
        });
        this.HumButton=Ui.Button("mic","鼻歌から作曲",this.AskHumming);
        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        foreach(var Item in new FrameworkElement[]{
            this.AdaptiveTab,this.ListenToggle,this.HumButton,
            Ui.Button("ok","音の検査",()=>DccRecipeBar.Attempt(this.Report,this.InspectSound)),
            Ui.Button("export","WAV 出力",()=>DccRecipeBar.Attempt(this.Report,this.ExportWav)),
            Ui.Button("save","保存",()=>this.Save(Place:false)),
            Ui.PrimaryButton("save","保存＋シーンに置く",()=>this.Save(Place:true))
        }){TopBar.Children.Add(Item);}

        this.BpmBox=MakeNumber("速さ（BPM）",40,220,this.Map.Bpm,5,Value=>{
            this.Map.Bpm=Value;
            this.SongChanged();
        });
        this.BarsBox=MakeNumber("長さ（小節）",1,64,DccMusicRenderer.BarCount(this.Map),1,this.SetBars);
        this.SongBar=new DccRecipeBar("曲",GameDirectory,"Assets/Audio",".music.json",this.Map.Title,Json=>this.ShowSong(DccMusicMap.ReadJson(Json)),()=>this.ShowSong(NewSong()),Notify);
        this.TimbreBox=DccPaneParts.Choices("音色",Timbres.Select(static Entry=>Entry.Label),Index=>{
            if(this.ShowingLoaded){return;}
            this.Map.Wave=Timbres[Index].Wave;
            this.SongChanged();
        });
        var LengthBox=DccPaneParts.Choices("置く音符の長さ",Lengths.Select(static Entry=>Entry.Label),Index=>this.NoteLength=Lengths[Index].Sixteenths);
        LengthBox.SelectedIndex=2;
        this.SongPanel.Children.Add(Ui.Line("sound","曲"));
        this.SongPanel.Children.Add(this.SongBar);
        this.SongPanel.Children.Add(this.BpmBox);
        this.SongPanel.Children.Add(this.BarsBox);
        this.SongPanel.Children.Add(DccPaneParts.Note("置く音符の長さ"));
        this.SongPanel.Children.Add(LengthBox);
        this.SongPanel.Children.Add(DccPaneParts.Note("音色"));
        this.SongPanel.Children.Add(this.TimbreBox);
        this.SongPanel.Children.Add(DccPaneParts.Slider("音の明るさ（Hz）",600,9000,this.Map.BrightnessHz,Value=>{
            if(this.ShowingLoaded){return;}
            this.Map.BrightnessHz=(float)Value;
            this.SongChanged();
        },out this.BrightnessSlider));
        var Pages=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        Pages.Children.Add(Ui.IconButton("minus","前の小節",()=>this.TurnPage(-VisibleBars)));
        Pages.Children.Add(Ui.IconButton("plus","次の小節",()=>this.TurnPage(VisibleBars)));
        Pages.Children.Add(this.BarText);
        this.SongPanel.Children.Add(Pages);
        this.SongPanel.Children.Add(DccPaneParts.Note("空いたマスを押すと音符を置き、音符を押すと消します。黒い行は、ピアノの黒い鍵盤の音です。"));

        this.RollHost=new Border{Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.RollImage};
        AutomationProperties.SetName(this.RollHost,"ピアノロールグリッド");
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
        if(Humming){this.SummaryText.Text="「鼻歌から作曲」を押し、歌って録音するか、録音した WAV を選ぶと、楽譜になります。";}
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
            this.Report($"{Actual} 小節目まで音符があります。短くするには、後ろの音符を先に消してください。");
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
        Panel.Children.Add(DccPaneParts.Note("速さは、今の BPM に合わせて楽譜にします。録音は楽譜にしたら捨てます。"));
        Panel.Children.Add(DccPaneParts.Slider("録音の長さ（秒）",3,15,Seconds,Value=>Seconds=Value,out _));
        Panel.Children.Add(Ui.Button("mic","マイクで録音する",()=>{
            Popup.Hide();
            this.Hum(async()=>{
                this.Report($"録音しています。{Seconds:0} 秒間、歌ってください。");
                return await Task.Run(()=>{
                    var Devices=DccMediaDeviceDiscovery.Probe();
                    if(!Devices.HasFfmpeg){throw new InvalidOperationException("録音には ffmpeg が必要です。入れていないときは、録音した WAV を選んでください。");}
                    var Microphone=Devices.Devices.FirstOrDefault(static Device=>Device.Kind=="Microphone")??throw new InvalidOperationException("マイクが見つかりません。録音した WAV を選んでください。");
                    return DccVideoFrameExtractor.CaptureFromMicrophoneDevice(Microphone,Seconds);
                });
            });
        }));
        Panel.Children.Add(Ui.Button("folder","WAV を選ぶ",()=>{
            Popup.Hide();
            this.Hum(async()=>{
                if(await this.PickFile("鼻歌の録音","*.wav") is not {} Chosen){return null;}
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
            this.Report($"{Heard.Notes.Count} 個の音符を聞き取りました。今の音符と置き換えるか、選んでください。");
            var Panel=new StackPanel{Spacing=UiScale.Gap,MaxWidth=UiScale.Size(300)};
            var Popup=Ui.Flyout(Panel);
            Panel.Children.Add(DccPaneParts.Note($"今の曲の {this.Map.Notes.Count} 個の音符を消して、聞き取った {Heard.Notes.Count} 個に置き換えます。"));
            Panel.Children.Add(Ui.Button("check","置き換える",()=>{
                Popup.Hide();
                this.UseHumming(Heard);
            }));
            Panel.Children.Add(Ui.Button("close","今の曲を残す",Popup.Hide));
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
        this.Report($"鼻歌を {Heard.Notes.Count} 個の音符にしました。「聞く」で確かめられます。");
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
        Ui.SetLabel(this.ListenToggle,"止める");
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
        Ui.SetLabel(this.ListenToggle,"聞く");
    }

    private void InspectSound(){
        DccAiEarReport Report;
        if(this.Adaptive){Report=DccAdaptiveAudioEngine.Mix(this.Recipe,this.CurrentLayers()).AiEarReport;}
        else{Report=this.CurrentMusic().Report;}
        this.Report($"音の検査 {(Report.Passed?"合格":"要調整")} · いちばん大きい所 {Report.PeakAmplitude:0.00} / 平均の大きさ {Report.EstimatedLoudnessLufs:0.0} LUFS / 音割れ {(Report.HasClipping?"あり":"なし")} / くり返しのつなぎ目 {Report.LoopSeamDelta:0.000}");
    }

    private void ExportWav(){
        var (Pcm,SampleRate)=this.CurrentSound();
        var Name=this.Adaptive?this.AdaptiveBar.AssetName:this.SongBar.AssetName;
        var Target=Path.Combine(this.ExportRoot(),$"{DccAssetBridge.SanitizeFileStem(Name,"music")}_{DateTime.Now:yyyyMMdd_HHmmss}.wav");
        DccVideoFileWriter.WriteWavMono16(Target,Pcm,SampleRate);
        this.Report($"WAV を書き出しました · {Target}（{(double)Pcm.Length/SampleRate:0.0} 秒）");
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
