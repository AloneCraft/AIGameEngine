using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>UI/HUD と多言語の画面が、Studio に頼む事。</summary>
/// <param name="SaveUi">保存してシーンに置く。最後の引数は、道具の外での直しを捨ててよいか。</param>
/// <param name="OpenLook">「UI の見た目」の画面で、画面と見た目のファイルを開く。</param>
internal sealed record DccUiHudHost(
    Action<string> Notify,
    Func<string> GameDirectory,
    string EngineRoot,
    Func<DccUiHudRecipe,DccUiAudioResult,bool,(DccSavedAssetResult Saved,bool Placed)> SaveUi,
    Func<DccLocalizationRecipe,(DccSavedAssetResult Saved,bool Placed)> SaveLocalization,
    Action<string,string> OpenLook);

/// <summary>
/// ゲームの画面（UI/HUD）を、部品を置いて作る。左の絵は、ゲームと同じ並べ方の計算と字体で描く。
/// </summary>
internal sealed partial class DccUiHudPane:UserControl{
    private readonly DccUiHudHost Host;
    private readonly DccUiHudFiles Files;
    private readonly DccUiDrawPainter Painter;
    private readonly DccRecipeBar Bar;
    private readonly DccLocalizationPane Locale;
    private readonly Grid Editor;
    private readonly ToggleButton UiTab,LocaleTab;
    private readonly ToggleButton PortraitToggle;
    private readonly ComboBox LanguageBox=new(){MinWidth=90};
    private readonly Image PreviewImage=new(){Stretch=Stretch.Uniform};
    private readonly Border Board;
    private readonly StackPanel PartsPanel=new(){Spacing=UiScale.Gap},FieldsPanel=new(){Spacing=UiScale.Gap},ScreenPanel=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};
    private readonly Stack<string> Before=new();

    private DccUiHudRecipe Recipe;
    private DccUiHudView? Shown;
    private DccUiElementDef? Selected;
    private string ShownLanguage="";
    private bool HasEdits;
    private bool IsFilling;
    private (Vector2 From,float X,float Y)? Drag;

    internal DccUiHudPane(DccUiHudHost Host){
        this.Host=Host;
        this.Files=new DccUiHudFiles(Host.GameDirectory(),Host.EngineRoot);
        this.Painter=new DccUiDrawPainter(this.Files);
        this.Recipe=this.Preset(DccUiPreset.TitleScreen);
        this.Bar=new DccRecipeBar("画面",Host.GameDirectory,DccUiHudRecipe.Folder,DccUiHudRecipe.Suffix,this.Recipe.Name,
            Json=>this.Show(DccUiHudRecipe.ReadJson(Json)),()=>this.Show(this.Preset(DccUiPreset.TitleScreen)),this.Tell);
        this.Locale=new DccLocalizationPane(Host,this.Files){Visibility=Visibility.Collapsed};

        this.UiTab=DccFields.Tab("panel","画面の部品",()=>this.SetLocalizationMode(false));
        this.LocaleTab=DccFields.Tab("globe","言葉と翻訳",()=>this.SetLocalizationMode(true));
        this.PortraitToggle=DccFields.Tab("phone","縦の画面で見る",this.Redraw);
        AutomationProperties.SetName(this.LanguageBox,"見る言語");
        this.LanguageBox.SelectionChanged+=(_,_)=>{
            if(this.IsFilling||this.LanguageBox.SelectedItem is not string Chosen){return;}
            this.ShownLanguage=Chosen;
            this.Redraw();
        };
        var Presets=Ui.Button("spark","見本から作る");
        Presets.Click+=(_,_)=>this.ShowPresets(Presets);
        var Save=Ui.PrimaryButton("save","保存してシーンに置く");
        Save.Click+=(_,_)=>this.Save(Save,DiscardOutsideEdits:false);
        var Top=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        foreach(var Item in new FrameworkElement[]{Presets,this.PortraitToggle,this.LanguageBox,Ui.Button("undo","元に戻す",this.Undo),Ui.Button("palette","見た目を細かく直す",this.OpenLook),Save}){Top.Children.Add(Item);}

        this.Board=new Border{Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.PreviewImage};
        this.Board.PointerPressed+=this.OnPressed;
        this.Board.PointerMoved+=this.OnMoved;
        this.Board.PointerReleased+=(_,_)=>this.EndDrag();
        this.Board.PointerCaptureLost+=(_,_)=>this.EndDrag();
        this.Board.SizeChanged+=(_,_)=>this.Redraw();

        var Side=new StackPanel{Spacing=UiScale.Gap};
        foreach(var Item in new UIElement[]{this.Bar,this.PartsPanel,this.FieldsPanel,this.ScreenPanel}){Side.Children.Add(Item);}
        this.Editor=DccFields.Layout(Top,this.Board,Side,this.SummaryText);

        var Tabs=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        Tabs.Children.Add(this.UiTab);
        Tabs.Children.Add(this.LocaleTab);
        var Whole=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        Whole.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Whole.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Whole.Children.Add(new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),Child=Tabs});
        Grid.SetRow(this.Editor,1);
        Grid.SetRow(this.Locale,1);
        Whole.Children.Add(this.Editor);
        Whole.Children.Add(this.Locale);
        this.Content=Whole;
        this.Show(this.Recipe);
        this.SetLocalizationMode(false);
    }

    internal void SetLocalizationMode(bool Enabled){
        this.UiTab.IsChecked=!Enabled;
        this.LocaleTab.IsChecked=Enabled;
        this.Editor.Visibility=Enabled?Visibility.Collapsed:Visibility.Visible;
        this.Locale.Visibility=Enabled?Visibility.Visible:Visibility.Collapsed;
        if(Enabled){return;}
        // 言葉の表は隣の画面で、絵はゲームのフォルダーで変わる。
        this.Painter.Dispose();
        this.FillScreen();
        this.Redraw();
    }

    private DccUiHudRecipe Preset(DccUiPreset Kind)=>DccUiHudRecipe.CreatePreset(Kind).FitTo(this.Files.Canvas);

    /// <summary>別の画面に入れ替える。右の欄も全部作り直す。</summary>
    private void Show(DccUiHudRecipe Next){
        this.Recipe=Next;
        this.Selected=Next.Elements.FirstOrDefault();
        this.Before.Clear();
        this.HasEdits=false;
        this.FillAll();
        this.Redraw();
    }
    private void FillAll(){
        this.FillParts();
        this.FillFields();
        this.FillScreen();
    }

    private static readonly (DccUiPreset Kind,string Label)[] Presets=[
        (DccUiPreset.TitleScreen,"タイトル画面"),
        (DccUiPreset.ActionHud,"体力と技（HUD）"),
        (DccUiPreset.DialogueWindow,"会話の窓"),
        (DccUiPreset.InventoryMenu,"持ち物")
    ];
    private void ShowPresets(FrameworkElement Anchor){
        var Panel=new StackPanel{Spacing=UiScale.Gap,MaxWidth=UiScale.Size(360)};
        var Popup=Ui.Flyout(Panel);
        if(this.HasEdits){Panel.Children.Add(Ui.Text("今の編集は保存していません。見本を選ぶと、部品が全部入れ替わります。「元に戻す」で戻せます。",Quiet:true));}
        foreach(var (Kind,Label) in Presets){
            Panel.Children.Add(Ui.Button("panel",Label,()=>{
                Popup.Hide();
                this.Keep();
                this.Replace(this.Preset(Kind));
            }));
        }
        Popup.ShowAt(Anchor);
    }
    private void Replace(DccUiHudRecipe Next){
        this.Recipe=Next;
        this.Selected=Next.Elements.FirstOrDefault();
        this.MarkEdited();
        this.FillAll();
        this.Redraw();
    }

    /// <summary>「元に戻す」のために、変える前の中身を覚える。</summary>
    private void Keep(){
        var Now=this.Recipe.ToJson();
        if(this.Before.TryPeek(out var Last)&&Last==Now){return;}
        this.Before.Push(Now);
    }
    private void Undo(){
        var Now=this.Recipe.ToJson();
        while(this.Before.TryPop(out var Last)){
            if(Last==Now){continue;}
            var Name=this.Selected?.Name;
            this.Replace(DccUiHudRecipe.ReadJson(Last));
            this.Select(this.Recipe.Elements.Find(Element=>Element.Name==Name)??this.Selected);
            return;
        }
        this.Tell("戻せる編集はありません。");
    }
    private void Tell(string Message){
        this.SummaryText.Text=Message;
        this.Host.Notify(Message);
    }
    internal bool HasUnsaved=>this.HasEdits||this.Locale.HasEdits;
    private void MarkEdited(){
        this.HasEdits=true;
        this.Bar.MarkChanged();
    }
    private void Edited(){
        this.MarkEdited();
        this.Redraw();
    }

    private void Save(FrameworkElement Anchor,bool DiscardOutsideEdits){
        this.Bar.Save(Name=>{
            this.Recipe.Name=Name;
            try{
                var (Saved,Placed)=this.Host.SaveUi(this.Recipe,DccUiHudEngine.SynthesizeUiSounds(this.Recipe),DiscardOutsideEdits);
                this.HasEdits=false;
                var Where="開いているシーンに置きました。";
                if(!Placed){Where="シーンを開いていないので、置いていません。シーンを開いて、もう一度保存してください。";}
                this.SummaryText.Text=$"保存しました · {Saved.RelativePath} · {Where}押したときの処理は {DccUiHudSource.ActionsPath(this.Recipe)} に書きます。";
                this.Host.Notify($"画面を保存しました · {Saved.RelativePath}");
            }catch(DccOutsideEditException Error){
                DccFields.Ask(Anchor,Error.Message,"外での直しを捨てて保存する",()=>this.Save(Anchor,DiscardOutsideEdits:true));
                throw;
            }
        });
    }

    private void OpenLook()=>DccRecipeBar.Attempt(this.Tell,()=>{
        var Served=DccUiHudEngine.PathsOf(this.Recipe);
        if(this.HasEdits||!File.Exists(Path.Combine(this.Host.GameDirectory(),Served.Look))){throw new InvalidOperationException("先に保存してください。保存した見た目ファイルを開きます。");}
        this.Host.OpenLook(Served.Screen,Served.Look);
    });

    // ---- 下見 ----

    private void Redraw()=>DccRecipeBar.Attempt(this.Host.Notify,()=>{
        var IsPortrait=this.PortraitToggle.IsChecked==true;
        var Next=DccUiHudEngine.View(this.Recipe,this.Files,IsPortrait,this.ShownLanguage);
        // 色や合図を打っている途中は、並べられない。最後に並べられた絵を残し、理由を下に出す。
        if(Next.Boxes.Count==0&&this.Shown is {} Last&&Last.Canvas==Next.Canvas&&this.Recipe.Elements.Count>0){Next=Last with{Issues=Next.Issues};}
        this.Shown=Next;
        var (W,H)=((int)this.Shown.Canvas.X,(int)this.Shown.Canvas.Y);
        using var Bitmap=DccPreview.Bitmap(this.PreviewImage,W,H);
        using var Canvas=DccPreview.Canvas(Bitmap,W);
        // 後ろはゲームの絵になる所。実際の色ではない。
        Canvas.Clear(new SKColor(58,66,78));
        this.Painter.Paint(Canvas,this.Shown.Draws);
        if(this.Selected is {} Part&&this.Shown.Boxes.TryGetValue(Part.Name,out var Box)){
            using var Mark=new SKPaint{Color=new SKColor(255,196,64),Style=SKPaintStyle.Stroke,StrokeWidth=Math.Max(1f,H/360f),IsAntialias=true};
            Canvas.DrawRect(Box.Place.X,Box.Place.Y,Box.Size.X,Box.Size.Y,Mark);
        }
        Canvas.Flush();
        this.PreviewImage.Source=StudioPage.ToBitmap(Bitmap);
        var Notes="配置の問題はありません。";
        if(this.Shown.Issues.Count>0){Notes=string.Join("\n",this.Shown.Issues);}
        this.SummaryText.Text=$"{W}×{H} · 部品 {this.Recipe.Elements.Count} 個 · {Notes}";
    });

    /// <summary>画面の場所を、ゲームの画面の座標にする。</summary>
    private Vector2? At(PointerRoutedEventArgs Args){
        if(this.Shown is not {} View||this.PreviewImage.ActualWidth<=0){return null;}
        var Point=Args.GetCurrentPoint(this.PreviewImage).Position;
        return new Vector2((float)(Point.X/this.PreviewImage.ActualWidth),(float)(Point.Y/this.PreviewImage.ActualHeight))*View.Canvas;
    }
    private void OnPressed(object Sender,PointerRoutedEventArgs Args){
        if(this.At(Args) is not {} Place||this.Shown is not {} View){return;}
        // 手前に描く物から探す。
        var Hit=Enumerable.Reverse(this.Recipe.Elements).FirstOrDefault(Element=>View.Boxes.TryGetValue(Element.Name,out var Box)
            &&Place.X>=Box.Place.X&&Place.Y>=Box.Place.Y&&Place.X<=Box.Place.X+Box.Size.X&&Place.Y<=Box.Place.Y+Box.Size.Y);
        if(Hit==null){return;}
        this.Select(Hit);
        this.Keep();
        this.Drag=(Place,Hit.X,Hit.Y);
        this.Board.CapturePointer(Args.Pointer);
        Args.Handled=true;
    }
    private void OnMoved(object Sender,PointerRoutedEventArgs Args){
        if(this.Drag is not {} Start||this.Selected is not {} Part||this.At(Args) is not {} Place){return;}
        var (X,Y)=(MathF.Round(Start.X+Place.X-Start.From.X),MathF.Round(Start.Y+Place.Y-Start.From.Y));
        if(X==Part.X&&Y==Part.Y){return;}
        (Part.X,Part.Y)=(X,Y);
        this.Edited();
    }
    private void EndDrag(){
        if(this.Drag==null){return;}
        this.Drag=null;
        this.Board.ReleasePointerCaptures();
        this.FillFields();
    }
}
