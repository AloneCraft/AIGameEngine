using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using AIGameEngine.Authoring;
namespace AIGameEngine.Studio;
public sealed partial class StudioPage{
    private readonly CubeViewport NavigationPreview=new(){Animate=false};
    private Microsoft.UI.Xaml.Input.Pointer?TouchOrbitPointer;
    private Windows.Foundation.Point TouchOrbitStart,TouchOrbitLast;
    private bool TouchOrbiting;
    private readonly ViewportTransformShortcut TransformShortcuts=new();
    private string[]LibraryFiles=[];
    private string?OpenScenePath;
    private Document?ViewportDocument;
    private ScenePreviewGeometry?SceneGeometry;
    private CancellationTokenSource?ViewportLoad;
    private enum StudioMode{Scene,Code,Specification,Assets,Ai}
    private enum DetailsTab{Details,Hierarchy,Ecs}
    private StudioMode ActiveMode;
    private DetailsTab ActiveDetails;
    private bool FileProjectSelected;
    private bool AssetDetailsSelected;
    private bool UpdatingDetails;
    private double ProjectWidth=236;
    private double DetailsWidth=332;
    private string?LastCodePath;
    private string?LastSpecificationPath;
    private readonly Dictionary<string,string>LastSceneNodes=new(StringComparer.Ordinal);
    private static bool IsScenePath(string PathName)=>PathName.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)
        &&PathName.EndsWith(".json",StringComparison.OrdinalIgnoreCase);
    internal void ClearViewportInput(){
        this.TouchOrbitPointer=null;
        this.TouchOrbiting=false;
        this.NavigationPreview.ClearInput();
    }
    private void InitializeViewport(){
        AutomationProperties.SetName(this.NavigationPreview.InputHost,"シーンビューポート");
        this.NavigationPreview.KeyboardCommand=Key=>{
            if(Key==Windows.System.VirtualKey.Escape&&this.CancelGizmoDrag()){return true;}
            if(Key==Windows.System.VirtualKey.L
                &&(Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.RightControl)
                    &Windows.UI.Core.CoreVirtualKeyStates.Down)!=0){return this.BeginSolarShortcut();}
            if(this.ActiveNodeId==null){return false;}
            var Mode=this.TransformShortcuts.Resolve(Key);
            if(Mode==null){return false;}
            this.SetGizmoMode(Mode.Value.Mode,Mode.Value.Label);
            return true;
        };
        this.NavigationPreview.InputHost.KeyUp+=(_,Args)=>{
            if(Args.Key is Windows.System.VirtualKey.L or Windows.System.VirtualKey.RightControl or Windows.System.VirtualKey.Control){
                this.FinishSolarShortcut();
            }
        };
        this.NavigationPreview.InputHost.PointerPressed+=(_,Args)=>{
            var Point=Args.GetCurrentPoint(this.NavigationPreview.InputHost);
            if(Args.Pointer.PointerDeviceType==Microsoft.UI.Input.PointerDeviceType.Touch){
                if(this.SolarShortcut||this.BeginGizmoDrag(Args,Point.Position)){return;}
                this.TouchOrbitPointer=Args.Pointer;
                this.TouchOrbitStart=this.TouchOrbitLast=Point.Position;
                this.TouchOrbiting=false;
                if(!this.NavigationPreview.InputHost.CapturePointer(Args.Pointer)){
                    this.TouchOrbitPointer=null;
                    this.SelectViewportNode(Point.Position);
                }
                Args.Handled=true;
                return;
            }
            if(!Point.Properties.IsLeftButtonPressed){return;}
            if(this.SolarShortcut){return;}
            if(this.BeginGizmoDrag(Args,Point.Position)){return;}
            this.SelectViewportNode(Point.Position);
        };
        this.NavigationPreview.InputHost.PointerMoved+=this.MoveViewportPointer;
        this.NavigationPreview.InputHost.PointerReleased+=this.EndViewportPointer;
        this.NavigationPreview.InputHost.PointerCaptureLost+=(_,_)=>{
            this.TouchOrbitPointer=null;
            this.TouchOrbiting=false;
            this.CancelGizmoDrag();
        };
        this.NavigationPreview.InputHost.LostFocus+=(_,_)=>{
            this.TouchOrbitPointer=null;
            this.TouchOrbiting=false;
            this.CancelGizmoDrag();
        };
        this.NavigationPreview.SizeChanged+=(_,_)=>this.DrawGizmo();
        this.NavigationPreview.ViewChanged+=()=>this.DispatcherQueue.TryEnqueue(this.DrawGizmo);
        this.NavigationPreview.RegisterPropertyChangedCallback(CubeViewport.IsWebGpuInitializedProperty,(_,_)=>{
            if(this.NavigationPreview.IsWebGpuInitialized==false){
                this.ViewportNotice.Text="WebGPU ビューポートを利用できません。";
            }else{
                this.ViewportNotice.Text="WebGPU を初期化しています…";
            }
            if(this.NavigationPreview.IsWebGpuInitialized==true){
                this.ViewportNotice.Visibility=Visibility.Collapsed;
            }else{
                this.ViewportNotice.Visibility=Visibility.Visible;
            }
            this.DrawGizmo();
        });
        this.SetViewportMode(true);
        this.WorkspaceGrid.SizeChanged+=(_,_)=>this.UpdatePanelWidths();
    }
    private void MoveViewportPointer(object Sender,PointerRoutedEventArgs Args){
        if(this.TouchOrbitPointer?.PointerId==Args.Pointer.PointerId){
            var Position=Args.GetCurrentPoint(this.NavigationPreview.InputHost).Position;
            if(!this.TouchOrbiting){
                var X=Position.X-this.TouchOrbitStart.X;
                var Y=Position.Y-this.TouchOrbitStart.Y;
                if(X*X+Y*Y<36){this.TouchOrbitLast=Position;return;}
                this.TouchOrbiting=true;
            }
            var DeltaX=Position.X-this.TouchOrbitLast.X;
            var DeltaY=Position.Y-this.TouchOrbitLast.Y;
            this.NavigationPreview.Orbit((float)-DeltaX*.006f,(float)DeltaY*.006f);
            this.TouchOrbitLast=Position;
            Args.Handled=true;
            return;
        }
        this.MoveGizmoDrag(Sender,Args);
    }
    private void EndViewportPointer(object Sender,PointerRoutedEventArgs Args){
        if(this.TouchOrbitPointer?.PointerId==Args.Pointer.PointerId){
            var Position=Args.GetCurrentPoint(this.NavigationPreview.InputHost).Position;
            if(!this.TouchOrbiting){this.SelectViewportNode(Position);}
            this.TouchOrbitPointer=null;
            this.TouchOrbiting=false;
            this.NavigationPreview.InputHost.ReleasePointerCapture(Args.Pointer);
            Args.Handled=true;
            return;
        }
        this.EndGizmoDrag(Sender,Args);
    }
    private(ScenePreviewGeometry Geometry,string Id,System.Numerics.Vector3 Position)?PlacementHit;
    private System.Numerics.Vector3?SelectedSurfacePosition{
        get{
            if(this.PlacementHit is{}Hit&&ReferenceEquals(Hit.Geometry,this.SceneGeometry)&&Hit.Id==this.ActiveNodeId){
                return Hit.Position;
            }else{
                return null;
            }
        }
    }
    private void SelectViewportNode(Windows.Foundation.Point Position){
        if(this.SceneGeometry is not{}Geometry){return;}
        var Ray=this.NavigationPreview.PointerRay(Position);
        this.PlacementHit=null;
        if(Geometry.PickHit(Ray.Origin,Ray.Direction,Ray.Near,Ray.Far)is not{}Hit){return;}
        var Id=Hit.Id;
        this.PlacementHit=(Geometry,Id,Ray.Origin+Ray.Direction*Hit.Distance);
        var Match=this.Nodes.Items.OfType<Grid>().FirstOrDefault(Row=>Row.Tag is SceneEntry Node&&Node.Id==Id);
        if(Match!=null){this.Nodes.SelectedItem=Match;}
    }
    private void ShowViewport(object Sender,RoutedEventArgs Args){
        this.Command(Sender,()=>{
            if(this.OpenScenePath is{}ScenePath&&this.Current?.Path!=ScenePath){this.OpenProjectFile(ScenePath);}
            this.SetViewportMode(true);
            if(this.Current is{}Doc&&IsScenePath(Doc.Path)){
                this.FlushInspector();
                this.RefreshSceneViewport(Doc with{Text=this.Code.Text});
            }
            this.NavigationPreview.InputHost.Focus(FocusState.Programmatic);
        });
    }
    private async void RefreshSceneViewport(Document?Doc,bool Reload=false){
        if(this.Lifetime.IsCancellationRequested||(!Reload&&Doc==this.ViewportDocument)){return;}
        this.PlacementHit=null;
        if(Reload||Doc!=this.ViewportDocument){this.CancelGizmoDrag();this.ClearPhysicsOverlay();}
        this.ViewportLoad?.Cancel();
        var Frame=Doc?.Path!=this.ViewportDocument?.Path||this.SceneGeometry?.Vertices.Length is null or 0;
        this.ViewportDocument=Doc;
        if(Doc==null||this.Game is not{}Name){
            this.SceneGeometry=null;
            this.NavigationPreview.ShowScene(null,default,1,false);
            this.ViewportTitle.Text="シーンビューポート";
            this.UpdateWorkTab();
            this.SceneNotice.Text="";
            return;
        }
        if(Frame){
            this.SceneGeometry=null;
            this.NavigationPreview.ShowScene([],default,1,false);
        }
        this.ViewportTitle.Text=Path.GetFileNameWithoutExtension(Doc.Path);
        this.UpdateWorkTab();
        this.SceneNotice.Text="シーンを読み込み中…";
        using var Load=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        this.ViewportLoad=Load;
        try{
            var Directory=this.Workspace.GameDirectory(Name);
            var Assets=this.Workspace.TemplateAssetDirectory(Name);
            var Geometry=await Task.Run(()=>ScenePreviewGeometry.Read(Doc.Text,Directory,Assets,Load.Token));
            if(Geometry==null||Load.IsCancellationRequested){return;}
            this.SceneGeometry=Geometry;
            this.NavigationPreview.ShowScene(Geometry.Vertices,Geometry.Center,Geometry.Radius,Frame,Geometry);
            this.HighlightSceneNode();
            if(Geometry.MissingAssets>0){
                this.SceneNotice.Text=$"読み込めないモデル {Geometry.MissingAssets} 件";
            }else if(Geometry.Vertices.Length==0){
                this.SceneNotice.Text="描画できるメッシュがありません";
            }else{
                this.SceneNotice.Text="";
            }
        }catch(OperationCanceledException)when(Load.IsCancellationRequested){}catch(Exception Error){
            if(!Load.IsCancellationRequested){
                this.ViewportDocument=null;
                this.SceneGeometry=null;
                this.NavigationPreview.ShowScene([],default,1,false);
                this.SceneNotice.Text=Error.Message;
            }
        }finally{if(this.ViewportLoad==Load){this.ViewportLoad=null;}}
    }
    private void HighlightSceneNode(){
        int 選んだ値;
        if(this.SceneGeometry is{}Geometry&&this.ActiveNodeId is{}Id){
            選んだ値=Array.IndexOf(Geometry.Nodes,Id);
        }else{
            選んだ値=-1;
        }
        this.NavigationPreview.HighlightNode(
            選んだ値);
        this.UpdateDetails();
        this.DrawGizmo();
    }
    private void ShowSource(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(IsSpecificationPath(this.Current?.Path)||this.Current==null||IsScenePath(this.Current.Path)){
            var CodePath=this.LastCodePath??this.LibraryFiles.FirstOrDefault(PathName=>PathName.EndsWith(".cs",StringComparison.OrdinalIgnoreCase));
            if(CodePath!=null){this.OpenProjectFile(CodePath);}
        }
        this.SetStudioMode(StudioMode.Code);
        this.ShowProjectFiles();
        this.Code.Focus(FocusState.Programmatic);
    });
    private void SetViewportMode(bool Show){
        if(Show){
            this.SetStudioMode(StudioMode.Scene);
        }else if(IsSpecificationPath(this.Current?.Path)){
            this.SetStudioMode(StudioMode.Specification);
        }else{
            this.SetStudioMode(StudioMode.Code);
        }
    }
    private static bool IsSpecificationPath(string?PathName)=>PathName?.EndsWith(".md",StringComparison.OrdinalIgnoreCase)==true;
    private void SetStudioMode(StudioMode Mode){
        if(Mode!=StudioMode.Specification&&this.MermaidView!=null){this.CloseMermaidPreview();}
        this.ActiveMode=Mode;
        var Scene=Mode==StudioMode.Scene;
        this.ViewportTab.IsChecked=Scene;
        this.SourceTab.IsChecked=Mode==StudioMode.Code;
        this.SpecificationTab.IsChecked=Mode==StudioMode.Specification;
        this.AssetsTab.IsChecked=Mode==StudioMode.Assets;
        this.AiModeTab.IsChecked=Mode==StudioMode.Ai;
        this.ViewportDock.Visibility=VisibleWhen(Scene);
        this.SourceDock.Visibility=VisibleWhen(Mode is StudioMode.Code or StudioMode.Specification);
        this.AssetWorkDock.Visibility=VisibleWhen(Mode==StudioMode.Assets);
        this.AiWorkDock.Visibility=VisibleWhen(Mode==StudioMode.Ai);
        Grid NewThumbnailHost;
        if(Mode==StudioMode.Assets){
            NewThumbnailHost=this.ExpandedAssetThumbnailHost;
        }else{
            NewThumbnailHost=this.AssetThumbnailHost;
        }
        if(this.AssetThumbnail.Parent is Panel OldThumbnailHost&&OldThumbnailHost!=NewThumbnailHost){
            OldThumbnailHost.Children.Remove(this.AssetThumbnail);
            NewThumbnailHost.Children.Add(this.AssetThumbnail);
        }
        this.PreviewButton.Visibility=VisibleWhen(Scene);
        if(Scene&&this.MainViewport.Children.Count==0){this.MainViewport.Children.Add(this.NavigationPreview.InputHost);}
        if(!Scene){
            this.ClearViewportInput();
            this.MainViewport.Children.Clear();
        }
        this.UpdateWorkTab();
        this.UpdateDetails();
    }
    private void UpdateWorkTab(){
        var 文書の題=this.Current?.Path;
        if(文書の題==null){
            if(this.ActiveMode==StudioMode.Specification){
                文書の題="仕様";
            }else{
                文書の題="コード";
            }
        }
        var Title=this.ActiveMode switch{
            StudioMode.Scene=>this.ViewportTitle.Text,
            StudioMode.Assets=>"アセット",
            StudioMode.Ai=>"AI管理",
            _=>文書の題
        };
        if(this.HasChanges){
            this.WorkTabTitle.Text=$"未保存 · {Title}";
        }else{
            this.WorkTabTitle.Text=Title;
        }
    }
    private void SelectStudioMode(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Mode=Enum.Parse<StudioMode>((string)((ToggleButton)Sender).Tag);
        this.SetStudioMode(Mode);
        if(Mode==StudioMode.Ai){this.OpenAiPane(Sender,Args);}
        if(Mode==StudioMode.Assets){
            this.RevealPanel(this.ProjectPanelToggle);
            this.AssetLibraryToggle.IsChecked=true;
            this.ShowDetails(DetailsTab.Details);
        }
        if(Mode==StudioMode.Specification){
            this.RevealPanel(this.ProjectPanelToggle);
            this.FileProjectSelected=false;
            this.AssetLibraryToggle.IsChecked=false;
            this.UpdateProjectTab();
            var DocumentPath=this.LastSpecificationPath??this.LibraryFiles.FirstOrDefault(PathName=>Path.GetFileName(PathName)=="GameDesign.md")
                ??this.LibraryFiles.FirstOrDefault(IsSpecificationPath);
            if(!IsSpecificationPath(this.Current?.Path)&&DocumentPath!=null){this.OpenProjectFile(DocumentPath);}
        }
    });
    private void SelectDetailsTab(object Sender,RoutedEventArgs Args)=>
        this.ShowDetails(Enum.Parse<DetailsTab>((string)((ToggleButton)Sender).Tag));
    private void ShowDetails(DetailsTab Tab){
        this.ActiveDetails=Tab;
        this.ChatTab.IsChecked=false;
        this.UpdateDetails();
        this.RevealPanel(this.DetailsPanelToggle);
    }
    private void OpenAiPane(object Sender,RoutedEventArgs Args){
        this.RevealPanel(this.DetailsPanelToggle);
        this.ChatTab.IsChecked=true;
        this.Prompt.Focus(FocusState.Programmatic);
    }
    private void ToggleChat(object Sender,RoutedEventArgs Args){
        if(this.ChatDock==null||this.UpdatingDetails){return;}
        this.UpdateDetails();
        if(this.ChatTab.IsChecked==true){this.Prompt.Focus(FocusState.Programmatic);}
    }
    private void UpdateDetails(){
        if(this.ChatDock==null){return;}
        this.UpdatingDetails=true;
        try{
            var Chat=this.ChatTab.IsChecked==true;
            var Hierarchy=this.ActiveDetails==DetailsTab.Hierarchy;
            var Inspect=this.ActiveDetails==DetailsTab.Details;
            var Asset=Inspect&&this.AssetLibraryToggle.IsChecked==true
                &&(this.AssetDetailsSelected||this.ActiveMode==StudioMode.Assets);
            this.InspectTab.IsChecked=!Chat&&Inspect;
            this.HierarchyTab.IsChecked=!Chat&&Hierarchy;
            this.EcsTab.IsChecked=!Chat&&!Inspect&&!Hierarchy;
            this.ChatDock.Visibility=VisibleWhen(Chat);
            this.AssetInspector.Visibility=VisibleWhen(!Chat&&Asset);
            this.SceneDock.Visibility=VisibleWhen(!Chat&&!Asset);
            this.HierarchyDock.Visibility=VisibleWhen(Hierarchy);
            this.ComponentView.Visibility=VisibleWhen(!Hierarchy&&this.ActiveNodeId!=null);
            this.EntityActions.Visibility=VisibleWhen(Inspect);
            this.NoEntityNotice.Visibility=VisibleWhen(!Hierarchy&&this.ActiveNodeId==null);
        }finally{this.UpdatingDetails=false;}
    }
    private static Visibility VisibleWhen(bool Show){
        if(Show){
            return Visibility.Visible;
        }else{
            return Visibility.Collapsed;
        }
    }
    private void RevealPanel(ToggleButton Panel){
        this.FocusModeToggle.IsChecked=false;
        Panel.IsChecked=true;
        this.UpdatePanelWidths();
    }
    private void HideProjectPanel(object Sender,RoutedEventArgs Args){
        this.ProjectPanelToggle.IsChecked=false;
        this.UpdatePanelWidths();
    }
    private void HideDetailsPanel(object Sender,RoutedEventArgs Args){
        this.DetailsPanelToggle.IsChecked=false;
        this.UpdatePanelWidths();
    }
    private void ToggleStudioPanel(object Sender,RoutedEventArgs Args){
        if(Sender!=this.FocusModeToggle&&this.FocusModeToggle.IsChecked==true){
            this.RevealPanel((ToggleButton)Sender);
            return;
        }
        this.UpdatePanelWidths();
    }
    private void UpdatePanelWidths(){
        var Focus=this.FocusModeToggle.IsChecked==true;
        var Project=!Focus&&this.ProjectPanelToggle.IsChecked==true;
        var Details=!Focus&&this.DetailsPanelToggle.IsChecked==true;
        var Available=Math.Max(0,this.WorkspaceGrid.ActualWidth-this.RailColumn.Width.Value-162);
        double 選んだ値2;
        if(Project){
            選んだ値2=this.ProjectWidth;
        }else{
            選んだ値2=0;
        }
        double 選んだ値;
        if(Details){
            選んだ値=this.DetailsWidth;
        }else{
            選んだ値=0;
        }
        var Desired=選んだ値2+選んだ値;
        double Scale;
        if(this.WorkspaceGrid.ActualWidth<=0||Desired==0){
            Scale=1;
        }else{
            Scale=Math.Min(1,Available/Desired);
        }
        double 選んだ値3;
        if(Project){
            選んだ値3=Math.Max(128,this.ProjectWidth*Scale);
        }else{
            選んだ値3=0;
        }
        this.ProjectColumn.Width=new(選んだ値3);
        double 選んだ値4;
        if(Details){
            選んだ値4=Math.Max(184,this.DetailsWidth*Scale);
        }else{
            選んだ値4=0;
        }
        this.DetailsColumn.Width=new(選んだ値4);
        double 選んだ値5;
        if(Project){
            選んだ値5=4;
        }else{
            選んだ値5=0;
        }
        this.ProjectGripColumn.Width=new(選んだ値5);
        double 選んだ値6;
        if(Details){
            選んだ値6=4;
        }else{
            選んだ値6=0;
        }
        this.DetailsGripColumn.Width=new(選んだ値6);
        this.ContentDock.Visibility=VisibleWhen(Project);
        this.DetailsPanel.Visibility=VisibleWhen(Details);
    }
    private void ResizeRail(object Sender,DragDeltaEventArgs Args){
        var Width=Math.Clamp(this.RailColumn.Width.Value+Args.HorizontalChange,36,150);
        this.RailColumn.Width=new(Width);
        foreach(var Button in new[]{this.ViewportTab,this.SourceTab,this.SpecificationTab,this.AssetsTab,this.AiModeTab,
            this.ProjectPanelToggle,this.DetailsPanelToggle,this.FocusModeToggle}){
            ((StackPanel)Button.Content).Children[1].Visibility=VisibleWhen(Width>=88);
        }
        this.UpdatePanelWidths();
    }
    private void ResizeProject(object Sender,DragDeltaEventArgs Args){
        this.ProjectWidth=Math.Clamp(this.ProjectWidth+Args.HorizontalChange,150,450);
        this.UpdatePanelWidths();
    }
    private void ResizeDetails(object Sender,DragDeltaEventArgs Args){
        this.DetailsWidth=Math.Clamp(this.DetailsWidth-Args.HorizontalChange,210,520);
        this.UpdatePanelWidths();
    }
    private void FocusProjectSearch(object Sender,RoutedEventArgs Args){
        this.RevealPanel(this.ProjectPanelToggle);
        this.FileSearch.Focus(FocusState.Programmatic);
    }
    private void ToggleSettings(object Sender,RoutedEventArgs Args){
        if(this.SettingsDock.Visibility==Visibility.Visible){this.AiApiKeyInput.Password="";}
        this.SettingsDock.Visibility=VisibleWhen(this.SettingsDock.Visibility==Visibility.Collapsed);
    }
    private void CloseSettingsFromBackdrop(object Sender,PointerRoutedEventArgs Args){
        this.AiApiKeyInput.Password="";
        this.SettingsDock.Visibility=Visibility.Collapsed;
        Args.Handled=true;
    }
    private void OpenPlacement(object Sender,RoutedEventArgs Args){
        this.RevealPanel(this.ProjectPanelToggle);
        this.AssetLibraryToggle.IsChecked=true;
        this.ShowDetails(DetailsTab.Details);
    }
    private void SelectProjectTab(object Sender,RoutedEventArgs Args){
        this.FileProjectSelected=Sender==this.FileProjectTab;
        this.AssetLibraryToggle.IsChecked=false;
        this.UpdateProjectTab();
    }
    private void ShowProjectFiles(){
        this.RevealPanel(this.ProjectPanelToggle);
        this.FileProjectSelected=true;
        this.AssetLibraryToggle.IsChecked=false;
        this.UpdateProjectTab();
    }
    private void UpdateProjectTab(){
        var Assets=this.AssetLibraryToggle.IsChecked==true;
        this.GameProjectTab.IsChecked=!Assets&&!this.FileProjectSelected;
        this.FileProjectTab.IsChecked=!Assets&&this.FileProjectSelected;
        this.FileLibrary.Visibility=VisibleWhen(!Assets&&this.FileProjectSelected);
        this.GameProject.Visibility=VisibleWhen(!Assets&&!this.FileProjectSelected);
        this.AssetLibrary.Visibility=VisibleWhen(Assets);
        this.AssetImportTools.Visibility=VisibleWhen(Assets);
        this.UpdateDetails();
    }
    private void RefreshGameProject(IEnumerable<string>Paths,string?Selected){
        if(this.GameProjectItems==null){return;}
        var VisiblePaths=Paths.ToArray();
        var Items=this.GameProjectItems.Children;
        Items.Clear();
        AddGroup("ゲーム概要",VisiblePaths.Where(IsSpecificationPath),"▤");
        AddGroup("シーン",VisiblePaths.Where(IsScenePath),"◇");
        void AddGroup(string Name,IEnumerable<string>Group,string Icon){
            var Rows=Group.ToArray();
            if(Rows.Length==0){return;}
            Items.Add(new TextBlock{Text=Name,FontSize=this.ContentTextSize,LineHeight=this.ContentTextSize,
                LineStackingStrategy=LineStackingStrategy.BlockLineHeight,Opacity=.8,
                FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,Margin=new Thickness(1,0,1,0)});
            foreach(var PathName in Rows){
                string Label;
                if(IsScenePath(PathName)){
                    Label=Path.GetFileNameWithoutExtension(PathName);
                }else{
                    Label=Path.GetFileName(PathName);
                }
                var Content=new Grid{ColumnSpacing=1};
                Content.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                Content.ColumnDefinitions.Add(new ColumnDefinition());
                Content.Children.Add(new TextBlock{Text=Icon,FontSize=this.ContentTextSize,
                    LineHeight=this.ContentTextSize,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,VerticalAlignment=VerticalAlignment.Center});
                var Title=new TextBlock{Text=Label,FontSize=this.ContentTextSize,VerticalAlignment=VerticalAlignment.Center,
                    CharacterSpacing=-50,LineHeight=this.ContentTextSize,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,
                    TextTrimming=TextTrimming.CharacterEllipsis};
                Grid.SetColumn(Title,1);
                Content.Children.Add(Title);
                var Row=new ToggleButton{Content=Content,Style=(Style)this.Resources["StudioNav"],FontSize=this.ContentTextSize,
                    HorizontalContentAlignment=HorizontalAlignment.Stretch,
                    IsChecked=Selected==PathName,Tag=PathName};
                ToolTipService.SetToolTip(Row,PathName);
                AutomationProperties.SetName(Row,Label);
                Row.Click+=this.OpenGameProjectItem;
                Items.Add(Row);
            }
        }
    }
    private void OpenGameProjectItem(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        try{this.OpenProjectFile((string)((ToggleButton)Sender).Tag);}finally{this.UpdateGameProjectSelection();}
    });
    private void UpdateGameProjectSelection(){
        foreach(var Row in this.GameProjectItems.Children.OfType<ToggleButton>()){
            Row.IsChecked=(string)Row.Tag==this.Current?.Path;
        }
    }
    private void ToggleLog(object Sender,RoutedEventArgs Args){
        if(this.LogTab.IsChecked==true){
            this.Inspector.Visibility=Visibility.Visible;
        }else{
            this.Inspector.Visibility=Visibility.Collapsed;
        }
    }
    private void FilterFiles(object Sender,TextChangedEventArgs Args){
        if(this.Files!=null){this.ApplyFileFilter(this.Current?.Path);}
        if(this.AssetTree!=null&&this.AssetLibraryToggle.IsChecked==true){this.RefreshAssetLibrary();}
    }
    private void ApplyFileFilter(string?Selected){
        var WasSwitching=this.Switching;
        this.Switching=true;
        try{
            var Query=this.FileSearch.Text.Trim();
            string[]Results;
            if(Query.Length==0){
                Results=this.LibraryFiles;
            }else{
                Results=this.LibraryFiles.Where(Name=>Name.Contains(Query,StringComparison.OrdinalIgnoreCase)).ToArray();
            }
            this.Files.ItemsSource=Results;
            this.Files.SelectedItem=Selected;
            this.RefreshGameProject(Results,Selected);
        }finally{this.Switching=WasSwitching;}
    }
}
