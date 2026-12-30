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

    private bool Switching;
    private bool Reviewing;

    public StudioPage(WorkspaceOptions Options,string? InitialGame=null,string? InitialScene=null){
        this.Options=Options;
        this.Workspace=Options.Open();
        this.InitializeComponent();
        this.InitializeShell();
        this.InitializeViewport();
        this.InitializeCodeView();
        this.InitializeLive();
        this.InitializeGraph();
        this.InitializeLook();
        this.InitializeDcc();
        this.TemplatesBox.ItemsSource=this.Workspace.Templates;
        this.TemplatesBox.SelectedIndex=0;
        this.ShowDemos();
        this.GamesBox.ItemsSource=this.Workspace.Games();
        //開けないゲームを自動で選ぶと、何も操作していないのにエラーが出るので、開ける最初のゲームを選ぶ。
        if(InitialGame is null){
            this.GamesBox.SelectedItem=this.Workspace.Games().FirstOrDefault(this.CanOpenGame);
        }else if(this.SwitchGame(InitialGame)&&InitialScene is not null){
            if(this.LibraryFiles.Contains(InitialScene)&&IsScenePath(InitialScene)){
                this.SelectFilePath(InitialScene);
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
        if(this.Game==null){
            this.StartSheet.Visibility=Visibility.Visible;
            this.Loaded+=(_,_)=>this.FocusStart();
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
    private void ShowUnsaved()=>this.UnsavedMark.Visibility=this.HasChanges?Visibility.Visible:Visibility.Collapsed;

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
    private void CreateGame(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        this.SavePending();
        var Created=this.Workspace.Create(this.GameName.Text,(string)this.TemplatesBox.SelectedItem);
        this.GamesBox.ItemsSource=this.Workspace.Games();
        this.GamesBox.SelectedItem=Created.Name;
        this.GameName.Text="";
        this.CloseSheets();
    });

    private async void ImportGameArchive(object Sender,RoutedEventArgs Args){
        var Input=new TextBox{Header="プロジェクト ZIP のパス"};
        var Dialog=new UiDialog{XamlRoot=this.XamlRoot,Title="ZIP を開く",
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
            this.GamesBox.ItemsSource=this.Workspace.Games();
            this.GamesBox.SelectedItem=Imported.Name;
            this.CloseSheets();
            this.Status.Text=Imported.Name+" を取り込みました。";
            this.Feedback("saved",this.StatusPanel);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
        finally{this.WorkArea.IsEnabled=true;}
    }

    private bool CanOpenGame(string Name){
        try{
            this.Workspace.Inspect(Name);
            return true;
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException or KeyNotFoundException){
            return false;
        }
    }
    private void ShowDemos(){
        foreach(var Demo in this.Workspace.Demos()){
            var Row=new ListViewItem{Content=Ui.Line("game",Demo.Title,Demo.Name),Tag=Demo.Name,HorizontalContentAlignment=HorizontalAlignment.Stretch};
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Row,Demo.Title);
            this.DemosBox.Items.Add(Row);
        }
        if(this.DemosBox.Items.Count==0){return;}
        this.DemosTitle.Visibility=Visibility.Visible;
        this.DemosBox.Visibility=Visibility.Visible;
    }
    /// <summary>ゲームとデモの 2 つの一覧のうち、開いているものがある方だけに印を付ける。</summary>
    private void MarkOpenGame(){
        this.Switching=true;
        this.GamesBox.SelectedItem=this.GamesBox.Items.FirstOrDefault(Item=>Item is string Name&&Name==this.Game);
        this.DemosBox.SelectedItem=this.DemosBox.Items.FirstOrDefault(Item=>Item is ListViewItem Row&&(string)Row.Tag==this.Game);
        this.Switching=false;
    }
    private void GameSelected(object Sender,SelectionChangedEventArgs Args){
        var Chosen=((ListView)Sender).SelectedItem;
        if(this.Switching||(Chosen as string??(Chosen as ListViewItem)?.Tag as string) is not {} Name||Name==this.Game){return;}
        if(this.AskBeforeSwitch(Name)){
            // マウスで押したときは、この処理の後に一覧が選択を決め直すので、それが済んでから印を戻す。
            this.DispatcherQueue.TryEnqueue(this.MarkOpenGame);
            return;
        }
        this.SwitchGame(Name);
    }
    /// <summary>切り替えられたときは真。失敗したときは元のゲームのまま、理由を下段に出す。</summary>
    private bool SwitchGame(string Name){
        try{
            this.SavePending();
            var Info=this.Workspace.Inspect(Name);
            // 前のゲームのビルドと「実行」を止める。次のゲームを待たせない。
            this.RunStop?.Cancel();
            this.CloseLive();
            this.Game=Name;
            this.OpenScenePath=null;
            this.CloseLanguage();
            this.FoldedNodes.Clear();
            this.SceneHistories.Clear();
            this.InvalidateGameScreens();
            this.LibraryFiles=Info.Files.ToArray();
            this.Display(null);
            this.ReadCatalog();
            // 前のゲームの文書を閉じてから、新しいゲームのシーンで参照を確かめる。
            this.WatchAssetSources(CheckStale:true);
            if(this.AssetLibraryToggle.IsChecked==true){this.RefreshAssetLibrary();}
            this.History.Text="";
            this.FileSearch.Text="";
            this.CollapsedFolders=FileTreeBuilder.InitialCollapsed(this.LibraryFiles);
            this.ApplyFileFilter(null);
            var Initial=this.LibraryFiles.FirstOrDefault(P=>IsScenePath(P)&&Path.GetFileName(P).StartsWith("Lvl_",StringComparison.OrdinalIgnoreCase))
                ??this.LibraryFiles.FirstOrDefault(P=>IsScenePath(P)&&Path.GetFileName(P).Equals("ExampleProjectWelcome.json",StringComparison.OrdinalIgnoreCase))
                ??this.LibraryFiles.FirstOrDefault(P=>P.StartsWith("Scenes/Maps/",StringComparison.OrdinalIgnoreCase)&&P.EndsWith(".json",StringComparison.OrdinalIgnoreCase))
                ??this.LibraryFiles.FirstOrDefault(P=>P.StartsWith("Scenes/場面/",StringComparison.OrdinalIgnoreCase)&&P.EndsWith(".json",StringComparison.OrdinalIgnoreCase))
                ??this.LibraryFiles.FirstOrDefault(IsScenePath)??this.LibraryFiles.FirstOrDefault();
            this.SelectFilePath(Initial);
            this.SetViewportMode(true);
            this.ShowGameName();
            this.MarkOpenGame();
            this.Status.Text=Name+" · "+Info.Template;
            this.TidyLater(this.Workspace,Name);
            return true;
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.MarkOpenGame();
            this.ShowError(Error);
            return false;
        }
    }
    internal Action<string> RevealInFileManager=FileReveal.Reveal;

    private void FileRightTapped(object Sender,Microsoft.UI.Xaml.Input.RightTappedRoutedEventArgs Args){
        if(this.Game is null){return;}
        string? Target=null;
        for(DependencyObject? Node=Args.OriginalSource as DependencyObject;Node!=null&&Node!=this.Files;Node=VisualTreeHelper.GetParent(Node)){
            if(Node is ListViewItem Item&&Item.Tag is FileTreeRow Row){Target=Row.Path;break;}
            if(Node is UiNameRow OldRow&&OldRow.Value.Length>0){Target=OldRow.Value;break;}
        }
        Target??=this.Current?.Path;
        var Menu=new MenuFlyout();
        var RevealItem=new MenuFlyoutItem{Text="エクスプローラーで開く"};
        RevealItem.Click+=(_,_)=>this.RevealFile(Target);
        Menu.Items.Add(RevealItem);
        if(Target is {Length:>0}){
            var Folder=Path.GetDirectoryName(Target)?.Replace('\\','/');
            if(!string.IsNullOrEmpty(Folder)){
                var FolderItem=new MenuFlyoutItem{Text="親フォルダを開く"};
                FolderItem.Click+=(_,_)=>this.RevealFile(Folder);
                Menu.Items.Add(FolderItem);
            }
        }
        Args.Handled=true;
        Menu.ShowAt(this.Files,Args.GetPosition(this.Files));
    }

    private void RevealFile(string? RelativePath)=>this.Command(this.Files,()=>{
        if(this.Game is not {} Name){throw new InvalidOperationException("ゲームを開いてください。");}
        var FullPath=FileReveal.ResolveTargetPath(this.Workspace.GameDirectory(Name),RelativePath);
        this.RevealInFileManager(FullPath);
    });

    private void FileSelected(object Sender,SelectionChangedEventArgs Args){
        if(this.Switching||this.Game==null||this.Files.SelectedItem is not ListViewItem Item||Item.Tag is not FileTreeRow Row){return;}
        if(Row.IsFolder){
            if(!this.CollapsedFolders.Add(Row.Path)){this.CollapsedFolders.Remove(Row.Path);}
            this.ApplyFileFilter(this.Current?.Path);
            return;
        }
        var PathName=Row.Path;
        try{
            this.SavePending();
            this.Display(this.Workspace.Read(this.Game,PathName));
            this.SetViewportMode(IsScenePath(PathName));
            this.Feedback("select",this.FileTitle);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.SelectFilePath(this.Current?.Path);
            this.ShowError(Error);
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
    private void SaveFile(object Sender,RoutedEventArgs Args)=>this.Command(Sender,this.Save);
    private void UpgradeGameSdk(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.Game==null){throw new InvalidOperationException("ゲームを開いてください。");}
        this.SavePending();
        this.CloseLanguage();
        this.CloseLive();
        var Version=this.Workspace.UpgradeGameSdk(this.Game);
        this.RestartGameView();
        this.Status.Text="ゲーム SDK を更新しました · "+Version;
        this.Feedback("saved",this.StatusPanel);
    });
    private async void BindAssets(object Sender,RoutedEventArgs Args){
        if(this.Game==null){this.Status.Text="素材を接続するゲームを開いてください。";return;}
        var Input=new TextBox{Header="4種類のテンプレートを含むフォルダー",Text=this.Options.Assets??""};
        var Dialog=new UiDialog{XamlRoot=this.XamlRoot,Title="素材フォルダー",Content=Input,PrimaryButtonText="接続",CloseButtonText="戻る"};
        try{
            if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
            var Next=this.Options with{Assets=Path.GetFullPath(Input.Text)};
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
                var Dialog=new UiDialog{XamlRoot=this.XamlRoot,Title="編集内容を破棄して読み直しますか？",PrimaryButtonText="読み直す",CloseButtonText="編集を続ける"};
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
    private async void BuildGame(object Sender,RoutedEventArgs Args)=>await this.RunAside(Sender,async(Name,Token)=>{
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
        await this.Run(Sender,async Name=>{
            this.Status.Text="AI が作業中…";
            using var Review=new GameChangeReview(this.Options,this.Workspace,Name);
            this.LastReview=Review;
            var Context=new List<string>();
            if(this.Current is {} Doc){Context.Add("開いているファイル "+Doc.Path);}
            if(this.OpenScenePath is {} Scene){Context.Add("シーン "+Scene);}
            if(this.ActiveNodeId is {} Id){Context.Add("選択中のノード "+this.EntityTitle.Text+" · ID "+Id);}
            var Reply=await new CodexChat().Send(Review.Options,Name,string.Join("\n",Context.Append(Request)),this.Lifetime.Token,
                new Progress<string>(Message=>this.Status.Text=Message),ReviewOnly:true);
            this.History.Text+=$"あなた　{Request}\n\nAI　{Reply}\n\n";
            this.Prompt.Text="";
            var Changes=Review.Changes();
            if(Changes.Length==0){this.Status.Text="AI の応答を受信しました";return;}
            this.Reviewing=true;
            this.WorkArea.IsEnabled=true;
            try{
                var Selected=await this.ReviewChanges(Changes);
                if(Selected.Length==0){this.Status.Text="AI の変更を適用せずに終了しました";return;}
                Review.Apply(Selected);
            }finally{this.Reviewing=false;this.WorkArea.IsEnabled=false;}
            var Previous=this.Current?.Path;
            this.Switching=true;
            try{
                var Info=this.Workspace.Inspect(Name);
                this.LibraryFiles=Info.Files.ToArray();
                this.ApplyFileFilter(Previous);
                this.Display(Previous!=null&&Info.Files.Contains(Previous)?this.Workspace.Read(Name,Previous):null);
            }finally{this.Switching=false;}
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
