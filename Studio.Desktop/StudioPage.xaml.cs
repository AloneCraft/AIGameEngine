using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Editor;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage:Page{
    private WorkspaceOptions Options;
    private GameWorkspace Workspace;
    private readonly CancellationTokenSource Lifetime=new();
    private GameChangeReview? LastReview;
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
                this.ShowError(new FileNotFoundException("指定したシーンを開けません。",InitialScene));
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
        Ui.SetIcon(this.SavedStatus,Unsaved||Map?"save":"check");
        Ui.SetLabel(this.SavedStatus,Unsaved?"未保存":Map?"地図が未保存":"すべて保存済み");
    }

    public void Stop(){
        this.Lifetime.Cancel();
        this.StopDcc();
        // この後は SendPrompt の続きが動かないことがあるので、AI の作業コピーをここで消す。
        try{this.LastReview?.Dispose();}
        catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){Trace.WriteLine(Error.Message);}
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
        var Input=new TextBox{Header="プロジェクト ZIP のパス"};
        var Dialog=new UiDialog{XamlRoot=this.DialogRoot,Title="ZIP を開く",
            Content=Input,PrimaryButtonText="取り込む",CloseButtonText="戻る",IsPrimaryButtonEnabled=false};
        Input.TextChanged+=(_,_)=>Dialog.IsPrimaryButtonEnabled=!string.IsNullOrWhiteSpace(Input.Text);
        try{
            if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
            this.SavePending();
            var PathName=Path.GetFullPath(Input.Text.Trim().Trim('"'));
            this.WorkArea.IsEnabled=false;
            this.Status.Text="ZIP を取り込んでいます…";
            var Token=this.Lifetime.Token;
            var Progress=new Progress<int>(Percent=>this.Status.Text=$"ZIP を取り込んでいます · {Percent}%");
            var Imported=await Task.Run(()=>{
                using var Archive=File.OpenRead(PathName);
                return this.Workspace.ImportArchive(Archive,Token,Progress);
            },Token);
            this.Home.ShowGames(this.Workspace,this.Game);
            this.ChooseGame(Imported.Name);
            this.Status.Text=Imported.Name+" を取り込みました。";
            this.Feedback("saved",this.StatusPanel);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
        finally{this.WorkArea.IsEnabled=true;}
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
            this.History.Text="";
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
        this.FileTitle.Text=Doc?.Path??"C# · シーン JSON";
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
        if(this.Current==null||this.Game==null){throw new InvalidOperationException("保存するファイルを開いてください。");}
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
        this.Status.Text="保存しました · "+Saved.Path;
        this.Feedback("saved",this.StatusPanel);
    }
    private void SaveFile(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        //下の「地図が未保存」を押したときは、地図を保存する。
        if(ReferenceEquals(Sender,this.SavedStatus)&&!this.HasChanges&&this.MapEditor is {HasUnsaved:true} Map){
            Map.Save();
            this.Status.Text=Map.Report;
            return;
        }
        this.Save();
    });
    private async void UseEngineSource(object Sender,RoutedEventArgs Args){
        try{
            if(this.Game is not {} Name){throw new InvalidOperationException("ゲームを開いてください。");}
            if(this.Workspace.IsDemo(Name)){throw new InvalidOperationException("デモは、もともとエンジンのソースを直接使っています。");}
            var Confirm=new UiDialog{
                XamlRoot=this.DialogRoot,Title="エンジンのソースを使う形にしますか？",PrimaryButtonText="書き換える",CloseButtonText="やめる",
                Content=new TextBlock{TextWrapping=TextWrapping.Wrap,
                    Text=$"「{Name}」のプロジェクト設定（{Name}.csproj、Directory.Build.props、Directory.Build.targets、{Name}.slnx）を書き換えます。書き換える前のファイルは、ゲームの .cge フォルダーに控えます。"},
            };
            if(await Confirm.ShowAsync()!=ContentDialogResult.Primary||this.Game!=Name){return;}
            this.Feedback("click",(FrameworkElement)Sender);
            this.SavePending();
            this.CloseLanguage();
            this.CloseLive();
            var Backup=this.Workspace.UseEngineSource(Name);
            this.RestartGameView();
            this.Status.Text="エンジンのソースを使う形にしました。元の設定ファイルの控え: "+Path.GetRelativePath(this.Workspace.GameDirectory(Name),Backup);
            this.Feedback("saved",this.StatusPanel);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }
    private async void BindAssets(object Sender,RoutedEventArgs Args){
        if(this.Game==null){this.Status.Text="素材を接続するゲームを開いてください。";return;}
        var Input=new TextBox{Header="4種類のテンプレートを含むフォルダー",Text=this.Options.Assets??""};
        var Dialog=new UiDialog{XamlRoot=this.DialogRoot,Title="素材フォルダー",Content=Input,PrimaryButtonText="接続",CloseButtonText="戻る"};
        try{
            //接続が要らないゲームでは、フォルダーを聞かない。
            if(this.Workspace.HasOwnAssets(this.Game)){this.Status.Text="このゲームは素材を自分で持つので、素材の接続は要りません。";return;}
            if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
            //エクスプローラーの「パスのコピー」で付く引用符を外す。
            var Folder=Input.Text.Trim().Trim('"').Trim();
            if(Folder.Length==0){throw new InvalidOperationException("素材フォルダーを入力してください。テンプレートごとのフォルダーを並べた場所です。");}
            var Next=this.Options with{Assets=Path.GetFullPath(Folder)};
            var NextWorkspace=Next.Open();
            NextWorkspace.BindAssets(this.Game);
            File.WriteAllText(Path.Combine(Next.Games,".asset-library"),Next.Assets);
            this.Options=Next;
            this.Workspace=NextWorkspace;
            if(this.ViewportDocument is {} Scene){this.RefreshSceneViewport(Scene,Reload:true);}
            this.RefreshGameView();
            this.Status.Text="素材を接続しました";
            this.Feedback("saved",this.StatusPanel);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }
    private async void ReloadFile(object Sender,RoutedEventArgs Args){
        if(this.Current==null||this.Game==null){return;}
        try{
            if(this.HasChanges){
                var Dialog=new UiDialog{XamlRoot=this.DialogRoot,Title="編集内容を破棄して読み直しますか？",PrimaryButtonText="読み直す",CloseButtonText="編集を続ける"};
                if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
            }
            this.Display(this.Workspace.Read(this.Game,this.Current.Path));
            this.Status.Text="再読込しました";
            this.Feedback("click",this.FileTitle);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }
    private async Task Run(object Sender,Func<string,Task> Work){
        if(this.Game==null){this.Status.Text="ゲームを開いてください。";return;}
        try{
            this.SavePending();
            this.Feedback("click",(FrameworkElement)Sender);
            this.WorkspaceGrid.IsHitTestVisible=false;
            this.WorkArea.IsEnabled=false;
            this.Working=true;
            await Work(this.Game);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
        finally{
            this.WorkArea.IsEnabled=true;
            this.WorkspaceGrid.IsHitTestVisible=true;
            // 失敗の印は、次の操作まで残す。
            if(this.StatusIcon.Kind=="error"){this.IsWorking=false;}else{this.Working=false;}
        }
    }
    private void BuildGame(object Sender,RoutedEventArgs Args)=>this.AfterMapCheck("ビルドする","ビルド","ビルドしませんでした。",()=>_=this.BuildOnly(Sender));
    private Task BuildOnly(object Sender)=>this.RunAside(Sender,async(Name,Token)=>{
        this.Status.Text="コンパイル中…";
        var (Target,Aot)=this.SelectedTarget;
        if(Target=="Browser"){this.Status.Text="ビルドに成功しました · "+await this.PublishForBrowser(Name,Aot,Token);}
        else{
            await this.BuildForRun(Name,Target,Aot,false,Token);
            this.Status.Text="ビルドに成功しました";
        }
        this.Feedback("saved",this.StatusPanel);
    });
    private void PromptKeyDown(object Sender,Microsoft.UI.Xaml.Input.KeyRoutedEventArgs Args){
        if(Args.Key!=Windows.System.VirtualKey.Enter||!KeyHeld(Windows.System.VirtualKey.Control)){return;}
        Args.Handled=true;
        if(this.SendPromptButton.IsEnabled){this.SendPrompt(this.SendPromptButton,new RoutedEventArgs());}
    }
    private async void SendPrompt(object Sender,RoutedEventArgs Args){
        var Request=this.Prompt.Text.Trim();
        if(Request.Length==0||this.Reviewing){return;}
        if(this.TryHandleDccAiPrompt(Request)){return;}
        await this.Run(Sender,async Name=>{
            this.Status.Text="AI が作業中…";
            // 素材を写して調べるのに時間がかかるので、画面を止めない。
            using var Review=await Task.Run(()=>new GameChangeReview(this.Options,this.Workspace,Name));
            this.LastReview=Review;
            var Context=new List<string>();
            if(this.Current is {} Doc){Context.Add("開いているファイル "+Doc.Path);}
            if(this.OpenScenePath is {} Scene){Context.Add("シーン "+Scene);}
            if(this.ActiveNodeId is {} Id){Context.Add("選択中のノード "+this.EntityTitle.Text+" · ID "+Id);}
            if(Review.UncopiedAssets.Count>0){Context.Add("大きいため作業コピーに入れていない素材（同じ名前で作らないこと） "+string.Join("、",Review.UncopiedAssets.Take(20)));}
            var Reply=await new CodexChat().Send(Review.Options,Name,string.Join("\n",Context.Append(Request)),this.Lifetime.Token,
                new Progress<string>(Message=>this.Status.Text=Message),ReviewOnly:true);
            this.History.Text+=$"あなた　{Request}\n\nAI　{Reply}\n\n";
            this.Prompt.Text="";
            var Changes=Review.Changes();
            var Assets=await Task.Run(Review.AssetChanges);
            if(Changes.Length+Assets.Length==0){this.Status.Text="AI の応答を受信しました";return;}
            this.Reviewing=true;
            this.WorkArea.IsEnabled=true;
            try{
                var Selected=await this.ReviewChanges(Changes,Assets);
                if(Selected.Documents.Length+Selected.Assets.Length==0){this.Status.Text="AI の変更を適用せずに終了しました";return;}
                this.ApplyAiReview(Review,Selected.Documents,Selected.Assets,Request);
            }finally{this.Reviewing=false;this.WorkArea.IsEnabled=false;}
            var Previous=this.Current?.Path;
            var Info=this.Workspace.Inspect(Name);
            this.LibraryFiles=Info.Files.ToArray();
            this.RefreshContent();
            this.Display(Previous!=null&&Info.Files.Contains(Previous)?this.Workspace.Read(Name,Previous):null);
            this.Status.Text="承認した AI の変更を適用しました";
            this.Feedback("saved",this.StatusPanel);
        });
    }
    private void OpenPreview(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        this.SavePending();
        if(this.Game==null){throw new InvalidOperationException("ゲームを開いてください。");}
        var Exe=Environment.ProcessPath??throw new InvalidOperationException("Studio の起動元が分かりません。");
        var Info=new ProcessStartInfo(Exe){UseShellExecute=false};
        if(string.Equals(Path.GetFileNameWithoutExtension(Exe),"dotnet",StringComparison.OrdinalIgnoreCase)){
            Info.ArgumentList.Add(typeof(StudioPage).Assembly.Location);
        }
        foreach(var Arg in new[]{"--engine",this.Options.Engine,"--games",this.Options.Games,"--game",this.Game}){Info.ArgumentList.Add(Arg);}
        var Scene=this.OpenScenePath??this.LibraryFiles.FirstOrDefault(IsScenePath);
        if(Scene==null){throw new InvalidOperationException("開けるシーンがありません。");}
        Info.ArgumentList.Add("--scene");Info.ArgumentList.Add(Scene);
        if(this.Options.Assets!=null){Info.ArgumentList.Add("--assets");Info.ArgumentList.Add(this.Options.Assets);}
        Process.Start(Info)?.Dispose();
    });
}
