using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>
/// #1 ゲーム内 UI / HUD デザイナー＋#3 多言語ローカライズ＆UI 文字あふれ自動検査ワークスペース。
/// </summary>
internal sealed class DccUiHudPane:UserControl{
    private readonly Action<string> Notify;
    private readonly Func<DccUiHudRecipe,DccUiAudioResult,DccSavedAssetResult> SaveUiHud;
    private readonly Func<DccLocalizationRecipe,DccSavedAssetResult>? SaveLocalization;

    private readonly ToggleButton UiTab=new(),LocaleTab=new();
    private readonly ComboBox PresetBox=new(){MinWidth=170};
    private readonly ToggleButton PortraitToggle=new();
    private readonly Image PreviewImage=new(){Stretch=Stretch.Uniform};
    private readonly ScrollViewer LocaleListScroll=new(){Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Visibility=Visibility.Collapsed};
    private readonly StackPanel LocaleList=new(){Spacing=UiScale.Gap};
    private readonly StackPanel SidePanel=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};

    private DccUiHudRecipe Recipe=DccUiHudRecipe.CreatePreset(DccUiPreset.TitleScreen);
    private readonly DccLocalizationRecipe LocaleRecipe=DccLocalizationRecipe.CreateDefault("GameStrings");
    private bool PortraitMode;
    private bool LocalizationMode;

    internal DccUiHudPane(
        Action<string> Notify,
        Func<DccUiHudRecipe,DccUiAudioResult,DccSavedAssetResult> SaveUiHud,
        Func<DccLocalizationRecipe,DccSavedAssetResult>? SaveLocalization=null){
        this.Notify=Notify;
        this.SaveUiHud=SaveUiHud;
        this.SaveLocalization=SaveLocalization;

        Ui.SetIcon(this.UiTab,"panel");Ui.SetLabel(this.UiTab,"UIレイアウト");
        AutomationProperties.SetName(this.UiTab,"UIレイアウト");
        this.UiTab.Click+=(_,_)=>this.SetLocalizationMode(false);

        Ui.SetIcon(this.LocaleTab,"chat");Ui.SetLabel(this.LocaleTab,"多言語・文字あふれ");
        AutomationProperties.SetName(this.LocaleTab,"多言語・文字あふれ");
        this.LocaleTab.Click+=(_,_)=>this.SetLocalizationMode(true);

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
        TopBar.Children.Add(this.UiTab);
        TopBar.Children.Add(this.LocaleTab);
        TopBar.Children.Add(this.PresetBox);
        TopBar.Children.Add(this.PortraitToggle);
        TopBar.Children.Add(Ui.Button("ok","操作音AI耳検査",this.CheckUiSounds));
        TopBar.Children.Add(Ui.PrimaryButton("save",".cgeui＋SEをAssets保存",this.SaveCurrentUi));

        this.LocaleListScroll.Content=this.LocaleList;
        var MainHost=new Grid();
        MainHost.Children.Add(new Border{Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.PreviewImage});
        MainHost.Children.Add(this.LocaleListScroll);

        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(260)});
        Body.Children.Add(MainHost);
        var Side=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=this.SidePanel};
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
        this.SetLocalizationMode(false);
    }

    internal void SetLocalizationMode(bool Enabled){
        this.LocalizationMode=Enabled;
        this.UiTab.IsChecked=!Enabled;
        this.LocaleTab.IsChecked=Enabled;
        this.PreviewImage.Visibility=Enabled?Visibility.Collapsed:Visibility.Visible;
        this.LocaleListScroll.Visibility=Enabled?Visibility.Visible:Visibility.Collapsed;
        this.RebuildSidePanel();
        if(Enabled){this.RefreshLocalization();}
        else{this.RedrawPreview();}
    }

    private void RebuildSidePanel(){
        this.SidePanel.Children.Clear();
        if(this.LocalizationMode){
            this.SidePanel.Children.Add(Ui.Line("chat","多言語＆文字あふれ監査"));
            this.SidePanel.Children.Add(MakeSlider("基準フォント (px)",12,24,this.LocaleRecipe.FontSizePx,V=>{this.LocaleRecipe.FontSizePx=(float)V;this.RefreshLocalization();}));
            this.SidePanel.Children.Add(Ui.Button("spark","文字あふれを自動短縮",()=>{
                var Fixed=DccLocalizationEngine.AutoFixOverflows(this.LocaleRecipe);
                this.RefreshLocalization();
                this.Notify($"文字あふれ {Fixed} 件を自動短縮しました");
            }));
            this.SidePanel.Children.Add(Ui.PrimaryButton("save","辞書JSON＋CSVをAssets保存",()=>{
                if(this.SaveLocalization is { } Save){
                    var Saved=Save(this.LocaleRecipe);
                    this.SummaryText.Text=$"ローカライズ辞書保存完了 · {Saved.RelativePath} + {string.Join(", ",Saved.SidecarRelativePaths)}";
                    this.Notify($"ローカライズ辞書を保存しました · {Saved.RelativePath}");
                }
            }));
            this.SidePanel.Children.Add(new TextBlock{
                Text="PC (16:9) とスマホ (9:16) の枠幅に対して ja / en / zh / ko の文字あふれを自動検出し、会話字幕の表示尺も話速から再計算します。",
                Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextWrapping=TextWrapping.Wrap
            });
            return;
        }
        this.SidePanel.Children.Add(Ui.Line("sliders","UI 見た目＆操作音設定"));
        this.SidePanel.Children.Add(MakeSlider("決定音ピッチ (Hz)",300,1200,this.Recipe.ClickSoundPitchHz,V=>this.Recipe.ClickSoundPitchHz=(float)V));
        this.SidePanel.Children.Add(MakeSlider("キャンセル音ピッチ (Hz)",180,700,this.Recipe.CancelSoundPitchHz,V=>this.Recipe.CancelSoundPitchHz=(float)V));
        this.SidePanel.Children.Add(new TextBlock{
            Text="保存すると AIGameEngine 本体 Runtime.Ui がそのまま読み込める .cgeui / .cgeuitheme と決定・キャンセル WAV を一括出力します。",
            Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextWrapping=TextWrapping.Wrap
        });
    }

    private void RefreshLocalization(){
        this.LocaleList.Children.Clear();
        var Audit=DccLocalizationEngine.Audit(this.LocaleRecipe);
        this.LocaleList.Children.Add(Ui.Line(Audit.Passed?"ok":"error","多言語ローカライズ＆文字あふれ監査",Audit.Passed?"全言語 合格":$"あふれ {Audit.OverflowIssues.Count} 件"));
        foreach(var Entry in this.LocaleRecipe.Entries){
            var Card=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(1),Spacing=UiScale.Gap};
            Card.Children.Add(Ui.Line("key",Entry.Key,$"{Entry.Context} · PC≤{Entry.MaxWidthPxDesktop}px / Mobile≤{Entry.MaxWidthPxMobile}px"));
            foreach(var Loc in this.LocaleRecipe.SupportedLocales){
                Entry.Translations.TryGetValue(Loc,out var Text);
                var Est=DccLocalizationEngine.EstimateTextWidthPx(Text??"",this.LocaleRecipe.FontSizePx);
                var Over=Entry.Context!="DialogueSubtitle"&&Est>Entry.MaxWidthPxMobile;
                Card.Children.Add(new TextBlock{
                    Text=$"[{Loc}] {Text}  ({Est:0}px{(Over?" ⚠あふれ":"")})",
                    Foreground=Ui.Brush(Over?"UiWarn":"UiSub"),
                    FontSize=UiScale.Small,
                    TextWrapping=TextWrapping.Wrap
                });
            }
            this.LocaleList.Children.Add(Card);
        }
        foreach(var Timing in Audit.SubtitleTimings){
            var TCard=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(1)};
            TCard.Children.Add(Ui.Line("timeline",$"字幕尺 {Timing.Key} [{Timing.Locale}]",$"{Timing.DurationSeconds:0.0}秒 ({Timing.Ticks60Hz} ticks @ 60Hz)"));
            this.LocaleList.Children.Add(TCard);
        }
        this.SummaryText.Text=Audit.Summary;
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
        var Box=new StackPanel{Spacing=UiScale.Gap};
        var Text=new TextBlock{Text=$"{Label}: {Value:0}",Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small};
        var S=new Slider{Minimum=Min,Maximum=Max,StepFrequency=(Max-Min)/20.0,Value=Value};
        AutomationProperties.SetName(S,Label);
        S.ValueChanged+=(_,A)=>{Text.Text=$"{Label}: {A.NewValue:0}";Changed(A.NewValue);};
        Box.Children.Add(Text);
        Box.Children.Add(S);
        return Box;
    }
}
