using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;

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
        this.Bar=new DccRecipeBar("言葉の表",Host.GameDirectory,DccLocalizationRecipe.Folder,DccLocalizationRecipe.Suffix,this.Recipe.Name,
            Json=>this.Show(DccLocalizationRecipe.ReadJson(Json)),()=>this.Show(DccLocalizationRecipe.CreateDefault()),this.Tell);
        this.TroubleOnly=DccFields.Tab("filter","直す所だけ",this.FillWords);
        AutomationProperties.SetName(this.Words,"言葉の一覧");
        this.Words.SelectionChanged+=(_,_)=>{
            if(this.IsFilling||this.Words.SelectedItem is not FrameworkElement{Tag:DccLocaleEntry Entry}){return;}
            this.Selected=Entry;
            this.FillWord();
        };
        var Add=Ui.Button("plus","言葉を足す");
        Add.Click+=(_,_)=>this.AskName(Add,"足す言葉の名前（例 ui.title.start）","足す",Name=>{
            this.Selected=DccLocalizationEngine.Add(this.Recipe,Name);
            this.Edited(Rebuild:true);
        });
        var Adopt=Ui.Button("import","ゲームの表を取り込む");
        Adopt.Click+=(_,_)=>DccRecipeBar.Attempt(this.Tell,()=>this.ShowTables(Adopt));
        var Top=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        foreach(var Item in new FrameworkElement[]{Add,this.TroubleOnly,Adopt,Ui.PrimaryButton("save","保存してゲームで使う",this.Save)}){Top.Children.Add(Item);}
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
        if(Missing.Length>0){this.SummaryText.Text+=$" · ゲームの字体に無い字：{Missing[..Math.Min(Missing.Length,20)]}";}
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
        (DccLocaleEntry.Button,"押す部品"),(DccLocaleEntry.Title,"見出し"),(DccLocaleEntry.Subtitle,"会話・字幕（折り返す）")
    ];
    private void FillWord(){
        this.WordPanel.Children.Clear();
        if(this.Selected is not {} Entry){
            this.WordPanel.Children.Add(DccFields.Note("左で言葉を選ぶと、ここで文を直せます。"));
            this.FillTrouble();
            return;
        }
        var Put=this.WordPanel.Children;
        Put.Add(Ui.Line("key","選んだ言葉"));
        Put.Add(DccFields.Name("名前",Entry.Key,Next=>{
            if(DccRecipeBar.Attempt(this.Tell,()=>DccLocalizationEngine.Rename(this.Recipe,Entry.Key,Next))){this.Edited(Rebuild:true);}else{this.FillWord();}
        }));
        Put.Add(DccFields.Choice("使う所",Uses,Entry.Context,Value=>{
            Entry.Context=Value;
            this.Edited();
        }));
        Put.Add(DccFields.Number("横長での幅",Entry.MaxWidthPxDesktop,Value=>{
            Entry.MaxWidthPxDesktop=(int)MathF.Round(Value);
            this.Edited();
        }));
        Put.Add(DccFields.Number("縦長での幅",Entry.MaxWidthPxMobile,Value=>{
            Entry.MaxWidthPxMobile=(int)MathF.Round(Value);
            this.Edited();
        }));
        foreach(var Locale in this.Recipe.SupportedLocales){
            Entry.Translations.TryGetValue(Locale,out var Text);
            Put.Add(DccFields.Text(Locale,Text??"",Value=>{
                Entry.Translations[Locale]=Value;
                this.Edited();
            },"まだ文がありません",HasLines:true));
            if(Entry.Originals.TryGetValue(Locale,out var Original)){
                Put.Add(Ui.Button("undo","元の文に戻す："+Original,()=>{
                    DccLocalizationEngine.Restore(this.Recipe,Entry.Key,Locale);
                    this.Edited(Rebuild:true);
                }));
            }
        }
        var Remove=Ui.Button("trash","この言葉を消す");
        Remove.Click+=(_,_)=>DccFields.Ask(Remove,$"「{Entry.Key}」を、全部の言語の文ごと消します。使っている画面では、名前がそのまま出ます。","消す",()=>{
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
            this.TroublePanel.Children.Add(Ui.Line("error",$"{Issue.Locale}：{Issue.TargetDevice}ではみ出します",$"{Issue.EstimatedWidthPx:0} / {Issue.MaxWidthPx}"));
            this.TroublePanel.Children.Add(DccFields.Text("短い文の候補",Next,Value=>Next=Value));
            this.TroublePanel.Children.Add(Ui.Button("check","この文に替える（元の文は残す）",()=>{
                if(DccRecipeBar.Attempt(this.Tell,()=>DccLocalizationEngine.Shorten(this.Recipe,Issue.Key,Issue.Locale,Next))){this.Edited(Rebuild:true);}
            }));
        }
        foreach(var Timing in Found.SubtitleTimings.Where(Timing=>Timing.Key==Entry.Key)){
            this.TroublePanel.Children.Add(Ui.Line("clock",$"{Timing.Locale}：読む時間の目安",$"{Timing.DurationSeconds:0.0} 秒"));
        }
    }

    private void FillTable(){
        this.TablePanel.Children.Clear();
        var Put=this.TablePanel.Children;
        Put.Add(Ui.Line("globe","表全体"));
        Put.Add(DccFields.Number("字の大きさ",this.Recipe.FontSizePx,Value=>{
            this.Recipe.FontSizePx=Value;
            this.Edited();
        }));
        Put.Add(DccFields.Choice("基準の言語",[..this.Recipe.SupportedLocales.Select(static Name=>(Name,Name))],this.Recipe.DefaultLocale,Value=>{
            this.Recipe.DefaultLocale=Value;
            this.Edited(Rebuild:true);
        }));
        var Row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        var Add=Ui.Button("plus","言語を足す");
        Add.Click+=(_,_)=>this.AskName(Add,"足す言語（例 fr、pt-BR）","足す",Name=>{
            DccLocalizationEngine.AddLocale(this.Recipe,Name);
            this.Edited(Rebuild:true);
        });
        var Remove=Ui.Button("trash","言語を消す");
        Remove.Click+=(_,_)=>this.ShowLocales(Remove);
        Row.Children.Add(Add);
        Row.Children.Add(Remove);
        Put.Add(Row);
        Put.Add(DccFields.Note("文の無い所は、ゲームでは基準の言語の文が出ます。幅は、短い辺を 1080 とした画面での値です。保存すると、ゲームが読む表と、翻訳を頼むときの CSV も書き出します。"));
    }
    private void ShowLocales(FrameworkElement Anchor){
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        var Popup=Ui.Flyout(Panel);
        Panel.Children.Add(Ui.Text("選んだ言語の文を、全部消します。",Quiet:true));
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
        if(Tables.Count==0){throw new InvalidOperationException($"ゲームの {DccLocalizationRecipe.Folder} に、言葉の表がありません。");}
        var Panel=new StackPanel{Spacing=UiScale.Gap,MaxWidth=UiScale.Size(360)};
        var Popup=Ui.Flyout(Panel);
        Panel.Children.Add(Ui.Text("ゲームの表を、この画面で直せるようにします。文は変わりません。",Quiet:true));
        if(this.HasEdits){Panel.Children.Add(Ui.Text("今の編集は保存していません。取り込むと消えます。",Quiet:true));}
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
        var Where="遊ぶ言語を決める「遊ぶ言語」を、シーンに置きました。";
        if(!Placed){Where="シーンを開いていないので、遊ぶ言語を決める物は置いていません。";}
        this.Tell($"保存しました · {Saved.RelativePath} · {Where}画面の部品の「言葉の表の名前」で選ぶと、ゲームに出ます。");
    });
}
