using AIGameEngine.Authoring;
using AIGameEngine.Import.Gltf;
using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;
namespace AIGameEngine.Studio;
public sealed partial class BrowserFilesPane{
    private int ContentPreviewVersion;
    private ImportedScene?ContentModel;
    private Action<float>?ContentClipDraw;
    private float ContentClipDuration;
    private readonly Stopwatch ContentClipClock=new();
    private DispatcherQueueTimer?ContentClipTimer;
    private bool ContentWorkspaceVisible;
    private static bool IsAudioAsset(string Path)=>Path.EndsWith(".wav",StringComparison.OrdinalIgnoreCase);
    private static bool IsVisualAsset(string Path)=>System.IO.Path.GetExtension(Path).ToLowerInvariant()is
        ".glb"or".png"or".jpg"or".jpeg"or".webp";
    private static bool IsPreviewAsset(string Path)=>IsVisualAsset(Path)||IsAudioAsset(Path);
    private async void ImportPreviewAsset(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        var Project=this.Current?.Path.Split('/').FirstOrDefault();
        if(!this.Paths.Contains(Project+"/game.json",StringComparer.Ordinal)){Project=null;}
        if(await BrowserProjectStorage.ImportPreviewFile(this.TargetPath.Text.Trim(),Project)is not{}Path){return;}
        this.ProjectTab=ProjectView.Assets;
        this.Search.Text="";
        await this.Refresh();
        this.Files.SelectedItem=Path;
        this.SetRightView(RightView.Details);
        this.Status.Text="素材を取り込みました。";
    });
    private async void ContentSelectionChanged(object Sender,SelectionChangedEventArgs Args){
        this.UpdateRightView();
        if(this.Initialized){BrowserProjectStorage.StopAudioPreview();}
        var Version=++this.ContentPreviewVersion;
        this.ResetContentClip();
        this.ContentModel=null;
        this.ContentClip.ItemsSource=null;
        this.ContentClipTools.Visibility=Visibility.Collapsed;
        this.ContentAudioTools.Visibility=Visibility.Collapsed;
        this.ContentPreview.Content=null;
        this.ContentPreviewPane.Visibility=Visibility.Collapsed;
        var Path=this.Files.SelectedItem as string;
        var Asset=Path!=null&&IsPreviewAsset(Path);
        this.Open.IsEnabled=this.Initialized&&!this.Busy&&Path!=null&&!Asset;
        this.UpdatePlaceModelButton(this.Initialized&&!this.Busy);
        if(!Asset||Path==null){return;}
        this.ContentPreviewTitle.Text=System.IO.Path.GetFileName(Path);
        this.ContentPreviewStatus.Text="読み込んでいます…";
        this.ContentPreviewPane.Visibility=Visibility.Visible;
        try{
            if(IsAudioAsset(Path)){
                this.ContentPreviewStatus.Text=$"WAV · {Path}";
                this.ContentAudioTools.Visibility=Visibility.Visible;
            }else if(Path.EndsWith(".glb",StringComparison.OrdinalIgnoreCase)){
                var Bytes=await BrowserProjectStorage.ReadModel(Path,Thumbnail:true);
                if(Version!=this.ContentPreviewVersion){return;}
                if(Bytes==null){throw new FileNotFoundException("素材が見つかりません。",Path);}
                using var Stream=new MemoryStream(Bytes,writable:false);
                var(Scene,Animations)=GltfImporter.ImportGlbAsset(Stream);
                var Imported=Scene.Scene??throw new InvalidDataException("GLB を読み込めません。");
                var Clips=Animations.Clips.Where(Clip=>SkinnedAssetPreview.HasCompatibleSkin(Imported,Clip)).ToArray();
                if(Clips.Length>0){
                    this.ContentModel=Imported;
                    this.ContentClipTools.Visibility=Visibility.Visible;
                    this.ContentClip.ItemsSource=Clips.Select(Clip=>new ComboBoxItem{Content=Clip.Name,Tag=Clip}).ToArray();
                    this.ContentClip.SelectedIndex=0;
                    return;
                }
                var Geometry=ReadContentGeometry(Imported);
                this.ContentPreview.Content=AssetPreviewDrawing.MeshThumbnail(Geometry,96);
                this.ContentPreviewStatus.Text=$"GLB · {Geometry.Vertices.Length/(3*ScenePreviewGeometry.VertexStride):N0} 三角形";
            }else{
                var Bitmap=await ReadContentBitmap(Path,AssetPreviewDrawing.ThumbnailWidth);
                if(Version!=this.ContentPreviewVersion){return;}
                this.ContentPreview.Content=new Image{Source=Bitmap,Width=AssetPreviewDrawing.ThumbnailWidth,
                    Height=AssetPreviewDrawing.ThumbnailHeight,HorizontalAlignment=HorizontalAlignment.Left};
                this.ContentPreviewStatus.Text=System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant();
            }
        }catch(Exception Error){
            if(Version==this.ContentPreviewVersion){this.ContentPreviewStatus.Text=Error.Message;}
        }
    }
    private async void PlayContentAudio(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(this.Files.SelectedItem is not string Path||!IsAudioAsset(Path)){return;}
        if(await BrowserProjectStorage.PlayAudioPreview(Path)&&Equals(this.Files.SelectedItem,Path)){
            this.Status.Text=System.IO.Path.GetFileName(Path)+" を試聴しています。";
        }
    });
    private void StopContentAudio(object Sender,RoutedEventArgs Args){
        BrowserProjectStorage.StopAudioPreview();
        this.Status.Text="試聴を停止しました。";
    }
    private async void CopyContentAudioReference(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(this.Files.SelectedItem is not string Path||!IsAudioAsset(Path)){return;}
        await BrowserProjectStorage.CopyAudioReference(Path);
        this.Status.Text="型付きの C# 音声参照をコピーしました。";
    });
    private void UpdatePlaceModelButton(bool Ready){
        var CanPlace=this.IsScene&&this.Files.SelectedItem is string Path&&Path.EndsWith(".glb",StringComparison.OrdinalIgnoreCase);
        if(CanPlace){
            this.PlaceModel.Visibility=Visibility.Visible;
        }else{
            this.PlaceModel.Visibility=Visibility.Collapsed;
        }
        this.PlaceModel.IsEnabled=CanPlace&&Ready;
    }
    private async void PlaceContentModel(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(!this.IsScene||this.Files.SelectedItem is not string Source||!Source.EndsWith(".glb",StringComparison.OrdinalIgnoreCase)){return;}
        var Draft=this.SceneDraft();
        var Bytes=await BrowserProjectStorage.ReadModel(Source)??throw new FileNotFoundException("素材が見つかりません。",Source);
        using var Stream=new MemoryStream(Bytes,writable:false);
        var Model=GltfImporter.ImportGlbScene(Stream).Scene??throw new InvalidDataException("GLB を読み込めません。");
        if(!Model.Nodes.Any(Node=>Node.MeshIndex!=null)){throw new InvalidDataException("GLB に配置できるメッシュがありません。");}
        var Prefix=SceneProjectPrefix(Draft.Path);
        var Name=System.IO.Path.GetFileNameWithoutExtension(Source);
        var HasSkin=Model.Nodes.Any(Node=>Node.MeshIndex!=null&&Node.SkinIndex!=null);
        var Copy=!Source.StartsWith(Prefix+"Assets/",StringComparison.Ordinal);
        string Relative;
        if(Copy){
            Relative=$"Assets/Imported/{Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Bytes))}.glb";
        }else{
            Relative=Source[Prefix.Length..];
        }
        var(Text,Id)=SceneEditing.AddImportedMesh(Draft,Name,Relative,HasSkin,0,0,0);
        if(Copy){
            // 元ファイルが変化しても、シーンは検証済みのバイト列を参照する。
            await BrowserProjectStorage.SaveModelCopy(Prefix+Relative,Bytes);
        }
        this.SetSceneDraft(Draft,Text,Id);
        if(this.LastPreviewPath==Draft.Path){this.PreviewModels[Relative]=Model;}
        this.SceneMode.IsChecked=true;
        this.UpdateRightView();
        this.LoadHierarchy(Id);
        this.RefreshEditedScenePreview();
        this.Status.Text=$"{Name} を配置しました。シーンを保存してください。";
    });
    internal void SetContentWorkspaceVisible(bool Visible){
        this.ContentWorkspaceVisible=Visible;
        if(!Visible&&this.Initialized){BrowserProjectStorage.StopAudioPreview();}
        this.UpdateContentPlayback();
        this.QueueContentThumbnails();
    }
    private static ScenePreviewGeometry ReadContentGeometry(ImportedScene Scene){
        var(Sketch,_)=SceneEditing.AddImportedMesh(new Document("preview.json","{\"root\":{\"id\":\"root\"}}",""),
            "Preview","Preview.glb",false,0,0,0);
        var Geometry=ScenePreviewGeometry.Read(Sketch,_=>Scene);
        if(Geometry.Vertices.Length==0){throw new InvalidDataException("表示できるメッシュがありません。");}
        return Geometry;
    }
    private static async Task<BitmapImage>ReadContentBitmap(string Path,int Width){
        var Bytes=await BrowserProjectStorage.ReadImage(Path)??throw new FileNotFoundException("素材が見つかりません。",Path);
        using var Stream=new InMemoryRandomAccessStream();
        await Stream.AsStreamForWrite().WriteAsync(Bytes);
        Stream.Seek(0);
        var Bitmap=new BitmapImage{DecodePixelWidth=Width};
        await Bitmap.SetSourceAsync(Stream);
        return Bitmap;
    }
    private void ChangeContentClip(object Sender,SelectionChangedEventArgs Args){
        this.ResetContentClip();
        if(this.ContentModel is not{}Scene||this.ContentClip.SelectedItem is not ComboBoxItem{Tag:ImportedAnimationClip Clip}){return;}
        try{
            if(SkinnedAssetPreview.PrepareThumbnailClip(Scene,Clip)is not{}Preview){return;}
            var(Canvas,Draw)=SkinnedAssetPreview.CreateThumbnailClip(Preview,96);
            this.ContentPreview.Content=Canvas;
            this.ContentPreviewStatus.Text=$"{Clip.DurationSeconds:0.##} 秒";
            this.ContentClipDraw=Draw;
            this.ContentClipDuration=Clip.DurationSeconds;
            this.UpdateContentPlayback();
        }catch(Exception Error){this.ContentPreviewStatus.Text=Error.Message;}
    }
    private void ToggleContentPlayback(object Sender,RoutedEventArgs Args){
        var Button=(ToggleButton)Sender;
        if(Button.IsChecked==true){
            Button.Content="一時停止";
        }else{
            Button.Content="再生";
        }
        this.UpdateContentPlayback();
    }
    private void UpdateContentPlayback(){
        if(!this.ContentWorkspaceVisible||this.ContentClipDraw==null||this.ContentClipDuration<=0||this.ContentPlay?.IsChecked!=true){
            this.ContentClipTimer?.Stop();
            this.ContentClipClock.Stop();
            return;
        }
        if(this.ContentClipTimer==null){
            this.ContentClipTimer=this.DispatcherQueue.CreateTimer();
            this.ContentClipTimer.Interval=TimeSpan.FromMilliseconds(67);
            this.ContentClipTimer.Tick+=(_,_)=>this.ContentClipDraw?.Invoke((float)(this.ContentClipClock.Elapsed.TotalSeconds%this.ContentClipDuration));
        }
        this.ContentClipClock.Start();
        if(!this.ContentClipTimer.IsRunning){this.ContentClipTimer.Start();}
    }
    private void ResetContentClip(){
        this.ContentClipTimer?.Stop();
        this.ContentClipClock.Reset();
        this.ContentClipDraw=null;
        this.ContentClipDuration=0;
    }
}
