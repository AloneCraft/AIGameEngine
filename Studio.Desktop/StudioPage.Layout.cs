using Microsoft.UI.Xaml.Automation;
using AIGameEngine.Authoring;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private readonly CubeViewport NavigationPreview=new(){Animate=false};
    private string[] LibraryFiles=[];
    private string? OpenScenePath;
    private Document? ViewportDocument;
    private ScenePreviewGeometry? SceneGeometry;
    private CancellationTokenSource? ViewportLoad;
    private static bool IsScenePath(string PathName)=>PathName.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)
        &&PathName.EndsWith(".json",StringComparison.OrdinalIgnoreCase);
    internal void ClearViewportInput()=>this.NavigationPreview.ClearInput();

    private void InitializeViewport(){
        AutomationProperties.SetName(this.NavigationPreview.InputHost,"シーンビューポート");
        this.NavigationPreview.InputHost.PointerPressed+=(_,Args)=>{
            var Point=Args.GetCurrentPoint(this.NavigationPreview);
            if(!Point.Properties.IsLeftButtonPressed||this.SceneGeometry==null){return;}
            if(this.BeginGizmoDrag(Args,Point.Position)){return;}
            var (Origin,Direction)=this.NavigationPreview.PointerRay(Point.Position);
            var Id=this.SceneGeometry.Pick(Origin,Direction);
            if(Id!=null){this.Nodes.SelectedItem=this.Nodes.Items.OfType<Grid>().FirstOrDefault(Row=>((SceneEntry)Row.Tag).Id==Id);}
        };
        this.NavigationPreview.InputHost.PointerReleased+=this.EndGizmoDrag;
        this.NavigationPreview.InputHost.PointerCaptureLost+=(_,_)=>this.DragGizmo=null;
        this.NavigationPreview.SizeChanged+=(_,_)=>this.DrawGizmo();
        this.NavigationPreview.ViewChanged+=()=>this.DispatcherQueue.TryEnqueue(this.DrawGizmo);
        this.NavigationPreview.RegisterPropertyChangedCallback(CubeViewport.IsWebGpuInitializedProperty,(_,_)=>{
            this.ViewportNotice.Text=this.NavigationPreview.IsWebGpuInitialized==false
                ?"WebGPU ビューポートを利用できません。":"WebGPU を初期化しています…";
            this.ViewportNotice.Visibility=this.NavigationPreview.IsWebGpuInitialized==true?Visibility.Collapsed:Visibility.Visible;
            this.DrawPhysicsOverlay();
        });
        this.SetViewportMode(true);
    }

    private void ShowViewport(object Sender,RoutedEventArgs Args){
        this.Command(Sender,()=>{
            this.SetViewportMode(true);
            if(this.Current is { } Doc&&IsScenePath(Doc.Path)){
                this.FlushInspector();
                this.RefreshSceneViewport(Doc with{Text=this.Code.Text});
            }
            this.NavigationPreview.InputHost.Focus(FocusState.Programmatic);
        });
    }

    private async void RefreshSceneViewport(Document? Doc,bool Reload=false){
        if(!Reload&&Doc==this.ViewportDocument){return;}
        if(Reload||Doc!=this.ViewportDocument){this.ClearPhysicsOverlay();}
        this.ViewportLoad?.Cancel();
        var Frame=Doc?.Path!=this.ViewportDocument?.Path||this.SceneGeometry?.Vertices.Length is null or 0;
        this.ViewportDocument=Doc;
        if(Doc==null||this.Game is not { } Name){
            this.SceneGeometry=null;
            this.NavigationPreview.ShowScene(null,default,1,false);
            this.ViewportTitle.Text="シーンビューポート";
            this.SceneNotice.Text="";
            return;
        }
        if(Frame){
            this.SceneGeometry=null;
            this.NavigationPreview.ShowScene([],default,1,false);
        }
        this.ViewportTitle.Text=Path.GetFileNameWithoutExtension(Doc.Path);
        this.SceneNotice.Text="シーンを読み込み中…";
        using var Load=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        this.ViewportLoad=Load;
        try{
            var Directory=this.Workspace.GameDirectory(Name);
            var Assets=this.Workspace.TemplateAssetDirectory(Name);
            var Geometry=await Task.Run(()=>ScenePreviewGeometry.Read(Doc.Text,Directory,Assets,Load.Token),Load.Token);
            Load.Token.ThrowIfCancellationRequested();
            this.SceneGeometry=Geometry;
            this.NavigationPreview.ShowScene(Geometry.Vertices,Geometry.Center,Geometry.Radius,Frame,Geometry);
            this.HighlightSceneNode();
            this.SceneNotice.Text=Geometry.MissingAssets>0?$"読み込めないモデル {Geometry.MissingAssets} 件":
                Geometry.Vertices.Length==0?"描画できるメッシュがありません":"";
        }catch(OperationCanceledException)when(Load.IsCancellationRequested){}
        catch(Exception Error){
            if(!Load.IsCancellationRequested){
                this.ViewportDocument=null;
                this.SceneGeometry=null;
                this.NavigationPreview.ShowScene([],default,1,false);
                this.SceneNotice.Text=Error.Message;
            }
        }finally{if(this.ViewportLoad==Load){this.ViewportLoad=null;}}
    }

    private void HighlightSceneNode(){
        this.NavigationPreview.HighlightNode(
            this.SceneGeometry is { } Geometry&&this.ActiveNodeId is { } Id?Array.IndexOf(Geometry.Nodes,Id):-1);
        this.DrawGizmo();
    }
    private void ShowSource(object Sender,RoutedEventArgs Args){
        this.SetViewportMode(false);
        this.Code.Focus(FocusState.Programmatic);
    }
    private void SetViewportMode(bool Show){
        this.ViewportTab.IsChecked=Show;
        this.SourceTab.IsChecked=!Show;
        this.ViewportDock.Visibility=Show?Visibility.Visible:Visibility.Collapsed;
        this.SourceDock.Visibility=Show?Visibility.Collapsed:Visibility.Visible;
        if(Show&&this.MainViewport.Children.Count==0){this.MainViewport.Children.Add(this.NavigationPreview.InputHost);}
        if(!Show){this.MainViewport.Children.Clear();}
    }

    private void ToggleChat(object Sender,RoutedEventArgs Args){
        var Show=this.ChatTab.IsChecked==true;
        this.ChatDock.Visibility=Show?Visibility.Visible:Visibility.Collapsed;
        this.SceneDock.Visibility=Show?Visibility.Collapsed:Visibility.Visible;
        if(Show){this.Prompt.Focus(FocusState.Programmatic);}
    }
    private void ToggleLog(object Sender,RoutedEventArgs Args)=>
        this.Inspector.Visibility=this.LogTab.IsChecked==true?Visibility.Visible:Visibility.Collapsed;
    private void FilterFiles(object Sender,TextChangedEventArgs Args){
        if(this.Files!=null){this.ApplyFileFilter(this.Current?.Path);}
    }
    private void ApplyFileFilter(string? Selected){
        var WasSwitching=this.Switching;
        this.Switching=true;
        try{
            var Query=this.FileSearch.Text.Trim();
            this.Files.ItemsSource=Query.Length==0?this.LibraryFiles:
                this.LibraryFiles.Where(Name=>Name.Contains(Query,StringComparison.OrdinalIgnoreCase)).ToArray();
            this.Files.SelectedItem=Selected;
        }finally{this.Switching=WasSwitching;}
    }
}
