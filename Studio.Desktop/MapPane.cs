using System.Runtime.InteropServices.WindowsRuntime;
using AIGameEngine.Authoring;
using AIGameEngine.Maps;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Windows.System;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// マス目の地図（<c>.cgemap</c>）を編集する。編集の操作と歩きの規則はエンジンの <see cref="TileMapEditing"/> と
/// <see cref="GridWalk"/> が持つので、ここは見せ方と入力だけ。
/// </summary>
internal sealed partial class MapPane:UserControl{
    private enum Tool{Paint,Erase,Fill,Close,Allow,Automatic,Event,Walk}
    private static (Tool Tool,string Icon,string Label,string FullLabel)[] Tools=>[
        (Tool.Paint,"brush",T("塗る","Paint","Pintar","绘制","칠하기"),T("塗る","Paint","Pintar","绘制","칠하기")),(Tool.Erase,"trash",T("消す","Erase","Borrar","擦除","지우기"),T("消す","Erase","Borrar","擦除","지우기")),(Tool.Fill,"fill",T("塗潰し","Fill","Rellenar","填充","채우기"),T("塗りつぶす","Fill","Rellenar","填充","채우기")),
        (Tool.Close,"lock",T("通行不可","Block","Bloquear","禁行","통행 불가"),T("通れなくする","Make impassable","Hacer intransitable","设为不可通行","지나갈 수 없게 하기")),(Tool.Allow,"unlock",T("通行可","Allow","Permitir","可行","통행 가능"),T("通れるようにする","Make passable","Hacer transitable","设为可通行","지나갈 수 있게 하기")),(Tool.Automatic,"cube",T("自動判定","Auto","Auto","自动","자동"),T("タイル任せ","Follow the tile","Según el tile","按图块","타일에 맡기기")),
        (Tool.Event,"spark",T("出来事","Event","Evento","事件","이벤트"),T("出来事と出入口","Events and exits","Eventos y salidas","事件与出入口","이벤트와 출입구")),(Tool.Walk,"walk",T("試歩","Walk","Probar","试走","걷기 시험"),T("歩いて試す","Walk to test","Probar caminando","行走测试","걸어서 시험")),
    ];
    //選択肢の並びは列挙型の値の順。
    private static string[] KindLabels=>[T("話す","Talk","Hablar","对话","대화"),T("宝箱","Chest","Cofre","宝箱","보물 상자"),T("出入口","Exit","Salida","出入口","출입구"),T("目印","Marker","Marca","标记","표식")];
    private static string[] FacingLabels=>[T("下","Down","Abajo","下","아래"),T("上","Up","Arriba","上","위"),T("左","Left","Izquierda","左","왼쪽"),T("右","Right","Derecha","右","오른쪽")];
    private readonly ComboBox Maps=new(){MinWidth=180},Kind=new(),EventTile=new(),ToMap=new(){MinWidth=140},Facing=new();
    private readonly TextBox NewName=new(){PlaceholderText=T("新しい地図の名前","New map name","Nombre del mapa nuevo","新地图名称","새 지도 이름"),Width=220},EventId=new(){PlaceholderText="event_01"},EventName=new(){PlaceholderText=T("名前","Name","Nombre","名称","이름")},
        EventText=new(){PlaceholderText=T("空の行で窓を分ける","Blank line starts a new box","Línea vacía: otra ventana","空行分页","빈 줄로 창 나누기"),AcceptsReturn=true,MinHeight=110,TextWrapping=TextWrapping.Wrap},EventTag=new(){PlaceholderText=T("宿・道具屋・金:150 など","inn, shop, gold:150, etc.","posada, tienda, oro:150, etc.","旅店、道具店、金:150 等","여관·상점·돈:150 등")};
    private readonly NumberBox NewWidth=new(){Value=24,Minimum=1,Maximum=TileMapDocument.MaximumSize,MinWidth=72},NewHeight=new(){Value=20,Minimum=1,Maximum=TileMapDocument.MaximumSize,MinWidth=72},
        ToX=new(){Minimum=0,Value=0},ToY=new(){Minimum=0,Value=0};
    private readonly CheckBox Solid=new(){Content=T("歩いて入れない","Blocks walking","No transitable","不可步行进入","걸어 들어갈 수 없음")};
    private readonly StackPanel Palette=new(){Spacing=UiScale.Gap},EventForm=new(){Spacing=UiScale.Gap,Width=280},ToolBar=new(){Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
    private readonly ScrollViewer EventScroll;
    private readonly Image Picture=new(){Stretch=Stretch.None,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
    private readonly ContentControl Canvas=new(){IsTabStop=true,HorizontalContentAlignment=HorizontalAlignment.Left,VerticalContentAlignment=VerticalAlignment.Top};
    private readonly TextBlock Message=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(1),Foreground=Ui.Brush("UiSub")};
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
    //開いた（保存した）ときのタイル定義と絵。外で変わったかを比べる。
    private byte[] SavedTiles=[],SavedImage=[];
    private bool ReloadArmed,Announced;
    /// <summary>地図が 1 つもないときに、中央に出す説明と作るボタン。</summary>
    private readonly StackPanel NoMap;

    /// <summary>保存していない変更が、できた、またはなくなった。</summary>
    internal Action? UnsavedChanged{get;set;}
    /// <summary>この画面がゲームに新しいファイル（タイル定義と絵）を作った。</summary>
    internal Action? FilesAdded{get;set;}

    internal MapPane(){
        AutomationProperties.SetName(this.Canvas,T("地図。塗る道具ではドラッグ、歩いて試すでは矢印キー","Map. Drag with paint tools; use arrow keys when walking to test","Mapa. Arrastra con las herramientas de pintar; usa las flechas al probar caminando","地图。绘制工具用拖动，行走测试用方向键","지도. 칠하기 도구는 드래그, 걸어서 시험은 화살표 키"));
        AutomationProperties.SetName(this.Maps,T("開く地図","Map to open","Mapa que abrir","要打开的地图","열 지도"));
        AutomationProperties.SetName(this.NewName,T("新しい地図の名前","New map name","Nombre del mapa nuevo","新地图名称","새 지도 이름"));
        AutomationProperties.SetName(this.NewWidth,T("幅","Width","Ancho","宽度","너비"));
        AutomationProperties.SetName(this.NewHeight,T("高さ","Height","Alto","高度","높이"));
        var NewPanel=new StackPanel{Spacing=UiScale.Gap};
        NewPanel.Children.Add(Ui.Line("plus",T("新しい地図を作る","Create a new map","Crear un mapa nuevo","新建地图","새 지도 만들기")));
        NewPanel.Children.Add(Titled(T("名前","Name","Nombre","名称","이름"),this.NewName));
        var SizeRow=new Grid{ColumnSpacing=UiScale.Gap};
        SizeRow.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        SizeRow.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        var WidthField=Titled(T("幅","Width","Ancho","宽度","너비"),this.NewWidth);
        var HeightField=Titled(T("高さ","Height","Alto","高度","높이"),this.NewHeight);
        Grid.SetColumn(HeightField,1);
        SizeRow.Children.Add(WidthField);
        SizeRow.Children.Add(HeightField);
        NewPanel.Children.Add(SizeRow);
        void Make(){this.Create();this.NewMapFlyout?.Hide();}
        var CreateButton=Ui.PrimaryButton("plus",T("新しく作る","Create","Crear","新建","새로 만들기"),Make);
        NewPanel.Children.Add(CreateButton);
        // 押して離すまでを欄の中で見て、日本語の変換を決める Enter では作らない。離したときには、数の欄の値も確定している。
        var EnterDown=false;
        NewPanel.AddHandler(UIElement.KeyDownEvent,new Microsoft.UI.Xaml.Input.KeyEventHandler((_,Args)=>EnterDown=Args.Key==Windows.System.VirtualKey.Enter&&Args.OriginalSource is TextBox),true);
        NewPanel.AddHandler(UIElement.KeyUpEvent,new Microsoft.UI.Xaml.Input.KeyEventHandler((_,Args)=>{
            if(Args.Key!=Windows.System.VirtualKey.Enter||!EnterDown){return;}
            EnterDown=false;
            Args.Handled=true;
            Make();
        }),true);
        this.NewMapFlyout=Ui.Flyout(NewPanel);

        var Top=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        Top.Children.Add(this.Maps);
        var NewButton=Ui.Button("plus",T("新規","New","Nuevo","新建","새로 만들기"));
        NewButton.Click+=(_,_)=>this.NewMapFlyout.ShowAt(NewButton);
        Top.Children.Add(NewButton);
        Top.Children.Add(Ui.PrimaryButton("save",T("保存","Save","Guardar","保存","저장"),()=>this.Save()));
        Top.Children.Add(Ui.IconButton("undo",T("元に戻す","Undo","Deshacer","撤销","실행 취소"),()=>this.History(false)));
        Top.Children.Add(Ui.IconButton("redo",T("やり直す","Redo","Rehacer","重做","다시 실행"),()=>this.History(true)));
        var ReloadButton=Ui.Button("reload",T("読み直す","Reload","Recargar","重新读取","다시 읽기"));
        ToolTipService.SetToolTip(ReloadButton,T("地図、タイル定義、絵をファイルから読み直す","Reload the map, tile definitions and images from files","Vuelve a leer de los archivos el mapa, los tiles y las imágenes","从文件重新读取地图、图块定义和图片","지도, 타일 정의, 그림을 파일에서 다시 읽습니다"));
        ReloadButton.Click+=(_,_)=>this.Reload();
        Top.Children.Add(ReloadButton);

        foreach(var (Which,Icon,Label,FullLabel) in Tools){
            if(Which is Tool.Close or Tool.Event){
                this.ToolBar.Children.Add(new Border{Width=1,Background=Ui.Brush("UiHover"),Margin=new Thickness(1)});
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
        this.EventForm.Children.Add(Ui.Line("spark",T("出来事の設定","Event settings","Ajustes del evento","事件设置","이벤트 설정")));
        foreach(var Part in new UIElement[]{
            Titled(T("識別名","ID","ID","标识名","식별 이름"),this.EventId),Titled(T("名前","Name","Nombre","名称","이름"),this.EventName),Titled(T("種類","Type","Tipo","种类","종류"),this.Kind),
            Titled(T("重ねる絵","Overlay image","Imagen superpuesta","叠加图片","겹치는 그림"),this.EventTile),this.Solid,Titled(T("言葉（空行で窓分け）","Text (blank line: new box)","Texto (línea vacía: otra ventana)","文字（空行分页）","대사(빈 줄로 창 나눔)"),this.EventText),
            Titled(T("行き先の地図","Destination map","Mapa de destino","目标地图","이동할 지도"),this.ToMap),Titled(T("行き先の横","Destination X","X de destino","目标横坐标","이동할 가로 위치"),this.ToX),Titled(T("行き先の縦","Destination Y","Y de destino","目标纵坐标","이동할 세로 위치"),this.ToY),
            Titled(T("行き先の向き","Facing on arrival","Orientación al llegar","到达朝向","도착 방향"),this.Facing),Titled(T("印","Tag","Etiqueta","标记","표지"),this.EventTag)
        }){this.EventForm.Children.Add(Part);}
        var EventActions=new Grid{ColumnSpacing=UiScale.Gap};
        EventActions.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        EventActions.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        var PlaceBtn=Ui.PrimaryButton("check",T("出来事を置く","Place event","Colocar evento","放置事件","이벤트 놓기"),this.PlaceEvent);
        var RemoveBtn=Ui.Button("trash",T("出来事を消す","Delete event","Borrar evento","删除事件","이벤트 지우기"),this.RemoveEvent);
        Grid.SetColumn(RemoveBtn,1);
        EventActions.Children.Add(PlaceBtn);
        EventActions.Children.Add(RemoveBtn);
        EventActions.RowDefinitions.Add(new(){Height=GridLength.Auto});
        EventActions.RowDefinitions.Add(new(){Height=GridLength.Auto});
        EventActions.RowSpacing=UiScale.Gap;
        var ResetBtn=Ui.Button("undo",T("欄を戻す","Reset fields","Restaurar campos","还原栏位","입력 되돌리기"));
        ToolTipService.SetToolTip(ResetBtn,T("まだ置いていない入力を捨てて、このマスの今の内容に戻す","Discard unplaced input and restore this cell's current contents","Descarta lo no colocado y recupera el contenido actual de la casilla","丢弃尚未放置的输入，恢复此格当前内容","아직 놓지 않은 입력을 버리고 이 칸의 현재 내용으로 되돌립니다"));
        ResetBtn.Click+=(_,_)=>this.ResetForm();
        Grid.SetRow(ResetBtn,1);
        Grid.SetColumnSpan(ResetBtn,2);
        EventActions.Children.Add(ResetBtn);
        this.EventForm.Children.Add(EventActions);
        this.WatchForm();
        this.EventScroll=new ScrollViewer{Content=this.EventForm,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),Visibility=Visibility.Collapsed};
        this.Canvas.Content=this.Picture;

        var Layout=new Grid{RowSpacing=UiScale.Gap,ColumnSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        foreach(var Height in new[]{GridLength.Auto,GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto}){Layout.RowDefinitions.Add(new(){Height=Height});}
        foreach(var Width in new[]{new GridLength(180),new GridLength(1,GridUnitType.Star),GridLength.Auto}){Layout.ColumnDefinitions.Add(new(){Width=Width});}
        var TopBarHost=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),Child=new ScrollViewer{Content=Top,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled}};
        var ToolBarHost=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),Child=new ScrollViewer{Content=this.ToolBar,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled}};
        var PaletteScroll=new ScrollViewer{Content=this.Palette,Background=Ui.Brush("UiPanel"),Padding=new Thickness(1)};
        var CanvasScroll=new ScrollViewer{Content=this.Canvas,Background=Ui.Brush("UiPanel"),HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var MessageBar=new Border{Background=Ui.Brush("UiPanel"),Child=this.Message};
        Put(TopBarHost,0,0,3);
        Put(ToolBarHost,1,0,3);
        Put(PaletteScroll,2,0,1);
        Put(CanvasScroll,2,1,1);
        this.NoMap=new StackPanel{Spacing=UiScale.Gap,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Visibility=Visibility.Collapsed};
        this.NoMap.Children.Add(new TextBlock{Text=T("地図がまだありません。マス目の 2D 地図を作って塗る道具です。","No map yet. This tool creates and paints 2D grid maps.","Aún no hay mapa. Esta herramienta crea y pinta mapas 2D de casillas.","还没有地图。这是创建并绘制 2D 格子地图的工具。","아직 지도가 없습니다. 2D 격자 지도를 만들어 칠하는 도구입니다."),HorizontalAlignment=HorizontalAlignment.Center});
        var First=Ui.PrimaryButton("plus",T("地図を新しく作る","Create a new map","Crear un mapa nuevo","新建地图","지도 새로 만들기"),()=>this.NewMapFlyout.ShowAt(NewButton));
        First.HorizontalAlignment=HorizontalAlignment.Center;
        this.NoMap.Children.Add(First);
        Put(this.NoMap,2,1,1);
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
        this.LookOutside();
        this.ShowNoMap();
        if(this.Editing is null&&this.Maps.Items.Count>0){this.Maps.SelectedIndex=0;}
        else if(this.Editing is null){this.Message.Text=T("地図がまだありません。「新規」から名前と大きさを決めて作成してください。","No map yet. Use “New” to choose a name and size and create one.","Aún no hay mapa. Crea uno con «Nuevo», eligiendo nombre y tamaño.","还没有地图。请点“新建”，设定名称和大小后创建。","아직 지도가 없습니다. “새로 만들기”에서 이름과 크기를 정해 만드세요.");}
    }

    /// <summary>画面を閉じている間に外で変わったファイルは、編集していなければ読み直す。編集していれば知らせる。</summary>
    private void LookOutside(){
        if(this.Editing is null||this.MapPath is not {} Relative){return;}
        if(!this.Maps.Items.Contains(Relative)){
            if(this.HasUnsaved){this.Message.Text=T($"開いていた地図「{Relative}」は、外で消されました。「保存」を押すと作り直します。",$"The open map “{Relative}” was deleted outside Studio. Press “Save” to recreate it.",$"El mapa abierto «{Relative}» se borró fuera. Pulsa «Guardar» para recrearlo.",$"打开的地图“{Relative}”已在外部删除。按“保存”可重新创建。",$"열려 있던 지도 “{Relative}”이(가) 밖에서 삭제되었습니다. “저장”을 누르면 다시 만듭니다.");return;}
            this.Forget();
            return;
        }
        if(!this.ChangedOutside()){return;}
        if(this.HasUnsaved){this.Message.Text=T("このファイルは開いた後に外で変わりました。「読み直す」で、ここの変更を捨てて読み直せます。","This file changed outside after it was opened. “Reload” discards your changes here and reads it again.","El archivo cambió fuera después de abrirlo. Con «Recargar» descartas tus cambios y lo vuelves a leer.","此文件打开后在外部被修改。按“重新读取”可丢弃这里的更改并重新读取。","파일이 연 뒤에 밖에서 바뀌었습니다. “다시 읽기”로 여기의 변경을 버리고 다시 읽을 수 있습니다.");return;}
        if(this.Load(Relative,Again:true)){this.Message.Text=T("外で変わったので、読み直しました。","Changed outside, so it was reloaded.","Cambió fuera; se ha recargado.","外部有改动，已重新读取。","밖에서 바뀌어 다시 읽었습니다.");}
    }
    private bool ChangedOutside(){
        if(this.MapPath is null||this.Editing is not {} Edit||this.Tiles is null){return false;}
        try{
            return !Same(this.MapPath,this.Saved)||!Same(Edit.Map.TileSet,this.SavedTiles)||!Same(this.Tiles.Image,this.SavedImage);
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){
            return true;
        }
        bool Same(string Relative,byte[] Bytes)=>File.ReadAllBytes(Path.Combine(this.Root,Relative)).AsSpan().SequenceEqual(Bytes);
    }
    /// <summary>開いている地図、タイル定義、絵をファイルから読み直す。保存していない変更があるときは、2 回押して捨てる。</summary>
    private void Reload(){
        if(this.MapPath is not {} Relative){this.Message.Text=T("読み直す地図がありません。","There is no map to reload.","No hay mapa que recargar.","没有可重新读取的地图。","다시 읽을 지도가 없습니다.");return;}
        if(this.HasUnsaved&&!this.ReloadArmed){
            this.ReloadArmed=true;
            this.Message.Text=T("保存していない変更があります。もう一度「読み直す」を押すと、変更を捨てて読み直します。","You have unsaved changes. Press “Reload” again to discard them and reload.","Hay cambios sin guardar. Pulsa «Recargar» otra vez para descartarlos y recargar.","有未保存的更改。再按一次“重新读取”将丢弃更改并读取。","저장하지 않은 변경이 있습니다. “다시 읽기”를 한 번 더 누르면 변경을 버리고 다시 읽습니다.");
            return;
        }
        this.ReloadArmed=false;
        this.List();
        if(!this.Maps.Items.Contains(Relative)){this.Message.Text=T($"地図「{Relative}」は、外で消されています。",$"The map “{Relative}” was deleted outside Studio.",$"El mapa «{Relative}» se ha borrado fuera.",$"地图“{Relative}”已在外部删除。",$"지도 “{Relative}”이(가) 밖에서 삭제되었습니다.");return;}
        if(this.Load(Relative,Again:true)){this.Message.Text=T("ファイルから読み直しました。","Reloaded from the file.","Recargado desde el archivo.","已从文件重新读取。","파일에서 다시 읽었습니다.");}
    }

    /// <summary>開いている地図を、保存せずに閉じる。次に開くときは、ファイルから読み直す。</summary>
    internal void Close(){
        this.Root="";
        this.Forget();
    }

    private void Forget(){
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
        //行き先の一覧を作り直しても、欄で選んでいる地図は残す。
        var Untouched=!this.FormDirty;
        var Destination=this.ToMap.SelectedItem as string;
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
        if(Destination is not null){this.ToMap.SelectedItem=Destination;}
        this.Listing=false;
        if(Untouched&&this.Selected.X>=0){this.Shown=this.ReadForm();}
        this.ShowNoMap();
        this.NotifyUnsaved();
    }

    /// <summary>地図がなければ、道具を押せなくして、作るボタンを中央に出す。</summary>
    private void ShowNoMap(){
        var None=this.Editing is null&&this.Maps.Items.Count==0;
        this.NoMap.Visibility=None?Visibility.Visible:Visibility.Collapsed;
        foreach(var Button in this.ToolButtons.Values){Button.IsEnabled=!None;}
    }

    private bool Load(string Relative,bool Again=false){
        if(Relative==this.MapPath&&!Again){return false;}
        if(!Again&&this.HasUnsaved&&this.Discard!=Relative){
            this.Discard=Relative;
            this.Message.Text=T("保存していない変更があります。保存するか、同じ地図をもう一度選ぶと変更を捨てて開きます。","You have unsaved changes. Save, or choose the same map again to discard them and open it.","Hay cambios sin guardar. Guarda, o elige otra vez el mismo mapa para descartarlos y abrirlo.","有未保存的更改。请保存，或再次选择同一地图以丢弃更改并打开。","저장하지 않은 변경이 있습니다. 저장하거나, 같은 지도를 다시 고르면 변경을 버리고 엽니다.");
            this.Listing=true;
            this.Maps.SelectedItem=this.MapPath;
            this.Listing=false;
            return false;
        }
        try{
            var Bytes=File.ReadAllBytes(Path.Combine(this.Root,Relative));
            var Map=TileMapDocument.Parse(Bytes);
            this.UseTiles(Map.TileSet);
            this.MapPath=Relative;
            this.Saved=Bytes;
            this.SavedTiles=File.ReadAllBytes(Path.Combine(this.Root,Map.TileSet));
            this.SavedImage=File.ReadAllBytes(Path.Combine(this.Root,this.Tiles!.Image));
            this.Editing=new TileMapEditing(Map);
            this.Discard=null;
            this.WalkMap=null;
            this.Selected=(-1,-1);
            this.Cell=Math.Max(Map.Width,Map.Height) switch{<=48=>32,<=128=>16,_=>8};
            this.Choose(Tool.Paint);
            this.Message.Text=T($"{Map.Name}（{Map.Width}×{Map.Height}）を開きました。",$"Opened {Map.Name} ({Map.Width}×{Map.Height}).",$"Se abrió {Map.Name} ({Map.Width}×{Map.Height}).",$"已打开 {Map.Name}（{Map.Width}×{Map.Height}）。",$"{Map.Name}({Map.Width}×{Map.Height})을(를) 열었습니다.");
            return true;
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or FormatException or ArgumentException){
            this.Message.Text=T("地図を読めません。","Can't read the map.","No se puede leer el mapa.","无法读取地图。","지도를 읽을 수 없습니다.")+Error.Message;
            return false;
        }
    }

    private void UseTiles(string Relative){
        var Set=TileSetDocument.Parse(File.ReadAllBytes(Path.Combine(this.Root,Relative)));
        var Bitmap=SKBitmap.Decode(Path.Combine(this.Root,Set.Image))??throw new FormatException(T("タイルの画像を読めません: ","Can't read the tile image: ","No se puede leer la imagen de tiles: ","无法读取图块图片：","타일 이미지를 읽을 수 없습니다: ")+Set.Image);
        this.TileImage?.Dispose();
        this.TileImage=Bitmap;
        this.Tiles=Set;
        this.Palette.Children.Clear();
        this.EventTile.Items.Clear();
        this.EventTile.Items.Add(T("なし","None","Ninguna","无","없음"));
        foreach(var Tile in Set.Tiles){
            using var One=new SKBitmap(new SKImageInfo(32,32,SKColorType.Bgra8888,SKAlphaType.Premul));
            using(var Surface=new SKCanvas(One)){this.DrawTile(Surface,Tile.Symbol,0,0,32);}
            var Row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=2};
            Row.Children.Add(new Image{Source=ToImage(One),Width=32,Height=32});
            Row.Children.Add(new TextBlock{Text=Tile.Name+(Tile.Blocked?T("（壁）"," (wall)"," (muro)","（墙）","(벽)"):""),VerticalAlignment=VerticalAlignment.Center});
            var Button=new ToggleButton{Content=Row,Tag=Tile.Symbol,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Left};
            AutomationProperties.SetName(Button,T("タイル ","Tile ","Tile ","图块 ","타일 ")+Tile.Name);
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
            case Tool.Event:
                if(!First){break;}
                if(this.FormDirty){this.Message.Text=T("このマスの入力は、まだ置いていません。「出来事を置く」か「欄を戻す」を押してから、マスを選んでください。","This cell's input isn't placed yet. Press “Place event” or “Reset fields”, then choose a cell.","Lo escrito para esta casilla aún no está colocado. Pulsa «Colocar evento» o «Restaurar campos» y elige una casilla.","此格的输入尚未放置。请先按“放置事件”或“还原栏位”，再选择格子。","이 칸의 입력은 아직 놓지 않았습니다. “이벤트 놓기”나 “입력 되돌리기”를 누른 뒤 칸을 고르세요.");break;}
                this.Select(X,Y);
                Changed=true;
                break;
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

    private void History(bool Forward){
        if(this.Editing is not {} Edit){return;}
        var Untouched=!this.FormDirty;
        if(Forward?Edit.Redo():Edit.Undo()){
            //置いていない入力がなければ、欄も戻した後の内容にする。
            if(Untouched&&this.Selected.X>=0){this.Select(this.Selected.X,this.Selected.Y);}
            if(this.Current==Tool.Walk){this.Choose(Tool.Paint);}else{this.Draw();}
            this.Message.Text=Forward?T("やり直しました。","Redone.","Rehecho.","已重做。","다시 실행했습니다."):T("元に戻しました。","Undone.","Deshecho.","已撤销。","실행 취소했습니다.");
        }
    }

    private void Create(){
        if(this.HasUnsaved){this.Message.Text=T("先に今の地図を保存してください。","Save the current map first.","Guarda antes el mapa actual.","请先保存当前地图。","먼저 현재 지도를 저장하세요.");return;}
        try{
            var Made=TileMapStarter.CreateMap(this.Root,this.NewName.Text.Trim(),Whole(this.NewWidth),Whole(this.NewHeight));
            this.List();
            this.Maps.SelectedItem=Made.Path;
            if(Made.CreatedTileSet is {} Set){
                this.Message.Text=T($"地図を作りました。タイル定義がなかったので、初めの絵とタイル定義（{Set}）も作りました。",$"Map created. There were no tile definitions, so a starter image and tile definitions ({Set}) were created too.",$"Mapa creado. Como no había definición de tiles, también se crearon una imagen y una definición iniciales ({Set}).",$"已创建地图。由于没有图块定义，同时创建了初始图片和图块定义（{Set}）。",$"지도를 만들었습니다. 타일 정의가 없어 첫 그림과 타일 정의({Set})도 만들었습니다.");
                this.FilesAdded?.Invoke();
            }
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or FormatException or ArgumentException or InvalidOperationException){
            this.Message.Text=T("地図を作れません。","Can't create the map.","No se puede crear el mapa.","无法创建地图。","지도를 만들 수 없습니다.")+Error.Message;
        }
    }

    /// <summary>保存できたときは真。できなかった理由、保存に含まれない入力は <see cref="Report"/> に出す。</summary>
    internal bool Save(){
        if(this.Editing is not {} Edit||this.MapPath is null){return false;}
        try{
            var Target=Path.Combine(this.Root,this.MapPath);
            // 開いた後で外から書き換わっていたら、上書きしない。
            if(File.Exists(Target)&&!File.ReadAllBytes(Target).AsSpan().SequenceEqual(this.Saved)){
                this.Message.Text=T("このファイルは開いた後に外で変わりました。上書きしませんでした。「読み直す」で、ここの変更を捨てて読み直せます。","This file changed outside after it was opened, so it was not overwritten. “Reload” discards your changes here and reads it again.","El archivo cambió fuera después de abrirlo, así que no se sobrescribió. Con «Recargar» descartas tus cambios y lo vuelves a leer.","此文件打开后在外部被修改，因此未覆盖。按“重新读取”可丢弃这里的更改并重新读取。","파일이 연 뒤에 밖에서 바뀌어 덮어쓰지 않았습니다. “다시 읽기”로 여기의 변경을 버리고 다시 읽을 수 있습니다.");
                return false;
            }
            var Bytes=Edit.Map.ToBytes();
            Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
            File.WriteAllBytes(Target+".tmp",Bytes);
            File.Move(Target+".tmp",Target,true);
            this.Saved=Bytes;
            Edit.MarkSaved();
            this.NotifyUnsaved();
            if(this.FormDirty){
                this.Message.Text=T("地図は保存しました。ただし、出来事の欄の入力はまだ置いていないので、保存していません。「出来事を置く」を押してから、もう一度保存してください。","The map was saved, but the event fields aren't placed yet, so they weren't saved. Press “Place event”, then save again.","Se guardó el mapa, pero no los campos del evento, que aún no están colocados. Pulsa «Colocar evento» y guarda de nuevo.","地图已保存，但事件栏的输入尚未放置，因此未保存。请按“放置事件”后再保存一次。","지도는 저장했지만, 이벤트 입력은 아직 놓지 않아 저장하지 않았습니다. “이벤트 놓기”를 누른 뒤 다시 저장하세요.");
                return false;
            }
            this.Message.Text=T("保存しました。ゲームには、次のビルドから反映します。","Saved. The game picks it up on the next build.","Guardado. El juego lo aplicará en la próxima compilación.","已保存。下次构建后在游戏中生效。","저장했습니다. 게임에는 다음 빌드부터 반영됩니다.");
            return true;
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){
            this.Message.Text=T("保存できません。","Can't save.","No se puede guardar.","无法保存。","저장할 수 없습니다.")+Error.Message;
            return false;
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
        if(this.Editing is not {} Edit){throw new InvalidOperationException(T("地図が開いていません。","No map is open.","No hay ningún mapa abierto.","没有打开地图。","지도가 열려 있지 않습니다."));}
        if(!Edit.Map.Contains(X,Y)||!Edit.Map.Contains(ToX,ToY)){throw new ArgumentOutOfRangeException(nameof(X),T("地図の外のマスです。","The cell is outside the map.","La casilla está fuera del mapa.","格子在地图之外。","지도 밖의 칸입니다."));}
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
    internal bool HasUnsaved=>this.Editing is {Changed:true}||this.FormDirty;
    private void NotifyUnsaved(){
        this.ReloadArmed=false;
        var Now=this.HasUnsaved;
        if(Now==this.Announced){return;}
        this.Announced=Now;
        this.UnsavedChanged?.Invoke();
    }

    private void DrawTile(SKCanvas Surface,char Symbol,int X,int Y,int Size){
        if(this.TileImage is null||this.Tiles?.Find(Symbol) is not {} Tile){return;}
        var Source=this.Tiles.TilePixels;
        var From=SKRect.Create(Tile.Index%this.Tiles.Columns*Source,Tile.Index/this.Tiles.Columns*Source,Source,Source);
        using var Pixels=SKImage.FromBitmap(this.TileImage);
        Surface.DrawImage(Pixels,From,SKRect.Create(X,Y,Size,Size),new SKSamplingOptions(SKFilterMode.Nearest));
    }

    private void Draw(){
        this.Discard=null;
        this.NotifyUnsaved();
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
