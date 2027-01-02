using Microsoft.UI.Xaml.Automation;
using AIGameEngine.Authoring;
using Windows.System;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private readonly CubeViewport NavigationPreview=new(){Animate=false};
    internal string[] LibraryFiles{get;private set;}=[];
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
        AutomationProperties.SetName(this.NavigationPreview.InputHost,T("シーンビューポート","Scene viewport","Vista de escena","场景视口","씬 뷰포트"));
        this.NavigationPreview.InputHost.PointerPressed+=(_,Args)=>{
            var Point=Args.GetCurrentPoint(this.NavigationPreview);
            if(!Point.Properties.IsLeftButtonPressed){return;}
            if(this.TryBeginViewportDirectEdit(Args,Point.Position)){return;}
            if(this.SceneGeometry==null){return;}
            if(this.BeginSunDrag(Args,Point.Position)||this.BeginGizmoDrag(Args,Point.Position)){return;}
            if(this.NavigationPreview.PickNode(Point.Position) is {} Id){this.SelectNode(Id);}
            else{this.ClearSelection();}
            this.NavigationPreview.InputHost.Focus(FocusState.Pointer);
        };
        this.NavigationPreview.InputHost.PointerReleased+=this.EndGizmoDrag;
        this.NavigationPreview.InputHost.PointerMoved+=this.MoveGizmo;
        this.NavigationPreview.InputHost.PointerExited+=(_,_)=>{
            if(this.DragGizmo==null&&this.ViewGizmo?.PointAt(null)==true){this.NavigationPreview.Invalidate();}
        };
        this.NavigationPreview.InputHost.PointerCaptureLost+=(_,_)=>{
            this.CancelViewportDirectEditDrag();
            this.CancelGizmoDrag();
            if(this.SunDragging){this.CancelSun();}
        };
        this.NavigationPreview.InputHost.LostFocus+=(_,_)=>this.ReleaseSunKey();
        this.NavigationPreview.InputHost.KeyUp+=(_,Args)=>{
            var Key=Args.Typed();
            if(Key is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl){this.ReleaseSunKey();}
            if(Key is VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift or VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl){
                this.DrawGizmo();
            }
        };
        this.NavigationPreview.DrawMarks=this.DrawSceneMarks;
        this.NavigationPreview.SizeChanged+=(_,_)=>this.DrawGizmo();
        this.NavigationPreview.ViewChanged+=()=>this.DispatcherQueue.TryEnqueue(()=>{
            // 操作の案内は、自分で視点を動かすまで出す。
            if(this.NavigationPreview.InputHost.FocusState!=FocusState.Unfocused){this.ViewportHintArea.Visibility=Visibility.Collapsed;}
            this.DrawGizmo();
        });
        this.NavigationPreview.InputHost.KeyDown+=(_,Args)=>{
            var Key=Args.Typed();
            if(Args.Handled){return;}
            if(Key is VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift or VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl){
                this.DrawGizmo();
            }
            if(KeyHeld(VirtualKey.Control)){
                if(Key==VirtualKey.L){
                    this.HoldSun();
                    Args.Handled=true;
                }
                return;
            }
            if(this.NavigationPreview.IsRightLooking||this.NavigationPreview.IsToolKeySuppressed(Key)){return;}
            switch(Key){
                case VirtualKey.Q:this.SelectTool("Position");break;
                case VirtualKey.W:this.SelectTool("Rotation");break;
                case VirtualKey.E:this.SelectTool("Scale");break;
                case VirtualKey.F:if(!this.FocusSelectedNode()){return;}break;
                case VirtualKey.Escape when this.EditingByDrag:this.CancelGizmoDrag();this.CancelSun();break;
                case VirtualKey.F2:this.RenameNode(InDetail:false);break;
                default:return;
            }
            Args.Handled=true;
        };
        this.NavigationPreview.RegisterPropertyChangedCallback(CubeViewport.IsWebGpuInitializedProperty,(_,_)=>{
            this.ViewportNotice.Text=this.NavigationPreview.IsWebGpuInitialized==false
                ?T("WebGPU ビューポートを利用できません。","WebGPU viewport is unavailable.","La vista WebGPU no está disponible.","无法使用 WebGPU 视口。","WebGPU 뷰포트를 사용할 수 없습니다."):T("WebGPU を初期化しています…","Initializing WebGPU…","Inicializando WebGPU…","正在初始化 WebGPU…","WebGPU를 초기화하는 중…");
            this.ViewportNotice.Visibility=this.NavigationPreview.IsWebGpuInitialized==true?Visibility.Collapsed:Visibility.Visible;
            this.DrawPhysicsOverlay();
            this.UpdateGameView();
        });
        this.InitializeGameView();
    }

    /// <summary>選択中のノードへシーンビューのカメラをフォーカスする。</summary>
    private bool FocusSelectedNode(){
        if(!this.ViewportVisible){
            this.Status.Text=T("ビューポートを表示していないので、フォーカスできません。","The viewport is not shown, so focus is not possible.","La vista no está visible; no se puede enfocar.","视口未显示，无法聚焦。","뷰포트가 표시되지 않아 포커스할 수 없습니다.");
            return false;
        }
        if(this.SceneGeometry is not {} Scene){
            this.Status.Text=T("場面を読み込み中なので、まだフォーカスできません。","The scene is loading; cannot focus yet.","La escena se está cargando; aún no se puede enfocar.","场景加载中，暂时无法聚焦。","씬을 불러오는 중이라 아직 포커스할 수 없습니다.");
            return false;
        }
        if(this.ActiveNodeId is not {} Id){
            this.Status.Text=T("フォーカスする物をアウトライナーか 3D 画面で選んでください。","Select what to focus in the Outliner or 3D view.","Selecciona qué enfocar en el Esquema o en la vista 3D.","请在大纲或 3D 画面中选择要聚焦的对象。","포커스할 대상을 아웃라이너나 3D 화면에서 선택하세요.");
            return false;
        }
        if(Scene.TryNodeBounds(Id,out var Center,out var Radius)){
            this.NavigationPreview.FramePoint(Center,Radius);
            this.Status.Text=T($"{this.NodeDisplayName(Id)} にフォーカスしました",$"Focused on {this.NodeDisplayName(Id)}",$"Enfocado: {this.NodeDisplayName(Id)}",$"已聚焦到 {this.NodeDisplayName(Id)}",$"{this.NodeDisplayName(Id)}에 포커스했습니다");
            return true;
        }
        if(this.ShownGizmo() is {} Gizmo){
            this.NavigationPreview.FramePoint(Gizmo.Origin,2f);
            this.Status.Text=T($"{this.NodeDisplayName(Id)} にフォーカスしました",$"Focused on {this.NodeDisplayName(Id)}",$"Enfocado: {this.NodeDisplayName(Id)}",$"已聚焦到 {this.NodeDisplayName(Id)}",$"{this.NodeDisplayName(Id)}에 포커스했습니다");
            return true;
        }
        this.Status.Text=T($"{this.NodeDisplayName(Id)} には形も位置もないので、フォーカスできません。",$"{this.NodeDisplayName(Id)} has no shape or position, so it cannot be focused.",$"{this.NodeDisplayName(Id)} no tiene forma ni posición; no se puede enfocar.",$"{this.NodeDisplayName(Id)} 没有形状和位置，无法聚焦。",$"{this.NodeDisplayName(Id)}에는 형태도 위치도 없어 포커스할 수 없습니다.");
        return false;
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
        this.SceneNotice.Text=T("シーンを読み込み中…","Loading scene…","Cargando escena…","正在加载场景…","씬을 불러오는 중…");
        this.SceneNoticeArea.Visibility=!string.Equals(this.SceneNotice.Text,this.Status.Text,StringComparison.Ordinal)?Visibility.Visible:Visibility.Collapsed;
        using var Load=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        this.ViewportLoad=Load;
        try{
            var Directory=this.Workspace.GameDirectory(Name);
            var Assets=this.Workspace.TemplateAssetDirectory(Name);
            var (Expanded,Geometry)=await Task.Run<(string,ScenePreviewGeometry?)>(()=>{
                if(Load.IsCancellationRequested){return ("",null);}
                var Text=SceneComposition.Expand(Doc.Text,Directory);
                if(Load.IsCancellationRequested){return (Text,null);}
                try{return (Text,ScenePreviewGeometry.Read(Text,Directory,Assets,Load.Token));}
                catch(OperationCanceledException)when(Load.IsCancellationRequested){return (Text,null);}
            });
            if(Load.IsCancellationRequested||Geometry is null){return;}
            this.ExpandedScene=(Doc.Text,Expanded);
            this.SceneGeometry=Geometry;
            this.NavigationPreview.ShowScene(Geometry,Frame);
            this.ApplyLook();
            this.HideInViews();
            this.HighlightSceneNode();
            this.ShowTimelineAfterEdit();
            this.SceneNotice.Text=Geometry.MissingAssets>0?T($"読み込めないモデル {Geometry.MissingAssets} 件",$"Models that could not be loaded: {Geometry.MissingAssets}",$"Modelos que no se pudieron cargar: {Geometry.MissingAssets}",$"无法读取的模型：{Geometry.MissingAssets}",$"읽을 수 없는 모델 {Geometry.MissingAssets}개"):
                Geometry.IsPlaceholder?(Geometry.PlaceholderSummary is {Length:>0} Summary
                    ?T($"メッシュなし · 仮マーカー表示（{Summary}）",$"No mesh · showing placeholder markers ({Summary})",$"Sin malla · marcadores provisionales ({Summary})",$"无网格 · 显示临时标记（{Summary}）",$"메시 없음 · 임시 마커 표시({Summary})")
                    :T("メッシュなし · 仮マーカー表示","No mesh · showing placeholder markers","Sin malla · marcadores provisionales","无网格 · 显示临时标记","메시 없음 · 임시 마커 표시")):
                !Geometry.HasGeometry?T("描画できるメッシュがありません","No mesh to draw","No hay mallas que dibujar","没有可绘制的网格","그릴 수 있는 메시가 없습니다"):"";
            this.SceneNoticeArea.Visibility=this.SceneNotice.Text.Length>0&&!string.Equals(this.SceneNotice.Text,this.Status.Text,StringComparison.Ordinal)?Visibility.Visible:Visibility.Collapsed;
        }catch(OperationCanceledException)when(Load.IsCancellationRequested){}
        catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            if(!Load.IsCancellationRequested){
                this.ViewportDocument=null;
                this.SceneGeometry=null;
                this.NavigationPreview.ShowScene(null,false);
                this.SceneNotice.Text=Error.Message;
                this.SceneNoticeArea.Visibility=this.SceneNotice.Text.Length>0&&!string.Equals(this.SceneNotice.Text,this.Status.Text,StringComparison.Ordinal)?Visibility.Visible:Visibility.Collapsed;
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
    /// <summary>シーンの変更を 3D 画面に見せる。同じ場所で道具か地図を使っている間は、続きを作れるように、タブを替えない。</summary>
    private void ShowEditedScene(){
        if(!this.AtHome&&this.Docks.Layout.GroupOf(ViewportPane)?.Active is {} Front&&(Front==MapTabPane||IsToolPane(Front))){return;}
        this.SetViewportMode(true);
    }
    private void SetCenter(Center Shown){
        this.ShowHome(false);
        if(Shown==Center.Scene){this.Docks.Show(ViewportPane);return;}
        if(Shown==Center.Timeline){this.Docks.Show(TimelinePane);return;}
        this.ShowSourcePart(Shown);
        this.Docks.Show(SourcePane);
        UiMotion.Enter(Shown==Center.Graph?this.GraphDock:this.SourceDock,SlideMs,6);
    }
    /// <summary>「コード・グラフ」の窓の中を切り替える。窓が隠れていても、開きはしない。</summary>
    private void ShowSourcePart(Center Shown){
        var (ShowGraph,ShowLook)=(Shown==Center.Graph,Shown==Center.Look);
        if(ShowGraph&&this.BlocksToggle.IsChecked==true){this.BlocksToggle.IsChecked=false;}
        this.LookTab.IsChecked=ShowLook;
        this.GraphTab.IsChecked=ShowGraph;
        this.CodeTextTab.IsChecked=Shown==Center.Code&&this.BlocksToggle.IsChecked!=true;
        this.LookDock.Visibility=ShowLook?Visibility.Visible:Visibility.Collapsed;
        this.GraphDock.Visibility=ShowGraph?Visibility.Visible:Visibility.Collapsed;
        this.CodeEditorHost.Visibility=ShowGraph||ShowLook||this.BlocksPanel.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
    }
}
