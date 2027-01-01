using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Automation;

namespace AIGameEngine.Studio;

/// <summary>
/// 表示言語のメニュー。閉じた状態は国旗と今の言語、開くと各言語を「今の言語で書いた呼び名」と「その言語自身の呼び名」で並べる。
/// 切り替わるのは、画面の定義に書いた文と、C# のコメントに書いた部品と値の名前と説明。コードで組み立てる文は、まだ日本語。
/// </summary>
public sealed partial class StudioPage{
    private StudioLanguage DisplayLanguage=StudioLanguage.Of(StudioSettings.Language);

    private readonly ScreenText FixedText=new();

    /// <summary>画面の定義に書いた文を、今の言語にする。部品が動く前（<c>InitializeComponent</c> の直後）に呼ぶ。</summary>
    private void InitializeLanguage(){
        this.FixedText.Collect(this.Content);
        this.FixedText.Show(this.DisplayLanguage);
    }

    private void ShowLanguage(){
        var Current=this.DisplayLanguage;
        var Closed=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        Closed.Children.Add(LanguageFlag.Of(Current.Code));
        Closed.Children.Add(Ui.Text(Current.OwnName));
        Closed.Children.Add(Ui.Text("▾",Quiet:true));
        this.LanguageButton.Content=Closed;
        AutomationProperties.SetName(this.LanguageButton,"表示言語 · "+Current.OwnName);
        this.LanguageMenu.Children.Clear();
        foreach(var Item in StudioLanguage.All){
            var Row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap*2};
            Row.Children.Add(LanguageFlag.Of(Item.Code));
            Row.Children.Add(Ui.Text(Item.NameIn(Current)+"　"+Item.OwnName));
            var Choose=new Button{Content=Row,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Left,Style=(Style)Application.Current.Resources["UiMenuItem"]};
            if(Item.Code==Current.Code){Choose.Background=Ui.Brush("UiVioletDim");}
            AutomationProperties.SetName(Choose,Item.NameIn(Current)+" "+Item.OwnName);
            Choose.Click+=(_,_)=>this.ChooseLanguage(Item);
            this.LanguageMenu.Children.Add(Choose);
        }
    }

    private void OpenLanguageMenu(object Sender,RoutedEventArgs Args)=>this.ShowMenu(this.LanguageMenu,this.LanguageButton);

    private void ChooseLanguage(StudioLanguage Chosen){
        this.CloseMenus();
        if(Chosen.Code==this.DisplayLanguage.Code){return;}
        this.DisplayLanguage=Chosen;
        StudioSettings.Language=Chosen.Code;
        this.ShowLanguage();
        this.FixedText.Show(Chosen);
        foreach(var (Pane,Item) in this.PaneItems){Ui.SetLabel(Item,this.Docks.TitleOf(Pane));}
        this.Docks.Refresh();
        //書きかけの値を保存してから、詳細の欄を作り直す。
        if(this.ActiveNodeId is {} Id){
            this.FlushInspector();
            this.ShowNode(Id);
        }
    }
}
