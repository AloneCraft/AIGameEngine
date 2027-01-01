using System.Diagnostics;
using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;

namespace AIGameEngine.Studio;

/// <summary>コンテンツブラウザと、ゲームのファイル・取り込んだアセットをつなぐ。</summary>
public sealed partial class StudioPage{
    private Dictionary<string,(AssetSource Source,ImportedAsset Asset)> ContentAssets=new(StringComparer.Ordinal);
    private string[] ContentFiles=[];
    private AssetSource[] ContentSources=[];
    private string? ContentGame;
    private int ContentVersion;
    /// <summary>ゲームを開いた後、いまのファイルのフォルダーを一度見せた。その後は、見ている場所を勝手に変えない。</summary>
    private bool ContentPlaced;
    internal Action<string> RevealInFileManager=FileReveal.Reveal;

    private void InitializeContent(){
        this.Browser.AddWanted=this.ShowContentAdd;
        this.Browser.ImportWanted=this.ImportAssets;
        this.Browser.SaveWanted=()=>this.Command(this.Browser,()=>{
            this.Save();
            if(this.LookPane.HasUnsaved){this.LookPane.SaveAll();}
        });
        this.Browser.OpenWanted=Item=>this.Command(this.Browser,()=>this.OpenContent(Item));
        this.Browser.Picked=this.ShowAssetSide;
        this.Browser.MenuWanted=this.ContentMenu;
        this.Browser.DragWanted=this.DragContent;
        this.Browser.DragEnded=()=>this.DraggedAsset=null;
        this.Browser.PictureWanted=this.OpenPicture;
        this.Browser.Failed=this.ShowError;
        this.Browser.CanRename=Item=>this.RenamableFile(Item)!=null;
        this.Browser.RenameWanted=(Item,Name)=>this.Command(this.Browser,()=>this.RenameContent(Item,Name));
    }

    /// <summary>ファイルと素材を集め直す。数が多いゲームでも画面を止めないように、裏で集める。窓が隠れている間は、出たときに集める。</summary>
    private async void RefreshContent(){
        if(this.ContentGame!=this.Game){
            this.ContentGame=this.Game;
            (this.ContentFiles,this.ContentSources)=([],[]);
            this.ContentPlaced=false;
            this.Browser.OpenGame(this.Game);
        }
        var Version=++this.ContentVersion;
        if(this.Game is not {} Game||!this.PaneShown(ContentPane)){return;}
        var Token=this.Lifetime.Token;
        try{
            var (Files,Sources)=await Task.Run(()=>(this.Workspace.ContentFiles(Game,Token),this.Workspace.ImportedAssets(Game)),Token);
            if(Version!=this.ContentVersion){return;}
            (this.ContentFiles,this.ContentSources)=(Files,Sources);
            this.ShowContent();
        }catch(OperationCanceledException)when(Token.IsCancellationRequested){
        }catch(Exception Error)when(!AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }
    /// <summary>集めた物を画面に出す。元ファイルの状態が変わったときも、ここだけを呼ぶ。</summary>
    private void ShowContent(){
        if(this.ContentGame!=this.Game||this.ContentFiles.Length==0){return;}
        var Assets=new Dictionary<string,(AssetSource,ImportedAsset)>(StringComparer.Ordinal);
        var Sources=this.ContentSources.Select(Source=>(Source.Id,this.SourceHeader(Source.Path),Source.Children.Select(Asset=>{
            var Id=Asset.Id.Replace('/','_');
            Assets[$"{ContentLibrary.Imported}/{Source.Id}/{Id}"]=(Source,Asset);
            return new ContentItem(Id,Asset.Name,TypeOf(Asset));
        }).ToArray())).ToArray();
        this.ContentAssets=Assets;
        this.Browser.ShowLibrary(new(this.ContentFiles,Sources));
        if(!this.ContentPlaced&&this.Current is {} Doc){
            this.ContentPlaced=true;
            this.Browser.Follow(ContentLibrary.PathOf(Doc.Path));
        }
        this.ShowAssetSide(this.Browser.Selected);
    }
    private static ContentType TypeOf(ImportedAsset Asset)=>Asset.Kind switch{
        "アニメーション"=>ContentType.Animation,
        "マテリアル"=>ContentType.Material,
        "画像" or "テクスチャ"=>ContentType.Texture,
        _=>ContentType.Mesh,
    };
    /// <summary>取り込んだ素材か、その元ファイルのフォルダーを見ている間だけ、右側に詳細を出す。</summary>
    private void ShowAssetSide(ContentItem? Item){
        if(Item!=null&&this.ContentAssets.TryGetValue(Item.Path,out var Found)){
            this.SelectImportedAsset(Found.Source,Found.Asset);
            return;
        }
        var Place=this.Browser.Place;
        if(Item is {IsFolder:true}){Place=Item.Path;}
        this.SelectImportedAsset(this.ContentSources.FirstOrDefault(Source=>Place==ContentLibrary.Imported+"/"+Source.Id),null);
    }

    // ---- 開く ----

    private void OpenContent(ContentItem Item){
        if(this.ContentAssets.TryGetValue(Item.Path,out var Found)){
            this.SelectImportedAsset(Found.Source,Found.Asset);
            this.PreviewSelectedAsset(this.AssetPreviewButton,new RoutedEventArgs());
            return;
        }
        if(this.Game is not {} Game||ContentLibrary.FileOf(Item.Path) is not {} Relative){return;}
        if(this.LibraryFiles.Contains(Relative,StringComparer.OrdinalIgnoreCase)){
            this.OpenFile(Relative);
            return;
        }
        var Full=FileReveal.ResolveTargetPath(this.Workspace.GameDirectory(Game),Relative);
        switch(Path.GetExtension(Relative).ToLowerInvariant()){
            case ".cgeui":
                this.ShowLook(this.LookTab,new RoutedEventArgs());
                break;
            case ".png" or ".jpg" or ".jpeg" or ".bmp":
                this.ShowPicture(Item.Name,Full);
                break;
            case ".md" or ".txt" or ".csv":
                OpenDocument(Full);
                break;
            default:
                this.RevealFile(Relative);
                this.Status.Text=Item.Name+" は Studio の中では開けないので、エクスプローラーで示しました。";
                break;
        }
    }
    /// <summary>文書を、いつも使っているアプリで開く。実行できる種類は渡さない。</summary>
    private static void OpenDocument(string FullPath){
        if(Path.GetExtension(FullPath).ToLowerInvariant() is not (".md" or ".txt" or ".csv")){throw new InvalidOperationException("文書ではありません。");}
        if(!File.Exists(FullPath)){throw new FileNotFoundException("文書が見つかりません。",FullPath);}
        using var Opened=Process.Start(new ProcessStartInfo(FullPath){UseShellExecute=true});
    }
    private async void ShowPicture(string Name,string FullPath){
        try{
            using var Data=new Windows.Storage.Streams.InMemoryRandomAccessStream();
            await Data.AsStreamForWrite().WriteAsync(await File.ReadAllBytesAsync(FullPath,this.Lifetime.Token),this.Lifetime.Token);
            Data.Seek(0);
            var Picture=new BitmapImage();
            await Picture.SetSourceAsync(Data);
            await new UiDialog{Title=Name,XamlRoot=this.DialogRoot,Content=new Image{Source=Picture,MaxWidth=420,MaxHeight=280},CloseButtonText="閉じる"}.ShowAsync();
        }catch(Exception Error)when(!AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }
    private Stream? OpenPicture(ContentItem Item){
        if(this.ContentGame is not {} Game){return null;}
        if(this.ContentAssets.TryGetValue(Item.Path,out var Found)){
            return Found.Asset.PreviewImage==null?null:this.Workspace.OpenImportedImage(Game,Found.Source,Found.Asset);
        }
        if(ContentLibrary.FileOf(Item.Path) is not {} Relative||Path.GetExtension(Relative).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".bmp")){return null;}
        return File.OpenRead(FileReveal.ResolveTargetPath(this.Workspace.GameDirectory(Game),Relative));
    }
    private bool DragContent(ContentItem Item,DataPackage Data){
        if(!this.ContentAssets.TryGetValue(Item.Path,out var Found)||!CanPlace(Found.Asset)){return false;}
        this.SelectImportedAsset(Found.Source,Found.Asset);
        this.DraggedAsset=Found.Source.Id+"/"+Found.Asset.Id;
        Data.SetData(DragAssetFormat,this.DraggedAsset);
        Data.RequestedOperation=DataPackageOperation.Copy;
        return true;
    }

    // ---- 名前の変更 ----

    /// <summary>名前を変えられるのは、ゲームのフォルダーにあるファイルだけ。取り込んだ素材とフォルダーは除く。</summary>
    private string? RenamableFile(ContentItem Item){
        if(this.Game==null||Item.IsFolder||this.ContentAssets.ContainsKey(Item.Path)||ContentLibrary.FileOf(Item.Path) is not {} Relative){return null;}
        return GameWorkspace.CanRenameFile(Relative)?Relative:null;
    }
    private void RenameContent(ContentItem Item,string NewName){
        if(this.Game is not {} Game||this.RenamableFile(Item) is not {} Relative){return;}
        if(this.PendingWork() is {} Work){throw new InvalidOperationException(Work.What+" に保存していない変更があります。保存してから名前を変えてください。");}
        // 開いているファイルも書き換わることがあるので、先に保存して、終わったら読み直す。
        this.SavePending();
        var Done=this.Workspace.RenameFile(Game,Relative,NewName);
        this.LibraryFiles=this.Workspace.Inspect(Game).Files.ToArray();
        if(this.Current is {} Open){
            var Now=NameNow(Open.Path);
            if(Now!=Open.Path||Done.Updated.Contains(Open.Path,StringComparer.OrdinalIgnoreCase)){this.Display(this.Workspace.Read(Game,Now));}
        }
        this.ContentFiles=this.ContentFiles.Select(NameNow).ToArray();
        this.ShowContent();
        this.Browser.Follow(ContentLibrary.PathOf(Done.Path));
        this.RefreshContent();
        var Report="名前を "+Path.GetFileName(Done.Path)+" に変えました";
        if(Done.Moved.Length>1){Report+="。一緒に使うファイルも変えました: "+string.Join("、",Done.Moved.Skip(1).Select(static Pair=>Path.GetFileName(Pair.To)));}
        if(Done.Updated.Length>0){Report+=$"。参照を {Done.Updated.Length} ファイル直しました";}
        if(Done.Mentions.Length>0){Report+="。古い名前が残っています（確かめてください）: "+string.Join("、",Done.Mentions.Take(3));}
        this.Status.Text=Report;
        string NameNow(string File){
            foreach(var (From,To) in Done.Moved){
                if(string.Equals(From,File,StringComparison.OrdinalIgnoreCase)){return To;}
            }
            return File;
        }
    }

    // ---- メニュー ----

    private IEnumerable<(string Icon,string Label,Action Run)> ContentMenu(ContentItem? Item){
        if(Item==null){yield break;}
        if(this.ContentAssets.TryGetValue(Item.Path,out var Found)){
            if(CanPlace(Found.Asset)){yield return ("pin","原点に配置",()=>this.PlaceSelectedAsset(this.AssetPlaceButton,new RoutedEventArgs()));}
            yield return ("reload","元ファイルから再取り込み",()=>this.ReimportAssetSource(this.AssetReloadButton,new RoutedEventArgs()));
            yield break;
        }
        if(this.ContentSources.FirstOrDefault(Source=>Item.Path==ContentLibrary.Imported+"/"+Source.Id) is {} Whole){
            yield return ("reload","元ファイルから再取り込み",()=>{
                this.SelectImportedAsset(Whole,null);
                this.ReimportAssetSource(this.AssetReloadButton,new RoutedEventArgs());
            });
            yield break;
        }
        var Relative=Item.Path==ContentLibrary.Game?"":ContentLibrary.FileOf(Item.Path);
        if(Relative==null){yield break;}
        yield return ("folder","エクスプローラーで開く",()=>this.RevealFile(Relative));
        if(Path.GetDirectoryName(Relative) is {Length:>0} Up){yield return ("top","親フォルダを開く",()=>this.RevealFile(Up));}
        yield return ("copy","場所をコピー",()=>{
            var Data=new DataPackage();
            Data.SetText(Relative);
            Clipboard.SetContent(Data);
            this.Status.Text=Relative+" をコピーしました。";
        });
    }
    private void RevealFile(string? Relative)=>this.Command(this.ContentDock,()=>{
        if(this.Game is not {} Name){throw new InvalidOperationException("ゲームを開いてください。");}
        this.RevealInFileManager(FileReveal.ResolveTargetPath(this.Workspace.GameDirectory(Name),Relative));
    });
    private void ShowContentAdd(FrameworkElement Anchor){
        var Panel=new StackPanel{Spacing=UiScale.Gap,MinWidth=UiScale.Size(200)};
        var Popup=Ui.Flyout(Panel);
        Add("level","レベル",()=>this.CreateScene(Anchor,new RoutedEventArgs()));
        Add("cs","C# の部品",()=>this.AskCodeFile(Anchor));
        Add("import","アセットを取り込む…",this.ImportAssets);
        Popup.ShowAt(Anchor);
        void Add(string Icon,string Label,Action Run){
            var Item=Ui.Button(Icon,Label,()=>{
                Popup.Hide();
                Run();
            });
            Item.Style=Ui.Style("UiMenuItem");
            Item.HorizontalAlignment=HorizontalAlignment.Stretch;
            Panel.Children.Add(Item);
        }
    }
    /// <summary>空の部品を書いた C# のファイルを足す。見ているフォルダーに置けなければ、Gameplay に置く。</summary>
    private void AskCodeFile(FrameworkElement Anchor)=>this.Command(Anchor,()=>{
        if(this.Game is not {} Game){throw new InvalidOperationException("ゲームを開いてください。");}
        var Name=new TextBox{PlaceholderText="部品の名前",Width=UiScale.Size(260)};
        AutomationProperties.SetName(Name,"部品の名前");
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        var Popup=Ui.Flyout(Panel);
        var Folder=this.Browser.GameFolder;
        if(Folder.Length==0||Folder.Split('/')[0] is "Assets" or "Scenes" or "企画"){Folder="Gameplay";}
        Panel.Children.Add(Ui.Line("cs","新しい C# の部品",Folder));
        Panel.Children.Add(Name);
        Panel.Children.Add(Ui.PrimaryButton("plus","部品を作る",()=>this.Command(Anchor,()=>{
            var Type=Name.Text.Trim();
            if(!System.Text.RegularExpressions.Regex.IsMatch(Type,@"^[\p{L}_][\p{L}\p{Nd}_]*$")){throw new InvalidDataException("名前は文字で始め、文字・数字・下線だけにしてください。");}
            this.SavePending();
            var Relative=Folder+"/"+Type+".cs";
            this.Workspace.Save(Game,Relative,$"namespace {this.SceneNamespace(Game)};\n\npublic struct {Type}{{\n}}\n","new");
            this.LibraryFiles=this.Workspace.Inspect(Game).Files.ToArray();
            Popup.Hide();
            this.RefreshContent();
            this.OpenFile(Relative);
        })));
        Popup.ShowAt(Anchor);
    });

    // ---- 取り込み ----

    private void ImportAssets(object Sender,RoutedEventArgs Args)=>this.ImportAssets();
    private async void ImportAssets(){
        try{
            this.CloseMenus();
            if(this.Game==null){throw new InvalidOperationException("先にゲームを開いてください。");}
            string[] Paths;
            if(OperatingSystem.IsWindows()){
                Paths=await FileChooser.Pick(this.HostWindow,"取り込むアセット","*.blend;*.fbx;*.glb;*.gltf");
            }else{
                var Box=new TextBox{Header="取り込むファイルのパス（.blend / .fbx / .glb / .gltf）"};
                var Dialog=new UiDialog{XamlRoot=this.DialogRoot,Title="アセットを取り込む",Content=Box,PrimaryButtonText="取り込む",CloseButtonText="戻る"};
                if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
                Paths=[Box.Text.Trim().Trim('"')];
            }
            foreach(var Item in Paths){
                if(!File.Exists(Item)||!IsImportableAssetPath(Item)){throw new InvalidDataException("対応形式（.blend / .fbx / .glb / .gltf）のファイルを選んでください。");}
                await this.ImportAssetPath(Item);
            }
        }catch(Exception Error)when(!AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }
}
