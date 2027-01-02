using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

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
        this.Bar=new DccRecipeBar(T("画面","Screen","Pantalla","界面","화면"),Host.GameDirectory,DccUiHudRecipe.Folder,DccUiHudRecipe.Suffix,this.Recipe.Name,
            Json=>this.Show(DccUiHudRecipe.ReadJson(Json)),()=>this.Show(this.Preset(DccUiPreset.TitleScreen)),this.Tell);
        this.Locale=new DccLocalizationPane(Host,this.Files){Visibility=Visibility.Collapsed};

        this.UiTab=DccFields.Tab("panel",T("画面の部品","Screen parts","Partes de pantalla","界面部件","화면 부품"),()=>this.SetLocalizationMode(false));
        this.LocaleTab=DccFields.Tab("globe",T("言葉と翻訳","Text & translation","Textos y traducción","文字与翻译","문구와 번역"),()=>this.SetLocalizationMode(true));
        this.PortraitToggle=DccFields.Tab("phone",T("縦の画面で見る","View as portrait","Ver en vertical","竖屏查看","세로 화면 보기"),this.Redraw);
        AutomationProperties.SetName(this.LanguageBox,T("見る言語","Preview language","Idioma de vista","查看语言","볼 언어"));
        this.LanguageBox.SelectionChanged+=(_,_)=>{
            if(this.IsFilling||this.LanguageBox.SelectedItem is not string Chosen){return;}
            this.ShownLanguage=Chosen;
            this.Redraw();
        };
        var Presets=Ui.Button("spark",T("見本から作る","From a sample","Desde ejemplo","从示例创建","예시로 만들기"));
        Presets.Click+=(_,_)=>this.ShowPresets(Presets);
        var Save=Ui.PrimaryButton("save",T("保存してシーンに置く","Save & place in scene","Guardar y colocar","保存并放入场景","저장하고 씬에 배치"));
        Save.Click+=(_,_)=>this.Save(Save,DiscardOutsideEdits:false);
        var Top=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        foreach(var Item in new FrameworkElement[]{Presets,this.PortraitToggle,this.LanguageBox,Ui.Button("undo",T("元に戻す","Undo","Deshacer","撤销","되돌리기"),this.Undo),Ui.Button("palette",T("見た目を細かく直す","Fine-tune look","Ajustar aspecto","细调外观","외형 세부 수정"),this.OpenLook),Save}){Top.Children.Add(Item);}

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

    private static (DccUiPreset Kind,string Label)[] Presets=>[
        (DccUiPreset.TitleScreen,T("タイトル画面","Title screen","Pantalla de título","标题画面","타이틀 화면")),
        (DccUiPreset.ActionHud,T("体力と技（HUD）","Health & skills (HUD)","Salud y técnicas (HUD)","生命与技能（HUD）","체력과 기술(HUD)")),
        (DccUiPreset.DialogueWindow,T("会話の窓","Dialogue window","Ventana de diálogo","对话窗口","대화 창")),
        (DccUiPreset.InventoryMenu,T("持ち物","Inventory","Inventario","物品栏","소지품"))
    ];
    private void ShowPresets(FrameworkElement Anchor){
        var Panel=new StackPanel{Spacing=UiScale.Gap,MaxWidth=UiScale.Size(360)};
        var Popup=Ui.Flyout(Panel);
        if(this.HasEdits){Panel.Children.Add(Ui.Text(T("今の編集は保存していません。見本を選ぶと、部品が全部入れ替わります。「元に戻す」で戻せます。","Current edits are unsaved. Picking a sample replaces all parts. “Undo” brings them back.","Hay cambios sin guardar. Elegir un ejemplo sustituye todas las partes. “Deshacer” los recupera.","当前编辑未保存。选择示例会替换全部部件。可用“撤销”还原。","현재 편집은 저장되지 않았습니다. 예시를 고르면 부품이 모두 바뀝니다. ‘되돌리기’로 복구할 수 있습니다."),Quiet:true));}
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
        this.Tell(T("戻せる編集はありません。","Nothing to undo.","No hay nada que deshacer.","没有可撤销的编辑。","되돌릴 편집이 없습니다."));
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
                var Where=T("開いているシーンに置きました。","Placed in the open scene.","Colocado en la escena abierta.","已放入打开的场景。","열린 씬에 배치했습니다.");
                if(!Placed){Where=T("シーンを開いていないので、置いていません。シーンを開いて、もう一度保存してください。","No scene is open, so it was not placed. Open a scene and save again.","No hay escena abierta: no se colocó. Abre una escena y guarda de nuevo.","未打开场景，因此未放置。请打开场景后再次保存。","씬이 열려 있지 않아 배치하지 않았습니다. 씬을 열고 다시 저장하세요.");}
                this.SummaryText.Text=T($"保存しました · {Saved.RelativePath} · {Where}押したときの処理は {DccUiHudSource.ActionsPath(this.Recipe)} に書きます。",$"Saved · {Saved.RelativePath} · {Where}Write the press handling in {DccUiHudSource.ActionsPath(this.Recipe)}.",$"Guardado · {Saved.RelativePath} · {Where}La acción al pulsar se escribe en {DccUiHudSource.ActionsPath(this.Recipe)}.",$"已保存 · {Saved.RelativePath} · {Where}按下时的处理写在 {DccUiHudSource.ActionsPath(this.Recipe)}。",$"저장했습니다 · {Saved.RelativePath} · {Where}눌렀을 때의 처리는 {DccUiHudSource.ActionsPath(this.Recipe)}에 작성합니다.");
                this.Host.Notify(T($"画面を保存しました · {Saved.RelativePath}",$"Screen saved · {Saved.RelativePath}",$"Pantalla guardada · {Saved.RelativePath}",$"已保存界面 · {Saved.RelativePath}",$"화면을 저장했습니다 · {Saved.RelativePath}"));
            }catch(DccOutsideEditException Error){
                DccFields.Ask(Anchor,Error.Message,T("外での直しを捨てて保存する","Discard outside edits and save","Descartar cambios externos y guardar","放弃外部修改并保存","외부 수정을 버리고 저장"),()=>this.Save(Anchor,DiscardOutsideEdits:true));
                throw;
            }
        });
    }

    private void OpenLook()=>DccRecipeBar.Attempt(this.Tell,()=>{
        var Served=DccUiHudEngine.PathsOf(this.Recipe);
        if(this.HasEdits||!File.Exists(Path.Combine(this.Host.GameDirectory(),Served.Look))){throw new InvalidOperationException(T("先に保存してください。保存した見た目ファイルを開きます。","Save first. Then the saved look file opens.","Guarda primero. Después se abre el archivo de aspecto guardado.","请先保存。将打开已保存的外观文件。","먼저 저장하세요. 저장한 외형 파일을 엽니다."));}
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
        var Notes=T("配置の問題はありません。","No layout problems.","Sin problemas de disposición.","布局没有问题。","배치 문제가 없습니다.");
        if(this.Shown.Issues.Count>0){Notes=string.Join("\n",this.Shown.Issues);}
        this.SummaryText.Text=T($"{W}×{H} · 部品 {this.Recipe.Elements.Count} 個 · {Notes}",$"{W}×{H} · {this.Recipe.Elements.Count} parts · {Notes}",$"{W}×{H} · {this.Recipe.Elements.Count} partes · {Notes}",$"{W}×{H} · 部件 {this.Recipe.Elements.Count} 个 · {Notes}",$"{W}×{H} · 부품 {this.Recipe.Elements.Count}개 · {Notes}");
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
