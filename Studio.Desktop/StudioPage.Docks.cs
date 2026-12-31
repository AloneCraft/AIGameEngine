using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace AIGameEngine.Studio;

/// <summary>「ホーム」と「レベル」のタブ、レベルの中に並べる窓、下段の切り替え。</summary>
public sealed partial class StudioPage{
    private const string ViewportPane="viewport",TimelinePane="timeline",SourcePane="source",OutlinerPane="outliner",
        DetailPane="details",ChatPane="ai",ContentPane="content",LogPane="log";
    private static readonly DockLayout FirstDocks=new(new DockSplit(1,true,[
        new DockSplit(.79,false,[new DockTabs(.62,[ViewportPane,TimelinePane,SourcePane],ViewportPane),new DockTabs(.38,[ContentPane,LogPane],ContentPane)]),
        new DockSplit(.21,false,[new DockTabs(.44,[OutlinerPane],OutlinerPane),new DockTabs(.56,[DetailPane,ChatPane],DetailPane)]),
    ]),[]);
    private readonly Dictionary<string,CheckBox> PaneItems=new(StringComparer.Ordinal);
    private bool ContentShown,TimelineShown;

    private void InitializeDocks(){
        this.Docks.Begin(FirstDocks,StudioSettings.Docks);
        foreach(var Pane in this.Docks.PaneNames){
            var Item=new CheckBox();
            Ui.SetIcon(Item,this.Docks.IconOf(Pane));
            Ui.SetLabel(Item,this.Docks.TitleOf(Pane));
            Item.Click+=(_,_)=>{
                if(this.AtHome){this.ShowPane(Pane);}else{this.Docks.Toggle(Pane);}
                this.CloseMenus();
            };
            this.PaneItems[Pane]=Item;
            this.PaneChecks.Children.Add(Item);
        }
        this.Docks.Changed+=this.ShowDocks;
        this.Docks.Settled+=()=>{
            try{StudioSettings.Docks=this.Docks.Layout;}
            catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){this.ShowError(Error);}
        };
    }

    /// <summary>窓の見え隠れが変わったときに、切り替えの印と、見えている間だけ動かすものを合わせる。</summary>
    private void ShowDocks(){
        foreach(var (Pane,Item) in this.PaneItems){Item.IsChecked=this.Docks.IsShown(Pane);}
        this.ContentToggle.IsChecked=this.PaneShown(ContentPane);
        this.LogToggle.IsChecked=this.PaneShown(LogPane);
        this.ChatToggle.IsChecked=this.PaneShown(ChatPane);
        Ui.SetLabel(this.PanelsButton,this.Docks.IsAlone?"元の並びに戻す":"中央だけを広げる");
        this.SyncViewport();
        this.ShowViewButtons();
        var (Content,Timeline)=(this.PaneShown(ContentPane),this.PaneShown(TimelinePane));
        if(Content&&!this.ContentShown){this.RefreshContent();}
        if(Timeline&&!this.TimelineShown){this.RefreshTimelineView();}
        (this.ContentShown,this.TimelineShown)=(Content,Timeline);
    }

    private bool AtHome=>this.Home.Visibility==Visibility.Visible;
    /// <summary>レベルの画面が出ていて、その中の窓が手前にある。</summary>
    private bool PaneShown(string Pane)=>!this.AtHome&&this.Docks.IsShown(Pane);
    private bool ViewportVisible=>this.PaneShown(ViewportPane);
    /// <summary>レベルの画面に移り、窓を手前に出す。</summary>
    internal void ShowPane(string Pane){
        this.ShowHome(false);
        this.Docks.Show(Pane);
    }
    /// <summary>レベルの画面では表示と非表示を切り替える。ホームからは、レベルの画面に移って出す。</summary>
    private void TogglePane(string Pane){
        if(this.AtHome){this.ShowPane(Pane);}else{this.Docks.Toggle(Pane);}
        this.ShowDocks();
    }

    private void ShowHome(bool Show){
        this.HomeTab.IsChecked=Show;
        this.LevelTab.IsChecked=!Show;
        if(Show==this.AtHome){return;}
        this.CloseMenus();
        this.Home.Visibility=Show?Visibility.Visible:Visibility.Collapsed;
        this.LevelArea.Visibility=Show?Visibility.Collapsed:Visibility.Visible;
        if(Show){this.Home.ShowGames(this.Workspace,this.Game);}
        this.ShowDocks();
        UiMotion.Enter(Show?this.Home:this.LevelArea,MenuMs,0);
    }
    private void ChooseHome(object Sender,RoutedEventArgs Args)=>this.ShowHome(true);
    private void ChooseLevel(object Sender,RoutedEventArgs Args)=>this.ShowHome(false);

    /// <summary>3D 画面は、見えている間だけ画面に置いて描く。隠れている間の編集は、見えたときに反映する。</summary>
    private void SyncViewport(){
        var Shown=this.ViewportVisible;
        this.SyncExtraViews(Shown);
        if(Shown==(this.MainViewport.Children.Count>0)){return;}
        if(!Shown){
            this.MainViewport.Children.Clear();
            return;
        }
        this.MainViewport.Children.Add(this.NavigationPreview.InputHost);
        if(this.Current is not {} Doc||!IsScenePath(Doc.Path)){return;}
        if(this.InspectorDirty){this.InspectorChanged();}else{this.RefreshSceneViewport(Doc with{Text=this.Code.Text});}
    }

    // ---- 窓を動かす操作 ----

    private void ToggleContent(object Sender,RoutedEventArgs Args)=>this.TogglePane(ContentPane);
    private void ToggleContentByKey(){
        var Inside=Contains(this.ContentDock,this.FocusedElement());
        this.TogglePane(ContentPane);
        if(this.PaneShown(ContentPane)){this.Browser.FocusItems();}
        else if(Inside&&this.ViewportVisible){this.NavigationPreview.InputHost.Focus(FocusState.Keyboard);}
    }
    private void ToggleLog(object Sender,RoutedEventArgs Args)=>this.TogglePane(LogPane);
    private void ToggleChat(object Sender,RoutedEventArgs Args){
        this.TogglePane(ChatPane);
        if(this.PaneShown(ChatPane)){this.Prompt.Focus(FocusState.Programmatic);}
    }
    private void StatusPanelTapped(object Sender,TappedRoutedEventArgs Args)=>this.TogglePane(LogPane);
    private void TogglePanels(object Sender,RoutedEventArgs Args)=>this.TogglePanels();
    /// <summary>中央に出している窓だけを広げる。中央の窓を閉じているときは、3D 画面を開いて広げる。</summary>
    private void TogglePanels(){
        this.ShowHome(false);
        var Middle=new[]{ViewportPane,TimelinePane,SourcePane}.FirstOrDefault(this.Docks.IsShown);
        if(Middle==null){
            this.Docks.Show(ViewportPane);
            Middle=ViewportPane;
        }
        this.Docks.ToggleAlone(Middle);
    }
    private void ResetDocks(object Sender,RoutedEventArgs Args){
        this.ShowHome(false);
        this.Docks.Reset();
    }

    // ---- 下段の入力欄 ----

    /// <summary>名前が 1 つに決まる操作は、その場で行う。決まらなければ、候補を「探す」に出す。</summary>
    private void CommandLineKeyDown(object Sender,KeyRoutedEventArgs Args){
        if(Args.Key!=VirtualKey.Enter){return;}
        Args.Handled=true;
        var Text=this.CommandLine.Text.Trim();
        if(Text.Length==0){return;}
        var Entries=this.FindEntries().ToArray();
        var Same=Entries.Where(Entry=>string.Equals(Entry.Label,Text,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(Same.Length==0){Same=Entries.Where(Entry=>Entry.Label.Contains(Text,StringComparison.OrdinalIgnoreCase)).ToArray();}
        if(Same.Length!=1){
            this.OpenFind(this.FindButton,new RoutedEventArgs());
            this.FindBox.Text=Text;
            return;
        }
        this.CommandLine.Text="";
        this.Command(this.CommandLine,()=>{
            Same[0].RequireUsable();
            Same[0].Run();
        });
    }
}
