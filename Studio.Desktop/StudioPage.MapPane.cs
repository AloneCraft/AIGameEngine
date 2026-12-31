using System.Runtime.InteropServices.WindowsRuntime;
using AIGameEngine.Maps;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Windows.System;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private MapPane? MapEditor;

    private void OpenMapEditor(object Sender,RoutedEventArgs Args){
        if(this.Game is not {} Name){this.Status.Text="ゲームを開いてください。";return;}
        this.MapEditor??=new MapPane();
        this.MapContent.Content=this.MapEditor;
        this.ShowSheet(this.MapSheet);
        try{
            this.MapEditor.Open(this.Workspace.GameDirectory(Name));
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException){
            this.Status.Text="地図を開けませんでした。"+Error.Message;
        }
    }

    // ---- 保存していない物があるときの、ゲームの切り替えと、窓を閉じる操作 ----

    /// <summary>選び終わるまで待たせている操作。<c>Go</c> は、できたときに真を返す。</summary>
    private sealed record MapAsk(string Before,string Verb,string Cancelled,Func<bool> Go);
    private MapAsk? WaitingAsk;
    /// <summary>「破棄して」を選んだ物。待たせた操作ができた後に捨てる。</summary>
    private readonly List<UnsavedWork> Dropped=[];

    private bool AskBeforeSwitch(string Name)=>this.AskUnsaved(new($"「{Name}」へ切り替える","切り替える","ゲームを切り替えませんでした。",()=>this.SwitchGame(Name)));
    /// <summary>窓を閉じてよいときは真。保存していない変更があれば、閉じずに、どうするかを選ばせる。</summary>
    internal bool ConfirmClose()=>!this.AskUnsaved(new("Studio を閉じる","閉じる","Studio を閉じませんでした。",this.CloseNow))&&this.TrySaveOnClose();
    /// <summary>確認を済ませた後に閉じる。地図の保存していない変更は捨てる。</summary>
    private bool CloseNow(){
        if(!this.TrySaveOnClose()){return false;}
        //閉じる途中で「閉じる前」の知らせがもう一度来ても、同じことを尋ねない。
        this.MapEditor?.Close();
        this.LookPane.DiscardUnsaved();
        this.CloseHost();
        return true;
    }
    private bool AskUnsaved(MapAsk Ask){
        if(this.PendingWork() is not {} Work){return false;}
        this.WaitingAsk=Ask;
        this.MapAskTitle.Text="保存していない"+Work.Kind;
        this.MapAskText.Text=$"「{this.Game}」の{Work.What}に、保存していない変更があります。{Ask.Before}前に、どうするかを選んでください。";
        Ui.SetLabel(this.MapAskDiscard,"破棄して"+Ask.Verb);
        Ui.SetLabel(this.MapAskSave,"保存して"+Ask.Verb);
        this.CloseMenus();
        this.MapAskLayer.Visibility=Visibility.Visible;
        this.MapAskCancel.Focus(FocusState.Programmatic);
        return true;
    }
    private void SaveMapAndGo(object Sender,RoutedEventArgs Args){
        if(this.WaitingAsk is not {} Ask||this.PendingWork() is not {} Work){return;}
        if(Work.Save() is {} Reason){
            //保存できない理由を見せたまま、破棄するか、やめるかを選べるようにする。
            this.MapAskText.Text=Reason;
            return;
        }
        this.CloseMapAsk();
        this.GoAfterAsk(Ask);
    }
    private void DiscardMapAndGo(object Sender,RoutedEventArgs Args){
        if(this.WaitingAsk is not {} Ask||this.PendingWork() is not {} Work){return;}
        this.CloseMapAsk();
        this.Dropped.Add(Work);
        this.GoAfterAsk(Ask);
    }
    /// <summary>まだ尋ねていない物があれば続けて尋ね、なければ待たせた操作をする。</summary>
    private void GoAfterAsk(MapAsk Ask){
        if(this.AskUnsaved(Ask)){return;}
        //できなかったときは元のゲームに残るので、変更も残す。
        if(Ask.Go()){
            foreach(var Work in this.Dropped){Work.Discard();}
        }
        this.Dropped.Clear();
        this.FocusAfterMapAsk();
    }
    private void CancelMapAsk(object Sender,RoutedEventArgs Args)=>this.CancelMapAsk();
    private void CancelMapAsk(){
        if(this.WaitingAsk is not {} Ask){return;}
        this.CloseMapAsk();
        this.Dropped.Clear();
        this.Status.Text=Ask.Cancelled+"保存していない変更は残っています。";
        this.FocusAfterMapAsk();
    }
    private void MapAskKeyDown(object Sender,KeyRoutedEventArgs Args){
        if(Args.Key==VirtualKey.Escape){Args.Handled=true;this.CancelMapAsk();}
    }
    private void CloseMapAsk(){
        this.WaitingAsk=null;
        this.MapAskLayer.Visibility=Visibility.Collapsed;
    }
    private void FocusAfterMapAsk(){
        if(this.ReviewLayer.Visibility==Visibility.Visible){this.RejectReviewButton.Focus(FocusState.Programmatic);}
        else if(this.OpenSheet is {} Sheet){(FocusManager.FindFirstFocusableElement(Sheet) as Control)?.Focus(FocusState.Programmatic);}
        else if(this.AtHome){this.Home.FocusFirst();}
        else{this.FocusNodes();}
    }
}

/// <summary>
/// マス目の地図（<c>.cgemap</c>）を編集する。編集の操作と歩きの規則はエンジンの <see cref="TileMapEditing"/> と
/// <see cref="GridWalk"/> が持つので、ここは見せ方と入力だけ。
/// </summary>
internal sealed class MapPane:UserControl{
    private enum Tool{Paint,Erase,Fill,Close,Allow,Automatic,Event,Walk}
    private static readonly (Tool Tool,string Icon,string Label,string FullLabel)[] Tools=[
        (Tool.Paint,"brush","塗る","塗る"),(Tool.Erase,"trash","消す","消す"),(Tool.Fill,"fill","塗潰し","塗りつぶす"),
        (Tool.Close,"lock","通行不可","通れなくする"),(Tool.Allow,"unlock","通行可","通れるようにする"),(Tool.Automatic,"cube","自動判定","タイル任せ"),
        (Tool.Event,"spark","出来事","出来事と出入口"),(Tool.Walk,"walk","試歩","歩いて試す"),
    ];
    //選択肢の並びは列挙型の値の順。
    private static readonly string[] KindLabels=["話す","宝箱","出入口","目印"],FacingLabels=["下","上","左","右"];
    private readonly ComboBox Maps=new(){MinWidth=180},Kind=new(),EventTile=new(),ToMap=new(){MinWidth=140},Facing=new();
    private readonly TextBox NewName=new(){PlaceholderText="新しい地図の名前",Width=220},EventId=new(){PlaceholderText="event_01"},EventName=new(){PlaceholderText="名前"},
        EventText=new(){PlaceholderText="空の行で窓を分ける",AcceptsReturn=true,MinHeight=110,TextWrapping=TextWrapping.Wrap},EventTag=new(){PlaceholderText="宿・道具屋・金:150 など"};
    private readonly NumberBox NewWidth=new(){Value=24,Minimum=1,Maximum=TileMapDocument.MaximumSize,MinWidth=72},NewHeight=new(){Value=20,Minimum=1,Maximum=TileMapDocument.MaximumSize,MinWidth=72},
        ToX=new(){Minimum=0,Value=0},ToY=new(){Minimum=0,Value=0};
    private readonly CheckBox Solid=new(){Content="歩いて入れない"};
    private readonly StackPanel Palette=new(){Spacing=UiScale.Gap},EventForm=new(){Spacing=UiScale.Gap,Width=280},ToolBar=new(){Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
    private readonly ScrollViewer EventScroll;
    private readonly Image Picture=new(){Stretch=Stretch.None,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
    private readonly ContentControl Canvas=new(){IsTabStop=true,HorizontalContentAlignment=HorizontalAlignment.Left,VerticalContentAlignment=VerticalAlignment.Top};
    private readonly TextBlock Message=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(6,4),Foreground=Ui.Brush("UiSub")};
    private readonly Dictionary<Tool,ToggleButton> ToolButtons=[];
    private Flyout? NewMapFlyout;
    private string Root="";
    private string? MapPath;
    private byte[] Saved=[];
    private TileMapEditing? Editing;
    private TileSetDocument? Tiles;
    private SKBitmap? TileImage;
    private Tool Current=Tool.Paint;
    private char Symbol;
    private int Cell=32;
    private (int X,int Y) Selected=(-1,-1);
    private (int X,int Y) Walker;
    private GridDirection WalkFacing;
    private TileMapDocument? WalkMap;
    private bool Pressed;
    private bool Listing;
    private string? Discard;

    internal MapPane(){
        AutomationProperties.SetName(this.Canvas,"地図。塗る道具ではドラッグ、歩いて試すでは矢印キー");
        AutomationProperties.SetName(this.Maps,"開く地図");
        AutomationProperties.SetName(this.NewName,"新しい地図の名前");
        AutomationProperties.SetName(this.NewWidth,"幅");
        AutomationProperties.SetName(this.NewHeight,"高さ");
        var NewPanel=new StackPanel{Spacing=UiScale.Gap};
        NewPanel.Children.Add(Ui.Line("plus","新しい地図を作る"));
        NewPanel.Children.Add(Titled("名前",this.NewName));
        var SizeRow=new Grid{ColumnSpacing=UiScale.Gap};
        SizeRow.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        SizeRow.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        var WidthField=Titled("幅",this.NewWidth);
        var HeightField=Titled("高さ",this.NewHeight);
        Grid.SetColumn(HeightField,1);
        SizeRow.Children.Add(WidthField);
        SizeRow.Children.Add(HeightField);
        NewPanel.Children.Add(SizeRow);
        var CreateButton=Ui.PrimaryButton("plus","新しく作る",()=>{this.Create();this.NewMapFlyout?.Hide();});
        NewPanel.Children.Add(CreateButton);
        this.NewMapFlyout=Ui.Flyout(NewPanel);

        var Top=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        Top.Children.Add(this.Maps);
        var NewButton=Ui.Button("plus","新規");
        NewButton.Click+=(_,_)=>this.NewMapFlyout.ShowAt(NewButton);
        Top.Children.Add(NewButton);
        Top.Children.Add(Ui.PrimaryButton("save","保存",()=>this.Save()));
        Top.Children.Add(Ui.IconButton("undo","元に戻す",()=>this.History(false)));
        Top.Children.Add(Ui.IconButton("redo","やり直す",()=>this.History(true)));

        foreach(var (Which,Icon,Label,FullLabel) in Tools){
            if(Which is Tool.Close or Tool.Event){
                this.ToolBar.Children.Add(new Border{Width=1,Background=Ui.Brush("UiHover"),Margin=new Thickness(4,4)});
            }
            var Button=new ToggleButton();
            Ui.SetIcon(Button,Icon);
            Ui.SetLabel(Button,Label);
            AutomationProperties.SetName(Button,FullLabel);
            ToolTipService.SetToolTip(Button,FullLabel);
            Button.Click+=(_,_)=>this.Choose(Which);
            this.ToolButtons[Which]=Button;
            this.ToolBar.Children.Add(Button);
        }
        foreach(var Label in KindLabels){this.Kind.Items.Add(Label);}
        foreach(var Label in FacingLabels){this.Facing.Items.Add(Label);}
        this.EventForm.Children.Add(Ui.Line("spark","出来事の設定"));
        foreach(var Part in new UIElement[]{
            Titled("識別名",this.EventId),Titled("名前",this.EventName),Titled("種類",this.Kind),
            Titled("重ねる絵",this.EventTile),this.Solid,Titled("言葉（空行で窓分け）",this.EventText),
            Titled("行き先の地図",this.ToMap),Titled("行き先の横",this.ToX),Titled("行き先の縦",this.ToY),
            Titled("行き先の向き",this.Facing),Titled("印",this.EventTag)
        }){this.EventForm.Children.Add(Part);}
        var EventActions=new Grid{ColumnSpacing=UiScale.Gap};
        EventActions.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        EventActions.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        var PlaceBtn=Ui.PrimaryButton("check","出来事を置く",this.PlaceEvent);
        var RemoveBtn=Ui.Button("trash","出来事を消す",this.RemoveEvent);
        Grid.SetColumn(RemoveBtn,1);
        EventActions.Children.Add(PlaceBtn);
        EventActions.Children.Add(RemoveBtn);
        this.EventForm.Children.Add(EventActions);
        this.EventScroll=new ScrollViewer{Content=this.EventForm,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=Ui.Brush("UiPanel"),Padding=new Thickness(6),Visibility=Visibility.Collapsed};
        this.Canvas.Content=this.Picture;

        var Layout=new Grid{RowSpacing=UiScale.Gap,ColumnSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        foreach(var Height in new[]{GridLength.Auto,GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto}){Layout.RowDefinitions.Add(new(){Height=Height});}
        foreach(var Width in new[]{new GridLength(180),new GridLength(1,GridUnitType.Star),GridLength.Auto}){Layout.ColumnDefinitions.Add(new(){Width=Width});}
        var TopBarHost=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(4),Child=new ScrollViewer{Content=Top,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled}};
        var ToolBarHost=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(4),Child=new ScrollViewer{Content=this.ToolBar,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled}};
        var PaletteScroll=new ScrollViewer{Content=this.Palette,Background=Ui.Brush("UiPanel"),Padding=new Thickness(4)};
        var CanvasScroll=new ScrollViewer{Content=this.Canvas,Background=Ui.Brush("UiPanel"),HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var MessageBar=new Border{Background=Ui.Brush("UiPanel"),Child=this.Message};
        Put(TopBarHost,0,0,3);
        Put(ToolBarHost,1,0,3);
        Put(PaletteScroll,2,0,1);
        Put(CanvasScroll,2,1,1);
        Put(this.EventScroll,2,2,1);
        Put(MessageBar,3,0,3);
        this.Content=Layout;
        void Put(FrameworkElement Element,int Row,int Column,int Span){
            Grid.SetRow(Element,Row);
            Grid.SetColumn(Element,Column);
            Grid.SetColumnSpan(Element,Span);
            Layout.Children.Add(Element);
        }

        this.Maps.SelectionChanged+=(_,_)=>{
            if(!this.Listing&&this.Maps.SelectedItem is string Chosen){this.Load(Chosen);}
        };
        this.Picture.PointerPressed+=(_,Args)=>{
            if(!Args.GetCurrentPoint(this.Picture).Properties.IsLeftButtonPressed){return;}
            this.Canvas.Focus(FocusState.Pointer);
            this.Pressed=true;
            this.Picture.CapturePointer(Args.Pointer);
            this.Editing?.Begin();
            this.Use(Args,true);
            Args.Handled=true;
        };
        this.Picture.PointerMoved+=(_,Args)=>{
            if(this.Pressed){this.Use(Args,false);}
        };
        this.Picture.PointerReleased+=(_,Args)=>{this.Finish();this.Picture.ReleasePointerCapture(Args.Pointer);};
        this.Picture.PointerCaptureLost+=(_,_)=>this.Finish();
        this.KeyDown+=this.HandleKey;
        this.Choose(Tool.Paint);

        static StackPanel Titled(string Label,FrameworkElement Input){
            var Field=new StackPanel{Spacing=UiScale.Gap};
            Field.Children.Add(new TextBlock{Text=Label,Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small});
            Field.Children.Add(Input);
            AutomationProperties.SetName(Input,Label);
            Input.HorizontalAlignment=HorizontalAlignment.Stretch;
            return Field;
        }
    }

    internal void Open(string GameRoot){
        if(GameRoot!=this.Root){
            this.Close();
            this.Root=GameRoot;
        }
        this.List();
        if(this.Editing is null&&this.Maps.Items.Count>0){this.Maps.SelectedIndex=0;}
        else if(this.Editing is null){this.Message.Text="地図がまだありません。「新規」から名前と大きさを決めて作成してください。";}
    }

    /// <summary>開いている地図を、保存せずに閉じる。次に開くときは、ファイルから読み直す。</summary>
    internal void Close(){
        this.Root="";
        this.MapPath=null;
        this.Editing=null;
        this.Discard=null;
        this.Picture.Source=null;
        //前のゲームのタイルと出来事の欄を残さない。
        this.Tiles=null;
        this.Palette.Children.Clear();
        this.EventTile.Items.Clear();
        this.Selected=(-1,-1);
        this.Choose(Tool.Paint);
    }

    private void List(){
        this.Listing=true;
        this.Maps.Items.Clear();
        this.ToMap.Items.Clear();
        var Assets=Path.Combine(this.Root,"Assets");
        if(Directory.Exists(Assets)){
            foreach(var Found in Directory.EnumerateFiles(Assets,"*"+TileMapDocument.Extension,SearchOption.AllDirectories).Order(StringComparer.Ordinal)){
                var Relative=Path.GetRelativePath(this.Root,Found).Replace('\\','/');
                this.Maps.Items.Add(Relative);
                this.ToMap.Items.Add(Path.GetFileNameWithoutExtension(Found));
            }
        }
        if(this.MapPath is not null){this.Maps.SelectedItem=this.MapPath;}
        this.Listing=false;
    }

    private void Load(string Relative){
        if(Relative==this.MapPath){return;}
        if(this.Editing is {Changed:true}&&this.Discard!=Relative){
            this.Discard=Relative;
            this.Message.Text="保存していない変更があります。保存するか、同じ地図をもう一度選ぶと変更を捨てて開きます。";
            this.Listing=true;
            this.Maps.SelectedItem=this.MapPath;
            this.Listing=false;
            return;
        }
        try{
            var Bytes=File.ReadAllBytes(Path.Combine(this.Root,Relative));
            var Map=TileMapDocument.Parse(Bytes);
            this.UseTiles(Map.TileSet);
            this.MapPath=Relative;
            this.Saved=Bytes;
            this.Editing=new TileMapEditing(Map);
            this.Discard=null;
            this.WalkMap=null;
            this.Selected=(-1,-1);
            this.Cell=Math.Max(Map.Width,Map.Height) switch{<=48=>32,<=128=>16,_=>8};
            this.Choose(Tool.Paint);
            this.Message.Text=$"{Map.Name}（{Map.Width}×{Map.Height}）を開きました。";
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or FormatException){
            this.Message.Text="地図を読めません。"+Error.Message;
        }
    }

    private void UseTiles(string Relative){
        var Set=TileSetDocument.Parse(File.ReadAllBytes(Path.Combine(this.Root,Relative)));
        var Bitmap=SKBitmap.Decode(Path.Combine(this.Root,Set.Image))??throw new FormatException("タイルの画像を読めません: "+Set.Image);
        this.TileImage?.Dispose();
        this.TileImage=Bitmap;
        this.Tiles=Set;
        this.Palette.Children.Clear();
        this.EventTile.Items.Clear();
        this.EventTile.Items.Add("なし");
        foreach(var Tile in Set.Tiles){
            using var One=new SKBitmap(new SKImageInfo(32,32,SKColorType.Bgra8888,SKAlphaType.Premul));
            using(var Surface=new SKCanvas(One)){this.DrawTile(Surface,Tile.Symbol,0,0,32);}
            var Row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6};
            Row.Children.Add(new Image{Source=ToImage(One),Width=32,Height=32});
            Row.Children.Add(new TextBlock{Text=Tile.Name+(Tile.Blocked?"（壁）":""),VerticalAlignment=VerticalAlignment.Center});
            var Button=new ToggleButton{Content=Row,Tag=Tile.Symbol,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Left};
            AutomationProperties.SetName(Button,"タイル "+Tile.Name);
            Button.Click+=(_,_)=>this.Pick((char)Button.Tag);
            this.Palette.Children.Add(Button);
            this.EventTile.Items.Add(Tile.Name);
        }
        if(Set.Tiles.Count>0){this.Pick(Set.Tiles[0].Symbol);}
    }

    private void Pick(char Chosen){
        this.Symbol=Chosen;
        foreach(var Button in this.Palette.Children.OfType<ToggleButton>()){Button.IsChecked=(char)Button.Tag==Chosen;}
        if(this.Current is not (Tool.Paint or Tool.Fill)){this.Choose(Tool.Paint);}
    }

    private void Choose(Tool Which){
        this.Current=Which;
        foreach(var (Key,Button) in this.ToolButtons){Button.IsChecked=Key==Which;}
        var ShowEvent=Which==Tool.Event?Visibility.Visible:Visibility.Collapsed;
        this.EventForm.Visibility=ShowEvent;
        this.EventScroll.Visibility=ShowEvent;
        if(Which==Tool.Walk){this.StartWalk();}else{this.WalkMap=null;}
        this.Draw();
    }

    private void Use(PointerRoutedEventArgs Args,bool First){
        if(this.Editing is not {} Edit){return;}
        var At=Args.GetCurrentPoint(this.Picture).Position;
        var X=(int)Math.Floor(At.X/this.Cell);
        var Y=(int)Math.Floor(At.Y/this.Cell);
        this.UseCell(Edit,X,Y,First);
    }

    private void UseCell(TileMapEditing Edit,int X,int Y,bool First){
        if(!Edit.Map.Contains(X,Y)){return;}
        var Changed=false;
        switch(this.Current){
            case Tool.Paint:Changed=Edit.Paint(X,Y,this.Symbol);break;
            case Tool.Erase:Changed=Edit.Erase(X,Y);break;
            case Tool.Fill:if(First){Changed=Edit.Fill(X,Y,this.Symbol)>0;}break;
            case Tool.Close:Changed=Edit.Mark(X,Y,TileMapDocument.Closed);break;
            case Tool.Allow:Changed=Edit.Mark(X,Y,TileMapDocument.Open);break;
            case Tool.Automatic:Changed=Edit.Mark(X,Y,TileMapDocument.Default);break;
            case Tool.Event:if(First){this.Select(X,Y);Changed=true;}break;
            case Tool.Walk:
                if(First&&this.WalkMap==Edit.Map){
                    this.Walker=(X,Y);
                    Changed=true;
                }
                break;
        }
        if(Changed){this.Draw();}
    }

    private void Finish(){
        if(!this.Pressed){return;}
        this.Pressed=false;
        this.Editing?.End();
    }

    private void Select(int X,int Y){
        this.Selected=(X,Y);
        var Event=this.Editing!.Map.EventAt(X,Y);
        this.EventId.Text=Event?.Id??$"出来事{X}-{Y}";
        this.EventName.Text=Event?.Name??"";
        this.Kind.SelectedIndex=(int)(Event?.Kind??TileMapEventKind.Talk);
        var Tile=Event is {Tile:not '\0'}?this.Tiles!.Tiles.FindIndex(One=>One.Symbol==Event.Tile)+1:0;
        this.EventTile.SelectedIndex=Math.Max(Tile,0);
        this.Solid.IsChecked=Event?.Solid??false;
        this.EventText.Text=Event is null?"":string.Join("\r\r",Event.Text.Select(static Page=>Page.Replace('\n','\r')));
        this.ToMap.SelectedItem=Event?.ToMap;
        this.ToX.Value=Event?.ToX??0;
        this.ToY.Value=Event?.ToY??0;
        this.Facing.SelectedIndex=(int)(Event?.ToFacing??GridDirection.Down);
        this.EventTag.Text=Event?.Tag??"";
        this.Message.Text=Event is null?$"({X},{Y}) に出来事を置けます。":$"({X},{Y}) の出来事「{Event.Id}」を直せます。";
    }

    private void PlaceEvent(){
        if(this.Editing is not {} Edit||this.Selected.X<0){this.Message.Text="先に地図のマスを選んでください。";return;}
        var Old=Edit.Map.EventAt(this.Selected.X,this.Selected.Y);
        var Kind=(TileMapEventKind)Math.Max(this.Kind.SelectedIndex,0);
        if(Kind==TileMapEventKind.Exit&&this.ToMap.SelectedItem is not string){this.Message.Text="出入口には、行き先の地図を選んでください。";return;}
        var Event=new TileMapEvent{
            Id=this.EventId.Text.Trim(),Name=this.EventName.Text.Trim(),X=this.Selected.X,Y=this.Selected.Y,Kind=Kind,
            Tile=this.EventTile.SelectedIndex>0?this.Tiles!.Tiles[this.EventTile.SelectedIndex-1].Symbol:'\0',Solid=this.Solid.IsChecked==true,
            Text=[.. this.EventText.Text.Replace("\r\n","\n").Replace('\r','\n').Split("\n\n",StringSplitOptions.RemoveEmptyEntries).Select(static Page=>Page.Trim('\n'))],
            ToMap=this.ToMap.SelectedItem as string??"",ToX=Whole(this.ToX),ToY=Whole(this.ToY),
            ToFacing=(GridDirection)Math.Max(this.Facing.SelectedIndex,0),Tag=this.EventTag.Text.Trim(),
        };
        // id を書き換えたときは、同じマスの前の出来事を消してから置く。
        if(Old is not null&&Old.Id!=Event.Id){
            if(Edit.Map.Events.Exists(Other=>Other.Id==Event.Id)){this.Message.Text=$"識別名「{Event.Id}」は別のマスで使っています。";return;}
            Edit.Remove(Old.Id);
        }
        var Elsewhere=Edit.Map.Events.Find(Other=>Other.Id==Event.Id);
        if(Elsewhere is not null&&(Elsewhere.X,Elsewhere.Y)!=this.Selected){this.Message.Text=$"識別名「{Event.Id}」は別のマスで使っています。";return;}
        this.Message.Text=Edit.Place(Event)?$"出来事「{Event.Id}」を置きました。":"出来事を置けません。識別名を入れてください。";
        this.Draw();
        static int Whole(NumberBox Box)=>double.IsFinite(Box.Value)?(int)Box.Value:0;
    }

    private void RemoveEvent(){
        if(this.Editing is {} Edit&&Edit.Map.EventAt(this.Selected.X,this.Selected.Y) is {} Event&&Edit.Remove(Event.Id)){
            this.Message.Text=$"出来事「{Event.Id}」を消しました。";
            this.Draw();
        }
    }

    private void History(bool Forward){
        if(this.Editing is not {} Edit){return;}
        if(Forward?Edit.Redo():Edit.Undo()){
            if(this.Current==Tool.Walk){this.Choose(Tool.Paint);}else{this.Draw();}
            this.Message.Text=Forward?"やり直しました。":"元に戻しました。";
        }
    }

    private void Create(){
        var Name=this.NewName.Text.Trim();
        if(Name.Length==0||Name.IndexOfAny(Path.GetInvalidFileNameChars())>=0){this.Message.Text="ファイル名に使える地図の名前を入れてください。";return;}
        if(this.Editing is {Changed:true}){this.Message.Text="先に今の地図を保存してください。";return;}
        var Assets=Path.Combine(this.Root,"Assets");
        var Set=Directory.Exists(Assets)?Directory.EnumerateFiles(Assets,"*"+TileSetDocument.Extension,SearchOption.AllDirectories).Order(StringComparer.Ordinal).FirstOrDefault():null;
        if(Set is null){this.Message.Text="タイル定義（.cgetileset）が Assets にありません。";return;}
        try{
            var Relative="Assets/地図/"+Name+TileMapDocument.Extension;
            var Target=Path.Combine(this.Root,Relative);
            if(File.Exists(Target)){this.Message.Text="同じ名前の地図があります。";return;}
            var Tiles=TileSetDocument.Parse(File.ReadAllBytes(Set));
            var Width=(int)this.NewWidth.Value;
            var Height=(int)this.NewHeight.Value;
            var Map=TileMapDocument.Create(Name,Path.GetRelativePath(this.Root,Set).Replace('\\','/'),Width,Height,Tiles.Tiles[0].Symbol);
            Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
            File.WriteAllBytes(Target,Map.ToBytes());
            this.List();
            this.Maps.SelectedItem=Relative;
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or FormatException or ArgumentException){
            this.Message.Text="地図を作れません。"+Error.Message;
        }
    }

    /// <summary>保存できたときは真。できなかった理由は <see cref="Report"/> に出す。</summary>
    internal bool Save(){
        if(this.Editing is not {} Edit||this.MapPath is null){return false;}
        try{
            var Target=Path.Combine(this.Root,this.MapPath);
            // 開いた後で外から書き換わっていたら、上書きしない。
            if(File.Exists(Target)&&!File.ReadAllBytes(Target).AsSpan().SequenceEqual(this.Saved)){
                this.Message.Text="このファイルは開いた後に外で変わりました。上書きしませんでした。別の地図を選んでから開き直してください。";
                return false;
            }
            var Bytes=Edit.Map.ToBytes();
            File.WriteAllBytes(Target+".tmp",Bytes);
            File.Move(Target+".tmp",Target,true);
            this.Saved=Bytes;
            Edit.MarkSaved();
            this.Message.Text="保存しました。ゲームには、次のビルドから反映します。";
            return true;
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){
            this.Message.Text="保存できません。"+Error.Message;
            return false;
        }
    }

    private void StartWalk(){
        if(this.Editing is not {} Edit||this.Tiles is null){return;}
        this.WalkMap=Edit.Map;
        this.WalkFacing=GridDirection.Down;
        var Start=this.Selected.X>=0&&!Edit.Map.IsBlocked(this.Selected.X,this.Selected.Y,this.Tiles)?this.Selected:(X:-1,Y:-1);
        for(var Y=Edit.Map.Height/2;Start.X<0&&Y<Edit.Map.Height;Y++){
            for(var X=Edit.Map.Width/2;Start.X<0&&X<Edit.Map.Width;X++){
                if(!Edit.Map.IsBlocked(X,Y,this.Tiles)){Start=(X,Y);}
            }
        }
        this.Walker=Start.X<0?(0,0):Start;
        this.Canvas.Focus(FocusState.Programmatic);
        this.Message.Text="矢印キーで歩けます。地図を押すと、そのマスから始めます。出入口を踏むと行き先の地図へ移ります。";
    }

    private void Walk(GridDirection Direction){
        if(this.WalkMap is not {} Map||this.Tiles is null){return;}
        this.WalkFacing=Direction;
        var (NextX,NextY)=GridWalk.Next(this.Walker.X,this.Walker.Y,Direction);
        if(GridWalk.TryStep(Map,this.Tiles,this.Walker.X,this.Walker.Y,Direction,out var X,out var Y)){
            this.Walker=(X,Y);
            if(Map.EventAt(X,Y) is {Kind:TileMapEventKind.Exit} Exit){this.Travel(Exit);}
            else{this.Message.Text=$"({X},{Y})";}
        }else{
            this.Message.Text=Map.EventAt(NextX,NextY) is {} Event?$"{Event.Name}: {string.Join(" / ",Event.Text)} [{Event.Tag}]":$"({NextX},{NextY}) は通れません。";
        }
        this.Draw();
    }

    private void Travel(TileMapEvent Exit){
        var Relative=this.Maps.Items.OfType<string>().FirstOrDefault(Item=>Path.GetFileNameWithoutExtension(Item)==Exit.ToMap);
        if(Relative is null){this.Message.Text=$"行き先の地図「{Exit.ToMap}」がありません。";return;}
        try{
            var Next=Relative==this.MapPath?this.Editing!.Map:TileMapDocument.Parse(File.ReadAllBytes(Path.Combine(this.Root,Relative)));
            if(!Next.Contains(Exit.ToX,Exit.ToY)){this.Message.Text="行き先のマスが地図の外です。";return;}
            this.WalkMap=Next;
            this.Walker=(Exit.ToX,Exit.ToY);
            this.WalkFacing=Exit.ToFacing;
            this.Message.Text=$"{Next.Name} へ移りました。"+(Next.IsBlocked(Exit.ToX,Exit.ToY,this.Tiles!)?" 行き先が通れないマスです。":"");
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or FormatException){
            this.Message.Text="行き先の地図を読めません。"+Error.Message;
        }
    }

    private void HandleKey(object Sender,KeyRoutedEventArgs Args){
        if(this.XamlRoot is {} Screen&&FocusManager.GetFocusedElement(Screen) is TextBox){return;}
        var Control=Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if(this.ControlKey(Args.Key,Control)){Args.Handled=true;}
    }

    /// <summary>キーを 1 つ扱う。画面の入力と <c>tools/StudioCli</c> の両方が使う。</summary>
    internal bool ControlKey(VirtualKey Key,bool Control){
        if(Control&&Key is VirtualKey.Z or VirtualKey.Y){this.History(Key==VirtualKey.Y);return true;}
        if(Control&&Key==VirtualKey.S){this.Save();return true;}
        if(this.Current!=Tool.Walk){return false;}
        GridDirection? Direction=Key switch{VirtualKey.Up=>GridDirection.Up,VirtualKey.Down=>GridDirection.Down,VirtualKey.Left=>GridDirection.Left,VirtualKey.Right=>GridDirection.Right,_=>null};
        if(Direction is not {} Way){return false;}
        this.Walk(Way);
        return true;
    }

    /// <summary>マスを押して、次のマスまで引きずる。ひと続きの操作は、元に戻すの 1 回分になる。</summary>
    internal void ControlDrag(int X,int Y,int ToX,int ToY){
        if(this.Editing is not {} Edit){throw new InvalidOperationException("地図が開いていません。");}
        if(!Edit.Map.Contains(X,Y)||!Edit.Map.Contains(ToX,ToY)){throw new ArgumentOutOfRangeException(nameof(X),"地図の外のマスです。");}
        Edit.Begin();
        try{
            var Steps=Math.Max(Math.Abs(ToX-X),Math.Abs(ToY-Y));
            for(var Step=0;Step<=Steps;Step++){
                this.UseCell(Edit,X+(Steps==0?0:(ToX-X)*Step/Steps),Y+(Steps==0?0:(ToY-Y)*Step/Steps),Step==0);
            }
        }finally{
            Edit.End();
        }
    }

    internal string Report=>this.Message.Text;
    internal string? OpenPath=>this.MapPath;
    internal bool HasUnsaved=>this.Editing is {Changed:true};

    private void DrawTile(SKCanvas Surface,char Symbol,int X,int Y,int Size){
        if(this.TileImage is null||this.Tiles?.Find(Symbol) is not {} Tile){return;}
        var Source=this.Tiles.TilePixels;
        var From=SKRect.Create(Tile.Index%this.Tiles.Columns*Source,Tile.Index/this.Tiles.Columns*Source,Source,Source);
        using var Pixels=SKImage.FromBitmap(this.TileImage);
        Surface.DrawImage(Pixels,From,SKRect.Create(X,Y,Size,Size),new SKSamplingOptions(SKFilterMode.Nearest));
    }

    private void Draw(){
        if(this.Editing is not {} Edit||this.Tiles is null){return;}
        var Map=this.Current==Tool.Walk&&this.WalkMap is {} Walking?Walking:Edit.Map;
        var Size=this.Cell;
        using var Bitmap=new SKBitmap(new SKImageInfo(Map.Width*Size,Map.Height*Size,SKColorType.Bgra8888,SKAlphaType.Premul));
        using(var Surface=new SKCanvas(Bitmap)){
            using var Closed=new SKPaint{Color=new SKColor(230,60,60,110)};
            using var Line=new SKPaint{Color=new SKColor(0,0,0,70),Style=SKPaintStyle.Stroke,StrokeWidth=1};
            using var Marker=new SKPaint{Style=SKPaintStyle.Stroke,StrokeWidth=3};
            var Passage=this.Current is Tool.Close or Tool.Allow or Tool.Automatic;
            for(var Y=0;Y<Map.Height;Y++){
                for(var X=0;X<Map.Width;X++){
                    var Area=SKRect.Create(X*Size,Y*Size,Size,Size);
                    this.DrawTile(Surface,Map.Rows[Y][X],X*Size,Y*Size,Size);
                    if(Map.EventAt(X,Y) is {Tile:not '\0'} Over){this.DrawTile(Surface,Over.Tile,X*Size,Y*Size,Size);}
                    if(Passage&&Map.IsBlocked(X,Y,this.Tiles)){Surface.DrawRect(Area,Closed);}
                    Surface.DrawRect(Area,Line);
                }
            }
            foreach(var Event in Map.Events){
                Marker.Color=Event.Kind switch{TileMapEventKind.Exit=>new SKColor(80,200,255),TileMapEventKind.Chest=>new SKColor(255,210,80),TileMapEventKind.Marker=>new SKColor(200,120,255),_=>new SKColor(120,255,140)};
                if(this.Current!=Tool.Walk){Surface.DrawRect(SKRect.Create(Event.X*Size+2,Event.Y*Size+2,Size-4,Size-4),Marker);}
            }
            if(this.Current==Tool.Event&&Map.Contains(this.Selected.X,this.Selected.Y)){
                Marker.Color=SKColors.White;
                Surface.DrawRect(SKRect.Create(this.Selected.X*Size,this.Selected.Y*Size,Size,Size),Marker);
            }
            if(this.Current==Tool.Walk){
                using var Body=new SKPaint{Color=new SKColor(255,220,60),IsAntialias=true};
                var Center=new SKPoint(this.Walker.X*Size+Size/2f,this.Walker.Y*Size+Size/2f);
                Surface.DrawCircle(Center,Size*0.35f,Body);
                var (AheadX,AheadY)=GridWalk.Next(0,0,this.WalkFacing);
                Body.Color=SKColors.Black;
                Surface.DrawCircle(Center.X+AheadX*Size*0.2f,Center.Y+AheadY*Size*0.2f,Size*0.1f,Body);
            }
        }
        this.Picture.Source=ToImage(Bitmap);
        this.Picture.Width=Bitmap.Width;
        this.Picture.Height=Bitmap.Height;
    }

    private static WriteableBitmap ToImage(SKBitmap Source){
        var Result=new WriteableBitmap(Source.Width,Source.Height);
        using(var Stream=Result.PixelBuffer.AsStream()){Stream.Write(Source.GetPixelSpan());}
        Result.Invalidate();
        return Result;
    }
}
