using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Editor;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage:Page{
    private WorkspaceOptions Options;
    private GameWorkspace Workspace;
    private readonly CancellationTokenSource Lifetime=new();
    private string? Game;
    private Document? Current;
    private string DisplayedText="";
    private Border? SelectedOutline;
    private bool IsWorking;

    private bool Reviewing;

    /// <param name="AtHome">レベルではなく、ホームを先に見せる。</param>
    public StudioPage(WorkspaceOptions Options,string? InitialGame=null,string? InitialScene=null,bool AtHome=false){
        this.Options=Options;
        this.Workspace=Options.Open();
        this.InitializeComponent();
        this.InitializeDocks();
        this.InitializeShell();
        this.InitializeViewport();
        this.InitializeViewportBar();
        this.SizeNodeHead();
        this.NodeHead.SizeChanged+=(_,_)=>this.SizeNodeHead();
        this.InitializeCodeView();
        this.InitializeLive();
        this.InitializeGraph();
        this.InitializeLook();
        this.InitializeDcc();
        this.InitializeContent();
        this.InitializeHome();
        this.InitializeLanguage();
        this.ShowDocks();
        //開けないゲームを自動で選ぶと、何も操作していないのにエラーが出るので、前に開いたゲームか、開ける最初のゲームを選ぶ。
        if(InitialGame is null){
            if(this.FirstGame() is {} First){this.SwitchGame(First);}
        }else if(this.SwitchGame(InitialGame)&&InitialScene is not null){
            if(this.LibraryFiles.Contains(InitialScene)&&IsScenePath(InitialScene)){
                this.OpenFile(InitialScene);
                this.WantsGameView=true;
                this.ShowViewChoice();
                this.Loaded+=(_,_)=>this.UpdateGameView();
            }else{
                this.ShowError(new FileNotFoundException(T("指定したシーンを開けません。","Cannot open the specified scene.","No se puede abrir la escena indicada.","无法打开指定的场景。","지정한 씬을 열 수 없습니다."),InitialScene));
            }
        }
        this.BuildButton.IsEnabled=OperatingSystem.IsWindows();
        this.RunGameButton.IsEnabled=OperatingSystem.IsWindows();
        this.PreviewButton.IsEnabled=OperatingSystem.IsWindows();
        this.PhysicsDiagnosticsButton.IsEnabled=OperatingSystem.IsWindows();
        this.ProfileButton.IsEnabled=OperatingSystem.IsWindows();
        if(AtHome||this.Game==null){
            this.ShowHome(true);
            this.Loaded+=(_,_)=>this.Home.FocusFirst();
        }
    }

    /// <summary>ビルドや AI の応答を待っている間は真。下段のアイコンに出す。</summary>
    private bool Working{
        get=>this.IsWorking;
        set{
            this.IsWorking=value;
            this.ShowStatusIcon();
        }
    }
    private void ShowStatusIcon(){
        this.StatusIcon.Kind="info";
        this.StatusIcon.Foreground=Ui.Brush("UiSub");
        if(this.IsWorking){
            this.StatusIcon.Kind="spin";
            this.StatusIcon.Foreground=Ui.Brush("UiWarn");
        }
    }
    private void ShowUnsaved(){
        var Unsaved=this.HasChanges;
        this.UnsavedMark.Visibility=Unsaved?Visibility.Visible:Visibility.Collapsed;
        //地図は別の画面で保存する。地図が未保存の間は「すべて保存済み」と出さない。
        var Map=this.MapEditor is {HasUnsaved:true};
        var Sequence=this.Dcc.TimelineBar is {IsChanged:true};
        var (Icon,Label)=("check",T("すべて保存済み","All saved","Todo guardado","已全部保存","모두 저장됨"));
        if(Sequence){(Icon,Label)=("save",T("演出が未保存","Sequence unsaved","Secuencia sin guardar","演出未保存","연출 저장 안 됨"));}
        if(Map){(Icon,Label)=("save",T("地図が未保存","Map unsaved","Mapa sin guardar","地图未保存","지도 저장 안 됨"));}
        if(Unsaved){(Icon,Label)=("save",T("未保存","Unsaved","Sin guardar","未保存","저장 안 됨"));}
        Ui.SetIcon(this.SavedStatus,Icon);
        Ui.SetLabel(this.SavedStatus,Label);
    }

    public void Stop(){
        this.Lifetime.Cancel();
        this.StopDcc();
        // この後は SendPrompt の続きが動かないことがあるので、AI の作業コピーをここで消す。
        this.DropAiStage();
        this.StopGameView();
        this.CloseLive();
        this.StopGraphWatch(this.GraphWatched);
        this.GraphPane.Detach();
        UiScale.Changed-=this.ApplyTextScale;
        this.SourceWatcher?.Dispose();
        this.CloseLanguage();
        this.BrowserPreview?.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
    internal bool TrySaveOnClose(){
        try{this.SavePending();return true;}
        catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);return false;}
    }
    internal bool HasChanges=>this.Current!=null&&(this.DisplayedText!=this.Code.Text||this.InspectorDirty||this.GraphPlacesChanged);
    private void Feedback(string Cue,FrameworkElement Target){
        if(!this.IsLoaded){return;}
        if(UiMotion.Enabled){
            var Animation=new DoubleAnimation{From=.48,To=1,Duration=new Duration(TimeSpan.FromMilliseconds(Cue=="saved"?300:165))};
            Storyboard.SetTarget(Animation,Target);
            Storyboard.SetTargetProperty(Animation,"Opacity");
            var Story=new Storyboard();
            Story.Children.Add(Animation);
            Story.Begin();
        }
        if(this.Audio.IsChecked==true){StudioAudio.Play(Cue);}
    }

    private void Command(object Sender,Action Action){
        try{
            this.Feedback("click",(FrameworkElement)Sender);
            Action();
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }
    private void ShowError(Exception Error){
        this.Status.Text=Error.Message;
        this.StatusIcon.Kind="error";
        this.StatusIcon.Foreground=Ui.Brush("UiError");
        this.Feedback("error",this.StatusPanel);
    }
    private async void ImportGameArchive(){
        var Input=new TextBox{Header=T("プロジェクト ZIP のパス","Project ZIP path","Ruta del ZIP del proyecto","项目 ZIP 的路径","프로젝트 ZIP 경로")};
        var Dialog=new UiDialog{XamlRoot=this.DialogRoot,Title=T("ZIP を開く","Open ZIP","Abrir ZIP","打开 ZIP","ZIP 열기"),
            Content=Input,PrimaryButtonText=T("取り込む","Import","Importar","导入","가져오기"),CloseButtonText=T("戻る","Back","Volver","返回","돌아가기"),IsPrimaryButtonEnabled=false};
        Input.TextChanged+=(_,_)=>Dialog.IsPrimaryButtonEnabled=!string.IsNullOrWhiteSpace(Input.Text);
        var Locked=false;
        try{
            if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
            this.SavePending();
            var PathName=Path.GetFullPath(Input.Text.Trim().Trim('"'));
            this.LockWork();
            Locked=true;
            this.Status.Text=T("ZIP を取り込んでいます…","Importing ZIP…","Importando ZIP…","正在导入 ZIP…","ZIP을 가져오는 중…");
            var Token=this.Lifetime.Token;
            var Progress=new Progress<int>(Percent=>this.Status.Text=T($"ZIP を取り込んでいます · {Percent}%",$"Importing ZIP · {Percent}%",$"Importando ZIP · {Percent}%",$"正在导入 ZIP · {Percent}%",$"ZIP을 가져오는 중 · {Percent}%"));
            var Imported=await Task.Run(()=>{
                using var Archive=File.OpenRead(PathName);
                return this.Workspace.ImportArchive(Archive,Token,Progress);
            },Token);
            this.Home.ShowGames(this.Workspace,this.Game);
            this.ChooseGame(Imported.Name);
            this.Status.Text=Imported.Name+T(" を取り込みました。"," imported."," importado."," 已导入。","을(를) 가져왔습니다.");
            this.Feedback("saved",this.StatusPanel);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
        finally{
            if(Locked){this.UnlockWork();}
        }
    }

    /// <summary>切り替えられたときは真。失敗したときは元のゲームのまま、理由を下段に出す。</summary>
    private bool SwitchGame(string Name){
        try{
            this.SavePending();
            var Info=this.Workspace.Inspect(Name);
            // 前のゲームのビルドと「実行」を止める。次のゲームを待たせない。
            this.RunStop?.Cancel();
            this.ProfileStop?.Cancel();
            this.CloseLive();
            this.Game=Name;
            this.OpenScenePath=null;
            this.SwitchDccGame(Name);
            this.CloseLanguage();
            this.FoldedNodes.Clear();
            this.SceneHistories.Clear();
            this.InvalidateGameScreens();
            this.LibraryFiles=Info.Files.ToArray();
            this.Display(null);
            this.ReadCatalog();
            // 前のゲームの文書を閉じてから、新しいゲームのシーンで参照を確かめる。
            this.WatchAssetSources(CheckStale:true);
            this.SelectImportedAsset(null,null);
            this.RefreshContent();
            this.ForgetAiTalk();
            var Initial=GameWorkspace.MainScene(this.LibraryFiles)??this.LibraryFiles.FirstOrDefault(IsScenePath)??this.LibraryFiles.FirstOrDefault();
            if(Initial!=null){this.OpenFile(Initial);}
            this.SetViewportMode(true);
            this.ShowGameName();
            this.SaveView(()=>StudioSettings.LastGame=Name);
            this.Status.Text=Name+" · "+Info.Template;
            this.TidyLater(this.Workspace,Name);
            this.ReloadGamePanes();
            return true;
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.ShowError(Error);
            return false;
        }
    }
    /// <summary>ファイルを開き、レベルなら 3D 画面、ほかはコードの窓を手前に出す。開けなければ、前のファイルのまま理由を出す。</summary>
    internal bool OpenFile(string PathName){
        if(this.Game is not {} Name){return false;}
        PathName=this.LibraryFiles.FirstOrDefault(Item=>string.Equals(Item,PathName,StringComparison.OrdinalIgnoreCase))??PathName;
        try{
            if(this.Current?.Path!=PathName){
                this.SavePending();
                this.Display(this.Workspace.Read(Name,PathName));
            }
            this.SetViewportMode(IsScenePath(PathName));
            this.Browser.Follow(ContentLibrary.PathOf(PathName));
            this.Feedback("select",this.FileTitle);
            return true;
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.ShowError(Error);
            return false;
        }
    }

    private void Display(Document? Doc){
        this.HideSuggestions();
        this.Current=Doc;
        if(Doc==null||!Doc.Path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)){this.CloseLanguage();}
        var IsCSharp=Doc?.Path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)==true;
        var HasScreens=Doc!=null&&this.GameHasScreens();
        this.LookTab.Visibility=HasScreens?Visibility.Visible:Visibility.Collapsed;
        this.FlowToggle.Visibility=this.DependencyToggle.Visibility=IsCSharp?Visibility.Visible:Visibility.Collapsed;
        this.CodeTools.Visibility=IsCSharp||HasScreens?Visibility.Visible:Visibility.Collapsed;
        this.CodeMenuButton.Visibility=IsCSharp?Visibility.Visible:Visibility.Collapsed;
        this.Code.Text=Doc?.Text??"";
        if(Doc==null){
            this.SemanticPending?.Cancel();
            this.FlowPending?.Cancel();
            this.HideHover();
            this.CodeColors.Inlines.Clear();
            this.CodeColors.Visibility=Visibility.Collapsed;
            this.Code.Foreground=this.PlainCodeBrush;
            if(this.FlowPanel!=null){this.FlowPanel.Visibility=Visibility.Collapsed;this.FlowNodes.Children.Clear();}
            if(this.BlocksPanel!=null){this.BlocksPanel.Visibility=Visibility.Collapsed;}
            if(this.BlocksToggle!=null){this.BlocksToggle.Visibility=Visibility.Collapsed;}
            if(this.DependencyPanel!=null){this.DependencyPanel.Visibility=Visibility.Collapsed;this.DependencyRows.Children.Clear();}
            this.CloseGraph();
            this.DisplayedText="";
            return;
        }
        this.RefreshFlow();
        this.RefreshBlocks();
        // 同じ文字を開き直したときは TextChanged が出ないので、ここでも色を付ける。
        this.ColorCode();
        this.RefreshDependencies();
        this.DisplayedText=this.Code.Text;
        this.OpenGraph(Doc);
        this.Code.IsReadOnly=Doc==null;
        this.FileTitle.Text=Doc?.Path??T("C# · シーン JSON","C# · Scene JSON","C# · JSON de escena","C# · 场景 JSON","C# · 씬 JSON");
        this.FileIcon.Kind=UiNameRow.FileIcon(Doc?.Path??"");
        this.ShowUnsaved();
        this.UpdateHistoryButton();
        if(this.SelectedOutline!=null){this.SelectedOutline.Visibility=Visibility.Collapsed;}
        this.SelectedOutline=null;
        this.ClearInspector();
        if(Doc==null){
            this.NodeRows.Clear();
            this.Nodes.Items.Clear();
            this.RefreshSceneViewport(null);
            return;
        }
        if(!IsScenePath(Doc.Path)){this.Nodes.SelectedItem=null;return;}
        this.OpenScenePath=Doc.Path;
        this.ShowGameName();
        this.RefreshSceneViewport(Doc);
        this.BuildNodeRows(Doc);
    }
    private void SavePending(){
        this.GraphPane.Commit();
        if(this.HasChanges){this.Save();}
    }
    private void Save(){
        if(this.Current==null||this.Game==null){throw new InvalidOperationException(T("保存するファイルを開いてください。","Open a file to save.","Abre un archivo para guardar.","请打开要保存的文件。","저장할 파일을 여세요."));}
        this.FlushInspector();
        this.GraphPane.Commit();
        var Text=this.TextToSave(this.Current);
        // グラフの場所だけを変えた時は、C# のファイルに触らない。作り直しも起こさない。
        var Saved=Text==this.Current.Text&&this.GraphPlacesChanged?this.Current:this.Workspace.Save(this.Game,this.Current.Path,Text,this.Current.Revision);
        var Inspected=this.ActiveNodeId;
        var Focused=this.FocusedElement();
        var InNodes=Contains(this.Nodes,Focused);
        var InDetail=Contains(this.ComponentView,Focused);
        this.Display(Saved);
        this.SaveGraphPlaces();
        if(Inspected!=null){this.SelectNode(Inspected);}
        // 作り直した一覧と詳細で、保存する前の場所から操作を続けられるようにする。
        if(InNodes){this.FocusNodes();}
        if(InDetail){this.FocusDetail();}
        this.Status.Text=T("保存しました · ","Saved · ","Guardado · ","已保存 · ","저장했습니다 · ")+Saved.Path;
        this.Feedback("saved",this.StatusPanel);
    }
    private void SaveFile(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        //下の「地図が未保存」を押したときは、地図を保存する。
        if(ReferenceEquals(Sender,this.SavedStatus)&&!this.HasChanges&&this.MapEditor is {HasUnsaved:true} Map){
            Map.Save();
            this.Status.Text=Map.Report;
            return;
        }
        //「演出が未保存」を押したときは、まだ置いていない演出も保存する。
        if(ReferenceEquals(Sender,this.SavedStatus)&&!this.HasChanges&&this.Dcc.TimelineBar is {IsChanged:true}){
            this.SaveTimeline();
            return;
        }
        var Placed=this.SavePlacedTimeline();
        var Reason=this.Status.Text;
        this.Save();
        if(!Placed){this.Status.Text=T("シーンは保存しましたが、演出は保存できませんでした。","The scene was saved, but the sequence could not be saved.","La escena se guardó, pero no la secuencia.","场景已保存，但演出未能保存。","씬은 저장했지만 연출은 저장하지 못했습니다.")+Reason;}
    });
    private async void UseEngineSource(object Sender,RoutedEventArgs Args){
        try{
            if(this.Game is not {} Name){throw new InvalidOperationException(T("ゲームを開いてください。","Open a game.","Abre un juego.","请打开游戏。","게임을 여세요."));}
            if(this.Workspace.IsDemo(Name)){throw new InvalidOperationException(T("デモは、もともとエンジンのソースを直接使っています。","Demos already use the engine source directly.","Las demos ya usan directamente el código del motor.","演示本来就直接使用引擎源代码。","데모는 원래 엔진 소스를 직접 사용합니다."));}
            var Confirm=new UiDialog{
                XamlRoot=this.DialogRoot,Title=T("エンジンのソースを使う形にしますか？","Switch to using the engine source?","¿Pasar a usar el código del motor?","改为使用引擎源代码吗？","엔진 소스를 사용하는 방식으로 바꿀까요?"),PrimaryButtonText=T("書き換える","Rewrite","Reescribir","改写","다시 쓰기"),CloseButtonText=T("やめる","Cancel","Cancelar","取消","취소"),
                Content=new TextBlock{TextWrapping=TextWrapping.Wrap,
                    Text=T($"「{Name}」のプロジェクト設定（{Name}.csproj、Directory.Build.props、Directory.Build.targets、{Name}.slnx）を書き換えます。書き換える前のファイルは、ゲームの .cge フォルダーに控えます。",$"This rewrites the project settings of \"{Name}\" ({Name}.csproj, Directory.Build.props, Directory.Build.targets, {Name}.slnx). The previous files are kept in the game's .cge folder.",$"Se reescribirá la configuración de «{Name}» ({Name}.csproj, Directory.Build.props, Directory.Build.targets, {Name}.slnx). Los archivos anteriores se guardan en la carpeta .cge del juego.",$"将改写“{Name}”的项目设置（{Name}.csproj、Directory.Build.props、Directory.Build.targets、{Name}.slnx）。改写前的文件保存在游戏的 .cge 文件夹中。",$"\"{Name}\"의 프로젝트 설정({Name}.csproj, Directory.Build.props, Directory.Build.targets, {Name}.slnx)을 다시 씁니다. 바꾸기 전 파일은 게임의 .cge 폴더에 보관합니다.")},
            };
            if(await Confirm.ShowAsync()!=ContentDialogResult.Primary||this.Game!=Name){return;}
            this.Feedback("click",(FrameworkElement)Sender);
            this.SavePending();
            this.CloseLanguage();
            this.CloseLive();
            var Backup=this.Workspace.UseEngineSource(Name);
            this.RestartGameView();
            this.Status.Text=T("エンジンのソースを使う形にしました。元の設定ファイルの控え: ","Now using the engine source. Backup of the old settings: ","Ahora se usa el código del motor. Copia de la configuración anterior: ","已改为使用引擎源代码。原设置文件备份：","엔진 소스를 사용하도록 바꿨습니다. 이전 설정 파일 백업: ")+Path.GetRelativePath(this.Workspace.GameDirectory(Name),Backup);
            this.Feedback("saved",this.StatusPanel);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }
    private async void BindAssets(object Sender,RoutedEventArgs Args){
        if(this.Game==null){this.Status.Text=T("素材を接続するゲームを開いてください。","Open the game to connect assets to.","Abre el juego al que conectar recursos.","请打开要连接素材的游戏。","소재를 연결할 게임을 여세요.");return;}
        var Input=new TextBox{Header=T("4種類のテンプレートを含むフォルダー","Folder containing the 4 templates","Carpeta con las 4 plantillas","包含 4 种模板的文件夹","4종 템플릿이 들어 있는 폴더"),Text=this.Options.Assets??""};
        var Dialog=new UiDialog{XamlRoot=this.DialogRoot,Title=T("素材フォルダー","Asset folder","Carpeta de recursos","素材文件夹","소재 폴더"),Content=Input,PrimaryButtonText=T("接続","Connect","Conectar","连接","연결"),CloseButtonText=T("戻る","Back","Volver","返回","돌아가기")};
        try{
            //接続が要らないゲームでは、フォルダーを聞かない。
            if(this.Workspace.HasOwnAssets(this.Game)){this.Status.Text=T("このゲームは素材を自分で持つので、素材の接続は要りません。","This game has its own assets, so no connection is needed.","Este juego tiene sus propios recursos; no hace falta conectar.","此游戏自带素材，无需连接。","이 게임은 소재를 직접 가지고 있어 연결이 필요 없습니다.");return;}
            if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
            //エクスプローラーの「パスのコピー」で付く引用符を外す。
            var Folder=Input.Text.Trim().Trim('"').Trim();
            if(Folder.Length==0){throw new InvalidOperationException(T("素材フォルダーを入力してください。テンプレートごとのフォルダーを並べた場所です。","Enter the asset folder: the one containing a folder per template.","Escribe la carpeta de recursos, donde están las carpetas de cada plantilla.","请输入素材文件夹，即并列放置各模板文件夹的位置。","소재 폴더를 입력하세요. 템플릿별 폴더를 나란히 둔 곳입니다."));}
            var Next=this.Options with{Assets=Path.GetFullPath(Folder)};
            var NextWorkspace=Next.Open();
            NextWorkspace.BindAssets(this.Game);
            File.WriteAllText(Path.Combine(Next.Games,".asset-library"),Next.Assets);
            this.Options=Next;
            this.Workspace=NextWorkspace;
            if(this.ViewportDocument is {} Scene){this.RefreshSceneViewport(Scene,Reload:true);}
            this.RefreshGameView();
            this.Status.Text=T("素材を接続しました","Assets connected","Recursos conectados","已连接素材","소재를 연결했습니다");
            this.Feedback("saved",this.StatusPanel);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }
    private async void ReloadFile(object Sender,RoutedEventArgs Args){
        if(this.Current==null||this.Game==null){return;}
        try{
            if(this.HasChanges){
                var Dialog=new UiDialog{XamlRoot=this.DialogRoot,Title=T("編集内容を破棄して読み直しますか？","Discard changes and reload?","¿Descartar los cambios y recargar?","放弃修改并重新读取吗？","편집 내용을 버리고 다시 읽을까요?"),PrimaryButtonText=T("読み直す","Reload","Recargar","重新读取","다시 읽기"),CloseButtonText=T("編集を続ける","Keep editing","Seguir editando","继续编辑","편집 계속")};
                if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
            }
            this.Display(this.Workspace.Read(this.Game,this.Current.Path));
            this.Status.Text=T("再読込しました","Reloaded","Recargado","已重新读取","다시 읽었습니다");
            this.Feedback("click",this.FileTitle);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }
    private async Task Run(object Sender,Func<string,Task> Work){
        if(this.Game==null){this.Status.Text=T("ゲームを開いてください。","Open a game.","Abre un juego.","请打开游戏。","게임을 여세요.");return;}
        var Locked=false;
        try{
            this.SavePending();
            this.Feedback("click",(FrameworkElement)Sender);
            this.LockWork();
            Locked=true;
            this.Working=true;
            await Work(this.Game);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
        finally{
            if(Locked){this.UnlockWork();}
            // 失敗の印は、次の操作まで残す。
            if(this.StatusIcon.Kind=="error"){this.IsWorking=false;}else{this.Working=false;}
        }
    }
    private void BuildGame(object Sender,RoutedEventArgs Args)=>this.AfterMapCheck(T("ビルドする","Build","Compilar","生成","빌드합니다"),T("ビルド","Build","Compilar","生成","빌드"),T("ビルドしませんでした。","Build skipped.","No se compiló.","未生成。","빌드하지 않았습니다."),()=>_=this.BuildOnly(Sender));
    private Task BuildOnly(object Sender)=>this.RunAside(Sender,async(Name,Token)=>{
        this.Status.Text=T("コンパイル中…","Compiling…","Compilando…","编译中…","컴파일 중…");
        var (Target,Aot)=this.SelectedTarget;
        if(Target=="Browser"){this.Status.Text=T("ビルドに成功しました · ","Build succeeded · ","Compilación correcta · ","生成成功 · ","빌드 성공 · ")+await this.PublishForBrowser(Name,Aot,Token);}
        else{
            await this.BuildForRun(Name,Target,Aot,false,Token);
            this.Status.Text=T("ビルドに成功しました","Build succeeded","Compilación correcta","生成成功","빌드 성공");
        }
        this.Feedback("saved",this.StatusPanel);
    });
    private void OpenPreview(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        this.SavePending();
        if(this.Game==null){throw new InvalidOperationException(T("ゲームを開いてください。","Open a game.","Abre un juego.","请打开游戏。","게임을 여세요."));}
        var Exe=Environment.ProcessPath??throw new InvalidOperationException(T("Studio の起動元が分かりません。","Cannot determine how Studio was started.","No se sabe desde dónde se inició Studio.","无法确定 Studio 的启动来源。","Studio의 실행 원본을 알 수 없습니다."));
        var Info=new ProcessStartInfo(Exe){UseShellExecute=false};
        if(string.Equals(Path.GetFileNameWithoutExtension(Exe),"dotnet",StringComparison.OrdinalIgnoreCase)){
            Info.ArgumentList.Add(typeof(StudioPage).Assembly.Location);
        }
        foreach(var Arg in new[]{"--engine",this.Options.Engine,"--games",this.Options.Games,"--game",this.Game}){Info.ArgumentList.Add(Arg);}
        var Scene=this.OpenScenePath??this.LibraryFiles.FirstOrDefault(IsScenePath);
        if(Scene==null){throw new InvalidOperationException(T("開けるシーンがありません。","There is no scene to open.","No hay ninguna escena que abrir.","没有可打开的场景。","열 수 있는 씬이 없습니다."));}
        Info.ArgumentList.Add("--scene");Info.ArgumentList.Add(Scene);
        if(this.Options.Assets!=null){Info.ArgumentList.Add("--assets");Info.ArgumentList.Add(this.Options.Assets);}
        Process.Start(Info)?.Dispose();
    });
}
