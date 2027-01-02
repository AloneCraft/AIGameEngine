using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>「ホーム」のタブ。ゲームを開く・作る、見本を開く、文書を読む。</summary>
public sealed partial class HomePane:Grid{
    private sealed record Topic(string Group,string Icon,string Color,string Title,string Detail,string File);
    private enum Section{Home,Create,Games,Learn,Samples}

    /// <summary>置いてある文書だけを出す。題名と説明は、文書の中身に合わせる。</summary>
    private static Topic[] Topics=>[
        new(T("基本","Basics","Básico","基础","기본"),"book","#7C3AED",T("エンジンの全体像","Engine overview","Visión general del motor","引擎概览","엔진 전체 개요"),T("何ができて、どの部分がどうつながるかを、1 つの文書で見渡せます。","One document that shows what the engine can do and how its parts connect.","Un solo documento con lo que puede hacer el motor y cómo se conectan sus partes.","一篇文档看懂引擎能做什么、各部分如何关联。","무엇을 할 수 있고 각 부분이 어떻게 이어지는지 문서 하나로 살펴봅니다."),"Document/lv0.md"),
        new(T("基本","Basics","Básico","基础","기본"),"panel","#3F7EF2",T("Studio の使い方","Using Studio","Cómo usar Studio","Studio 使用方法","Studio 사용법"),T("画面の並び、シーンの編集、実行までの操作をまとめています。","Screen layout, scene editing and running the game.","Disposición de la pantalla, edición de escenas y ejecución.","界面布局、场景编辑和运行操作。","화면 배치, 씬 편집, 실행까지의 조작을 정리했습니다."),"Document/エディタ/lv1.md"),
        new(T("基本","Basics","Básico","基础","기본"),"keyboard","#4FB3D9",T("Studio の操作コマンド","Studio commands","Comandos de Studio","Studio 操作命令","Studio 조작 명령"),T("起動中の Studio を、コマンドだけで動かす方法です。","How to drive a running Studio with commands only.","Cómo manejar un Studio abierto solo con comandos.","只用命令操作运行中的 Studio。","실행 중인 Studio를 명령만으로 움직이는 방법입니다."),"Document/Studioの操作コマンド/lv1.md"),
        new(T("基本","Basics","Básico","基础","기본"),"folder","#D9A441",T("ゲームプロジェクト","Game projects","Proyectos de juego","游戏项目","게임 프로젝트"),T("ゲームのフォルダーの中身と、保存・読み込みの決まりです。","What a game folder contains, and the rules for saving and loading.","Contenido de la carpeta del juego y reglas de guardado y carga.","游戏文件夹的内容以及保存、读取规则。","게임 폴더의 내용과 저장·불러오기 규칙입니다."),"Document/ゲームプロジェクト/lv1.md"),
        new(T("基本","Basics","Básico","基础","기본"),"undo","#8FA8D9",T("変更履歴と復元","Change history and restore","Historial y restauración","变更历史与还原","변경 기록과 복원"),T("編集を戻す、前の状態から復元する方法です。","How to undo edits and restore an earlier state.","Cómo deshacer cambios y restaurar un estado anterior.","撤销编辑、从以前状态还原的方法。","편집을 되돌리고 이전 상태로 복원하는 방법입니다."),"Document/変更履歴と復元/lv1.md"),
        new(T("ゲーム","Games","Juegos","游戏","게임"),"ai","#B16CF2",T("AI によるゲーム開発","Making games with AI","Crear juegos con IA","用 AI 开发游戏","AI로 게임 만들기"),T("AI と一緒に、企画から試遊まで進める手順です。","Steps from planning to playtesting together with AI.","Pasos con la IA, del diseño a las pruebas.","与 AI 一起从策划到试玩的步骤。","AI와 함께 기획부터 시연까지 진행하는 순서입니다."),"Document/AIによるゲーム開発/lv1.md"),
        new(T("ゲーム","Games","Juegos","游戏","게임"),"game","#E8873A",T("ゲーム中の機能","In-game features","Funciones del juego","游戏内功能","게임 중 기능"),T("音、材質、動き、粒子など、ゲームで使える部品の一覧です。","List of components for sound, materials, motion, particles and more.","Lista de componentes: sonido, materiales, movimiento, partículas y más.","声音、材质、运动、粒子等可用组件一览。","소리, 재질, 움직임, 입자 등 게임에서 쓰는 컴포넌트 목록입니다."),"Document/ゲーム中の機能/lv1.md"),
        new(T("ゲーム","Games","Juegos","游戏","게임"),"widget","#3C6FD6",T("ゲーム画面の UI","In-game UI","UI del juego","游戏界面 UI","게임 화면 UI"),T("体力や文字など、ゲームの画面に重ねる表示の作り方です。","How to build on-screen displays such as health and text.","Cómo crear indicadores en pantalla como la salud y el texto.","生命值、文字等叠加显示的制作方法。","체력, 글자 등 게임 화면에 겹치는 표시를 만드는 방법입니다."),"Document/ゲーム画面のUI/lv1.md"),
        new(T("ゲーム","Games","Juegos","游戏","게임"),"top","#52C456",T("ドット絵の 2D","2D pixel art","2D en pixel art","像素风 2D","도트 2D"),T("マス目の地図を歩くゲームと、その画面を作る部品です。","Components for games walking a tile map and their screens.","Componentes para juegos sobre mapas de casillas y sus pantallas.","在格子地图上行走的游戏及其画面组件。","타일 맵을 걷는 게임과 그 화면을 만드는 컴포넌트입니다."),"Document/ドット絵の2D/lv1.md"),
        new(T("ゲーム","Games","Juegos","游戏","게임"),"layers","#7FBF7F",T("場面の入れ子","Nested scenes","Escenas anidadas","场景嵌套","씬 중첩"),T("場面の中に、別の場面を置く方法です。","How to place a scene inside another scene.","Cómo colocar una escena dentro de otra.","在场景中放置另一个场景的方法。","씬 안에 다른 씬을 두는 방법입니다."),"Document/場面の入れ子/lv1.md"),
        new(T("見た目","Visuals","Aspecto","外观","비주얼"),"light","#E8C23A",T("照明","Lighting","Iluminación","光照","조명"),T("光源と、壁や床で跳ね返る光の扱いです。","Light sources and light bouncing off walls and floors.","Fuentes de luz y luz rebotada en paredes y suelos.","光源以及墙壁、地面的反射光。","광원과 벽·바닥에서 반사되는 빛을 다룹니다."),"Document/照明/lv1.md"),
        new(T("見た目","Visuals","Aspecto","外观","비주얼"),"motion","#D6474D",T("視覚効果","Visual effects","Efectos visuales","视觉特效","시각 효과"),T("煙、火花、爆発などの作り方です。","How to make smoke, sparks, explosions and more.","Cómo crear humo, chispas, explosiones y más.","烟、火花、爆炸等的制作方法。","연기, 불꽃, 폭발 등을 만드는 방법입니다."),"Document/視覚効果/lv1.md"),
        new(T("見た目","Visuals","Aspecto","外观","비주얼"),"film","#4F9A57",T("シーケンサー","Sequencer","Secuenciador","定序器","시퀀서"),T("時間に沿って、カメラや物を動かす方法です。","How to move cameras and objects over time.","Cómo mover cámaras y objetos en el tiempo.","按时间移动摄像机和物体的方法。","시간에 따라 카메라와 물체를 움직이는 방법입니다."),"Document/シーケンサー/lv1.md"),
        new(T("見た目","Visuals","Aspecto","外观","비주얼"),"gauge","#2FC7C7",T("スケーラビリティ","Scalability","Escalabilidad","可扩展性","스케일러빌리티"),T("PC の性能に合わせて、画質を選ぶ仕組みです。","Choosing image quality to suit the PC's performance.","Elegir la calidad gráfica según el rendimiento del PC.","按电脑性能选择画质的机制。","PC 성능에 맞춰 화질을 고르는 구조입니다."),"Document/スケーラビリティ/lv1.md"),
        new(T("動き","Motion","Movimiento","动态","움직임"),"person","#C97BD6",T("アニメーション","Animation","Animación","动画","애니메이션"),T("人や物の動きの、読み込みと切り替えです。","Loading and switching motions of people and objects.","Carga y cambio de movimientos de personas y objetos.","人物和物体动作的读取与切换。","사람과 물체 동작의 불러오기와 전환입니다."),"Document/アニメーション/lv1.md"),
        new(T("動き","Motion","Movimiento","动态","움직임"),"contact","#E06A3A",T("物理演算","Physics","Física","物理模拟","물리"),T("ぶつかる、落ちる、流れるなどの計算です。","Calculations for collisions, falling, flowing and more.","Cálculos de choques, caídas, flujo y más.","碰撞、下落、流动等的计算。","충돌, 낙하, 흐름 등의 계산입니다."),"Document/物理演算/lv1.md"),
        new(T("作る・配る","Build & ship","Crear y distribuir","构建与发布","빌드·배포"),"export","#8E9BD0",T("ビルド","Build","Compilación","构建","빌드"),T("Windows、ブラウザー、Android 向けに書き出す方法です。","How to export for Windows, browsers and Android.","Cómo exportar para Windows, navegadores y Android.","导出到 Windows、浏览器和 Android 的方法。","Windows, 브라우저, Android용으로 내보내는 방법입니다."),"Document/ビルド/lv1.md"),
        new(T("作る・配る","Build & ship","Crear y distribuir","构建与发布","빌드·배포"),"import","#5F8FA8",T("外部ツール連携","External tools","Herramientas externas","外部工具联动","외부 도구 연동"),T("ほかの制作ツールとの、素材のやり取りです。","Exchanging assets with other authoring tools.","Intercambio de recursos con otras herramientas.","与其他制作工具交换素材。","다른 제작 도구와 소재를 주고받습니다."),"Document/外部ツール連携/lv1.md"),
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
        var Make=Ui.PrimaryButton("plus",T("新規プロジェクト","New project","Nuevo proyecto","新建项目","새 프로젝트"),()=>this.Turn(Section.Create));
        var Mine=Ui.Button("folder",T("マイプロジェクト","My projects","Mis proyectos","我的项目","내 프로젝트"),()=>this.Turn(Section.Games));
        foreach(var Item in new[]{Make,Mine}){
            Item.HorizontalAlignment=HorizontalAlignment.Stretch;
            Item.HorizontalContentAlignment=HorizontalAlignment.Center;
            Item.MinHeight=UiScale.Size(36);
            Top.Children.Add(Item);
        }
        Top.Children.Add(new Border{Height=10});
        this.Nav(Top,"home",T("ホーム","Home","Inicio","主页","홈"),Section.Home);
        this.Nav(Top,"book",T("入門コンテンツ","Learn","Aprender","入门内容","입문 콘텐츠"),Section.Learn);
        this.Nav(Top,"cube",T("サンプルプロジェクト","Sample projects","Proyectos de ejemplo","示例项目","샘플 프로젝트"),Section.Samples);
        Top.Children.Add(new TextBlock{Text=T("リソース","Resources","Recursos","资源","리소스"),FontSize=UiScale.Small,Foreground=Ui.Brush("UiSub"),Margin=new(8,16,0,2)});
        if(this.HasFile(Topics[0].File)){Top.Children.Add(Row("file",T("全体仕様を読む","Read the full spec","Leer la especificación","阅读完整规格","전체 사양 읽기"),()=>this.DocumentWanted(Topics[0].File)));}
        Top.Children.Add(Row("keyboard",T("キー操作の一覧","Keyboard shortcuts","Atajos de teclado","快捷键一览","키 조작 목록"),()=>this.KeysWanted()));
        Top.Children.Add(Row("import",T("ZIP からゲームを取り込む","Import game from ZIP","Importar juego desde ZIP","从 ZIP 导入游戏","ZIP에서 게임 가져오기"),()=>this.ArchiveWanted()));
        this.Side.Children.Add(new ScrollViewer{Content=Top,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollMode=ScrollMode.Disabled});
        var Bottom=new StackPanel{Spacing=2,Padding=new(14,8,14,14)};
        Bottom.Children.Add(new TextBlock{Text=T("スタートアップ時にロード","On startup","Al iniciar","启动时加载","시작 시 로드"),FontSize=UiScale.Small,Foreground=Ui.Brush("UiSub")});
        var First=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch,ItemsSource=new[]{T("ホームパネル","Home panel","Panel de inicio","主页面板","홈 패널"),T("最後に開いたゲーム","Last opened game","Último juego abierto","上次打开的游戏","마지막에 연 게임")},SelectedIndex=StudioSettings.StartAtHome?0:1};
        AutomationProperties.SetName(First,T("スタートアップ時にロード","On startup","Al iniciar","启动时加载","시작 시 로드"));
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
                Head(Rows,T("マイプロジェクト","My projects","Mis proyectos","我的项目","내 프로젝트"),T("このフォルダーにあるゲームです。  ","Games in this folder.  ","Juegos en esta carpeta.  ","此文件夹中的游戏。  ","이 폴더에 있는 게임입니다.  ")+From.GamesRoot);
                this.GameCards(Rows,From.Games());
                break;
            case Section.Samples:
                Head(Rows,T("サンプルプロジェクト","Sample projects","Proyectos de ejemplo","示例项目","샘플 프로젝트"),T("エンジンの機能を試すための見本です。写しではなく元の場所を開くので、編集するとエンジンの試験にも反映されます。","Samples for trying engine features. They open in place, not as copies, so edits also affect engine tests.","Ejemplos para probar el motor. Se abren en su lugar original, no como copia: los cambios afectan a las pruebas del motor.","用于体验引擎功能的示例。打开的是原始位置而非副本，编辑会影响引擎测试。","엔진 기능을 시험하는 샘플입니다. 사본이 아니라 원래 위치를 열므로 편집하면 엔진 시험에도 반영됩니다."));
                var Demos=From.Demos();
                if(Demos.Length==0){Rows.Children.Add(Ui.Text(T("このエンジンのフォルダーには、見本が入っていません。","This engine folder contains no samples.","Esta carpeta del motor no incluye ejemplos.","此引擎文件夹中没有示例。","이 엔진 폴더에는 샘플이 없습니다."),Quiet:true));}
                Rows.Children.Add(Cards(Demos.Select(Item=>this.Card("cube",ColorOf(Item.Name),this.Open==Item.Name?T("開いています","Open","Abierto","已打开","열려 있음"):T("見本","Sample","Ejemplo","示例","샘플"),Item.Title,Item.Name,()=>this.OpenWanted(Item.Name)))));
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
            Head(Rows,T("続きから","Continue","Continuar","继续","이어서 하기"),T("前に開いていたゲームを、そのまま続けられます。","Pick up the game you had open before.","Sigue con el juego que tenías abierto.","继续上次打开的游戏。","전에 열었던 게임을 그대로 이어 갑니다."));
            Rows.Children.Add(this.BigCard("game",ColorOf(Now),T("ゲーム","Game","Juego","游戏","게임"),Now,T("レベルの編集画面へ進みます。上の「レベル」のタブからも、いつでも戻れます。","Go to level editing. You can return any time from the Level tab above.","Ir a la edición del nivel. Puedes volver desde la pestaña Nivel de arriba.","进入关卡编辑界面。随时可从上方“关卡”标签页返回。","레벨 편집 화면으로 갑니다. 위의 ‘레벨’ 탭에서 언제든 돌아올 수 있습니다."),()=>this.OpenWanted(Now)));
        }else{
            Head(Rows,T("はじめましょう","Get started","Empecemos","开始吧","시작하기"),T("テンプレートを選ぶと、すぐに動かせるゲームができます。","Pick a template to get a game you can run right away.","Elige una plantilla y tendrás un juego listo para ejecutar.","选择模板即可得到可立即运行的游戏。","템플릿을 고르면 바로 움직이는 게임이 만들어집니다."));
            Rows.Children.Add(this.BigCard("plus",CardColors[0],T("テンプレート","Template","Plantilla","模板","템플릿"),T("新しいゲームを作る","Create a new game","Crear un juego nuevo","创建新游戏","새 게임 만들기"),T("一人称、三人称、見下ろし、乗り物から選べます。","Choose first person, third person, top-down or vehicle.","Primera persona, tercera persona, vista cenital o vehículo.","可选第一人称、第三人称、俯视或载具。","1인칭, 3인칭, 탑다운, 탈것 중에서 고릅니다."),()=>this.Turn(Section.Create)));
        }
        var Others=Games.Where(Name=>Name!=this.Open).Take(4).ToArray();
        if(Others.Length>0){
            Heading(Rows,T("ほかのゲーム","Other games","Otros juegos","其他游戏","다른 게임"));
            this.GameCards(Rows,Others);
        }
        var Read=Topics.Where(Item=>this.HasFile(Item.File)).Take(4).ToArray();
        if(Read.Length>0){
            Heading(Rows,T("入門コンテンツ","Learn","Aprender","入门内容","입문 콘텐츠"));
            Rows.Children.Add(Cards(Read.Select(this.TopicCard)));
        }
    }
    private void ShowLearnPage(StackPanel Rows){
        Head(Rows,T("入門コンテンツ","Learn","Aprender","入门内容","입문 콘텐츠"),T("エンジンに付いている文書です。いつも使っているアプリで開きます。","Documents bundled with the engine. They open in your usual app.","Documentos incluidos con el motor. Se abren con tu aplicación habitual.","引擎附带的文档。用常用应用打开。","엔진에 포함된 문서입니다. 평소 쓰는 앱으로 엽니다."));
        var Found=Topics.Where(Item=>this.HasFile(Item.File)).ToArray();
        if(Found.Length==0){
            Rows.Children.Add(Ui.Text(T("このエンジンのフォルダーには、文書が入っていません。","This engine folder contains no documents.","Esta carpeta del motor no incluye documentos.","此引擎文件夹中没有文档。","이 엔진 폴더에는 문서가 없습니다."),Quiet:true));
            return;
        }
        var Groups=Found.Select(static Item=>Item.Group).Distinct().ToArray();
        if(!Groups.Contains(this.Group)){this.Group=Groups[0];}
        var Chips=new StackPanel{Orientation=Orientation.Horizontal,Spacing=2};
        foreach(var Name in Groups){
            var Chip=new Button{Content=Name,CornerRadius=new(UiScale.Size(14)),Padding=new(1),Background=Ui.Brush(Name==this.Group?"UiViolet":"UiCell")};
            AutomationProperties.SetName(Chip,T("分類 ","Category ","Categoría ","分类 ","분류 ")+Name);
            Chip.Click+=(_,_)=>{
                this.Group=Name;
                this.ShowPage();
            };
            Chips.Children.Add(Chip);
        }
        Rows.Children.Add(new ScrollViewer{Content=Chips,HorizontalScrollMode=ScrollMode.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollMode=ScrollMode.Disabled});
        var Shown=Found.Where(Item=>Item.Group==this.Group).ToArray();
        var First=Shown[0];
        Rows.Children.Add(this.BigCard(First.Icon,First.Color,T("文書","Document","Documento","文档","문서"),First.Title,First.Detail,()=>this.DocumentWanted(First.File)));
        Rows.Children.Add(Cards(Shown.Skip(1).Select(this.TopicCard)));
    }
    private void ShowCreatePage(StackPanel Rows,GameWorkspace From){
        Head(Rows,T("新規プロジェクト","New project","Nuevo proyecto","新建项目","새 프로젝트"),T("テンプレートを選び、名前を付けて作ります。","Pick a template, name it and create.","Elige una plantilla, ponle nombre y créalo.","选择模板并命名后创建。","템플릿을 고르고 이름을 붙여 만듭니다."));
        var Choices=From.Templates.Select(Name=>{
            var Made=this.Card(TemplateIcon(Name),ColorOf(Name),Name==this.Template?T("選択中","Selected","Elegida","已选择","선택됨"):T("テンプレート","Template","Plantilla","模板","템플릿"),TemplateTitle(Name),Name,()=>{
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
        var Name=new TextBox{Text=this.NewName,PlaceholderText=T("ゲームの名前（英字で始める）","Game name (start with a letter)","Nombre del juego (empieza con letra)","游戏名称（以英文字母开头）","게임 이름(영문자로 시작)"),VerticalAlignment=VerticalAlignment.Bottom};
        AutomationProperties.SetName(Name,T("ゲームの名前","Game name","Nombre del juego","游戏名称","게임 이름"));
        Name.TextChanged+=(_,_)=>this.NewName=Name.Text;
        Name.KeyDown+=(_,Args)=>{
            if(Args.Key==Windows.System.VirtualKey.Enter){
                Args.Handled=true;
                this.Create();
            }
        };
        Line.Children.Add(Name);
        var Make=Ui.PrimaryButton("plus",T("作成","Create","Crear","创建","만들기"),this.Create);
        AutomationProperties.SetName(Make,T("ゲームを作成","Create game","Crear juego","创建游戏","게임 만들기"));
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
            Rows.Children.Add(Ui.Text(T("まだゲームがありません。「新規プロジェクト」から作れます。","No games yet. Create one from “New project”.","Aún no hay juegos. Créalos en “Nuevo proyecto”.","还没有游戏。可在“新建项目”中创建。","아직 게임이 없습니다. ‘새 프로젝트’에서 만들 수 있습니다."),Quiet:true));
            return;
        }
        Rows.Children.Add(Cards(Names.Select(Name=>this.Card("game",ColorOf(Name),this.Open==Name?T("開いています","Open","Abierto","已打开","열려 있음"):T("ゲーム","Game","Juego","游戏","게임"),Name,"",()=>this.OpenWanted(Name)))));
    }
    private Button TopicCard(Topic Item)=>this.Card(Item.Icon,Item.Color,T("文書","Document","Documento","文档","문서"),Item.Title,Item.Detail,()=>this.DocumentWanted(Item.File));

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
        Texts.Children.Add(new TextBlock{Text=T("始める →","Start →","Empezar →","开始 →","시작 →"),Foreground=Ui.Brush("UiVioletSoft"),Margin=new(0,10,0,0)});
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
            case "FirstPerson":return T("一人称","First person","Primera persona","第一人称","1인칭");
            case "ThirdPerson":return T("三人称","Third person","Tercera persona","第三人称","3인칭");
            case "TopDown":return T("見下ろし","Top-down","Vista cenital","俯视","탑다운");
            case "Vehicle":return T("乗り物","Vehicle","Vehículo","载具","탈것");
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
