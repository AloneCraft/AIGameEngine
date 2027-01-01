using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace AIGameEngine.Studio;

/// <summary>「ホーム」と「レベル」のタブ、レベルの中に並べる窓、下段の切り替え。</summary>
public sealed partial class StudioPage{
    private const string ViewportPane="viewport",TimelinePane="timeline",SourcePane="source",OutlinerPane="outliner",
        DetailPane="details",ChatPane="ai",ContentPane="content",LogPane="log",
        MapTabPane="map",ProfileTabPane="profile",KeysPane="keys",HomeTabPane="home";
    private static readonly DockLayout FirstDocks=new(new DockSplit(1,true,[
        new DockSplit(.79,false,[new DockTabs(.62,[ViewportPane,TimelinePane,SourcePane],ViewportPane),new DockTabs(.38,[ContentPane,LogPane],ContentPane)]),
        new DockSplit(.21,false,[new DockTabs(.44,[OutlinerPane],OutlinerPane),new DockTabs(.56,[DetailPane,ChatPane],DetailPane)]),
    ]),[]);
    /// <summary>初めは閉じている窓も入れた並び。閉じている窓は、中央のタブに加わって開く。</summary>
    private static DockLayout MakeGuide()=>FirstDocks with{Root=AddToMiddle(FirstDocks.Root!,[MapTabPane,..ToolKinds.Select(static Kind=>ToolPrefix+Kind.Id),ProfileTabPane,KeysPane])};
    private static DockNode AddToMiddle(DockNode Node,string[] More)=>Node switch{
        DockTabs Tabs when Tabs.Panes.Contains(ViewportPane)=>Tabs with{Panes=[..Tabs.Panes,..More]},
        DockSplit Split=>Split with{Children=[..Split.Children.Select(Part=>AddToMiddle(Part,More))]},
        _=>Node,
    };
    private readonly Dictionary<string,CheckBox> PaneItems=new(StringComparer.Ordinal);
    /// <summary>いま見えている窓。見えたときに、中身を新しくする。</summary>
    private readonly HashSet<string> ShownPanes=new(StringComparer.Ordinal);
    /// <summary>最後に開いた窓。</summary>
    internal string? LatestPane{get;private set;}

    private void InitializeDocks(){
        this.AddToolPanes();
        DockHost.SetPane(this.Home,HomeTabPane);
        DockHost.SetTitle(this.Home,"ホーム");
        DockHost.SetIcon(this.Home,"home");
        this.Docks.Park(this.Home);
        this.Docks.MakeGrabbable(this.HomeTab,HomeTabPane);
        // ホームをつかんだら、付け先になるレベルの窓の並びを見せる。
        this.Docks.Grabbed+=Pane=>{
            if(Pane==HomeTabPane){this.ShowHome(false);}
        };
        this.ConnectOutside();
        this.Docks.Begin(FirstDocks,StudioSettings.Docks,MakeGuide());
        // ツールの窓は数が多いので、「ツール」メニューから開く。
        foreach(var Pane in this.Docks.PaneNames.Where(static Name=>Name!=HomeTabPane&&!IsToolPane(Name))){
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
        foreach(var Pane in this.Docks.PaneNames.ToArray()){
            if(!this.PaneShown(Pane)){this.ShownPanes.Remove(Pane);}
            else if(this.ShownPanes.Add(Pane)){this.PaneOpened(Pane);}
        }
        // ルックデブの下見は、その窓を開いている間だけ 3D 画面に出す。
        if(!this.Docks.Layout.Contains(ToolPrefix+"lookdev")){this.ShowToolLook(null);}
        // 切り離したホームを閉じたら、元の場所へ戻る。
        if(!this.Docks.Layout.Contains(HomeTabPane)){this.Home.Visibility=this.HomeFront?Visibility.Visible:Visibility.Collapsed;}
    }
    private void PaneOpened(string Pane){
        switch(Pane){
            case ContentPane:this.RefreshContent();return;
            case TimelinePane:this.RefreshTimelineView();return;
            case MapTabPane:this.LoadMap();return;
            case ProfileTabPane:this.LoadProfile();return;
            case HomeTabPane:this.Home.ShowGames(this.Workspace,this.Game);return;
            case var _ when IsToolPane(Pane):this.FillToolPane(Pane);return;
        }
    }
    /// <summary>メニューなどから窓を開く。もう見えていても、中身を新しくする。</summary>
    private void OpenPane(string Pane){
        this.CloseMenus();
        this.CloseSheets();
        this.LatestPane=Pane;
        this.ShownPanes.Remove(Pane);
        this.ShowPane(Pane);
        this.ShowDocks();
        var Content=this.Docks.ContentOf(Pane);
        this.DispatcherQueue.TryEnqueue(()=>{
            if(this.PaneShown(Pane)){this.FocusArea(Content);}
        });
    }
    /// <summary>ゲームが替わったので、ゲームの中身を見せる窓を読み直す。</summary>
    private void ReloadGamePanes(){
        this.ShownPanes.RemoveWhere(static Pane=>Pane is MapTabPane or ProfileTabPane||IsToolPane(Pane));
        this.ShowDocks();
    }

    /// <summary>ホームが、レベルの代わりに Studio の前面に出ている。</summary>
    private bool AtHome=>this.HomeFront;
    private bool HomeFront;
    /// <summary>窓が見えている。レベルの中の窓は、ホームが前に出ている間は見えない。外へ出した窓は見える。</summary>
    private bool PaneShown(string Pane)=>this.Docks.IsShown(Pane)&&(!this.AtHome||this.Docks.IsOutside(Pane));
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
        if(Show&&this.Docks.Layout.Contains(HomeTabPane)){
            // 切り離してあるときは、その窓を手前に出す。
            this.ShowHome(false);
            this.Docks.Show(HomeTabPane);
            return;
        }
        this.HomeTab.IsChecked=Show;
        this.LevelTab.IsChecked=!Show;
        if(Show==this.AtHome){return;}
        this.CloseMenus();
        this.HomeFront=Show;
        this.LevelArea.Visibility=Show?Visibility.Collapsed:Visibility.Visible;
        if(Show){
            this.Home.Visibility=Visibility.Visible;
            this.Home.ShowGames(this.Workspace,this.Game);
        }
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
        // 隠れている間に、窓が外へ移っていることがある。
        DockWindow.Settle(this.NavigationPreview.InputHost,this.MainViewport.XamlRoot);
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
