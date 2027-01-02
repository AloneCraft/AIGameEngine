using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Windows.System;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>中央のタイル。数千個あっても重くならないように、見えている行だけを作る。</summary>
public sealed partial class ContentBrowserPane{
    private const int MostPictures=400;
    /// <summary>これより大きい画像は、縮めるだけで長くかかるので、種類の絵で済ませる。</summary>
    private const long MostPixels=4096L*4096;
    private static readonly double[] TileWidths=[78,104,140];

    private readonly ScrollViewer Scroll=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollMode=ScrollMode.Disabled};
    private readonly Canvas Board=new();
    private readonly TextBlock Empty=new(){Margin=new(12),TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed};
    private readonly Dictionary<int,Button> Shown=[];
    private readonly HashSet<string> Chosen=new(StringComparer.Ordinal);
    private readonly Dictionary<string,ImageSource?> Pictures=new(StringComparer.Ordinal);
    private readonly SemaphoreSlim PictureTurn=new(1,1);
    /// <summary>今の場所と条件で並んでいる物。</summary>
    internal ContentItem[] Items{get;private set;}=[];
    private int PictureVersion;
    private (string Path,long At) LastClick;
    private int Anchor;

    private int TileSize=StudioSettings.ContentTile;
    private double TileWidth=>UiScale.Size(TileWidths[this.TileSize]);
    //絵、色の線 2px、名前 2 行と種類 1 行、上下 1px。
    private double TileHeight=>this.TileWidth+4+UiScale.Line*3;
    private int Columns=>Math.Max(1,(int)((this.Scroll.ActualWidth-12)/(this.TileWidth+UiScale.Gap)));

    private void InitializeTiles(){
        this.Empty.Foreground=Ui.Brush("UiSub");
        var Layers=new Grid{Background=Ui.Brush("UiClear")};
        Layers.Children.Add(this.Board);
        Layers.Children.Add(this.Empty);
        this.Scroll.Content=Layers;
        this.Scroll.ViewChanged+=(_,_)=>{
            this.CancelSlowClick();
            this.Realize();
        };
        this.Scroll.SizeChanged+=(_,_)=>this.Realize(Again:true);
        Layers.Tapped+=(_,Args)=>{
            if(Args.OriginalSource!=Layers&&Args.OriginalSource!=this.Board){return;}
            this.Chosen.Clear();
            this.ShowChosen();
        };
    }

    private void ShowItems(){
        this.CancelSlowClick();
        this.FinishRename(Keep:false);
        ContentItem[] Found;
        if(this.IsCollection(this.Trail.Current,out var Name)){
            var Words=this.Query.Split([' ','　'],StringSplitOptions.RemoveEmptyEntries);
            Found=[..this.Collections.GetValueOrDefault(Name,[]).Select(this.Library.Find).OfType<ContentItem>()
                .Where(Item=>(this.Types.Count==0||this.Types.Contains(Item.Type))&&Words.All(Word=>Item.Name.Contains(Word,StringComparison.OrdinalIgnoreCase)))];
        }else{
            Found=this.Library.List(this.Library.Nearest(this.Trail.Current),this.Query,this.Types,this.ByType,!this.HideFolders);
        }
        this.Items=Found;
        this.Chosen.IntersectWith(Found.Select(static Item=>Item.Path));
        Ui.SetLabel(this.Filter,this.Types.Count==0?T("フィルター","Filter","Filtro","筛选","필터"):T($"フィルター（{this.Types.Count}）",$"Filter ({this.Types.Count})",$"Filtro ({this.Types.Count})",$"筛选（{this.Types.Count}）",$"필터 ({this.Types.Count})"));
        this.Empty.Visibility=Found.Length==0?Visibility.Visible:Visibility.Collapsed;
        this.Empty.Text=this.Query.Length>0||this.Types.Count>0?T("条件に合う物はありません。","Nothing matches.","No hay coincidencias.","没有符合条件的内容。","조건에 맞는 항목이 없습니다."):
            T("ここには何もありません。.blend / .fbx / .glb / .gltf をドロップすると取り込めます。","Nothing here. Drop a .blend / .fbx / .glb / .gltf to import it.","No hay nada aquí. Suelta un .blend / .fbx / .glb / .gltf para importarlo.","这里还没有内容。拖入 .blend / .fbx / .glb / .gltf 即可导入。","아직 아무것도 없습니다. .blend / .fbx / .glb / .gltf를 끌어다 놓으면 가져옵니다.");
        this.Scroll.ChangeView(null,0,null,disableAnimation:true);
        this.ShowCount();
        this.Realize(Again:true);
    }
    private void ShowCount()=>this.Count.Text=this.Chosen.Count==0?T($"{this.Items.Length} アイテム",$"{this.Items.Length} items",$"{this.Items.Length} elementos",$"{this.Items.Length} 项",$"{this.Items.Length}개 항목"):T($"{this.Items.Length} アイテム（{this.Chosen.Count} 選択）",$"{this.Items.Length} items ({this.Chosen.Count} selected)",$"{this.Items.Length} elementos ({this.Chosen.Count} seleccionados)",$"{this.Items.Length} 项（已选 {this.Chosen.Count}）",$"{this.Items.Length}개 항목 ({this.Chosen.Count}개 선택)");

    /// <param name="Again">並びか大きさが変わったので、今あるタイルを作り直す。</param>
    private void Realize(bool Again=false){
        if(this.Scroll.ActualWidth<=0){return;}
        if(Again){
            this.Shown.Clear();
            this.Board.Children.Clear();
        }
        var (Width,Height,Columns)=(this.TileWidth+UiScale.Gap,this.TileHeight+UiScale.Gap,this.Columns);
        this.Board.Height=Math.Ceiling(this.Items.Length/(double)Columns)*Height+8;
        var From=Math.Max(0,(int)(this.Scroll.VerticalOffset/Height)-1)*Columns;
        var To=Math.Min(this.Items.Length,((int)((this.Scroll.VerticalOffset+this.Scroll.ActualHeight)/Height)+2)*Columns);
        foreach(var Index in this.Shown.Keys.Where(Index=>Index<From||Index>=To).ToArray()){
            this.Board.Children.Remove(this.Shown[Index]);
            this.Shown.Remove(Index);
        }
        for(var Index=From;Index<To;Index++){
            if(this.Shown.ContainsKey(Index)){continue;}
            var Tile=this.MakeTile(this.Items[Index],Index);
            Canvas.SetLeft(Tile,6+Index%Columns*Width);
            Canvas.SetTop(Tile,4+Index/Columns*Height);
            this.Shown[Index]=Tile;
            this.Board.Children.Add(Tile);
        }
    }
    private Button MakeTile(ContentItem Item,int Index){
        var Width=this.TileWidth;
        var Look=new Grid();
        Look.RowDefinitions.Add(new(){Height=new(Width)});
        Look.RowDefinitions.Add(new(){Height=new(2)});
        Look.RowDefinitions.Add(new());
        var Picture=new Grid{Background=Ui.Brush(Item.IsFolder?"UiClear":"UiVoid")};
        Picture.Children.Add(new Viewbox{Width=Width*(Item.IsFolder?.86:.46),Child=new UiIcon(Item.IsFolder?"foldertile":Item.Type.Icon){Foreground=Ui.Tint(Item.Type.Color)}});
        Look.Children.Add(Picture);
        var Line=new Border{Background=Item.IsFolder?Ui.Brush("UiClear"):Ui.Tint(Item.Type.Color)};
        SetRow(Line,1);
        Look.Children.Add(Line);
        var Texts=new StackPanel{Padding=new(1)};
        Texts.Children.Add(new TextBlock{Name=NameBlock,Text=Item.Name,FontSize=UiScale.Small,LineHeight=UiScale.Line,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,TextWrapping=TextWrapping.Wrap,MaxLines=2,TextTrimming=TextTrimming.CharacterEllipsis,
            TextAlignment=Item.IsFolder?TextAlignment.Center:TextAlignment.Left});
        if(!Item.IsFolder){
            var Kind=new TextBlock{Text=Item.Type.Name,FontSize=UiScale.Small*.88,LineHeight=UiScale.Line,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,Foreground=Ui.Brush("UiSub"),TextTrimming=TextTrimming.CharacterEllipsis,MaxLines=1};
            Texts.Children.Add(Kind);
        }
        SetRow(Texts,2);
        Look.Children.Add(Texts);
        var Tile=new Button{Style=Ui.Style("UiBare"),Width=Width,Height=this.TileHeight,Content=Look,Tag=Item,CanDrag=!Item.IsFolder,Background=this.TileColor(Item)};
        AutomationProperties.SetName(Tile,Item.Type.Name+" "+Item.Name);
        ToolTipService.SetToolTip(Tile,Item.IsFolder?T($"{Item.Name}\n{Item.Count} 個のファイル",$"{Item.Name}\n{Item.Count} files",$"{Item.Name}\n{Item.Count} archivos",$"{Item.Name}\n{Item.Count} 个文件",$"{Item.Name}\n파일 {Item.Count}개"):$"{Item.Name}\n{Item.Type.Name}\n{ContentLibrary.FileOf(Item.Path)??Item.Path}");
        Tile.Click+=(_,_)=>this.ClickTile(Item,Index);
        Tile.RightTapped+=(_,Args)=>{
            Args.Handled=true;
            if(!this.Chosen.Contains(Item.Path)){this.Choose(Item.Path);}
            this.ShowItemMenu(Tile,Item);
        };
        Tile.DragStarting+=(_,Args)=>{
            this.CancelSlowClick();
            this.Choose(Item.Path);
            if(!this.DragWanted(Item,Args.Data)){Args.Cancel=true;}
        };
        Tile.DropCompleted+=(_,_)=>this.DragEnded();
        if(!Item.IsFolder){this.ShowPicture(Item,Picture,this.PictureVersion);}
        return Tile;
    }
    private Brush TileColor(ContentItem Item)=>Ui.Brush(this.Chosen.Contains(Item.Path)?"UiVioletDim":Item.IsFolder?"UiClear":"UiCell");

    // ---- 選ぶ、開く ----

    private void ClickTile(ContentItem Item,int Index){
        // 続けて 2 回押したら開く。
        var Again=this.LastClick.Path==Item.Path&&Environment.TickCount64-this.LastClick.At<500;
        // 選んである 1 つをもう一度押して、少し待つと名前を変える。
        var WasChosen=this.Chosen.Count==1&&this.Chosen.Contains(Item.Path);
        this.CancelSlowClick();
        this.LastClick=(Item.Path,Environment.TickCount64);
        if(Again){
            this.LastClick=default;
            this.Open(Item);
            return;
        }
        if(IsDown(VirtualKey.Shift)&&this.Anchor<this.Items.Length){
            this.Chosen.Clear();
            for(var At=Math.Min(this.Anchor,Index);At<=Math.Max(this.Anchor,Index);At++){this.Chosen.Add(this.Items[At].Path);}
            this.ShowChosen();
            return;
        }
        this.Anchor=Index;
        if(IsDown(VirtualKey.Control)){
            if(!this.Chosen.Remove(Item.Path)){this.Chosen.Add(Item.Path);}
            this.ShowChosen();
            return;
        }
        this.Choose(Item.Path);
        if(WasChosen){this.StartSlowClick(Item);}
    }
    private void Choose(string Path){
        this.Chosen.Clear();
        this.Chosen.Add(Path);
        this.Anchor=Math.Max(0,Array.FindIndex(this.Items,Item=>Item.Path==Path));
        this.ShowChosen();
    }
    private void ShowChosen(){
        foreach(var Tile in this.Shown.Values){Tile.Background=this.TileColor((ContentItem)Tile.Tag);}
        this.ShowCount();
        this.Picked(this.Selected);
    }
    private void Open(ContentItem Item){
        if(Item.IsFolder){this.Go(Item.Path);}else{this.OpenWanted(Item);}
    }
    private void Reveal(string Path){
        var Index=Array.FindIndex(this.Items,Item=>Item.Path==Path);
        if(Index<0||this.Scroll.ActualHeight<=0){return;}
        var Top=Index/this.Columns*(this.TileHeight+UiScale.Gap);
        if(Top<this.Scroll.VerticalOffset||Top+this.TileHeight>this.Scroll.VerticalOffset+this.Scroll.ActualHeight){
            this.Scroll.ChangeView(null,Top,null,disableAnimation:true);
            this.Scroll.UpdateLayout();
            this.Realize();
        }
    }
    private void FocusTile(int Index){
        this.Reveal(this.Items[Index].Path);
        this.Realize();
        if(this.Shown.TryGetValue(Index,out var Tile)){Tile.Focus(FocusState.Keyboard);}
    }

    // ---- 縮小画像 ----

    private void ForgetPictures(){
        this.PictureVersion++;
        this.Pictures.Clear();
    }
    private async void ShowPicture(ContentItem Item,Grid Place,int Version){
        if(!ReferenceEquals(Item.Type,ContentType.Texture)){return;}
        if(!this.Pictures.TryGetValue(Item.Path,out var Found)){
            await this.PictureTurn.WaitAsync();
            try{
                // 順番を待つ間に、送って見えなくなったか、別のゲームに替わった。
                if(Version!=this.PictureVersion||Place.XamlRoot==null){return;}
                if(!this.Pictures.TryGetValue(Item.Path,out Found)){
                    var Read=this.PictureWanted;
                    var Bytes=await Task.Run(()=>Shrink(Read,Item));
                    if(Version!=this.PictureVersion){return;}
                    if(Bytes!=null){
                        using var Data=new Windows.Storage.Streams.InMemoryRandomAccessStream();
                        await Data.AsStreamForWrite().WriteAsync(Bytes);
                        Data.Seek(0);
                        var Image=new BitmapImage();
                        await Image.SetSourceAsync(Data);
                        Found=Image;
                    }
                    if(this.Pictures.Count>=MostPictures){this.Pictures.Clear();}
                    this.Pictures[Item.Path]=Found;
                }
            }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
                // 縮小画像が作れなくても、種類の絵で見分けられる。同じ画像を何度も読まない。
                this.Pictures[Item.Path]=null;
            }finally{this.PictureTurn.Release();}
        }
        if(Found==null){return;}
        Place.Children.Clear();
        Place.Children.Add(new Image{Source=Found,Stretch=Stretch.Uniform});
    }
    private static byte[]? Shrink(Func<ContentItem,Stream?> Read,ContentItem Item){
        using var Source=Read(Item);
        if(Source==null){return null;}
        using var Codec=SKCodec.Create(Source);
        if(Codec==null||(long)Codec.Info.Width*Codec.Info.Height>MostPixels){return null;}
        using var Full=SKBitmap.Decode(Codec,new SKImageInfo(Codec.Info.Width,Codec.Info.Height,SKColorType.Bgra8888,SKAlphaType.Premul));
        if(Full==null){return null;}
        var Scale=Math.Min(1f,224f/Math.Max(Full.Width,Full.Height));
        using var Small=Full.Resize(new SKImageInfo(Math.Max(1,(int)(Full.Width*Scale)),Math.Max(1,(int)(Full.Height*Scale)),SKColorType.Bgra8888,SKAlphaType.Premul),new SKSamplingOptions(SKFilterMode.Linear,SKMipmapMode.Linear));
        using var Image=SKImage.FromBitmap(Small);
        using var Png=Image.Encode(SKEncodedImageFormat.Png,100);
        return Png.ToArray();
    }
}
