using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using SkiaSharp;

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
    private readonly TextBox FilePathBox=new(){PlaceholderText="動画（mp4、mov など）、位置の JSON、声の WAV"};
    private readonly ComboBox InferenceBox=new();
    private readonly TextBox PoseEndpointBox=new(){Text="http://127.0.0.1:8765/v1/pose/estimate",PlaceholderText="姿勢推定の API の URL",Visibility=Visibility.Collapsed};
    private readonly ComboBox DeviceBox=new(){MinWidth=UiScale.Size(160),PlaceholderText="まだ調べていません"};
    private readonly NumberBox SecondsBox=DccAsk.Number(3,1,DccVideoFrameExtractor.MostSeconds,1,static _=>{});
    private readonly ComboBox TargetBox=new(){MinWidth=UiScale.Size(140),PlaceholderText="シーンを開いてください"};
    private readonly CheckBox BodyCheck=new(),FeetCheck=new(),FaceCheck=new(),VoiceCheck=new();
    private readonly Button ApplyButton;
    private readonly List<Button> CaptureButtons=[];
    private readonly Image GraphImage=new(){Stretch=Stretch.Fill};
    private readonly Border GraphHost;
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap,Text="まだ何も取り込んでいません。"};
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
        this.PerfModeTab=Tab("video","実写演技・音声",false);
        this.DialogueModeTab=Tab("chat","会話・カットシーン",true);
        this.PerfBar=new DccRecipeBar("演技",GameDirectory,DccAssetBridge.PerformanceFolder,DccCapturedPerformance.Suffix,"演技",
            Json=>this.ShowCaptured(DccCapturedPerformance.ReadJson(Json),"保存した演技を開きました。",false),()=>this.ShowCaptured(null,"まだ何も取り込んでいません。",false),this.Say);
        this.ApplyButton=Ui.PrimaryButton("timeline","タイムラインへ反映",()=>DccRecipeBar.Attempt(this.Say,this.ApplyToTimeline));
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
        AutomationProperties.SetName(this.FilePathBox,"実写または音声ファイルのパス");
        AutomationProperties.SetName(this.InferenceBox,"姿勢推定プロバイダー");
        AutomationProperties.SetName(this.PoseEndpointBox,"姿勢推定 API URL");
        AutomationProperties.SetName(this.DeviceBox,"カメラとマイク");
        AutomationProperties.SetName(this.SecondsBox,"取り込む長さ（秒）");
        AutomationProperties.SetName(this.TargetBox,"演技で動かす物");
        this.InferenceBox.Items.Add("内蔵の簡易版（明るさから見積もる）");
        this.InferenceBox.Items.Add("姿勢推定の API（MediaPipe / ONNX 互換）");
        this.InferenceBox.SelectedIndex=0;
        ToolTipService.SetToolTip(this.InferenceBox,"内蔵の簡易版は、明るい所の動きから腰と足のおよその位置を見積もります。人の骨格は見分けません。");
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
        AddToFileRow(Ui.Button("folder","選ぶ",this.ChooseFile));
        AddToFileRow(Ui.Button("import","ファイルから取り込む",this.LoadFromPath));

        var DeviceRow=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        var Probe=Ui.Button("mic","カメラとマイクを調べる",this.ProbeMediaDevices);
        var Record=Ui.Button("run","取り込む",this.CaptureFromRealDevice);
        this.CaptureButtons.Add(Probe);
        this.CaptureButtons.Add(Record);
        DeviceRow.Children.Add(this.InferenceBox);
        DeviceRow.Children.Add(Probe);
        DeviceRow.Children.Add(this.DeviceBox);
        DeviceRow.Children.Add(this.SecondsBox);
        DeviceRow.Children.Add(Ui.Text("秒",Quiet:true));
        DeviceRow.Children.Add(Record);

        var ApplyRow=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        ApplyRow.Children.Add(this.TargetBox);
        foreach(var (Check,Label) in new[]{(this.BodyCheck,"体の位置"),(this.FeetCheck,"足"),(this.FaceCheck,"表情"),(this.VoiceCheck,"声")}){
            Check.Content=Label;
            AutomationProperties.SetName(Check,Label+"を入れる");
            ApplyRow.Children.Add(Check);
        }
        this.TargetBox.SelectionChanged+=(_,_)=>this.ShowChoices();
        ApplyRow.Children.Add(this.ApplyButton);
        ApplyRow.Children.Add(Ui.Button("save","演技を保存",()=>this.SavePerformance()));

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
            if(!OperatingSystem.IsWindows()){throw new PlatformNotSupportedException("ファイルを選ぶ窓は、Windows 版の Studio で使えます。左の欄に、ファイルの場所を入れてください。");}
            var Paths=await FileChooser.Pick(null,"取り込む演技","*.mp4;*.mov;*.webm;*.mkv;*.avi;*.wav;*.json");
            if(Paths.Length>0){this.FilePathBox.Text=Paths[0];}
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.Say(Error.Message);}
    }

    private IDccPoseInferenceProvider SelectedProvider(){
        if(this.InferenceBox.SelectedIndex==1){return new DccHttpPoseInferenceProvider(new(this.PoseEndpointBox.Text.Trim()));}
        return new DccBuiltinMotionPoseEstimator();
    }

    private void LoadFromPath()=>DccRecipeBar.Attempt(this.Say,()=>{
        var Source=this.FilePathBox.Text.Trim().Trim('"');
        if(Source.Length==0){throw new InvalidOperationException("取り込むファイルを選んでください。");}
        if(!File.Exists(Source)){throw new InvalidOperationException($"「{Source}」がありません。取り込んでいません。");}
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
                throw new InvalidOperationException($"「{Name}」は取り込めない種類です。動画（mp4、mov、webm、mkv、avi）、位置の JSON、WAV を選んでください。");
        }
    });

    private static (DccCapturedPerformance,string) FromVideo(string Source,IDccPoseInferenceProvider Provider){
        var Most=(int)(DccVideoFrameExtractor.MostSeconds*CaptureFps);
        var Made=DccVideoFrameExtractor.RunVideoPosePipeline(Source,Provider,0f,CaptureFps,MaxFrames:Most);
        var Note="";
        if(Made.PoseFrames.Count>=Most){Note=$"長いため、初めの {DccVideoFrameExtractor.MostSeconds:0} 秒だけを取り込みました。";}
        try{
            (Made.VoicePcm,Made.VoiceSampleRate)=DccVideoFrameExtractor.ExtractVoiceFromVideoFile(Source,Made.PoseFrames.Count/(double)CaptureFps);
        }catch(InvalidOperationException Error){
            Note+="声は入っていません。"+Error.Message;
        }
        return (Made,Note);
    }

    private async void ProbeMediaDevices(){
        if(!this.Begin("カメラとマイクを調べています…")){return;}
        try{
            var Report=await Task.Run(DccMediaDeviceDiscovery.Probe);
            this.Devices=Report.Devices;
            this.DeviceBox.Items.Clear();
            foreach(var Device in Report.Devices){
                var Kind="マイク";
                if(Device.Kind=="Camera"){Kind="カメラ";}
                this.DeviceBox.Items.Add($"{Kind}：{Device.DisplayName}");
            }
            if(Report.Devices.Count>0){this.DeviceBox.SelectedIndex=0;}
            this.Say(Report.Summary);
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.Say(Error.Message);}
        finally{this.End();}
    }

    private void CaptureFromRealDevice()=>DccRecipeBar.Attempt(this.Say,()=>{
        if(this.DeviceBox.SelectedIndex<0){throw new InvalidOperationException("カメラかマイクを選んでください。先に「カメラとマイクを調べる」を押すと、一覧に出ます。");}
        var (Device,Seconds,Provider)=(this.Devices[this.DeviceBox.SelectedIndex],this.SecondsBox.Value,this.SelectedProvider());
        if(double.IsNaN(Seconds)){throw new InvalidOperationException("取り込む長さを数で入れてください。");}
        this.Capture(Device.DisplayName,()=>{
            if(Device.Kind=="Camera"){return (DccVideoFrameExtractor.RunFramesPosePipeline(DccVideoFrameExtractor.CaptureFromCameraDevice(Device,Seconds,CaptureFps),Provider,0f,CaptureFps),"");}
            var (Pcm,Rate)=DccVideoFrameExtractor.CaptureFromMicrophoneDevice(Device,Seconds);
            return (DccPerformanceCapture.DirectFromVoice(Pcm,Rate),"");
        });
    });

    /// <summary>取り込みを裏で行う。失敗したら理由を出し、前の演技は残す。</summary>
    private async void Capture(string Name,Func<(DccCapturedPerformance Made,string Note)> Work){
        if(!this.Begin($"「{Name}」を取り込んでいます…")){return;}
        try{
            var (Made,Note)=await Task.Run(Work);
            if(Made.FacialFrames.Count==0){throw new InvalidOperationException("コマが 1 つもありません。");}
            this.ShowCaptured(Made,$"「{Name}」を取り込みました。{Note}",true);
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.Say($"「{Name}」を取り込めませんでした。{Error.Message}");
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
            Text+=$" 長さ {Seconds:0.0} 秒、{Made.FacialFrames.Count} コマ。";
            if(!Made.HasBody){Text+="声から口と眉の動きを作りました。体の動きはありません。";}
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
        Offer(this.BodyCheck,Body,"取り込んだ演技に、体の動きがありません。");
        Offer(this.FeetCheck,Body&&Has("左足")&&Has("右足"),"体の動きと、動かす物の子に「左足」と「右足」という名前の物が要ります。");
        Offer(this.FaceCheck,this.Captured!=null&&(Has("口")||Has("笑顔")||Has("眉")),"動かす物の子に「口」「笑顔」「眉」という名前の、形の変化を持つ物が要ります。");
        Offer(this.VoiceCheck,this.Captured!=null&&(this.Captured.VoicePcm.Length>0||this.Captured.VoiceWavPath.Length>0),"取り込んだ演技に、声がありません。");
        this.ApplyButton.IsEnabled=this.Captured!=null&&Target!=null;
        string? Why=null;
        if(this.Captured==null){Why="先に演技を取り込むか、保存した演技を開いてください。";}
        else if(Target==null){Why="シーンを開き、動かす物を選んでください。";}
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
        if(this.Captured==null){throw new InvalidOperationException("まだ何も取り込んでいません。");}
    })&&this.PerfBar.Save(Name=>{
        var Saved=DccAssetBridge.SavePerformanceAsset(this.GameDirectory(),Name,this.Captured!);
        this.FilesChanged();
        this.Say("演技を保存しました · "+Saved.RelativePath);
    });

    private void ApplyToTimeline(){
        if(this.Captured is not {} Performance){throw new InvalidOperationException("先に演技を取り込んでください。");}
        if(this.TargetBox.SelectedItem is not string Target||this.SceneText() is not {} Scene){throw new InvalidOperationException("シーンを開き、動かす物を選んでください。");}
        var Voice=this.VoiceCheck.IsChecked==true;
        // 声はファイルから鳴らすので、まだ書いていなければ先に演技ごと保存する。
        if(Voice&&Performance.VoiceWavPath.Length==0&&!this.SavePerformance()){return;}
        var (Base,Turn)=DccTimelineScene.PlaceOf(Scene,Target,this.Player(Scene))??throw new InvalidOperationException($"「{Target}」がシーンにありません。");
        var Placement=new DccPerformancePlacement(Target,this.Now(),Base,Turn,this.BodyCheck.IsChecked==true,this.FeetCheck.IsChecked==true,this.FaceCheck.IsChecked==true,Voice);
        var Existing=DccPerformanceTimeline.Existing(this.Timeline(),Performance,Placement);
        void Apply(){
            var Applied=DccPerformanceTimeline.Apply(this.Timeline(),Performance,Placement);
            var Text=$"{Target} に演技を入れました · {string.Join("、",Applied)}";
            this.TimelineChanged("演技を反映: "+Target,Text);
            this.Say(Text);
        }
        if(Existing.Count==0){
            Apply();
            return;
        }
        DccAsk.Show(this.ApplyButton,$"今あるキーが消えて、演技に置き換わります。\n{string.Join("\n",Existing)}","置き換える",this.Say,Apply);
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
            ("口",new(168,128,255),[..Performance.FacialFrames.Select(static Frame=>Frame.MouthOpen)]),
            ("笑顔",new(112,214,162),[..Performance.FacialFrames.Select(static Frame=>Frame.Smile)]),
            ("眉",new(246,196,86),[..Performance.FacialFrames.Select(static Frame=>Frame.BrowRaise)]),
        ];
        if(Performance.HasBody){
            Curves.Add(("腰の左右",new(96,186,255),Spread([..Performance.PoseFrames.Select(static Frame=>Frame.HipPosition.X)])));
            Curves.Add(("腰の高さ",new(255,138,138),Spread([..Performance.PoseFrames.Select(static Frame=>Frame.HipPosition.Y)])));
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
