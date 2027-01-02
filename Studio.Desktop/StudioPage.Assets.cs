using System.Diagnostics;
using System.Numerics;
using AIGameEngine.Authoring;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private const string DragAssetFormat="application/x-aigameengine-asset";
    private ImportedAsset? SelectedAsset;
    private AssetSource? SelectedAssetSource;
    private string? DraggedAsset;
    private readonly SemaphoreSlim ImportGate=new(1,1);
    private AssetSourceWatcher? SourceWatcher;
    private readonly Dictionary<string,string> SourceStates=new(StringComparer.OrdinalIgnoreCase);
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
            this.SetSourceState(Source.Path,T("元ファイルが新しい","Source file is newer","Origen más reciente","源文件较新","원본 파일이 최신"));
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
            Path.GetFileName(PathName)+T(" を自動で反映できませんでした。前回の取り込み結果を使っています。"," could not be reloaded automatically. Using the last import result."," no se pudo actualizar automáticamente. Se usa la última importación."," 无法自动反映。仍使用上次导入结果。"," 을(를) 자동 반영하지 못했습니다. 이전 가져오기 결과를 사용합니다.")+Environment.NewLine+Error.Message,Error)));
    }

    private void SetSourceState(string PathName,string State){
        this.SourceStates[PathName]=State;
        this.ShowContent();
    }

    private string SourceHeader(string PathName){
        var Header=Path.GetFileName(PathName);
        if(this.SourceStates.TryGetValue(PathName,out var State)){Header+=" · "+State;}
        if(this.UnwatchedSources.Contains(PathName)){Header+=T(" · 自動反映なし"," · no auto update"," · sin actualización auto"," · 不自动反映"," · 자동 반영 없음");}
        return Header;
    }

    /// <summary>選んだ素材か、見ている元ファイルを、右側に出す。どちらもなければ、右側をしまう。</summary>
    private void SelectImportedAsset(AssetSource? Source,ImportedAsset? Asset){
        this.SelectedAsset=Asset;
        this.SelectedAssetSource=Source;
        this.AssetSide.Visibility=Source==null?Visibility.Collapsed:Visibility.Visible;
        this.AssetActions.Visibility=Asset==null?Visibility.Collapsed:Visibility.Visible;
        this.AssetReloadButton.Tag=Source?.Path;
        this.AssetReview.Content=Source==null?null:this.ReferenceReview(Source);
        if(Source==null||Asset==null){return;}
        this.AssetDetail.Text=$"{AssetGltf.KindLabel(Asset.Kind)} · {AssetGltf.NameLabel(Asset.Kind,Asset.Name)}\n{Source.Path}\nID: {Source.Id}/{Asset.Id}\n{Asset.Detail}";
        this.AssetPreviewButton.IsEnabled=CanPlace(Asset)||Asset.PreviewImage!=null;
        this.AssetPlaceButton.IsEnabled=CanPlace(Asset);
        foreach(var Action in new[]{this.AssetPreviewButton,this.AssetPlaceButton}){
            Action.Visibility=Action.IsEnabled?Visibility.Visible:Visibility.Collapsed;
        }
        this.AssetDimensionsButton.Visibility=Asset.Box!=null?Visibility.Visible:Visibility.Collapsed;
        this.AssetBlenderButton.Visibility=Asset.BlenderObject!=null?Visibility.Visible:Visibility.Collapsed;
        this.AssetBlenderButton.IsEnabled=Asset.BlenderObject is {Editable:true};
        Ui.SetLabel(this.AssetApplyButton,Asset.Kind=="アニメーション"?T("選択 Entity の待機に設定","Set as selected Entity's idle","Usar como reposo del Entity","设为所选 Entity 的待机","선택 Entity의 대기로 설정"):T("選択 Entity に適用","Apply to selected Entity","Aplicar al Entity","应用到所选 Entity","선택 Entity에 적용"));
        this.AssetApplyButton.Visibility=Asset.Kind is "アニメーション" or "マテリアル"?Visibility.Visible:Visibility.Collapsed;
    }

    /// <summary>
    /// 元の .blend を開いて対象を選択する。Blender の終了は待たず、保存は <see cref="SourceWatcher"/> が反映する。
    /// </summary>
    private void EditBlenderObject(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.Game is not {} Game||this.SelectedAssetSource is not {} Source||
            this.SelectedAsset is not {BlenderObject:{Editable:true}} Asset){return;}
        var Blender=this.Workspace.OpenBlenderObject(Game,Source,Asset);
        this.Status.Text=Asset.Name+T(" を Blender で開きました。保存すると Studio に反映します。"," opened in Blender. Saving updates Studio."," abierto en Blender. Al guardar se refleja en Studio."," 已在 Blender 中打开。保存后会反映到 Studio。","을(를) Blender로 열었습니다. 저장하면 Studio에 반영됩니다.");
        this.ObserveBlender(Blender,Source.Path,Asset.Name);
    });

    private async void ObserveBlender(Process Blender,string PathName,string Name){
        try{
            using(Blender){
                await Blender.WaitForExitAsync(this.Lifetime.Token);
                if(Blender.ExitCode!=0){
                    throw new IOException(T($"{Name} を開いた Blender がエラーで終了しました ({Blender.ExitCode})。元ファイルを再確認してください。",$"Blender, which opened {Name}, exited with an error ({Blender.ExitCode}). Check the source file.",$"Blender, que abrió {Name}, terminó con error ({Blender.ExitCode}). Revisa el archivo original.",$"打开 {Name} 的 Blender 异常退出 ({Blender.ExitCode})。请检查源文件。",$"{Name}을(를) 연 Blender가 오류로 종료했습니다 ({Blender.ExitCode}). 원본 파일을 다시 확인하세요."));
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
            var R=Field(T("R · 幅","R · Width","R · Ancho","R · 宽","R · 폭"),Box.R);var U=Field(T("U · 高さ","U · Height","U · Alto","U · 高","U · 높이"),Box.U);var F=Field(T("F · 奥行","F · Depth","F · Fondo","F · 进深","F · 깊이"),Box.F);
            var Fields=new StackPanel{Spacing=UiScale.Gap};
            foreach(var FieldBox in new[]{R,U,F}){Fields.Children.Add(FieldBox);}
            var Dialog=new UiDialog{Title=T("生成するボックスの寸法","Dimensions of the box","Dimensiones de la caja","生成盒子的尺寸","생성할 상자 치수"),Content=Fields,XamlRoot=this.DialogRoot,
                PrimaryButtonText=T("反映","Apply","Aplicar","应用","반영"),CloseButtonText=T("戻る","Back","Volver","返回","돌아가기")};
            if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
            if(!decimal.TryParse(R.Text,out var RV)||!decimal.TryParse(U.Text,out var UV)||!decimal.TryParse(F.Text,out var FV)||
                RV<=0||UV<=0||FV<=0||RV>1000000||UV>1000000||FV>1000000){
                throw new InvalidDataException(T("各軸の寸法は 0 より大きく 1,000,000 以下にしてください。","Each dimension must be greater than 0 and at most 1,000,000.","Cada dimensión debe ser mayor que 0 y como máximo 1 000 000.","各轴尺寸须大于 0 且不超过 1,000,000。","각 축 치수는 0보다 크고 1,000,000 이하여야 합니다."));
            }
            this.SelectImportedAsset(Source,Asset with{Box=new(RV,UV,FV),Detail=T($"生成寸法 R={RV} U={UV} F={FV}\n",$"Box size R={RV} U={UV} F={FV}\n",$"Tamaño R={RV} U={UV} F={FV}\n",$"生成尺寸 R={RV} U={UV} F={FV}\n",$"생성 치수 R={RV} U={UV} F={FV}\n")+Asset.Detail});
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }

    private void ApplySelectedAsset(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.Game is not {} Game||this.SelectedAssetSource is not {} Source||this.SelectedAsset is not {} Asset){return;}
        if(this.ActiveNodeId is not {} Entity){throw new InvalidOperationException(T("シーンで適用先の Entity を選んでください。","Select the target Entity in the scene.","Selecciona en la escena el Entity de destino.","请在场景中选择要应用的 Entity。","씬에서 적용할 Entity를 선택하세요."));}
        var Scene=this.SceneForEdit();
        var IsAnimation=Asset.Kind=="アニメーション";
        this.ShowSceneEdit(Scene,SceneEditing.ApplyImportedAsset(Scene,Entity,PathName=>IsAnimation
            ?this.Workspace.ResolveImportedIdleClip(Game,Source,Asset,PathName)
            :this.Workspace.ApplyImportedMaterial(Game,Source,Asset,PathName),IsAnimation),Entity,
            "asset",this.NodeDisplayName(Entity)+T(" にアセット適用",": apply asset",": aplicar recurso","：应用资源","에 에셋 적용"),AssetGltf.NameLabel(Asset.Kind,Asset.Name)+" · "+AssetGltf.KindLabel(Asset.Kind));
    });

    private static bool IsImportableAssetPath(string PathName)=>
        Path.GetExtension(PathName).ToLowerInvariant() is ".blend" or ".fbx" or ".glb" or ".gltf";

    private void ContentDragOver(object Sender,DragEventArgs Args){
        if(!Args.DataView.Contains(StandardDataFormats.StorageItems)){return;}
        Args.AcceptedOperation=DataPackageOperation.Copy;
        Args.DragUIOverride.Caption=T("アセットとして取り込む","Import as asset","Importar como recurso","作为资源导入","에셋으로 가져오기");
        this.ContentDock.BorderBrush=Ui.Brush("UiFocus");
        Args.Handled=true;
    }

    private void ContentDragLeave(object Sender,DragEventArgs Args)=>this.ContentDock.BorderBrush=Ui.Brush("UiPanel");

    private async void ContentDrop(object Sender,DragEventArgs Args){
        this.ContentDock.BorderBrush=Ui.Brush("UiPanel");
        if(!Args.DataView.Contains(StandardDataFormats.StorageItems)){return;}
        Args.Handled=true;
        await this.ImportDroppedStorageItems(Args);
    }

    private async Task ImportDroppedStorageItems(DragEventArgs Args){
        try{
            if(this.Game==null){throw new InvalidOperationException(T("先にゲームを開いてください。","Open a game first.","Abre antes un juego.","请先打开游戏。","먼저 게임을 여세요."));}
            var Items=await Args.DataView.GetStorageItemsAsync();
            var Paths=Items.Select(Item=>Item.Path).Where(P=>!string.IsNullOrWhiteSpace(P)&&IsImportableAssetPath(P)).ToArray();
            if(Paths.Length==0){
                this.Status.Text=T("対応形式（.blend / .fbx / .glb / .gltf）のファイルをドロップしてください。","Drop a supported file (.blend / .fbx / .glb / .gltf).","Suelta un archivo compatible (.blend / .fbx / .glb / .gltf).","请拖放支持的文件（.blend / .fbx / .glb / .gltf）。","지원 형식(.blend / .fbx / .glb / .gltf) 파일을 놓으세요.");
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
            this.SetSourceState(Key,T("読み取り中","Reading","Leyendo","读取中","읽는 중"));
            this.Status.Text=Path.GetFileName(Key)+T(" を読み取っています…"," – reading…"," – leyendo…"," 正在读取…"," 읽는 중…");
            var Previous=this.Workspace.ImportedAssets(Game).FirstOrDefault(Item=>string.Equals(Item.Path,Key,StringComparison.OrdinalIgnoreCase));
            AssetSource Source;
            try{
                Source=await Task.Run(()=>this.Workspace.ImportAssetAsync(Game,Key,Token),Token);
            }catch(OperationCanceledException)when(Token.IsCancellationRequested){
                throw;
            }catch{
                this.SetSourceState(Key,T("失敗","Failed","Error","失败","실패"));
                throw;
            }
            this.SetSourceState(Source.Path,T("最新","Latest","Actualizado","最新","최신"));
            if(this.Game!=Game){return;}
            this.WatchAssetSources(CheckStale:false);
            var Before=new Dictionary<string,AssetSource>(StringComparer.OrdinalIgnoreCase);
            if(Previous!=null){Before[Source.Path]=Previous;}
            this.CheckImportedReferences(Game,[Source],Before);
            this.RefreshContent();
            if(this.SelectedEntityBlenderObject is {} Object){this.InspectEntityBlenderObject(Object.Asset.AssetPath);}
            this.Status.Text=T($"{Path.GetFileName(Source.Path)} · {Source.Children.Length} 件",$"{Path.GetFileName(Source.Path)} · {Source.Children.Length} items",$"{Path.GetFileName(Source.Path)} · {Source.Children.Length} elementos",$"{Path.GetFileName(Source.Path)} · {Source.Children.Length} 项",$"{Path.GetFileName(Source.Path)} · {Source.Children.Length}개");
            if(this.PendingReferences.TryGetValue(Source.Path,out var Issues)){
                this.Status.Text+=T($" · 確認が必要な参照が {Issues.Length} 件あります（コンテンツブラウザ）",$" · {Issues.Length} references need checking (content browser)",$" · {Issues.Length} referencias por revisar (explorador)",$" · 有 {Issues.Length} 个需确认的引用（内容浏览器）",$" · 확인이 필요한 참조 {Issues.Length}건(콘텐츠 브라우저)");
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
            Args.DragUIOverride.Caption=T("アセットとして取り込む","Import as asset","Importar como recurso","作为资源导入","에셋으로 가져오기");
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
            if(Hit is not {} Position){throw new InvalidOperationException(T("地表を指す位置へドロップしてください。","Drop on a spot on the ground.","Suelta sobre un punto del suelo.","请拖放到地面位置。","지면을 가리키는 위치에 놓으세요."));}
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
        this.ShowSceneEdit(Scene,Text,Id,"asset",AssetGltf.NameLabel(Asset.Kind,Asset.Name)+T(" を配置"," placed"," colocado"," 已放置"," 배치"),AssetGltf.KindLabel(Asset.Kind));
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
                await new UiDialog{Title=Asset.Name,XamlRoot=this.DialogRoot,Content=Image,CloseButtonText=T("閉じる","Close","Cerrar","关闭","닫기")}.ShowAsync();
                return;
            }
            if(!CanPlace(Asset)){return;}
            var ModelPath=this.Workspace.GameDirectory(Game);
            var (Text,_)=CreateAssetNode(new Document("preview.json","{\"root\":{\"id\":\"root\"}}",""),Asset,Vector3.Zero);
            var Token=this.Lifetime.Token;
            var Geometry=await Task.Run(()=>ScenePreviewGeometry.Read(Text,ModelPath,null,Token),Token);
            if(!Geometry.HasGeometry||Geometry.IsPlaceholder){throw new InvalidDataException(T("描画できるメッシュがありません。","There is no drawable mesh.","No hay malla que dibujar.","没有可绘制的网格。","그릴 수 있는 메시가 없습니다."));}
            var Preview=new CubeViewport{Animate=false,Width=420,Height=280};
            Preview.ShowScene(Geometry,true);
            var Dialog=new UiDialog{Title=Asset.Name,XamlRoot=this.DialogRoot,Content=Preview.InputHost,CloseButtonText=T("閉じる","Close","Cerrar","关闭","닫기")};
            await Dialog.ShowAsync();
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }
}
