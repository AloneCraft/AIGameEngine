using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>ゲームが読む言葉の表を、言葉と言語を足しながら編集する画面。</summary>
internal sealed class DccLocalizationPane:UserControl{
    private readonly DccUiHudHost Host;
    private readonly DccUiHudFiles Files;
    private readonly DccRecipeBar Bar;
    private readonly ListView Words=new(){SelectionMode=ListViewSelectionMode.Single};
    private readonly ToggleButton TroubleOnly;
    private readonly StackPanel WordPanel=new(){Spacing=UiScale.Gap},TablePanel=new(){Spacing=UiScale.Gap},TroublePanel=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};

    private DccLocalizationRecipe Recipe=DccLocalizationRecipe.CreateDefault();
    private DccLocalizationAuditReport? Report;
    private DccLocaleEntry? Selected;
    private bool IsFilling;

    internal bool HasEdits{get;private set;}

    internal DccLocalizationPane(DccUiHudHost Host,DccUiHudFiles Files){
        this.Host=Host;
        this.Files=Files;
        this.Bar=new DccRecipeBar(T("言葉の表","Text table","Tabla de textos","词表","단어표"),Host.GameDirectory,DccLocalizationRecipe.Folder,DccLocalizationRecipe.Suffix,this.Recipe.Name,
            Json=>this.Show(DccLocalizationRecipe.ReadJson(Json)),()=>this.Show(DccLocalizationRecipe.CreateDefault()),this.Tell);
        this.TroubleOnly=DccFields.Tab("filter",T("直す所だけ","Issues only","Solo problemas","仅待修正","고칠 곳만"),this.FillWords);
        AutomationProperties.SetName(this.Words,T("言葉の一覧","Word list","Lista de textos","词条列表","단어 목록"));
        this.Words.SelectionChanged+=(_,_)=>{
            if(this.IsFilling||this.Words.SelectedItem is not FrameworkElement{Tag:DccLocaleEntry Entry}){return;}
            this.Selected=Entry;
            this.FillWord();
        };
        var Add=Ui.Button("plus",T("言葉を足す","Add entry","Añadir texto","添加词条","단어 추가"));
        Add.Click+=(_,_)=>this.AskName(Add,T("足す言葉の名前（例 ui.title.start）","Name of new entry (e.g. ui.title.start)","Nombre del texto (p. ej. ui.title.start)","新词条名称（例 ui.title.start）","추가할 단어 이름(예: ui.title.start)"),T("足す","Add","Añadir","添加","추가"),Name=>{
            this.Selected=DccLocalizationEngine.Add(this.Recipe,Name);
            this.Edited(Rebuild:true);
        });
        var Adopt=Ui.Button("import",T("ゲームの表を取り込む","Import game table","Importar tabla del juego","导入游戏词表","게임 표 가져오기"));
        Adopt.Click+=(_,_)=>DccRecipeBar.Attempt(this.Tell,()=>this.ShowTables(Adopt));
        var Top=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        foreach(var Item in new FrameworkElement[]{Add,this.TroubleOnly,Adopt,Ui.PrimaryButton("save",T("保存してゲームで使う","Save and use in game","Guardar y usar en el juego","保存并用于游戏","저장하고 게임에 사용"),this.Save)}){Top.Children.Add(Item);}
        var Side=new StackPanel{Spacing=UiScale.Gap};
        foreach(var Item in new UIElement[]{this.Bar,this.WordPanel,this.TroublePanel,this.TablePanel}){Side.Children.Add(Item);}
        this.Content=DccFields.Layout(Top,new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),Child=this.Words},Side,this.SummaryText,SideWidth:380);
        this.Show(this.Recipe);
    }

    private void Tell(string Message){
        this.SummaryText.Text=Message;
        this.Host.Notify(Message);
    }

    private void Show(DccLocalizationRecipe Next){
        this.Recipe=Next;
        this.Selected=Next.Entries.FirstOrDefault();
        this.HasEdits=false;
        this.Rebuild();
    }
    private void Rebuild(){
        this.Check();
        this.FillWords();
        this.FillWord();
        this.FillTable();
    }
    private void Edited(bool Rebuild=false){
        this.HasEdits=true;
        this.Bar.MarkChanged();
        if(Rebuild){
            this.Rebuild();
            return;
        }
        // 文を打っている欄は作り直さない。打つ場所が先頭に戻ってしまう。
        this.Check();
        this.FillWords();
        this.FillTrouble();
    }
    private void Check(){
        var Width=DccLocalizationEngine.MeasureWith(this.Recipe,this.Files,out var Missing);
        this.Report=DccLocalizationEngine.Audit(this.Recipe,Width);
        this.SummaryText.Text=this.Report.Summary;
        if(Missing.Length>0){this.SummaryText.Text+=T($" · ゲームの字体に無い字：{Missing[..Math.Min(Missing.Length,20)]}",$" · Missing glyphs in game font: {Missing[..Math.Min(Missing.Length,20)]}",$" · Faltan en la fuente del juego: {Missing[..Math.Min(Missing.Length,20)]}",$" · 游戏字体缺少的字：{Missing[..Math.Min(Missing.Length,20)]}",$" · 게임 글꼴에 없는 글자: {Missing[..Math.Min(Missing.Length,20)]}");}
    }

    private bool HasTrouble(DccLocaleEntry Entry)=>this.Report!.OverflowIssues.Any(Issue=>Issue.Key==Entry.Key)||this.Recipe.SupportedLocales.Any(Name=>!Entry.Translations.TryGetValue(Name,out var Text)||string.IsNullOrWhiteSpace(Text));
    private void FillWords(){
        this.IsFilling=true;
        this.Words.Items.Clear();
        foreach(var Entry in this.Recipe.Entries){
            var IsTroubled=this.HasTrouble(Entry);
            if(this.TroubleOnly.IsChecked==true&&!IsTroubled){continue;}
            Entry.Translations.TryGetValue(this.Recipe.DefaultLocale,out var Text);
            var Row=Ui.Line(IsTroubled?"error":"ok",Entry.Key,Text);
            Row.Tag=Entry;
            this.Words.Items.Add(Row);
            if(ReferenceEquals(Entry,this.Selected)){this.Words.SelectedItem=Row;}
        }
        this.IsFilling=false;
    }

    private static readonly (string Value,string Shown)[] Uses=[
        (DccLocaleEntry.Button,T("押す部品","Button","Botón","按钮","버튼")),(DccLocaleEntry.Title,T("見出し","Heading","Título","标题","제목")),(DccLocaleEntry.Subtitle,T("会話・字幕（折り返す）","Dialogue / subtitle (wraps)","Diálogo / subtítulo (con ajuste)","对话·字幕（换行）","대화·자막(줄 바꿈)"))
    ];
    private void FillWord(){
        this.WordPanel.Children.Clear();
        if(this.Selected is not {} Entry){
            this.WordPanel.Children.Add(DccFields.Note(T("左で言葉を選ぶと、ここで文を直せます。","Select an entry on the left to edit its text here.","Seleccione un texto a la izquierda para editarlo aquí.","在左侧选择词条后可在此编辑。","왼쪽에서 단어를 선택하면 여기서 고칠 수 있습니다.")));
            this.FillTrouble();
            return;
        }
        var Put=this.WordPanel.Children;
        Put.Add(Ui.Line("key",T("選んだ言葉","Selected entry","Texto seleccionado","所选词条","선택한 단어")));
        Put.Add(DccFields.Name(T("名前","Name","Nombre","名称","이름"),Entry.Key,Next=>{
            if(DccRecipeBar.Attempt(this.Tell,()=>DccLocalizationEngine.Rename(this.Recipe,Entry.Key,Next))){this.Edited(Rebuild:true);}else{this.FillWord();}
        }));
        Put.Add(DccFields.Choice(T("使う所","Used as","Uso","用途","쓰는 곳"),Uses,Entry.Context,Value=>{
            Entry.Context=Value;
            this.Edited();
        }));
        Put.Add(DccFields.Number(T("横長での幅","Width (landscape)","Ancho (horizontal)","横屏宽度","가로 화면 폭"),Entry.MaxWidthPxDesktop,Value=>{
            Entry.MaxWidthPxDesktop=(int)MathF.Round(Value);
            this.Edited();
        }));
        Put.Add(DccFields.Number(T("縦長での幅","Width (portrait)","Ancho (vertical)","竖屏宽度","세로 화면 폭"),Entry.MaxWidthPxMobile,Value=>{
            Entry.MaxWidthPxMobile=(int)MathF.Round(Value);
            this.Edited();
        }));
        foreach(var Locale in this.Recipe.SupportedLocales){
            Entry.Translations.TryGetValue(Locale,out var Text);
            Put.Add(DccFields.Text(Locale,Text??"",Value=>{
                Entry.Translations[Locale]=Value;
                this.Edited();
            },T("まだ文がありません","No text yet","Aún no hay texto","还没有文字","아직 글이 없습니다"),HasLines:true));
            if(Entry.Originals.TryGetValue(Locale,out var Original)){
                Put.Add(Ui.Button("undo",T("元の文に戻す：","Restore original: ","Volver al original: ","恢复原文：","원래 글로 되돌리기: ")+Original,()=>{
                    DccLocalizationEngine.Restore(this.Recipe,Entry.Key,Locale);
                    this.Edited(Rebuild:true);
                }));
            }
        }
        var Remove=Ui.Button("trash",T("この言葉を消す","Delete entry","Borrar texto","删除词条","단어 삭제"));
        Remove.Click+=(_,_)=>DccFields.Ask(Remove,T($"「{Entry.Key}」を、全部の言語の文ごと消します。使っている画面では、名前がそのまま出ます。",$"Deletes “{Entry.Key}” with its text in every language. Screens using it will show the name.",$"Borra «{Entry.Key}» en todos los idiomas. Las pantallas que lo usen mostrarán el nombre.",$"将删除“{Entry.Key}”及其所有语言的文字。使用它的界面会直接显示名称。",$"‘{Entry.Key}’을(를) 모든 언어의 글과 함께 지웁니다. 쓰는 화면에는 이름이 그대로 나옵니다."),T("消す","Delete","Borrar","删除","삭제"),()=>{
            DccLocalizationEngine.Remove(this.Recipe,Entry.Key);
            this.Selected=this.Recipe.Entries.FirstOrDefault();
            this.Edited(Rebuild:true);
        });
        Put.Add(Remove);
        this.FillTrouble();
    }

    /// <summary>はみ出す文と、短くした候補。候補は直してから使え、選ばなければ何も変わらない。</summary>
    private void FillTrouble(){
        this.TroublePanel.Children.Clear();
        if(this.Selected is not {} Entry||this.Report is not {} Found){return;}
        foreach(var Group in Found.OverflowIssues.Where(Issue=>Issue.Key==Entry.Key).GroupBy(static Issue=>Issue.Locale)){
            // 一番狭い画面に合わせる。
            var Issue=Group.MinBy(static Item=>Item.MaxWidthPx)!;
            var Next=Issue.SuggestedShortText;
            this.TroublePanel.Children.Add(Ui.Line("error",T($"{Issue.Locale}：{Issue.TargetDevice}ではみ出します",$"{Issue.Locale}: overflows on {Issue.TargetDevice}",$"{Issue.Locale}: se desborda en {Issue.TargetDevice}",$"{Issue.Locale}：在{Issue.TargetDevice}上超出",$"{Issue.Locale}: {Issue.TargetDevice}에서 넘침"),$"{Issue.EstimatedWidthPx:0} / {Issue.MaxWidthPx}"));
            this.TroublePanel.Children.Add(DccFields.Text(T("短い文の候補","Shorter text suggestion","Texto corto sugerido","短文备选","짧은 글 후보"),Next,Value=>Next=Value));
            this.TroublePanel.Children.Add(Ui.Button("check",T("この文に替える（元の文は残す）","Use this text (keeps original)","Usar este texto (conserva el original)","换成此文（保留原文）","이 글로 바꾸기(원문 유지)"),()=>{
                if(DccRecipeBar.Attempt(this.Tell,()=>DccLocalizationEngine.Shorten(this.Recipe,Issue.Key,Issue.Locale,Next))){this.Edited(Rebuild:true);}
            }));
        }
        foreach(var Timing in Found.SubtitleTimings.Where(Timing=>Timing.Key==Entry.Key)){
            this.TroublePanel.Children.Add(Ui.Line("clock",T($"{Timing.Locale}：読む時間の目安",$"{Timing.Locale}: estimated reading time",$"{Timing.Locale}: tiempo de lectura estimado",$"{Timing.Locale}：预计阅读时间",$"{Timing.Locale}: 예상 읽기 시간"),T($"{Timing.DurationSeconds:0.0} 秒",$"{Timing.DurationSeconds:0.0} s",$"{Timing.DurationSeconds:0.0} s",$"{Timing.DurationSeconds:0.0} 秒",$"{Timing.DurationSeconds:0.0}초")));
        }
    }

    private void FillTable(){
        this.TablePanel.Children.Clear();
        var Put=this.TablePanel.Children;
        Put.Add(Ui.Line("globe",T("表全体","Whole table","Tabla completa","整个词表","표 전체")));
        Put.Add(DccFields.Number(T("字の大きさ","Text size","Tamaño del texto","字号","글자 크기"),this.Recipe.FontSizePx,Value=>{
            this.Recipe.FontSizePx=Value;
            this.Edited();
        }));
        Put.Add(DccFields.Choice(T("基準の言語","Base language","Idioma base","基准语言","기준 언어"),[..this.Recipe.SupportedLocales.Select(static Name=>(Name,Name))],this.Recipe.DefaultLocale,Value=>{
            this.Recipe.DefaultLocale=Value;
            this.Edited(Rebuild:true);
        }));
        var Row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        var Add=Ui.Button("plus",T("言語を足す","Add language","Añadir idioma","添加语言","언어 추가"));
        Add.Click+=(_,_)=>this.AskName(Add,T("足す言語（例 fr、pt-BR）","Language to add (e.g. fr, pt-BR)","Idioma a añadir (p. ej. fr, pt-BR)","要添加的语言（例 fr、pt-BR）","추가할 언어(예: fr, pt-BR)"),T("足す","Add","Añadir","添加","추가"),Name=>{
            DccLocalizationEngine.AddLocale(this.Recipe,Name);
            this.Edited(Rebuild:true);
        });
        var Remove=Ui.Button("trash",T("言語を消す","Remove language","Quitar idioma","删除语言","언어 삭제"));
        Remove.Click+=(_,_)=>this.ShowLocales(Remove);
        Row.Children.Add(Add);
        Row.Children.Add(Remove);
        Put.Add(Row);
        Put.Add(DccFields.Note(T("文の無い所は、ゲームでは基準の言語の文が出ます。幅は、短い辺を 1080 とした画面での値です。保存すると、ゲームが読む表と、翻訳を頼むときの CSV も書き出します。","Missing text shows the base language in game. Widths assume a screen with a short side of 1080. Saving also writes the table the game reads and a CSV for translators.","Donde falte texto, el juego muestra el idioma base. Los anchos suponen un lado corto de 1080. Al guardar se escriben la tabla del juego y un CSV para traducir.","没有文字处游戏中显示基准语言。宽度以短边 1080 的画面为准。保存时同时导出游戏读取的词表和供翻译用的 CSV。","글이 없는 곳은 게임에서 기준 언어가 나옵니다. 폭은 짧은 변 1080 화면 기준입니다. 저장하면 게임이 읽는 표와 번역 요청용 CSV도 씁니다.")));
    }
    private void ShowLocales(FrameworkElement Anchor){
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        var Popup=Ui.Flyout(Panel);
        Panel.Children.Add(Ui.Text(T("選んだ言語の文を、全部消します。","Deletes all text in the chosen language.","Borra todo el texto del idioma elegido.","将删除所选语言的全部文字。","선택한 언어의 글을 모두 지웁니다."),Quiet:true));
        foreach(var Locale in this.Recipe.SupportedLocales){
            Panel.Children.Add(Ui.Button("trash",Locale,()=>{
                Popup.Hide();
                if(DccRecipeBar.Attempt(this.Tell,()=>DccLocalizationEngine.RemoveLocale(this.Recipe,Locale))){this.Edited(Rebuild:true);}
            }));
        }
        Popup.ShowAt(Anchor);
    }
    private void AskName(FrameworkElement Anchor,string Hint,string Answer,Action<string> Work){
        var Box=new TextBox{PlaceholderText=Hint,MinWidth=UiScale.Size(260)};
        AutomationProperties.SetName(Box,Hint);
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        var Popup=Ui.Flyout(Panel);
        Panel.Children.Add(Box);
        Panel.Children.Add(Ui.Button("plus",Answer,()=>{
            if(DccRecipeBar.Attempt(this.Tell,()=>Work(Box.Text))){Popup.Hide();}
        }));
        Popup.ShowAt(Anchor);
    }

    private void ShowTables(FrameworkElement Anchor){
        var Game=this.Host.GameDirectory();
        var Tables=DccAssetBridge.TextTablesIn(Game);
        if(Tables.Count==0){throw new InvalidOperationException(T($"ゲームの {DccLocalizationRecipe.Folder} に、言葉の表がありません。",$"There is no text table in the game's {DccLocalizationRecipe.Folder}.",$"No hay tablas de textos en {DccLocalizationRecipe.Folder} del juego.",$"游戏的 {DccLocalizationRecipe.Folder} 中没有词表。",$"게임의 {DccLocalizationRecipe.Folder}에 단어표가 없습니다."));}
        var Panel=new StackPanel{Spacing=UiScale.Gap,MaxWidth=UiScale.Size(360)};
        var Popup=Ui.Flyout(Panel);
        Panel.Children.Add(Ui.Text(T("ゲームの表を、この画面で直せるようにします。文は変わりません。","Makes a game table editable here. The text is not changed.","Permite editar aquí la tabla del juego. El texto no cambia.","使游戏词表可在此编辑。文字不变。","게임 표를 이 화면에서 고칠 수 있게 합니다. 글은 바뀌지 않습니다."),Quiet:true));
        if(this.HasEdits){Panel.Children.Add(Ui.Text(T("今の編集は保存していません。取り込むと消えます。","Your edits are not saved. Importing discards them.","Hay cambios sin guardar. Al importar se pierden.","当前编辑未保存。导入后将丢失。","지금 편집은 저장되지 않았습니다. 가져오면 사라집니다."),Quiet:true));}
        foreach(var Table in Tables){
            Panel.Children.Add(Ui.Button("file",Table,()=>{
                Popup.Hide();
                DccRecipeBar.Attempt(this.Tell,()=>{
                    var Name=Path.GetFileNameWithoutExtension(Table);
                    this.Show(DccAssetBridge.AdoptTextTable(Game,Name));
                    this.Bar.ShowOpened(Name);
                });
            }));
        }
        Popup.ShowAt(Anchor);
    }

    private void Save()=>this.Bar.Save(Name=>{
        this.Recipe.Name=Name;
        var (Saved,Placed)=this.Host.SaveLocalization(this.Recipe);
        this.HasEdits=false;
        var Where=T("遊ぶ言語を決める「遊ぶ言語」を、シーンに置きました。","Placed “遊ぶ言語”, which sets the play language, in the scene. ","Se colocó en la escena «遊ぶ言語», que elige el idioma del juego. ","已将决定游戏语言的“遊ぶ言語”放入场景。","플레이 언어를 정하는 ‘遊ぶ言語’를 씬에 배치했습니다. ");
        if(!Placed){Where=T("シーンを開いていないので、遊ぶ言語を決める物は置いていません。","No scene is open, so nothing to set the play language was placed. ","No hay escena abierta; no se colocó el selector de idioma. ","未打开场景，未放置决定游戏语言的物体。","씬이 열려 있지 않아 언어를 정하는 물체를 놓지 않았습니다. ");}
        this.Tell(T($"保存しました · {Saved.RelativePath} · {Where}画面の部品の「言葉の表の名前」で選ぶと、ゲームに出ます。",$"Saved · {Saved.RelativePath} · {Where}Pick it in a screen component's “Text table key” to show it in game.",$"Guardado · {Saved.RelativePath} · {Where}Elíjalo en «Clave de la tabla de textos» de un componente para verlo en el juego.",$"已保存 · {Saved.RelativePath} · {Where}在界面组件的“词表中的名称”中选择后即可在游戏中显示。",$"저장했습니다 · {Saved.RelativePath} · {Where}화면 부품의 ‘단어표의 이름’에서 선택하면 게임에 나옵니다."));
    });
}
