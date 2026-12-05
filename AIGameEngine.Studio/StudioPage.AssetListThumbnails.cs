using System.Diagnostics;
using AIGameEngine.Authoring;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using static AIGameEngine.Studio.AssetPreviewDrawing;
using static AIGameEngine.Studio.SkinnedAssetPreview;
namespace AIGameEngine.Studio;
public sealed partial class StudioPage{
    private sealed class AssetListThumbnail(Button Row,ContentControl Host,string Game,AssetSource Source,ImportedAsset Asset){
        internal Button Row{get;}=Row;
        internal ContentControl Host{get;}=Host;
        internal string Game{get;}=Game;
        internal AssetSource Source{get;}=Source;
        internal ImportedAsset Asset{get;}=Asset;
        internal bool Requested{get;set;}
        internal Action<float>?Draw{get;set;}
        internal float Duration{get;set;}
    }
    private readonly List<AssetListThumbnail>ListThumbnails=[];
    private readonly Stopwatch ListPlaybackClock=Stopwatch.StartNew();
    private CancellationTokenSource?ListThumbnailLoad;
    private DispatcherQueueTimer?ListPlayback;
    private(double Offset,double Height)ListViewport;
    private AssetListThumbnail[]VisibleClips=[];
    private bool ListThumbnailQueued;
    private bool ListThumbnailLoading;
    private Button CreateAssetRow(string Game,AssetSource Source,ImportedAsset Asset,string Label){
        var Title=new TextBlock{Text=Label,FontSize=this.ContentTextSize,VerticalAlignment=VerticalAlignment.Center,
            CharacterSpacing=-50,TextTrimming=TextTrimming.CharacterEllipsis};
        var Row=new Button{Content=Title,CanDrag=CanPlace(Asset),MinHeight=0,Padding=new Thickness(1),FontSize=this.ContentTextSize,
            HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch};
        AutomationProperties.SetName(Row,Label);
        ToolTipService.SetToolTip(Row,Label);
        if(!CanPlace(Asset)&&Asset.PreviewImage==null&&Asset.Kind!="アニメーション"){return Row;}
        var Host=new ContentControl{Width=62,Height=32,IsHitTestVisible=false,
            HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        AutomationProperties.SetHelpText(Host,"プレビューの読み込み待ち");
        var Content=new Grid{ColumnSpacing=1};
        Content.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        Content.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        Content.Children.Add(Host);
        Grid.SetColumn(Title,1);
        Content.Children.Add(Title);
        Row.Content=Content;
        this.ListThumbnails.Add(new(Row,Host,Game,Source,Asset));
        Row.Loaded+=(_,_)=>this.QueueListThumbnails();
        return Row;
    }
    private void AssetListViewChanged(object Sender,ScrollViewerViewChangedEventArgs Args)=>this.QueueListThumbnails();
    private void AssetListSizeChanged(object Sender,SizeChangedEventArgs Args)=>this.QueueListThumbnails();
    private void ClearListThumbnails(){
        this.ListThumbnailLoad?.Cancel();
        this.ListThumbnailLoad?.Dispose();
        this.ListThumbnailLoad=null;
        this.ListPlayback?.Stop();
        this.VisibleClips=[];
        this.ListThumbnails.Clear();
    }
    private void QueueListThumbnails(){
        if(this.ListThumbnailQueued||this.Lifetime.IsCancellationRequested){return;}
        this.ListThumbnailQueued=this.DispatcherQueue.TryEnqueue(()=>{
            this.ListThumbnailQueued=false;
            this.UpdateListThumbnails();
        });
    }
    private void UpdateListThumbnails(){
        if(this.AssetListScroll==null||this.AssetLibraryToggle.IsChecked!=true||this.Lifetime.IsCancellationRequested){return;}
        this.ListViewport=(this.AssetListScroll.VerticalOffset,this.AssetListScroll.ActualHeight);
        var Visible=this.ListThumbnails.Where(Thumbnail=>this.IsVisibleInAssetList(Thumbnail.Row)).ToArray();
        this.VisibleClips=Visible.Where(Thumbnail=>Thumbnail.Draw!=null&&Thumbnail.Duration>0).ToArray();
        this.StartListPlayback();
        if(!this.ListThumbnailLoading&&Visible.FirstOrDefault(Thumbnail=>!Thumbnail.Requested)is{}Next){
            this.ListThumbnailLoad??=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
            this.LoadListThumbnail(Next,this.ListThumbnailLoad.Token);
        }
    }
    private void StartListPlayback(){
        if(this.ListPlayback==null){
            this.ListPlayback=this.DispatcherQueue.CreateTimer();
            this.ListPlayback.Interval=TimeSpan.FromMilliseconds(67);
            this.ListPlayback.Tick+=(_,_)=>{
                var Current=(this.AssetListScroll.VerticalOffset,this.AssetListScroll.ActualHeight);
                if(Current!=this.ListViewport){this.UpdateListThumbnails();}
                if(this.Motion.IsChecked!=true){return;}
                var Time=this.ListPlaybackClock.Elapsed.TotalSeconds;
                foreach(var Clip in this.VisibleClips){Clip.Draw?.Invoke((float)(Time%Clip.Duration));}
            };
        }
        if(!this.ListPlayback.IsRunning){this.ListPlayback.Start();}
    }
    private bool IsVisibleInAssetList(Button Row){
        if(!Row.IsLoaded||Row.ActualHeight<=0||this.AssetListScroll.ActualHeight<=0){return false;}
        var Top=0d;
        for(DependencyObject?Parent=Row;Parent!=null&&Parent!=this.AssetTree;Parent=VisualTreeHelper.GetParent(Parent)){
            if(Parent is UIElement{Visibility:Visibility.Collapsed}||Parent is Expander{IsExpanded:false}){return false;}
            if(Parent is FrameworkElement Element){Top+=LayoutInformation.GetLayoutSlot(Element).Y;}
        }
        var Offset=this.AssetListScroll.VerticalOffset;
        return Top<Offset+this.AssetListScroll.ActualHeight&&Top+Row.ActualHeight>Offset;
    }
    private async void LoadListThumbnail(AssetListThumbnail Thumbnail,CancellationToken Token){
        this.ListThumbnailLoading=true;
        Thumbnail.Requested=true;
        AutomationProperties.SetHelpText(Thumbnail.Host,"プレビューを読み込み中");
        try{
            var Asset=Thumbnail.Asset;
            UIElement?View=null;
            if(Asset.PreviewImage!=null){
                var Bitmap=await this.ReadThumbnailImage(Thumbnail.Game,Thumbnail.Source,Asset,62,Token);
                View=new Image{Source=Bitmap};
            }else{
                var Folder=this.Workspace.GameDirectory(Thumbnail.Game);
                if(Asset.Kind=="アニメーション"){
                    var Animation=await Task.Run(()=>this.ReadThumbnailClip(Thumbnail.Game,Folder,Thumbnail.Source,Asset,Token),Token);
                    if(Animation is{}Preview&&!Token.IsCancellationRequested){
                        var(Canvas,Draw)=CreateThumbnailClip(Preview,72);
                        View=new Viewbox{Child=Canvas};
                        Thumbnail.Draw=Draw;
                        Thumbnail.Duration=Preview.Clip.DurationSeconds;
                    }
                }else{
                    var Geometry=await ReadThumbnailMesh(Folder,Asset,Token);
                    if(Geometry==null){return;}
                    if(Geometry.Vertices.Length>0&&!Token.IsCancellationRequested){View=new Viewbox{Child=MeshThumbnail(Geometry,96)};}
                }
            }
            if(!Token.IsCancellationRequested){
                Thumbnail.Host.Content=View;
                string 選んだ値;
                if(View==null){
                    選んだ値="プレビューを表示できる形状がありません。";
                }else{
                    選んだ値="";
                }
                AutomationProperties.SetHelpText(Thumbnail.Host,選んだ値);
            }
        }catch(OperationCanceledException)when(Token.IsCancellationRequested){
        }catch(Exception Error){
            if(!Token.IsCancellationRequested){
                var Message="プレビューを読み込めません: "+Error.Message;
                ToolTipService.SetToolTip(Thumbnail.Host,Message);
                AutomationProperties.SetHelpText(Thumbnail.Host,Message);
            }
        }finally{
            this.ListThumbnailLoading=false;
            this.QueueListThumbnails();
        }
    }
}
