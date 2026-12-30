using Microsoft.UI.Xaml.Automation;
using AIGameEngine.Authoring;
using Windows.System;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private readonly CubeViewport NavigationPreview=new(){Animate=false};
    private string[] LibraryFiles=[];
    private string? OpenScenePath;
    private Document? ViewportDocument;
    private ScenePreviewGeometry? SceneGeometry;
    /// <summary>最後に展開した場面の、元の文と、置いた場面を展開した文。</summary>
    private (string Text,string Expanded) ExpandedScene=("","");
    private CancellationTokenSource? ViewportLoad;
    private static bool IsScenePath(string PathName)=>PathName.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)
        &&PathName.EndsWith(".json",StringComparison.OrdinalIgnoreCase);
    internal void ClearViewportInput()=>this.NavigationPreview.ClearInput();

    private void InitializeViewport(){
        AutomationProperties.SetName(this.NavigationPreview.InputHost,"シーンビューポート");
        this.NavigationPreview.InputHost.PointerPressed+=(_,Args)=>{
            var Point=Args.GetCurrentPoint(this.NavigationPreview);
            if(!Point.Properties.IsLeftButtonPressed||this.SceneGeometry==null){return;}
            if(this.BeginSunDrag(Args,Point.Position)||this.BeginGizmoDrag(Args,Point.Position)){return;}
            var (Origin,Direction)=this.NavigationPreview.PointerRay(Point.Position);
            var Id=this.SceneGeometry.Pick(Origin,Direction);
            if(Id!=null){
                this.SelectNode(Id);
                this.NavigationPreview.InputHost.Focus(FocusState.Pointer);
            }
        };
        this.NavigationPreview.InputHost.PointerReleased+=this.EndGizmoDrag;
        this.NavigationPreview.InputHost.PointerMoved+=this.MoveGizmo;
        this.NavigationPreview.InputHost.PointerExited+=(_,_)=>{
            if(this.DragGizmo==null&&this.ViewGizmo?.PointAt(null)==true){this.NavigationPreview.Invalidate();}
        };
        this.NavigationPreview.InputHost.PointerCaptureLost+=(_,_)=>{
            this.CancelGizmoDrag();
            if(this.SunDragging){this.CancelSun();}
        };
        this.NavigationPreview.InputHost.LostFocus+=(_,_)=>this.ReleaseSunKey();
        this.NavigationPreview.InputHost.KeyUp+=(_,Args)=>{
            if(Args.Key is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl){this.ReleaseSunKey();}
            if(Args.Key is VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift or VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl){
                this.DrawGizmo();
            }
        };
        this.NavigationPreview.DrawMarks=this.DrawSceneMarks;
        this.NavigationPreview.SizeChanged+=(_,_)=>this.DrawGizmo();
        this.NavigationPreview.ViewChanged+=()=>this.DispatcherQueue.TryEnqueue(()=>{
            // 操作の案内は、自分で視点を動かすまで出す。
            if(this.NavigationPreview.InputHost.FocusState!=FocusState.Unfocused){this.ViewportHint.Visibility=Visibility.Collapsed;}
            this.DrawGizmo();
        });
        this.NavigationPreview.InputHost.KeyDown+=(_,Args)=>{
            if(Args.Handled){return;}
            if(Args.Key is VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift or VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl){
                this.DrawGizmo();
            }
            if(KeyHeld(VirtualKey.Control)){
                if(Args.Key==VirtualKey.L){
                    this.HoldSun();
                    Args.Handled=true;
                }
                return;
            }
            if(this.NavigationPreview.IsRightLooking||this.NavigationPreview.IsToolKeySuppressed(Args.Key)){return;}
            switch(Args.Key){
                case VirtualKey.Q:this.SelectTool("Position");break;
                case VirtualKey.W:this.SelectTool("Rotation");break;
                case VirtualKey.E:this.SelectTool("Scale");break;
                case VirtualKey.Escape when this.EditingByDrag:this.CancelGizmoDrag();this.CancelSun();break;
                case VirtualKey.F2:this.RenameNode(InDetail:false);break;
                default:return;
            }
            Args.Handled=true;
        };
        this.NavigationPreview.RegisterPropertyChangedCallback(CubeViewport.IsWebGpuInitializedProperty,(_,_)=>{
            this.ViewportNotice.Text=this.NavigationPreview.IsWebGpuInitialized==false
                ?"WebGPU ビューポートを利用できません。":"WebGPU を初期化しています…";
            this.ViewportNotice.Visibility=this.NavigationPreview.IsWebGpuInitialized==true?Visibility.Collapsed:Visibility.Visible;
            this.DrawPhysicsOverlay();
            this.UpdateGameView();
        });
        this.InitializeGameView();
        this.SetViewportMode(true);
    }

    private void ShowViewport(object Sender,RoutedEventArgs Args){
        this.Command(Sender,()=>{
            this.SetViewportMode(true);
            if(this.Current is {} Doc&&IsScenePath(Doc.Path)){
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
        var Frame=Doc?.Path!=this.ViewportDocument?.Path||this.SceneGeometry?.HasGeometry is not true;
        this.ViewportDocument=Doc;
        if(Doc==null||this.Game is not {} Name){
            this.SceneGeometry=null;
            this.NavigationPreview.ShowScene(null,false);
            this.SceneNotice.Text="";
            this.SceneNoticeArea.Visibility=Visibility.Collapsed;
            this.UpdateGameView();
            return;
        }
        if(Frame){
            this.SceneGeometry=null;
            this.NavigationPreview.ShowScene(null,false);
        }
        this.UpdateGameView();
        this.SceneNotice.Text="シーンを読み込み中…";
        this.SceneNoticeArea.Visibility=Visibility.Visible;
        using var Load=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        this.ViewportLoad=Load;
        try{
            var Directory=this.Workspace.GameDirectory(Name);
            var Assets=this.Workspace.TemplateAssetDirectory(Name);
            var (Expanded,Geometry)=await Task.Run(()=>{
                var Text=SceneComposition.Expand(Doc.Text,Directory);
                return (Text,ScenePreviewGeometry.Read(Text,Directory,Assets,Load.Token));
            },Load.Token);
            Load.Token.ThrowIfCancellationRequested();
            this.ExpandedScene=(Doc.Text,Expanded);
            this.SceneGeometry=Geometry;
            this.NavigationPreview.ShowScene(Geometry,Frame);
            this.HighlightSceneNode();
            this.SceneNotice.Text=Geometry.MissingAssets>0?$"読み込めないモデル {Geometry.MissingAssets} 件":
                Geometry.IsPlaceholder?(Geometry.PlaceholderSummary is {Length:>0} Summary
                    ?$"メッシュなし · 仮マーカー表示（{Summary}）"
                    :"メッシュなし · 仮マーカー表示"):
                !Geometry.HasGeometry?"描画できるメッシュがありません":"";
            this.SceneNoticeArea.Visibility=this.SceneNotice.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
        }catch(OperationCanceledException)when(Load.IsCancellationRequested){}
        catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            if(!Load.IsCancellationRequested){
                this.ViewportDocument=null;
                this.SceneGeometry=null;
                this.NavigationPreview.ShowScene(null,false);
                this.SceneNotice.Text=Error.Message;
                this.SceneNoticeArea.Visibility=this.SceneNotice.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
                this.ShowViewState();
            }
        }finally{if(this.ViewportLoad==Load){this.ViewportLoad=null;}}
    }

    /// <summary>ゲームと同じ表示に渡す、置いた場面を展開した文。</summary>
    private string ExpandScene(string Text){
        if(this.ExpandedScene.Text!=Text&&this.Game is {} Name){
            try{this.ExpandedScene=(Text,SceneComposition.Expand(Text,this.Workspace.GameDirectory(Name)));}
            // 書きかけの文は、そのまま渡す。描く側が、前の正しい表示を続ける。
            catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or InvalidDataException){return Text;}
        }
        if(this.ExpandedScene.Text!=Text){return Text;}
        return this.ExpandedScene.Expanded;
    }
    private void HighlightSceneNode(){
        this.NavigationPreview.HighlightNode(
            this.SceneGeometry is {} Geometry&&this.ActiveNodeId is {} Id?Array.IndexOf(Geometry.Nodes,Id):-1);
        this.ShowSunNotice();
        this.DrawGizmo();
    }
    private void ShowSource(object Sender,RoutedEventArgs Args){
        this.DccShell.SwitchTab(AIGameEngine.Authoring.Dcc.DccMainTab.GraphCode);
        this.SetViewportMode(false);
        this.Code.Focus(FocusState.Programmatic);
    }
    private void ShowCodeText(object Sender,RoutedEventArgs Args){
        this.SetCenter(Center.Code);
        this.Code.Focus(FocusState.Programmatic);
    }
    private void SetViewportMode(bool Show)=>this.SetCenter(Show?Center.Scene:Center.Code);
    private void SetCenter(Center Shown){
        var ShowScene=Shown==Center.Scene;
        var ShowTimeline=Shown==Center.Timeline;
        var ShowSource=Shown is Center.Code or Center.Graph or Center.Look;
        var ShowLook=Shown==Center.Look;
        this.LookTab.IsChecked=ShowLook;
        this.LookDock.Visibility=ShowLook?Visibility.Visible:Visibility.Collapsed;
        var ShowGraph=Shown==Center.Graph;
        this.ViewportTab.IsChecked=ShowScene;
        this.TimelineTab.IsChecked=ShowTimeline;
        this.SourceTab.IsChecked=ShowSource;
        this.CodeTextTab.IsChecked=Shown==Center.Code&&this.BlocksToggle.IsChecked!=true;
        this.GraphTab.IsChecked=ShowGraph;
        this.ViewportDock.Visibility=ShowScene?Visibility.Visible:Visibility.Collapsed;
        this.TimelineDock.Visibility=ShowTimeline?Visibility.Visible:Visibility.Collapsed;
        this.SourceDock.Visibility=ShowSource?Visibility.Visible:Visibility.Collapsed;
        this.GraphDock.Visibility=ShowGraph?Visibility.Visible:Visibility.Collapsed;
        if(ShowGraph&&this.BlocksToggle.IsChecked==true){this.BlocksToggle.IsChecked=false;}
        this.CodeEditorHost.Visibility=ShowGraph||ShowLook||this.BlocksPanel.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
        if(ShowScene&&this.MainViewport.Children.Count==0){this.MainViewport.Children.Add(this.NavigationPreview.InputHost);}
        if(!ShowScene){
            this.MainViewport.Children.Clear();
            UiMotion.Enter(ShowTimeline?this.TimelineDock:ShowGraph?this.GraphDock:this.SourceDock,SlideMs,6);
        }
    }

    private void ToggleChat(object Sender,RoutedEventArgs Args){
        var Show=this.ChatTab.IsChecked==true;
        this.ChatDock.Visibility=Show?Visibility.Visible:Visibility.Collapsed;
        this.ComponentView.Visibility=Show?Visibility.Collapsed:Visibility.Visible;
        this.DetailTab.IsChecked=!Show;
        UiMotion.Enter(Show?this.ChatDock:this.ComponentView,SlideMs,6);
        if(Show){this.Prompt.Focus(FocusState.Programmatic);}
    }
    private void ShowDetail(object Sender,RoutedEventArgs Args){
        this.ChatTab.IsChecked=false;
        this.DetailTab.IsChecked=true;
    }
    private void ShowFileLibrary(object Sender,RoutedEventArgs Args){
        this.AssetLibraryToggle.IsChecked=false;
        this.FilesTab.IsChecked=true;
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
