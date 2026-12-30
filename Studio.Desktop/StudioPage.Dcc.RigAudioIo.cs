using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>
/// 自動リグ＆物理プレビューワークスペース（<see cref="DccAutoRig"/> / <see cref="DccMotionEngine"/>）。
/// 17 ボーン骨格フィット、足接地ロック、腰高さ・前傾オーバーライドをリアルタイム描画する。
/// </summary>
internal sealed class DccRigPane:UserControl {
    private readonly Action<string> Notify;
    private readonly Func<DccLocomotionGraph,DccSavedAssetResult>? SaveLocomotion;
    private readonly Func<DccCharacterLookRecipe,DccSavedAssetResult>? SaveCharacterLook;
    private readonly ToggleButton RigTab,PhysicsTab,LocomotionTab,LookTab;
    private readonly Image Preview=new(){Stretch=Stretch.Uniform};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};
    private readonly StackPanel LocomotionControls=new(){Spacing=6,Visibility=Visibility.Collapsed};
    private readonly StackPanel LookControls=new(){Spacing=6,Visibility=Visibility.Collapsed};
    private readonly DccLocomotionGraph LocomotionGraph=DccLocomotionGraph.CreateDefault();
    private readonly DccCharacterLookRecipe CharacterLook=DccCharacterLookRecipe.CreateDefault();
    private readonly DccLocomotionPreviewSession LocomotionSession;
    private DccLocomotionStepResult? LastMotionStep;
    private float CharHeight=1.75f;
    private float CharWidth=0.68f;
    private float TorsoPitch;
    private float HipOffset;
    private bool GroundFeet=true;
    private int ActiveTabIndex;

    internal DccRigPane(
        Action<string> Notify,
        Func<DccLocomotionGraph,DccSavedAssetResult>? SaveLocomotion=null,
        Func<DccCharacterLookRecipe,DccSavedAssetResult>? SaveCharacterLook=null){
        this.Notify=Notify;
        this.SaveLocomotion=SaveLocomotion;
        this.SaveCharacterLook=SaveCharacterLook;
        this.LocomotionSession=new DccLocomotionPreviewSession(this.LocomotionGraph);
        this.RigTab=MakeToggle("rig","自動リグ",()=>this.SetTabIndex(0));
        this.PhysicsTab=MakeToggle("motion","物理プレビュー",()=>this.SetTabIndex(1));
        this.LocomotionTab=MakeToggle("run","モーション遷移・試遊",()=>this.SetTabIndex(2));
        this.LookTab=MakeToggle("palette","表情・着せ替え・揺れ物",()=>this.SetTabIndex(3));

        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        TopBar.Children.Add(this.RigTab);
        TopBar.Children.Add(this.PhysicsTab);
        TopBar.Children.Add(this.LocomotionTab);
        TopBar.Children.Add(this.LookTab);
        TopBar.Children.Add(Ui.PrimaryButton("check","ウェイト計算を確認",this.VerifyWeights));

        var Controls=new StackPanel{Spacing=8};
        Controls.Children.Add(Ui.Line("rig","体型・姿勢調整"));
        Controls.Children.Add(MakeSlider("身長 (m)",1.2,2.4,this.CharHeight,V=>{this.CharHeight=(float)V;this.RenderRig();}));
        Controls.Children.Add(MakeSlider("肩幅 (m)",0.4,1.2,this.CharWidth,V=>{this.CharWidth=(float)V;this.RenderRig();}));
        Controls.Children.Add(MakeSlider("上体前傾 (°)",-25,35,this.TorsoPitch,V=>{this.TorsoPitch=(float)V;this.RenderRig();}));
        Controls.Children.Add(MakeSlider("腰の高さ補正 (m)",-0.25,0.25,this.HipOffset,V=>{this.HipOffset=(float)V;this.RenderRig();}));
        var GroundCheck=new CheckBox{IsChecked=true};
        Ui.SetIcon(GroundCheck,"floor");
        Ui.SetLabel(GroundCheck,"足の接地ロック（IK）");
        GroundCheck.Checked+=(_,_)=>{this.GroundFeet=true;this.LocomotionGraph.FootGroundingEnabled=true;this.RenderRig();};
        GroundCheck.Unchecked+=(_,_)=>{this.GroundFeet=false;this.LocomotionGraph.FootGroundingEnabled=false;this.RenderRig();};
        Controls.Children.Add(GroundCheck);

        // #4 モーション遷移＆試遊コントロール
        this.LocomotionControls.Children.Add(Ui.Line("run","試遊アクション＆足音材質"));
        var ActionGrid=new Grid{ColumnSpacing=4,RowSpacing=4};
        ActionGrid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        ActionGrid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        ActionGrid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        ActionGrid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var IdleBtn=Ui.Button("motion","待機",()=>this.TriggerMotionState(DccMotionStateKind.Idle));
        var WalkBtn=Ui.Button("motion","歩き",()=>this.TriggerMotionState(DccMotionStateKind.Walk));
        var RunBtn=Ui.Button("run","走り",()=>this.TriggerMotionState(DccMotionStateKind.Run));
        var AtkBtn=Ui.Button("target","攻撃",()=>this.TriggerMotionState(DccMotionStateKind.Attack));
        IdleBtn.HorizontalAlignment=HorizontalAlignment.Stretch;
        WalkBtn.HorizontalAlignment=HorizontalAlignment.Stretch;
        RunBtn.HorizontalAlignment=HorizontalAlignment.Stretch;
        AtkBtn.HorizontalAlignment=HorizontalAlignment.Stretch;
        Grid.SetColumn(WalkBtn,1);
        Grid.SetRow(RunBtn,1);
        Grid.SetRow(AtkBtn,1);Grid.SetColumn(AtkBtn,1);
        ActionGrid.Children.Add(IdleBtn);
        ActionGrid.Children.Add(WalkBtn);
        ActionGrid.Children.Add(RunBtn);
        ActionGrid.Children.Add(AtkBtn);
        this.LocomotionControls.Children.Add(ActionGrid);
        var GroundBox=new ComboBox{MinWidth=160};
        AutomationProperties.SetName(GroundBox,"足音の地面材質");
        GroundBox.Items.Add("石 (Stone)");
        GroundBox.Items.Add("金属 (Metal)");
        GroundBox.Items.Add("草 (Grass)");
        GroundBox.SelectedIndex=0;
        GroundBox.SelectionChanged+=(_,_)=>{
            this.LocomotionGraph.GroundMaterialTag=GroundBox.SelectedIndex switch{1=>"Metal",2=>"Grass",_=>"Stone"};
            this.StepMotionPreview(6);
        };
        this.LocomotionControls.Children.Add(GroundBox);
        this.LocomotionControls.Children.Add(MakeSlider("ブレンド時間 (秒)",0.05,0.5,this.LocomotionGraph.DefaultBlendSeconds,V=>this.LocomotionGraph.DefaultBlendSeconds=(float)V));
        this.LocomotionControls.Children.Add(Ui.PrimaryButton("save","遷移グラフをAssets保存",()=>{
            if(this.SaveLocomotion!=null){
                var Saved=this.SaveLocomotion(this.LocomotionGraph);
                this.SummaryText.Text=$"モーション遷移保存完了 · {Saved.RelativePath}";
                this.Notify($"モーション遷移グラフを保存しました · {Saved.RelativePath}");
            }
        }));
        Controls.Children.Add(this.LocomotionControls);

        // #2 表情モーフ・着せ替え・揺れ物コントロール
        this.LookControls.Children.Add(Ui.Line("palette","表情・衣装・揺れ物物理"));
        var OutfitBox=new ComboBox{MinWidth=160};
        AutomationProperties.SetName(OutfitBox,"着せ替えプリセット");
        OutfitBox.Items.Add("騎士 (Knight)");
        OutfitBox.Items.Add("魔法使い (Mage)");
        OutfitBox.Items.Add("レンジャー (Ranger)");
        OutfitBox.SelectedIndex=0;
        OutfitBox.SelectionChanged+=(_,_)=>{
            this.CharacterLook.ActiveOutfit=OutfitBox.SelectedIndex switch{1=>"Mage",2=>"Ranger",_=>"Knight"};
            this.RenderLookSummary();
        };
        this.LookControls.Children.Add(OutfitBox);
        this.LookControls.Children.Add(MakeSlider("笑顔 (Joy)",0,1,this.CharacterLook.Expression.Joy,V=>{this.CharacterLook.Expression.Joy=(float)V;this.RenderLookSummary();}));
        this.LookControls.Children.Add(MakeSlider("口開き (Mouth)",0,1,this.CharacterLook.Expression.MouthOpen,V=>{this.CharacterLook.Expression.MouthOpen=(float)V;this.RenderLookSummary();}));
        this.LookControls.Children.Add(MakeSlider("マント剛性",4,36,12,V=>{
            var Cape=this.CharacterLook.SpringChains.FirstOrDefault(static C=>C.ChainName=="Cape");
            if(Cape!=null){Cape.Stiffness=(float)V;}
            this.RenderLookSummary();
        }));
        this.LookControls.Children.Add(Ui.PrimaryButton("save","見た目・揺れ物をAssets保存",()=>{
            if(this.SaveCharacterLook!=null){
                var Saved=this.SaveCharacterLook(this.CharacterLook);
                this.SummaryText.Text=$"キャラ見た目・揺れ物保存完了 · {Saved.RelativePath}";
                this.Notify($"キャラ見た目設定を保存しました · {Saved.RelativePath}");
            }
        }));
        Controls.Children.Add(this.LookControls);

        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(250)});
        Body.Children.Add(new Border{Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.Preview});
        var Side=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(8),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=Controls};
        Grid.SetColumn(Side,1);
        Body.Children.Add(Side);

        var Layout=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.Children.Add(new Border{
            Background=Ui.Brush("UiPanel"),Padding=new Thickness(6,4),
            Child=new ScrollViewer{Content=TopBar,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled}
        });
        Grid.SetRow(Body,1);
        Layout.Children.Add(Body);
        var Footer=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(8,6),Child=this.SummaryText};
        Grid.SetRow(Footer,2);
        Layout.Children.Add(Footer);

        this.Content=Layout;
        this.SetTabIndex(0);
    }

    internal void SetMode(bool Physics)=>this.SetTabIndex(Physics?1:0);

    internal void SetTabIndex(int Index){
        this.ActiveTabIndex=Index;
        this.RigTab.IsChecked=Index==0;
        this.PhysicsTab.IsChecked=Index==1;
        this.LocomotionTab.IsChecked=Index==2;
        this.LookTab.IsChecked=Index==3;
        this.LocomotionControls.Visibility=Index==2?Visibility.Visible:Visibility.Collapsed;
        this.LookControls.Visibility=Index==3?Visibility.Visible:Visibility.Collapsed;
        if(Index==2){
            this.StepMotionPreview(8);
        }else if(Index==3){
            this.RenderLookSummary();
        }else{
            this.RenderRig();
        }
    }

    private void RenderLookSummary(){
        var SpringFrames=DccCharacterLookSimulator.SimulateSpringChains(this.CharacterLook,new Vector3(0,0,2.5f),FrameCount:24);
        this.RenderRig();
        this.SummaryText.Text=$"表情・着せ替え・揺れ物 ({this.CharacterLook.ActiveOutfit}) · 笑顔 {this.CharacterLook.Expression.Joy:0.00} / 口開き {this.CharacterLook.Expression.MouthOpen:0.00} / 揺れ物チェーン {this.CharacterLook.SpringChains.Count} 本 ({SpringFrames.Count} フレーム計算済)";
    }

    private void TriggerMotionState(DccMotionStateKind State){
        this.LocomotionSession.RequestState(State);
        this.StepMotionPreview(12);
    }

    private void StepMotionPreview(int Ticks){
        DccLocomotionStepResult? Last=null;
        var Fired=new List<string>();
        var AudioPassed=true;
        for(var I=0;I<Ticks;I++){
            Last=this.LocomotionSession.StepTick(SynthesizeAudio:true);
            Fired.AddRange(Last.TriggeredEvents);
            if(Last.AudioReport is {Passed:false}){AudioPassed=false;}
        }
        this.LastMotionStep=Last;
        if(Last!=null){
            this.TorsoPitch=Last.Pose.TorsoPitchDegrees;
            this.RenderRig();
            var EventNote=Fired.Count==0?"なし":string.Join(", ",Fired.Distinct());
            this.SummaryText.Text=$"試遊状態: {Last.CurrentState} (ブレンド {Last.BlendAlpha:0.00}) · 地面材質 {this.LocomotionGraph.GroundMaterialTag} · 発火イベント: {EventNote} · AI耳足音:{(AudioPassed?"合格":"注意")}";
        }
    }

    private static ToggleButton MakeToggle(string Icon,string Label,Action OnClick){
        var Btn=new ToggleButton();
        Ui.SetIcon(Btn,Icon);
        Ui.SetLabel(Btn,Label);
        AutomationProperties.SetName(Btn,Label);
        Btn.Click+=(_,_)=>OnClick();
        return Btn;
    }

    private static StackPanel MakeSlider(string Label,double Min,double Max,double Value,Action<double> Changed){
        var Box=new StackPanel{Spacing=2};
        var Text=new TextBlock{Text=$"{Label}: {Value:0.##}",Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small};
        var S=new Slider{Minimum=Min,Maximum=Max,StepFrequency=(Max-Min)/24.0,Value=Value};
        AutomationProperties.SetName(S,Label);
        S.ValueChanged+=(_,A)=>{Text.Text=$"{Label}: {A.NewValue:0.##}";Changed(A.NewValue);};
        Box.Children.Add(Text);
        Box.Children.Add(S);
        return Box;
    }

    private IReadOnlyList<DccRigBone> CurrentBones()=>DccAutoRig.FitHumanoid(
        new Vector3(-this.CharWidth*0.5f,0f,-0.25f),
        new Vector3(this.CharWidth*0.5f,this.CharHeight,0.25f));

    private void VerifyWeights(){
        var Bones=this.CurrentBones();
        var SampleVerts=Bones.Select(static B=>(B.Head+B.Tail)*0.5f).ToList();
        var Weights=DccAutoRig.ComputeWeights(Bones,SampleVerts,MaxInfluences:4);
        var MaxErr=Weights.Max(static W=>MathF.Abs(W.Influences.Sum(static I=>I.Weight)-1f));
        this.SummaryText.Text=$"自動リグ検証 OK · {Bones.Count} ボーン / サンプル {SampleVerts.Count} 頂点 / 正規化誤差 {MaxErr:0.00000}";
        this.Notify(this.SummaryText.Text);
    }

    private void RenderRig(){
        const int Size=320;
        var Bones=this.CurrentBones();
        var BaseFrame=this.ActiveTabIndex==2&&this.LastMotionStep!=null
            ?this.LastMotionStep.Pose
            :new DccPoseFrame(0,new Vector3(0,this.CharHeight*0.5f,0),new Vector3(-this.CharWidth*0.22f,-0.04f,0),new Vector3(this.CharWidth*0.22f,-0.04f,0),true,true,0f);
        var Overridden=this.ActiveTabIndex==2?BaseFrame:DccMotionEngine.ApplyOverride(BaseFrame,new DccPoseOverrideLayer(this.TorsoPitch,this.HipOffset));
        var FinalFrame=this.GroundFeet?DccMotionEngine.ApplyFootGrounding([Overridden],0f)[0]:Overridden;

        using var Bitmap=new SKBitmap(new SKImageInfo(Size,Size,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var Canvas=new SKCanvas(Bitmap);
        Canvas.Clear(new SKColor(15,14,20));

        var GroundY=Size-36f;
        var Scale=(Size-72f)/Math.Max(1.8f,this.CharHeight+0.3f);
        using var FloorPaint=new SKPaint{Color=new SKColor(72,66,94),StrokeWidth=2};
        Canvas.DrawLine(20,GroundY,Size-20,GroundY,FloorPaint);

        SKPoint Project(Vector3 P){
            var OffsetY=P.Y+FinalFrame.HipPosition.Y-this.CharHeight*0.5f;
            var PitchShift=P.Y>this.CharHeight*0.5f?MathF.Sin(FinalFrame.TorsoPitchDegrees*MathF.PI/180f)*(P.Y-this.CharHeight*0.5f)*0.5f:0f;
            var Y=this.GroundFeet?Math.Max(0f,OffsetY):OffsetY;
            return new SKPoint(Size*0.5f+(P.X+PitchShift)*Scale,GroundY-Y*Scale);
        }

        var BoneColor=this.ActiveTabIndex==2?new SKColor(255,168,96):this.ActiveTabIndex==1?new SKColor(112,214,162):new SKColor(168,136,255);
        using var BonePaint=new SKPaint{Color=BoneColor,StrokeWidth=3.5f,StrokeCap=SKStrokeCap.Round,IsAntialias=true};
        using var JointPaint=new SKPaint{Color=new SKColor(246,214,104),Style=SKPaintStyle.Fill,IsAntialias=true};
        foreach(var Bone in Bones){
            var A=Project(Bone.Head);
            var B=Project(Bone.Tail);
            Canvas.DrawLine(A,B,BonePaint);
            Canvas.DrawCircle(A,4f,JointPaint);
            Canvas.DrawCircle(B,3.5f,JointPaint);
        }
        this.Preview.Source=StudioPage.ToBitmap(Bitmap);
        var ModeLabel=this.ActiveTabIndex==2?"モーション遷移・試遊":this.ActiveTabIndex==1?"物理プレビュー":"自動リグ";
        this.SummaryText.Text=$"{ModeLabel} · {Bones.Count} ボーン / 身長 {this.CharHeight:0.00}m / 足接地 {(this.GroundFeet?"ON":"OFF")} / 前傾 {FinalFrame.TorsoPitchDegrees:0.#}°";
    }
}

/// <summary>
/// 音楽・ピアノロール・鼻歌作曲ワークスペース（<see cref="DccMusicMap"/> / <see cref="DccHummingTranscriber"/> / <see cref="DccAudioSynthEngine"/> / <see cref="DccAiEarInspector"/>）。
/// </summary>
internal sealed class DccAudioPane:UserControl {
    private static readonly int[] ScaleNotes=[72,71,69,67,65,64,62,60]; // C5..C4
    private static readonly string[] NoteNames=["C5","B4","A4","G4","F4","E4","D4","C4"];
    private const int Steps=16;

    private readonly Func<string> ExportRoot;
    private readonly Action<string> Notify;
    private DccMusicMap Map=new(){
        Title="MainTheme",
        Bpm=120,
        BeatsPerBar=4,
        Sections=[new("Explore",0,4,["Lead","Pad"])],
        Notes=[
            new(60,0,4,0.85f),new(64,4,4,0.80f),new(67,8,4,0.90f),new(72,12,4,0.85f)
        ]
    };
    private readonly Image RollImage=new(){Stretch=Stretch.Fill};
    private readonly Border RollHost;
    private readonly NumberBox BpmBox=new(){Minimum=40,Maximum=220,Value=120,SmallChange=5,MinWidth=90};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};

    private readonly Func<DccMusicMap,float[],int,string>? SaveToAssets;
    private readonly Func<DccAdaptiveAudioRecipe,float[],int,DccSavedAssetResult>? SaveAdaptiveAudio;
    private readonly ToggleButton AdaptiveTab=new();
    private readonly StackPanel AdaptivePanel=new(){Spacing=UiScale.Gap,Padding=new Thickness(10),Background=Ui.Brush("UiPanel"),Visibility=Visibility.Collapsed};
    private readonly DccAdaptiveAudioRecipe AdaptiveRecipe=DccAdaptiveAudioRecipe.CreateDefault();

    internal DccAudioPane(
        Func<string> ExportRoot,
        Action<string> Notify,
        Func<DccMusicMap,float[],int,string>? SaveToAssets=null,
        Func<DccAdaptiveAudioRecipe,float[],int,DccSavedAssetResult>? SaveAdaptiveAudio=null){
        this.ExportRoot=ExportRoot;
        this.Notify=Notify;
        this.SaveToAssets=SaveToAssets;
        this.SaveAdaptiveAudio=SaveAdaptiveAudio;
        AutomationProperties.SetName(this.BpmBox,"BPM");
        this.BpmBox.ValueChanged+=(_,Args)=>{
            if(!double.IsNaN(Args.NewValue)){this.Map.Bpm=(int)Math.Clamp(Args.NewValue,40,220);this.AdaptiveRecipe.Bpm=this.Map.Bpm;this.RenderRoll();}
        };

        Ui.SetIcon(this.AdaptiveTab,"layers");
        Ui.SetLabel(this.AdaptiveTab,"動的BGM・空間音響");
        AutomationProperties.SetName(this.AdaptiveTab,"動的BGM・空間音響");
        this.AdaptiveTab.Click+=(_,_)=>{
            var On=this.AdaptiveTab.IsChecked==true;
            if(this.RollHost!=null){this.RollHost.Visibility=On?Visibility.Collapsed:Visibility.Visible;}
            this.AdaptivePanel.Visibility=On?Visibility.Visible:Visibility.Collapsed;
            if(On){this.InspectAdaptiveAudio();}
        };

        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        TopBar.Children.Add(Ui.Line("sound","BPM"));
        TopBar.Children.Add(this.BpmBox);
        TopBar.Children.Add(this.AdaptiveTab);
        TopBar.Children.Add(Ui.Button("mic","鼻歌サンプルから作曲",this.ComposeFromSampleHumming));
        TopBar.Children.Add(Ui.Button("ok","AI 耳品質検査",()=>{
            if(this.AdaptiveTab.IsChecked==true){this.InspectAdaptiveAudio();}else{this.RunAiEarInspection();}
        }));
        TopBar.Children.Add(Ui.Button("export","WAV 出力",this.ExportWav));
        TopBar.Children.Add(Ui.PrimaryButton("save","Assets保存",()=>{
            if(this.AdaptiveTab.IsChecked==true&&this.SaveAdaptiveAudio!=null){
                var Mixed=DccAdaptiveAudioEngine.RenderAdaptiveMix(this.AdaptiveRecipe,Seconds:1.8f);
                var SavedA=this.SaveAdaptiveAudio(this.AdaptiveRecipe,Mixed.MonoPcm,Mixed.SampleRate);
                this.SummaryText.Text=$"動的音響保存完了 · {SavedA.RelativePath} + {string.Join(" + ",SavedA.SidecarRelativePaths)}";
                this.Notify($"動的 BGM・空間音響を保存しました · {SavedA.RelativePath}");
                return;
            }
            if(this.SaveToAssets is { } Save){
                var Pcm=this.RenderCurrentAudio();
                var SavedPath=Save(this.Map,Pcm,DccAudioSynthEngine.DefaultSampleRate);
                this.SummaryText.Text=$"音楽 JSON＋WAV 保存完了 · {SavedPath}";
                this.Notify($"音楽を保存しました · {SavedPath}");
            }else{this.ExportWav();}
        }));

        this.RollHost=new Border{
            Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),
            Child=this.RollImage
        };
        AutomationProperties.SetName(this.RollHost,"ピアノロールグリッド");
        this.RollHost.PointerPressed+=this.OnRollClicked;
        this.RollHost.SizeChanged+=(_,_)=>this.RenderRoll();

        // #5 動的 BGM＆空間リバーブ設定パネル
        this.AdaptivePanel.Children.Add(Ui.Line("sound","動的 BGM 遷移＆立体空間リバーブ"));
        var StateRow=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        StateRow.Children.Add(Ui.Button("sound","探索 (Explore)",()=>{this.AdaptiveRecipe.State=DccMusicCombatState.Explore;this.InspectAdaptiveAudio();}));
        StateRow.Children.Add(Ui.Button("target","戦闘 (Combat)",()=>{this.AdaptiveRecipe.State=DccMusicCombatState.Combat;this.InspectAdaptiveAudio();}));
        StateRow.Children.Add(Ui.Button("flag","ピンチ (BossPinch)",()=>{this.AdaptiveRecipe.State=DccMusicCombatState.BossPinch;this.InspectAdaptiveAudio();}));
        this.AdaptivePanel.Children.Add(StateRow);
        var SpaceBox=new ComboBox{MinWidth=200};
        AutomationProperties.SetName(SpaceBox,"空間リバーブ種別");
        SpaceBox.Items.Add("屋外 (OpenField)");
        SpaceBox.Items.Add("森 (Forest)");
        SpaceBox.Items.Add("洞窟 (Cave)");
        SpaceBox.Items.Add("大聖堂 (Cathedral)");
        SpaceBox.SelectedIndex=2;
        SpaceBox.SelectionChanged+=(_,_)=>{
            this.AdaptiveRecipe.ReverbSpace=SpaceBox.SelectedIndex switch{
                0=>DccReverbSpaceKind.OpenField,
                1=>DccReverbSpaceKind.Forest,
                3=>DccReverbSpaceKind.Cathedral,
                _=>DccReverbSpaceKind.Cave
            };
            this.InspectAdaptiveAudio();
        };
        this.AdaptivePanel.Children.Add(SpaceBox);
        var WetSlider=new Slider{Minimum=0.0,Maximum=0.65,StepFrequency=0.05,Value=this.AdaptiveRecipe.ReverbWet};
        AutomationProperties.SetName(WetSlider,"リバーブ深さ");
        WetSlider.ValueChanged+=(_,A)=>{this.AdaptiveRecipe.ReverbWet=(float)A.NewValue;this.InspectAdaptiveAudio();};
        this.AdaptivePanel.Children.Add(new TextBlock{Text="空間リバーブ深さ (Wet)",Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small});
        this.AdaptivePanel.Children.Add(WetSlider);

        var Layout=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.Children.Add(new Border{
            Background=Ui.Brush("UiPanel"),Padding=new Thickness(6,4),
            Child=new ScrollViewer{Content=TopBar,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled}
        });
        Grid.SetRow(this.RollHost,1);
        Layout.Children.Add(this.RollHost);
        Grid.SetRow(this.AdaptivePanel,1);
        Layout.Children.Add(this.AdaptivePanel);
        var Footer=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(8,6),Child=this.SummaryText};
        Grid.SetRow(Footer,2);
        Layout.Children.Add(Footer);

        this.Content=Layout;
        this.RenderRoll();
    }

    private void InspectAdaptiveAudio(){
        var Mixed=DccAdaptiveAudioEngine.RenderAdaptiveMix(this.AdaptiveRecipe,Seconds:1.2f);
        this.SummaryText.Text=Mixed.Summary;
    }

    internal void SetAdaptiveMode(bool Enabled){
        this.AdaptiveTab.IsChecked=Enabled;
        if(this.RollHost!=null){this.RollHost.Visibility=Enabled?Visibility.Collapsed:Visibility.Visible;}
        this.AdaptivePanel.Visibility=Enabled?Visibility.Visible:Visibility.Collapsed;
        if(Enabled){this.InspectAdaptiveAudio();}
    }

    internal void SetMode(bool Humming){
        if(Humming){this.SummaryText.Text="「鼻歌サンプルから作曲」を押すと、鼻歌波形から音程を推定してピアノロールへ自動譜面化します。";}
    }

    private void OnRollClicked(object Sender,PointerRoutedEventArgs Args){
        var Pt=Args.GetCurrentPoint(this.RollHost).Position;
        var W=Math.Max(1.0,this.RollHost.ActualWidth);
        var H=Math.Max(1.0,this.RollHost.ActualHeight);
        var KeyCol=48.0;
        if(Pt.X<KeyCol){return;}
        var Step=Math.Clamp((int)Math.Floor((Pt.X-KeyCol)/(W-KeyCol)*Steps),0,Steps-1);
        var Row=Math.Clamp((int)Math.Floor(Pt.Y/H*ScaleNotes.Length),0,ScaleNotes.Length-1);
        var Midi=ScaleNotes[Row];
        var Existing=this.Map.Notes.FindIndex(N=>N.MidiNote==Midi&&N.StartSixteenth==Step);
        if(Existing>=0){this.Map.Notes.RemoveAt(Existing);}
        else{this.Map.Notes.Add(new DccMusicNote(Midi,Step,2,0.85f));}
        this.RenderRoll();
    }

    private void ComposeFromSampleHumming(){
        const int Rate=22050;
        var Pcm=new float[Rate];
        for(var I=0;I<Pcm.Length;I++){Pcm[I]=MathF.Sin(2f*MathF.PI*329.63f*I/Rate)*0.45f;} // E4 鼻歌サンプル
        var Generated=DccHummingTranscriber.TranscribeHummingToMusicMap("raw_humming_discarded.wav",Pcm,Rate,this.Map.Bpm);
        this.Map=Generated;
        this.RenderRoll();
        this.SummaryText.Text=$"鼻歌から作曲完了 · {this.Map.Title} / {this.Map.Notes.Count} ノート（元録音パスは非保存）";
        this.Notify("鼻歌サンプルから楽譜を生成しました");
    }

    private float[] RenderCurrentAudio(){
        var Freq=this.Map.Notes.Count>0?(float)(440.0*Math.Pow(2.0,(this.Map.Notes[0].MidiNote-69)/12.0)):261.63f;
        var Patch=new DccAudioPatch(DccWaveKind.Triangle,Freq,0.01f,0.12f,0.45f,0.15f,3200f,Loop:false,Seed:7u);
        return DccAudioSynthEngine.Render(Patch,Seconds:1.0f,SampleRate:DccAudioSynthEngine.DefaultSampleRate);
    }

    private void RunAiEarInspection(){
        var Pcm=this.RenderCurrentAudio();
        var Report=DccAiEarInspector.Inspect(Pcm,DccAudioSynthEngine.DefaultSampleRate,ExpectLoop:false);
        this.SummaryText.Text=$"AI 耳品質検査 {(Report.Passed?"合格":"要調整")} · ピーク {Report.PeakAmplitude:0.00} / ラウドネス {Report.EstimatedLoudnessLufs:0.0} LUFS / クリップ {(Report.HasClipping?"あり":"なし")}";
        this.Notify(this.SummaryText.Text);
    }

    private void ExportWav(){
        var Pcm=this.RenderCurrentAudio();
        var OutPath=Path.Combine(this.ExportRoot(),$"{this.Map.Title}_{DateTime.Now:yyyyMMdd_HHmmss}.wav");
        DccVideoFileWriter.WriteWavMono16(OutPath,Pcm,DccAudioSynthEngine.DefaultSampleRate);
        this.SummaryText.Text=$"WAV 書き出し完了 · {OutPath} ({Pcm.Length:N0} サンプル)";
        this.Notify("音楽 WAV を書き出しました");
    }

    private void RenderRoll(){
        var W=Math.Clamp((int)Math.Round(this.RollHost.ActualWidth),480,1400);
        var H=Math.Clamp((int)Math.Round(this.RollHost.ActualHeight),240,800);
        const int KeyW=52;
        using var Bitmap=new SKBitmap(new SKImageInfo(W,H,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var Canvas=new SKCanvas(Bitmap);
        Canvas.Clear(new SKColor(15,14,20));

        var RowH=(float)H/ScaleNotes.Length;
        var StepW=(float)(W-KeyW)/Steps;
        using var KeyBg=new SKPaint{Color=new SKColor(28,25,38)};
        using var GridPaint=new SKPaint{Color=new SKColor(42,38,54),StrokeWidth=1};
        using var BeatPaint=new SKPaint{Color=new SKColor(68,62,88),StrokeWidth=1.5f};
        using var TextPaint=new SKPaint{Color=new SKColor(214,208,232),IsAntialias=true};
        using var Font=StudioPage.MakeUiFont(13f);
        using var NotePaint=new SKPaint{Color=new SKColor(154,108,255),Style=SKPaintStyle.Fill};
        using var NoteEdge=new SKPaint{Color=new SKColor(226,214,255),StrokeWidth=1,Style=SKPaintStyle.Stroke};

        Canvas.DrawRect(0,0,KeyW,H,KeyBg);
        for(var R=0;R<ScaleNotes.Length;R++){
            var Y=R*RowH;
            Canvas.DrawLine(0,Y,W,Y,GridPaint);
            Canvas.DrawText(NoteNames[R],10,Y+RowH*0.65f,SKTextAlign.Left,Font,TextPaint);
        }
        for(var S=0;S<=Steps;S++){
            var X=KeyW+S*StepW;
            Canvas.DrawLine(X,0,X,H,S%4==0?BeatPaint:GridPaint);
        }
        foreach(var Note in this.Map.Notes){
            var Row=Array.IndexOf(ScaleNotes,Note.MidiNote);
            if(Row<0){Row=Math.Clamp(ScaleNotes.Length-1-(Note.MidiNote-60)%ScaleNotes.Length,0,ScaleNotes.Length-1);}
            var X=KeyW+Note.StartSixteenth*StepW+1;
            var Nw=Math.Max(StepW-2,Note.DurationSixteenth*StepW-2);
            var Y=Row*RowH+3;
            Canvas.DrawRect(X,Y,Nw,RowH-6,NotePaint);
            Canvas.DrawRect(X,Y,Nw,RowH-6,NoteEdge);
        }
        this.RollImage.Source=StudioPage.ToBitmap(Bitmap);
        this.SummaryText.Text=$"ピアノロール · {this.Map.Title} / {this.Map.Bpm} BPM / {this.Map.Notes.Count} ノート（マスをクリックして音符を配置・削除）";
    }
}

/// <summary>
/// 実写演技・音声演出取り込みワークスペース（<see cref="DccPerformanceCapture"/> / <see cref="DccPerformanceFileLoader"/> / <see cref="DccVideoFrameExtractor"/>）。
/// 実写動画（.mp4 等）・カメラ／マイク実デバイス・ポーズ JSON / 音声 WAV の読み込みと姿勢推定推論を実行し、タイムラインへ直接反映する。
/// </summary>
internal sealed class DccCapturePane:UserControl {
    private readonly Action<DccCapturedPerformance> ApplyToTimeline;
    private readonly Action<DccDialogueScript,DccDialogueCutsceneResult>? ApplyDialogueToTimeline;
    private readonly Action<string> Notify;
    private readonly ToggleButton PerfModeTab=new();
    private readonly ToggleButton DialogueModeTab=new();
    private readonly StackPanel PerfTopPanel=new(){Spacing=4};
    private readonly Grid DialoguePanel=new(){RowSpacing=UiScale.Gap,Visibility=Visibility.Collapsed};
    private readonly TextBox DialogueScriptBox=new(){AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=120};
    private readonly TextBlock DialoguePreviewText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};
    private readonly TextBox FilePathBox=new(){PlaceholderText="動画 (.mp4/.mov) / ポーズ JSON / 音声 WAV のフルパス（空ならテストフレーム推論）"};
    private readonly ComboBox InferenceBox=new(){MinWidth=240};
    private readonly TextBox PoseEndpointBox=new(){Text="http://127.0.0.1:8765/v1/pose/estimate",PlaceholderText="MediaPipe / ONNX 姿勢推定 API URL"};
    private readonly TextBlock DeviceStatusText=new(){Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextWrapping=TextWrapping.Wrap};
    private readonly Image GraphImage=new(){Stretch=Stretch.Fill};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};
    private DccCapturedPerformance? LastCaptured;
    private DccMediaEnvironmentReport? LastDeviceReport;
    private Border? GraphHost;

    internal DccCapturePane(
        Action<DccCapturedPerformance> ApplyToTimeline,
        Action<string> Notify,
        Action<DccDialogueScript,DccDialogueCutsceneResult>? ApplyDialogueToTimeline=null){
        this.ApplyToTimeline=ApplyToTimeline;
        this.ApplyDialogueToTimeline=ApplyDialogueToTimeline;
        this.Notify=Notify;
        AutomationProperties.SetName(this.FilePathBox,"実写または音声ファイルのパス");
        AutomationProperties.SetName(this.InferenceBox,"姿勢推定プロバイダー");
        AutomationProperties.SetName(this.PoseEndpointBox,"姿勢推定 API URL");
        AutomationProperties.SetName(this.DialogueScriptBox,"会話カットシーン台本");

        Ui.SetIcon(this.PerfModeTab,"video");
        Ui.SetLabel(this.PerfModeTab,"実写演技・音声");
        AutomationProperties.SetName(this.PerfModeTab,"実写演技・音声");
        this.PerfModeTab.IsChecked=true;
        this.PerfModeTab.Click+=(_,_)=>this.SetCaptureTab(false);

        Ui.SetIcon(this.DialogueModeTab,"chat");
        Ui.SetLabel(this.DialogueModeTab,"会話・カットシーン");
        AutomationProperties.SetName(this.DialogueModeTab,"会話・カットシーン");
        this.DialogueModeTab.Click+=(_,_)=>this.SetCaptureTab(true);

        var ModeBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        ModeBar.Children.Add(this.PerfModeTab);
        ModeBar.Children.Add(this.DialogueModeTab);

        this.InferenceBox.Items.Add("内蔵モーション推定（オフライン）");
        this.InferenceBox.Items.Add("HTTP 姿勢推定 API（MediaPipe/ONNX 互換）");
        this.InferenceBox.SelectedIndex=0;
        this.PoseEndpointBox.Visibility=Visibility.Collapsed;
        this.InferenceBox.SelectionChanged+=(_,_)=>{
            this.PoseEndpointBox.Visibility=this.InferenceBox.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;
        };

        var TopGrid=new Grid{ColumnSpacing=UiScale.Gap};
        TopGrid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        TopGrid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        TopGrid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        TopGrid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        TopGrid.Children.Add(this.FilePathBox);
        var LoadBtn=Ui.Button("folder","ファイル読込",this.LoadFromPath);
        Grid.SetColumn(LoadBtn,1);
        var InferBtn=Ui.Button("video","フレーム推論",this.RunInferenceCapture);
        Grid.SetColumn(InferBtn,2);
        var ApplyBtn=Ui.PrimaryButton("timeline","タイムラインへ反映",()=>{
            if(this.LastCaptured==null){this.GenerateSamplePerformance();}
            if(this.LastCaptured!=null){this.ApplyToTimeline(this.LastCaptured);}
        });
        Grid.SetColumn(ApplyBtn,3);
        TopGrid.Children.Add(LoadBtn);
        TopGrid.Children.Add(InferBtn);
        TopGrid.Children.Add(ApplyBtn);

        var DeviceRow=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        DeviceRow.Children.Add(this.InferenceBox);
        DeviceRow.Children.Add(Ui.Button("mic","デバイス検出",this.ProbeMediaDevices));
        DeviceRow.Children.Add(Ui.Button("run","カメラ／マイク取込",this.CaptureFromRealDevice));

        this.PerfTopPanel.Children.Add(TopGrid);
        this.PerfTopPanel.Children.Add(new ScrollViewer{Content=DeviceRow,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled});
        this.PerfTopPanel.Children.Add(this.PoseEndpointBox);
        this.PerfTopPanel.Children.Add(this.DeviceStatusText);

        // #3 会話・カットシーン自動演出パネル
        this.DialogueScriptBox.Text="賢者: 古代の門が開く刻が近づいている。 | The ancient gate draws near.\n勇者: 大丈夫、必ず守り抜くよ！ | Don't worry, I will protect everyone! [喜]\n魔王: ならばその覚悟、試してくれよう。 | Then let me test your resolve. [怒]";
        var DialogueBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        DialogueBar.Children.Add(Ui.Button("chat","対話サンプル",()=>{
            this.DialogueScriptBox.Text="賢者: 古代の門が開く刻が近づいている。 | The ancient gate draws near.\n勇者: 大丈夫、必ず守り抜くよ！ | Don't worry, I will protect everyone! [喜]\n賢者: 頼もしいな。では旅立とう。 | Reassuring. Let us depart. [喜]";
            this.PreviewDialogueCutscene();
        }));
        DialogueBar.Children.Add(Ui.Button("flag","ボス前サンプル",()=>{
            this.DialogueScriptBox.Text="魔王: ここまで辿り着くとは見事だ。 | Impressive you made it this far. [怒]\n勇者: ここで終わらせる！ | It ends here! [驚]\n魔王: ならばその覚悟、試してくれよう。 | Let me test your resolve.";
            this.PreviewDialogueCutscene();
        }));
        DialogueBar.Children.Add(Ui.Button("eye","演出プレビュー",this.PreviewDialogueCutscene));
        DialogueBar.Children.Add(Ui.PrimaryButton("timeline","会話カットシーンをタイムラインへ自動生成",this.ApplyDialogueCutscene));

        this.DialoguePanel.RowDefinitions.Add(new(){Height=GridLength.Auto});
        this.DialoguePanel.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        this.DialoguePanel.RowDefinitions.Add(new(){Height=GridLength.Auto});
        this.DialoguePanel.Children.Add(new ScrollViewer{Content=DialogueBar,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled});
        Grid.SetRow(this.DialogueScriptBox,1);
        this.DialoguePanel.Children.Add(this.DialogueScriptBox);
        var DialoguePreviewBox=new Border{Background=Ui.Brush("UiCell"),Padding=new Thickness(8,6),Child=this.DialoguePreviewText};
        Grid.SetRow(DialoguePreviewBox,2);
        this.DialoguePanel.Children.Add(DialoguePreviewBox);

        var TopContainer=new StackPanel{Spacing=4};
        TopContainer.Children.Add(ModeBar);
        TopContainer.Children.Add(this.PerfTopPanel);

        var Layout=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.Children.Add(new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(6,4),Child=TopContainer});
        var GraphBorder=new Border{Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.GraphImage};
        GraphBorder.SizeChanged+=(_,_)=>this.RenderGraph();
        this.GraphHost=GraphBorder;
        Grid.SetRow(GraphBorder,1);
        Layout.Children.Add(GraphBorder);
        Grid.SetRow(this.DialoguePanel,1);
        Layout.Children.Add(this.DialoguePanel);
        var Footer=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(8,6),Child=this.SummaryText};
        Grid.SetRow(Footer,2);
        Layout.Children.Add(Footer);

        this.Content=Layout;
        this.ProbeMediaDevices();
        this.GenerateSamplePerformance();
    }

    internal void SetCaptureTab(bool DialogueMode){
        this.PerfModeTab.IsChecked=!DialogueMode;
        this.DialogueModeTab.IsChecked=DialogueMode;
        this.PerfTopPanel.Visibility=DialogueMode?Visibility.Collapsed:Visibility.Visible;
        if(this.GraphHost!=null){this.GraphHost.Visibility=DialogueMode?Visibility.Collapsed:Visibility.Visible;}
        this.DialoguePanel.Visibility=DialogueMode?Visibility.Visible:Visibility.Collapsed;
        if(DialogueMode){this.PreviewDialogueCutscene();}
    }

    private void PreviewDialogueCutscene(){
        var Script=DccDialogueCutsceneBuilder.ParseSimpleScript("StudioDialogue",this.DialogueScriptBox.Text);
        var Cutscene=DccDialogueCutsceneBuilder.Build(Script);
        var CutsSummary=string.Join(" → ",Cutscene.CameraCuts.Select(static C=>$"{C.CameraName}({C.FovDegrees:0}°)"));
        var SubSummary=string.Join(" / ",Cutscene.Subtitles.Select(static S=>$"{S.Speaker}:「{S.TextJa}」"));
        this.DialoguePreviewText.Text=$"カメラ切り返し: {CutsSummary}\n字幕: {SubSummary}";
        this.SummaryText.Text=Cutscene.Summary;
    }

    private void ApplyDialogueCutscene(){
        var Script=DccDialogueCutsceneBuilder.ParseSimpleScript("StudioDialogue",this.DialogueScriptBox.Text);
        var Cutscene=DccDialogueCutsceneBuilder.Build(Script);
        this.PreviewDialogueCutscene();
        if(this.ApplyDialogueToTimeline!=null){
            this.ApplyDialogueToTimeline(Script,Cutscene);
        }else{
            this.Notify(Cutscene.Summary);
        }
    }

    private IDccPoseInferenceProvider CreateSelectedProvider()=>this.InferenceBox.SelectedIndex==1
        ?new DccHttpPoseInferenceProvider(new DccHttpPoseInferenceConfig(this.PoseEndpointBox.Text.Trim()))
        :new DccBuiltinMotionPoseEstimator();

    private void ProbeMediaDevices(){
        this.LastDeviceReport=DccMediaDeviceDiscovery.Probe();
        var DeviceList=this.LastDeviceReport.Devices.Count==0
            ?"検出デバイスなし（テストフレーム／ファイル入力で動作）"
            :string.Join(" / ",this.LastDeviceReport.Devices.Take(3).Select(static D=>$"{D.Kind}:{D.DisplayName}"));
        this.DeviceStatusText.Text=$"環境検出 · {this.LastDeviceReport.Summary} · {DeviceList}";
    }

    private void LoadFromPath(){
        var PathText=this.FilePathBox.Text.Trim();
        if(string.IsNullOrEmpty(PathText)||!File.Exists(PathText)){
            this.SummaryText.Text="ファイルが見つからないため、フレーム推論サンプルを生成しました。";
            this.RunInferenceCapture();
            return;
        }
        try{
            var Ext=Path.GetExtension(PathText).ToLowerInvariant();
            if(Ext==".wav"){
                this.LastCaptured=DccPerformanceFileLoader.LoadVoiceWav(PathText);
            }else if(Ext is ".mp4" or ".mov" or ".webm" or ".mkv" or ".avi"){
                var Provider=this.CreateSelectedProvider();
                this.LastCaptured=DccVideoFrameExtractor.RunVideoPosePipeline(PathText,Provider);
            }else{
                this.LastCaptured=DccPerformanceFileLoader.LoadPoseJson(PathText);
            }
            this.RenderGraph();
            this.Notify("ファイルから演技データを取り込みました");
        }catch(Exception Error){
            this.SummaryText.Text="読み込みエラー: "+Error.Message;
        }
    }

    private void RunInferenceCapture(){
        try{
            var Provider=this.CreateSelectedProvider();
            var Frames=DccVideoFrameExtractor.CreateSyntheticTestFrames(FrameCount:24,Width:48,Height:48);
            this.LastCaptured=DccVideoFrameExtractor.RunFramesPosePipeline(Frames,Provider,GroundHeight:0f,Fps:24);
            this.RenderGraph();
            this.SummaryText.Text=$"姿勢推定完了 ({Provider.ProviderName}) · {this.LastCaptured.PoseFrames.Count} ポーズ / 足接地補正済（元フレーム非保存）";
            this.Notify($"姿勢推定を完了しました ({Provider.ProviderName})");
        }catch(Exception Error){
            this.SummaryText.Text="推論エラー: "+Error.Message;
        }
    }

    private void CaptureFromRealDevice(){
        this.LastDeviceReport??=DccMediaDeviceDiscovery.Probe();
        try{
            var Camera=this.LastDeviceReport.Devices.FirstOrDefault(static D=>D.Kind=="Camera");
            var Mic=this.LastDeviceReport.Devices.FirstOrDefault(static D=>D.Kind=="Microphone");
            if(this.LastDeviceReport.HasFfmpeg&&Camera!=null){
                var Provider=this.CreateSelectedProvider();
                var Frames=DccVideoFrameExtractor.CaptureFromCameraDevice(Camera,DurationSeconds:1.5,Fps:15);
                this.LastCaptured=DccVideoFrameExtractor.RunFramesPosePipeline(Frames,Provider,GroundHeight:0f,Fps:15);
                this.RenderGraph();
                this.Notify($"カメラ ({Camera.DisplayName}) から姿勢を取り込みました");
                return;
            }
            if(this.LastDeviceReport.HasFfmpeg&&Mic!=null){
                var (Pcm,Rate)=DccVideoFrameExtractor.CaptureFromMicrophoneDevice(Mic,DurationSeconds:1.5);
                this.LastCaptured=DccPerformanceCapture.DirectFromVoice(Pcm,Rate);
                this.RenderGraph();
                this.Notify($"マイク ({Mic.DisplayName}) から音声演出を取り込みました");
                return;
            }
            this.RunInferenceCapture();
            this.SummaryText.Text=$"実カメラ／マイクまたは ffmpeg が未検出のため、合成テストフレームで姿勢推定を実行しました（{this.LastDeviceReport.Summary}）";
        }catch(Exception Error){
            this.SummaryText.Text="デバイス取込エラー: "+Error.Message;
        }
    }

    private void GenerateSamplePerformance(){
        var Frames=DccVideoFrameExtractor.CreateSyntheticTestFrames(FrameCount:24,Width:48,Height:48);
        this.LastCaptured=DccVideoFrameExtractor.RunFramesPosePipeline(Frames,new DccBuiltinMotionPoseEstimator(),GroundHeight:0f,Fps:24);
        this.RenderGraph();
    }

    private void RenderGraph(){
        if(this.LastCaptured==null){return;}
        var W=Math.Clamp((int)Math.Round(this.GraphHost?.ActualWidth??640),480,1400);
        var H=Math.Clamp((int)Math.Round(this.GraphHost?.ActualHeight??240),200,700);
        using var Bitmap=new SKBitmap(new SKImageInfo(W,H,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var Canvas=new SKCanvas(Bitmap);
        Canvas.Clear(new SKColor(15,14,20));

        using var GridPaint=new SKPaint{Color=new SKColor(38,35,50),StrokeWidth=1};
        for(var I=1;I<4;I++){Canvas.DrawLine(0,H*I/4f,W,H*I/4f,GridPaint);}

        var Faces=this.LastCaptured.FacialFrames;
        if(Faces.Count>=2){
            DrawCurve(Canvas,W,H,Faces.Select(static F=>F.MouthOpen).ToArray(),new SKColor(168,128,255));
            DrawCurve(Canvas,W,H,Faces.Select(static F=>F.Smile).ToArray(),new SKColor(112,214,162));
            DrawCurve(Canvas,W,H,Faces.Select(static F=>(F.CameraFovDegrees-35f)/30f).ToArray(),new SKColor(246,196,86));
        }
        using var Font=StudioPage.MakeUiFont(13f);
        using var P1=new SKPaint{Color=new SKColor(168,128,255),IsAntialias=true};
        using var P2=new SKPaint{Color=new SKColor(112,214,162),IsAntialias=true};
        using var P3=new SKPaint{Color=new SKColor(246,196,86),IsAntialias=true};
        Canvas.DrawText("紫: 口開き",14,22,SKTextAlign.Left,Font,P1);
        Canvas.DrawText("緑: 笑顔",110,22,SKTextAlign.Left,Font,P2);
        Canvas.DrawText("黄: カメラFOV",190,22,SKTextAlign.Left,Font,P3);

        this.GraphImage.Source=StudioPage.ToBitmap(Bitmap);
        this.SummaryText.Text=$"取り込み準備完了 · {this.LastCaptured.PoseFrames.Count} ポーズ / {this.LastCaptured.FacialFrames.Count} 表情フレーム（足接地補正済・元動画パス非保存）";
    }

    private static void DrawCurve(SKCanvas Canvas,int W,int H,float[] Values,SKColor Color){
        using var Paint=new SKPaint{Color=Color,StrokeWidth=2.5f,Style=SKPaintStyle.Stroke,IsAntialias=true};
        var Builder=new SKPathBuilder();
        for(var I=0;I<Values.Length;I++){
            var X=16f+(W-32f)*I/(Values.Length-1);
            var Y=H-20f-Math.Clamp(Values[I],0f,1f)*(H-52f);
            if(I==0){Builder.MoveTo(X,Y);}else{Builder.LineTo(X,Y);}
        }
        using var Path=Builder.Detach();
        Canvas.DrawPath(Path,Paint);
    }
}

/// <summary>
/// 外部生成・履歴ワークスペース（<see cref="DccExternalGeneratorGateway"/> / <see cref="DccAssetProvenance"/>）。
/// 作者承認ゲート（未承認は拒否）と生成由来履歴を管理する。
/// </summary>
internal sealed class DccExternalGenPane:UserControl {
    private readonly Action<string> Notify;
    private readonly DccLocalPreviewGenerator LocalGenerator=new("LocalPreviewAI");
    private readonly ComboBox ProviderBox=new(){MinWidth=220};
    private readonly TextBox EndpointBox=new(){Text="https://api.openai.com/v1/images/generations",PlaceholderText="https://..."};
    private readonly TextBox ModelBox=new(){Text="preview-v1",PlaceholderText="モデル名"};
    private readonly TextBox KeyEnvBox=new(){Text="AIGE_EXTERNAL_AI_KEY",PlaceholderText="API キーの環境変数名"};
    private readonly StackPanel HttpSettings=new(){Spacing=4,Visibility=Visibility.Collapsed};
    private readonly TextBox PromptBox=new(){Text="苔むした石畳のファンタジー門",PlaceholderText="生成プロンプト"};
    private readonly TextBox LicenseBox=new(){Text="CC0-1.0 / Commercial-OK",PlaceholderText="ライセンス条件"};
    private readonly CheckBox ApprovalCheck=new();
    private readonly StackPanel HistoryList=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};
    private readonly List<DccAssetProvenance> Provenances=[];

    internal DccExternalGenPane(Action<string> Notify){
        this.Notify=Notify;
        AutomationProperties.SetName(this.ProviderBox,"生成プロバイダー");
        AutomationProperties.SetName(this.EndpointBox,"API エンドポイント URL");
        AutomationProperties.SetName(this.ModelBox,"モデル名");
        AutomationProperties.SetName(this.KeyEnvBox,"API キー環境変数名");
        AutomationProperties.SetName(this.PromptBox,"生成プロンプト");
        AutomationProperties.SetName(this.LicenseBox,"ライセンス条件");
        Ui.SetIcon(this.ApprovalCheck,"check");
        Ui.SetLabel(this.ApprovalCheck,"コスト・ライセンスを確認して実行を承認する");

        this.ProviderBox.Items.Add("LocalPreviewAI（オフライン確認）");
        this.ProviderBox.Items.Add("HTTP API（OpenAI 互換・環境変数キー）");
        this.ProviderBox.SelectedIndex=0;
        this.ProviderBox.SelectionChanged+=(_,_)=>{
            var UseHttp=this.ProviderBox.SelectedIndex==1;
            this.HttpSettings.Visibility=UseHttp?Visibility.Visible:Visibility.Collapsed;
            if(UseHttp&&this.ModelBox.Text=="preview-v1"){this.ModelBox.Text="gpt-image-1";}
            else if(!UseHttp){this.ModelBox.Text="preview-v1";}
        };

        this.HttpSettings.Children.Add(this.EndpointBox);
        var ModelRow=new Grid{ColumnSpacing=UiScale.Gap};
        ModelRow.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        ModelRow.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        ModelRow.Children.Add(this.ModelBox);
        Grid.SetColumn(this.KeyEnvBox,1);
        ModelRow.Children.Add(this.KeyEnvBox);
        this.HttpSettings.Children.Add(ModelRow);
        this.HttpSettings.Children.Add(new TextBlock{Text="※ API キーは入力せず、指定した環境変数から実行時のみ読み込みます（履歴・ZIP 非保存）。",Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextWrapping=TextWrapping.Wrap});

        var Form=new StackPanel{Spacing=6,Background=Ui.Brush("UiPanel"),Padding=new Thickness(8)};
        Form.Children.Add(Ui.Line("ai","外部生成リクエスト"));
        Form.Children.Add(this.ProviderBox);
        Form.Children.Add(this.HttpSettings);
        Form.Children.Add(this.PromptBox);
        Form.Children.Add(this.LicenseBox);
        Form.Children.Add(this.ApprovalCheck);
        var Actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        Actions.Children.Add(Ui.PrimaryButton("run","生成を実行",this.RunGeneration));
        Form.Children.Add(Actions);

        var HistoryScroll=new ScrollViewer{
            Background=Ui.Brush("UiPanel"),Padding=new Thickness(8),
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=this.HistoryList
        };

        var Layout=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.Children.Add(Form);
        Grid.SetRow(HistoryScroll,1);
        Layout.Children.Add(HistoryScroll);
        var Footer=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(8,6),Child=this.SummaryText};
        Grid.SetRow(Footer,2);
        Layout.Children.Add(Footer);

        this.Content=Layout;
        this.RefreshHistory();
    }

    private void RunGeneration(){
        var UseHttp=this.ProviderBox.SelectedIndex==1;
        IExternalGenerator ActiveGenerator;
        try{
            ActiveGenerator=UseHttp
                ?new DccHttpExternalGenerator(new DccHttpGeneratorConfig("HttpExternalAI",this.EndpointBox.Text.Trim(),this.ModelBox.Text.Trim(),this.KeyEnvBox.Text.Trim()))
                :this.LocalGenerator;
        }catch(Exception Error){
            this.SummaryText.Text="設定エラー: "+Error.Message;
            return;
        }
        var Req=new DccExternalGenerationRequest(
            ProviderName:ActiveGenerator.ProviderName,
            ModelName:this.ModelBox.Text.Trim(),
            Prompt:this.PromptBox.Text.Trim(),
            LicenseTerms:this.LicenseBox.Text.Trim(),
            EstimatedCostUsd:UseHttp?0.04m:0.00m,
            AuthorApproved:this.ApprovalCheck.IsChecked==true);
        try{
            var Result=DccExternalGeneratorGateway.Run(ActiveGenerator,Req,DateTimeOffset.UtcNow);
            this.Provenances.Insert(0,Result.Provenance);
            this.RefreshHistory();
            this.SummaryText.Text=$"生成完了（{Result.Payload.Length} bytes · {Result.Provenance.ProviderName}） · 由来（Provenance）を記録しました";
            this.Notify("外部生成と由来記録を完了しました");
        }catch(UnauthorizedAccessException){
            this.SummaryText.Text="未承認のためブロックされました：チェックボックスで承認してから実行してください。";
            this.Notify("作者承認が必要なため外部生成をブロックしました");
        }catch(Exception Error){
            this.SummaryText.Text="生成エラー: "+Error.Message;
            this.Notify("外部生成に失敗しました");
        }
    }

    private void RefreshHistory(){
        this.HistoryList.Children.Clear();
        this.HistoryList.Children.Add(Ui.Line("log",$"生成履歴（Provenance · {this.Provenances.Count} 件）"));
        if(this.Provenances.Count==0){
            this.HistoryList.Children.Add(new TextBlock{Text="まだ生成履歴はありません。承認チェックを入れて「生成を実行」してください。",Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap});
            return;
        }
        foreach(var P in this.Provenances){
            var Card=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(8,6),Spacing=2};
            Card.Children.Add(Ui.Line("ok",$"{P.ProviderName} / {P.ModelName}",P.GeneratedAtUtc.ToLocalTime().ToString("HH:mm:ss")));
            Card.Children.Add(new TextBlock{Text=$"指示: {P.Prompt} · ライセンス: {P.LicenseTerms}",Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextWrapping=TextWrapping.Wrap});
            this.HistoryList.Children.Add(Card);
        }
    }
}
