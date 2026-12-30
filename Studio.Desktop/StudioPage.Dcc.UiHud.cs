using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>
/// #1 ゲーム内 UI / HUD＆UI モーションデザイナー（.cgeui / .cgeuitheme / 操作音 SE 同時出力）。
/// PC 横画面 (16:9) / スマホ縦画面 (9:16) 切替・セーフエリア監査・UI モーション確認を提供する。
/// </summary>
internal sealed class DccUiHudPane:UserControl{
    private readonly Action<string> Notify;
    private readonly Func<DccUiHudRecipe,DccUiAudioResult,DccSavedAssetResult> SaveUiHud;

    private readonly ComboBox PresetBox=new(){MinWidth=170};
    private readonly ToggleButton PortraitToggle=new();
    private readonly Image PreviewImage=new(){Stretch=Stretch.Uniform};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};

    private DccUiHudRecipe Recipe=DccUiHudRecipe.CreatePreset(DccUiPreset.TitleScreen);
    private bool PortraitMode;

    internal DccUiHudPane(Action<string> Notify,Func<DccUiHudRecipe,DccUiAudioResult,DccSavedAssetResult> SaveUiHud){
        this.Notify=Notify;
        this.SaveUiHud=SaveUiHud;

        AutomationProperties.SetName(this.PresetBox,"UIプリセット");
        this.PresetBox.Items.Add("タイトル画面 (Title)");
        this.PresetBox.Items.Add("アクション HUD (ActionHud)");
        this.PresetBox.Items.Add("会話ウィンドウ (Dialogue)");
        this.PresetBox.Items.Add("インベントリ (Inventory)");
        this.PresetBox.SelectedIndex=0;
        this.PresetBox.SelectionChanged+=(_,_)=>{
            var Preset=this.PresetBox.SelectedIndex switch{
                1=>DccUiPreset.ActionHud,
                2=>DccUiPreset.DialogueWindow,
                3=>DccUiPreset.InventoryMenu,
                _=>DccUiPreset.TitleScreen
            };
            this.Recipe=DccUiHudRecipe.CreatePreset(Preset);
            this.RedrawPreview();
        };

        Ui.SetIcon(this.PortraitToggle,"phone");
        Ui.SetLabel(this.PortraitToggle,"スマホ縦 9:16");
        AutomationProperties.SetName(this.PortraitToggle,"スマホ縦 9:16");
        this.PortraitToggle.Click+=(_,_)=>{
            this.PortraitMode=this.PortraitToggle.IsChecked==true;
            this.RedrawPreview();
        };

        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        TopBar.Children.Add(this.PresetBox);
        TopBar.Children.Add(this.PortraitToggle);
        TopBar.Children.Add(Ui.Button("ok","操作音AI耳検査",this.CheckUiSounds));
        TopBar.Children.Add(Ui.PrimaryButton("save",".cgeui＋SEをAssets保存",this.SaveCurrentUi));

        var Options=new StackPanel{Spacing=UiScale.Gap};
        Options.Children.Add(Ui.Line("sliders","UI 見た目＆操作音設定"));
        Options.Children.Add(MakeSlider("決定音ピッチ (Hz)",300,1200,this.Recipe.ClickSoundPitchHz,V=>this.Recipe.ClickSoundPitchHz=(float)V));
        Options.Children.Add(MakeSlider("キャンセル音ピッチ (Hz)",180,700,this.Recipe.CancelSoundPitchHz,V=>this.Recipe.CancelSoundPitchHz=(float)V));
        Options.Children.Add(new TextBlock{
            Text="保存すると AIGameEngine 本体 Runtime.Ui がそのまま読み込める .cgeui / .cgeuitheme と決定・キャンセル WAV を一括出力します。",
            Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextWrapping=TextWrapping.Wrap
        });

        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(250)});
        Body.Children.Add(new Border{Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.PreviewImage});
        var Side=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(8),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=Options};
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
        this.RedrawPreview();
    }

    private void CheckUiSounds(){
        var Sounds=DccUiHudEngine.SynthesizeUiSounds(this.Recipe);
        var Ok=Sounds.ConfirmEar.Passed&&Sounds.CancelEar.Passed;
        this.SummaryText.Text=$"UI 操作音 AI耳検査: {(Ok?"合格":"注意")} · 決定音 {Sounds.ConfirmEar.EstimatedLoudnessLufs:0.0} LUFS / キャンセル音 {Sounds.CancelEar.EstimatedLoudnessLufs:0.0} LUFS";
        this.Notify(this.SummaryText.Text);
    }

    private void SaveCurrentUi(){
        var Sounds=DccUiHudEngine.SynthesizeUiSounds(this.Recipe);
        var Saved=this.SaveUiHud(this.Recipe,Sounds);
        this.SummaryText.Text=$"UI/HUD 保存完了 · {Saved.RelativePath} + {string.Join(" + ",Saved.SidecarRelativePaths)}";
        this.Notify($"ゲーム内 UI を保存しました · {Saved.RelativePath}");
    }

    private void RedrawPreview(){
        var W=this.PortraitMode?270:480;
        var H=this.PortraitMode?440:270;
        using var Bitmap=new SKBitmap(new SKImageInfo(W,H,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var Canvas=new SKCanvas(Bitmap);
        Canvas.Clear(new SKColor(18,16,28));

        // セーフエリア枠
        var SafeX=W*(this.PortraitMode?0.05f:0.04f);
        var SafeY=H*(this.PortraitMode?0.06f:0.04f);
        using var SafePaint=new SKPaint{Color=new SKColor(112,214,162,150),StrokeWidth=1.5f,Style=SKPaintStyle.Stroke};
        Canvas.DrawRect(SafeX,SafeY,W-SafeX*2,H-SafeY*2,SafePaint);

        var (Ar,Ag,Ab)=DccAiCommandService.ParseHexColor(this.Recipe.AccentHex);
        var Accent=new SKColor(Ar,Ag,Ab);
        using var ItemFill=new SKPaint{Color=Accent.WithAlpha(210),Style=SKPaintStyle.Fill,IsAntialias=true};
        using var TextBg=new SKPaint{Color=new SKColor(34,30,48,220),Style=SKPaintStyle.Fill,IsAntialias=true};
        using var BorderPaint=new SKPaint{Color=Accent,StrokeWidth=1.5f,Style=SKPaintStyle.Stroke,IsAntialias=true};
        using var TextPaint=new SKPaint{Color=new SKColor(245,244,252),IsAntialias=true};
        using var Font=StudioPage.MakeUiFont(13f);

        foreach(var Elem in this.Recipe.Elements){
            var Ew=Elem.WidthRatio*W;
            var Eh=Elem.HeightRatio*H;
            var Ex=Elem.AnchorX*W-Ew*0.5f;
            var Ey=Elem.AnchorY*H-Eh*0.5f;
            var Rect=new SKRect(Ex,Ey,Ex+Ew,Ey+Eh);
            Canvas.DrawRoundRect(Rect,6f,6f,Elem.Kind=="item"?ItemFill:TextBg);
            Canvas.DrawRoundRect(Rect,6f,6f,BorderPaint);
            Canvas.DrawText(Elem.Text,Rect.MidX,Rect.MidY+5f,SKTextAlign.Center,Font,TextPaint);
        }

        this.PreviewImage.Source=StudioPage.ToBitmap(Bitmap);
        var Audit=DccUiHudEngine.AuditSafeArea(this.Recipe,this.PortraitMode);
        this.SummaryText.Text=$"UI プレビュー ({this.Recipe.Name} / {(this.PortraitMode?"スマホ縦 9:16":"PC横 16:9")}) · 部品 {this.Recipe.Elements.Count} 個 · セーフエリア:{(Audit.Passed?"合格":string.Join(" / ",Audit.Issues))}";
    }

    private static StackPanel MakeSlider(string Label,double Min,double Max,double Value,Action<double> Changed){
        var Box=new StackPanel{Spacing=2};
        var Text=new TextBlock{Text=$"{Label}: {Value:0}",Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small};
        var S=new Slider{Minimum=Min,Maximum=Max,StepFrequency=(Max-Min)/20.0,Value=Value};
        AutomationProperties.SetName(S,Label);
        S.ValueChanged+=(_,A)=>{Text.Text=$"{Label}: {A.NewValue:0}";Changed(A.NewValue);};
        Box.Children.Add(Text);
        Box.Children.Add(S);
        return Box;
    }
}
