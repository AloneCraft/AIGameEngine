using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI.Core;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// ゲームのファイルと取り込んだアセットを、フォルダーの木とタイルで見せる。
/// 一覧の計算は <see cref="ContentLibrary"/> が行い、開く・足す・取り込むなどの処理は画面側に任せる。
/// </summary>
public sealed partial class ContentBrowserPane:Grid{
    private const string CollectionStart="collection:";
    private static readonly ContentLibrary Nothing=new([],[]);

    private readonly Grid Tools=new(){ColumnSpacing=2,Padding=new(1)};
    private readonly Grid Body=new();
    private readonly Grid Main=new();
    private readonly StackPanel Crumbs=new(){Orientation=Orientation.Horizontal};
    private readonly ScrollViewer CrumbScroll=new(){HorizontalScrollMode=ScrollMode.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,
        VerticalScrollMode=ScrollMode.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
    private readonly Dictionary<string,string[]> Collections=new(StringComparer.Ordinal);
    private readonly HashSet<ContentType> Types=[];
    private readonly HashSet<string> Expanded=new(StringComparer.OrdinalIgnoreCase){ContentLibrary.Game};
    private readonly ContentTrail Trail=new();
    private List<string> Favorites=[];
    private Button Back=new(),Forward=new(),Filter=new();
    private ToggleButton Lock=new();
    private TextBox Search=new();
    private TextBlock Count=new();
    private ContentLibrary Library=Nothing;
    private string? Game;
    private bool ByType,HideSide,HideFolders,Locked;
    private string Query="";

    /// <summary>「追加」を押した。引数は、メニューを出す場所。</summary>
    internal Action<FrameworkElement> AddWanted=static _=>{};
    internal Action ImportWanted=static()=>{},SaveWanted=static()=>{};
    internal Action<ContentItem> OpenWanted=static _=>{};
    internal Action<ContentItem?> Picked=static _=>{};
    /// <summary>右クリックのメニューに足す項目。</summary>
    internal Func<ContentItem?,IEnumerable<(string Icon,string Label,Action Run)>> MenuWanted=static _=>[];
    /// <summary>つかんだ物を渡せるなら、中身を書いて真を返す。</summary>
    internal Func<ContentItem,DataPackage,bool> DragWanted=static(_,_)=>false;
    internal Action DragEnded=static()=>{};
    /// <summary>縮小画像の元。裏のスレッドで呼ぶ。</summary>
    internal Func<ContentItem,Stream?> PictureWanted=static _=>null;
    internal Action<Exception> Failed=static _=>{};
    /// <summary>名前を変えられる物か。</summary>
    internal Func<ContentItem,bool> CanRename=static _=>false;
    /// <summary>入力された新しい名前（後ろの部分を除く）で、名前を変える。</summary>
    internal Action<ContentItem,string> RenameWanted=static(_,_)=>{};

    public ContentBrowserPane(){
        this.RowDefinitions.Add(new(){Height=GridLength.Auto});
        this.RowDefinitions.Add(new());
        this.Body.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        this.Body.ColumnDefinitions.Add(new());
        SetRow(this.Body,1);
        this.Children.Add(this.Tools);
        this.Children.Add(this.Body);
        this.InitializeTiles();
        this.InitializeSide();
        this.SizeChanged+=(_,_)=>this.ShowSide();
        this.PreviewKeyDown+=this.HandleKey;
        this.Rebuild();
    }

    /// <summary>今いる場所の、ゲームのフォルダーからの相対パス。「コンテンツ」の外にいるときは空。</summary>
    internal string GameFolder=>ContentLibrary.FileOf(this.Trail.Current)??"";
    /// <summary>今いる場所。コレクションを見ているときは「collection:名前」。</summary>
    internal string Place=>this.Trail.Current;
    internal ContentItem? Selected=>this.Chosen.Count==1?this.Items.FirstOrDefault(Item=>this.Chosen.Contains(Item.Path)):null;

    /// <summary>別のゲームを開いた。お気に入りとコレクションを読み直し、「コンテンツ」から始める。</summary>
    internal void OpenGame(string? Name){
        this.FinishRename(Keep:false);
        this.Game=Name;
        this.Library=Nothing;
        this.Collections.Clear();
        this.Favorites=[];
        if(Name!=null){
            this.Favorites=[..StudioSettings.Favorites(Name)];
            foreach(var (Label,Paths) in StudioSettings.Collections(Name)){this.Collections[Label]=Paths;}
        }
        this.FoldEmpty();
        this.Expanded.Clear();
        this.Expanded.Add(ContentLibrary.Game);
        this.Trail.Clear(ContentLibrary.Game);
        this.Search.Text="";
        this.Chosen.Clear();
        this.ForgetPictures();
        this.ShowAll();
    }
    /// <summary>ファイルが変わった。今いる場所と、選んでいる物は、残っていれば保つ。</summary>
    internal void ShowLibrary(ContentLibrary Next){
        // 名前を打っている間は並べ直さない。打ち終わってから出す。
        if(this.EndRename!=null){this.Waiting=Next;return;}
        this.Library=Next;
        this.ShowAll();
    }
    /// <summary>開いた物を示す。鍵をかけている間と、もうその場所にいるときは、場所を移さない。</summary>
    internal void Follow(string Path){
        if(this.Library.Find(Path) is not {} Found){return;}
        var Place=Path.LastIndexOf('/') is >0 and var Slash?Path[..Slash]:ContentLibrary.Root;
        if(this.Items.All(Item=>Item.Path!=Found.Path)){
            if(this.Locked){return;}
            this.Go(Place);
        }
        this.Choose(Found.Path);
        this.Reveal(Found.Path);
    }

    // ---- 上の 2 段 ----

    /// <summary>文字の大きさが変わったときも、作り直す。</summary>
    internal void Rebuild(){
        this.Tools.Children.Clear();
        this.Tools.ColumnDefinitions.Clear();
        var Add=Ui.Button("plus",T("追加","Add","Añadir","添加","추가"));
        Add.Click+=(_,_)=>this.AddWanted(Add);
        this.Back=Ui.IconButton("back",T("戻る","Back","Atrás","后退","뒤로"),()=>this.Step(this.Trail.Back));
        this.Forward=Ui.IconButton("forward",T("進む","Forward","Adelante","前进","앞으로"),()=>this.Step(this.Trail.Forward));
        this.Lock=new ToggleButton{IsChecked=this.Locked};
        Ui.SetIcon(this.Lock,"lock");
        AutomationProperties.SetName(this.Lock,T("場所を固定","Lock location","Fijar ubicación","锁定位置","위치 고정"));
        ToolTipService.SetToolTip(this.Lock,T("ファイルを開いても、ここで見ているフォルダーを変えない","Keep this folder even when a file is opened","Mantener esta carpeta aunque se abra un archivo","打开文件时不改变这里显示的文件夹","파일을 열어도 여기 폴더를 바꾸지 않음"));
        this.Lock.Click+=(_,_)=>this.Locked=this.Lock.IsChecked==true;
        var Gear=Ui.IconButton("gear",T("コンテンツブラウザの設定","Content browser settings","Ajustes del explorador de contenido","内容浏览器设置","콘텐츠 브라우저 설정"));
        Gear.Click+=(_,_)=>this.ShowOptions(Gear);
        Put(Add);
        Put(Ui.Button("import",T("インポート","Import","Importar","导入","가져오기"),()=>this.ImportWanted()));
        Put(Ui.Button("save",T("すべて保存","Save all","Guardar todo","全部保存","모두 저장"),()=>this.SaveWanted()));
        Put(new Border{Style=Ui.Style("UiBarDivider")});
        Put(this.Back);
        Put(this.Forward);
        this.CrumbScroll.Content=this.Crumbs;
        Put(this.CrumbScroll,Wide:true);
        Put(this.Lock);
        Put(Gear);

        this.Main.Children.Clear();
        this.Main.RowDefinitions.Clear();
        this.Main.RowDefinitions.Add(new(){Height=GridLength.Auto});
        this.Main.RowDefinitions.Add(new());
        this.Main.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var Bar=new Grid{ColumnSpacing=2,Padding=new(4,0,4,4)};
        this.Filter=Ui.Button("filter",T("フィルター","Filter","Filtro","筛选","필터"));
        this.Filter.Click+=(_,_)=>this.ShowFilters();
        this.Search=new TextBox{Text=this.Query};
        this.Search.TextChanged+=(_,_)=>{
            if(this.Query==this.Search.Text){return;}
            this.Query=this.Search.Text;
            this.ShowItems();
        };
        var Order=Ui.IconButton("sort",T("並べ替え","Sort","Ordenar","排序","정렬"));
        Order.Click+=(_,_)=>this.ShowOrder(Order);
        Bar.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Bar.ColumnDefinitions.Add(new());
        Bar.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Bar.Children.Add(this.Filter);
        SetColumn(this.Search,1);
        Bar.Children.Add(this.Search);
        SetColumn(Order,2);
        Bar.Children.Add(Order);
        this.Main.Children.Add(Bar);
        SetRow(this.Scroll,1);
        this.Main.Children.Add(this.Scroll);
        this.Count=new TextBlock{Margin=new(8,3),FontSize=UiScale.Small,Foreground=Ui.Brush("UiSub")};
        SetRow(this.Count,2);
        this.Main.Children.Add(this.Count);
        if(this.Main.Parent==null){
            SetColumn(this.Main,1);
            this.Body.Children.Add(this.Main);
        }
        this.ShowAll();
        void Put(FrameworkElement Item,bool Wide=false){
            SetColumn(Item,this.Tools.ColumnDefinitions.Count);
            this.Tools.ColumnDefinitions.Add(new(){Width=Wide?new(1,GridUnitType.Star):GridLength.Auto});
            this.Tools.Children.Add(Item);
        }
    }
    private void Step(Action Move){
        Move();
        this.ShowAll();
    }
    private void Go(string Path){
        this.Trail.Go(Path);
        for(var Slash=Path.LastIndexOf('/');Slash>0;Slash=Path.LastIndexOf('/',Slash-1)){this.Expanded.Add(Path[..Slash]);}
        this.Chosen.Clear();
        this.Picked(null);
        this.Search.Text="";
        this.ShowAll();
    }
    private void ShowAll(){
        var Here=this.Trail.Current;
        // 消えたフォルダーにいたら、残っている親へ移る。
        if(!this.IsCollection(Here,out var Label)){
            var Near=this.Library.Nearest(Here);
            if(Near!=Here&&!ReferenceEquals(this.Library,Nothing)){this.Trail.Go(Near);}
        }else if(!this.Collections.ContainsKey(Label)){this.Trail.Go(ContentLibrary.Game);}
        this.Back.IsEnabled=this.Trail.CanGoBack;
        this.Forward.IsEnabled=this.Trail.CanGoForward;
        this.ShowCrumbs();
        this.ShowSideRows();
        this.ShowItems();
    }
    private bool IsCollection(string Place,out string Name){
        var Found=Place.StartsWith(CollectionStart,StringComparison.Ordinal);
        Name=Found?Place[CollectionStart.Length..]:"";
        return Found;
    }
    private string PlaceName=>this.IsCollection(this.Trail.Current,out var Name)?Name:this.Library.FolderName(this.Library.Nearest(this.Trail.Current));
    private void ShowCrumbs(){
        this.Crumbs.Children.Clear();
        if(this.IsCollection(this.Trail.Current,out var Name)){
            this.Crumbs.Children.Add(Ui.Button("collection",Name));
        }else{
            foreach(var Step in this.Library.Crumbs(this.Library.Nearest(this.Trail.Current))){
                if(this.Crumbs.Children.Count>0){this.Crumbs.Children.Add(new UiIcon("right"){Foreground=Ui.Brush("UiSub")});}
                var Label=new Button{Content=Step.Name,Style=Ui.Style("UiQuiet")};
                AutomationProperties.SetName(Label,T($"{Step.Name} へ移動",$"Go to {Step.Name}",$"Ir a {Step.Name}",$"前往 {Step.Name}",$"{Step.Name}(으)로 이동"));
                Label.Click+=(_,_)=>this.Go(Step.Path);
                this.Crumbs.Children.Add(Label);
            }
        }
        var Hint=T($"検索 {this.PlaceName}",$"Search {this.PlaceName}",$"Buscar en {this.PlaceName}",$"搜索 {this.PlaceName}",$"{this.PlaceName} 검색");
        this.Search.PlaceholderText=Hint;
        AutomationProperties.SetName(this.Search,Hint);
    }
    private void ShowFilters(){
        var Panel=new StackPanel{Spacing=UiScale.Gap,MinWidth=UiScale.Size(200)};
        foreach(var Type in ContentType.All){
            var Item=new CheckBox{IsChecked=this.Types.Contains(Type)};
            AutomationProperties.SetName(Item,Type.Name);
            Item.Content=Ui.Line(Type.Icon,Type.Name,null,Ui.Tint(Type.Color));
            Item.Click+=(_,_)=>{
                if(Item.IsChecked==true){this.Types.Add(Type);}else{this.Types.Remove(Type);}
                this.ShowItems();
            };
            Panel.Children.Add(Item);
        }
        Panel.Children.Add(Ui.Divider());
        Panel.Children.Add(Ui.Button("close",T("絞り込みをやめる","Clear filters","Quitar filtros","清除筛选","필터 해제"),()=>{
            this.Types.Clear();
            foreach(var Item in Panel.Children.OfType<CheckBox>()){Item.IsChecked=false;}
            this.ShowItems();
        }));
        Ui.Flyout(new ScrollViewer{Content=Panel,MaxHeight=UiScale.Size(460)}).ShowAt(this.Filter);
    }
    private void ShowOrder(FrameworkElement Anchor)=>this.ShowChoices(Anchor,[(T("名前","Name","Nombre","名称","이름"),!this.ByType,()=>this.ByType=false),(T("種類","Type","Tipo","类型","종류"),this.ByType,()=>this.ByType=true)],this.ShowItems);
    private void ShowOptions(FrameworkElement Anchor){
        var Size=this.TileSize;
        this.ShowChoices(Anchor,[
            (T("小さいタイル","Small tiles","Mosaicos pequeños","小图标","작은 타일"),Size==0,()=>this.Resize(0)),(T("中くらいのタイル","Medium tiles","Mosaicos medianos","中图标","중간 타일"),Size==1,()=>this.Resize(1)),(T("大きいタイル","Large tiles","Mosaicos grandes","大图标","큰 타일"),Size==2,()=>this.Resize(2)),
            (T("フォルダーのタイルを出す","Show folder tiles","Mostrar carpetas como mosaicos","显示文件夹图标","폴더 타일 표시"),!this.HideFolders,()=>this.HideFolders^=true),(T("左の列を出す","Show left column","Mostrar columna izquierda","显示左栏","왼쪽 열 표시"),!this.HideSide,()=>this.HideSide^=true),
        ],()=>{
            this.ShowSide();
            this.ShowItems();
        });
    }
    private void Resize(int Size){
        this.TileSize=Size;
        this.Save(()=>StudioSettings.ContentTile=Size);
    }
    private void ShowChoices(FrameworkElement Anchor,(string Label,bool On,Action Pick)[] Choices,Action After){
        var Panel=new StackPanel{Spacing=UiScale.Gap,MinWidth=UiScale.Size(180)};
        var Popup=Ui.Flyout(Panel);
        foreach(var (Label,On,Pick) in Choices){
            var Item=new CheckBox{IsChecked=On};
            Ui.SetLabel(Item,Label);
            Item.Click+=(_,_)=>{
                Popup.Hide();
                Pick();
                After();
            };
            Panel.Children.Add(Item);
        }
        Popup.ShowAt(Anchor);
    }

    // ---- キー操作 ----

    /// <summary>タイルに移る。まだ何も選んでいなければ、先頭から始める。</summary>
    internal bool FocusItems(){
        if(this.Items.Length==0){return this.Search.Focus(FocusState.Keyboard);}
        this.UpdateLayout();
        this.FocusTile(Math.Max(0,Array.FindIndex(this.Items,Item=>this.Chosen.Contains(Item.Path))));
        return true;
    }
    private void HandleKey(object Sender,KeyRoutedEventArgs Args){
        if(Args.OriginalSource is TextBox){
            if(Args.Key==VirtualKey.Down&&ReferenceEquals(Args.OriginalSource,this.Search)&&this.Items.Length>0){
                Args.Handled=true;
                this.FocusTile(0);
            }
            return;
        }
        if(Args.OriginalSource is not Button{Tag:ContentItem Item}){return;}
        var At=Array.FindIndex(this.Items,Found=>Found.Path==Item.Path);
        if(At<0){return;}
        var Next=Args.Key switch{
            VirtualKey.Left=>At-1,
            VirtualKey.Right=>At+1,
            VirtualKey.Up=>At-this.Columns,
            VirtualKey.Down=>At+this.Columns,
            VirtualKey.Home=>0,
            VirtualKey.End=>this.Items.Length-1,
            _=>-2,
        };
        if(Next!=-2){
            Args.Handled=true;
            if(Next>=0&&Next<this.Items.Length){
                this.Choose(this.Items[Next].Path);
                this.FocusTile(Next);
            }
            return;
        }
        if(Args.Key==VirtualKey.F2){
            Args.Handled=true;
            this.Choose(Item.Path);
            this.BeginRename(Item);
        }else if(Args.Key==VirtualKey.Enter){
            Args.Handled=true;
            this.Open(Item);
        }else if(Args.Key==VirtualKey.Back&&this.Trail.Current!=ContentLibrary.Root){
            Args.Handled=true;
            var Slash=this.Trail.Current.LastIndexOf('/');
            var Up=ContentLibrary.Root;
            if(this.IsCollection(this.Trail.Current,out _)){Up=ContentLibrary.Game;}
            else if(Slash>0){Up=this.Trail.Current[..Slash];}
            this.Go(Up);
            this.FocusItems();
        }
    }
    private static bool IsDown(VirtualKey Key)=>(InputKeyboardSource.GetKeyStateForCurrentThread(Key)&CoreVirtualKeyStates.Down)!=0;
}
