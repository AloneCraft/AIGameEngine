using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>
/// 時刻と天候（太陽・霧・雲・にじみ・露出・雨）を選び、シーンの標準の部品として置く。
/// つまみを動かすと 3D 画面にも出る。開いただけでは変えず、閉じるとシーンの値に戻る。
/// </summary>
internal sealed class DccLookdevPane:UserControl{
    private readonly Action<string> Notify;
    private readonly Action<DccLookdevSettings> ApplyToViewport;
    private readonly Action<DccLookdevSettings> RegisterTimelineKeys;
    private readonly Action<IReadOnlyList<DccLookdevSettings>> BranchPresetsToMultiverse;
    private readonly Func<DccLookdevSettings,(DccSavedAssetResult Saved,bool Placed)> SaveLookdev;
    private readonly DccRecipeBar Bar;

    private readonly Image PreviewImage=new(){Stretch=Stretch.Uniform};
    private readonly StackPanel ControlsPanel=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};

    private DccLookdevSettings Settings=DccLookdevSettings.CreatePreset(DccTimeOfDayPreset.Sunset);

    internal DccLookdevPane(
        Action<string> Notify,
        Func<string> GameDirectory,
        Action<DccLookdevSettings> ApplyToViewport,
        Action<DccLookdevSettings> RegisterTimelineKeys,
        Action<IReadOnlyList<DccLookdevSettings>> BranchPresetsToMultiverse,
        Func<DccLookdevSettings,(DccSavedAssetResult Saved,bool Placed)> SaveLookdev){
        this.Notify=Notify;
        this.ApplyToViewport=ApplyToViewport;
        this.RegisterTimelineKeys=RegisterTimelineKeys;
        this.BranchPresetsToMultiverse=BranchPresetsToMultiverse;
        this.SaveLookdev=SaveLookdev;
        this.Bar=new DccRecipeBar("天候",GameDirectory,"Assets/Lookdev",".lookdev.json","GoldenSunset",
            Json=>this.Show(DccLookdevSettings.ReadJson(Json)),()=>this.Show(DccLookdevSettings.CreatePreset(DccTimeOfDayPreset.Sunset)),Notify);

        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        TopBar.Children.Add(Ui.Button("light","朝",()=>this.ApplyPreset(DccTimeOfDayPreset.Morning)));
        TopBar.Children.Add(Ui.Button("light","昼",()=>this.ApplyPreset(DccTimeOfDayPreset.Noon)));
        TopBar.Children.Add(Ui.Button("sky","夕景",()=>this.ApplyPreset(DccTimeOfDayPreset.Sunset)));
        TopBar.Children.Add(Ui.Button("material","雨夜",()=>this.ApplyPreset(DccTimeOfDayPreset.RainyNight)));
        TopBar.Children.Add(Ui.Button("flow","3案をマルチバース比較",()=>{
            this.BranchPresetsToMultiverse([
                DccLookdevSettings.CreatePreset(DccTimeOfDayPreset.Noon,"昼案_Noon"),
                DccLookdevSettings.CreatePreset(DccTimeOfDayPreset.Sunset,"夕景案_Sunset"),
                DccLookdevSettings.CreatePreset(DccTimeOfDayPreset.RainyNight,"雨夜案_RainyNight")
            ]);
        }));
        TopBar.Children.Add(Ui.Button("key","タイムラインへキー登録",()=>DccRecipeBar.Attempt(Notify,()=>this.RegisterTimelineKeys(this.Settings))));
        TopBar.Children.Add(Ui.PrimaryButton("save","Assets保存",this.SaveCurrent));

        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(260)});
        Body.Children.Add(new Border{
            Background=Ui.Brush("UiVoid"),
            BorderBrush=Ui.Brush("UiHover"),
            BorderThickness=new Thickness(1),
            Child=this.PreviewImage
        });
        var Side=new ScrollViewer{
            Background=Ui.Brush("UiPanel"),
            Padding=new Thickness(1),
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            Content=new StackPanel{Spacing=UiScale.Gap,Children={this.Bar,this.ControlsPanel}}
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

        this.Content=Layout;
        // 大きさが決まった後に、画面の画素数で描き直す。
        Body.SizeChanged+=(_,_)=>this.DispatcherQueue.TryEnqueue(this.Draw);
        this.RebuildSliders();
        this.Draw();
    }

    /// <summary>設定を画面に入れ、3D 画面にも出す。</summary>
    internal void Show(DccLookdevSettings Chosen){
        this.Settings=Chosen;
        this.RebuildSliders();
        this.EvaluateAndDraw();
    }
    private void ApplyPreset(DccTimeOfDayPreset Preset){
        this.Bar.MarkChanged();
        this.Show(DccLookdevSettings.CreatePreset(Preset));
    }
    private void SaveCurrent()=>this.Bar.Save(Name=>{
        this.Settings.Name=Name;
        var (Saved,Placed)=this.SaveLookdev(this.Settings);
        var Where="開いているシーンがないので、シーンには置いていません。";
        if(Placed){Where="シーンの太陽・空・霧・雲・露出に入れました。Ctrl+S でシーンも保存してください。";}
        this.SummaryText.Text=$"保存しました · {Saved.RelativePath} · {Where}";
        this.Notify(this.SummaryText.Text);
    });

    private void RebuildSliders(){
        this.ControlsPanel.Children.Clear();
        this.ControlsPanel.Children.Add(Ui.Line("sky",$"大気・天候（{this.Settings.Preset}）"));
        this.ControlsPanel.Children.Add(MakeSlider("時刻 (0-24h)",0,24,this.Settings.HourOfDay,V=>{this.Settings.HourOfDay=(float)V;this.Edited();}));
        this.ControlsPanel.Children.Add(MakeSlider("太陽方位 (°)",0,360,this.Settings.SunAzimuthDegrees,V=>{this.Settings.SunAzimuthDegrees=(float)V;this.Edited();}));
        this.ControlsPanel.Children.Add(MakeSlider("霧の濃さ",0,1,this.Settings.FogDensity,V=>{this.Settings.FogDensity=(float)V;this.Edited();}));
        this.ControlsPanel.Children.Add(MakeSlider("雲量",0,1,this.Settings.CloudCoverage,V=>{this.Settings.CloudCoverage=(float)V;this.Edited();}));
        this.ControlsPanel.Children.Add(MakeSlider("光のにじみ",0,1.5,this.Settings.BloomIntensity,V=>{this.Settings.BloomIntensity=(float)V;this.Edited();}));
        this.ControlsPanel.Children.Add(MakeSlider("露出 (EV)",-2.0,2.0,this.Settings.ExposureEv,V=>{this.Settings.ExposureEv=(float)V;this.Edited();}));
        this.ControlsPanel.Children.Add(MakeSlider("雨の強さ",0,1,this.Settings.RainIntensity,V=>{this.Settings.RainIntensity=(float)V;this.Edited();}));
    }

    private void Edited(){
        this.Bar.MarkChanged();
        this.EvaluateAndDraw();
    }
    private void EvaluateAndDraw(){
        this.ApplyToViewport(this.Settings);
        this.Draw();
    }
    private void Draw(){
        var Eval=DccLookdevDirector.EvaluateAtmosphere(this.Settings);
        const int W=480;
        const int H=300;
        using var Bitmap=DccPreview.Bitmap(this.PreviewImage,W,H);
        using var Canvas=DccPreview.Canvas(Bitmap,W);

        var Zenith=new SKColor(Eval.SkyZenithSrgb.R,Eval.SkyZenithSrgb.G,Eval.SkyZenithSrgb.B);
        var Horizon=new SKColor(Eval.SkyHorizonSrgb.R,Eval.SkyHorizonSrgb.G,Eval.SkyHorizonSrgb.B);
        using(var SkyPaint=new SKPaint{
            Shader=SKShader.CreateLinearGradient(new SKPoint(0,0),new SKPoint(0,H*0.72f),[Zenith,Horizon],SKShaderTileMode.Clamp)
        }){
            Canvas.DrawRect(0,0,W,H*0.72f,SkyPaint);
        }

        // 太陽（HDR ブルーム円付き）
        var SunX=W*(0.15f+0.70f*(this.Settings.SunAzimuthDegrees/360f));
        var SunY=H*0.68f-Math.Clamp(Eval.SunElevationDegrees/72f,-0.2f,1f)*H*0.56f;
        var SunColor=new SKColor(Eval.SunSrgb.R,Eval.SunSrgb.G,Eval.SunSrgb.B);
        if(Eval.SunElevationDegrees>-8f){
            using var Glow=new SKPaint{Color=SunColor.WithAlpha((byte)Math.Clamp(40+this.Settings.BloomIntensity*90,20,160)),IsAntialias=true};
            Canvas.DrawCircle(SunX,SunY,24f+this.Settings.BloomIntensity*24f,Glow);
            using var Disc=new SKPaint{Color=SunColor,IsAntialias=true};
            Canvas.DrawCircle(SunX,SunY,12f,Disc);
        }

        // 雲レイヤー
        var CloudAlpha=(byte)Math.Clamp(this.Settings.CloudCoverage*165f,0f,180f);
        if(CloudAlpha>8){
            using var CloudPaint=new SKPaint{Color=Horizon.WithAlpha(CloudAlpha),IsAntialias=true};
            for(var I=0;I<6;I++){
                var Cx=50f+I*78f;
                var Cy=56f+(I%2)*28f;
                Canvas.DrawOval(Cx,Cy,52f,14f,CloudPaint);
            }
        }

        // 山シルエット＆地面
        using var MtnPaint=new SKPaint{Color=new SKColor(22,24,34),Style=SKPaintStyle.Fill,IsAntialias=true};
        var Mtn=new SKPathBuilder();
        Mtn.MoveTo(0,H*0.72f);
        Mtn.LineTo(W*0.22f,H*0.52f);
        Mtn.LineTo(W*0.44f,H*0.66f);
        Mtn.LineTo(W*0.68f,H*0.48f);
        Mtn.LineTo(W,H*0.68f);
        Mtn.LineTo(W,H);
        Mtn.LineTo(0,H);
        Mtn.Close();
        using var MtnPath=Mtn.Detach();
        Canvas.DrawPath(MtnPath,MtnPaint);

        // 霧の帯
        var FogAlpha=(byte)Math.Clamp(this.Settings.FogDensity*170f,0f,180f);
        if(FogAlpha>6){
            using var FogPaint=new SKPaint{
                Shader=SKShader.CreateLinearGradient(new SKPoint(0,H*0.55f),new SKPoint(0,H*0.82f),[Horizon.WithAlpha(0),Horizon.WithAlpha(FogAlpha)],SKShaderTileMode.Clamp)
            };
            Canvas.DrawRect(0,H*0.55f,W,H*0.27f,FogPaint);
        }

        // 雨線
        if(this.Settings.RainIntensity>0.05f){
            using var RainPaint=new SKPaint{Color=new SKColor(180,210,245,(byte)(90*this.Settings.RainIntensity)),StrokeWidth=1.2f,IsAntialias=true};
            var Drops=(int)(45*this.Settings.RainIntensity);
            for(var I=0;I<Drops;I++){
                var Rx=(I*37)%W;
                var Ry=(I*53)%(H-20);
                Canvas.DrawLine(Rx,Ry,Rx-6,Ry+18,RainPaint);
            }
        }

        this.PreviewImage.Source=StudioPage.ToBitmap(Bitmap);
        var RainNote=this.Settings.RainIntensity>=0.02f?" · 雨は、保存してゲームを動かすと降ります":"";
        this.SummaryText.Text=$"{this.Settings.HourOfDay:0.0} 時 / 太陽の高さ {Eval.SunElevationDegrees:0.0}° / 太陽の強さ {Eval.SunIntensity:0.00} / 霧 {this.Settings.FogDensity:0.00} / 露出 {this.Settings.ExposureEv:+0.0;-0.0;0.0} EV · 左の絵は見本です{RainNote}";
    }

    private static StackPanel MakeSlider(string Label,double Min,double Max,double Value,Action<double> Changed){
        var Box=new StackPanel{Spacing=UiScale.Gap};
        var Text=new TextBlock{Text=$"{Label}: {Value:0.##}",Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small};
        var Slider=new Slider{Minimum=Min,Maximum=Max,StepFrequency=(Max-Min)/24.0,Value=Value};
        AutomationProperties.SetName(Slider,Label);
        Slider.ValueChanged+=(_,A)=>{Text.Text=$"{Label}: {A.NewValue:0.##}";Changed(A.NewValue);};
        Box.Children.Add(Text);
        Box.Children.Add(Slider);
        return Box;
    }
}
