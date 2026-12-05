using AIGameEngine.Authoring;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
namespace AIGameEngine.Studio;
public sealed partial class BrowserFilesPane{
    private enum WorkspaceMode{Scene,Files,Specification,Assets,Ai}
    private enum ProjectView{Game,Files,Assets}
    private enum RightView{Details,Hierarchy,Ecs,Ai}
    private WorkspaceMode Mode;
    private ProjectView ProjectTab;
    private RightView RightTab;
    private string[]Paths=[];
    private Action<bool>?ViewportVisibilityChanged;
    private Action?FrameViewport;
    internal void AttachViewport(UIElement Surface,UIElement TransformTool,Action<bool>SetVisible,Action Frame){
        this.ViewportDock.Children.Insert(0,Surface);
        this.ViewportToolbar.Content=TransformTool;
        this.ViewportToolbar.Visibility=Visibility.Visible;
        this.ViewportVisibilityChanged=SetVisible;
        this.FrameViewport=Frame;
        this.UpdateWorkspace();
    }
    internal void ShowViewport()=>this.SetMode(WorkspaceMode.Scene);
    internal void SetViewportStatus(string Text)=>this.ViewportMessage.Text=Text;
    private void FrameAll(object Sender,RoutedEventArgs Args)=>this.FrameViewport?.Invoke();
    private void SelectMode(object Sender,RoutedEventArgs Args){
        var Mode=Enum.Parse<WorkspaceMode>((string)((ToggleButton)Sender).Tag);
        this.SetMode(Mode);
        switch(Mode){
            case WorkspaceMode.Scene:
                if(this.IsScene){this.PreviewScene(Sender,Args);}
                break;
            case WorkspaceMode.Files:
            case WorkspaceMode.Specification:
            case WorkspaceMode.Assets:
                this.ProjectTab=Mode switch{
                    WorkspaceMode.Specification=>ProjectView.Game,
                    WorkspaceMode.Assets=>ProjectView.Assets,
                    _=>ProjectView.Files
                };
                this.ProjectToggle.IsChecked=true;
                this.FocusToggle.IsChecked=false;
                this.UpdatePanels();
                this.UpdateFileList();
                if(Mode==WorkspaceMode.Assets){this.SetRightView(RightView.Details);}
                break;
            case WorkspaceMode.Ai:
                this.SetRightView(RightView.Ai);
                this.AiPrompt.Focus(FocusState.Programmatic);
                break;
        }
    }
    private void SetMode(WorkspaceMode Mode){
        this.Mode=Mode;
        this.UpdateWorkspace();
    }
    private void UpdateWorkspace(){
        var Scene=this.Mode==WorkspaceMode.Scene;
        var Editor=this.Mode is WorkspaceMode.Files or WorkspaceMode.Specification;
        var ShowFile=Editor&&this.Current!=null&&(this.Mode==WorkspaceMode.Files||IsSpecification(this.Current.Path));
        this.ViewportDock.Visibility=VisibleWhen(Scene);
        this.ViewportToolbar.Visibility=VisibleWhen(Scene&&this.ViewportToolbar.Content!=null);
        this.FrameAllButton.Visibility=VisibleWhen(Scene);
        this.Editor.Visibility=VisibleWhen(ShowFile);
        this.ModeMessage.Visibility=VisibleWhen(!Scene&&!ShowFile);
        this.ModeMessage.Text=this.Mode switch{
            WorkspaceMode.Specification=>"左の一覧から設計書を開いてください。",
            WorkspaceMode.Assets=>"左の一覧で素材を選択すると、右側にプレビューが表示されます。",
            WorkspaceMode.Ai=>"右の AI パネルから、開いているファイルへの指示を送信できます。",
            _=>"左の一覧からファイルを開いてください。"
        };
        switch(this.Mode){
            case WorkspaceMode.Scene:
                if(this.IsScene){
                    this.FileName.Text=System.IO.Path.GetFileNameWithoutExtension(this.Current!.Path);
                }else{
                    this.FileName.Text="シーン";
                }
                break;
            case WorkspaceMode.Assets:
                this.FileName.Text="アセット";
                break;
            case WorkspaceMode.Ai:
                this.FileName.Text="AI管理";
                break;
            default:
                if(ShowFile){
                    this.FileName.Text=this.Current!.Path;
                }else if(this.Mode==WorkspaceMode.Specification){
                    this.FileName.Text="仕様";
                }else{
                    this.FileName.Text="コード";
                }
                break;
        }
        this.CheckTab(this.Modes,this.Mode.ToString());
        this.ViewportVisibilityChanged?.Invoke(Scene);
        this.UpdateRightView();
    }
    private void SelectProjectView(object Sender,RoutedEventArgs Args){
        this.ProjectTab=Enum.Parse<ProjectView>((string)((ToggleButton)Sender).Tag);
        this.UpdateFileList();
    }
    private void FilterFiles(object Sender,TextChangedEventArgs Args){
        if(this.Files!=null){this.UpdateFileList();}
    }
    private void UpdateFileList(){
        this.CheckTab(this.ProjectTabs,this.ProjectTab.ToString());
        var Query=this.Search.Text.Trim();
        var Selected=this.Files.SelectedItem as string??this.Current?.Path;
        this.Files.ItemsSource=this.Paths.Where(PathName=>PathName.Contains(Query,StringComparison.OrdinalIgnoreCase)&&
            (this.ProjectTab switch{
                ProjectView.Game=>IsSpecification(PathName)||ChangeDescription.IsScene(PathName),
                ProjectView.Assets=>IsPreviewAsset(PathName),
                _=>true
            })).ToArray();
        this.Files.SelectedItem=Selected;
    }
    private static bool IsSpecification(string PathName)=>PathName.EndsWith(".md",StringComparison.OrdinalIgnoreCase);
    private static Visibility VisibleWhen(bool Show){
        if(Show){
            return Visibility.Visible;
        }else{
            return Visibility.Collapsed;
        }
    }
    private void CheckTab(Panel Tabs,string Key){
        foreach(var Tab in Tabs.Children.OfType<ToggleButton>()){Tab.IsChecked=(string)Tab.Tag==Key;}
    }
    private void SelectRightView(object Sender,RoutedEventArgs Args){
        this.SetRightView(Enum.Parse<RightView>((string)((ToggleButton)Sender).Tag));
        if(this.RightTab is RightView.Hierarchy or RightView.Ecs&&this.IsScene&&this.SceneMode.IsChecked!=true){
            this.SceneMode.IsChecked=true;
            this.ToggleScene(Sender,Args);
        }
    }
    private void SetRightView(RightView Tab){
        this.RightTab=Tab;
        this.DetailsToggle.IsChecked=true;
        this.FocusToggle.IsChecked=false;
        this.UpdatePanels();
        this.UpdateRightView();
    }
    private void UpdateRightView(){
        if(this.NoDetails==null){return;}
        var Chat=this.RightTab==RightView.Ai;
        var Asset=this.RightTab==RightView.Details&&(this.Mode==WorkspaceMode.Assets||
            this.Files.SelectedItem is string PathName&&IsPreviewAsset(PathName));
        var Scene=this.IsScene&&!Chat&&!Asset;
        this.CheckTab(this.DetailsTabs,this.RightTab.ToString());
        this.AiPane.Visibility=VisibleWhen(Chat);
        this.AssetDetails.Visibility=VisibleWhen(Asset);
        this.ScenePanel.Visibility=VisibleWhen(Scene);
        this.SceneFields.Visibility=VisibleWhen(Scene&&this.SceneMode.IsChecked==true);
        this.HierarchyDock.Visibility=VisibleWhen(this.RightTab==RightView.Hierarchy);
        this.EntityFields.Visibility=VisibleWhen(this.RightTab!=RightView.Hierarchy);
        this.NoDetails.Visibility=VisibleWhen(!Chat&&!Asset&&!Scene);
        if(this.Current==null){
            this.NoDetails.Text="ファイルまたはシーンを開いてください。";
        }else{
            this.NoDetails.Text=this.Current.Path;
        }
    }
    private void TogglePanels(object Sender,RoutedEventArgs Args)=>this.UpdatePanels();
    private void FocusSearch(object Sender,RoutedEventArgs Args){
        this.FocusToggle.IsChecked=false;
        this.ProjectToggle.IsChecked=true;
        this.UpdatePanels();
        this.Search.Focus(FocusState.Programmatic);
    }
    private void UpdatePanels(){
        var Focus=this.FocusToggle.IsChecked==true;
        var Project=!Focus&&this.ProjectToggle.IsChecked==true;
        var Details=!Focus&&this.DetailsToggle.IsChecked==true;
        var Available=Math.Max(0,this.ActualWidth-310);
        var 一覧の基準の幅=0;
        if(Project){
            一覧の基準の幅=236;
        }
        var 詳細の基準の幅=0;
        if(Details){
            詳細の基準の幅=300;
        }
        double Scale=1;
        if(this.ActualWidth>0){
            Scale=Math.Min(1,Available/(一覧の基準の幅+詳細の基準の幅+1));
        }
        double 一覧の幅=0;
        if(Project){
            一覧の幅=Math.Max(140,236*Scale);
        }
        double 詳細の幅=0;
        if(Details){
            詳細の幅=Math.Max(172,300*Scale);
        }
        this.ProjectColumn.Width=new(一覧の幅);
        this.DetailsColumn.Width=new(詳細の幅);
        this.ProjectPane.Visibility=VisibleWhen(Project);
        this.DetailsPane.Visibility=VisibleWhen(Details);
        this.SetContentWorkspaceVisible(Project);
    }
}
