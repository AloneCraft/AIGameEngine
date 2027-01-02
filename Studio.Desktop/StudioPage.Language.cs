using AIGameEngine.Contracts;
using Microsoft.UI.Xaml.Automation;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>表示言語を選ぶメニュー。選んだ言語は PC の設定に残し、画面を作り直して反映する。</summary>
public sealed partial class StudioPage{
    /// <summary>言語を替えた。窓を持つ側が、画面を作り直す。</summary>
    internal event Action? LanguageChanged;

    /// <summary>開いているゲームと場面。画面を作り直すときに、同じ所を開く。</summary>
    internal (string? Game,string? Scene) Opened=>(this.Game,this.Current is {} Doc&&IsScenePath(Doc.Path)?Doc.Path:null);

    private void InitializeLanguage(){
        var Now=UiText.Current;
        var Shown=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.InlineGap};
        Shown.Children.Add(FlagIcon.Of(Now));
        Shown.Children.Add(new TextBlock{Text=NativeName(Now),VerticalAlignment=VerticalAlignment.Center});
        Shown.Children.Add(new TextBlock{Text="▾",Opacity=.7,VerticalAlignment=VerticalAlignment.Center});
        this.LanguageButton.Content=Shown;
        var Title=T("表示言語","Display language","Idioma","显示语言","표시 언어");
        AutomationProperties.SetName(this.LanguageButton,Title);
        ToolTipService.SetToolTip(this.LanguageButton,Title);
        this.LanguageMenu.Children.Clear();
        foreach(var Language in Enum.GetValues<UiLanguage>()){
            var Row=new Grid{ColumnSpacing=UiScale.InlineGap};
            foreach(var Column in new[]{GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto,new GridLength(UiScale.Size(14))}){
                Row.ColumnDefinitions.Add(new(){Width=Column});
            }
            void Put(FrameworkElement Part,int Column){
                Grid.SetColumn(Part,Column);
                Row.Children.Add(Part);
            }
            Put(FlagIcon.Of(Language),0);
            Put(new TextBlock{Text=Name(Language),VerticalAlignment=VerticalAlignment.Center},1);
            Put(new TextBlock{Text=NativeName(Language),Opacity=.7,VerticalAlignment=VerticalAlignment.Center},2);
            if(Language==Now){Put(new UiIcon("check"),3);}
            var Item=new Button{Style=(Style)Ui.Style("UiMenuItem"),Content=Row,HorizontalContentAlignment=HorizontalAlignment.Stretch};
            AutomationProperties.SetName(Item,NativeName(Language));
            Item.Click+=(_,_)=>this.ChooseLanguage(Language);
            this.LanguageMenu.Children.Add(Item);
        }
    }

    private void OpenLanguageMenu(object Sender,RoutedEventArgs Args)=>this.ShowMenu(this.LanguageMenu,this.LanguageButton);

    private void ChooseLanguage(UiLanguage Chosen){
        this.CloseMenus();
        if(Chosen==UiText.Current){return;}
        //画面を作り直すので、途中の作業と、保存していない変更は残せない。
        if(this.Working||this.Answering>0){
            this.Status.Text=T("作業が終わってから言語を切り替えてください。","Switch the language after the current work finishes.",
                "Cambia el idioma cuando termine el trabajo en curso.","请在当前任务完成后切换语言。","작업이 끝난 뒤에 언어를 바꿔 주세요.");
            return;
        }
        if(this.PendingWork() is {} Work){
            this.Status.Text=T($"{Work.What}を保存してから言語を切り替えてください。",$"Save {Work.What} before switching the language.",
                $"Guarda {Work.What} antes de cambiar el idioma.",$"请先保存 {Work.What}，再切换语言。",$"{Work.What}을(를) 저장한 뒤 언어를 바꿔 주세요.");
            return;
        }
        if(!this.TrySaveOnClose()){return;}
        StudioSettings.Language=Chosen;
        UiText.Current=Chosen;
        this.LanguageChanged?.Invoke();
    }
}
