using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Editor;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI;
namespace AIGameEngine.Studio;
public sealed partial class StudioPage:Page{
    private WorkspaceOptions Options;
    private GameWorkspace Workspace;
    private readonly CancellationTokenSource Lifetime=new();
    private string?Game;
    private Document?Current;
    private string DisplayedText="";
    private Border?SelectedOutline;
    private bool Switching;
    private bool Reviewing;
    public StudioPage(WorkspaceOptions Options,string?InitialGame=null){
        this.Options=Options;
        this.Workspace=Options.Open();
        this.InitializeComponent();
        this.InitializeSystemUsage();
        this.InitializeCoordinateDigits();
        this.InitializeViewport();
        this.TemplatesBox.ItemsSource=this.Workspace.Templates;
        this.TemplatesBox.SelectedIndex=0;
        this.GamesBox.ItemsSource=this.Workspace.Games();
        if(InitialGame is null){this.GamesBox.SelectedIndex=0;}else{this.GamesBox.SelectedItem=InitialGame;}
        this.BuildButton.IsEnabled=OperatingSystem.IsWindows();
        this.RunGameButton.IsEnabled=OperatingSystem.IsWindows();
        this.PreviewButton.IsEnabled=OperatingSystem.IsWindows();
        this.PhysicsDiagnosticsButton.IsEnabled=OperatingSystem.IsWindows();
    }
    public void Stop(){
        this.StopStudioConnection();
        this.ClearDebugSession();
        this.Lifetime.Cancel();
        this.AiApiKey=null;
        this.AiApiKeyInput.Password="";
        this.CloseMermaidPreview();
        this.ClearAssetThumbnail();
        this.ClearListThumbnails();
        this.SourceWatcher?.Dispose();
        this.CloseLanguage();
        this.BrowserPreview?.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
    internal bool TrySaveOnClose(){
        try{
            this.SavePending();
            if(this.ExternalSceneDrafts.Count!=0){
                this.Status.Text="未保存の MCP シーン編集があります。対象シーンを開いて保存するか、再読込で破棄してください。";
                return false;
            }
            return true;
        }catch(Exception Error){this.ShowError(Error);return false;}
    }
    internal bool HasChanges=>this.Current!=null&&(this.DisplayedText!=this.Code.Text||this.InspectorDirty);
    private void Feedback(string Cue,FrameworkElement Target){
        if(!this.IsLoaded){return;}
        if(this.Motion.IsChecked==true){
            long 選んだ値;
            if(Cue=="saved"){
                選んだ値=300;
            }else{
                選んだ値=165;
            }
            var Animation=new DoubleAnimation{From=.48,To=1,Duration=new Duration(TimeSpan.FromMilliseconds(選んだ値))};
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
        }catch(Exception Error){this.ShowError(Error);}
    }
    private void ShowError(Exception Error){
        this.Status.Text=Error.Message;
        this.Feedback("error",this.StatusPanel);
    }
    private void CreateGame(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        this.CreateProject(this.GameName.Text,(string)this.TemplatesBox.SelectedItem);
        this.GameName.Text="";
    });
    private void CreateProject(string Name,string Template){
        this.SavePending();
        var Created=this.Workspace.Create(Name,Template);
        this.GamesBox.ItemsSource=this.Workspace.Games();
        this.GamesBox.SelectedItem=Created.Name;
    }
    private async void ImportGameArchive(object Sender,RoutedEventArgs Args){
        this.SettingsDock.Visibility=Visibility.Collapsed;
        var Input=new TextBox{Header="プロジェクト ZIP のパス"};
        var(Target,Aot)=this.SelectedTarget;
        var CanRun=this.RunGameButton.IsEnabled;
        var Content=new StackPanel{Spacing=2};
        Content.Children.Add(Input);
        if(CanRun){
            var TargetLabel=((ComboBoxItem)this.BuildTarget.SelectedItem).Content;
            Content.Children.Add(new TextBlock{Text=$"実行先は {TargetLabel} です。信頼できる ZIP を選んでください。",TextWrapping=TextWrapping.Wrap});
        }
        string 選んだ値2;
        if(CanRun){
            選んだ値2="取り込んで実行";
        }else{
            選んだ値2="";
        }
        var Dialog=new ContentDialog{XamlRoot=this.XamlRoot,RequestedTheme=ElementTheme.Dark,Title="ZIP を開く",
            Content=Content,PrimaryButtonText="取り込む",SecondaryButtonText=選んだ値2,
            CloseButtonText="戻る",IsPrimaryButtonEnabled=false,IsSecondaryButtonEnabled=false};
        Input.TextChanged+=(_,_)=>{
            Dialog.IsPrimaryButtonEnabled=!string.IsNullOrWhiteSpace(Input.Text);
            Dialog.IsSecondaryButtonEnabled=CanRun&&Dialog.IsPrimaryButtonEnabled;
        };
        try{
            var Choice=await Dialog.ShowAsync();
            if(Choice==ContentDialogResult.None){return;}
            this.SavePending();
            var PathName=Path.GetFullPath(Input.Text.Trim().Trim('"'));
            this.IsEnabled=false;
            this.Status.Text="ZIP を取り込んでいます…";
            var Token=this.Lifetime.Token;
            var Progress=new Progress<int>(Percent=>this.Status.Text=$"ZIP を取り込んでいます · {Percent}%");
            var Imported=await Task.Run(()=>{
                using var Archive=File.OpenRead(PathName);
                return this.Workspace.ImportArchive(Archive,Token,Progress);
            },Token);
            this.GamesBox.ItemsSource=this.Workspace.Games();
            this.GamesBox.SelectedItem=Imported.Name;
            if(Choice==ContentDialogResult.Secondary){
                await this.RunSelectedGame(Imported.Name,Target,Aot);
            }else{
                this.Status.Text=Imported.Name+" を取り込みました。";
                this.Feedback("saved",this.StatusPanel);
            }
        }catch(Exception Error){this.ShowError(Error);}finally{this.IsEnabled=true;}
    }
    private void GameSelected(object Sender,SelectionChangedEventArgs Args){
        if(this.Switching||this.GamesBox.SelectedItem is not string Name||Name==this.Game){return;}
        try{
            this.SavePending();
            var Info=this.Workspace.Inspect(Name);
            this.StopStudioConnection();
            this.Game=Name;
            this.UpdateAiUndo();
            this.OpenScenePath=null;
            this.LastCodePath=null;
            this.LastSpecificationPath=null;
            this.LastSceneNodes.Clear();
            this.CloseLanguage();
            this.Display(null);
            // 前のゲームの文書を閉じてから、新しいゲームのシーンで参照を確かめる。
            this.WatchAssetSources(CheckStale:true);
            if(this.AssetLibraryToggle.IsChecked==true){this.RefreshAssetLibrary();}
            this.History.Text="";
            this.LibraryFiles=Info.Files.ToArray();
            this.RefreshSceneParts(null);
            this.FileSearch.Text="";
            this.ApplyFileFilter(null);
            var InitialPath=this.LibraryFiles.FirstOrDefault(P=>IsScenePath(P)&&Path.GetFileName(P).StartsWith("Lvl_",StringComparison.OrdinalIgnoreCase))
                ??this.LibraryFiles.FirstOrDefault(IsScenePath)??this.LibraryFiles.FirstOrDefault();
            if(InitialPath!=null){this.OpenProjectFile(InitialPath);}else{this.SetViewportMode(true);}
            this.Status.Text=Name+" · "+Info.Template;
            this.StartStudioConnection(Name);
        }catch(Exception Error){
            this.Switching=true;
            this.GamesBox.SelectedItem=this.Game;
            this.Switching=false;
            this.ShowError(Error);
        }
    }
    private void FileSelected(object Sender,SelectionChangedEventArgs Args){
        if(this.Switching||this.Game==null||this.Files.SelectedItem is not string PathName){return;}
        try{
            this.OpenProjectFile(PathName);
            this.Feedback("select",this.WorkTabTitle);
        }catch(Exception Error){
            this.Switching=true;
            this.Files.SelectedItem=this.Current?.Path;
            this.Switching=false;
            this.ShowError(Error);
        }
    }
    private void OpenProjectFile(string PathName){
        if(this.Game is not{}Name){return;}
        if(this.Current?.Path!=PathName){
            if(this.Current is{}Previous&&IsScenePath(Previous.Path)){
                if(this.ActiveNodeId is{}SelectedNode){this.LastSceneNodes[Previous.Path]=SelectedNode;}else{this.LastSceneNodes.Remove(Previous.Path);}
            }
            this.SavePending();
            if(this.ExternalSceneDrafts.TryGetValue((Name,PathName),out var Draft)){
                this.DisplayExternalSceneEdit(Draft.Original,Draft.Text,this.LastSceneNodes.GetValueOrDefault(PathName));
            }else{
                this.Display(this.Workspace.Read(Name,PathName));
            }
            if(IsScenePath(PathName)&&this.LastSceneNodes.TryGetValue(PathName,out var NodeId)){
                this.Nodes.SelectedItem=this.Nodes.Items.OfType<Grid>().FirstOrDefault(Row=>((SceneEntry)Row.Tag).Id==NodeId);
            }
        }
        if(IsSpecificationPath(PathName)){this.LastSpecificationPath=PathName;}else if(!IsScenePath(PathName)){this.LastCodePath=PathName;}
        var WasSwitching=this.Switching;
        this.Switching=true;
        try{this.Files.SelectedItem=PathName;}finally{this.Switching=WasSwitching;}
        this.SetViewportMode(IsScenePath(PathName));
    }
    private void Display(Document?Doc){
        this.CloseMermaidPreview();
        this.MermaidToggle.Visibility=VisibleWhen(IsSpecificationPath(Doc?.Path));
        this.HideSuggestions();
        this.Current=Doc;
        this.UpdateExternalUndo();
        if(Doc==null||!Doc.Path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)){this.CloseLanguage();}
        if(Doc?.Path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)==true){
            this.CodeTools.Visibility=Visibility.Visible;
        }else{
            this.CodeTools.Visibility=Visibility.Collapsed;
        }
        this.Code.Text=Doc?.Text??"";
        this.RefreshFlow();
        this.DisplayedText=this.Code.Text;
        this.Code.IsReadOnly=Doc==null;
        this.UpdateGameProjectSelection();
        if(this.SelectedOutline!=null){this.SelectedOutline.Visibility=Visibility.Collapsed;}
        this.SelectedOutline=null;
        this.ClearInspector();
        this.SetSceneHistoryScope(Doc?.Path);
        this.UpdateDocumentState();
        if(Doc==null){this.Nodes.Items.Clear();this.RefreshSceneViewport(null);return;}
        if(!IsScenePath(Doc.Path)){this.Nodes.SelectedItem=null;return;}
        this.OpenScenePath=Doc.Path;
        this.RefreshSceneViewport(Doc);
        this.Nodes.Items.Clear();
        var Depths=new Dictionary<string,int>();
        foreach(var Node in SceneEditing.Outline(Doc)){
            int Depth;
            if(Node.Parent==null){
                Depth=0;
            }else{
                Depth=Depths[Node.Parent]+1;
            }
            Depths[Node.Id]=Depth;
            var Outline=new Border{BorderBrush=new SolidColorBrush(Color.FromArgb(255,167,140,222)),
                BorderThickness=new Thickness(1,0,0,0),Opacity=0,IsHitTestVisible=false};
            var Row=new Grid{Margin=new Thickness(Math.Min(Depth,7)*9,0,0,0),Tag=Node};
            Row.Children.Add(Outline);
            Row.Children.Add(new TextBlock{Text=Node.Name,CharacterSpacing=-50,Margin=new Thickness(5,1),VerticalAlignment=VerticalAlignment.Center});
            this.Nodes.Items.Add(Row);
        }
    }
    private void SavePending(){
        if(this.HasChanges&&!this.RememberExternalDraft()){this.Save();}
    }
    private void Save(){
        if(this.Current==null||this.Game==null){throw new InvalidOperationException("保存するファイルを開いてください。");}
        this.FlushInspector();
        var Original=this.Current.Text;
        var Break=Original.IndexOfAny(['\r','\n']);
        string Eol;
        if(Break<0){
            Eol="\n";
        }else if(Original.AsSpan(Break).StartsWith("\r\n")){
            Eol="\r\n";
        }else{
            Eol=Original[Break].ToString();
        }
        string 選んだ値;
        if(this.HasChanges){
            選んだ値=this.Code.Text.ReplaceLineEndings(Eol);
        }else{
            選んだ値=Original;
        }
        var Saved=this.Workspace.Save(this.Game,this.Current.Path,選んだ値,this.Current.Revision);
        this.ExternalSceneDrafts.Remove((this.Game,Saved.Path));
        var Inspected=this.ActiveNodeId;
        this.Display(Saved);
        if(Inspected!=null){this.Nodes.SelectedItem=this.Nodes.Items.Cast<Grid>().FirstOrDefault(R=>((SceneEntry)R.Tag).Id==Inspected);}
        this.Status.Text="保存しました · "+Saved.Path;
        this.Feedback("saved",this.StatusPanel);
    }
    private void SaveFile(object Sender,RoutedEventArgs Args)=>this.Command(Sender,this.Save);
    private void UpgradeGameSdk(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.Game==null){throw new InvalidOperationException("ゲームを開いてください。");}
        this.SavePending();
        this.CloseLanguage();
        var Version=this.Workspace.UpgradeGameSdk(this.Game);
        this.Status.Text="ゲーム SDK を更新しました · "+Version;
        this.Feedback("saved",this.StatusPanel);
    });
    private async void BindAssets(object Sender,RoutedEventArgs Args){
        this.SettingsDock.Visibility=Visibility.Collapsed;
        if(this.Game==null){this.Status.Text="素材を接続するゲームを開いてください。";return;}
        var Input=new TextBox{Header="4種類のテンプレートを含むフォルダー",Text=this.Options.Assets??""};
        var Dialog=new ContentDialog{XamlRoot=this.XamlRoot,Title="素材フォルダー",Content=Input,PrimaryButtonText="接続",CloseButtonText="戻る"};
        try{
            if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
            var Next=this.Options with{Assets=Path.GetFullPath(Input.Text)};
            var NextWorkspace=Next.Open();
            NextWorkspace.BindAssets(this.Game);
            File.WriteAllText(Path.Combine(Next.Games,".asset-library"),Next.Assets);
            this.Options=Next;
            this.Workspace=NextWorkspace;
            if(this.ViewportDocument is{}Scene){this.RefreshSceneViewport(Scene,Reload:true);}
            this.Status.Text="素材を接続しました";
            this.Feedback("saved",this.StatusPanel);
        }catch(Exception Error){this.ShowError(Error);}
    }
    private async void ReloadFile(object Sender,RoutedEventArgs Args){
        this.SettingsDock.Visibility=Visibility.Collapsed;
        if(this.Current==null||this.Game==null){return;}
        try{
            if(this.HasChanges){
                var Dialog=new ContentDialog{XamlRoot=this.XamlRoot,Title="編集内容を破棄して読み直しますか？",PrimaryButtonText="読み直す",CloseButtonText="編集を続ける"};
                if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
            }
            var Reloaded=this.Workspace.Read(this.Game,this.Current.Path);
            this.ExternalSceneDrafts.Remove((this.Game,Reloaded.Path));
            this.ExternalSceneHistory.Remove((this.Game,Reloaded.Path));
            this.Display(Reloaded);
            this.Status.Text="再読込しました";
            this.Feedback("click",this.WorkTabTitle);
        }catch(Exception Error){this.ShowError(Error);}
    }
    private async Task Run(object Sender,Func<string,Task>Work){
        if(this.Game==null){this.Status.Text="ゲームを開いてください。";return;}
        try{
            this.SavePending();
            if(this.ExternalSceneDrafts.Keys.Any(Key=>Key.Game==this.Game)){
                throw new InvalidOperationException("ビルドや実行の前に MCP で変更したシーンを保存してください。");
            }
            this.Feedback("click",(FrameworkElement)Sender);
            this.WorkspaceGrid.IsHitTestVisible=false;
            this.IsEnabled=false;
            await Work(this.Game);
        }catch(Exception Error){this.ShowError(Error);}finally{this.IsEnabled=true;this.WorkspaceGrid.IsHitTestVisible=true;}
    }
    private async void BuildGame(object Sender,RoutedEventArgs Args)=>await this.Run(Sender,async Name=>{
        this.Status.Text="コンパイル中…";
        var(Target,Aot)=this.SelectedTarget;
        await this.BuildForRun(Name,Target,Aot,false);
        this.Status.Text="ビルドに成功しました";
        this.Feedback("saved",this.StatusPanel);
    });
    private async void SendPrompt(object Sender,RoutedEventArgs Args){
        var Request=this.Prompt.Text.Trim();
        if(Request.Length==0||this.Reviewing){return;}
        var Key=this.AiApiKey;
        if(Key!=null&&this.Current==null){this.Status.Text="AI に渡すファイルを開いてください。";return;}
        await this.Run(Sender,async Name=>{
            this.Status.Text="AI が作業中…";
            using var Review=new GameChangeReview(this.Options,this.Workspace,Name);
            var Context=new List<string>();
            if(this.Current is{}Doc){Context.Add("開いているファイル "+Doc.Path);}
            if(this.OpenScenePath is{}Scene){Context.Add("シーン "+Scene);}
            if(this.ActiveNodeId is{}Id){Context.Add("選択中のノード "+this.EntityTitle.Text+" · ID "+Id);}
            string Reply;
            if(Key!=null&&this.Current is{}OpenDocument){
                var Staged=Review.Options.Open();
                var Draft=Staged.Read(Name,OpenDocument.Path);
                string?Selection;
                if(string.Equals(this.OpenScenePath,Draft.Path,StringComparison.Ordinal)){
                    Selection=this.ActiveNodeId;
                }else{
                    Selection=null;
                }
                var Proposal=await BrowserStudioAi.ProposeFile(Key,Draft.Path,Draft.Text,Request,this.Lifetime.Token,Selection);
                Reply=Proposal.Message;
                if(Proposal.Replacement is{}Replacement&&Replacement!=Draft.Text){
                    Staged.Save(Name,Draft.Path,Replacement,Draft.Revision);
                }
            }else{
                Reply=await new CodexChat().Send(Review.Options,Name,string.Join("\n",Context.Append(Request)),this.Lifetime.Token,
                    new Progress<string>(Message=>this.Status.Text=Message),ReviewOnly:true);
            }
            this.History.Text+=$"あなた　{Request}\n\nAI　{Reply}\n\n";
            this.Prompt.Text="";
            var Changes=Review.Changes();
            if(Changes.Length==0){this.Status.Text="AI の応答を受信しました";return;}
            this.Reviewing=true;
            this.IsEnabled=true;
            try{
                var Selected=await this.ReviewChanges(Changes);
                if(Selected.Length==0){this.Status.Text="AI の変更を適用せずに終了しました";return;}
                this.ApplyReviewedAiChanges(Name,Review,Selected);
            }finally{this.Reviewing=false;this.IsEnabled=false;}
            this.Status.Text="承認した AI の変更を適用しました";
            this.Feedback("saved",this.StatusPanel);
        });
    }
    private void ApplyReviewedAiChanges(string Name,GameChangeReview Review,(Document Before,string After)[]Selected){
        Review.Apply(Selected);
        var Saved=Selected.Select(Change=>this.Workspace.Read(Name,Change.Before.Path)).ToArray();
        var Project=this.Workspace.GameDirectory(Name);
        if(Selected.Zip(Saved,(Change,File)=>Change.Before.Revision!="new"&&File.Text==Change.After).All(Matches=>Matches)){
            this.AiUndo[Project]=Saved.Zip(Selected,(After,Change)=>(After,Change.Before.Text)).ToArray();
        }else{
            this.AiUndo.Remove(Project);
        }
        this.UpdateAiUndo();
        this.RefreshAiDocuments(Name,Saved);
    }
    private void RefreshAiDocuments(string Name,Document[]Saved){
        var WasSwitching=this.Switching;
        this.Switching=true;
        try{
            this.LibraryFiles=this.Workspace.Inspect(Name).Files.ToArray();
            this.RefreshSceneParts((this.ScenePartsBox.SelectedItem as ComboBoxItem)?.Tag as string);
            this.ApplyFileFilter(this.Current?.Path);
            this.RefreshSavedDocuments(Saved);
        }finally{this.Switching=WasSwitching;}
    }
    private void OpenPreview(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        this.SavePending();
        if(this.Game==null){throw new InvalidOperationException("ゲームを開いてください。");}
        var Config=typeof(StudioPage).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyConfigurationAttribute),false)
            .Cast<System.Reflection.AssemblyConfigurationAttribute>().Single().Configuration;
        var Exe=Path.Combine(this.Options.Engine,"AIGameEngine.Editor","bin",Config,"net10.0-windows10.0.19041.0","AIGameEngine.Editor.exe");
        if(!File.Exists(Exe)){throw new FileNotFoundException("3D 編集用ホストをビルドしてください。dotnet build Editor/Editor.csproj",Exe);}
        var Info=new ProcessStartInfo(Exe){UseShellExecute=false};
        foreach(var Arg in new[]{"--engine",this.Options.Engine,"--games",this.Options.Games,"--game",this.Game}){Info.ArgumentList.Add(Arg);}
        var Scene=this.OpenScenePath??this.LibraryFiles.FirstOrDefault(IsScenePath);
        if(Scene==null){throw new InvalidOperationException("開けるシーンがありません。");}
        Info.ArgumentList.Add("--scene");Info.ArgumentList.Add(Scene);
        if(this.Options.Assets!=null){Info.ArgumentList.Add("--assets");Info.ArgumentList.Add(this.Options.Assets);}
        Process.Start(Info)?.Dispose();
    });
}
