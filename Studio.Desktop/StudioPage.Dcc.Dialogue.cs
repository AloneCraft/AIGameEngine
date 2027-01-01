using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;

namespace AIGameEngine.Studio;

/// <summary>会話の画面。台本を書き、名前を付けて保存し、タイムラインの演出にする。</summary>
internal sealed partial class DccCapturePane{
    private const string NoMusic="曲なし";
    private readonly Action<DccDialogueCutsceneResult> ReplaceTimeline;
    private readonly Grid DialoguePanel=new(){RowSpacing=UiScale.Gap,Visibility=Visibility.Collapsed};
    private readonly TextBox DialogueScriptBox=new(){AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=120,PlaceholderText="話者: せりふ | 英語の字幕 [喜] [声:Assets/Voices/セリフ.wav]"};
    private readonly TextBlock DialoguePreviewText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};
    private readonly ComboBox MusicBox=new(){MinWidth=UiScale.Size(160)};
    private DccRecipeBar? DialogueBar;
    private bool ShowingDialogue;

    private void BuildDialoguePanel(){
        AutomationProperties.SetName(this.DialogueScriptBox,"会話カットシーン台本");
        AutomationProperties.SetName(this.MusicBox,"会話の後ろで流す曲");
        this.DialogueBar=new DccRecipeBar("会話",this.GameDirectory,DccTimelineDocument.Folder,DccDialogueScript.Suffix,"会話",
            Json=>this.ShowScript(DccDialogueScript.ReadJson(Json)),()=>this.ShowScript(new(){Title="会話"}),this.Say);
        this.DialogueScriptBox.TextChanged+=(_,_)=>{if(!this.ShowingDialogue){this.DialogueBar.MarkChanged();}};
        this.MusicBox.SelectionChanged+=(_,_)=>{if(!this.ShowingDialogue){this.DialogueBar.MarkChanged();}};

        var Tools=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        Tools.Children.Add(this.SampleButton("chat","対話サンプル","hero_sage"));
        Tools.Children.Add(this.SampleButton("flag","ボス前サンプル","boss_confront"));
        var Voice=Ui.Button("mic","声を割り当てる");
        ToolTipService.SetToolTip(Voice,"カーソルのある行のせりふに、録音した WAV を付ける");
        Voice.Click+=(_,_)=>DccRecipeBar.Attempt(this.Say,()=>this.ChooseVoice(Voice));
        Tools.Children.Add(Voice);
        Tools.Children.Add(Ui.Text("曲",Quiet:true));
        Tools.Children.Add(this.MusicBox);
        Tools.Children.Add(Ui.Button("eye","演出プレビュー",()=>DccRecipeBar.Attempt(this.Say,this.PreviewDialogueCutscene)));
        Tools.Children.Add(Ui.Button("save","台本を保存",this.SaveDialogue));
        var Make=Ui.PrimaryButton("timeline","会話カットシーンをタイムラインへ自動生成");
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
            else{DccAsk.Show(Made,"今の台本が消えて、見本に替わります。","見本に替える",this.Say,Show);}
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
        if(Files.Count==0){throw new InvalidOperationException("Assets に WAV がありません。録音した WAV を Assets に入れてください。");}
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        var Popup=Ui.Flyout(new ScrollViewer{Content=Panel,MaxHeight=UiScale.Size(420)});
        var (Text,At)=(this.DialogueScriptBox.Text.ReplaceLineEndings("\n"),this.DialogueScriptBox.SelectionStart);
        var Row=Text[..Math.Min(At,Text.Length)].Count(static Letter=>Letter=='\n');
        var Rows=Text.Split('\n');
        if(Rows[Row].Trim().Length==0){throw new InvalidOperationException("声を付けるせりふの行に、カーソルを置いてください。");}
        Panel.Children.Add(Ui.Text($"{Row+1} 行目「{Rows[Row]}」に付ける声",Quiet:true));
        Panel.Children.Add(Ui.Button("close","声を外す",()=>Put("")));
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
        this.Say("台本を保存しました · "+Saved.RelativePath);
    });

    private DccDialogueCutsceneResult BuildCutscene(){
        this.DialoguePreviewText.Text="";
        var Cutscene=DccDialogueCutsceneBuilder.Build(this.ReadScript(),GameDirectory:this.GameDirectory());
        var Cuts=string.Join(" → ",Cutscene.CameraCuts.Select(static Cut=>$"{Cut.CameraName}({Cut.FovDegrees:0}°)"));
        var Lines=string.Join(" / ",Cutscene.Subtitles.Select(static Entry=>$"{Entry.Speaker}:「{Entry.TextJa}」"));
        this.DialoguePreviewText.Text=$"カメラ切り返し: {Cuts}\n字幕: {Lines}";
        return Cutscene;
    }

    private void PreviewDialogueCutscene()=>this.SummaryText.Text=this.BuildCutscene().Summary;

    private void ApplyDialogueCutscene(FrameworkElement Anchor){
        var Cutscene=this.BuildCutscene();
        void Apply(){
            this.ReplaceTimeline(Cutscene);
            this.Say("タイムラインに会話を作りました · "+Cutscene.Summary);
        }
        if(this.Timeline().IsEmpty){
            Apply();
            return;
        }
        DccAsk.Show(Anchor,$"タイムラインの「{this.Timeline().Sequence.SequenceId}」が、この会話に替わります。保存したファイルは変わりません。","置き換える",this.Say,Apply);
    }
}
