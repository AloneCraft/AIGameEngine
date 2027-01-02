using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>会話の画面。台本を書き、名前を付けて保存し、タイムラインの演出にする。</summary>
internal sealed partial class DccCapturePane{
    private static string NoMusic=>T("曲なし","No music","Sin música","无音乐","음악 없음");
    private readonly Action<DccDialogueCutsceneResult> ReplaceTimeline;
    private readonly Grid DialoguePanel=new(){RowSpacing=UiScale.Gap,Visibility=Visibility.Collapsed};
    private readonly TextBox DialogueScriptBox=new(){AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=120,PlaceholderText=T("話者: せりふ | 英語の字幕 [喜] [声:Assets/Voices/セリフ.wav]","Speaker: line | English subtitle [喜] [声:Assets/Voices/セリフ.wav]","Hablante: frase | subtítulo en inglés [喜] [声:Assets/Voices/セリフ.wav]","说话人: 台词 | 英语字幕 [喜] [声:Assets/Voices/セリフ.wav]","화자: 대사 | 영어 자막 [喜] [声:Assets/Voices/セリフ.wav]")};
    private readonly TextBlock DialoguePreviewText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};
    private readonly ComboBox MusicBox=new(){MinWidth=UiScale.Size(160)};
    private DccRecipeBar? DialogueBar;
    private bool ShowingDialogue;

    private void BuildDialoguePanel(){
        AutomationProperties.SetName(this.DialogueScriptBox,T("会話カットシーン台本","Dialogue cutscene script","Guion de escena de diálogo","对话过场脚本","대화 컷신 대본"));
        AutomationProperties.SetName(this.MusicBox,T("会話の後ろで流す曲","Background music for the dialogue","Música de fondo del diálogo","对话背景音乐","대화 배경 음악"));
        this.DialogueBar=new DccRecipeBar(T("会話","Dialogue","Diálogo","对话","대화"),this.GameDirectory,DccTimelineDocument.Folder,DccDialogueScript.Suffix,T("会話","Dialogue","Diálogo","对话","대화"),
            Json=>this.ShowScript(DccDialogueScript.ReadJson(Json)),()=>this.ShowScript(new(){Title=T("会話","Dialogue","Diálogo","对话","대화")}),this.Say);
        this.DialogueScriptBox.TextChanged+=(_,_)=>{if(!this.ShowingDialogue){this.DialogueBar.MarkChanged();}};
        this.MusicBox.SelectionChanged+=(_,_)=>{if(!this.ShowingDialogue){this.DialogueBar.MarkChanged();}};

        var Tools=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        Tools.Children.Add(this.SampleButton("chat",T("対話サンプル","Dialogue sample","Ejemplo de diálogo","对话示例","대화 예제"),"hero_sage"));
        Tools.Children.Add(this.SampleButton("flag",T("ボス前サンプル","Boss intro sample","Ejemplo antes del jefe","Boss 战前示例","보스전 전 예제"),"boss_confront"));
        var Voice=Ui.Button("mic",T("声を割り当てる","Assign voice","Asignar voz","分配语音","음성 지정"));
        ToolTipService.SetToolTip(Voice,T("カーソルのある行のせりふに、録音した WAV を付ける","Attach a recorded WAV to the line at the cursor","Adjunta un WAV grabado a la línea del cursor","为光标所在行的台词附加录制的 WAV","커서가 있는 줄의 대사에 녹음한 WAV 붙이기"));
        Voice.Click+=(_,_)=>DccRecipeBar.Attempt(this.Say,()=>this.ChooseVoice(Voice));
        Tools.Children.Add(Voice);
        Tools.Children.Add(Ui.Text(T("曲","Music","Música","音乐","음악"),Quiet:true));
        Tools.Children.Add(this.MusicBox);
        Tools.Children.Add(Ui.Button("eye",T("演出プレビュー","Preview staging","Vista previa","演出预览","연출 미리보기"),()=>DccRecipeBar.Attempt(this.Say,this.PreviewDialogueCutscene)));
        Tools.Children.Add(Ui.Button("save",T("台本を保存","Save script","Guardar guion","保存脚本","대본 저장"),this.SaveDialogue));
        var Make=Ui.PrimaryButton("timeline",T("会話カットシーンをタイムラインへ自動生成","Generate cutscene on timeline","Generar escena en la línea de tiempo","在时间轴生成对话过场","타임라인에 대화 컷신 자동 생성"));
        Make.Click+=(_,_)=>DccRecipeBar.Attempt(this.Say,()=>this.ApplyDialogueCutscene(Make));
        Tools.Children.Add(Make);

        var Top=new StackPanel{Spacing=UiScale.Gap,Background=Ui.Brush("UiPanel"),Padding=new Thickness(1)};
        Top.Children.Add(this.DialogueBar);
        Top.Children.Add(Wide(Tools));
        this.DialoguePanel.RowDefinitions.Add(new(){Height=GridLength.Auto});
        this.DialoguePanel.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        this.DialoguePanel.RowDefinitions.Add(new(){Height=GridLength.Auto});
        this.DialoguePanel.Children.Add(Top);
        Grid.SetRow(this.DialogueScriptBox,1);
        this.DialoguePanel.Children.Add(this.DialogueScriptBox);
        var Preview=new Border{Background=Ui.Brush("UiCell"),Padding=new Thickness(1),Child=this.DialoguePreviewText};
        Grid.SetRow(Preview,2);
        this.DialoguePanel.Children.Add(Preview);
        this.RefreshMusic();
        this.ShowScript(DccDialogueScript.CreateSample());
    }

    private Button SampleButton(string Icon,string Label,string Preset){
        var Made=Ui.Button(Icon,Label);
        Made.Click+=(_,_)=>{
            void Show(){
                this.ShowScript(DccDialogueScript.CreateSample(Preset));
                this.DialogueBar!.MarkChanged();
                this.PreviewDialogueCutscene();
            }
            // 見本のままなら、消えて困る物はない。
            if(this.DialogueScriptBox.Text.Trim().Length==0||IsSample(this.DialogueScriptBox.Text)){DccRecipeBar.Attempt(this.Say,Show);}
            else{DccAsk.Show(Made,T("今の台本が消えて、見本に替わります。","The current script will be replaced by the sample.","El guion actual se sustituirá por el ejemplo.","当前脚本将被示例替换。","현재 대본이 지워지고 예제로 바뀝니다."),T("見本に替える","Use sample","Usar ejemplo","替换为示例","예제로 바꾸기"),this.Say,Show);}
        };
        return Made;
    }

    private static bool IsSample(string Text){
        // 入力欄は、改行を 1 文字に直して持つ。
        var Now=Text.ReplaceLineEndings("\n");
        return new[]{"hero_sage","boss_confront"}.Any(Preset=>DccDialogueCutsceneBuilder.ToSimpleText(DccDialogueScript.CreateSample(Preset))==Now);
    }

    private void ShowScript(DccDialogueScript Script){
        this.ShowingDialogue=true;
        try{
            this.DialogueScriptBox.Text=DccDialogueCutsceneBuilder.ToSimpleText(Script);
            this.ChooseMusic(Script.BgmWavPath);
        }finally{this.ShowingDialogue=false;}
        this.DialoguePreviewText.Text="";
    }

    private void RefreshMusic()=>DccRecipeBar.Attempt(this.Say,()=>{
        this.ShowingDialogue=true;
        try{
            var Chosen=this.ChosenMusic();
            this.MusicBox.Items.Clear();
            this.MusicBox.Items.Add(NoMusic);
            foreach(var Entry in StudioPage.GameWavs(this.GameDirectory())){this.MusicBox.Items.Add(Entry);}
            this.ChooseMusic(Chosen);
        }finally{this.ShowingDialogue=false;}
    });

    /// <summary>曲のファイルが今はなくても、台本に書いてある場所は消さない。</summary>
    private void ChooseMusic(string PathName){
        if(PathName.Length==0){
            this.MusicBox.SelectedIndex=0;
            return;
        }
        if(!this.MusicBox.Items.Contains(PathName)){this.MusicBox.Items.Add(PathName);}
        this.MusicBox.SelectedItem=PathName;
    }

    private string ChosenMusic(){
        if(this.MusicBox.SelectedIndex<=0){return "";}
        return (string)this.MusicBox.SelectedItem;
    }

    private void ChooseVoice(FrameworkElement Anchor){
        var Files=StudioPage.GameWavs(this.GameDirectory());
        if(Files.Count==0){throw new InvalidOperationException(T("Assets に WAV がありません。録音した WAV を Assets に入れてください。","There are no WAV files in Assets. Put a recorded WAV there.","No hay WAV en Assets. Pon allí un WAV grabado.","Assets 中没有 WAV。请放入录制的 WAV。","Assets에 WAV가 없습니다. 녹음한 WAV를 Assets에 넣으세요."));}
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        var Popup=Ui.Flyout(new ScrollViewer{Content=Panel,MaxHeight=UiScale.Size(420)});
        var (Text,At)=(this.DialogueScriptBox.Text.ReplaceLineEndings("\n"),this.DialogueScriptBox.SelectionStart);
        var Row=Text[..Math.Min(At,Text.Length)].Count(static Letter=>Letter=='\n');
        var Rows=Text.Split('\n');
        if(Rows[Row].Trim().Length==0){throw new InvalidOperationException(T("声を付けるせりふの行に、カーソルを置いてください。","Put the cursor on the line that gets the voice.","Pon el cursor en la línea que llevará voz.","请将光标放在要添加语音的台词行。","음성을 붙일 대사 줄에 커서를 놓으세요."));}
        Panel.Children.Add(Ui.Text(T($"{Row+1} 行目「{Rows[Row]}」に付ける声",$"Voice for line {Row+1} \"{Rows[Row]}\"",$"Voz para la línea {Row+1} \"{Rows[Row]}\"",$"第 {Row+1} 行“{Rows[Row]}”的语音",$"{Row+1}번째 줄 \"{Rows[Row]}\"의 음성"),Quiet:true));
        Panel.Children.Add(Ui.Button("close",T("声を外す","Remove voice","Quitar voz","移除语音","음성 제거"),()=>Put("")));
        foreach(var Entry in Files){Panel.Children.Add(Ui.Button("sound",Entry,()=>Put(Entry)));}
        Popup.ShowAt(Anchor);
        void Put(string PathName){
            Popup.Hide();
            DccRecipeBar.Attempt(this.Say,()=>{
                var Line=DccDialogueCutsceneBuilder.ParseSimpleScript("台本",Rows[Row]);
                Line.Lines[0].VoiceWavPath=PathName;
                Rows[Row]=DccDialogueCutsceneBuilder.ToSimpleText(Line);
                this.DialogueScriptBox.Text=string.Join('\n',Rows);
                this.PreviewDialogueCutscene();
            });
        }
    }

    private DccDialogueScript ReadScript(){
        var Script=DccDialogueCutsceneBuilder.ParseSimpleScript(this.DialogueBar!.AssetName,this.DialogueScriptBox.Text);
        Script.BgmWavPath=this.ChosenMusic();
        return Script;
    }

    private void SaveDialogue()=>this.DialogueBar!.Save(_=>{
        var Saved=DccAssetBridge.SaveDialogueScriptAsset(this.GameDirectory(),this.ReadScript());
        this.FilesChanged();
        this.Say(T("台本を保存しました · ","Script saved · ","Guion guardado · ","脚本已保存 · ","대본을 저장했습니다 · ")+Saved.RelativePath);
    });

    private DccDialogueCutsceneResult BuildCutscene(){
        this.DialoguePreviewText.Text="";
        var Cutscene=DccDialogueCutsceneBuilder.Build(this.ReadScript(),GameDirectory:this.GameDirectory());
        var Cuts=string.Join(" → ",Cutscene.CameraCuts.Select(static Cut=>$"{Cut.CameraName}({Cut.FovDegrees:0}°)"));
        var Lines=string.Join(" / ",Cutscene.Subtitles.Select(static Entry=>T($"{Entry.Speaker}:「{Entry.TextJa}」",$"{Entry.Speaker}: \"{Entry.TextJa}\"",$"{Entry.Speaker}: \"{Entry.TextJa}\"",$"{Entry.Speaker}：“{Entry.TextJa}”",$"{Entry.Speaker}: \"{Entry.TextJa}\"")));
        this.DialoguePreviewText.Text=T($"カメラ切り返し: {Cuts}\n字幕: {Lines}",$"Camera cuts: {Cuts}\nSubtitles: {Lines}",$"Cambios de cámara: {Cuts}\nSubtítulos: {Lines}",$"镜头切换: {Cuts}\n字幕: {Lines}",$"카메라 전환: {Cuts}\n자막: {Lines}");
        return Cutscene;
    }

    private void PreviewDialogueCutscene()=>this.SummaryText.Text=this.BuildCutscene().Summary;

    private void ApplyDialogueCutscene(FrameworkElement Anchor){
        var Cutscene=this.BuildCutscene();
        void Apply(){
            this.ReplaceTimeline(Cutscene);
            this.Say(T("タイムラインに会話を作りました · ","Dialogue created on the timeline · ","Diálogo creado en la línea de tiempo · ","已在时间轴生成对话 · ","타임라인에 대화를 만들었습니다 · ")+Cutscene.Summary);
        }
        if(this.Timeline().IsEmpty){
            Apply();
            return;
        }
        DccAsk.Show(Anchor,T($"タイムラインの「{this.Timeline().Sequence.SequenceId}」が、この会話に替わります。保存したファイルは変わりません。",$"\"{this.Timeline().Sequence.SequenceId}\" on the timeline will be replaced by this dialogue. Saved files do not change.",$"\"{this.Timeline().Sequence.SequenceId}\" de la línea de tiempo se sustituirá por este diálogo. Los archivos guardados no cambian.",$"时间轴的“{this.Timeline().Sequence.SequenceId}”将替换为此对话。已保存的文件不变。",$"타임라인의 \"{this.Timeline().Sequence.SequenceId}\"이(가) 이 대화로 바뀝니다. 저장한 파일은 바뀌지 않습니다."),T("置き換える","Replace","Reemplazar","替换","바꾸기"),this.Say,Apply);
    }
}
