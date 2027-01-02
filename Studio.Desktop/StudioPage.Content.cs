using System.Diagnostics;
using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using static AIGameEngine.Contracts.UiText;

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
                this.Status.Text=Item.Name+T(" は Studio の中では開けないので、エクスプローラーで示しました。"," cannot be opened in Studio, so it is shown in Explorer."," no se puede abrir en Studio; se muestra en el Explorador."," 无法在 Studio 中打开，已在资源管理器中显示。","은(는) Studio에서 열 수 없어 탐색기에 표시했습니다.");
                break;
        }
    }
    /// <summary>文書を、いつも使っているアプリで開く。実行できる種類は渡さない。</summary>
    private static void OpenDocument(string FullPath){
        if(Path.GetExtension(FullPath).ToLowerInvariant() is not (".md" or ".txt" or ".csv")){throw new InvalidOperationException(T("文書ではありません。","Not a document.","No es un documento.","不是文档。","문서가 아닙니다."));}
        if(!File.Exists(FullPath)){throw new FileNotFoundException(T("文書が見つかりません。","Document not found.","No se encuentra el documento.","找不到文档。","문서를 찾을 수 없습니다."),FullPath);}
        using var Opened=Process.Start(new ProcessStartInfo(FullPath){UseShellExecute=true});
    }
    private async void ShowPicture(string Name,string FullPath){
        try{
            using var Data=new Windows.Storage.Streams.InMemoryRandomAccessStream();
            await Data.AsStreamForWrite().WriteAsync(await File.ReadAllBytesAsync(FullPath,this.Lifetime.Token),this.Lifetime.Token);
            Data.Seek(0);
            var Picture=new BitmapImage();
            await Picture.SetSourceAsync(Data);
            await new UiDialog{Title=Name,XamlRoot=this.DialogRoot,Content=new Image{Source=Picture,MaxWidth=420,MaxHeight=280},CloseButtonText=T("閉じる","Close","Cerrar","关闭","닫기")}.ShowAsync();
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
        if(this.PendingWork() is {} Work){throw new InvalidOperationException(Work.What+T(" に保存していない変更があります。保存してから名前を変えてください。"," has unsaved changes. Save before renaming."," tiene cambios sin guardar. Guarda antes de renombrar."," 有未保存的更改。请保存后再重命名。","에 저장하지 않은 변경이 있습니다. 저장한 뒤 이름을 바꾸세요."));}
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
        var Renamed=Path.GetFileName(Done.Path);
        var Report=T($"名前を {Renamed} に変えました",$"Renamed to {Renamed}",$"Renombrado a {Renamed}",$"已重命名为 {Renamed}",$"이름을 {Renamed}(으)로 바꿨습니다");
        if(Done.Moved.Length>1){Report+=T("。一緒に使うファイルも変えました: ",". Companion files also renamed: ",". También se renombraron los archivos asociados: ","。配套文件也已改名：",". 함께 쓰는 파일도 바꿨습니다: ")+string.Join(T("、",", ",", ","、",", "),Done.Moved.Skip(1).Select(static Pair=>Path.GetFileName(Pair.To)));}
        if(Done.Updated.Length>0){Report+=T($"。参照を {Done.Updated.Length} ファイル直しました",$". Updated references in {Done.Updated.Length} files",$". Referencias corregidas en {Done.Updated.Length} archivos",$"。已修正 {Done.Updated.Length} 个文件中的引用",$". {Done.Updated.Length}개 파일의 참조를 고쳤습니다");}
        if(Done.Mentions.Length>0){Report+=T("。古い名前が残っています（確かめてください）: ",". The old name remains (please check): ",". Queda el nombre antiguo (revísalo): ","。仍残留旧名称（请确认）：",". 이전 이름이 남아 있습니다(확인하세요): ")+string.Join(T("、",", ",", ","、",", "),Done.Mentions.Take(3));}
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
            if(CanPlace(Found.Asset)){yield return ("pin",T("原点に配置","Place at origin","Colocar en el origen","放置到原点","원점에 배치"),()=>this.PlaceSelectedAsset(this.AssetPlaceButton,new RoutedEventArgs()));}
            yield return ("reload",T("元ファイルから再取り込み","Reimport from source","Reimportar del original","从源文件重新导入","원본에서 다시 가져오기"),()=>this.ReimportAssetSource(this.AssetReloadButton,new RoutedEventArgs()));
            yield break;
        }
        if(this.ContentSources.FirstOrDefault(Source=>Item.Path==ContentLibrary.Imported+"/"+Source.Id) is {} Whole){
            yield return ("reload",T("元ファイルから再取り込み","Reimport from source","Reimportar del original","从源文件重新导入","원본에서 다시 가져오기"),()=>{
                this.SelectImportedAsset(Whole,null);
                this.ReimportAssetSource(this.AssetReloadButton,new RoutedEventArgs());
            });
            yield break;
        }
        var Relative=Item.Path==ContentLibrary.Game?"":ContentLibrary.FileOf(Item.Path);
        if(Relative==null){yield break;}
        yield return ("folder",T("エクスプローラーで開く","Show in Explorer","Abrir en el Explorador","在资源管理器中打开","탐색기에서 열기"),()=>this.RevealFile(Relative));
        if(Path.GetDirectoryName(Relative) is {Length:>0} Up){yield return ("top",T("親フォルダを開く","Open parent folder","Abrir carpeta superior","打开上级文件夹","상위 폴더 열기"),()=>this.RevealFile(Up));}
        yield return ("copy",T("場所をコピー","Copy path","Copiar ruta","复制路径","경로 복사"),()=>{
            var Data=new DataPackage();
            Data.SetText(Relative);
            Clipboard.SetContent(Data);
            this.Status.Text=Relative+T(" をコピーしました。"," copied."," copiado."," 已复制。","을(를) 복사했습니다.");
        });
    }
    private void RevealFile(string? Relative)=>this.Command(this.ContentDock,()=>{
        if(this.Game is not {} Name){throw new InvalidOperationException(T("ゲームを開いてください。","Open a game.","Abre un juego.","请打开游戏。","게임을 여세요."));}
        this.RevealInFileManager(FileReveal.ResolveTargetPath(this.Workspace.GameDirectory(Name),Relative));
    });
    private void ShowContentAdd(FrameworkElement Anchor){
        var Panel=new StackPanel{Spacing=UiScale.Gap,MinWidth=UiScale.Size(200)};
        var Popup=Ui.Flyout(Panel);
        Add("level",T("レベル","Level","Nivel","关卡","레벨"),()=>this.CreateScene(Anchor,new RoutedEventArgs()));
        Add("cs",T("C# の部品","C# component","Componente C#","C# 组件","C# 컴포넌트"),()=>this.AskCodeFile(Anchor));
        Add("import",T("アセットを取り込む…","Import assets…","Importar recursos…","导入资源…","에셋 가져오기…"),this.ImportAssets);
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
        if(this.Game is not {} Game){throw new InvalidOperationException(T("ゲームを開いてください。","Open a game.","Abre un juego.","请打开游戏。","게임을 여세요."));}
        var Name=new TextBox{PlaceholderText=T("部品の名前","Component name","Nombre del componente","组件名称","컴포넌트 이름"),Width=UiScale.Size(260)};
        AutomationProperties.SetName(Name,T("部品の名前","Component name","Nombre del componente","组件名称","컴포넌트 이름"));
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        var Popup=Ui.Flyout(Panel);
        var Folder=this.Browser.GameFolder;
        if(Folder.Length==0||Folder.Split('/')[0] is "Assets" or "Scenes" or "企画"){Folder="Gameplay";}
        Panel.Children.Add(Ui.Line("cs",T("新しい C# の部品","New C# component","Nuevo componente C#","新建 C# 组件","새 C# 컴포넌트"),Folder));
        Panel.Children.Add(Name);
        Panel.Children.Add(Ui.PrimaryButton("plus",T("部品を作る","Create component","Crear componente","创建组件","컴포넌트 만들기"),()=>this.Command(Anchor,()=>{
            var Type=Name.Text.Trim();
            if(!System.Text.RegularExpressions.Regex.IsMatch(Type,@"^[\p{L}_][\p{L}\p{Nd}_]*$")){throw new InvalidDataException(T("名前は文字で始め、文字・数字・下線だけにしてください。","The name must start with a letter and contain only letters, digits and underscores.","El nombre debe empezar por letra y tener solo letras, números y guiones bajos.","名称须以文字开头，且只能包含文字、数字和下划线。","이름은 문자로 시작하고 문자, 숫자, 밑줄만 사용하세요."));}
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
            if(this.Game==null){throw new InvalidOperationException(T("先にゲームを開いてください。","Open a game first.","Abre primero un juego.","请先打开游戏。","먼저 게임을 여세요."));}
            string[] Paths;
            if(OperatingSystem.IsWindows()){
                Paths=await FileChooser.Pick(this.HostWindow,T("取り込むアセット","Assets to import","Recursos a importar","要导入的资源","가져올 에셋"),"*.blend;*.fbx;*.glb;*.gltf");
            }else{
                var Box=new TextBox{Header=T("取り込むファイルのパス（.blend / .fbx / .glb / .gltf）","Path of the file to import (.blend / .fbx / .glb / .gltf)","Ruta del archivo a importar (.blend / .fbx / .glb / .gltf)","要导入的文件路径（.blend / .fbx / .glb / .gltf）","가져올 파일 경로(.blend / .fbx / .glb / .gltf)")};
                var Dialog=new UiDialog{XamlRoot=this.DialogRoot,Title=T("アセットを取り込む","Import asset","Importar recurso","导入资源","에셋 가져오기"),Content=Box,PrimaryButtonText=T("取り込む","Import","Importar","导入","가져오기"),CloseButtonText=T("戻る","Back","Volver","返回","돌아가기")};
                if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
                Paths=[Box.Text.Trim().Trim('"')];
            }
            foreach(var Item in Paths){
                if(!File.Exists(Item)||!IsImportableAssetPath(Item)){throw new InvalidDataException(T("対応形式（.blend / .fbx / .glb / .gltf）のファイルを選んでください。","Choose a supported file (.blend / .fbx / .glb / .gltf).","Elige un archivo compatible (.blend / .fbx / .glb / .gltf).","请选择支持格式（.blend / .fbx / .glb / .gltf）的文件。","지원 형식(.blend / .fbx / .glb / .gltf) 파일을 선택하세요."));}
                await this.ImportAssetPath(Item);
            }
        }catch(Exception Error)when(!AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }
}
