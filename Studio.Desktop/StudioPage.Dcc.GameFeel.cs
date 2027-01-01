using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>
/// 手触り（止め・揺れ・ゆっくり・光り・カメラの遅れ・音）を決め、ゲームから 1 行で呼べる C# にする。
/// </summary>
internal sealed class DccGameFeelPane:UserControl{
    private readonly Action<string> Notify;
    private readonly Func<DccGameFeelRecipe,float[],int,DccSavedAssetResult> SaveFeel;
    private readonly Action<DccGameFeelRecipe,float[],int> ApplyToTimeline;
    private readonly DccRecipeBar Bar;
    private bool UpdatingPreset;

    private readonly ComboBox PresetBox=new(){MinWidth=170};
    private readonly Image GraphImage=new(){Stretch=Stretch.Uniform};
    private readonly StackPanel ControlsPanel=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};

    private DccGameFeelRecipe Recipe=DccGameFeelRecipe.CreatePreset(DccGameFeelPreset.HeavySlash);

    internal DccGameFeelPane(
        Action<string> Notify,
        Func<string> GameDirectory,
        Func<DccGameFeelRecipe,float[],int,DccSavedAssetResult> SaveFeel,
        Action<DccGameFeelRecipe,float[],int> ApplyToTimeline){
        this.Notify=Notify;
        this.SaveFeel=SaveFeel;
        this.ApplyToTimeline=ApplyToTimeline;
        this.Bar=new DccRecipeBar("手触り",GameDirectory,"Assets/Feel",".gamefeel.json","HeavySlash",
            Json=>this.Show(DccGameFeelRecipe.ReadJson(Json)),()=>this.Show(DccGameFeelRecipe.CreatePreset(DccGameFeelPreset.HeavySlash)),Notify);

        AutomationProperties.SetName(this.PresetBox,"ゲームフィールプリセット");
        this.PresetBox.Items.Add("重斬撃 (HeavySlash)");
        this.PresetBox.Items.Add("軽連撃 (LightCombo)");
        this.PresetBox.Items.Add("ボス強打 (BossImpact)");
        this.PresetBox.Items.Add("爆発衝撃 (Explosion)");
        this.PresetBox.SelectedIndex=0;
        this.PresetBox.SelectionChanged+=(_,_)=>{
            if(this.UpdatingPreset){return;}
            var Preset=this.PresetBox.SelectedIndex switch{
                1=>DccGameFeelPreset.LightCombo,
                2=>DccGameFeelPreset.BossImpact,
                3=>DccGameFeelPreset.ExplosionShock,
                _=>DccGameFeelPreset.HeavySlash
            };
            this.Bar.MarkChanged();
            this.Show(DccGameFeelRecipe.CreatePreset(Preset));
        };

        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        TopBar.Children.Add(this.PresetBox);
        TopBar.Children.Add(Ui.Button("ok","衝撃音AI耳検査",this.CheckAudio));
        TopBar.Children.Add(Ui.Button("sound","音を聞く",()=>DccRecipeBar.Attempt(Notify,()=>{
            var Audio=DccGameFeelSimulator.SynthesizeHitAudio(this.Recipe);
            DccSoundPreview.Play(Audio.MonoPcm,Audio.SampleRate);
        })));
        TopBar.Children.Add(Ui.Button("flag","タイムラインへ登録",()=>this.Save((Audio,_)=>this.ApplyToTimeline(this.Recipe,Audio.MonoPcm,Audio.SampleRate))));
        TopBar.Children.Add(Ui.PrimaryButton("save","Assets保存",this.SaveCurrent));

        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(250)});
        Body.Children.Add(new Border{Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.GraphImage});
        var Side=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=new StackPanel{Spacing=UiScale.Gap,Children={this.Bar,this.ControlsPanel}}};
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

        this.Content=Layout;
        // 大きさが決まった後に、画面の画素数で描き直す。
        Body.SizeChanged+=(_,_)=>this.DispatcherQueue.TryEnqueue(this.RedrawCurve);
        this.RebuildSliders();
        this.RedrawCurve();
    }

    private void Show(DccGameFeelRecipe Chosen){
        this.Recipe=Chosen;
        this.UpdatingPreset=true;
        this.PresetBox.SelectedIndex=(int)Chosen.Preset;
        this.UpdatingPreset=false;
        this.RebuildSliders();
        this.RedrawCurve();
    }
    private void Edited(){
        this.Bar.MarkChanged();
        this.RedrawCurve();
    }

    private void RebuildSliders(){
        this.ControlsPanel.Children.Clear();
        this.ControlsPanel.Children.Add(Ui.Line("sliders","手触り・カメラ設定"));
        this.ControlsPanel.Children.Add(MakeSlider("ヒットストップ (f)",0,18,this.Recipe.HitstopFrames,V=>{this.Recipe.HitstopFrames=(int)Math.Round(V);this.Edited();}));
        this.ControlsPanel.Children.Add(MakeSlider("カメラシェイク (m)",0.0,0.6,this.Recipe.ShakeAmplitudeMeters,V=>{this.Recipe.ShakeAmplitudeMeters=(float)V;this.Edited();}));
        this.ControlsPanel.Children.Add(MakeSlider("揺れの速さ (Hz)",5,60,this.Recipe.ShakeFrequencyHz,V=>{this.Recipe.ShakeFrequencyHz=(float)V;this.Edited();}));
        this.ControlsPanel.Children.Add(MakeSlider("揺れの長さ (秒)",0.04,1.5,this.Recipe.ShakeDurationSeconds,V=>{this.Recipe.ShakeDurationSeconds=(float)V;this.Edited();}));
        this.ControlsPanel.Children.Add(MakeSlider("スローの長さ (秒)",0,1.5,this.Recipe.SlowMotionSeconds,V=>{this.Recipe.SlowMotionSeconds=(float)V;this.Edited();}));
        this.ControlsPanel.Children.Add(MakeSlider("スロー倍率",0.1,1.0,this.Recipe.SlowMotionScale,V=>{this.Recipe.SlowMotionScale=(float)V;this.Edited();}));
        this.ControlsPanel.Children.Add(MakeSlider("被弾フラッシュ",0.0,1.0,this.Recipe.HitFlashIntensity,V=>{this.Recipe.HitFlashIntensity=(float)V;this.Edited();}));
        this.ControlsPanel.Children.Add(MakeSlider("追従カメラ遅延 (秒)",0.02,0.4,this.Recipe.CameraFollowLagSeconds,V=>{this.Recipe.CameraFollowLagSeconds=(float)V;this.Edited();}));
    }

    private void CheckAudio(){
        var Audio=DccGameFeelSimulator.SynthesizeHitAudio(this.Recipe);
        this.SummaryText.Text=$"ゲームフィール衝撃音 AI耳検査: {(Audio.AiEarReport.Passed?"合格":"注意")} ({Audio.AiEarReport.EstimatedLoudnessLufs:0.0} LUFS / 材質 {this.Recipe.AudioMaterialTag})";
        this.Notify(this.SummaryText.Text);
    }

    private void SaveCurrent()=>this.Save((Audio,Name)=>{
        var Saved=this.SaveFeel(this.Recipe,Audio.MonoPcm,Audio.SampleRate);
        this.SummaryText.Text=$"保存しました · {Saved.RelativePath} · ゲームでは、System の引数に「in EventWriter<FeelHit> Feel」を足して「{DccGameFeelSource.CallLine(Name)}」と書きます。";
        this.Notify($"保存しました · {Saved.RelativePath}");
    });
    private void Save(Action<DccVfxAudioSynthesisResult,string> Write)=>this.Bar.Save(Name=>{
        this.Recipe.Name=Name;
        Write(DccGameFeelSimulator.SynthesizeHitAudio(this.Recipe),Name);
    });

    private void RedrawCurve(){
        const int W=480;
        const int H=280;
        var Frames=DccGameFeelSimulator.Simulate(this.Recipe,60);
        using var Bitmap=DccPreview.Bitmap(this.GraphImage,W,H);
        using var Canvas=DccPreview.Canvas(Bitmap,W);
        Canvas.Clear(new SKColor(15,14,22));

        // ヒットストップ帯
        if(this.Recipe.HitstopFrames>0){
            var BandW=(W-40f)*Math.Min(1f,this.Recipe.HitstopFrames/(float)(Frames.Count-1));
            using var HitstopBg=new SKPaint{Color=new SKColor(235,96,120,65),Style=SKPaintStyle.Fill};
            Canvas.DrawRect(20,24,BandW,H-48,HitstopBg);
        }

        // シェイク波形（紫）＋タイムスケール曲線（緑）
        using var ShakePaint=new SKPaint{Color=new SKColor(168,128,255),StrokeWidth=2.4f,Style=SKPaintStyle.Stroke,IsAntialias=true};
        using var ScalePaint=new SKPaint{Color=new SKColor(102,226,158),StrokeWidth=2.2f,Style=SKPaintStyle.Stroke,IsAntialias=true};
        var ShakePath=new SKPathBuilder();
        using var FlashPaint=new SKPaint{Color=new SKColor(245,245,250),StrokeWidth=2f,Style=SKPaintStyle.Stroke,IsAntialias=true};
        using var LagPaint=new SKPaint{Color=new SKColor(255,190,92),StrokeWidth=2f,Style=SKPaintStyle.Stroke,IsAntialias=true};
        var ScalePath=new SKPathBuilder();
        var FlashPath=new SKPathBuilder();
        var LagPath=new SKPathBuilder();
        for(var I=0;I<Frames.Count;I++){
            var X=20f+(W-40f)*(I/(float)(Frames.Count-1));
            var Sy=H*0.5f-Frames[I].CameraOffsetX*(H*0.75f);
            var Ty=H-32f-Frames[I].TimeScale*(H-72f);
            var Fy=H-32f-Frames[I].FlashAlpha*(H-72f);
            // 遅れは、つまみの最大（0.4 秒）で上の端になる。
            var Ly=H-32f-Math.Min(1f,Frames[I].CameraLagSeconds/0.4f)*(H-72f);
            if(I==0){ShakePath.MoveTo(X,Sy);ScalePath.MoveTo(X,Ty);FlashPath.MoveTo(X,Fy);LagPath.MoveTo(X,Ly);}
            else{ShakePath.LineTo(X,Sy);ScalePath.LineTo(X,Ty);FlashPath.LineTo(X,Fy);LagPath.LineTo(X,Ly);}
        }
        using var Sp=ShakePath.Detach();
        using var Tp=ScalePath.Detach();
        using var Fp=FlashPath.Detach();
        using var Lp=LagPath.Detach();
        Canvas.DrawPath(Fp,FlashPaint);
        Canvas.DrawPath(Lp,LagPaint);
        Canvas.DrawPath(Tp,ScalePaint);
        Canvas.DrawPath(Sp,ShakePaint);

        using var Font=StudioPage.MakeUiFont(12.5f);
        using var Txt=new SKPaint{Color=new SKColor(232,230,244),IsAntialias=true};
        Canvas.DrawText($"1 秒の変化　赤帯: 止め / 紫: 揺れ / 緑: 時間の速さ / 白: 光り / 橙: カメラの遅れ",20,18,SKTextAlign.Left,Font,Txt);

        this.GraphImage.Source=StudioPage.ToBitmap(Bitmap);
        this.SummaryText.Text=$"ゲームフィール ({this.Recipe.Name}) · ヒットストップ {this.Recipe.HitstopFrames}f / シェイク {this.Recipe.ShakeAmplitudeMeters:0.00}m / スロー x{this.Recipe.SlowMotionScale:0.00} / 追従遅延 {this.Recipe.CameraFollowLagSeconds:0.00}s";
    }

    private static StackPanel MakeSlider(string Label,double Min,double Max,double Value,Action<double> Changed){
        var Box=new StackPanel{Spacing=UiScale.Gap};
        var Text=new TextBlock{Text=$"{Label}: {Value:0.##}",Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small};
        var S=new Slider{Minimum=Min,Maximum=Max,StepFrequency=(Max-Min)/20.0,Value=Value};
        AutomationProperties.SetName(S,Label);
        S.ValueChanged+=(_,A)=>{Text.Text=$"{Label}: {A.NewValue:0.##}";Changed(A.NewValue);};
        Box.Children.Add(Text);
        Box.Children.Add(S);
        return Box;
    }
}
