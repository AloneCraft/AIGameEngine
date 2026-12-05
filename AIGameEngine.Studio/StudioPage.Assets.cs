using System.Diagnostics;
using System.Numerics;
using AIGameEngine.Authoring;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Microsoft.UI.Xaml.Controls.Primitives;
namespace AIGameEngine.Studio;
public sealed partial class StudioPage{
    private const string DragAssetFormat="application/x-aigameengine-asset";
    private ImportedAsset?SelectedAsset;
    private AssetSource?SelectedAssetSource;
    private string?DraggedAsset;
    private readonly SemaphoreSlim ImportGate=new(1,1);
    private AssetSourceWatcher?SourceWatcher;
    private readonly Dictionary<string,string>SourceStates=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,Expander>SourceHeaders=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,string>SourceLabels=new(StringComparer.Ordinal);
    private HashSet<string>UnwatchedSources=new(StringComparer.OrdinalIgnoreCase);
    private(AssetSource Source,ImportedAsset Asset)?SelectedEntityBlenderObject;
    private double ContentTextSize=12;
    private static bool CanPlace(ImportedAsset Asset)=>Asset.Kind!=ImportedAsset.AudioKind&&(Asset.AssetPath!=null||Asset.Box!=null);
    /// <summary>
    /// 開いているゲームの元ファイルを監視対象にする。<paramref name="CheckStale"/> なら、Studio を閉じていた間に
    /// 保存された元ファイルも再取り込みする。
    /// </summary>
    private void WatchAssetSources(bool CheckStale){
        this.SourceWatcher??=new AssetSourceWatcher(this.ReimportChangedSource,this.ReportSourceFailure,TimeSpan.FromMilliseconds(600));
        AssetSource[]Sources=[];
        if(this.Game is{}Game){Sources=this.Workspace.ImportedAssets(Game);}
        this.UnwatchedSources=this.SourceWatcher.Watch(Sources.Select(Source=>Source.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if(!CheckStale||this.Game is not{}Current){return;}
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
        var Queued=this.DispatcherQueue.TryEnqueue(async()=>{
            try{
                await this.ImportAssetPath(PathName,RegisteredOnly:true);
                Done.SetResult();
            }catch(Exception Error){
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
        var Header=this.SourceLabels.GetValueOrDefault(PathName)??Path.GetFileName(PathName);
        if(this.SourceStates.TryGetValue(PathName,out var State)){Header+=" · "+State;}
        if(this.UnwatchedSources.Contains(PathName)){Header+=" · 自動反映なし";}
        return Header;
    }
    private void ToggleAssetLibrary(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.AssetLibrary==null||this.FileLibrary==null){return;}
        var Show=this.AssetLibraryToggle.IsChecked==true;
        this.AssetDetailsSelected=Show;
        this.UpdateProjectTab();
        if(Show){this.RefreshAssetLibrary();}else{this.ClearAssetThumbnail();this.ClearListThumbnails();}
    });
    private void ContentFontSizeChanged(object Sender,SelectionChangedEventArgs Args){
        if(((ComboBox)Sender).SelectedItem is not ComboBoxItem{Tag:string Size}||!int.TryParse(Size,out var Value)){return;}
        this.ContentTextSize=Value;
        if(this.Files==null||this.AssetLibrary==null){return;}
        foreach(var Row in this.NavigationModeItems.Children.Concat(this.NavigationPanelItems.Children).OfType<ToggleButton>()){
            if(Row.Content is StackPanel{Children:[_,TextBlock Label]}){
                Label.FontSize=Value;
                Label.LineHeight=Value;
            }
        }
        this.Files.FontSize=Value;
        this.FileSearch.FontSize=Value;
        this.AssetDetail.FontSize=Value;
        this.Nodes.FontSize=Value;
        this.RefreshGameProject(this.Files.Items.Cast<string>(),this.Current?.Path);
        if(this.AssetLibraryToggle.IsChecked==true){this.RefreshAssetLibrary();}
    }
    private void RefreshAssetLibrary(){
        var SelectedId=this.SelectedAsset?.Id;
        var SourceId=this.SelectedAssetSource?.Id;
        this.ClearListThumbnails();
        this.AssetTree.Children.Clear();
        this.ClearAssetThumbnail();
        this.SourceHeaders.Clear();
        this.SelectedAsset=null;
        this.SelectedAssetSource=null;
        this.AssetWorkHint.Visibility=Visibility.Visible;
        this.AssetPreviewButton.IsEnabled=false;
        this.AssetPlaceButton.IsEnabled=false;
        this.AssetAudioReferenceButton.Visibility=Visibility.Collapsed;
        this.AssetApplyButton.Visibility=Visibility.Collapsed;
        this.AssetDimensionsButton.Visibility=Visibility.Collapsed;
        this.AssetBlenderButton.Visibility=Visibility.Collapsed;
        this.AssetVrmExportButton.Visibility=Visibility.Collapsed;
        this.AssetVrmExportForm.Visibility=Visibility.Collapsed;
        this.AssetDetail.Text="";
        var Query=this.FileSearch.Text.Trim();
        this.AddStarterAssetRows(Query);
        var Game=this.Game;
        AssetSource[]Sources;
        if(Game==null){
            Sources=[];
        }else{
            Sources=this.Workspace.ImportedAssets(Game);
        }
        this.SourceLabels.Clear();
        foreach(var Group in Sources.GroupBy(Source=>Path.GetFileName(Source.Path),StringComparer.OrdinalIgnoreCase).Where(Group=>Group.Count()>1)){
            var Common=Path.GetDirectoryName(Group.First().Path);
            while(Common!=null&&Group.Any(Source=>Path.GetRelativePath(Common,Source.Path).Split(Path.DirectorySeparatorChar)[0]==".."||
                Path.IsPathRooted(Path.GetRelativePath(Common,Source.Path)))){
                Common=Path.GetDirectoryName(Common);
            }
            foreach(var Source in Group){if(Common==null){
                this.SourceLabels[Source.Path]=Source.Path;
            }else{
                this.SourceLabels[Source.Path]=Path.GetRelativePath(Common,Source.Path);
            }}
        }
        foreach(var Source in Sources){
            var MatchesSource=(this.SourceLabels.GetValueOrDefault(Source.Path)??Path.GetFileName(Source.Path)).Contains(Query,StringComparison.OrdinalIgnoreCase);
            ImportedAsset[]Children;
            if(MatchesSource){
                Children=Source.Children;
            }else{
                Children=Source.Children.Where(Asset=>
                Asset.Name.Contains(Query,StringComparison.OrdinalIgnoreCase)||Asset.Kind.Contains(Query,StringComparison.OrdinalIgnoreCase)).ToArray();
            }
            if(!MatchesSource&&Children.Length==0){continue;}
            var Items=new StackPanel{Spacing=2};
            var Reload=new Button{Content="元ファイルから再取り込み",Tag=Source.Path};
            Reload.Click+=this.ReimportAssetSource;
            Items.Children.Add(Reload);
            var Replace=new Button{Content="差し替え元を選ぶ"};
            Replace.Click+=(_,_)=>this.ChooseReplacement(Source);
            Items.Children.Add(Replace);
            var Objects=new StackPanel{Spacing=2};
            foreach(var Asset in Children){
                string Label;
                if(Asset.BlenderObject is{}Object){
                    Label=Asset.Name+" · "+Object.Type;
                }else{
                    Label=Asset.Kind+" · "+Asset.Name;
                }
                var Row=this.CreateAssetRow(Game!,Source,Asset,Label);
                Row.Click+=(_,_)=>this.SelectImportedAsset(Source,Asset);
                Row.DragStarting+=(_,Args)=>{
                    if(!CanPlace(Asset)){Args.Cancel=true;return;}
                    if(this.SelectedAsset?.Id!=Asset.Id||this.SelectedAssetSource?.Id!=Source.Id){this.SelectImportedAsset(Source,Asset);}
                    this.DraggedAsset=Source.Id+"/"+Asset.Id;
                    Args.Data.SetData(DragAssetFormat,this.DraggedAsset);
                    Args.Data.RequestedOperation=DataPackageOperation.Copy;
                };
                Row.DropCompleted+=(_,_)=>this.DraggedAsset=null;
                StackPanel 選んだ値;
                if(Asset.BlenderObject==null){
                    選んだ値=Items;
                }else{
                    選んだ値=Objects;
                }
                選んだ値.Children.Add(Row);
                if(Source.Id==SourceId&&Asset.Id==SelectedId){this.SelectImportedAsset(Source,Asset);}
            }
            if(Objects.Children.Count>0){
                Items.Children.Insert(1,new Expander{Header=$"オブジェクト ({Objects.Children.Count})",
                    Content=Objects,IsExpanded=true,HorizontalAlignment=HorizontalAlignment.Stretch,
                    HorizontalContentAlignment=HorizontalAlignment.Stretch});
            }
            if(this.ReferenceReview(Source)is{}Review){Items.Children.Insert(1,Review);}
            var Header=new Expander{Header=this.SourceHeader(Source.Path),Content=Items,FontSize=this.ContentTextSize,
                IsExpanded=true,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch};
            ToolTipService.SetToolTip(Header,Source.Path);
            this.SourceHeaders[Source.Path]=Header;
            this.AssetTree.Children.Add(Header);
        }
        if(Query.Length>0&&this.AssetTree.Children.Count==0){
            this.AssetTree.Children.Add(new TextBlock{Text="一致する素材がありません。",FontSize=this.ContentTextSize,TextWrapping=TextWrapping.Wrap});
            var Clear=new Button{Content="検索を解除",FontSize=this.ContentTextSize};
            Clear.Click+=(_,_)=>{this.FileSearch.Text="";this.FileSearch.Focus(FocusState.Programmatic);};
            this.AssetTree.Children.Add(Clear);
        }
        this.QueueListThumbnails();
    }
    private void SelectImportedAsset(AssetSource Source,ImportedAsset Asset){
        this.AssetDetailsSelected=true;
        this.UpdateDetails();
        this.AssetWorkHint.Visibility=Visibility.Collapsed;
        this.SelectedAsset=Asset;
        this.SelectedAssetSource=Source;
        this.AssetDetail.Text=$"{Asset.Kind} · {Asset.Name}\n{Source.Path}\nID: {Source.Id}/{Asset.Id}\n{Asset.Detail}";
        var IsAudio=Asset.Kind==ImportedAsset.AudioKind;
        if(IsAudio){
            this.AssetPreviewButton.Content="試聴";
        }else{
            this.AssetPreviewButton.Content="拡大プレビュー";
        }
        this.AssetPreviewButton.IsEnabled=IsAudio||CanPlace(Asset)||Asset.PreviewImage!=null;
        if(IsAudio){
            this.AssetAudioReferenceButton.Visibility=Visibility.Visible;
        }else{
            this.AssetAudioReferenceButton.Visibility=Visibility.Collapsed;
        }
        this.AssetPlaceButton.IsEnabled=CanPlace(Asset);
        if(Asset.Box!=null){
            this.AssetDimensionsButton.Visibility=Visibility.Visible;
        }else{
            this.AssetDimensionsButton.Visibility=Visibility.Collapsed;
        }
        if(Asset.BlenderObject!=null){
            this.AssetBlenderButton.Visibility=Visibility.Visible;
        }else{
            this.AssetBlenderButton.Visibility=Visibility.Collapsed;
        }
        this.AssetBlenderButton.IsEnabled=Asset.BlenderObject is{Editable:true};
        if(GameWorkspace.CanExportVrmAvatar(Source,Asset)){
            this.AssetVrmExportButton.Visibility=Visibility.Visible;
        }else{
            this.AssetVrmExportButton.Visibility=Visibility.Collapsed;
        }
        this.AssetVrmExportForm.Visibility=Visibility.Collapsed;
        if(Asset.Kind=="アニメーション"){
            this.AssetApplyButton.Content="選択 Entity のアニメーションに割り当て…";
        }else{
            this.AssetApplyButton.Content="選択 Entity に適用";
        }
        if(Asset.Kind is"アニメーション"or"マテリアル"){
            this.AssetApplyButton.Visibility=Visibility.Visible;
        }else{
            this.AssetApplyButton.Visibility=Visibility.Collapsed;
        }
        this.LoadAssetThumbnail(Source,Asset);
    }
    private void ShowVrmExportForm(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.Game is not{}Game||this.SelectedAssetSource is not{}Source||this.SelectedAsset is not{}Asset||
            !GameWorkspace.CanExportVrmAvatar(Source,Asset)){return;}
        var Name=Path.GetFileNameWithoutExtension(Source.Path);
        if(GameWorkspace.VrmExportNeedsMetadata(Asset)){
            this.AssetVrmMetadata.Visibility=Visibility.Visible;
        }else{
            this.AssetVrmMetadata.Visibility=Visibility.Collapsed;
        }
        this.AssetVrmOutput.Text=Path.Combine(this.Workspace.GameDirectory(Game),"Exports",Name+".vrm");
        this.AssetVrmName.Text=Name;
        this.AssetVrmAuthor.Text="";
        this.AssetVrmExportForm.Visibility=Visibility.Visible;
        this.UpdateVrmExportForm();
        this.AssetVrmOutput.StartBringIntoView();
    });
    private void HideVrmExportForm(object Sender,RoutedEventArgs Args)=>this.AssetVrmExportForm.Visibility=Visibility.Collapsed;
    private void UpdateVrmExportForm(object?Sender=null,TextChangedEventArgs?Args=null){
        if(this.AssetVrmSave is not{}Save){return;}
        Save.IsEnabled=this.AssetVrmExportForm.IsHitTestVisible&&!string.IsNullOrWhiteSpace(this.AssetVrmOutput.Text)&&
            (this.AssetVrmMetadata.Visibility==Visibility.Collapsed||
            (!string.IsNullOrWhiteSpace(this.AssetVrmName.Text)&&!string.IsNullOrWhiteSpace(this.AssetVrmAuthor.Text)));
    }
    private async void ExportSelectedVrmAvatar(object Sender,RoutedEventArgs Args){
        if(this.Game is not{}Game||this.SelectedAssetSource is not{}Source||this.SelectedAsset is not{}Asset||
            !GameWorkspace.CanExportVrmAvatar(Source,Asset)){return;}
        var Token=this.Lifetime.Token;
        var Destination=this.AssetVrmOutput.Text.Trim().Trim('"');
        VrmAvatarMetadata?Metadata;
        if(GameWorkspace.VrmExportNeedsMetadata(Asset)){
            Metadata=new VrmAvatarMetadata(this.AssetVrmName.Text.Trim(),this.AssetVrmAuthor.Text.Trim());
        }else{
            Metadata=null;
        }
        this.AssetVrmExportForm.IsHitTestVisible=false;
        this.AssetVrmSave.IsEnabled=false;
        try{
            await this.ImportGate.WaitAsync(Token);
            try{
                if(this.Game!=Game){return;}
                await Task.Run(()=>this.Workspace.ExportVrmAvatar(Game,Source,Asset,Destination,Metadata,Token),Token);
            }finally{this.ImportGate.Release();}
            if(this.Game==Game){
                this.Status.Text=$"{Path.GetFileName(Destination)} を書き出しました。";
                if(this.SelectedAssetSource==Source&&this.SelectedAsset==Asset){
                    this.AssetVrmExportForm.Visibility=Visibility.Collapsed;
                }
            }
        }catch(OperationCanceledException)when(Token.IsCancellationRequested){
        }catch(Exception Error){this.ShowError(Error);}finally{
            this.AssetVrmExportForm.IsHitTestVisible=true;
            this.UpdateVrmExportForm();
        }
    }
    private void CopyAudioReference(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.Game is not{}Game||this.SelectedAssetSource is not{}Source||this.SelectedAsset is not{}Asset){return;}
        _=this.Workspace.ResolveImportedAudio(Game,Source,Asset);
        var Data=new DataPackage();
        Data.SetText($"new global::AIGameEngine.Engine.Core.Authoring.SoundAsset(\"{Asset.AssetPath}\")");
        Clipboard.SetContent(Data);
        this.Status.Text="型付きの C# 音声参照をコピーしました。";
    });
    /// <summary>
    /// 元の .blend を開いて対象を選択する。Blender の終了は待たず、保存は <see cref="SourceWatcher"/> が反映する。
    /// </summary>
    private void EditBlenderObject(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.Game is not{}Game||this.SelectedAssetSource is not{}Source||
            this.SelectedAsset is not{BlenderObject:{Editable:true}}Asset){return;}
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
        }catch(Exception Error){
            this.ShowError(Error);
        }
    }
    private void InspectEntityBlenderObject(string?PathName){
        this.SelectedEntityBlenderObject=null;
        if(this.Game is{}Game&&PathName?.StartsWith("Assets/Imported/",StringComparison.Ordinal)==true){
            foreach(var Source in this.Workspace.ImportedAssets(Game)){
                var Asset=Source.Children.FirstOrDefault(Item=>Item.AssetPath==PathName&&Item.BlenderObject is{Editable:true});
                if(Asset==null){continue;}
                this.SelectedEntityBlenderObject=(Source,Asset);
                break;
            }
        }
        if(this.SelectedEntityBlenderObject!=null){
            this.EntityBlenderButton.Visibility=Visibility.Visible;
        }else{
            this.EntityBlenderButton.Visibility=Visibility.Collapsed;
        }
        this.EntityBlenderButton.IsEnabled=this.SelectedEntityBlenderObject!=null;
    }
    private void EditEntityBlenderObject(object Sender,RoutedEventArgs Args){
        if(this.SelectedEntityBlenderObject is not{}Object){return;}
        this.SelectImportedAsset(Object.Source,Object.Asset);
        this.EditBlenderObject(Sender,Args);
    }
    private async void EditAssetDimensions(object Sender,RoutedEventArgs Args){
        try{
            if(this.SelectedAsset is not{Box:{}Box}Asset||this.SelectedAssetSource is not{}Source){return;}
            TextBox Field(string Axis,decimal Value)=>new(){Header=Axis,TextAlignment=TextAlignment.Right,Text=Value.ToString(System.Globalization.CultureInfo.CurrentCulture)};
            var R=Field("R · 幅",Box.R);var U=Field("U · 高さ",Box.U);var F=Field("F · 奥行",Box.F);
            var Fields=new StackPanel{Spacing=8};
            foreach(var FieldBox in new[]{R,U,F}){Fields.Children.Add(FieldBox);}
            var Dialog=new ContentDialog{Title="生成するボックスの寸法",Content=Fields,XamlRoot=this.XamlRoot,
                PrimaryButtonText="反映",CloseButtonText="戻る"};
            if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
            if(!decimal.TryParse(R.Text,out var RV)||!decimal.TryParse(U.Text,out var UV)||!decimal.TryParse(F.Text,out var FV)||
                RV<=0||UV<=0||FV<=0||RV>1000000||UV>1000000||FV>1000000){
                throw new InvalidDataException("各軸の寸法は 0 より大きく 1,000,000 以下にしてください。");
            }
            this.SelectImportedAsset(Source,Asset with{Box=new(RV,UV,FV),Detail=$"生成寸法 R={RV} U={UV} F={FV}\n"+Asset.Detail});
        }catch(Exception Error){this.ShowError(Error);}
    }
    private async void ApplySelectedAsset(object Sender,RoutedEventArgs Args){
        try{
            this.Feedback("click",(FrameworkElement)Sender);
            if(this.Game is not{}Game||this.SelectedAssetSource is not{}Source||this.SelectedAsset is not{}Asset){return;}
            if(this.ActiveNodeId is not{}Entity){throw new InvalidOperationException("シーンで適用先の Entity を選んでください。");}
            var Scene=this.SceneForEdit();
            if(Asset.Kind!="アニメーション"){
                this.ShowSceneEdit(Scene,SceneEditing.ApplyImportedAsset(Scene,Entity,
                    PathName=>this.Workspace.ApplyImportedMaterial(Game,Source,Asset,PathName),Animation:false),Entity);
                return;
            }
            var Slots=ComponentForms.LocomotionSlots.ToArray();
            var Choice=new ComboBox{
                Header="動作",ItemsSource=Slots.Select(Slot=>Slot.Label).ToArray(),SelectedIndex=0,
                HorizontalAlignment=HorizontalAlignment.Stretch
            };
            var Dialog=new ContentDialog{
                XamlRoot=this.XamlRoot,Title=Asset.Name+" を割り当て",Content=Choice,
                PrimaryButtonText="割り当て",CloseButtonText="戻る",DefaultButton=ContentDialogButton.Primary
            };
            if(await Dialog.ShowAsync()!=ContentDialogResult.Primary||Choice.SelectedIndex<0){return;}
            if(this.Game!=Game||this.ActiveNodeId!=Entity||this.SceneForEdit()!=Scene){
                throw new InvalidOperationException("編集中のシーンまたは選択が変わりました。アニメーションを再度選んでください。");
            }
            this.ShowSceneEdit(Scene,SceneEditing.ApplyImportedAsset(Scene,Entity,
                PathName=>this.Workspace.ResolveImportedIdleClip(Game,Source,Asset,PathName),Animation:true,
                AnimationSlot:Slots[Choice.SelectedIndex].Member),Entity);
        }catch(Exception Error){this.ShowError(Error);}
    }
    private async void ImportAssetSource(object Sender,RoutedEventArgs Args){
        try{
            if(this.Game==null){throw new InvalidOperationException("先にゲームを開いてください。");}
            var PathBox=new TextBox{Header="元ファイルのパス",PlaceholderText=".blend / .fbx / .glb / .gltf / .vrm / .wav"};
            var Panel=new StackPanel{Spacing=8};
            Panel.Children.Add(new TextBlock{Text="Blender や Fab から取得したファイルを指定します。",TextWrapping=TextWrapping.Wrap});
            Panel.Children.Add(PathBox);
            var Dialog=new ContentDialog{XamlRoot=this.XamlRoot,Title="アセットを取り込む",Content=Panel,
                PrimaryButtonText="取り込む",CloseButtonText="戻る",IsPrimaryButtonEnabled=false};
            PathBox.TextChanged+=(_,_)=>Dialog.IsPrimaryButtonEnabled=!string.IsNullOrWhiteSpace(PathBox.Text);
            if(await Dialog.ShowAsync()==ContentDialogResult.Primary){await this.ImportAssetPath(PathBox.Text.Trim().Trim('"'));}
        }catch(Exception Error){this.ShowError(Error);}
    }
    private async void ReimportAssetSource(object Sender,RoutedEventArgs Args){
        try{await this.ImportAssetPath((string)((Button)Sender).Tag,RegisteredOnly:true);}catch(Exception Error){this.ShowError(Error);}
    }
    private async void ChooseReplacement(AssetSource Source){
        var Game=this.Game;
        try{
            var PathBox=new TextBox{Header="新しい元ファイルのパス"};
            var Panel=new StackPanel{Spacing=2};
            Panel.Children.Add(new TextBlock{Text=Source.Path,TextWrapping=TextWrapping.Wrap});
            Panel.Children.Add(PathBox);
            var Dialog=new ContentDialog{Title="素材の差し替え",Content=Panel,XamlRoot=this.XamlRoot,
                PrimaryButtonText="差し替える",CloseButtonText="戻る",IsPrimaryButtonEnabled=false};
            PathBox.TextChanged+=(_,_)=>Dialog.IsPrimaryButtonEnabled=!string.IsNullOrWhiteSpace(PathBox.Text);
            if(await Dialog.ShowAsync()==ContentDialogResult.Primary&&this.Game==Game){
                await this.ImportAssetPath(PathBox.Text.Trim().Trim('"'),Replace:Source);
            }
        }catch(Exception Error){this.ShowError(Error);}
    }
    /// <summary>
    /// 元ファイルを取り込む。手動と自動の取り込みは1件ずつ順に実行し、重なった依頼も捨てない。
    /// 失敗した場合は前回の取り込み結果を残し、その元ファイルを「失敗」と表示する。
    /// </summary>
    private async Task ImportAssetPath(string PathName,bool SelectResult=false,AssetSource?Replace=null,bool RegisteredOnly=false){
        if(this.Game is not{}Game){return;}
        var Token=this.Lifetime.Token;
        var Key=Path.GetFullPath(PathName);
        await this.ImportGate.WaitAsync(Token);
        try{
            if(this.Game!=Game){return;}
            var パスの比べ方=StringComparison.Ordinal;
            if(OperatingSystem.IsWindows()){
                パスの比べ方=StringComparison.OrdinalIgnoreCase;
            }
            var Previous=Replace??this.Workspace.ImportedAssets(Game).FirstOrDefault(Item=>string.Equals(Item.Path,Key,パスの比べ方));
            if(RegisteredOnly&&Previous==null){return;}
            this.SetSourceState(Previous?.Path??Key,"読み取り中");
            this.Status.Text=Path.GetFileName(Key)+" を読み取っています…";
            AssetSource Source;
            try{
                Source=await Task.Run(()=>{
                    if(Previous==null){
                        return this.Workspace.ImportAssetAsync(Game,Key,Token);
                    }else{
                        return this.Workspace.ReplaceAssetSourceAsync(Game,Previous,Key,Token);
                    }
                },Token);
            }catch(OperationCanceledException)when(Token.IsCancellationRequested){
                throw;
            }catch(Exception Error){
                this.SetSourceState(Previous?.Path??Key,"失敗");
                throw new IOException(Path.GetFileName(Key)+" の取り込みに失敗しました。"+Environment.NewLine+Error.Message,Error);
            }
            if(Previous!=null&&Previous.Path!=Source.Path){
                this.SourceStates.Remove(Previous.Path);
                this.PendingReferences.Remove(Previous.Path);
            }
            this.SetSourceState(Source.Path,"最新");
            if(this.Game!=Game){return;}
            this.WatchAssetSources(CheckStale:false);
            var Before=new Dictionary<string,AssetSource>(StringComparer.OrdinalIgnoreCase);
            if(Previous!=null){Before[Source.Path]=Previous;}
            this.CheckImportedReferences(Game,[Source],Before);
            this.RefreshAssetLibrary();
            if(SelectResult&&this.AssetLibraryToggle.IsChecked==true&&Source.Children.FirstOrDefault(CanPlace)is{}Result){
                this.SelectImportedAsset(Source,Result);
            }
            if(this.SelectedEntityBlenderObject is{}Object){this.InspectEntityBlenderObject(Object.Asset.AssetPath);}
            this.Status.Text=$"{Path.GetFileName(Source.Path)} · {Source.Children.Length} 件";
            if(this.PendingReferences.TryGetValue(Source.Path,out var Issues)){
                this.Status.Text+=$" · 確認が必要な参照が {Issues.Length} 件あります（アセット一覧）";
            }
            if(this.ViewportDocument is{}Doc){this.RefreshSceneViewport(Doc,Reload:true);}
            this.Feedback("saved",this.StatusPanel);
        }finally{this.ImportGate.Release();}
    }
    private void AssetDragOver(object Sender,DragEventArgs Args){
        if(this.DraggedAsset!=null&&Args.DataView.Contains(DragAssetFormat)){
            Args.AcceptedOperation=DataPackageOperation.Copy;
            Args.Handled=true;
        }
    }
    private void AssetDrop(object Sender,DragEventArgs Args){
        if(this.DraggedAsset==null||!Args.DataView.Contains(DragAssetFormat)||this.SelectedAsset is not{}Asset||!CanPlace(Asset)){return;}
        Args.Handled=true;
        this.Command(Sender,()=>{
            Point Point=Args.GetPosition(this.NavigationPreview.InputHost);
            var(Origin,Direction,Near,Far)=this.NavigationPreview.PointerRay(Point);
            var Hit=this.SceneGeometry?.PickPosition(Origin,Direction,Near,Far);
            if(Hit==null&&MathF.Abs(Direction.Y)>1e-6f){
                var Distance=-Origin.Y/Direction.Y;
                if(Distance>=Near&&Distance<Far){Hit=Origin+Distance*Direction;}
            }
            if(Hit is not{}Position){throw new InvalidOperationException("地表を指す位置へドロップしてください。");}
            this.PlaceAsset(Asset,Position);
        });
    }
    private void PlaceSelectedAsset(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.SelectedAsset is{}Asset&&CanPlace(Asset)){this.PlaceAsset(Asset,this.SelectedSurfacePosition??Vector3.Zero);}
    });
    private void PlaceAsset(ImportedAsset Asset,Vector3 Position){
        var Scene=this.SceneForEdit();
        var Local=ScenePreviewGeometry.RelativeToSceneRoot(Scene.Text,Position);
        var(Text,Id)=CreateAssetNode(Scene,Asset,Local);
        this.ShowSceneEdit(Scene,Text,Id);
    }
    private static(string Text,string Id)CreateAssetNode(Document Scene,ImportedAsset Asset,Vector3 Local){
        if(Asset.Box is{}Size){
            return SceneEditing.AddGeneratedBox(Scene,Asset.Name,Size,(decimal)Local.X,(decimal)Local.Y,(decimal)Local.Z);
        }else{
            return SceneEditing.AddImportedMesh(Scene,Asset.Name,Asset.AssetPath!,Asset.HasSkin,(decimal)Local.X,(decimal)Local.Y,(decimal)Local.Z);
        }
    }
    private async void PreviewSelectedAsset(object Sender,RoutedEventArgs Args){
        try{
            if(this.Game is not{}Game||this.SelectedAsset is not{}Asset){return;}
            if(Asset.Kind==ImportedAsset.AudioKind&&this.SelectedAssetSource is{}AudioSource){
                var FileName=this.Workspace.ResolveImportedAudio(Game,AudioSource,Asset);
                if(!StudioAudio.PlayFile(FileName)){throw new IOException("WAV の試聴を開始できませんでした。");}
                this.Status.Text=Asset.Name+" を試聴しています。";
                return;
            }
            if(Asset.PreviewImage!=null&&this.SelectedAssetSource is{}Source){
                using var ImageStream=this.Workspace.OpenImportedImage(Game,Source,Asset);
                using var RandomAccess=new Windows.Storage.Streams.InMemoryRandomAccessStream();
                await ImageStream.CopyToAsync(RandomAccess.AsStreamForWrite(),this.Lifetime.Token);
                RandomAccess.Seek(0);
                var ImageSource=new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
                await ImageSource.SetSourceAsync(RandomAccess);
                var Image=new Image{Source=ImageSource,MaxWidth=420,MaxHeight=280};
                await new ContentDialog{Title=Asset.Name,XamlRoot=this.XamlRoot,Content=Image,CloseButtonText="閉じる"}.ShowAsync();
                return;
            }
            if(!CanPlace(Asset)){return;}
            var ModelPath=this.Workspace.GameDirectory(Game);
            var(Text,_)=CreateAssetNode(new Document("preview.json","{\"root\":{\"id\":\"root\"}}",""),Asset,Vector3.Zero);
            var Token=this.Lifetime.Token;
            var Geometry=await Task.Run(()=>ScenePreviewGeometry.Read(Text,ModelPath,null,Token));
            if(Geometry==null||Token.IsCancellationRequested){return;}
            if(Geometry.Vertices.Length==0){throw new InvalidDataException("描画できるメッシュがありません。");}
            var Preview=new CubeViewport{Animate=false,Width=420,Height=280};
            Preview.ShowScene(Geometry.Vertices,Geometry.Center,Geometry.Radius,true,Geometry);
            var Dialog=new ContentDialog{Title=Asset.Name,XamlRoot=this.XamlRoot,Content=Preview.InputHost,CloseButtonText="閉じる"};
            await Dialog.ShowAsync();
        }catch(Exception Error){this.ShowError(Error);}
    }
}
