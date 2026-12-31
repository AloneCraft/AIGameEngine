using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>
/// VFX（パーティクル）・破壊物理・流体（Q32.32 固定小数点浅水）の「見た目＋物理＋音」一体ワークスペース。
/// 60Hz 決定論シミュレーションのリアルタイムプレビュー、連動 SE の AI 耳検査、タイムライン合図登録、Assets 保存を提供する。
/// </summary>
internal sealed class DccVfxPane:UserControl{
    private readonly Action<string> Notify;
    private readonly Func<DccVfxRecipe,float[],int,DccSavedAssetResult> SaveToAssets;
    private readonly Action<DccVfxRecipe> AddCueToTimeline;

    private readonly ToggleButton ParticleTab,DestructionTab,FluidTab;
    private readonly ComboBox PresetBox=new(){MinWidth=170};
    private readonly ToggleButton PlayToggle=new();
    private readonly Slider FrameSlider=new(){Minimum=0,Maximum=59,StepFrequency=1,Value=18};
    private readonly Image PreviewImage=new(){Stretch=Stretch.Uniform};
    private readonly StackPanel OptionsPanel=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};

    private DccVfxRecipe Recipe=DccVfxRecipe.CreatePreset(DccVfxPreset.FireExplosion);
    private IReadOnlyList<DccVfxParticleFrame> ParticleFrames=[];
    private IReadOnlyList<DccVfxDestructionFrame> DestructionFrames=[];
    private IReadOnlyList<DccVfxFluidFrame> FluidFrames=[];
    private DispatcherQueueTimer? PlayTimer;
    private bool UpdatingPreset;

    internal DccVfxPane(
        Action<string> Notify,
        Func<DccVfxRecipe,float[],int,DccSavedAssetResult> SaveToAssets,
        Action<DccVfxRecipe> AddCueToTimeline){
        this.Notify=Notify;
        this.SaveToAssets=SaveToAssets;
        this.AddCueToTimeline=AddCueToTimeline;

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
            this.Recipe=DccVfxRecipe.CreatePreset(Preset);
            this.SyncModeTabs();
            this.RebuildOptions();
            this.ResimulateAndDraw();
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
        TopBar.Children.Add(Ui.Button("ok","AI耳SE検査",this.RunAudioCheck));
        TopBar.Children.Add(Ui.Button("flag","タイムラインへ合図",()=>{
            this.AddCueToTimeline(this.Recipe);
        }));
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
        this.SyncModeTabs();
        this.RebuildOptions();
        this.ResimulateAndDraw();
    }

    internal void SetToolMode(string ToolId){
        var Next=ToolId switch{
            "vfx.destruction"=>DccVfxKind.Destruction,
            "vfx.fluid"=>DccVfxKind.FluidSplash,
            _=>DccVfxKind.ParticleBurst
        };
        this.SwitchKind(Next);
    }

    private void SwitchKind(DccVfxKind Kind){
        var Preset=Kind switch{
            DccVfxKind.Destruction=>DccVfxPreset.StoneShatter,
            DccVfxKind.FluidSplash=>DccVfxPreset.WaterSplash,
            _=>DccVfxPreset.FireExplosion
        };
        this.Recipe=DccVfxRecipe.CreatePreset(Preset);
        this.UpdatingPreset=true;
        try{
            this.PresetBox.SelectedIndex=Kind switch{
                DccVfxKind.Destruction=>3,
                DccVfxKind.FluidSplash=>5,
                _=>0
            };
        }finally{this.UpdatingPreset=false;}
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
        this.OptionsPanel.Children.Clear();
        this.OptionsPanel.Children.Add(Ui.Line("sliders","見た目＋物理＋音"));
        this.OptionsPanel.Children.Add(MakeSlider("粒子／破片数",8,128,this.Recipe.Count,V=>{this.Recipe.Count=(int)Math.Round(V);this.ResimulateAndDraw();}));
        this.OptionsPanel.Children.Add(MakeSlider("初速 (m/s)",1.0,12.0,this.Recipe.InitialSpeed,V=>{this.Recipe.InitialSpeed=(float)V;this.ResimulateAndDraw();}));
        this.OptionsPanel.Children.Add(MakeSlider("重力 (m/s²)",-4.0,18.0,this.Recipe.Gravity,V=>{this.Recipe.Gravity=(float)V;this.ResimulateAndDraw();}));
        this.OptionsPanel.Children.Add(MakeSlider("HDR 輝度",0.4,5.0,this.Recipe.EmissiveIntensity,V=>{this.Recipe.EmissiveIntensity=(float)V;this.ResimulateAndDraw();}));
        if(this.Recipe.Kind==DccVfxKind.Destruction){
            this.OptionsPanel.Children.Add(MakeSlider("ボンド強度",0.1,0.95,this.Recipe.BondStrength,V=>{this.Recipe.BondStrength=(float)V;this.ResimulateAndDraw();}));
        }else if(this.Recipe.Kind==DccVfxKind.FluidSplash){
            this.OptionsPanel.Children.Add(MakeSlider("流入水深 (m)",0.2,2.2,this.Recipe.FluidInflowDepthMeters,V=>{this.Recipe.FluidInflowDepthMeters=(float)V;this.ResimulateAndDraw();}));
            this.OptionsPanel.Children.Add(MakeSlider("底面摩擦",0.01,0.3,this.Recipe.FluidFriction,V=>{this.Recipe.FluidFriction=(float)V;this.ResimulateAndDraw();}));
        }
        this.OptionsPanel.Children.Add(MakeSlider("衝撃音速度 (m/s)",1.0,18.0,this.Recipe.ImpactSpeedMetersPerSec,V=>{this.Recipe.ImpactSpeedMetersPerSec=(float)V;}));
        this.OptionsPanel.Children.Add(new TextBlock{
            Text=$"連動音響タグ: {this.Recipe.AudioMaterialTag}\n保存すると .vfx.json + .wav + [Effect] C# を同時出力します。",
            Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextWrapping=TextWrapping.Wrap
        });
    }

    private void TogglePlayback(){
        if(this.PlayToggle.IsChecked==true){
            Ui.SetLabel(this.PlayToggle,"停止");
            if(this.PlayTimer==null){
                this.PlayTimer=this.DispatcherQueue.CreateTimer();
                this.PlayTimer.Interval=TimeSpan.FromMilliseconds(33);
                this.PlayTimer.Tick+=(_,_)=>{
                    var Next=(this.FrameSlider.Value+1)%60;
                    this.FrameSlider.Value=Next;
                };
            }
            this.PlayTimer.Start();
        }else{
            this.StopPlayback();
        }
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

    private void SaveCurrentVfx(){
        var Synth=DccVfxSimulation.SynthesizeImpactAudio(this.Recipe);
        var Saved=this.SaveToAssets(this.Recipe,Synth.MonoPcm,Synth.SampleRate);
        this.SummaryText.Text=$"VFX 保存完了 · {Saved.RelativePath} + {string.Join(" + ",Saved.SidecarRelativePaths)}";
        this.Notify($"VFX を保存しました · {Saved.RelativePath}");
    }

    private void ResimulateAndDraw(){
        if(this.Recipe.Kind==DccVfxKind.Destruction){
            this.DestructionFrames=DccVfxSimulation.SimulateDestruction(this.Recipe,60);
        }else if(this.Recipe.Kind==DccVfxKind.FluidSplash){
            this.FluidFrames=DccVfxSimulation.SimulateFluid(this.Recipe,Columns:28,FrameCount:60);
        }else{
            this.ParticleFrames=DccVfxSimulation.SimulateParticles(this.Recipe,60);
        }
        this.DrawCurrentFrame();
    }

    private void DrawCurrentFrame(){
        const int W=480;
        const int H=300;
        var Tick=Math.Clamp((int)Math.Round(this.FrameSlider.Value),0,59);
        using var Bitmap=new SKBitmap(new SKImageInfo(W,H,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var Canvas=new SKCanvas(Bitmap);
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
            this.SummaryText.Text=$"破壊物理プレビュー · Tick {Tick}/60 ({Tick/60.0:0.00}s) / 破断ボンド {Frame.BrokenBondCount}/{Frame.Shards.Count} / 音:{this.Recipe.AudioMaterialTag}";
        }else if(this.Recipe.Kind==DccVfxKind.FluidSplash&&this.FluidFrames.Count>Tick){
            var Frame=this.FluidFrames[Tick];
            var N=Frame.DepthQ32.Length;
            var CellW=(W-48f)/Math.Max(1,N);
            var WaterColor=ToneMapColor(this.Recipe.LinearColorR,this.Recipe.LinearColorG,this.Recipe.LinearColorB,1.0f);
            using var FillPaint=new SKPaint{Color=WaterColor.WithAlpha(185),Style=SKPaintStyle.Fill,IsAntialias=true};
            using var CrestPaint=new SKPaint{Color=new SKColor(180,232,255),StrokeWidth=2.5f,Style=SKPaintStyle.Stroke,IsAntialias=true};
            var PathBuilder=new SKPathBuilder();
            PathBuilder.MoveTo(24f,GroundY);
            for(var I=0;I<N;I++){
                var DepthM=(float)DccVfxSimulation.FromQ32(Frame.DepthQ32[I]);
                var X=24f+(I+0.5f)*CellW;
                var Y=GroundY-Math.Clamp(DepthM*130f,0f,H-70f);
                PathBuilder.LineTo(X,Y);
            }
            PathBuilder.LineTo(W-24f,GroundY);
            PathBuilder.Close();
            using var Path=PathBuilder.Detach();
            Canvas.DrawPath(Path,FillPaint);
            Canvas.DrawPath(Path,CrestPaint);
            this.SummaryText.Text=$"Q32.32 固定小数点流体プレビュー · Tick {Tick}/60 / 最大水深 {Frame.MaxDepthMeters:0.00}m / セル {Frame.CellSizeMm}mm / 音:{this.Recipe.AudioMaterialTag}";
        }else if(this.ParticleFrames.Count>Tick){
            var Frame=this.ParticleFrames[Tick];
            foreach(var P in Frame.Particles){
                var Sx=W*0.5f+P.Position.X*36f;
                var Sy=GroundY-P.Position.Y*36f;
                var R=Math.Clamp(P.Radius*65f,2.5f,14f);
                var Color=ToneMapColor(this.Recipe.LinearColorR*P.Luminance,this.Recipe.LinearColorG*P.Luminance,this.Recipe.LinearColorB*P.Luminance,1f-P.NormalizedAge*0.75f);
                using var GlowPaint=new SKPaint{Color=Color.WithAlpha((byte)(Color.Alpha/3)),Style=SKPaintStyle.Fill,IsAntialias=true};
                using var CorePaint=new SKPaint{Color=Color,Style=SKPaintStyle.Fill,IsAntialias=true};
                Canvas.DrawCircle(Sx,Sy,R*1.8f,GlowPaint);
                Canvas.DrawCircle(Sx,Sy,R,CorePaint);
            }
            this.SummaryText.Text=$"パーティクルプレビュー · Tick {Tick}/60 ({Tick/60.0:0.00}s) / アクティブ {Frame.Particles.Count} 個 / HDR 輝度 {this.Recipe.EmissiveIntensity:0.0} / 音:{this.Recipe.AudioMaterialTag}";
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
