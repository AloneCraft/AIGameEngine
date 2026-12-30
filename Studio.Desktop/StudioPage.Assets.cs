using System.Diagnostics;
using System.Numerics;
using AIGameEngine.Authoring;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private const string DragAssetFormat="application/x-aigameengine-asset";
    private ImportedAsset? SelectedAsset;
    private AssetSource? SelectedAssetSource;
    private string? DraggedAsset;
    private readonly SemaphoreSlim ImportGate=new(1,1);
    private AssetSourceWatcher? SourceWatcher;
    private readonly Dictionary<string,string> SourceStates=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,Expander> SourceHeaders=new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> UnwatchedSources=new(StringComparer.OrdinalIgnoreCase);
    private (AssetSource Source,ImportedAsset Asset)? SelectedEntityBlenderObject;
    private static bool CanPlace(ImportedAsset Asset)=>Asset.AssetPath!=null||Asset.Box!=null;

    /// <summary>
    /// 開いているゲームの元ファイルを監視対象にする。<paramref name="CheckStale"/> なら、Studio を閉じていた間に
    /// 保存された元ファイルも再取り込みする。
    /// </summary>
    private void WatchAssetSources(bool CheckStale){
        this.SourceWatcher??=new AssetSourceWatcher(this.ReimportChangedSource,this.ReportSourceFailure,TimeSpan.FromMilliseconds(600));
        AssetSource[] Sources=[];
        if(this.Game is {} Game){Sources=this.Workspace.ImportedAssets(Game);}
        this.UnwatchedSources=this.SourceWatcher.Watch(Sources.Select(Source=>Source.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if(!CheckStale||this.Game is not {} Current){return;}
        this.SourceStates.Clear();
        this.PendingReferences.Clear();
        this.KeptReferences.Clear();
        this.CheckImportedReferences(Current,Sources,null);
        foreach(var Source in Sources.Where(Source=>this.Workspace.IsSourceNewerThanImport(Current,Source))){
            this.SetSourceState(Source.Path,"元ファイルが新しい");
            this.SourceWatcher.Request(Source.Path);
        }
    }

    private Task ReimportChangedSource(string PathName,CancellationToken Token){
        var Done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var Queued=this.DispatcherQueue.TryEnqueue(async ()=>{
            try{
                await this.ImportAssetPath(PathName);
                Done.SetResult();
            }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
                Done.SetException(Error);
            }
        });
        if(!Queued){Done.SetCanceled(Token);}
        return Done.Task;
    }

    private void ReportSourceFailure(string PathName,Exception Error){
        this.DispatcherQueue.TryEnqueue(()=>this.ShowError(new IOException(
            Path.GetFileName(PathName)+" を自動で反映できませんでした。前回の取り込み結果を使っています。"+Environment.NewLine+Error.Message,Error)));
    }

    private void SetSourceState(string PathName,string State){
        this.SourceStates[PathName]=State;
        if(this.SourceHeaders.TryGetValue(PathName,out var Header)){Header.Header=this.SourceHeader(PathName);}
    }

    private string SourceHeader(string PathName){
        var Header=Path.GetFileName(PathName);
        if(this.SourceStates.TryGetValue(PathName,out var State)){Header+=" · "+State;}
        if(this.UnwatchedSources.Contains(PathName)){Header+=" · 自動反映なし";}
        return Header;
    }

    private void ToggleAssetLibrary(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.AssetLibrary==null){return;}
        var Show=this.AssetLibraryToggle.IsChecked==true;
        this.AssetLibrary.Visibility=Show?Visibility.Visible:Visibility.Collapsed;
        if(Show){
            if(this.LogTab!=null){this.LogTab.IsChecked=false;}
            this.RefreshAssetLibrary();
        }
    });
    private void CloseAssetLibrary(object Sender,RoutedEventArgs Args){
        if(this.AssetLibraryToggle!=null){this.AssetLibraryToggle.IsChecked=false;}
    }

    private void RefreshAssetLibrary(){
        var SelectedId=this.SelectedAsset?.Id;
        var SourceId=this.SelectedAssetSource?.Id;
        this.AssetTree.Children.Clear();
        this.SourceHeaders.Clear();
        this.SelectedAsset=null;
        this.SelectedAssetSource=null;
        this.AssetPreviewButton.IsEnabled=false;
        this.AssetPlaceButton.IsEnabled=false;
        this.AssetApplyButton.Visibility=Visibility.Collapsed;
        this.AssetDimensionsButton.Visibility=Visibility.Collapsed;
        this.AssetBlenderButton.Visibility=Visibility.Collapsed;
        this.AssetDetail.Text="";
        this.AssetActions.Visibility=Visibility.Collapsed;
        if(this.Game is not {} Game){return;}
        var Sources=this.Workspace.ImportedAssets(Game);
        if(Sources.Length==0){
            this.AssetTree.Children.Add(new TextBlock{Text="取り込んだアセットはありません。.blend / .fbx / .glb / .gltf をここへドロップすると取り込めます。",Foreground=Ui.Brush("UiSub"),Margin=new Thickness(8,6,8,6),TextWrapping=TextWrapping.Wrap});
            return;
        }
        foreach(var Source in Sources){
            var Items=new StackPanel{Spacing=UiScale.Gap};
            var Reload=Ui.Button("reload","元ファイルから再取り込み");
            Reload.Tag=Source.Path;
            Reload.HorizontalAlignment=HorizontalAlignment.Stretch;
            Reload.Click+=this.ReimportAssetSource;
            Items.Children.Add(Reload);
            var Objects=new StackPanel{Spacing=UiScale.Gap};
            foreach(var Asset in Source.Children){
                var Label=Asset.BlenderObject is {} Object?Asset.Name+" · "+Object.Type:Asset.Kind+" · "+Asset.Name;
                var Row=Ui.Button(AssetIcon(Asset),Label);
                Row.CanDrag=CanPlace(Asset);
                Row.HorizontalAlignment=HorizontalAlignment.Stretch;
                Row.Click+=(_,_)=>this.SelectImportedAsset(Source,Asset);
                Row.DragStarting+=(_,Args)=>{
                    if(!CanPlace(Asset)){Args.Cancel=true;return;}
                    if(this.SelectedAsset?.Id!=Asset.Id||this.SelectedAssetSource?.Id!=Source.Id){this.SelectImportedAsset(Source,Asset);}
                    this.DraggedAsset=Source.Id+"/"+Asset.Id;
                    Args.Data.SetData(DragAssetFormat,this.DraggedAsset);
                    Args.Data.RequestedOperation=DataPackageOperation.Copy;
                };
                Row.DropCompleted+=(_,_)=>this.DraggedAsset=null;
                (Asset.BlenderObject==null?Items:Objects).Children.Add(Row);
                if(Source.Id==SourceId&&Asset.Id==SelectedId){this.SelectImportedAsset(Source,Asset);}
            }
            if(Objects.Children.Count>0){
                Items.Children.Insert(1,new Expander{Header=$"オブジェクト ({Objects.Children.Count})",
                    Content=Objects,IsExpanded=true,HeaderTemplate=(DataTemplate)this.Theme["UiObjectHeader"]});
            }
            if(this.ReferenceReview(Source) is {} Review){Items.Children.Insert(1,Review);}
            var Header=new Expander{Header=this.SourceHeader(Source.Path),Content=Items,
                IsExpanded=true,HeaderTemplate=(DataTemplate)this.Theme["UiSourceHeader"]};
            this.SourceHeaders[Source.Path]=Header;
            this.AssetTree.Children.Add(Header);
        }
        this.ApplyAssetFilter();
    }

    private void FilterAssets(object Sender,TextChangedEventArgs Args)=>this.ApplyAssetFilter();
    /// <summary>名前か元ファイルが検索に合うものだけを出す。</summary>
    private void ApplyAssetFilter(){
        var Words=this.AssetSearch.Text.Split([' ','　'],StringSplitOptions.RemoveEmptyEntries);
        bool Match(string Text)=>Words.All(Word=>Text.Contains(Word,StringComparison.OrdinalIgnoreCase));
        foreach(var Source in this.AssetTree.Children.OfType<Expander>()){
            var Whole=Match((string)Source.Header);
            var Found=Whole;
            foreach(var Item in ((StackPanel)Source.Content).Children){
                if(Item is Button Row&&Row.Tag==null){Found|=Show(Row,Whole);}
                if(Item is Expander{Content:StackPanel Objects} Group){
                    var Any=Whole;
                    foreach(var Child in Objects.Children.OfType<Button>()){Any|=Show(Child,Whole);}
                    Group.Visibility=Any?Visibility.Visible:Visibility.Collapsed;
                    Found|=Any;
                }
            }
            Source.Visibility=Found?Visibility.Visible:Visibility.Collapsed;
        }
        bool Show(Button Row,bool Whole){
            var Shown=Whole||Match(Ui.GetLabel(Row)??"");
            Row.Visibility=Shown?Visibility.Visible:Visibility.Collapsed;
            return Shown;
        }
    }

    private void SelectImportedAsset(AssetSource Source,ImportedAsset Asset){
        this.SelectedAsset=Asset;
        this.SelectedAssetSource=Source;
        this.AssetActions.Visibility=Visibility.Visible;
        this.AssetDetail.Text=$"{Asset.Kind} · {Asset.Name}\n{Source.Path}\nID: {Source.Id}/{Asset.Id}\n{Asset.Detail}";
        this.AssetPreviewButton.IsEnabled=CanPlace(Asset)||Asset.PreviewImage!=null;
        this.AssetPlaceButton.IsEnabled=CanPlace(Asset);
        foreach(var Action in new[]{this.AssetPreviewButton,this.AssetPlaceButton}){
            Action.Visibility=Action.IsEnabled?Visibility.Visible:Visibility.Collapsed;
        }
        this.AssetDimensionsButton.Visibility=Asset.Box!=null?Visibility.Visible:Visibility.Collapsed;
        this.AssetBlenderButton.Visibility=Asset.BlenderObject!=null?Visibility.Visible:Visibility.Collapsed;
        this.AssetBlenderButton.IsEnabled=Asset.BlenderObject is {Editable:true};
        Ui.SetLabel(this.AssetApplyButton,Asset.Kind=="アニメーション"?"選択 Entity の待機に設定":"選択 Entity に適用");
        this.AssetApplyButton.Visibility=Asset.Kind is "アニメーション" or "マテリアル"?Visibility.Visible:Visibility.Collapsed;
    }

    private static string AssetIcon(ImportedAsset Asset){
        if(Asset.BlenderObject!=null){return "cube";}
        return Asset.Kind switch{
            "アニメーション"=>"film",
            "マテリアル"=>"material",
            "画像" or "テクスチャ"=>"panel",
            _=>"mesh",
        };
    }

    /// <summary>
    /// 元の .blend を開いて対象を選択する。Blender の終了は待たず、保存は <see cref="SourceWatcher"/> が反映する。
    /// </summary>
    private void EditBlenderObject(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.Game is not {} Game||this.SelectedAssetSource is not {} Source||
            this.SelectedAsset is not {BlenderObject:{Editable:true}} Asset){return;}
        var Blender=this.Workspace.OpenBlenderObject(Game,Source,Asset);
        this.Status.Text=Asset.Name+" を Blender で開きました。保存すると Studio に反映します。";
        this.ObserveBlender(Blender,Source.Path,Asset.Name);
    });

    private async void ObserveBlender(Process Blender,string PathName,string Name){
        try{
            using(Blender){
                await Blender.WaitForExitAsync(this.Lifetime.Token);
                if(Blender.ExitCode!=0){
                    throw new IOException($"{Name} を開いた Blender がエラーで終了しました ({Blender.ExitCode})。元ファイルを再確認してください。");
                }
            }
            // ファイルの通知を受け取れない場所でも、終了時に内容が変わっていれば反映する。
            this.SourceWatcher?.Notify(PathName);
        }catch(OperationCanceledException)when(this.Lifetime.IsCancellationRequested){
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.ShowError(Error);
        }
    }

    private void InspectEntityBlenderObject(string? PathName){
        this.SelectedEntityBlenderObject=null;
        if(this.Game is {} Game&&PathName?.StartsWith("Assets/Imported/",StringComparison.Ordinal)==true){
            foreach(var Source in this.Workspace.ImportedAssets(Game)){
                var Asset=Source.Children.FirstOrDefault(Item=>Item.AssetPath==PathName&&Item.BlenderObject is {Editable:true});
                if(Asset==null){continue;}
                this.SelectedEntityBlenderObject=(Source,Asset);
                break;
            }
        }
        this.EntityBlenderButton.Visibility=this.SelectedEntityBlenderObject!=null?Visibility.Visible:Visibility.Collapsed;
        this.EntityBlenderButton.IsEnabled=this.SelectedEntityBlenderObject!=null;
    }

    private void EditEntityBlenderObject(object Sender,RoutedEventArgs Args){
        if(this.SelectedEntityBlenderObject is not {} Object){return;}
        this.SelectImportedAsset(Object.Source,Object.Asset);
        this.EditBlenderObject(Sender,Args);
    }

    private async void EditAssetDimensions(object Sender,RoutedEventArgs Args){
        try{
            if(this.SelectedAsset is not {Box:{} Box} Asset||this.SelectedAssetSource is not {} Source){return;}
            TextBox Field(string Axis,decimal Value)=>new(){Header=Axis,Text=Value.ToString(System.Globalization.CultureInfo.CurrentCulture)};
            var R=Field("R · 幅",Box.R);var U=Field("U · 高さ",Box.U);var F=Field("F · 奥行",Box.F);
            var Fields=new StackPanel{Spacing=UiScale.Gap};
            foreach(var FieldBox in new[]{R,U,F}){Fields.Children.Add(FieldBox);}
            var Dialog=new UiDialog{Title="生成するボックスの寸法",Content=Fields,XamlRoot=this.XamlRoot,
                PrimaryButtonText="反映",CloseButtonText="戻る"};
            if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
            if(!decimal.TryParse(R.Text,out var RV)||!decimal.TryParse(U.Text,out var UV)||!decimal.TryParse(F.Text,out var FV)||
                RV<=0||UV<=0||FV<=0||RV>1000000||UV>1000000||FV>1000000){
                throw new InvalidDataException("各軸の寸法は 0 より大きく 1,000,000 以下にしてください。");
            }
            this.SelectImportedAsset(Source,Asset with{Box=new(RV,UV,FV),Detail=$"生成寸法 R={RV} U={UV} F={FV}\n"+Asset.Detail});
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }

    private void ApplySelectedAsset(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.Game is not {} Game||this.SelectedAssetSource is not {} Source||this.SelectedAsset is not {} Asset){return;}
        if(this.ActiveNodeId is not {} Entity){throw new InvalidOperationException("シーンで適用先の Entity を選んでください。");}
        var Scene=this.SceneForEdit();
        var IsAnimation=Asset.Kind=="アニメーション";
        this.ShowSceneEdit(Scene,SceneEditing.ApplyImportedAsset(Scene,Entity,PathName=>IsAnimation
            ?this.Workspace.ResolveImportedIdleClip(Game,Source,Asset,PathName)
            :this.Workspace.ApplyImportedMaterial(Game,Source,Asset,PathName),IsAnimation),Entity,
            "asset",this.NodeDisplayName(Entity)+" にアセット適用",Asset.Name+" · "+Asset.Kind);
    });

    private static bool IsImportableAssetPath(string PathName)=>
        Path.GetExtension(PathName).ToLowerInvariant() is ".blend" or ".fbx" or ".glb" or ".gltf";

    private void AssetLibraryDragOver(object Sender,DragEventArgs Args){
        if(!Args.DataView.Contains(StandardDataFormats.StorageItems)){return;}
        Args.AcceptedOperation=DataPackageOperation.Copy;
        Args.DragUIOverride.Caption="アセットとして取り込む";
        this.AssetLibrary.BorderBrush=Ui.Brush("UiFocus");
        Args.Handled=true;
    }

    private void AssetLibraryDragLeave(object Sender,DragEventArgs Args){
        this.AssetLibrary.BorderBrush=Ui.Brush("UiViolet");
    }

    private async void AssetLibraryDrop(object Sender,DragEventArgs Args){
        this.AssetLibrary.BorderBrush=Ui.Brush("UiViolet");
        if(!Args.DataView.Contains(StandardDataFormats.StorageItems)){return;}
        Args.Handled=true;
        await this.ImportDroppedStorageItems(Args);
    }

    private async Task ImportDroppedStorageItems(DragEventArgs Args){
        try{
            if(this.Game==null){throw new InvalidOperationException("先にゲームを開いてください。");}
            var Items=await Args.DataView.GetStorageItemsAsync();
            var Paths=Items.Select(Item=>Item.Path).Where(P=>!string.IsNullOrWhiteSpace(P)&&IsImportableAssetPath(P)).ToArray();
            if(Paths.Length==0){
                this.Status.Text="対応形式（.blend / .fbx / .glb / .gltf）のファイルをドロップしてください。";
                return;
            }
            foreach(var FilePath in Paths){
                await this.ImportAssetPath(FilePath);
            }
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }

    private async void ReimportAssetSource(object Sender,RoutedEventArgs Args){
        try{await this.ImportAssetPath((string)((Button)Sender).Tag);}
        catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }

    /// <summary>
    /// 元ファイルを取り込む。手動と自動の取り込みは1件ずつ順に実行し、重なった依頼も捨てない。
    /// 失敗した場合は前回の取り込み結果を残し、その元ファイルを「失敗」と表示する。
    /// </summary>
    private async Task ImportAssetPath(string PathName){
        if(this.Game is not {} Game){return;}
        var Token=this.Lifetime.Token;
        var Key=Path.GetFullPath(PathName);
        await this.ImportGate.WaitAsync(Token);
        try{
            if(this.Game!=Game){return;}
            this.SetSourceState(Key,"読み取り中");
            this.Status.Text=Path.GetFileName(Key)+" を読み取っています…";
            var Previous=this.Workspace.ImportedAssets(Game).FirstOrDefault(Item=>string.Equals(Item.Path,Key,StringComparison.OrdinalIgnoreCase));
            AssetSource Source;
            try{
                Source=await Task.Run(()=>this.Workspace.ImportAssetAsync(Game,Key,Token),Token);
            }catch(OperationCanceledException)when(Token.IsCancellationRequested){
                throw;
            }catch{
                this.SetSourceState(Key,"失敗");
                throw;
            }
            this.SetSourceState(Source.Path,"最新");
            if(this.Game!=Game){return;}
            this.WatchAssetSources(CheckStale:false);
            var Before=new Dictionary<string,AssetSource>(StringComparer.OrdinalIgnoreCase);
            if(Previous!=null){Before[Source.Path]=Previous;}
            this.CheckImportedReferences(Game,[Source],Before);
            this.RefreshAssetLibrary();
            if(this.SelectedEntityBlenderObject is {} Object){this.InspectEntityBlenderObject(Object.Asset.AssetPath);}
            this.Status.Text=$"{Path.GetFileName(Source.Path)} · {Source.Children.Length} 件";
            if(this.PendingReferences.TryGetValue(Source.Path,out var Issues)){
                this.Status.Text+=$" · 確認が必要な参照が {Issues.Length} 件あります（アセット一覧）";
            }
            if(this.ViewportDocument is {} Doc){this.RefreshSceneViewport(Doc,Reload:true);}
            this.RefreshGameView();
            this.Feedback("saved",this.StatusPanel);
        }finally{this.ImportGate.Release();}
    }

    private void AssetDragOver(object Sender,DragEventArgs Args){
        if(this.DraggedAsset!=null&&Args.DataView.Contains(DragAssetFormat)){
            Args.AcceptedOperation=DataPackageOperation.Copy;
            Args.Handled=true;
            return;
        }
        if(Args.DataView.Contains(StandardDataFormats.StorageItems)){
            Args.AcceptedOperation=DataPackageOperation.Copy;
            Args.DragUIOverride.Caption="アセットとして取り込む";
            Args.Handled=true;
        }
    }

    private async void AssetDrop(object Sender,DragEventArgs Args){
        if(this.DraggedAsset==null||!Args.DataView.Contains(DragAssetFormat)||this.SelectedAsset is not {} Asset||!CanPlace(Asset)){
            if(Args.DataView.Contains(StandardDataFormats.StorageItems)){
                Args.Handled=true;
                await this.ImportDroppedStorageItems(Args);
            }
            return;
        }
        Args.Handled=true;
        this.Command(Sender,()=>{
            Point Point=Args.GetPosition(this.NavigationPreview.InputHost);
            var (Origin,Direction)=this.NavigationPreview.PointerRay(Point);
            var Hit=this.SceneGeometry?.PickPosition(Origin,Direction);
            if(Hit==null&&MathF.Abs(Direction.Y)>1e-6f){
                var Distance=-Origin.Y/Direction.Y;
                if(Distance>0){Hit=Origin+Distance*Direction;}
            }
            if(Hit is not {} Position){throw new InvalidOperationException("地表を指す位置へドロップしてください。");}
            this.PlaceAsset(Asset,Position);
        });
    }

    private void PlaceSelectedAsset(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.SelectedAsset is {} Asset&&CanPlace(Asset)){this.PlaceAsset(Asset,Vector3.Zero);}
    });

    private void PlaceAsset(ImportedAsset Asset,Vector3 Position){
        var Scene=this.SceneForEdit();
        var Local=ScenePreviewGeometry.RelativeToSceneRoot(Scene.Text,Position);
        var (Text,Id)=CreateAssetNode(Scene,Asset,Local);
        this.ShowSceneEdit(Scene,Text,Id,"asset",Asset.Name+" を配置",Asset.Kind);
    }

    private static (string Text,string Id) CreateAssetNode(Document Scene,ImportedAsset Asset,Vector3 Local)=>
        Asset.Box is {} Size
            ?SceneEditing.AddGeneratedBox(Scene,Asset.Name,Size,(decimal)Local.X,(decimal)Local.Y,(decimal)Local.Z)
            :SceneEditing.AddImportedMesh(Scene,Asset.Name,Asset.AssetPath!,Asset.HasSkin,(decimal)Local.X,(decimal)Local.Y,(decimal)Local.Z);

    private async void PreviewSelectedAsset(object Sender,RoutedEventArgs Args){
        try{
            if(this.Game is not {} Game||this.SelectedAsset is not {} Asset){return;}
            if(Asset.PreviewImage!=null&&this.SelectedAssetSource is {} Source){
                using var ImageStream=this.Workspace.OpenImportedImage(Game,Source,Asset);
                using var RandomAccess=new Windows.Storage.Streams.InMemoryRandomAccessStream();
                await ImageStream.CopyToAsync(RandomAccess.AsStreamForWrite(),this.Lifetime.Token);
                RandomAccess.Seek(0);
                var ImageSource=new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
                await ImageSource.SetSourceAsync(RandomAccess);
                var Image=new Image{Source=ImageSource,MaxWidth=420,MaxHeight=280};
                await new UiDialog{Title=Asset.Name,XamlRoot=this.XamlRoot,Content=Image,CloseButtonText="閉じる"}.ShowAsync();
                return;
            }
            if(!CanPlace(Asset)){return;}
            var ModelPath=this.Workspace.GameDirectory(Game);
            var (Text,_)=CreateAssetNode(new Document("preview.json","{\"root\":{\"id\":\"root\"}}",""),Asset,Vector3.Zero);
            var Token=this.Lifetime.Token;
            var Geometry=await Task.Run(()=>ScenePreviewGeometry.Read(Text,ModelPath,null,Token),Token);
            if(!Geometry.HasGeometry||Geometry.IsPlaceholder){throw new InvalidDataException("描画できるメッシュがありません。");}
            var Preview=new CubeViewport{Animate=false,Width=420,Height=280};
            Preview.ShowScene(Geometry,true);
            var Dialog=new UiDialog{Title=Asset.Name,XamlRoot=this.XamlRoot,Content=Preview.InputHost,CloseButtonText="閉じる"};
            await Dialog.ShowAsync();
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }
}
