using System.Diagnostics;
using AIGameEngine.Import.Gltf;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
namespace AIGameEngine.Studio;
public sealed partial class BrowserFilesPane{
    private sealed class ContentThumbnail(ContentControl Host,string Path){
        internal ContentControl Host{get;}=Host;
        internal string Path{get;}=Path;
        internal bool Requested{get;set;}
        internal Action<float>?Draw{get;set;}
        internal float Duration{get;set;}
    }
    private readonly Dictionary<Grid,ContentThumbnail>ContentThumbnails=[];
    private ScrollViewer?ThumbnailScroll;
    private DispatcherQueueTimer?ThumbnailPlayback;
    private readonly Stopwatch ThumbnailClock=new();
    private ContentThumbnail[]VisibleThumbnails=[];
    private bool ThumbnailQueued;
    private bool ThumbnailLoading;
    private void ThumbnailRowLoaded(object Sender,RoutedEventArgs Args){
        var Row=(Grid)Sender;
        if(this.ThumbnailScroll==null){
            for(var Parent=VisualTreeHelper.GetParent(Row);Parent!=null;Parent=VisualTreeHelper.GetParent(Parent)){
                if(Parent is not ScrollViewer Scroll){continue;}
                this.ThumbnailScroll=Scroll;
                Scroll.ViewChanged+=(_,_)=>this.QueueContentThumbnails();
                Scroll.SizeChanged+=(_,_)=>this.QueueContentThumbnails();
                break;
            }
        }
        this.SetThumbnailRow(Row);
    }
    private void ThumbnailRowUnloaded(object Sender,RoutedEventArgs Args){
        this.ContentThumbnails.Remove((Grid)Sender);
        this.QueueContentThumbnails();
    }
    private void ThumbnailRowChanged(FrameworkElement Sender,DataContextChangedEventArgs Args){
        var Row=(Grid)Sender;
        if(Row.Children.Count==0){return;}
        if(Row.IsLoaded){this.SetThumbnailRow(Row);}else if(Row.Children[0]is ContentControl Host){
            if(Args.NewValue is string Path&&IsVisualAsset(Path)){
                Host.Visibility=Visibility.Visible;
            }else{
                Host.Visibility=Visibility.Collapsed;
            }
        }
    }
    private void ThumbnailRowSizeChanged(object Sender,SizeChangedEventArgs Args)=>this.QueueContentThumbnails();
    private void SetThumbnailRow(Grid Row){
        var Host=(ContentControl)Row.Children[0];
        this.ContentThumbnails.Remove(Row);
        Host.Content=null;
        ToolTipService.SetToolTip(Host,null);
        bool Preview=Row.DataContext is string Path&&IsVisualAsset(Path);
        if(Preview){
            Host.Visibility=Visibility.Visible;
        }else{
            Host.Visibility=Visibility.Collapsed;
        }
        if(Preview){this.ContentThumbnails.Add(Row,new(Host,(string)Row.DataContext));}
        this.QueueContentThumbnails();
    }
    private void ThumbnailMotionChanged(object Sender,RoutedEventArgs Args)=>this.QueueContentThumbnails();
    private void QueueContentThumbnails(){
        if(this.ThumbnailQueued){return;}
        this.ThumbnailQueued=this.DispatcherQueue.TryEnqueue(()=>{
            this.ThumbnailQueued=false;
            this.UpdateContentThumbnails();
        });
    }
    private void UpdateContentThumbnails(){
        if(this.ContentWorkspaceVisible&&this.ThumbnailScroll is{ActualHeight:>0}Scroll){
            this.VisibleThumbnails=this.ContentThumbnails.Where(Pair=>IsVisible(Pair.Key,Scroll)).Select(Pair=>Pair.Value).ToArray();
        }else{
            this.VisibleThumbnails=[];
        }
        if(this.ThumbnailMotion?.IsChecked==true&&this.VisibleThumbnails.Any(Thumbnail=>Thumbnail.Draw!=null&&Thumbnail.Duration>0)){
            if(this.ThumbnailPlayback==null){
                this.ThumbnailPlayback=this.DispatcherQueue.CreateTimer();
                this.ThumbnailPlayback.Interval=TimeSpan.FromMilliseconds(67);
                this.ThumbnailPlayback.Tick+=(_,_)=>{
                    var Time=this.ThumbnailClock.Elapsed.TotalSeconds;
                    foreach(var Thumbnail in this.VisibleThumbnails){
                        if(Thumbnail.Duration>0){Thumbnail.Draw?.Invoke((float)(Time%Thumbnail.Duration));}
                    }
                };
            }
            this.ThumbnailClock.Start();
            if(!this.ThumbnailPlayback.IsRunning){this.ThumbnailPlayback.Start();}
        }else{
            this.ThumbnailPlayback?.Stop();
            this.ThumbnailClock.Stop();
        }
        if(!this.ThumbnailLoading&&this.VisibleThumbnails.FirstOrDefault(Thumbnail=>!Thumbnail.Requested)is{}Next){
            _=this.LoadContentThumbnail(Next);
        }
    }
    private static bool IsVisible(Grid Row,ScrollViewer Scroll){
        if(!Row.IsLoaded||Row.ActualHeight<=0){return false;}
        var Top=0d;
        for(DependencyObject?Parent=Row;Parent!=null;Parent=VisualTreeHelper.GetParent(Parent)){
            if(Parent is ItemsStackPanel){
                return Top<Scroll.VerticalOffset+Scroll.ViewportHeight&&Top+Row.ActualHeight>Scroll.VerticalOffset;
            }
            if(Parent==Scroll){return false;}
            if(Parent is FrameworkElement Element){Top+=LayoutInformation.GetLayoutSlot(Element).Y;}
        }
        return false;
    }
    private async Task LoadContentThumbnail(ContentThumbnail Thumbnail){
        this.ThumbnailLoading=true;
        Thumbnail.Requested=true;
        try{
            UIElement View;
            if(Thumbnail.Path.EndsWith(".glb",StringComparison.OrdinalIgnoreCase)){
                var Bytes=await BrowserProjectStorage.ReadModel(Thumbnail.Path,Thumbnail:true)??throw new FileNotFoundException("素材が見つかりません。",Thumbnail.Path);
                if(!this.ContentThumbnails.ContainsValue(Thumbnail)){return;}
                using var Stream=new MemoryStream(Bytes,writable:false);
                var(Result,Animations)=GltfImporter.ImportGlbAsset(Stream);
                var Scene=Result.Scene??throw new InvalidDataException("GLB を読み込めません。");
                var Clip=Animations.Clips.FirstOrDefault(Clip=>SkinnedAssetPreview.HasCompatibleSkin(Scene,Clip));
                if(Clip!=null&&SkinnedAssetPreview.PrepareThumbnailClip(Scene,Clip)is{}Preview){
                    var(Canvas,Draw)=SkinnedAssetPreview.CreateThumbnailClip(Preview,72);
                    View=new Viewbox{Child=Canvas};
                    Thumbnail.Draw=Draw;
                    Thumbnail.Duration=Clip.DurationSeconds;
                }else{
                    View=new Viewbox{Child=AssetPreviewDrawing.MeshThumbnail(ReadContentGeometry(Scene),72)};
                }
            }else{
                View=new Image{Source=await ReadContentBitmap(Thumbnail.Path,62)};
            }
            if(this.ContentThumbnails.ContainsValue(Thumbnail)){Thumbnail.Host.Content=View;}
        }catch(Exception Error){
            if(this.ContentThumbnails.ContainsValue(Thumbnail)){ToolTipService.SetToolTip(Thumbnail.Host,Error.Message);}
        }finally{
            this.ThumbnailLoading=false;
            this.QueueContentThumbnails();
        }
    }
}
