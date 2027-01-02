using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Core;
using AIGameEngine.Entities;
using AIGameEngine.Ui;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 画面ファイル（<c>.cgeui</c>）と見た目ファイル（<c>.cgeuitheme</c>）の 1 組を画面に出す。ゲームは <see cref="Open"/> を切り替えるだけでよい。
/// 開いている階層と選択もここに持つので、保存した所から続けられる。
/// </summary>
/// <name ja="UI 画面" en="UI screen" es="Pantalla de interfaz" zh="UI 画面" ko="UI 화면"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,26)]
public struct UiScreen(){
    /// <summary>画面ファイル。ゲームのフォルダーからの道。</summary>
    /// <summary xml:lang="en">Screen file. Path from the game folder.</summary>
    /// <summary xml:lang="es">Archivo de pantalla. Ruta desde la carpeta del juego.</summary>
    /// <summary xml:lang="zh">画面文件。相对于游戏文件夹的路径。</summary>
    /// <summary xml:lang="ko">화면 파일. 게임 폴더 기준 경로.</summary>
    /// <name ja="画面ファイル" en="Screen file" es="Archivo de pantalla" zh="画面文件" ko="화면 파일"/>
    public string Screen="";
    /// <summary>見た目ファイル。ゲームのフォルダーからの道。</summary>
    /// <summary xml:lang="en">Theme file. Path from the game folder.</summary>
    /// <summary xml:lang="es">Archivo de estilo. Ruta desde la carpeta del juego.</summary>
    /// <summary xml:lang="zh">外观文件。相对于游戏文件夹的路径。</summary>
    /// <summary xml:lang="ko">테마 파일. 게임 폴더 기준 경로.</summary>
    /// <name ja="見た目ファイル" en="Theme file" es="Archivo de estilo" zh="外观文件" ko="테마 파일"/>
    public string Look="";
    /// <name ja="開く" en="Open" es="Abierto" zh="打开" ko="열림"/>
    public bool Open;
    /// <summary>重ねる順。大きいほど手前で、操作も先に受ける。</summary>
    /// <summary xml:lang="en">Stacking order. Larger is in front and receives input first.</summary>
    /// <summary xml:lang="es">Orden de apilado. Cuanto mayor, más al frente y recibe antes la entrada.</summary>
    /// <summary xml:lang="zh">叠放顺序。越大越靠前，且优先接收操作。</summary>
    /// <summary xml:lang="ko">겹치는 순서. 클수록 앞이며 조작도 먼저 받는다.</summary>
    /// <name ja="重ね順" en="Layer" es="Capa" zh="层级" ko="레이어"/>
    public int Layer=100;
    /// <summary>開いている下位メニューの名前。外側から <c>/</c> でつなぐ。一番外側だけなら空。</summary>
    /// <summary xml:lang="en">Name of the open submenu, joined with <c>/</c> from the outside. Empty for only the outermost.</summary>
    /// <summary xml:lang="es">Nombre del submenú abierto, unido con <c>/</c> desde fuera. Vacío si solo está el exterior.</summary>
    /// <summary xml:lang="zh">已打开的子菜单名称。从外层起用 <c>/</c> 连接。仅最外层时为空。</summary>
    /// <summary xml:lang="ko">열려 있는 하위 메뉴 이름. 바깥부터 <c>/</c>로 잇는다. 가장 바깥만이면 비어 있다.</summary>
    /// <name ja="下位メニュー" en="Submenu path" es="Ruta de submenú" zh="子菜单路径" ko="하위 메뉴 경로"/>
    public string Path="";
    /// <summary>選んでいる部品の名前。空なら、選んでいる物が無い。</summary>
    /// <summary xml:lang="en">Name of the selected widget. Empty if nothing is selected.</summary>
    /// <summary xml:lang="es">Nombre del elemento seleccionado. Vacío si no hay nada seleccionado.</summary>
    /// <summary xml:lang="zh">选中部件的名称。为空表示没有选中项。</summary>
    /// <summary xml:lang="ko">선택한 위젯의 이름. 비어 있으면 선택한 것이 없다.</summary>
    /// <name ja="選択中の部品" en="Selected" es="Seleccionado" zh="选中项" ko="선택 항목"/>
    public string Selected="";
    /// <summary>選んでいるのが繰り返しの行なら、その元の Entity。</summary>
    /// <summary xml:lang="en">If the selection is a repeated row, its source Entity.</summary>
    /// <summary xml:lang="es">Si la selección es una fila repetida, su Entity de origen.</summary>
    /// <summary xml:lang="zh">若选中的是重复行，则为其来源 Entity。</summary>
    /// <summary xml:lang="ko">선택한 것이 반복 행이면 그 원본 Entity.</summary>
    /// <name ja="選択中の行の元" en="Selected row" es="Fila seleccionada" zh="选中行" ko="선택한 행"/>
    public Entity?Row;
    /// <summary>選んでいる物が、上から何番目か。それが消えた時に、同じ位置の物を選ぶために使う。</summary>
    /// <summary xml:lang="en">Position of the selection from the top. Used to select the item at the same position when it disappears.</summary>
    /// <summary xml:lang="es">Posición de la selección desde arriba. Se usa para elegir el elemento en la misma posición si desaparece.</summary>
    /// <summary xml:lang="zh">选中项从上数的位置。当其消失时用于选中同一位置的项。</summary>
    /// <summary xml:lang="ko">선택한 것이 위에서 몇 번째인지. 사라졌을 때 같은 위치의 것을 선택하는 데 쓴다.</summary>
    /// <name ja="選択の順位" en="Selected index" es="Índice seleccionado" zh="选中序号" ko="선택 순번"/>
    public int SelectedIndex;
    /// <summary>1 字ずつ出す文が替わってからの秒数。同じ文を出し直すなら、0 を書く。</summary>
    /// <summary xml:lang="en">Seconds since the text shown one character at a time changed. Write 0 to show the same text again.</summary>
    /// <summary xml:lang="es">Segundos desde que cambió el texto que aparece letra a letra. Escribe 0 para volver a mostrar el mismo texto.</summary>
    /// <summary xml:lang="zh">逐字显示的文本更换后经过的秒数。要重新显示同一文本时写 0。</summary>
    /// <summary xml:lang="ko">한 글자씩 나오는 글이 바뀐 뒤의 초. 같은 글을 다시 내려면 0을 쓴다.</summary>
    /// <name ja="文字送りの経過秒" en="Reveal time (s)" es="Tiempo de revelado (s)" zh="逐字显示时间（秒）" ko="글자 표시 시간(초)"/>
    public float RevealSeconds;
    /// <summary>秒数がどの文の物か。文の UTF-8 から、決まった式で作った数。</summary>
    /// <summary xml:lang="en">Which text the seconds belong to. A number made from the UTF-8 of the text by a fixed formula.</summary>
    /// <summary xml:lang="es">A qué texto corresponden los segundos. Número obtenido del UTF-8 del texto con una fórmula fija.</summary>
    /// <summary xml:lang="zh">秒数属于哪段文本。由文本的 UTF-8 按固定公式生成的数。</summary>
    /// <summary xml:lang="ko">초가 어느 글의 것인지. 글의 UTF-8에서 정해진 식으로 만든 수.</summary>
    /// <name ja="文字送りの対象" en="Reveal text ID" es="ID de texto revelado" zh="逐字文本标识" ko="표시 글 식별값"/>
    public ulong RevealText;
    /// <summary>1 字ずつ出す文が出そろった。「次へ」の印を、出そろった時だけ出すために読む。その文が無ければ false。</summary>
    /// <summary xml:lang="en">The text shown one character at a time has fully appeared. Read it to show a "next" mark only then. False if there is no such text.</summary>
    /// <summary xml:lang="es">El texto que aparece letra a letra ya está completo. Se lee para mostrar la marca de siguiente solo entonces. False si no hay tal texto.</summary>
    /// <summary xml:lang="zh">逐字显示的文本已全部出现。读取它以便仅在此时显示「下一步」标记。没有此类文本时为 false。</summary>
    /// <summary xml:lang="ko">한 글자씩 나오는 글이 다 나왔다. 다 나왔을 때만 다음 표시를 내기 위해 읽는다. 그런 글이 없으면 false.</summary>
    /// <name ja="文字送り完了" en="Revealed" es="Texto revelado" zh="显示完毕" ko="표시 완료"/>
    public bool Revealed;
}
/// <summary>画面と見た目のファイル 1 組を読んだ物。閉じても捨てないので、開き直す時に読み直さない。</summary>
internal sealed class UiScreenSource(string Screen,string Look){
    /// <summary>読んだファイルと、その時の更新時刻と大きさ。無かったファイルも入れる。</summary>
    private readonly Dictionary<string,(DateTime Time,long Length)>Files=new(StringComparer.Ordinal);
    /// <summary>最後に正しく読めた物。まだ無ければ <see langword="null"/>。</summary>
    internal UiMenu?Menu{get;private set;}
    /// <summary>読めなかった理由。</summary>
    internal IReadOnlyList<string>Messages{get;private set;}=[];

    /// <summary>まだ読んでいないか、ファイルが変わっていれば読む。書き間違いの間は、前に読めた物を残す。</summary>
    internal void Refresh(){
        if(this.Files.Count>0&&this.Files.All(static File=>GameFiles.StampOf(File.Key)==File.Value)){return;}
        this.Files.Clear();
        var Messages=new List<string>();
        try{
            if(this.Read(Messages) is {}Read){this.Menu=Read;}
        }catch(Exception Error) when(Error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException){
            // 保存の途中なら、次に調べる時には読める。
            this.Files.Clear();
            Messages.Add(T($"\"{Screen}\" と \"{Look}\" を読めない。{Error.Message}",$"Cannot read \"{Screen}\" and \"{Look}\". {Error.Message}",$"No se pueden leer \"{Screen}\" y \"{Look}\". {Error.Message}",$"无法读取 \"{Screen}\" 和 \"{Look}\"。{Error.Message}",$"\"{Screen}\"와(과) \"{Look}\"을(를) 읽을 수 없습니다. {Error.Message}"));
        }
        foreach(var Message in Messages.Except(this.Messages)){Console.Error.WriteLine("CGE-UI-SCREEN "+Message);}
        this.Messages=Messages;
    }
    private UiMenu?Read(List<string>Messages){
        var Problems=new UiProblems();
        UiScreenDocument?Document=null;
        UiLook?Style=null;
        if(this.Bytes(Screen) is {}ScreenBytes){Document=UiScreenDocument.Read(ScreenBytes,Screen,Problems);}
        else{Messages.Add(T($"画面ファイル \"{Screen}\" が無い。UiScreen の Screen に、ゲームのフォルダーからの道を書く。",$"Screen file \"{Screen}\" does not exist. Write the path from the game folder in Screen of UiScreen.",$"No existe el archivo de pantalla \"{Screen}\". Escriba en Screen de UiScreen la ruta desde la carpeta del juego.",$"界面文件 \"{Screen}\" 不存在。请在 UiScreen 的 Screen 中填写从游戏文件夹起的路径。",$"화면 파일 \"{Screen}\"이(가) 없습니다. UiScreen의 Screen에 게임 폴더부터의 경로를 쓰세요."));}
        if(this.Bytes(Look) is {}LookBytes){Style=UiLook.Read(LookBytes,Look,this.Bytes,Problems);}
        else{Messages.Add(T($"見た目ファイル \"{Look}\" が無い。UiScreen の Look に、ゲームのフォルダーからの道を書く。",$"Look file \"{Look}\" does not exist. Write the path from the game folder in Look of UiScreen.",$"No existe el archivo de apariencia \"{Look}\". Escriba en Look de UiScreen la ruta desde la carpeta del juego.",$"外观文件 \"{Look}\" 不存在。请在 UiScreen 的 Look 中填写从游戏文件夹起的路径。",$"모양 파일 \"{Look}\"이(가) 없습니다. UiScreen의 Look에 게임 폴더부터의 경로를 쓰세요."));}
        var Errors=ErrorsIn(Problems);
        if(Document is not null&&Style is not null&&Errors.Length==0){
            var Together=new UiProblems();
            UiLookCheck.Check(Style,[Document],null,Together);
            // 1 つの見た目を何枚もの画面で使えるように、この画面に無い名前だけは見のがす。全部の画面との組は cge ui check が調べる。
            Errors=[.. ErrorsIn(Together).Where(static Problem=>Problem.Kind!=UiProblemKind.UnknownName)];
        }
        Messages.AddRange(Errors.Select(static Problem=>Problem.ToString()));
        if(Messages.Count>0){return null;}
        return new(Document!,Style!);
    }
    private static UiProblem[]ErrorsIn(UiProblems Problems)=>[.. Problems.Items.Where(static Problem=>Problem.Severity==DiagnosticSeverity.Error)];
    private ReadOnlyMemory<byte>?Bytes(string Path){
        // 読む前の時刻を覚える。読んでいる間に変わったら、次にもう一度読む。
        this.Files[Path]=GameFiles.StampOf(Path);
        if(GameFiles.Read(Path) is not {}Read){return null;}
        return Read;
    }
}
/// <summary>開いている画面 1 枚の控え。</summary>
/// <param name="IsOpened">もう開いている画面なら true。見た目だけを替えた時に、開く動きをしない。</param>
internal sealed class UiScreenView(UiScreenSource Source,IUiValues Values,bool IsOpened){
    private UiMenu?Shared;
    private UiMenu?Own;
    internal UiScreenSource Source{get;}=Source;
    internal UiMenuControl Control{get;}=new();
    /// <summary>開いてからの時間。</summary>
    internal long Microseconds{get;set;}
    /// <summary>動きの控え。</summary>
    internal UiMotion Motion{get;private set;}=new(IsOpened);
    /// <summary>重ねる順。閉じた後も、絵が残る間は使う。</summary>
    internal int Layer{get;set;}
    /// <summary>最後に入力を調べてから、絵を描いたか。</summary>
    internal bool IsPainted{get;set;}
    /// <summary>この Entity から見える値で動く画面。まだ正しく読めていなければ <see langword="null"/>。</summary>
    internal UiMenu?Menu{
        get{
            if(!ReferenceEquals(this.Shared,this.Source.Menu)){
                // 書き直したファイルを読んだ時も、開き直した時の動きはしない。
                if(this.Shared is not null){this.Motion=new(true);}
                this.Shared=this.Source.Menu;
                this.Own=this.Shared?.Fork();
            }
            return this.Own;
        }
    }
    /// <summary>値を読み直した画面。</summary>
    internal UiMenu?Refresh(){
        this.Menu?.Refresh(Values);
        return this.Menu;
    }
    /// <summary>遊ぶ人が見ている、最後に描いた場所。まだ描いていないか、描いた後に画面が替わっていれば <see langword="null"/>。</summary>
    internal UiMenuLayout?Shown{
        get{
            if(!ReferenceEquals(this.ShownMenu,this.Menu)){return null;}
            return this.ShownLayout;
        }
    }
    private UiMenu?ShownMenu;
    private UiMenuLayout?ShownLayout;
    internal UiMenuLayout Arrange(UiMenu Menu,UiMenuState At,Vector2 Screen,IUiMeasure Measure){
        this.ShownMenu=Menu;
        this.ShownAt=At;
        return this.ShownLayout=UiMenuLayout.Create(Menu,At,Screen,Measure,this.Control.Scroll);
    }
    private UiMenuState ShownAt;
    /// <summary>描く画面、状態、場所。閉じる動きの間は、最後に描いた物を使い続ける。描く物が無ければ <see langword="null"/>。</summary>
    internal (UiMenu Menu,UiMenuState At,UiMenuLayout Layout)?Picture(in UiScreen Screen,Vector2 Size,IUiMeasure Measure){
        if(this.Motion.IsClosing){
            if(this.ShownMenu is not {}Last||this.ShownLayout is not {}Layout||!ReferenceEquals(Last,this.Menu)){return null;}
            return (Last,this.ShownAt,Layout);
        }
        if(this.Refresh() is not {}Menu){return null;}
        var At=Menu.Settle(UiScreens.StateOf(in Screen),Screen.SelectedIndex);
        return (Menu,At,this.Arrange(Menu,At,Size,Measure));
    }
}
/// <summary>開いている画面の控え。読んだファイル、並べた場所、送った行数のような、捨てても作り直せる物だけを持つ。</summary>
[EngineService]
public sealed partial class UiScreens{
    /// <summary>ファイルが変わったかを調べる間隔。</summary>
    private const float CheckSeconds=0.5f;
    /// <summary>画面の時間を 1 フレームで進める、一番長い秒数。</summary>
    private const float MostSeconds=0.1f;
    private readonly Dictionary<(string Screen,string Look),UiScreenSource>Sources=[];
    private readonly Dictionary<Entity,UiScreenView>Views=[];
    /// <summary>画面を開いた回数。開くたびに引き直す乱数だけが使う。</summary>
    private readonly Dictionary<Entity,int>Opens=[];
    /// <summary>
    /// 遊ぶ人の「動きを減らす」設定。true の間は、どの見た目でも、動きがすぐに終わりの姿になる。効果音は鳴る。
    /// 遊ぶ人の好みなので、ECS の状態には入らない。ゲームが自分の設定と一緒に保存する。
    /// </summary>
    public bool ReducesMotion{get;set;}
    /// <summary>あれば、画面の時間をこの値に止め、動きは全部終わった姿にする。試験と撮影で使う。</summary>
    internal UiClock?FixedClock{get;set;}
    private readonly List<(Entity Entity,UiScreen Screen)>Open=[];
    private readonly Dictionary<Entity,(UiMenuState At,int Position,bool IsRevealed)>Results=[];
    /// <summary>画面ファイルに書いた型の名前と、その Entity。</summary>
    private readonly Dictionary<string,UiComponentRows>Tables=new(StringComparer.Ordinal);
    /// <summary>集め始める準備が済んだか。</summary>
    private bool IsReady;
    /// <summary>送れなかった知らせ。同じ物は 1 回だけ残す。</summary>
    private readonly HashSet<string>Unsent=[];
    /// <summary>標準エラーに書き終えた文。</summary>
    private readonly HashSet<string>Told=[];
    private readonly List<(Entity Screen,UiMenuSignal Signal)>SignalList=[];
    private UiInput?Input;
    /// <summary>操作を受けている画面。</summary>
    private Entity?Active;
    private float SinceCheck;

    /// <summary>このフレームに画面が出した知らせ。</summary>
    public IReadOnlyList<(Entity Screen,UiMenuSignal Signal)>Signals=>this.SignalList;
    /// <summary>カーソルが画面の部品の上にある。ゲームは、このとき世界の物を選ばないようにできる。</summary>
    public bool PointerOver{get;private set;}
    /// <summary>読めなかったファイルと値、送れなかった知らせ。どれも、場所と直し方を書く。</summary>
    public IReadOnlyList<string>Diagnostics=>[.. this.Sources.Values.SelectMany(static Source=>Source.Messages).Concat(this.Unread).Concat(this.Unsent).Distinct()];
    private IEnumerable<string>Unread=>this.Views.Values.SelectMany(static View=>View.Menu?.Unread??[]).Select(static Item=>Item.ToString());
    /// <summary>画面の座標で書いた、カーソルの場所。画面に出す環境だけが書く。</summary>
    internal Vector2?Pointer{get;set;}
    /// <summary>指で押す場所の、縦と横の長さの下限。カーソルなら 0。</summary>
    internal float Reach{get;set;}
    /// <summary>字と絵の測り方。画面に出す環境だけが書く。</summary>
    internal IUiMeasure?Measure{get;set;}

    /// <summary>生成された UI バインディングを登録するコールバック。</summary>
    public delegate void UiBindingRegistrar(Dictionary<string,UiComponentRows>Tables,ref bool IsSending);
    private static UiBindingRegistrar?RegisteredBindings;

    /// <summary>ソース生成器が生成した UI バインディング登録処理を関連付ける。</summary>
    public static void RegisterBindings(UiBindingRegistrar Registrar)=>RegisteredBindings=Registrar;

    /// <summary>知らせを送るコードがあるか。</summary>
    private readonly bool IsSending=false;
    public UiScreens()=>RegisteredBindings?.Invoke(this.Tables,ref this.IsSending);

    internal void Begin(float Seconds){
        this.SinceCheck+=Seconds;
        this.IsReady=false;
        this.Open.Clear();
        this.Results.Clear();
        this.SignalList.Clear();
        this.Input=null;
        this.Pointer=null;
        this.Reach=0f;
    }
    internal void Set(in UiInput Input)=>this.Input=Input;
    internal void Add(Entity Entity,in UiScreen Screen){
        if(Screen.Open){this.Open.Add((Entity,Screen));}
        // 開き直した時に最初の項目から始まるように、閉じている画面の階層と選択は空にする。
        else{this.Results[Entity]=(new("",""),0,false);}
    }
    /// <summary>開いている画面が使う型だけを、集めるようにする。</summary>
    private void Prepare(){
        this.IsReady=true;
        foreach(var Table in this.Tables.Values){Table.Clear();}
        var Views=this.Open.Select(Item=>this.ViewOf(Item.Entity,in Item.Screen)).ToArray();
        // 途中で替えると、集めた値と画面が合わなくなる。集める前に調べる。
        if(this.SinceCheck>=CheckSeconds){
            this.SinceCheck=0f;
            foreach(var Source in Views.Select(static View=>View.Source).Distinct()){Source.Refresh();}
        }
        foreach(var View in Views){
            if(View.Menu is not {}Menu){continue;}
            foreach(var Type in Menu.Types){
                if(!this.Tables.TryGetValue(Type,out var Table)){continue;}
                Table.IsNeeded=true;
                Table.IsRepeated|=Menu.RepeatedTypes.Contains(Type);
            }
        }
    }
    /// <summary>画面が読む値を 1 つ控える。生成された System が、型を持つ Entity ごとに呼ぶ。</summary>
    public void Keep<T>(string Type,Entity Entity,in T Component) where T:struct{
        if(!this.IsReady){this.Prepare();}
        if(this.Tables[Type] is not UiComponentRows<T>{IsNeeded:true}Table){return;}
        var IsScreen=false;
        foreach(var Item in this.Open){IsScreen|=Item.Entity==Entity;}
        Table.Add(Entity,in Component,IsScreen);
    }
    /// <summary>知らせを送れなかった。生成されたコードが呼ぶ。</summary>
    public void Refuse(UiEvent Event){
        var Items=string.Join("、",Event.Items.Where(Item=>!Event[Item].IsRead).Select(static Item=>$"\"{Item}\""));
        var Reason=T("この知らせを送るコードが無いか、値の型が合わない。ゲームをビルドし直す。","There is no code that sends this event, or the value types do not match. Rebuild the game.","No hay código que envíe este aviso, o los tipos de los valores no concuerdan. Vuelva a compilar el juego.","没有发送此通知的代码，或值的类型不匹配。请重新构建游戏。","이 알림을 보내는 코드가 없거나 값의 형식이 맞지 않습니다. 게임을 다시 빌드하세요.");
        if(Items.Length>0){Reason=T($"{Items} に渡す値を読めない。",$"Cannot read the values passed to {Items}.",$"No se pueden leer los valores para {Items}.",$"无法读取传给 {Items} 的值。",$"{Items}에 넘길 값을 읽을 수 없습니다.");}
        this.Unsent.Add(T($"{Event.Part.Location}: 「{Event.Part.Name}」の知らせ {Event.Name} を送れない。{Reason}",$"{Event.Part.Location}: cannot send event {Event.Name} of \"{Event.Part.Name}\". {Reason}",$"{Event.Part.Location}: no se puede enviar el aviso {Event.Name} de «{Event.Part.Name}». {Reason}",$"{Event.Part.Location}: 无法发送“{Event.Part.Name}”的通知 {Event.Name}。{Reason}",$"{Event.Part.Location}: \"{Event.Part.Name}\"의 알림 {Event.Name}을(를) 보낼 수 없습니다. {Reason}"));
    }
    private void Tell(){
        foreach(var Message in this.Unread.Concat(this.Unsent)){
            if(this.Told.Add(Message)){Console.Error.WriteLine("CGE-UI-SCREEN "+Message);}
        }
    }
    /// <summary>開いている画面を、奥から順に渡す。同じ <c>Layer</c> なら、番号の大きい Entity を手前とする。渡した物は空にする。</summary>
    internal (Entity Entity,UiScreen Screen,UiScreenView View)[]Take(){
        if(!this.IsReady){this.Prepare();}
        this.IsReady=false;
        foreach(var (Entity,View) in this.Views){
            if(!this.Open.Exists(Item=>Item.Entity==Entity)){View.Motion.Close();}
        }
        var Result=this.Open.OrderBy(static Item=>Item.Screen.Layer).ThenBy(static Item=>Item.Entity.Id).Select(Item=>(Item.Entity,Item.Screen,this.ViewOf(Item.Entity,in Item.Screen))).ToArray();
        this.Open.Clear();
        return Result;
    }
    private UiScreenView ViewOf(Entity Entity,in UiScreen Screen){
        var Key=(Screen.Screen??"",Screen.Look??"");
        if(!this.Sources.TryGetValue(Key,out var Source)){
            this.Sources.Add(Key,Source=new(Key.Item1,Key.Item2));
            Source.Refresh();
        }
        if(this.Views.TryGetValue(Entity,out var Found)&&ReferenceEquals(Found.Source,Source)){
            Found.Layer=Screen.Layer;
            if(Found.Motion.IsClosing){
                // 閉じる動きの途中で開き直した。今の姿から、開く向きへ戻す。
                Found.Motion.Open();
                this.Opens[Entity]=this.Opens.GetValueOrDefault(Entity)+1;
            }
            return Found;
        }
        // 前に読んだ物を使う時も、閉じている間に変わっていないかを調べる。
        Source.Refresh();
        if(this.Active==Entity){this.Active=null;}
        // 閉じた画面の控えは捨てるので、無ければ開き直している。見た目だけを替えた時は数えない。
        if(Found is null){this.Opens[Entity]=this.Opens.GetValueOrDefault(Entity)+1;}
        return this.Views[Entity]=new(Source,new UiScreenValues(this.Tables,Entity),Found is {Motion.IsClosing:false}){Microseconds=Found?.Microseconds??0L,Layer=Screen.Layer};
    }
    internal static UiMenuState StateOf(in UiScreen Screen)=>new(Screen.Path??"",Screen.Selected??"",UiScreenValues.RowOf(Screen.Row),Screen.RevealSeconds,Screen.RevealText);

    /// <summary>入力を 1 フレーム分進める。返すのは、開いている画面がゲームを止めるか。</summary>
    internal bool Solve(float Seconds){
        var Screens=this.Take();
        foreach(var (Entity,View) in this.Views){
            // 読み込みで止まった後に、動きが飛ばないようにする。
            View.Microseconds+=UiClock.From(Math.Min(Seconds,MostSeconds));
            // 閉じる動きが終わったか、絵を出す所が無ければ、もう要らない。
            if(View.Motion.IsClosing&&(View.Motion.IsGone||!View.IsPainted)){this.Views.Remove(Entity);}
            View.IsPainted=false;
        }
        this.Tell();
        // UiInput が 1 つも無ければ、画面は見えるだけになる。
        var Written=this.Input??new UiInput{UsePointer=false};
        var Now=new UiMenuInput(null,Written.Held,Written.MoveX,Written.MoveY,Written.Submit,Written.Cancel,Written.Scroll,Written.Access??"");
        if(Written.UsePointer){Now=Now with{Pointer=this.Pointer,Reach=this.Reach};}
        Entity?Front=null;
        foreach(var (Entity,_,View) in Screens){
            if(View.Refresh() is {TakesInput:true}){Front=Entity;}
        }
        var HasChanged=Front!=this.Active;
        this.Active=Front;
        this.PointerOver=false;
        var IsHolding=false;
        foreach(var (Entity,Screen,View) in Screens){
            if(View.Menu is not {}Menu){continue;}
            var At=StateOf(in Screen);
            if(Now.Pointer is {}Point&&View.Shown is {}Shown&&Shown.HitAt(Point,Now.Reach).IsOnSurface){this.PointerOver=true;}
            if(Entity==Front){
                if(HasChanged){View.Control.Restart(in Now);}
                var Signals=new List<UiMenuSignal>();
                At=View.Control.Step(Menu,At,in Now,Seconds,View.Shown,Signals,Screen.SelectedIndex);
                if(View.Control.Chose.Length>0){View.Motion.Choose(View.Control.Chose);}
                foreach(var Key in View.Control.Activated){View.Motion.Activate(Key);}
                foreach(var Signal in Signals){
                    this.SignalList.Add((Entity,Signal));
                    // 知らせが 1 つも無いままビルドしたゲームでは、送る System が無い。
                    if(!this.IsSending&&Signal.Event is {}Event){this.Refuse(Event);}
                }
            }else{
                At=Menu.Settle(At,Screen.SelectedIndex);
            }
            At=Menu.Advance(At,Seconds);
            this.Results[Entity]=(At,Menu.PositionOf(At),Menu.IsRevealed(At));
            IsHolding|=Menu.IsPausing;
        }
        return IsHolding;
    }
    internal UiClock ClockOf(Entity Entity){
        if(this.FixedClock is {}Fixed){return Fixed;}
        return new(this.Views[Entity].Microseconds,this.Opens.GetValueOrDefault(Entity)-1,this.ReducesMotion);
    }
    /// <summary>描く画面を、奥から順に渡す。閉じる動きの途中の物も入る。同じ <c>Layer</c> なら、番号の大きい Entity を手前とする。</summary>
    internal (Entity Entity,UiScreen Screen,UiScreenView View)[]TakePictures(){
        var Opened=this.Take();
        var Result=Opened.Concat(this.Views.Where(static Pair=>Pair.Value.Motion.IsClosing).Select(static Pair=>(Pair.Key,default(UiScreen),Pair.Value))).OrderBy(static Item=>Item.Item3.Layer).ThenBy(static Item=>Item.Item1.Id).ToArray();
        foreach(var (_,_,View) in Result){View.Motion.IsStill=this.ReducesMotion||this.FixedClock is not null;}
        return Result;
    }
    /// <summary>乗っている部品と、押している部品の <see cref="UiNode.Key"/>。操作を受けていない画面では、どちらも空。</summary>
    internal (string Hovered,string Pressed)TouchedIn(Entity Entity){
        if(this.Active!=Entity||!this.Views.TryGetValue(Entity,out var View)){return ("","");}
        return (View.Control.Hovered,View.Control.Pressed);
    }
    /// <summary>変わった時だけ書く。</summary>
    internal bool Write(Entity Entity,ref UiScreen Screen){
        if(!this.Results.TryGetValue(Entity,out var Result)||(Result.At==StateOf(in Screen)&&Result.Position==Screen.SelectedIndex&&Result.IsRevealed==Screen.Revealed)){return false;}
        var At=Result.At;
        Screen.Path=At.Path;
        Screen.Selected=At.Selected;
        Screen.Row=UiScreenValues.EntityOf(At.Row);
        Screen.SelectedIndex=Result.Position;
        Screen.RevealSeconds=At.RevealSeconds;
        Screen.RevealText=At.RevealText;
        Screen.Revealed=Result.IsRevealed;
        return true;
    }
}
/// <summary>このフレームの画面を集め始める。<see cref="UiInput"/> を書く System は、これより前に置く。</summary>
[SystemPhase(SystemPhase.FrameInput)]
public struct UiScreenBegin:IWorldSystem{
    public void Update(UiScreens Screens,ref State State)=>Screens.Begin(State.FrameDeltaSeconds);
}
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(UiScreenBegin))]
public struct UiScreenCollect:ISystem{
    public void Update(in UiInput Input,UiScreens Screens)=>Screens.Set(in Input);
    public void Update(Entity Entity,in UiScreen Screen,UiScreens Screens)=>Screens.Add(Entity,in Screen);
}
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(UiScreenCollect))]
public struct UiScreenSolve:IWorldSystem{
    public void Update(UiScreens Screens,ref State State)=>State.IsHeldByScreen=Screens.Solve(State.FrameDeltaSeconds);
}
/// <summary>動かした結果を <see cref="UiScreen"/> へ書く。知らせを受ける System は、これより後に置く。</summary>
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(UiScreenSolve))]
public struct UiScreenWriteback:ISystem{
    public bool Update(Entity Entity,ref UiScreen Screen,UiScreens Screens)=>Screens.Write(Entity,ref Screen);
}
