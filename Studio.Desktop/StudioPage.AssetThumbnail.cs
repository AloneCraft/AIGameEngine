using System.Numerics;
using AIGameEngine.Authoring;
using CSharpGameEngine.Import.Gltf;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Storage.Streams;
using Windows.UI;
using static AIGameEngine.Studio.AssetPreviewDrawing;
using static AIGameEngine.Studio.SkinnedAssetPreview;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage {
    private int ThumbnailVersion;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? ThumbnailAnimation;

    private void ClearAssetThumbnail(){
        this.ThumbnailVersion++;
        this.ThumbnailAnimation?.Stop();
        this.ThumbnailAnimation=null;
        if(this.AssetThumbnail!=null){this.AssetThumbnail.Content=null;}
    }

    private async void LoadAssetThumbnail(AssetSource Source,ImportedAsset Asset){
        this.ClearAssetThumbnail();
        if(this.Game is not { } Game||this.AssetLibraryToggle.IsChecked!=true){return;}
        var Version=this.ThumbnailVersion;
        var Token=this.Lifetime.Token;
        try{
            if(Asset.PreviewImage!=null){
                var Bitmap=await this.ReadThumbnailImage(Game,Source,Asset,ThumbnailWidth,Token);
                if(Version==this.ThumbnailVersion){this.AssetThumbnail.Content=new Image{Source=Bitmap,Height=ThumbnailHeight,Width=ThumbnailWidth};}
                return;
            }
            var Folder=this.Workspace.GameDirectory(Game);
            if(Asset.Kind=="アニメーション"){
                var Animation=await Task.Run(()=>this.ReadThumbnailClip(Game,Folder,Source,Asset,Token),Token);
                if(Version==this.ThumbnailVersion){
                    if(Animation is { } Preview){this.ShowThumbnailClip(Preview);}
                    else{this.AssetThumbnail.Content=new TextBlock{Text="このクリップに対応する骨格がありません。"};}
                }
                return;
            }
            if(!CanPlace(Asset)){return;}
            var Geometry=await ReadThumbnailMesh(Folder,Asset,Token);
            if(Version==this.ThumbnailVersion&&Geometry is {Vertices.Length:>0}){this.AssetThumbnail.Content=MeshThumbnail(Geometry);}
        }catch(OperationCanceledException)when(Token.IsCancellationRequested){
        }catch(Exception Error){
            if(Version==this.ThumbnailVersion){this.AssetThumbnail.Content=new TextBlock{Text="プレビューを読み込めません: "+Error.Message,TextWrapping=TextWrapping.Wrap};}
        }
    }

    private async Task<BitmapImage> ReadThumbnailImage(string Game,AssetSource Source,ImportedAsset Asset,int Width,CancellationToken Token){
        using var File=this.Workspace.OpenImportedImage(Game,Source,Asset);
        using var Cache=new InMemoryRandomAccessStream();
        await File.CopyToAsync(Cache.AsStreamForWrite(),Token);
        Cache.Seek(0);
        var Bitmap=new BitmapImage{DecodePixelWidth=Width};
        await Bitmap.SetSourceAsync(Cache);
        return Bitmap;
    }

    private static Task<ScenePreviewGeometry?> ReadThumbnailMesh(string Folder,ImportedAsset Asset,CancellationToken Token)=>Task.Run(()=>{
        var (Scene,_)=CreateAssetNode(new Document("preview.json","{\"root\":{\"id\":\"root\"}}",""),Asset,Vector3.Zero);
        return ScenePreviewGeometry.Read(Scene,Folder,null,Token);
    });

    private ThumbnailClip? ReadThumbnailClip(string Game,string Folder,AssetSource Source,ImportedAsset Asset,CancellationToken Token){
        foreach(var Mesh in Source.Children.Where(Item=>Item.HasSkin&&Item.AssetPath!=null).DistinctBy(Item=>Item.AssetPath)){
            Token.ThrowIfCancellationRequested();
            var PathName=Mesh.AssetPath!;
            try{this.Workspace.ResolveImportedIdleClip(Game,Source,Asset,PathName);}
            catch(InvalidOperationException){continue;}
            var FileName=System.IO.Path.Combine(Folder,PathName);
            var Clip=GltfImporter.ImportAnimations(FileName).Clips.SingleOrDefault(Item=>Item.Name==Asset.Name);
            var Scene=GltfImporter.ImportScene(FileName).Scene;
            if(Clip==null||Scene==null){continue;}
            if(PrepareThumbnailClip(Scene,Clip) is { } Preview){return Preview;}
        }
        return null;
    }

    private void ShowThumbnailClip(ThumbnailClip Preview){
        var (Canvas,Draw)=CreateThumbnailClip(Preview);
        var Clip=Preview.Clip;
        this.AssetThumbnail.Content=Canvas;
        if(Clip.DurationSeconds<=0){return;}
        var Clock=System.Diagnostics.Stopwatch.StartNew();
        var Timer=this.DispatcherQueue.CreateTimer();
        Timer.Interval=TimeSpan.FromMilliseconds(50);
        Timer.Tick+=(_,_)=>{if(this.Motion.IsChecked==true){Draw((float)(Clock.Elapsed.TotalSeconds%Clip.DurationSeconds));}};
        this.ThumbnailAnimation=Timer;
        Timer.Start();
    }

}
