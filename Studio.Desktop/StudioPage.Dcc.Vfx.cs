using System.Diagnostics;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using SkiaSharp;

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
        foreach(var (EachKind,Label,Name) in new[]{(DccVfxKind.ParticleBurst,"効果","FireExplosion"),(DccVfxKind.Destruction,"壊れる物","StoneShatter"),(DccVfxKind.FluidSplash,"水","WaterSplash")}){
            this.Bars[EachKind]=new DccRecipeBar(Label,GameDirectory,"Assets/Effects",".vfx.json",Name,this.Load,()=>this.StartNew(EachKind),Notify);
        }

        this.ParticleTab=MakeTab("motion","パーティクル",()=>this.SwitchKind(DccVfxKind.ParticleBurst));
        this.DestructionTab=MakeTab("cube","破壊物理",()=>this.SwitchKind(DccVfxKind.Destruction));
        this.FluidTab=MakeTab("layers","流体・水",()=>this.SwitchKind(DccVfxKind.FluidSplash));

        AutomationProperties.SetName(this.PresetBox,"VFX プリセット");
        this.PresetBox.Items.Add("炎の爆発 (Fire)");
        this.PresetBox.Items.Add("青い魔法炎 (Magic)");
        this.PresetBox.Items.Add("斬撃 (Slash)");
        this.PresetBox.Items.Add("石の破壊 (Stone)");
        this.PresetBox.Items.Add("金属衝突 (Metal)");
        this.PresetBox.Items.Add("水しぶき (Fluid)");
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
        Ui.SetLabel(this.PlayToggle,"再生");
        this.PlayToggle.Click+=(_,_)=>this.TogglePlayback();

        AutomationProperties.SetName(this.FrameSlider,"プレビューフレーム");
        this.FrameSlider.ValueChanged+=(_,_)=>this.DrawCurrentFrame();

        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        TopBar.Children.Add(this.ParticleTab);
        TopBar.Children.Add(this.DestructionTab);
        TopBar.Children.Add(this.FluidTab);
        TopBar.Children.Add(this.PresetBox);
        TopBar.Children.Add(this.PlayToggle);
        TopBar.Children.Add(Ui.Button("sound","音を聞く",()=>DccRecipeBar.Attempt(Notify,this.Listen)));
        TopBar.Children.Add(Ui.Button("ok","AI耳SE検査",this.RunAudioCheck));
        TopBar.Children.Add(Ui.Button("flag","タイムラインへ合図",this.SaveAndCue));
        TopBar.Children.Add(Ui.PrimaryButton("save","Assets保存",this.SaveCurrentVfx));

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
        SliderBar.Children.Add(new TextBlock{Text="フレーム (60Hz)",Foreground=Ui.Brush("UiSub"),VerticalAlignment=VerticalAlignment.Center});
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
        if(Opened.Kind!=this.Kind){throw new InvalidOperationException($"これは「{KindLabel(Opened.Kind)}」の設定です。「{KindLabel(Opened.Kind)}」に切り替えてから開いてください。");}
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
    private static string KindLabel(DccVfxKind Kind)=>Kind switch{DccVfxKind.Destruction=>"破壊物理",DccVfxKind.FluidSplash=>"流体・水",_=>"パーティクル"};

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
        this.OptionsPanel.Children.Add(Ui.Line("sliders","見た目＋物理＋音"));
        // ゲームで効かない値は出さない。壊れる物と水の重力は、ゲームの物理が決める。
        switch(this.Recipe.Kind){
            case DccVfxKind.Destruction:
                this.Add("破片の数",8,128,this.Recipe.Count,V=>this.Recipe.Count=(int)Math.Round(V));
                this.Add("飛ぶ速さ (m/s)",1,12,this.Recipe.InitialSpeed,V=>this.Recipe.InitialSpeed=(float)V);
                this.Add("結合の強さ",0.1,0.95,this.Recipe.BondStrength,V=>this.Recipe.BondStrength=(float)V);
                this.Add("ぶつかる速さ (m/s)",1,18,this.Recipe.ImpactSpeedMetersPerSec,V=>this.Recipe.ImpactSpeedMetersPerSec=(float)V);
                break;
            case DccVfxKind.FluidSplash:
                this.Add("しぶきの数",8,128,this.Recipe.Count,V=>this.Recipe.Count=(int)Math.Round(V));
                this.Add("しぶきの速さ (m/s)",1,12,this.Recipe.InitialSpeed,V=>this.Recipe.InitialSpeed=(float)V);
                this.Add("しぶきの重力 (m/s²)",1,18,this.Recipe.Gravity,V=>this.Recipe.Gravity=(float)V);
                this.Add("しぶきが消えるまで (秒)",0.3,4,this.Recipe.LifetimeSeconds,V=>this.Recipe.LifetimeSeconds=(float)V);
                this.Add("足す水の深さ (m)",0.2,2.2,this.Recipe.FluidInflowDepthMeters,V=>this.Recipe.FluidInflowDepthMeters=(float)V);
                this.Add("底のざらつき",0.01,0.3,this.Recipe.FluidFriction,V=>this.Recipe.FluidFriction=(float)V);
                this.Add("音の強さ (m/s)",1,18,this.Recipe.ImpactSpeedMetersPerSec,V=>this.Recipe.ImpactSpeedMetersPerSec=(float)V);
                break;
            default:
                this.Add("粒の数",8,128,this.Recipe.Count,V=>this.Recipe.Count=(int)Math.Round(V));
                this.Add("飛ぶ速さ (m/s)",1,12,this.Recipe.InitialSpeed,V=>this.Recipe.InitialSpeed=(float)V);
                this.Add("重力 (m/s²)",-4,18,this.Recipe.Gravity,V=>this.Recipe.Gravity=(float)V);
                this.Add("消えるまで (秒)",0.3,4,this.Recipe.LifetimeSeconds,V=>this.Recipe.LifetimeSeconds=(float)V);
                this.Add("明るさ",0.4,5,this.Recipe.EmissiveIntensity,V=>this.Recipe.EmissiveIntensity=(float)V);
                this.Add("音の強さ (m/s)",1,18,this.Recipe.ImpactSpeedMetersPerSec,V=>this.Recipe.ImpactSpeedMetersPerSec=(float)V);
                break;
        }
        this.OptionsPanel.Children.Add(Ui.Text($"音の種類: {this.Recipe.AudioMaterialTag}\n保存すると、ゲームで動く C# と音を書き出し、開いているシーンに置きます。",Quiet:true));
    }
    private void Add(string Label,double Min,double Max,double Value,Action<double> Write)=>this.OptionsPanel.Children.Add(MakeSlider(Label,Min,Max,Value,Next=>{
        Write(Next);
        this.Bar.MarkChanged();
        this.ResimulateAndDraw();
    }));

    private void TogglePlayback(){
        if(this.PlayToggle.IsChecked==true){
            Ui.SetLabel(this.PlayToggle,"停止");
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
        Ui.SetLabel(this.PlayToggle,"再生");
    }

    private void RunAudioCheck(){
        var Synth=DccVfxSimulation.SynthesizeImpactAudio(this.Recipe);
        var R=Synth.AiEarReport;
        this.SummaryText.Text=$"AI 耳 SE 検査 {(R.Passed?"合格":"要調整")} ({this.Recipe.AudioMaterialTag}) · ピーク {R.PeakAmplitude:0.00} / {R.EstimatedLoudnessLufs:0.0} LUFS / クリップ {(R.HasClipping?"あり":"なし")}";
        this.Notify(this.SummaryText.Text);
    }

    private void Listen(){
        var Synth=DccVfxSimulation.SynthesizeImpactAudio(this.Recipe);
        DccSoundPreview.Play(Synth.MonoPcm,Synth.SampleRate);
        this.Notify($"音を鳴らしました · {Synth.MonoPcm.Length/(double)Synth.SampleRate:0.00} 秒");
    }

    private void SaveCurrentVfx()=>this.Bar.Save(Name=>{
        this.Recipe.Name=Name;
        var Synth=DccVfxSimulation.SynthesizeImpactAudio(this.Recipe);
        var (Saved,Placed)=this.SaveToAssets(this.Recipe,Synth.MonoPcm,Synth.SampleRate);
        var Where="シーンを開いていないため、置いていません。";
        if(Placed){Where="シーンに置きました。Ctrl+S でシーンも保存してください。";}
        this.SummaryText.Text=$"ゲームのコードからは {DccVfxSource.CallLine(Name)} で出せます。{string.Join(" + ",Saved.SidecarRelativePaths)}";
        this.Notify($"保存しました · {Saved.RelativePath} · {Where}");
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
            this.SummaryText.Text=$"破壊の見本 · {Tick/60.0:0.00} 秒 / 切れた結合 {Frame.BrokenBondCount}/{Frame.Shards.Count} / 音:{this.Recipe.AudioMaterialTag}";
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
            this.SummaryText.Text=$"水の見本 · {Tick/60.0:0.00} 秒 / 最も深い所 {Frame.MaxDepthMeters:0.00}m / しぶき {this.ParticleFrames[Tick].Particles.Count} 個 / 音:{this.Recipe.AudioMaterialTag}";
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
            this.SummaryText.Text=$"粒の見本 · {Tick/60.0:0.00} 秒 / 出ている粒 {Frame.Particles.Count} 個 / 明るさ {this.Recipe.EmissiveIntensity:0.0} / 音:{this.Recipe.AudioMaterialTag}";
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
