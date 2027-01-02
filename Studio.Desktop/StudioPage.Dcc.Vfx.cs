using System.Diagnostics;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// VFX（パーティクル）・破壊物理・流体（Q32.32 固定小数点浅水）の「見た目＋物理＋音」一体ワークスペース。
/// 設定は種類とプリセットごとに持つので、切り替えても調整した値は消えない。
/// </summary>
internal sealed class DccVfxPane:UserControl{
    private readonly Action<string> Notify;
    private readonly Func<DccVfxRecipe,float[],int,(DccSavedAssetResult Saved,bool Placed)> SaveToAssets;
    private readonly Action<DccVfxRecipe,float[],int> AddCueToTimeline;
    private readonly Dictionary<DccVfxKind,DccRecipeBar> Bars=[];
    private readonly Border BarHost=new();

    private readonly ToggleButton ParticleTab,DestructionTab,FluidTab;
    private readonly ComboBox PresetBox=new(){MinWidth=170};
    private readonly ToggleButton PlayToggle=new();
    private readonly Slider FrameSlider=new(){Minimum=0,Maximum=59,StepFrequency=1,Value=18};
    private readonly Image PreviewImage=new(){Stretch=Stretch.Uniform};
    private readonly StackPanel OptionsPanel=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};

    private readonly Dictionary<DccVfxPreset,DccVfxRecipe> Drafts=[];
    private readonly Dictionary<DccVfxKind,DccVfxPreset> Chosen=new(){
        [DccVfxKind.ParticleBurst]=DccVfxPreset.FireExplosion,
        [DccVfxKind.Destruction]=DccVfxPreset.StoneShatter,
        [DccVfxKind.FluidSplash]=DccVfxPreset.WaterSplash
    };
    private DccVfxKind Kind=DccVfxKind.ParticleBurst;
    private IReadOnlyList<DccVfxParticleFrame> ParticleFrames=[];
    private IReadOnlyList<DccVfxDestructionFrame> DestructionFrames=[];
    private IReadOnlyList<DccVfxFluidFrame> FluidFrames=[];
    private static readonly TimeSpan PlayInterval=TimeSpan.FromMilliseconds(33);
    private DispatcherQueueTimer? PlayTimer;
    private long PlayedAt;
    private int PlayedFrom;
    private int PlayedFrame;
    private bool UpdatingPreset;

    internal DccVfxPane(
        Action<string> Notify,
        Func<string> GameDirectory,
        Func<DccVfxRecipe,float[],int,(DccSavedAssetResult Saved,bool Placed)> SaveToAssets,
        Action<DccVfxRecipe,float[],int> AddCueToTimeline){
        this.Notify=Notify;
        this.SaveToAssets=SaveToAssets;
        this.AddCueToTimeline=AddCueToTimeline;
        foreach(var (EachKind,Label,Name) in new[]{(DccVfxKind.ParticleBurst,T("効果","Effect","Efecto","效果","효과"),"FireExplosion"),(DccVfxKind.Destruction,T("壊れる物","Breakable","Rompible","破坏物","부서지는 물체"),"StoneShatter"),(DccVfxKind.FluidSplash,T("水","Water","Agua","水","물"),"WaterSplash")}){
            this.Bars[EachKind]=new DccRecipeBar(Label,GameDirectory,"Assets/Effects",".vfx.json",Name,this.Load,()=>this.StartNew(EachKind),Notify);
        }

        this.ParticleTab=MakeTab("motion",T("パーティクル","Particles","Partículas","粒子","파티클"),()=>this.SwitchKind(DccVfxKind.ParticleBurst));
        this.DestructionTab=MakeTab("cube",T("破壊物理","Destruction","Destrucción","破坏物理","파괴 물리"),()=>this.SwitchKind(DccVfxKind.Destruction));
        this.FluidTab=MakeTab("layers",T("流体・水","Fluid / water","Fluido / agua","流体・水","유체·물"),()=>this.SwitchKind(DccVfxKind.FluidSplash));

        AutomationProperties.SetName(this.PresetBox,T("VFX プリセット","VFX preset","Preajuste VFX","VFX 预设","VFX 프리셋"));
        this.PresetBox.Items.Add(T("炎の爆発 (Fire)","Fire explosion (Fire)","Explosión de fuego (Fire)","火焰爆炸 (Fire)","화염 폭발 (Fire)"));
        this.PresetBox.Items.Add(T("青い魔法炎 (Magic)","Blue magic fire (Magic)","Fuego mágico azul (Magic)","蓝色魔法火焰 (Magic)","푸른 마법 불꽃 (Magic)"));
        this.PresetBox.Items.Add(T("斬撃 (Slash)","Slash (Slash)","Tajo (Slash)","斩击 (Slash)","베기 (Slash)"));
        this.PresetBox.Items.Add(T("石の破壊 (Stone)","Stone break (Stone)","Piedra rota (Stone)","岩石破碎 (Stone)","돌 파괴 (Stone)"));
        this.PresetBox.Items.Add(T("金属衝突 (Metal)","Metal impact (Metal)","Choque metálico (Metal)","金属撞击 (Metal)","금속 충돌 (Metal)"));
        this.PresetBox.Items.Add(T("水しぶき (Fluid)","Water splash (Fluid)","Salpicadura (Fluid)","水花 (Fluid)","물보라 (Fluid)"));
        this.PresetBox.SelectedIndex=0;
        this.PresetBox.SelectionChanged+=(_,_)=>{
            if(this.UpdatingPreset){return;}
            var Preset=this.PresetBox.SelectedIndex switch{
                1=>DccVfxPreset.BlueMagicFlame,
                2=>DccVfxPreset.SwordSlash,
                3=>DccVfxPreset.StoneShatter,
                4=>DccVfxPreset.MetalCrash,
                5=>DccVfxPreset.WaterSplash,
                _=>DccVfxPreset.FireExplosion
            };
            this.Kind=DccVfxRecipe.KindOf(Preset);
            this.Chosen[this.Kind]=Preset;
            this.ShowRecipe();
        };

        Ui.SetIcon(this.PlayToggle,"run");
        Ui.SetLabel(this.PlayToggle,T("再生","Play","Reproducir","播放","재생"));
        this.PlayToggle.Click+=(_,_)=>this.TogglePlayback();

        AutomationProperties.SetName(this.FrameSlider,T("プレビューフレーム","Preview frame","Fotograma de vista previa","预览帧","미리 보기 프레임"));
        this.FrameSlider.ValueChanged+=(_,_)=>this.DrawCurrentFrame();

        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        TopBar.Children.Add(this.ParticleTab);
        TopBar.Children.Add(this.DestructionTab);
        TopBar.Children.Add(this.FluidTab);
        TopBar.Children.Add(this.PresetBox);
        TopBar.Children.Add(this.PlayToggle);
        TopBar.Children.Add(Ui.Button("sound",T("音を聞く","Listen","Escuchar","试听","소리 듣기"),()=>DccRecipeBar.Attempt(Notify,this.Listen)));
        TopBar.Children.Add(Ui.Button("ok",T("AI耳SE検査","AI ear SE check","Revisión IA de sonido","AI 听音检查","AI 효과음 검사"),this.RunAudioCheck));
        TopBar.Children.Add(Ui.Button("flag",T("タイムラインへ合図","Cue to timeline","Señal a la línea de tiempo","添加到时间轴","타임라인에 신호"),this.SaveAndCue));
        TopBar.Children.Add(Ui.PrimaryButton("save",T("Assets保存","Save to Assets","Guardar en Assets","保存到 Assets","Assets 저장"),this.SaveCurrentVfx));

        var CanvasGrid=new Grid{RowSpacing=UiScale.Gap};
        CanvasGrid.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        CanvasGrid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        CanvasGrid.Children.Add(new Border{
            Background=Ui.Brush("UiVoid"),
            BorderBrush=Ui.Brush("UiHover"),
            BorderThickness=new Thickness(1),
            Child=this.PreviewImage
        });
        var SliderBar=new Grid{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),ColumnSpacing=UiScale.Gap};
        SliderBar.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        SliderBar.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        SliderBar.Children.Add(new TextBlock{Text=T("フレーム (60Hz)","Frame (60Hz)","Fotograma (60 Hz)","帧 (60Hz)","프레임 (60Hz)"),Foreground=Ui.Brush("UiSub"),VerticalAlignment=VerticalAlignment.Center});
        Grid.SetColumn(this.FrameSlider,1);
        SliderBar.Children.Add(this.FrameSlider);
        Grid.SetRow(SliderBar,1);
        CanvasGrid.Children.Add(SliderBar);

        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(250)});
        Body.Children.Add(CanvasGrid);
        var Side=new ScrollViewer{
            Background=Ui.Brush("UiPanel"),
            Padding=new Thickness(1),
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            Content=this.OptionsPanel
        };
        Grid.SetColumn(Side,1);
        Body.Children.Add(Side);

        var Layout=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.Children.Add(new Border{
            Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),
            Child=new ScrollViewer{Content=TopBar,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled}
        });
        Grid.SetRow(Body,1);
        Layout.Children.Add(Body);
        var Footer=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),Child=this.SummaryText};
        Grid.SetRow(Footer,2);
        Layout.Children.Add(Footer);

        this.Unloaded+=(_,_)=>this.StopPlayback();
        this.Content=Layout;
        // 大きさが決まった後に、画面の画素数で描き直す。
        Body.SizeChanged+=(_,_)=>this.DispatcherQueue.TryEnqueue(this.DrawCurrentFrame);
        this.ShowRecipe();
    }

    /// <summary>今の種類で選んでいる設定。プリセットごとに 1 つ持つ。</summary>
    private DccVfxRecipe Recipe{
        get{
            var Preset=this.Chosen[this.Kind];
            if(!this.Drafts.TryGetValue(Preset,out var Draft)){this.Drafts[Preset]=Draft=DccVfxRecipe.CreatePreset(Preset);}
            return Draft;
        }
    }
    private DccRecipeBar Bar=>this.Bars[this.Kind];

    internal void SetToolMode(string ToolId){
        var Next=ToolId switch{
            "vfx.destruction"=>DccVfxKind.Destruction,
            "vfx.fluid"=>DccVfxKind.FluidSplash,
            _=>DccVfxKind.ParticleBurst
        };
        this.SwitchKind(Next);
    }

    private void SwitchKind(DccVfxKind Kind){
        if(this.Kind!=Kind){this.Kind=Kind;}
        this.ShowRecipe();
    }

    /// <summary>保存した設定を開く。種類が違えば、どこで開くかを知らせて断る。</summary>
    private void Load(string Json){
        var Opened=DccVfxRecipe.ReadJson(Json);
        if(Opened.Kind!=this.Kind){throw new InvalidOperationException(T($"これは「{KindLabel(Opened.Kind)}」の設定です。「{KindLabel(Opened.Kind)}」に切り替えてから開いてください。",$"This is a “{KindLabel(Opened.Kind)}” setting. Switch to “{KindLabel(Opened.Kind)}” before opening it.",$"Esto es un ajuste de «{KindLabel(Opened.Kind)}». Cambia a «{KindLabel(Opened.Kind)}» antes de abrirlo.",$"这是“{KindLabel(Opened.Kind)}”的设置。请切换到“{KindLabel(Opened.Kind)}”后再打开。",$"이것은 “{KindLabel(Opened.Kind)}” 설정입니다. “{KindLabel(Opened.Kind)}”(으)로 바꾼 뒤 여세요."));}
        this.Drafts[Opened.Preset]=Opened;
        this.Chosen[this.Kind]=Opened.Preset;
        this.ShowRecipe();
    }
    private void StartNew(DccVfxKind Kind){
        foreach(var Preset in Enum.GetValues<DccVfxPreset>()){
            if(DccVfxRecipe.KindOf(Preset)==Kind){this.Drafts.Remove(Preset);}
        }
        this.ShowRecipe();
    }
    private static string KindLabel(DccVfxKind Kind)=>Kind switch{DccVfxKind.Destruction=>T("破壊物理","Destruction","Destrucción","破坏物理","파괴 물리"),DccVfxKind.FluidSplash=>T("流体・水","Fluid / water","Fluido / agua","流体・水","유체·물"),_=>T("パーティクル","Particles","Partículas","粒子","파티클")};

    private void ShowRecipe(){
        this.UpdatingPreset=true;
        try{this.PresetBox.SelectedIndex=(int)this.Chosen[this.Kind];}finally{this.UpdatingPreset=false;}
        this.SyncModeTabs();
        this.RebuildOptions();
        this.ResimulateAndDraw();
    }

    private void SyncModeTabs(){
        this.ParticleTab.IsChecked=this.Recipe.Kind==DccVfxKind.ParticleBurst;
        this.DestructionTab.IsChecked=this.Recipe.Kind==DccVfxKind.Destruction;
        this.FluidTab.IsChecked=this.Recipe.Kind==DccVfxKind.FluidSplash;
    }

    private void RebuildOptions(){
        this.BarHost.Child=this.Bar;
        this.OptionsPanel.Children.Clear();
        this.OptionsPanel.Children.Add(this.BarHost);
        this.OptionsPanel.Children.Add(Ui.Line("sliders",T("見た目＋物理＋音","Look + physics + sound","Aspecto + física + sonido","外观＋物理＋声音","모양+물리+소리")));
        // ゲームで効かない値は出さない。壊れる物と水の重力は、ゲームの物理が決める。
        switch(this.Recipe.Kind){
            case DccVfxKind.Destruction:
                this.Add(T("破片の数","Fragments","Nº de fragmentos","碎片数","파편 수"),8,128,this.Recipe.Count,V=>this.Recipe.Count=(int)Math.Round(V));
                this.Add(T("飛ぶ速さ (m/s)","Launch speed (m/s)","Velocidad (m/s)","飞出速度 (m/s)","날아가는 속도 (m/s)"),1,12,this.Recipe.InitialSpeed,V=>this.Recipe.InitialSpeed=(float)V);
                this.Add(T("結合の強さ","Bond strength","Fuerza de unión","结合强度","결합 강도"),0.1,0.95,this.Recipe.BondStrength,V=>this.Recipe.BondStrength=(float)V);
                this.Add(T("ぶつかる速さ (m/s)","Impact speed (m/s)","Velocidad de impacto (m/s)","撞击速度 (m/s)","부딪히는 속도 (m/s)"),1,18,this.Recipe.ImpactSpeedMetersPerSec,V=>this.Recipe.ImpactSpeedMetersPerSec=(float)V);
                break;
            case DccVfxKind.FluidSplash:
                this.Add(T("しぶきの数","Splash count","Nº de gotas","水花数量","물보라 수"),8,128,this.Recipe.Count,V=>this.Recipe.Count=(int)Math.Round(V));
                this.Add(T("しぶきの速さ (m/s)","Splash speed (m/s)","Velocidad de gotas (m/s)","水花速度 (m/s)","물보라 속도 (m/s)"),1,12,this.Recipe.InitialSpeed,V=>this.Recipe.InitialSpeed=(float)V);
                this.Add(T("しぶきの重力 (m/s²)","Splash gravity (m/s²)","Gravedad de gotas (m/s²)","水花重力 (m/s²)","물보라 중력 (m/s²)"),1,18,this.Recipe.Gravity,V=>this.Recipe.Gravity=(float)V);
                this.Add(T("しぶきが消えるまで (秒)","Splash lifetime (s)","Duración de gotas (s)","水花消失时间（秒）","물보라 지속 시간(초)"),0.3,4,this.Recipe.LifetimeSeconds,V=>this.Recipe.LifetimeSeconds=(float)V);
                this.Add(T("足す水の深さ (m)","Added water depth (m)","Profundidad añadida (m)","增加水深 (m)","더할 물 깊이 (m)"),0.2,2.2,this.Recipe.FluidInflowDepthMeters,V=>this.Recipe.FluidInflowDepthMeters=(float)V);
                this.Add(T("底のざらつき","Bed roughness","Rugosidad del fondo","底面粗糙度","바닥 거칠기"),0.01,0.3,this.Recipe.FluidFriction,V=>this.Recipe.FluidFriction=(float)V);
                this.Add(T("音の強さ (m/s)","Sound strength (m/s)","Fuerza del sonido (m/s)","声音强度 (m/s)","소리 세기 (m/s)"),1,18,this.Recipe.ImpactSpeedMetersPerSec,V=>this.Recipe.ImpactSpeedMetersPerSec=(float)V);
                break;
            default:
                this.Add(T("粒の数","Particle count","Nº de partículas","粒子数","입자 수"),8,128,this.Recipe.Count,V=>this.Recipe.Count=(int)Math.Round(V));
                this.Add(T("飛ぶ速さ (m/s)","Launch speed (m/s)","Velocidad (m/s)","飞出速度 (m/s)","날아가는 속도 (m/s)"),1,12,this.Recipe.InitialSpeed,V=>this.Recipe.InitialSpeed=(float)V);
                this.Add(T("重力 (m/s²)","Gravity (m/s²)","Gravedad (m/s²)","重力 (m/s²)","중력 (m/s²)"),-4,18,this.Recipe.Gravity,V=>this.Recipe.Gravity=(float)V);
                this.Add(T("消えるまで (秒)","Lifetime (s)","Duración (s)","消失时间（秒）","지속 시간(초)"),0.3,4,this.Recipe.LifetimeSeconds,V=>this.Recipe.LifetimeSeconds=(float)V);
                this.Add(T("明るさ","Brightness","Brillo","亮度","밝기"),0.4,5,this.Recipe.EmissiveIntensity,V=>this.Recipe.EmissiveIntensity=(float)V);
                this.Add(T("音の強さ (m/s)","Sound strength (m/s)","Fuerza del sonido (m/s)","声音强度 (m/s)","소리 세기 (m/s)"),1,18,this.Recipe.ImpactSpeedMetersPerSec,V=>this.Recipe.ImpactSpeedMetersPerSec=(float)V);
                break;
        }
        this.OptionsPanel.Children.Add(Ui.Text(T($"音の種類: {this.Recipe.AudioMaterialTag}\n保存すると、ゲームで動く C# と音を書き出し、開いているシーンに置きます。",$"Sound type: {this.Recipe.AudioMaterialTag}\nSaving writes the C# and sound used by the game and places it in the open scene.",$"Tipo de sonido: {this.Recipe.AudioMaterialTag}\nAl guardar se escriben el C# y el sonido del juego y se coloca en la escena abierta.",$"声音种类：{this.Recipe.AudioMaterialTag}\n保存时导出游戏中运行的 C# 和声音，并放入打开的场景。",$"소리 종류: {this.Recipe.AudioMaterialTag}\n저장하면 게임에서 동작하는 C#과 소리를 내보내고 열린 씬에 놓습니다."),Quiet:true));
    }
    private void Add(string Label,double Min,double Max,double Value,Action<double> Write)=>this.OptionsPanel.Children.Add(MakeSlider(Label,Min,Max,Value,Next=>{
        Write(Next);
        this.Bar.MarkChanged();
        this.ResimulateAndDraw();
    }));

    private void TogglePlayback(){
        if(this.PlayToggle.IsChecked==true){
            Ui.SetLabel(this.PlayToggle,T("停止","Stop","Detener","停止","정지"));
            if(this.PlayTimer==null){
                this.PlayTimer=this.DispatcherQueue.CreateTimer();
                this.PlayTimer.Interval=PlayInterval;
                this.PlayTimer.Tick+=(_,_)=>{
                    var Started=Stopwatch.GetTimestamp();
                    // 再生中につまみを動かしたときは、そこから続ける。
                    if((int)this.FrameSlider.Value!=this.PlayedFrame){this.StartPlaying();}
                    this.PlayedFrame=(this.PlayedFrom+(int)(Stopwatch.GetElapsedTime(this.PlayedAt).TotalSeconds*60))%60;
                    this.FrameSlider.Value=this.PlayedFrame;
                    // 大きな画面で描くのに時間がかかるときは、間を空けて、ほかの操作を待たせない。速さは変わらず、コマが飛ぶ。
                    var Rest=Stopwatch.GetElapsedTime(Started)*2;
                    this.PlayTimer.Interval=Rest>PlayInterval?Rest:PlayInterval;
                };
            }
            this.StartPlaying();
            this.PlayTimer.Start();
        }else{
            this.StopPlayback();
        }
    }

    private void StartPlaying(){
        this.PlayedFrom=this.PlayedFrame=(int)this.FrameSlider.Value;
        this.PlayedAt=Stopwatch.GetTimestamp();
    }

    private void StopPlayback(){
        this.PlayTimer?.Stop();
        this.PlayToggle.IsChecked=false;
        Ui.SetLabel(this.PlayToggle,T("再生","Play","Reproducir","播放","재생"));
    }

    private void RunAudioCheck(){
        var Synth=DccVfxSimulation.SynthesizeImpactAudio(this.Recipe);
        var R=Synth.AiEarReport;
        this.SummaryText.Text=T($"AI 耳 SE 検査 {(R.Passed?T("合格","passed","aprobada","合格","합격"):T("要調整","needs adjustment","a ajustar","需调整","조정 필요"))} ({this.Recipe.AudioMaterialTag}) · ピーク {R.PeakAmplitude:0.00} / {R.EstimatedLoudnessLufs:0.0} LUFS / クリップ {(R.HasClipping?T("あり","yes","sí","有","있음"):T("なし","no","no","无","없음"))}",$"AI ear SE check {(R.Passed?T("合格","passed","aprobada","合格","합격"):T("要調整","needs adjustment","a ajustar","需调整","조정 필요"))} ({this.Recipe.AudioMaterialTag}) · peak {R.PeakAmplitude:0.00} / {R.EstimatedLoudnessLufs:0.0} LUFS / clipping {(R.HasClipping?T("あり","yes","sí","有","있음"):T("なし","no","no","无","없음"))}",$"Revisión IA de sonido {(R.Passed?T("合格","passed","aprobada","合格","합격"):T("要調整","needs adjustment","a ajustar","需调整","조정 필요"))} ({this.Recipe.AudioMaterialTag}) · pico {R.PeakAmplitude:0.00} / {R.EstimatedLoudnessLufs:0.0} LUFS / saturación {(R.HasClipping?T("あり","yes","sí","有","있음"):T("なし","no","no","无","없음"))}",$"AI 听音检查 {(R.Passed?T("合格","passed","aprobada","合格","합격"):T("要調整","needs adjustment","a ajustar","需调整","조정 필요"))} ({this.Recipe.AudioMaterialTag}) · 峰值 {R.PeakAmplitude:0.00} / {R.EstimatedLoudnessLufs:0.0} LUFS / 削波 {(R.HasClipping?T("あり","yes","sí","有","있음"):T("なし","no","no","无","없음"))}",$"AI 효과음 검사 {(R.Passed?T("合格","passed","aprobada","合格","합격"):T("要調整","needs adjustment","a ajustar","需调整","조정 필요"))} ({this.Recipe.AudioMaterialTag}) · 피크 {R.PeakAmplitude:0.00} / {R.EstimatedLoudnessLufs:0.0} LUFS / 클리핑 {(R.HasClipping?T("あり","yes","sí","有","있음"):T("なし","no","no","无","없음"))}");
        this.Notify(this.SummaryText.Text);
    }

    private void Listen(){
        var Synth=DccVfxSimulation.SynthesizeImpactAudio(this.Recipe);
        DccSoundPreview.Play(Synth.MonoPcm,Synth.SampleRate);
        this.Notify(T($"音を鳴らしました · {Synth.MonoPcm.Length/(double)Synth.SampleRate:0.00} 秒",$"Sound played · {Synth.MonoPcm.Length/(double)Synth.SampleRate:0.00} s",$"Sonido reproducido · {Synth.MonoPcm.Length/(double)Synth.SampleRate:0.00} s",$"已播放声音 · {Synth.MonoPcm.Length/(double)Synth.SampleRate:0.00} 秒",$"소리를 냈습니다 · {Synth.MonoPcm.Length/(double)Synth.SampleRate:0.00}초"));
    }

    private void SaveCurrentVfx()=>this.Bar.Save(Name=>{
        this.Recipe.Name=Name;
        var Synth=DccVfxSimulation.SynthesizeImpactAudio(this.Recipe);
        var (Saved,Placed)=this.SaveToAssets(this.Recipe,Synth.MonoPcm,Synth.SampleRate);
        var Where=T("シーンを開いていないため、置いていません。","Not placed because no scene is open.","No se colocó porque no hay escena abierta.","未打开场景，因此未放置。","씬이 열려 있지 않아 놓지 않았습니다.");
        if(Placed){Where=T("シーンに置きました。Ctrl+S でシーンも保存してください。","Placed in the scene. Save the scene too with Ctrl+S.","Colocado en la escena. Guarda también la escena con Ctrl+S.","已放入场景。请用 Ctrl+S 保存场景。","씬에 놓았습니다. Ctrl+S로 씬도 저장하세요.");}
        this.SummaryText.Text=T($"ゲームのコードからは {DccVfxSource.CallLine(Name)} で出せます。{string.Join(" + ",Saved.SidecarRelativePaths)}",$"Game code can play it with {DccVfxSource.CallLine(Name)}. {string.Join(" + ",Saved.SidecarRelativePaths)}",$"Desde el código del juego se lanza con {DccVfxSource.CallLine(Name)}. {string.Join(" + ",Saved.SidecarRelativePaths)}",$"游戏代码可用 {DccVfxSource.CallLine(Name)} 播放。{string.Join(" + ",Saved.SidecarRelativePaths)}",$"게임 코드에서는 {DccVfxSource.CallLine(Name)}(으)로 낼 수 있습니다. {string.Join(" + ",Saved.SidecarRelativePaths)}");
        this.Notify(T($"保存しました · {Saved.RelativePath} · {Where}",$"Saved · {Saved.RelativePath} · {Where}",$"Guardado · {Saved.RelativePath} · {Where}",$"已保存 · {Saved.RelativePath} · {Where}",$"저장했습니다 · {Saved.RelativePath} · {Where}"));
    });

    /// <summary>合図は名前で設定を探すので、先に保存する。</summary>
    private void SaveAndCue()=>this.Bar.Save(Name=>{
        this.Recipe.Name=Name;
        var Synth=DccVfxSimulation.SynthesizeImpactAudio(this.Recipe);
        this.AddCueToTimeline(this.Recipe,Synth.MonoPcm,Synth.SampleRate);
    });

    private void ResimulateAndDraw(){
        if(this.Recipe.Kind==DccVfxKind.Destruction){
            this.DestructionFrames=DccVfxSimulation.SimulateDestruction(this.Recipe,60);
        }else{
            this.ParticleFrames=DccVfxSimulation.SimulateParticles(this.Recipe,60);
            if(this.Recipe.Kind==DccVfxKind.FluidSplash){this.FluidFrames=DccVfxSimulation.SimulateFluid(this.Recipe,Columns:28,FrameCount:60);}
        }
        this.DrawCurrentFrame();
    }

    private void DrawCurrentFrame(){
        const int W=480;
        const int H=300;
        var Tick=Math.Clamp((int)Math.Round(this.FrameSlider.Value),0,59);
        using var Bitmap=DccPreview.Bitmap(this.PreviewImage,W,H);
        using var Canvas=DccPreview.Canvas(Bitmap,W);
        Canvas.Clear(new SKColor(14,13,20));

        var GroundY=H-44f;
        using var GridPaint=new SKPaint{Color=new SKColor(46,42,62),StrokeWidth=1.5f};
        Canvas.DrawLine(16,GroundY,W-16,GroundY,GridPaint);

        if(this.Recipe.Kind==DccVfxKind.Destruction&&this.DestructionFrames.Count>Tick){
            var Frame=this.DestructionFrames[Tick];
            var BaseColor=ToneMapColor(this.Recipe.LinearColorR,this.Recipe.LinearColorG,this.Recipe.LinearColorB,1.0f);
            using var IntactPaint=new SKPaint{Color=BaseColor,Style=SKPaintStyle.Fill,IsAntialias=true};
            using var BrokenPaint=new SKPaint{Color=new SKColor(246,196,86),Style=SKPaintStyle.Fill,IsAntialias=true};
            using var EdgePaint=new SKPaint{Color=new SKColor(22,20,30),StrokeWidth=1.5f,Style=SKPaintStyle.Stroke,IsAntialias=true};
            foreach(var Shard in Frame.Shards){
                var Sx=W*0.5f+Shard.Position.X*70f;
                var Sy=GroundY-Shard.Position.Y*70f;
                var Half=Math.Clamp(Shard.Size*80f,5f,16f);
                Canvas.Save();
                Canvas.Translate(Sx,Sy);
                Canvas.RotateRadians(Shard.RotationRadians);
                var Rect=new SKRect(-Half,-Half,Half,Half);
                Canvas.DrawRect(Rect,Shard.Broken?BrokenPaint:IntactPaint);
                Canvas.DrawRect(Rect,EdgePaint);
                Canvas.Restore();
            }
            this.SummaryText.Text=T($"破壊の見本 · {Tick/60.0:0.00} 秒 / 切れた結合 {Frame.BrokenBondCount}/{Frame.Shards.Count} / 音:{this.Recipe.AudioMaterialTag}",$"Destruction sample · {Tick/60.0:0.00} s / broken bonds {Frame.BrokenBondCount}/{Frame.Shards.Count} / sound: {this.Recipe.AudioMaterialTag}",$"Muestra de destrucción · {Tick/60.0:0.00} s / uniones rotas {Frame.BrokenBondCount}/{Frame.Shards.Count} / sonido: {this.Recipe.AudioMaterialTag}",$"破坏示例 · {Tick/60.0:0.00} 秒 / 断开结合 {Frame.BrokenBondCount}/{Frame.Shards.Count} / 声音：{this.Recipe.AudioMaterialTag}",$"파괴 예시 · {Tick/60.0:0.00}초 / 끊긴 결합 {Frame.BrokenBondCount}/{Frame.Shards.Count} / 소리: {this.Recipe.AudioMaterialTag}");
        }else if(this.Recipe.Kind==DccVfxKind.FluidSplash&&this.FluidFrames.Count>Tick){
            var Frame=this.FluidFrames[Tick];
            var N=Frame.DepthQ32.Length;
            var CellW=(W-48f)/Math.Max(1,N);
            var PixelsPerMeter=CellW/(Frame.CellSizeMm/1000f);
            var WaterColor=ToneMapColor(this.Recipe.LinearColorR,this.Recipe.LinearColorG,this.Recipe.LinearColorB,1.0f);
            using var FillPaint=new SKPaint{Color=WaterColor.WithAlpha(185),Style=SKPaintStyle.Fill,IsAntialias=true};
            using var CrestPaint=new SKPaint{Color=new SKColor(180,232,255),StrokeWidth=2.5f,Style=SKPaintStyle.Stroke,IsAntialias=true};
            var PathBuilder=new SKPathBuilder();
            PathBuilder.MoveTo(24f,GroundY);
            for(var I=0;I<N;I++){
                var DepthM=(float)DccVfxSimulation.FromQ32(Frame.DepthQ32[I]);
                var X=24f+(I+0.5f)*CellW;
                var Y=GroundY-Math.Clamp(DepthM*PixelsPerMeter,0f,H-70f);
                PathBuilder.LineTo(X,Y);
            }
            PathBuilder.LineTo(W-24f,GroundY);
            PathBuilder.Close();
            using var Path=PathBuilder.Detach();
            Canvas.DrawPath(Path,FillPaint);
            Canvas.DrawPath(Path,CrestPaint);
            using var DropPaint=new SKPaint{Color=new SKColor(214,240,255),Style=SKPaintStyle.Fill,IsAntialias=true};
            foreach(var Drop in this.ParticleFrames[Tick].Particles){
                DropPaint.Color=DropPaint.Color.WithAlpha((byte)(217*(1f-Drop.NormalizedAge)));
                Canvas.DrawCircle(W*0.5f+Drop.Position.X*PixelsPerMeter,GroundY-Drop.Position.Y*PixelsPerMeter,Math.Max(1.5f,Drop.Radius*PixelsPerMeter),DropPaint);
            }
            this.SummaryText.Text=T($"水の見本 · {Tick/60.0:0.00} 秒 / 最も深い所 {Frame.MaxDepthMeters:0.00}m / しぶき {this.ParticleFrames[Tick].Particles.Count} 個 / 音:{this.Recipe.AudioMaterialTag}",$"Water sample · {Tick/60.0:0.00} s / deepest {Frame.MaxDepthMeters:0.00} m / splashes {this.ParticleFrames[Tick].Particles.Count} / sound: {this.Recipe.AudioMaterialTag}",$"Muestra de agua · {Tick/60.0:0.00} s / máx. profundidad {Frame.MaxDepthMeters:0.00} m / gotas {this.ParticleFrames[Tick].Particles.Count} / sonido: {this.Recipe.AudioMaterialTag}",$"水示例 · {Tick/60.0:0.00} 秒 / 最深处 {Frame.MaxDepthMeters:0.00}m / 水花 {this.ParticleFrames[Tick].Particles.Count} 个 / 声音：{this.Recipe.AudioMaterialTag}",$"물 예시 · {Tick/60.0:0.00}초 / 가장 깊은 곳 {Frame.MaxDepthMeters:0.00}m / 물보라 {this.ParticleFrames[Tick].Particles.Count}개 / 소리: {this.Recipe.AudioMaterialTag}");
        }else if(this.ParticleFrames.Count>Tick){
            var Frame=this.ParticleFrames[Tick];
            foreach(var P in Frame.Particles){
                var Sx=W*0.5f+P.Position.X*36f;
                var Sy=GroundY-P.Position.Y*36f;
                var R=Math.Max(P.Radius*36f,1f);
                var Color=ToneMapColor(this.Recipe.LinearColorR*P.Luminance,this.Recipe.LinearColorG*P.Luminance,this.Recipe.LinearColorB*P.Luminance,1f-P.NormalizedAge*0.75f);
                using var GlowPaint=new SKPaint{Color=Color.WithAlpha((byte)(Color.Alpha/3)),Style=SKPaintStyle.Fill,IsAntialias=true};
                using var CorePaint=new SKPaint{Color=Color,Style=SKPaintStyle.Fill,IsAntialias=true};
                Canvas.DrawCircle(Sx,Sy,R*1.8f,GlowPaint);
                Canvas.DrawCircle(Sx,Sy,R,CorePaint);
            }
            this.SummaryText.Text=T($"粒の見本 · {Tick/60.0:0.00} 秒 / 出ている粒 {Frame.Particles.Count} 個 / 明るさ {this.Recipe.EmissiveIntensity:0.0} / 音:{this.Recipe.AudioMaterialTag}",$"Particle sample · {Tick/60.0:0.00} s / live particles {Frame.Particles.Count} / brightness {this.Recipe.EmissiveIntensity:0.0} / sound: {this.Recipe.AudioMaterialTag}",$"Muestra de partículas · {Tick/60.0:0.00} s / partículas {Frame.Particles.Count} / brillo {this.Recipe.EmissiveIntensity:0.0} / sonido: {this.Recipe.AudioMaterialTag}",$"粒子示例 · {Tick/60.0:0.00} 秒 / 现有粒子 {Frame.Particles.Count} 个 / 亮度 {this.Recipe.EmissiveIntensity:0.0} / 声音：{this.Recipe.AudioMaterialTag}",$"입자 예시 · {Tick/60.0:0.00}초 / 나온 입자 {Frame.Particles.Count}개 / 밝기 {this.Recipe.EmissiveIntensity:0.0} / 소리: {this.Recipe.AudioMaterialTag}");
        }

        this.PreviewImage.Source=StudioPage.ToBitmap(Bitmap);
    }

    private static SKColor ToneMapColor(float LinearR,float LinearG,float LinearB,float Alpha){
        static byte Map(float X){
            var V=MathF.Max(0f,X)/(1f+MathF.Max(0f,X));
            return (byte)Math.Clamp((int)MathF.Round(MathF.Pow(V,1f/2.2f)*255f),0,255);
        }
        return new SKColor(Map(LinearR),Map(LinearG),Map(LinearB),(byte)Math.Clamp((int)MathF.Round(Alpha*255f),0,255));
    }

    private static ToggleButton MakeTab(string Icon,string Label,Action OnClick){
        var Btn=new ToggleButton();
        Ui.SetIcon(Btn,Icon);
        Ui.SetLabel(Btn,Label);
        Btn.Click+=(_,_)=>OnClick();
        return Btn;
    }

    private static StackPanel MakeSlider(string Label,double Min,double Max,double Value,Action<double> Changed){
        var Box=new StackPanel{Spacing=UiScale.Gap};
        var Text=new TextBlock{Text=$"{Label}: {Value:0.##}",Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small};
        var S=new Slider{Minimum=Min,Maximum=Max,StepFrequency=(Max-Min)/24.0,Value=Value};
        AutomationProperties.SetName(S,Label);
        S.ValueChanged+=(_,A)=>{Text.Text=$"{Label}: {A.NewValue:0.##}";Changed(A.NewValue);};
        Box.Children.Add(Text);
        Box.Children.Add(S);
        return Box;
    }
}
