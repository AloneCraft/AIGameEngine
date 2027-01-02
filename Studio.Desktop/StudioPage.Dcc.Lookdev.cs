using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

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
        this.Bar=new DccRecipeBar(T("天候","Weather","Clima","天气","날씨"),GameDirectory,"Assets/Lookdev",".lookdev.json","GoldenSunset",
            Json=>this.Show(DccLookdevSettings.ReadJson(Json)),()=>this.Show(DccLookdevSettings.CreatePreset(DccTimeOfDayPreset.Sunset)),Notify);

        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        TopBar.Children.Add(Ui.Button("light",T("朝","Morning","Mañana","早晨","아침"),()=>this.ApplyPreset(DccTimeOfDayPreset.Morning)));
        TopBar.Children.Add(Ui.Button("light",T("昼","Noon","Mediodía","中午","낮"),()=>this.ApplyPreset(DccTimeOfDayPreset.Noon)));
        TopBar.Children.Add(Ui.Button("sky",T("夕景","Sunset","Atardecer","黄昏","노을"),()=>this.ApplyPreset(DccTimeOfDayPreset.Sunset)));
        TopBar.Children.Add(Ui.Button("material",T("雨夜","Rainy night","Noche lluviosa","雨夜","비 오는 밤"),()=>this.ApplyPreset(DccTimeOfDayPreset.RainyNight)));
        TopBar.Children.Add(Ui.Button("flow",T("3案をマルチバース比較","Compare 3 variants","Comparar 3 variantes","3 个方案分支比较","3개 안 비교"),()=>{
            this.BranchPresetsToMultiverse([
                DccLookdevSettings.CreatePreset(DccTimeOfDayPreset.Noon,T("昼案_Noon","Day_Noon","Dia_Noon","白天方案_Noon","낮안_Noon")),
                DccLookdevSettings.CreatePreset(DccTimeOfDayPreset.Sunset,T("夕景案_Sunset","Dusk_Sunset","Atardecer_Sunset","黄昏方案_Sunset","석양안_Sunset")),
                DccLookdevSettings.CreatePreset(DccTimeOfDayPreset.RainyNight,T("雨夜案_RainyNight","RainyNight_RainyNight","NocheLluviosa_RainyNight","雨夜方案_RainyNight","비오는밤안_RainyNight"))
            ]);
        }));
        TopBar.Children.Add(Ui.Button("key",T("タイムラインへキー登録","Key to timeline","Registrar en la línea","记录到时间轴","타임라인에 키 등록"),()=>DccRecipeBar.Attempt(Notify,()=>this.RegisterTimelineKeys(this.Settings))));
        TopBar.Children.Add(Ui.PrimaryButton("save",T("Assets保存","Save to Assets","Guardar en Assets","保存到 Assets","Assets에 저장"),this.SaveCurrent));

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
        var Where=T("開いているシーンがないので、シーンには置いていません。","No scene is open, so nothing was placed.","No hay escena abierta; no se colocó.","没有打开的场景，因此未放入场景。","열린 씬이 없어 씬에 배치하지 않았습니다.");
        if(Placed){Where=T("シーンの太陽・空・霧・雲・露出に入れました。Ctrl+S でシーンも保存してください。","Applied to the scene's sun, sky, fog, clouds and exposure. Press Ctrl+S to save the scene too.","Aplicado al sol, cielo, niebla, nubes y exposición de la escena. Guarda la escena con Ctrl+S.","已写入场景的太阳、天空、雾、云和曝光。请按 Ctrl+S 同时保存场景。","씬의 태양·하늘·안개·구름·노출에 넣었습니다. Ctrl+S로 씬도 저장하세요.");}
        this.SummaryText.Text=T($"保存しました · {Saved.RelativePath} · {Where}",$"Saved · {Saved.RelativePath} · {Where}",$"Guardado · {Saved.RelativePath} · {Where}",$"已保存 · {Saved.RelativePath} · {Where}",$"저장했습니다 · {Saved.RelativePath} · {Where}");
        this.Notify(this.SummaryText.Text);
    });

    private void RebuildSliders(){
        this.ControlsPanel.Children.Clear();
        this.ControlsPanel.Children.Add(Ui.Line("sky",T($"大気・天候（{this.Settings.Preset}）",$"Atmosphere and weather ({this.Settings.Preset})",$"Atmósfera y clima ({this.Settings.Preset})",$"大气与天气（{this.Settings.Preset}）",$"대기·날씨({this.Settings.Preset})")));
        this.ControlsPanel.Children.Add(MakeSlider(T("時刻 (0-24h)","Time of day (0-24h)","Hora (0-24h)","时刻 (0-24h)","시각 (0-24h)"),0,24,this.Settings.HourOfDay,V=>{this.Settings.HourOfDay=(float)V;this.Edited();}));
        this.ControlsPanel.Children.Add(MakeSlider(T("太陽方位 (°)","Sun azimuth (°)","Azimut solar (°)","太阳方位 (°)","태양 방위 (°)"),0,360,this.Settings.SunAzimuthDegrees,V=>{this.Settings.SunAzimuthDegrees=(float)V;this.Edited();}));
        this.ControlsPanel.Children.Add(MakeSlider(T("霧の濃さ","Fog density","Densidad de niebla","雾浓度","안개 농도"),0,1,this.Settings.FogDensity,V=>{this.Settings.FogDensity=(float)V;this.Edited();}));
        this.ControlsPanel.Children.Add(MakeSlider(T("雲量","Cloud cover","Nubosidad","云量","구름 양"),0,1,this.Settings.CloudCoverage,V=>{this.Settings.CloudCoverage=(float)V;this.Edited();}));
        this.ControlsPanel.Children.Add(MakeSlider(T("光のにじみ","Bloom","Resplandor","光晕","블룸"),0,1.5,this.Settings.BloomIntensity,V=>{this.Settings.BloomIntensity=(float)V;this.Edited();}));
        this.ControlsPanel.Children.Add(MakeSlider(T("露出 (EV)","Exposure (EV)","Exposición (EV)","曝光 (EV)","노출 (EV)"),-2.0,2.0,this.Settings.ExposureEv,V=>{this.Settings.ExposureEv=(float)V;this.Edited();}));
        this.ControlsPanel.Children.Add(MakeSlider(T("雨の強さ","Rain intensity","Intensidad de lluvia","雨量","비 세기"),0,1,this.Settings.RainIntensity,V=>{this.Settings.RainIntensity=(float)V;this.Edited();}));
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
        var RainNote=this.Settings.RainIntensity>=0.02f?T(" · 雨は、保存してゲームを動かすと降ります"," · Rain falls once saved and the game runs"," · La lluvia se ve al guardar y ejecutar el juego"," · 保存并运行游戏后才会下雨"," · 비는 저장하고 게임을 실행하면 내립니다"):"";
        this.SummaryText.Text=T($"{this.Settings.HourOfDay:0.0} 時 / 太陽の高さ {Eval.SunElevationDegrees:0.0}° / 太陽の強さ {Eval.SunIntensity:0.00} / 霧 {this.Settings.FogDensity:0.00} / 露出 {this.Settings.ExposureEv:+0.0;-0.0;0.0} EV · 左の絵は見本です{RainNote}",$"{this.Settings.HourOfDay:0.0} h / sun elevation {Eval.SunElevationDegrees:0.0}° / sun intensity {Eval.SunIntensity:0.00} / fog {this.Settings.FogDensity:0.00} / exposure {this.Settings.ExposureEv:+0.0;-0.0;0.0} EV · The left image is a sample{RainNote}",$"{this.Settings.HourOfDay:0.0} h / altura solar {Eval.SunElevationDegrees:0.0}° / intensidad {Eval.SunIntensity:0.00} / niebla {this.Settings.FogDensity:0.00} / exposición {this.Settings.ExposureEv:+0.0;-0.0;0.0} EV · La imagen izquierda es una muestra{RainNote}",$"{this.Settings.HourOfDay:0.0} 时 / 太阳高度 {Eval.SunElevationDegrees:0.0}° / 太阳强度 {Eval.SunIntensity:0.00} / 雾 {this.Settings.FogDensity:0.00} / 曝光 {this.Settings.ExposureEv:+0.0;-0.0;0.0} EV · 左图为示意{RainNote}",$"{this.Settings.HourOfDay:0.0}시 / 태양 높이 {Eval.SunElevationDegrees:0.0}° / 태양 세기 {Eval.SunIntensity:0.00} / 안개 {this.Settings.FogDensity:0.00} / 노출 {this.Settings.ExposureEv:+0.0;-0.0;0.0} EV · 왼쪽 그림은 예시입니다{RainNote}");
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
