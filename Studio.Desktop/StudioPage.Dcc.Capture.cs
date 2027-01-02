using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 実写演技の画面。動画、位置の JSON、WAV、カメラ、マイクから演技を取り込み、選んだ物の動き、表情、声として演出に入れる。
/// 取り込めなかったときは理由を出して止め、代わりのデータは作らない。
/// </summary>
internal sealed partial class DccCapturePane:UserControl{
    private const int CaptureFps=15;
    private readonly Func<string> GameDirectory;
    private readonly Func<string?> SceneText;
    private readonly Func<DccTimelineDocument> Timeline;
    private readonly Func<long> Now;
    private readonly Func<string?,string?> Player;
    private readonly Action<string,string> TimelineChanged;
    private readonly Action<string> Notify;
    private readonly Action FilesChanged;
    private readonly ToggleButton PerfModeTab;
    private readonly ToggleButton DialogueModeTab;
    private readonly Grid PerfPanel=new(){RowSpacing=UiScale.Gap};
    private readonly DccRecipeBar PerfBar;
    private readonly TextBox FilePathBox=new(){PlaceholderText=T("動画（mp4、mov など）、位置の JSON、声の WAV","Video (mp4, mov, etc.), position JSON, voice WAV","Vídeo (mp4, mov, etc.), JSON de posiciones, voz WAV","视频（mp4、mov 等）、位置 JSON、语音 WAV","동영상(mp4, mov 등), 위치 JSON, 음성 WAV")};
    private readonly ComboBox InferenceBox=new();
    private readonly TextBox PoseEndpointBox=new(){Text="http://127.0.0.1:8765/v1/pose/estimate",PlaceholderText=T("姿勢推定の API の URL","Pose estimation API URL","URL de la API de estimación de pose","姿态估计 API 的 URL","자세 추정 API의 URL"),Visibility=Visibility.Collapsed};
    private readonly ComboBox DeviceBox=new(){MinWidth=UiScale.Size(160),PlaceholderText=T("まだ調べていません","Not checked yet","Aún sin buscar","尚未检查","아직 확인 안 함")};
    private readonly NumberBox SecondsBox=DccAsk.Number(3,1,DccVideoFrameExtractor.MostSeconds,1,static _=>{});
    private readonly ComboBox TargetBox=new(){MinWidth=UiScale.Size(140),PlaceholderText=T("シーンを開いてください","Open a scene","Abre una escena","请打开场景","씬을 여세요")};
    private readonly CheckBox BodyCheck=new(),FeetCheck=new(),FaceCheck=new(),VoiceCheck=new();
    private readonly Button ApplyButton;
    private readonly List<Button> CaptureButtons=[];
    private readonly Image GraphImage=new(){Stretch=Stretch.Fill};
    private readonly Border GraphHost;
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap,Text=T("まだ何も取り込んでいません。","Nothing imported yet.","Aún no se ha importado nada.","尚未导入任何内容。","아직 아무것도 가져오지 않았습니다.")};
    private DccCapturedPerformance? Captured;
    private IReadOnlyList<DccMediaDeviceInfo> Devices=[];
    private bool Working;

    /// <param name="SceneText">開いているシーンの文。開いていなければ null。</param>
    /// <param name="Now">演出の今の時刻。</param>
    /// <param name="TimelineChanged">演出に入れた後に呼ぶ。履歴の名前と、画面に出す文を渡す。</param>
    /// <param name="FilesChanged">ゲームのフォルダーに保存した後に呼ぶ。</param>
    /// <param name="ReplaceTimeline">会話から作った演出で、今の演出を置き換える。</param>
    internal DccCapturePane(Func<string> GameDirectory,Func<string?> SceneText,Func<DccTimelineDocument> Timeline,Func<long> Now,Func<string?,string?> Player,Action<string,string> TimelineChanged,Action<DccDialogueCutsceneResult> ReplaceTimeline,Action<string> Notify,Action FilesChanged){
        this.GameDirectory=GameDirectory;
        this.SceneText=SceneText;
        this.Timeline=Timeline;
        this.Now=Now;
        this.Player=Player;
        this.TimelineChanged=TimelineChanged;
        this.ReplaceTimeline=ReplaceTimeline;
        this.Notify=Notify;
        this.FilesChanged=FilesChanged;
        this.PerfModeTab=Tab("video",T("実写演技・音声","Live acting & voice","Actuación y voz","真人表演和语音","실사 연기·음성"),false);
        this.DialogueModeTab=Tab("chat",T("会話・カットシーン","Dialogue & cutscenes","Diálogos y cinemáticas","对话和过场动画","대화·컷신"),true);
        this.PerfBar=new DccRecipeBar(T("演技","Performance","Actuación","表演","연기"),GameDirectory,DccAssetBridge.PerformanceFolder,DccCapturedPerformance.Suffix,T("演技","Performance","Actuación","表演","연기"),
            Json=>this.ShowCaptured(DccCapturedPerformance.ReadJson(Json),T("保存した演技を開きました。","Saved performance opened.","Actuación guardada abierta.","已打开保存的表演。","저장한 연기를 열었습니다."),false),()=>this.ShowCaptured(null,T("まだ何も取り込んでいません。","Nothing imported yet.","Aún no se ha importado nada.","尚未导入任何内容。","아직 아무것도 가져오지 않았습니다."),false),this.Say);
        this.ApplyButton=Ui.PrimaryButton("timeline",T("タイムラインへ反映","Apply to timeline","Aplicar a la línea de tiempo","应用到时间轴","타임라인에 반영"),()=>DccRecipeBar.Attempt(this.Say,this.ApplyToTimeline));
        this.GraphHost=new Border{Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.GraphImage};
        this.GraphHost.SizeChanged+=(_,_)=>this.RenderGraph();
        this.BuildPerformancePanel();
        this.BuildDialoguePanel();

        var Tabs=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        Tabs.Children.Add(this.PerfModeTab);
        Tabs.Children.Add(this.DialogueModeTab);
        var Layout=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.Children.Add(new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),Child=Tabs});
        Grid.SetRow(this.PerfPanel,1);
        Layout.Children.Add(this.PerfPanel);
        Grid.SetRow(this.DialoguePanel,1);
        Layout.Children.Add(this.DialoguePanel);
        var Footer=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),Child=this.SummaryText};
        Grid.SetRow(Footer,2);
        Layout.Children.Add(Footer);
        this.Content=Layout;
        this.SetCaptureTab(false);
        this.ShowChoices();
    }

    internal void SetCaptureTab(bool DialogueMode){
        this.PerfModeTab.IsChecked=!DialogueMode;
        this.DialogueModeTab.IsChecked=DialogueMode;
        (this.PerfPanel.Visibility,this.DialoguePanel.Visibility)=(Visibility.Visible,Visibility.Collapsed);
        if(DialogueMode){
            (this.PerfPanel.Visibility,this.DialoguePanel.Visibility)=(Visibility.Collapsed,Visibility.Visible);
            this.RefreshMusic();
            DccRecipeBar.Attempt(this.Say,this.PreviewDialogueCutscene);
        }
    }

    /// <summary>開いているシーンにある物を、動かす相手の候補にする。</summary>
    internal void RefreshTargets(){
        var Chosen=this.TargetBox.SelectedItem as string;
        this.TargetBox.Items.Clear();
        if(this.SceneText() is {} Scene){
            DccRecipeBar.Attempt(this.Say,()=>{
                foreach(var Target in DccTimelineScene.Targets(Scene,this.Player(Scene))){
                    if(Target.Items.Any(static Item=>Item.Id=="Position")){this.TargetBox.Items.Add(Target.Name);}
                }
            });
        }
        if(Chosen!=null){this.TargetBox.SelectedIndex=this.TargetBox.Items.IndexOf(Chosen);}
        this.ShowChoices();
    }

    private ToggleButton Tab(string Icon,string Label,bool Dialogue){
        var Made=new ToggleButton();
        Ui.SetIcon(Made,Icon);
        Ui.SetLabel(Made,Label);
        AutomationProperties.SetName(Made,Label);
        Made.Click+=(_,_)=>this.SetCaptureTab(Dialogue);
        return Made;
    }

    private void Say(string Text){
        this.SummaryText.Text=Text;
        this.Notify(Text);
    }

    private void BuildPerformancePanel(){
        AutomationProperties.SetName(this.FilePathBox,T("実写または音声ファイルのパス","Video or audio file path","Ruta del archivo de vídeo o audio","实拍或音频文件路径","실사 또는 음성 파일 경로"));
        AutomationProperties.SetName(this.InferenceBox,T("姿勢推定プロバイダー","Pose estimation provider","Proveedor de estimación de pose","姿态估计提供方","자세 추정 제공자"));
        AutomationProperties.SetName(this.PoseEndpointBox,T("姿勢推定 API URL","Pose estimation API URL","URL de la API de pose","姿态估计 API URL","자세 추정 API URL"));
        AutomationProperties.SetName(this.DeviceBox,T("カメラとマイク","Cameras and microphones","Cámaras y micrófonos","摄像头和麦克风","카메라와 마이크"));
        AutomationProperties.SetName(this.SecondsBox,T("取り込む長さ（秒）","Capture length (s)","Duración de captura (s)","采集时长（秒）","가져올 길이(초)"));
        AutomationProperties.SetName(this.TargetBox,T("演技で動かす物","Object driven by the performance","Objeto que actúa","由表演驱动的对象","연기로 움직일 대상"));
        this.InferenceBox.Items.Add(T("内蔵の簡易版（明るさから見積もる）","Built-in simple (from brightness)","Integrado simple (por brillo)","内置简易版（按亮度估算）","내장 간이판(밝기로 추정)"));
        this.InferenceBox.Items.Add(T("姿勢推定の API（MediaPipe / ONNX 互換）","Pose API (MediaPipe / ONNX compatible)","API de pose (compatible con MediaPipe / ONNX)","姿态估计 API（兼容 MediaPipe / ONNX）","자세 추정 API(MediaPipe / ONNX 호환)"));
        this.InferenceBox.SelectedIndex=0;
        ToolTipService.SetToolTip(this.InferenceBox,T("内蔵の簡易版は、明るい所の動きから腰と足のおよその位置を見積もります。人の骨格は見分けません。","The built-in simple version roughly estimates hip and foot positions from movement of bright areas. It does not recognize a human skeleton.","La versión integrada estima aproximadamente la cadera y los pies según el movimiento de las zonas claras. No reconoce el esqueleto humano.","内置简易版根据亮部的运动大致估计腰和脚的位置，不识别人体骨架。","내장 간이판은 밝은 곳의 움직임으로 허리와 발의 대략적인 위치를 추정합니다. 사람의 골격은 구분하지 않습니다."));
        this.InferenceBox.SelectionChanged+=(_,_)=>{
            this.PoseEndpointBox.Visibility=Visibility.Collapsed;
            if(this.InferenceBox.SelectedIndex==1){this.PoseEndpointBox.Visibility=Visibility.Visible;}
        };
        var FileRow=new Grid{ColumnSpacing=UiScale.Gap};
        FileRow.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        FileRow.Children.Add(this.FilePathBox);
        void AddToFileRow(Button Made){
            FileRow.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            Grid.SetColumn(Made,FileRow.ColumnDefinitions.Count-1);
            FileRow.Children.Add(Made);
            this.CaptureButtons.Add(Made);
        }
        AddToFileRow(Ui.Button("folder",T("選ぶ","Browse","Elegir","选择","선택"),this.ChooseFile));
        AddToFileRow(Ui.Button("import",T("ファイルから取り込む","Import from file","Importar de archivo","从文件导入","파일에서 가져오기"),this.LoadFromPath));

        var DeviceRow=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        var Probe=Ui.Button("mic",T("カメラとマイクを調べる","Find cameras & mics","Buscar cámaras y micros","查找摄像头和麦克风","카메라·마이크 확인"),this.ProbeMediaDevices);
        var Record=Ui.Button("run",T("取り込む","Capture","Capturar","采集","가져오기"),this.CaptureFromRealDevice);
        this.CaptureButtons.Add(Probe);
        this.CaptureButtons.Add(Record);
        DeviceRow.Children.Add(this.InferenceBox);
        DeviceRow.Children.Add(Probe);
        DeviceRow.Children.Add(this.DeviceBox);
        DeviceRow.Children.Add(this.SecondsBox);
        DeviceRow.Children.Add(Ui.Text(T("秒","s","s","秒","초"),Quiet:true));
        DeviceRow.Children.Add(Record);

        var ApplyRow=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        ApplyRow.Children.Add(this.TargetBox);
        foreach(var (Check,Label) in new[]{(this.BodyCheck,T("体の位置","Body position","Posición del cuerpo","身体位置","몸 위치")),(this.FeetCheck,T("足","Feet","Pies","脚","발")),(this.FaceCheck,T("表情","Expression","Expresión","表情","표정")),(this.VoiceCheck,T("声","Voice","Voz","声音","목소리"))}){
            Check.Content=Label;
            AutomationProperties.SetName(Check,Label+T("を入れる",": include",": incluir","（放入）"," 넣기"));
            ApplyRow.Children.Add(Check);
        }
        this.TargetBox.SelectionChanged+=(_,_)=>this.ShowChoices();
        ApplyRow.Children.Add(this.ApplyButton);
        ApplyRow.Children.Add(Ui.Button("save",T("演技を保存","Save performance","Guardar actuación","保存表演","연기 저장"),()=>this.SavePerformance()));

        foreach(var Part in DeviceRow.Children.Concat(ApplyRow.Children).OfType<FrameworkElement>()){Part.VerticalAlignment=VerticalAlignment.Center;}
        var Top=new StackPanel{Spacing=UiScale.Gap,Background=Ui.Brush("UiPanel"),Padding=new Thickness(1)};
        Top.Children.Add(this.PerfBar);
        Top.Children.Add(FileRow);
        Top.Children.Add(Wide(DeviceRow));
        Top.Children.Add(this.PoseEndpointBox);
        Top.Children.Add(Wide(ApplyRow));
        this.PerfPanel.RowDefinitions.Add(new(){Height=GridLength.Auto});
        this.PerfPanel.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        this.PerfPanel.Children.Add(Top);
        Grid.SetRow(this.GraphHost,1);
        this.PerfPanel.Children.Add(this.GraphHost);
    }

    /// <summary>入りきらない行は、横に動かせるようにする。</summary>
    private static ScrollViewer Wide(UIElement Row)=>new(){Content=Row,HorizontalScrollMode=ScrollMode.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};

    private async void ChooseFile(){
        try{
            if(!OperatingSystem.IsWindows()){throw new PlatformNotSupportedException(T("ファイルを選ぶ窓は、Windows 版の Studio で使えます。左の欄に、ファイルの場所を入れてください。","The file picker is available in the Windows version of Studio. Enter the file path in the field on the left.","El selector de archivos está disponible en la versión de Windows de Studio. Escribe la ruta en el campo de la izquierda.","文件选择窗口仅在 Windows 版 Studio 中可用。请在左侧栏输入文件路径。","파일 선택 창은 Windows 버전 Studio에서 사용할 수 있습니다. 왼쪽 칸에 파일 위치를 입력하세요."));}
            var Paths=await FileChooser.Pick(null,T("取り込む演技","Performance to import","Actuación a importar","要导入的表演","가져올 연기"),"*.mp4;*.mov;*.webm;*.mkv;*.avi;*.wav;*.json");
            if(Paths.Length>0){this.FilePathBox.Text=Paths[0];}
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.Say(Error.Message);}
    }

    private IDccPoseInferenceProvider SelectedProvider(){
        if(this.InferenceBox.SelectedIndex==1){return new DccHttpPoseInferenceProvider(new(this.PoseEndpointBox.Text.Trim()));}
        return new DccBuiltinMotionPoseEstimator();
    }

    private void LoadFromPath()=>DccRecipeBar.Attempt(this.Say,()=>{
        var Source=this.FilePathBox.Text.Trim().Trim('"');
        if(Source.Length==0){throw new InvalidOperationException(T("取り込むファイルを選んでください。","Choose a file to import.","Elige un archivo para importar.","请选择要导入的文件。","가져올 파일을 선택하세요."));}
        if(!File.Exists(Source)){throw new InvalidOperationException(T($"「{Source}」がありません。取り込んでいません。",$"\"{Source}\" does not exist. Nothing was imported.",$"«{Source}» no existe. No se ha importado.",$"“{Source}”不存在，未导入。",$"\"{Source}\"이(가) 없습니다. 가져오지 않았습니다."));}
        var Name=Path.GetFileName(Source);
        switch(Path.GetExtension(Source).ToLowerInvariant()){
            case ".wav":
                this.Capture(Name,()=>(DccPerformanceFileLoader.LoadVoiceWav(Source),""));
                break;
            case ".json":
                this.Capture(Name,()=>(DccPerformanceFileLoader.LoadPoseJson(Source),""));
                break;
            case ".mp4" or ".mov" or ".webm" or ".mkv" or ".avi":
                var Provider=this.SelectedProvider();
                this.Capture(Name,()=>FromVideo(Source,Provider));
                break;
            default:
                throw new InvalidOperationException(T($"「{Name}」は取り込めない種類です。動画（mp4、mov、webm、mkv、avi）、位置の JSON、WAV を選んでください。",$"\"{Name}\" is not a supported type. Choose a video (mp4, mov, webm, mkv, avi), a position JSON or a WAV.",$"«{Name}» no es un tipo admitido. Elige un vídeo (mp4, mov, webm, mkv, avi), un JSON de posiciones o un WAV.",$"无法导入“{Name}”这种类型。请选择视频（mp4、mov、webm、mkv、avi）、位置 JSON 或 WAV。",$"\"{Name}\"은(는) 가져올 수 없는 형식입니다. 동영상(mp4, mov, webm, mkv, avi), 위치 JSON, WAV를 선택하세요."));
        }
    });

    private static (DccCapturedPerformance,string) FromVideo(string Source,IDccPoseInferenceProvider Provider){
        var Most=(int)(DccVideoFrameExtractor.MostSeconds*CaptureFps);
        var Made=DccVideoFrameExtractor.RunVideoPosePipeline(Source,Provider,0f,CaptureFps,MaxFrames:Most);
        var Note="";
        if(Made.PoseFrames.Count>=Most){Note=T($"長いため、初めの {DccVideoFrameExtractor.MostSeconds:0} 秒だけを取り込みました。",$"Too long; only the first {DccVideoFrameExtractor.MostSeconds:0} s were imported.",$"Demasiado largo; solo se importaron los primeros {DccVideoFrameExtractor.MostSeconds:0} s.",$"内容过长，只导入了前 {DccVideoFrameExtractor.MostSeconds:0} 秒。",$"길어서 처음 {DccVideoFrameExtractor.MostSeconds:0}초만 가져왔습니다.");}
        try{
            (Made.VoicePcm,Made.VoiceSampleRate)=DccVideoFrameExtractor.ExtractVoiceFromVideoFile(Source,Made.PoseFrames.Count/(double)CaptureFps);
        }catch(InvalidOperationException Error){
            Note+=T("声は入っていません。","No voice included.","No incluye voz.","不含声音。","목소리는 들어 있지 않습니다.")+Error.Message;
        }
        return (Made,Note);
    }

    private async void ProbeMediaDevices(){
        if(!this.Begin(T("カメラとマイクを調べています…","Looking for cameras and mics…","Buscando cámaras y micrófonos…","正在查找摄像头和麦克风…","카메라와 마이크를 확인하는 중…"))){return;}
        try{
            var Report=await Task.Run(DccMediaDeviceDiscovery.Probe);
            this.Devices=Report.Devices;
            this.DeviceBox.Items.Clear();
            foreach(var Device in Report.Devices){
                var Kind=T("マイク","Mic","Micrófono","麦克风","마이크");
                if(Device.Kind=="Camera"){Kind=T("カメラ","Camera","Cámara","摄像头","카메라");}
                this.DeviceBox.Items.Add(T($"{Kind}：{Device.DisplayName}",$"{Kind}: {Device.DisplayName}",$"{Kind}: {Device.DisplayName}",$"{Kind}：{Device.DisplayName}",$"{Kind}: {Device.DisplayName}"));
            }
            if(Report.Devices.Count>0){this.DeviceBox.SelectedIndex=0;}
            this.Say(Report.Summary);
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.Say(Error.Message);}
        finally{this.End();}
    }

    private void CaptureFromRealDevice()=>DccRecipeBar.Attempt(this.Say,()=>{
        if(this.DeviceBox.SelectedIndex<0){throw new InvalidOperationException(T("カメラかマイクを選んでください。先に「カメラとマイクを調べる」を押すと、一覧に出ます。","Choose a camera or mic. Press \"Find cameras & mics\" first to list them.","Elige una cámara o un micrófono. Pulsa antes «Buscar cámaras y micros» para listarlos.","请选择摄像头或麦克风。先按“查找摄像头和麦克风”即可在列表中看到。","카메라나 마이크를 선택하세요. 먼저 \"카메라·마이크 확인\"을 누르면 목록에 나옵니다."));}
        var (Device,Seconds,Provider)=(this.Devices[this.DeviceBox.SelectedIndex],this.SecondsBox.Value,this.SelectedProvider());
        if(double.IsNaN(Seconds)){throw new InvalidOperationException(T("取り込む長さを数で入れてください。","Enter the capture length as a number.","Escribe la duración como número.","请用数字输入采集时长。","가져올 길이를 숫자로 입력하세요."));}
        this.Capture(Device.DisplayName,()=>{
            if(Device.Kind=="Camera"){return (DccVideoFrameExtractor.RunFramesPosePipeline(DccVideoFrameExtractor.CaptureFromCameraDevice(Device,Seconds,CaptureFps),Provider,0f,CaptureFps),"");}
            var (Pcm,Rate)=DccVideoFrameExtractor.CaptureFromMicrophoneDevice(Device,Seconds);
            return (DccPerformanceCapture.DirectFromVoice(Pcm,Rate),"");
        });
    });

    /// <summary>取り込みを裏で行う。失敗したら理由を出し、前の演技は残す。</summary>
    private async void Capture(string Name,Func<(DccCapturedPerformance Made,string Note)> Work){
        if(!this.Begin(T($"「{Name}」を取り込んでいます…",$"Importing \"{Name}\"…",$"Importando «{Name}»…",$"正在导入“{Name}”…",$"\"{Name}\"을(를) 가져오는 중…"))){return;}
        try{
            var (Made,Note)=await Task.Run(Work);
            if(Made.FacialFrames.Count==0){throw new InvalidOperationException(T("コマが 1 つもありません。","There are no frames.","No hay ningún fotograma.","一帧都没有。","프레임이 하나도 없습니다."));}
            this.ShowCaptured(Made,T($"「{Name}」を取り込みました。{Note}",$"Imported \"{Name}\". {Note}",$"«{Name}» importado. {Note}",$"已导入“{Name}”。{Note}",$"\"{Name}\"을(를) 가져왔습니다. {Note}"),true);
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.Say(T($"「{Name}」を取り込めませんでした。{Error.Message}",$"Could not import \"{Name}\". {Error.Message}",$"No se pudo importar «{Name}». {Error.Message}",$"无法导入“{Name}”。{Error.Message}",$"\"{Name}\"을(를) 가져오지 못했습니다. {Error.Message}"));
        }finally{this.End();}
    }

    private bool Begin(string Text){
        if(this.Working){return false;}
        this.Working=true;
        foreach(var Made in this.CaptureButtons){Made.IsEnabled=false;}
        this.Say(Text);
        return true;
    }

    private void End(){
        this.Working=false;
        foreach(var Made in this.CaptureButtons){Made.IsEnabled=true;}
    }

    private void ShowCaptured(DccCapturedPerformance? Made,string Text,bool Changed){
        this.Captured=Made;
        if(Changed){this.PerfBar.MarkChanged();}
        this.ShowChoices();
        this.RenderGraph();
        if(Made!=null){
            var Seconds=Made.FacialFrames[^1].Tick/(double)DccTimelineDocument.TickRate;
            Text+=T($" 長さ {Seconds:0.0} 秒、{Made.FacialFrames.Count} コマ。",$" Length {Seconds:0.0} s, {Made.FacialFrames.Count} frames.",$" Duración {Seconds:0.0} s, {Made.FacialFrames.Count} fotogramas.",$" 时长 {Seconds:0.0} 秒，{Made.FacialFrames.Count} 帧。",$" 길이 {Seconds:0.0}초, {Made.FacialFrames.Count}프레임.");
            if(!Made.HasBody){Text+=T("声から口と眉の動きを作りました。体の動きはありません。","Mouth and brow motion was created from the voice. There is no body motion.","Se creó el movimiento de boca y cejas a partir de la voz. No hay movimiento corporal.","已根据声音生成嘴和眉毛的动作，没有身体动作。","목소리에서 입과 눈썹 움직임을 만들었습니다. 몸 움직임은 없습니다.");}
        }
        this.Say(Text);
    }

    /// <summary>入れられる物だけを選べるようにする。入れられない理由は、重ねると出る。</summary>
    private void ShowChoices(){
        var Scene=this.SceneText();
        var Target=this.TargetBox.SelectedItem as string;
        var Player=this.Player(Scene);
        bool Has(string Name)=>Scene!=null&&Target!=null&&DccTimelineScene.PlaceOf(Scene,Target+"/"+Name,Player)!=null;
        var Body=this.Captured is {HasBody:true};
        Offer(this.BodyCheck,Body,T("取り込んだ演技に、体の動きがありません。","The imported performance has no body motion.","La actuación importada no tiene movimiento corporal.","导入的表演没有身体动作。","가져온 연기에 몸 움직임이 없습니다."));
        Offer(this.FeetCheck,Body&&Has("左足")&&Has("右足"),T("体の動きと、動かす物の子に「左足」と「右足」という名前の物が要ります。","Body motion requires children of the object named \"左足\" and \"右足\".","El movimiento corporal requiere hijos del objeto llamados «左足» y «右足».","身体动作需要对象下有名为“左足”和“右足”的子对象。","몸 움직임에는 대상의 자식에 \"左足\"와 \"右足\"라는 이름의 물체가 필요합니다."));
        Offer(this.FaceCheck,this.Captured!=null&&(Has("口")||Has("笑顔")||Has("眉")),T("動かす物の子に「口」「笑顔」「眉」という名前の、形の変化を持つ物が要ります。","Requires children named \"口\", \"笑顔\" or \"眉\" that have shape changes.","Se requieren hijos llamados «口», «笑顔» o «眉» con cambios de forma.","需要对象下有名为“口”“笑顔”“眉”且带形状变化的子对象。","대상의 자식에 \"口\", \"笑顔\", \"眉\"라는 이름의 형태 변화가 있는 물체가 필요합니다."));
        Offer(this.VoiceCheck,this.Captured!=null&&(this.Captured.VoicePcm.Length>0||this.Captured.VoiceWavPath.Length>0),T("取り込んだ演技に、声がありません。","The imported performance has no voice.","La actuación importada no tiene voz.","导入的表演没有声音。","가져온 연기에 목소리가 없습니다."));
        this.ApplyButton.IsEnabled=this.Captured!=null&&Target!=null;
        string? Why=null;
        if(this.Captured==null){Why=T("先に演技を取り込むか、保存した演技を開いてください。","Import a performance or open a saved one first.","Primero importa una actuación o abre una guardada.","请先导入表演，或打开保存的表演。","먼저 연기를 가져오거나 저장한 연기를 여세요.");}
        else if(Target==null){Why=T("シーンを開き、動かす物を選んでください。","Open a scene and select the object to drive.","Abre una escena y selecciona el objeto.","请打开场景并选择要驱动的对象。","씬을 열고 움직일 대상을 선택하세요.");}
        ToolTipService.SetToolTip(this.ApplyButton,Why);

        static void Offer(CheckBox Check,bool Can,string Why){
            if(Check.IsEnabled!=Can||!Can){Check.IsChecked=Can;}
            Check.IsEnabled=Can;
            string? Text=Why;
            if(Can){Text=null;}
            ToolTipService.SetToolTip(Check,Text);
        }
    }

    private bool SavePerformance()=>DccRecipeBar.Attempt(this.Say,()=>{
        if(this.Captured==null){throw new InvalidOperationException(T("まだ何も取り込んでいません。","Nothing imported yet.","Aún no se ha importado nada.","尚未导入任何内容。","아직 아무것도 가져오지 않았습니다."));}
    })&&this.PerfBar.Save(Name=>{
        var Saved=DccAssetBridge.SavePerformanceAsset(this.GameDirectory(),Name,this.Captured!);
        this.FilesChanged();
        this.Say(T("演技を保存しました · ","Performance saved · ","Actuación guardada · ","已保存表演 · ","연기를 저장했습니다 · ")+Saved.RelativePath);
    });

    private void ApplyToTimeline(){
        if(this.Captured is not {} Performance){throw new InvalidOperationException(T("先に演技を取り込んでください。","Import a performance first.","Primero importa una actuación.","请先导入表演。","먼저 연기를 가져오세요."));}
        if(this.TargetBox.SelectedItem is not string Target||this.SceneText() is not {} Scene){throw new InvalidOperationException(T("シーンを開き、動かす物を選んでください。","Open a scene and select the object to drive.","Abre una escena y selecciona el objeto.","请打开场景并选择要驱动的对象。","씬을 열고 움직일 대상을 선택하세요."));}
        var Voice=this.VoiceCheck.IsChecked==true;
        // 声はファイルから鳴らすので、まだ書いていなければ先に演技ごと保存する。
        if(Voice&&Performance.VoiceWavPath.Length==0&&!this.SavePerformance()){return;}
        var (Base,Turn)=DccTimelineScene.PlaceOf(Scene,Target,this.Player(Scene))??throw new InvalidOperationException(T($"「{Target}」がシーンにありません。",$"\"{Target}\" is not in the scene.",$"«{Target}» no está en la escena.",$"场景中没有“{Target}”。",$"\"{Target}\"이(가) 씬에 없습니다."));
        var Placement=new DccPerformancePlacement(Target,this.Now(),Base,Turn,this.BodyCheck.IsChecked==true,this.FeetCheck.IsChecked==true,this.FaceCheck.IsChecked==true,Voice);
        var Existing=DccPerformanceTimeline.Existing(this.Timeline(),Performance,Placement);
        void Apply(){
            var Applied=DccPerformanceTimeline.Apply(this.Timeline(),Performance,Placement);
            var Text=T($"{Target} に演技を入れました · {string.Join(T("、",", ",", ","、",", "),Applied)}",$"Performance applied to {Target} · {string.Join(T("、",", ",", ","、",", "),Applied)}",$"Actuación aplicada a {Target} · {string.Join(T("、",", ",", ","、",", "),Applied)}",$"已将表演放入 {Target} · {string.Join(T("、",", ",", ","、",", "),Applied)}",$"{Target}에 연기를 넣었습니다 · {string.Join(T("、",", ",", ","、",", "),Applied)}");
            this.TimelineChanged(T("演技を反映: ","Applied performance: ","Actuación aplicada: ","已应用表演：","연기 반영: ")+Target,Text);
            this.Say(Text);
        }
        if(Existing.Count==0){
            Apply();
            return;
        }
        DccAsk.Show(this.ApplyButton,T($"今あるキーが消えて、演技に置き換わります。\n{string.Join("\n",Existing)}",$"Existing keys will be removed and replaced by the performance.\n{string.Join("\n",Existing)}",$"Las claves actuales se borrarán y se sustituirán por la actuación.\n{string.Join("\n",Existing)}",$"现有的关键帧将被删除并替换为表演。\n{string.Join("\n",Existing)}",$"지금 있는 키가 사라지고 연기로 바뀝니다.\n{string.Join("\n",Existing)}"),T("置き換える","Replace","Sustituir","替换","바꾸기"),this.Say,Apply);
    }

    private void RenderGraph(){
        if(this.Captured is not {} Performance){
            this.GraphImage.Source=null;
            return;
        }
        // 枠線の内側に合わせる。
        var W=Math.Max(480,(int)Math.Round(this.GraphHost.ActualWidth-2));
        var H=Math.Max(200,(int)Math.Round(this.GraphHost.ActualHeight-2));
        using var Bitmap=DccPreview.Bitmap(this.GraphImage,W,H);
        using var Canvas=DccPreview.Canvas(Bitmap,W);
        Canvas.Clear(new SKColor(15,14,20));
        using var GridPaint=new SKPaint{Color=new SKColor(38,35,50),StrokeWidth=1};
        for(var Line=1;Line<4;Line++){Canvas.DrawLine(0,H*Line/4f,W,H*Line/4f,GridPaint);}
        List<(string Label,SKColor Color,float[] Values)> Curves=[
            (T("口","Mouth","Boca","嘴","입"),new(168,128,255),[..Performance.FacialFrames.Select(static Frame=>Frame.MouthOpen)]),
            (T("笑顔","Smile","Sonrisa","笑容","웃음"),new(112,214,162),[..Performance.FacialFrames.Select(static Frame=>Frame.Smile)]),
            (T("眉","Brow","Cejas","眉毛","눈썹"),new(246,196,86),[..Performance.FacialFrames.Select(static Frame=>Frame.BrowRaise)]),
        ];
        if(Performance.HasBody){
            Curves.Add((T("腰の左右","Hip side","Cadera lateral","腰部左右","허리 좌우"),new(96,186,255),Spread([..Performance.PoseFrames.Select(static Frame=>Frame.HipPosition.X)])));
            Curves.Add((T("腰の高さ","Hip height","Altura de cadera","腰部高度","허리 높이"),new(255,138,138),Spread([..Performance.PoseFrames.Select(static Frame=>Frame.HipPosition.Y)])));
        }
        using var Font=StudioPage.MakeUiFont(13f);
        var X=14f;
        foreach(var (Label,Color,Values) in Curves){
            using var Paint=new SKPaint{Color=Color,IsAntialias=true};
            Canvas.DrawText(Label,X,22,SKTextAlign.Left,Font,Paint);
            X+=Font.MeasureText(Label)+16f;
            DrawCurve(Canvas,W,H,Values,Color);
        }
        this.GraphImage.Source=StudioPage.ToBitmap(Bitmap);
    }

    /// <summary>位置の曲線を、動いた範囲が見えるように 0～1 に広げる。5 cm より小さい動きは大きく見せない。</summary>
    private static float[] Spread(float[] Values){
        if(Values.Length==0){return Values;}
        var (Low,High)=(Values.Min(),Values.Max());
        var Range=MathF.Max(0.05f,High-Low);
        return [..Values.Select(Value=>0.5f+(Value-(Low+High)*0.5f)/Range*0.8f)];
    }

    private static void DrawCurve(SKCanvas Canvas,int W,int H,float[] Values,SKColor Color){
        if(Values.Length<2){return;}
        using var Paint=new SKPaint{Color=Color,StrokeWidth=2.5f,Style=SKPaintStyle.Stroke,IsAntialias=true};
        using var Builder=new SKPathBuilder();
        for(var Index=0;Index<Values.Length;Index++){
            var X=16f+(W-32f)*Index/(Values.Length-1);
            var Y=H-20f-Math.Clamp(Values[Index],0f,1f)*(H-52f);
            if(Index==0){Builder.MoveTo(X,Y);}
            else{Builder.LineTo(X,Y);}
        }
        using var Path=Builder.Detach();
        Canvas.DrawPath(Path,Paint);
    }
}
