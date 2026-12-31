using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace AIGameEngine.Studio;

/// <summary>「ホーム」のタブ。ゲームを開く・作る、見本を開く、文書を読む。</summary>
public sealed partial class HomePane:Grid{
    private sealed record Topic(string Group,string Icon,string Color,string Title,string Detail,string File);
    private enum Section{Home,Create,Games,Learn,Samples}

    /// <summary>置いてある文書だけを出す。題名と説明は、文書の中身に合わせる。</summary>
    private static readonly Topic[] Topics=[
        new("基本","book","#7C3AED","エンジンの全体像","何ができて、どの部分がどうつながるかを、1 つの文書で見渡せます。","Document/lv0.md"),
        new("基本","panel","#3F7EF2","Studio の使い方","画面の並び、シーンの編集、実行までの操作をまとめています。","Document/エディタ/lv1.md"),
        new("基本","keyboard","#4FB3D9","Studio の操作コマンド","起動中の Studio を、コマンドだけで動かす方法です。","Document/Studioの操作コマンド/lv1.md"),
        new("基本","folder","#D9A441","ゲームプロジェクト","ゲームのフォルダーの中身と、保存・読み込みの決まりです。","Document/ゲームプロジェクト/lv1.md"),
        new("基本","undo","#8FA8D9","変更履歴と復元","編集を戻す、前の状態から復元する方法です。","Document/変更履歴と復元/lv1.md"),
        new("ゲーム","ai","#B16CF2","AI によるゲーム開発","AI と一緒に、企画から試遊まで進める手順です。","Document/AIによるゲーム開発/lv1.md"),
        new("ゲーム","game","#E8873A","ゲーム中の機能","音、材質、動き、粒子など、ゲームで使える部品の一覧です。","Document/ゲーム中の機能/lv1.md"),
        new("ゲーム","widget","#3C6FD6","ゲーム画面の UI","体力や文字など、ゲームの画面に重ねる表示の作り方です。","Document/ゲーム画面のUI/lv1.md"),
        new("ゲーム","top","#52C456","ドット絵の 2D","マス目の地図を歩くゲームと、その画面を作る部品です。","Document/ドット絵の2D/lv1.md"),
        new("ゲーム","layers","#7FBF7F","場面の入れ子","場面の中に、別の場面を置く方法です。","Document/場面の入れ子/lv1.md"),
        new("見た目","light","#E8C23A","照明","光源と、壁や床で跳ね返る光の扱いです。","Document/照明/lv1.md"),
        new("見た目","motion","#D6474D","視覚効果","煙、火花、爆発などの作り方です。","Document/視覚効果/lv1.md"),
        new("見た目","film","#4F9A57","シーケンサー","時間に沿って、カメラや物を動かす方法です。","Document/シーケンサー/lv1.md"),
        new("見た目","gauge","#2FC7C7","スケーラビリティ","PC の性能に合わせて、画質を選ぶ仕組みです。","Document/スケーラビリティ/lv1.md"),
        new("動き","person","#C97BD6","アニメーション","人や物の動きの、読み込みと切り替えです。","Document/アニメーション/lv1.md"),
        new("動き","contact","#E06A3A","物理演算","ぶつかる、落ちる、流れるなどの計算です。","Document/物理演算/lv1.md"),
        new("作る・配る","export","#8E9BD0","ビルド","Windows、ブラウザー、Android 向けに書き出す方法です。","Document/ビルド/lv1.md"),
        new("作る・配る","import","#5F8FA8","外部ツール連携","ほかの制作ツールとの、素材のやり取りです。","Document/外部ツール連携/lv1.md"),
    ];
    private static readonly string[] CardColors=["#7C3AED","#3F7EF2","#2FA7A7","#52A456","#C9862F","#C2474D","#B14CB8","#5F78A8"];

    private readonly Grid Side=new();
    private readonly ScrollViewer Page=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollMode=ScrollMode.Disabled};
    private GameWorkspace? Workspace;
    private string? Open;
    private Section Now=Section.Home;
    private string Group=Topics[0].Group;
    private string Template="";
    private string NewName="";

    internal Action<string> OpenWanted=static _=>{};
    internal Action<string,string> CreateWanted=static(_,_)=>{};
    internal Action ArchiveWanted=static()=>{},KeysWanted=static()=>{};
    /// <summary>エンジンのフォルダーからの相対パスで、文書を開く。</summary>
    internal Action<string> DocumentWanted=static _=>{};
    internal Action<Exception> Failed=static _=>{};

    public HomePane(){
        this.Background=Ui.Brush("UiVoid");
        this.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        this.ColumnDefinitions.Add(new());
        SetColumn(this.Page,1);
        this.Children.Add(this.Side);
        this.Children.Add(this.Page);
    }
    /// <summary>ゲームの一覧を読み直して出す。</summary>
    internal void ShowGames(GameWorkspace From,string? Current){
        this.Workspace=From;
        this.Open=Current;
        if(this.Template.Length==0){this.Template=From.Templates[0];}
        this.Rebuild();
    }
    internal void Rebuild(){
        if(this.Workspace==null){return;}
        this.ShowSide();
        this.ShowPage();
    }
    internal void FocusFirst(){
        this.UpdateLayout();
        (Microsoft.UI.Xaml.Input.FocusManager.FindFirstFocusableElement(this.Page) as Control)?.Focus(FocusState.Programmatic);
    }
    /// <summary>作る画面を開く。</summary>
    internal void ShowCreate()=>this.Turn(Section.Create);
    private void Turn(Section Next){
        this.Now=Next;
        this.Rebuild();
        this.Page.ChangeView(null,0,null,disableAnimation:true);
        UiMotion.Enter(this.Page,160,8);
    }

    // ---- 左の列 ----

    private void ShowSide(){
        this.Side.Children.Clear();
        this.Side.RowDefinitions.Clear();
        this.Side.RowDefinitions.Add(new());
        this.Side.RowDefinitions.Add(new(){Height=GridLength.Auto});
        this.Side.Width=UiScale.Size(250);
        this.Side.Background=Ui.Brush("UiPanel");
        var Top=new StackPanel{Spacing=2,Padding=new(14,20,14,14)};
        var Brand=new Grid{ColumnSpacing=12,Margin=new(0,0,0,14)};
        Brand.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Brand.ColumnDefinitions.Add(new());
        Brand.Children.Add(new StudioMark{Width=UiScale.Size(46),Height=UiScale.Size(46)});
        var Name=new TextBlock{Text="AIGameEngine\nStudio",FontSize=UiScale.Title,VerticalAlignment=VerticalAlignment.Center};
        SetColumn(Name,1);
        Brand.Children.Add(Name);
        Top.Children.Add(Brand);
        var Make=Ui.PrimaryButton("plus","新規プロジェクト",()=>this.Turn(Section.Create));
        var Mine=Ui.Button("folder","マイプロジェクト",()=>this.Turn(Section.Games));
        foreach(var Item in new[]{Make,Mine}){
            Item.HorizontalAlignment=HorizontalAlignment.Stretch;
            Item.HorizontalContentAlignment=HorizontalAlignment.Center;
            Item.MinHeight=UiScale.Size(36);
            Top.Children.Add(Item);
        }
        Top.Children.Add(new Border{Height=10});
        this.Nav(Top,"home","ホーム",Section.Home);
        this.Nav(Top,"book","入門コンテンツ",Section.Learn);
        this.Nav(Top,"cube","サンプルプロジェクト",Section.Samples);
        Top.Children.Add(new TextBlock{Text="リソース",FontSize=UiScale.Small,Foreground=Ui.Brush("UiSub"),Margin=new(8,16,0,2)});
        if(this.HasFile(Topics[0].File)){Top.Children.Add(Row("file","全体仕様を読む",()=>this.DocumentWanted(Topics[0].File)));}
        Top.Children.Add(Row("keyboard","キー操作の一覧",()=>this.KeysWanted()));
        Top.Children.Add(Row("import","ZIP からゲームを取り込む",()=>this.ArchiveWanted()));
        this.Side.Children.Add(new ScrollViewer{Content=Top,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollMode=ScrollMode.Disabled});
        var Bottom=new StackPanel{Spacing=2,Padding=new(14,8,14,14)};
        Bottom.Children.Add(new TextBlock{Text="スタートアップ時にロード",FontSize=UiScale.Small,Foreground=Ui.Brush("UiSub")});
        var First=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch,ItemsSource=new[]{"ホームパネル","最後に開いたゲーム"},SelectedIndex=StudioSettings.StartAtHome?0:1};
        AutomationProperties.SetName(First,"スタートアップ時にロード");
        First.SelectionChanged+=(_,_)=>{
            try{StudioSettings.StartAtHome=First.SelectedIndex==0;}
            catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){this.Failed(Error);}
        };
        Bottom.Children.Add(First);
        SetRow(Bottom,1);
        this.Side.Children.Add(Bottom);
    }
    private void Nav(StackPanel Rows,string Icon,string Label,Section Target){
        var Item=Row(Icon,Label,()=>this.Turn(Target));
        if(this.Now==Target){Item.Background=Ui.Brush("UiVioletDim");}
        Rows.Children.Add(Item);
    }
    private static Button Row(string Icon,string Label,Action Run){
        var Made=Ui.Button(Icon,Label,Run);
        Made.Style=Ui.Style("UiMenuItem");
        Made.Background=Ui.Brush("UiPanel");
        Made.HorizontalAlignment=HorizontalAlignment.Stretch;
        return Made;
    }
    private bool HasFile(string Relative)=>this.Workspace is {} Found&&File.Exists(Path.Combine(Found.EngineRoot,Relative));

    // ---- 右のページ ----

    private void ShowPage(){
        var Rows=new StackPanel{Spacing=14,Padding=new(28,24,28,28),MaxWidth=UiScale.Size(1240),HorizontalAlignment=HorizontalAlignment.Stretch};
        this.Page.Content=Rows;
        var From=this.Workspace!;
        switch(this.Now){
            case Section.Create:
                this.ShowCreatePage(Rows,From);
                break;
            case Section.Games:
                Head(Rows,"マイプロジェクト","このフォルダーにあるゲームです。  "+From.GamesRoot);
                this.GameCards(Rows,From.Games());
                break;
            case Section.Samples:
                Head(Rows,"サンプルプロジェクト","エンジンの機能を試すための見本です。写しではなく元の場所を開くので、編集するとエンジンの試験にも反映されます。");
                var Demos=From.Demos();
                if(Demos.Length==0){Rows.Children.Add(Ui.Text("このエンジンのフォルダーには、見本が入っていません。",Quiet:true));}
                Rows.Children.Add(Cards(Demos.Select(Item=>this.Card("cube",ColorOf(Item.Name),this.Open==Item.Name?"開いています":"見本",Item.Title,Item.Name,()=>this.OpenWanted(Item.Name)))));
                break;
            case Section.Learn:
                this.ShowLearnPage(Rows);
                break;
            default:
                this.ShowHomePage(Rows,From);
                break;
        }
    }
    private void ShowHomePage(StackPanel Rows,GameWorkspace From){
        var Games=From.Games();
        if(this.Open is {} Now){
            Head(Rows,"続きから","前に開いていたゲームを、そのまま続けられます。");
            Rows.Children.Add(this.BigCard("game",ColorOf(Now),"ゲーム",Now,"レベルの編集画面へ進みます。上の「レベル」のタブからも、いつでも戻れます。",()=>this.OpenWanted(Now)));
        }else{
            Head(Rows,"はじめましょう","テンプレートを選ぶと、すぐに動かせるゲームができます。");
            Rows.Children.Add(this.BigCard("plus",CardColors[0],"テンプレート","新しいゲームを作る","一人称、三人称、見下ろし、乗り物から選べます。",()=>this.Turn(Section.Create)));
        }
        var Others=Games.Where(Name=>Name!=this.Open).Take(4).ToArray();
        if(Others.Length>0){
            Heading(Rows,"ほかのゲーム");
            this.GameCards(Rows,Others);
        }
        var Read=Topics.Where(Item=>this.HasFile(Item.File)).Take(4).ToArray();
        if(Read.Length>0){
            Heading(Rows,"入門コンテンツ");
            Rows.Children.Add(Cards(Read.Select(this.TopicCard)));
        }
    }
    private void ShowLearnPage(StackPanel Rows){
        Head(Rows,"入門コンテンツ","エンジンに付いている文書です。いつも使っているアプリで開きます。");
        var Found=Topics.Where(Item=>this.HasFile(Item.File)).ToArray();
        if(Found.Length==0){
            Rows.Children.Add(Ui.Text("このエンジンのフォルダーには、文書が入っていません。",Quiet:true));
            return;
        }
        var Groups=Found.Select(static Item=>Item.Group).Distinct().ToArray();
        if(!Groups.Contains(this.Group)){this.Group=Groups[0];}
        var Chips=new StackPanel{Orientation=Orientation.Horizontal,Spacing=2};
        foreach(var Name in Groups){
            var Chip=new Button{Content=Name,CornerRadius=new(UiScale.Size(14)),Padding=new(1),Background=Ui.Brush(Name==this.Group?"UiViolet":"UiCell")};
            AutomationProperties.SetName(Chip,"分類 "+Name);
            Chip.Click+=(_,_)=>{
                this.Group=Name;
                this.ShowPage();
            };
            Chips.Children.Add(Chip);
        }
        Rows.Children.Add(new ScrollViewer{Content=Chips,HorizontalScrollMode=ScrollMode.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollMode=ScrollMode.Disabled});
        var Shown=Found.Where(Item=>Item.Group==this.Group).ToArray();
        var First=Shown[0];
        Rows.Children.Add(this.BigCard(First.Icon,First.Color,"文書",First.Title,First.Detail,()=>this.DocumentWanted(First.File)));
        Rows.Children.Add(Cards(Shown.Skip(1).Select(this.TopicCard)));
    }
    private void ShowCreatePage(StackPanel Rows,GameWorkspace From){
        Head(Rows,"新規プロジェクト","テンプレートを選び、名前を付けて作ります。");
        var Choices=From.Templates.Select(Name=>{
            var Made=this.Card(TemplateIcon(Name),ColorOf(Name),Name==this.Template?"選択中":"テンプレート",TemplateTitle(Name),Name,()=>{
                this.Template=Name;
                this.ShowPage();
            });
            if(Name==this.Template){Made.BorderBrush=Ui.Brush("UiFocus");}
            return Made;
        });
        Rows.Children.Add(Cards(Choices));
        var Line=new Grid{ColumnSpacing=2,MaxWidth=UiScale.Size(620),HorizontalAlignment=HorizontalAlignment.Left};
        Line.ColumnDefinitions.Add(new(){Width=new(UiScale.Size(420))});
        Line.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var Name=new TextBox{Text=this.NewName,PlaceholderText="ゲームの名前（英字で始める）",VerticalAlignment=VerticalAlignment.Bottom};
        AutomationProperties.SetName(Name,"ゲームの名前");
        Name.TextChanged+=(_,_)=>this.NewName=Name.Text;
        Name.KeyDown+=(_,Args)=>{
            if(Args.Key==Windows.System.VirtualKey.Enter){
                Args.Handled=true;
                this.Create();
            }
        };
        Line.Children.Add(Name);
        var Make=Ui.PrimaryButton("plus","作成",this.Create);
        AutomationProperties.SetName(Make,"ゲームを作成");
        SetColumn(Make,1);
        Line.Children.Add(Make);
        Rows.Children.Add(Line);
    }
    private void Create(){
        var Before=this.Open;
        this.CreateWanted(this.NewName.Trim(),this.Template);
        if(this.Open!=Before){this.NewName="";}
    }
    /// <summary>試験から、画面と同じ道筋で作る。</summary>
    internal void Create(string Name,string From){
        (this.NewName,this.Template)=(Name,From);
        this.Create();
    }
    private void GameCards(StackPanel Rows,string[] Names){
        if(Names.Length==0){
            Rows.Children.Add(Ui.Text("まだゲームがありません。「新規プロジェクト」から作れます。",Quiet:true));
            return;
        }
        Rows.Children.Add(Cards(Names.Select(Name=>this.Card("game",ColorOf(Name),this.Open==Name?"開いています":"ゲーム",Name,"",()=>this.OpenWanted(Name)))));
    }
    private Button TopicCard(Topic Item)=>this.Card(Item.Icon,Item.Color,"文書",Item.Title,Item.Detail,()=>this.DocumentWanted(Item.File));

    // ---- カード ----

    private static void Head(StackPanel Rows,string Title,string Detail){
        Rows.Children.Add(new TextBlock{Text=Title,FontSize=UiScale.Size(26),FontWeight=Microsoft.UI.Text.FontWeights.SemiBold});
        Rows.Children.Add(Ui.Text(Detail,Quiet:true));
    }
    private static void Heading(StackPanel Rows,string Title)=>Rows.Children.Add(new TextBlock{Text=Title,FontSize=UiScale.Title,Margin=new(0,10,0,-4)});
    private static CardPanel Cards(IEnumerable<Button> Items){
        var Made=new CardPanel{Least=UiScale.Size(220),Gap=12};
        foreach(var Item in Items){Made.Children.Add(Item);}
        return Made;
    }
    private static string ColorOf(string Name)=>CardColors[(int)(Contracts.Fnv1aHash64.ComputeString(Name)%(ulong)CardColors.Length)];
    private Button Card(string Icon,string Color,string Kind,string Title,string Detail,Action Run){
        var Look=new Grid();
        Look.RowDefinitions.Add(new(){Height=new(UiScale.Size(112))});
        Look.RowDefinitions.Add(new());
        Look.Children.Add(Picture(Icon,Color,UiScale.Size(46)));
        var Texts=Words(Kind,Title,Detail,UiScale.Text*1.08);
        Texts.MinHeight=UiScale.Size(92);
        SetRow(Texts,1);
        Look.Children.Add(Texts);
        return Frame(Look,Title,Run);
    }
    private Button BigCard(string Icon,string Color,string Kind,string Title,string Detail,Action Run){
        var Look=new Grid();
        var Narrow=this.ActualWidth>0&&this.ActualWidth<UiScale.Size(880);
        var Texts=Words(Kind,Title,Detail,UiScale.Size(22));
        Texts.Padding=new(22,20,22,20);
        Texts.VerticalAlignment=VerticalAlignment.Center;
        Texts.Children.Add(new TextBlock{Text="始める →",Foreground=Ui.Brush("UiVioletSoft"),Margin=new(0,10,0,0)});
        var Art=Picture(Icon,Color,UiScale.Size(96));
        if(Narrow){
            Look.RowDefinitions.Add(new(){Height=new(UiScale.Size(170))});
            Look.RowDefinitions.Add(new(){Height=GridLength.Auto});
            SetRow(Texts,1);
        }else{
            Look.MinHeight=UiScale.Size(260);
            Look.ColumnDefinitions.Add(new(){Width=new(1.5,GridUnitType.Star)});
            Look.ColumnDefinitions.Add(new());
            SetColumn(Texts,1);
        }
        Look.Children.Add(Art);
        Look.Children.Add(Texts);
        return Frame(Look,Title,Run);
    }
    private static StackPanel Words(string Kind,string Title,string Detail,double Size){
        var Rows=new StackPanel{Spacing=2,Padding=new(12,9,12,10)};
        Rows.Children.Add(new TextBlock{Text=Kind,FontSize=UiScale.Small,Foreground=Ui.Brush("UiSub")});
        Rows.Children.Add(new TextBlock{Text=Title,FontSize=Size,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,MaxLines=2,TextTrimming=TextTrimming.CharacterEllipsis});
        if(Detail.Length>0){Rows.Children.Add(new TextBlock{Text=Detail,FontSize=UiScale.Small,Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap,MaxLines=3,TextTrimming=TextTrimming.CharacterEllipsis});}
        return Rows;
    }
    private static Button Frame(Grid Look,string Name,Action Run){
        var Made=new Button{Style=Ui.Style("UiBare"),Background=Ui.Brush("UiPanel"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new(1),CornerRadius=new(10),
            HorizontalAlignment=HorizontalAlignment.Stretch,Content=new Border{CornerRadius=new(9),Child=Look}};
        AutomationProperties.SetName(Made,Name);
        Made.Click+=(_,_)=>Run();
        return Made;
    }
    /// <summary>色の移り変わりと、大きなアイコンで作る絵。</summary>
    private static Grid Picture(string Icon,string Color,double Size){
        var Tone=((SolidColorBrush)Ui.Tint(Color)).Color;
        var Fill=new LinearGradientBrush{StartPoint=new(0,0),EndPoint=new(1,1)};
        Fill.GradientStops.Add(new(){Offset=0,Color=Shade(Tone,.78)});
        Fill.GradientStops.Add(new(){Offset=1,Color=Shade(Tone,.22)});
        var Made=new Grid{Background=Fill};
        var Across=(float)(Size*1.9);
        var Ring=new Microsoft.UI.Xaml.Shapes.Path{Data=SmoothStroke.Ring(Across/2,(Across-1)/2,1),Fill=Ui.Brush("UiInk"),Width=Across,Height=Across,Opacity=.18,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        Made.Children.Add(Ring);
        Made.Children.Add(new Viewbox{Width=Size,Height=Size,Child=new UiIcon(Icon){Foreground=Ui.Brush("UiInk")}});
        return Made;
        static Windows.UI.Color Shade(Windows.UI.Color From,double By)=>Windows.UI.Color.FromArgb(255,(byte)(From.R*By),(byte)(From.G*By),(byte)(From.B*By));
    }
    private static string TemplateIcon(string Name){
        switch(Name){
            case "FirstPerson":return "eye";
            case "ThirdPerson":return "person";
            case "TopDown":return "top";
            case "Vehicle":return "car";
            default:return "game";
        }
    }
    private static string TemplateTitle(string Name){
        switch(Name){
            case "FirstPerson":return "一人称";
            case "ThirdPerson":return "三人称";
            case "TopDown":return "見下ろし";
            case "Vehicle":return "乗り物";
            default:return Name;
        }
    }
}

/// <summary>同じ幅のカードを、入るだけ横に並べて折り返す。</summary>
public sealed partial class CardPanel:Panel{
    internal double Least=220,Gap=12;

    private (int Columns,double Width) Fit(double Room){
        if(double.IsInfinity(Room)){Room=this.Least*4+this.Gap*3;}
        var Columns=Math.Clamp((int)((Room+this.Gap)/(this.Least+this.Gap)),1,4);
        return (Columns,Math.Max(0,(Room-this.Gap*(Columns-1))/Columns));
    }
    protected override Size MeasureOverride(Size Room){
        var (Columns,Width)=this.Fit(Room.Width);
        double Tall=0,Row=0;
        for(var Index=0;Index<this.Children.Count;Index++){
            this.Children[Index].Measure(new(Width,double.PositiveInfinity));
            Row=Math.Max(Row,this.Children[Index].DesiredSize.Height);
            if(Index%Columns==Columns-1||Index==this.Children.Count-1){
                Tall+=Row+this.Gap;
                Row=0;
            }
        }
        return new(Width*Columns+this.Gap*(Columns-1),Math.Max(0,Tall-this.Gap));
    }
    protected override Size ArrangeOverride(Size Room){
        var (Columns,Width)=this.Fit(Room.Width);
        double Top=0;
        for(var From=0;From<this.Children.Count;From+=Columns){
            var To=Math.Min(this.Children.Count,From+Columns);
            double Tall=0;
            for(var Index=From;Index<To;Index++){Tall=Math.Max(Tall,this.Children[Index].DesiredSize.Height);}
            for(var Index=From;Index<To;Index++){this.Children[Index].Arrange(new((Index-From)*(Width+this.Gap),Top,Width,Tall));}
            Top+=Tall+this.Gap;
        }
        return Room;
    }
}
