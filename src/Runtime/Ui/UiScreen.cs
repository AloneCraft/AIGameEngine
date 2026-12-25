using System.Numerics;
using CSharpGameEngine.Authoring;
using CSharpGameEngine.Core;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Ui;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// 画面ファイル（<c>.cgeui</c>）と見た目ファイル（<c>.cgeuitheme</c>）の 1 組を画面に出す。ゲームは <see cref="Open"/> を切り替えるだけでよい。
/// 開いている階層と選択もここに持つので、保存した所から続けられる。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,26)]
public struct UiScreen() {
    /// <summary>画面ファイル。ゲームのフォルダーからの道。</summary>
    public string Screen="";
    /// <summary>見た目ファイル。ゲームのフォルダーからの道。</summary>
    public string Look="";
    public bool Open;
    /// <summary>重ねる順。大きいほど手前で、操作も先に受ける。</summary>
    public int Layer=100;
    /// <summary>開いている下位メニューの名前。外側から <c>/</c> でつなぐ。一番外側だけなら空。</summary>
    public string Path="";
    /// <summary>選んでいる部品の名前。空なら、選んでいる物が無い。</summary>
    public string Selected="";
    /// <summary>選んでいるのが繰り返しの行なら、その元の Entity。</summary>
    public Entity?Row;
    /// <summary>選んでいる物が、上から何番目か。それが消えた時に、同じ位置の物を選ぶために使う。</summary>
    public int SelectedIndex;
    /// <summary>1 字ずつ出す文が替わってからの秒数。同じ文を出し直すなら、0 を書く。</summary>
    public float RevealSeconds;
    /// <summary>秒数がどの文の物か。文の UTF-8 から、決まった式で作った数。</summary>
    public ulong RevealText;
}
/// <summary>画面と見た目のファイル 1 組を読んだ物。閉じても捨てないので、開き直す時に読み直さない。</summary>
internal sealed class UiScreenSource(string Screen,string Look) {
    /// <summary>読んだファイルと、その時の更新時刻と大きさ。無かったファイルも入れる。</summary>
    private readonly Dictionary<string,(DateTime Time,long Length)>Files=new(StringComparer.Ordinal);
    /// <summary>最後に正しく読めた物。まだ無ければ <see langword="null"/>。</summary>
    internal UiMenu?Menu { get;private set; }
    /// <summary>読めなかった理由と、まだ描けない値。</summary>
    internal IReadOnlyList<string>Messages { get;private set; }=[];

    /// <summary>まだ読んでいないか、ファイルが変わっていれば読む。書き間違いの間は、前に読めた物を残す。</summary>
    internal void Refresh(){
        if(this.Files.Count>0&&this.Files.All(static File=>StampOf(File.Key)==File.Value)){ return; }
        this.Files.Clear();
        var Messages=new List<string>();
        try{
            if(this.Read(Messages) is { }Read){ this.Menu=Read; }
        }catch(Exception Error) when(Error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException){
            // 保存の途中なら、次に調べる時には読める。
            this.Files.Clear();
            Messages.Add($"\"{Screen}\" と \"{Look}\" を読めない。{Error.Message}");
        }
        foreach(var Message in Messages.Except(this.Messages)){ Console.Error.WriteLine("CGE-UI-SCREEN "+Message); }
        this.Messages=Messages;
    }
    private UiMenu?Read(List<string>Messages){
        var Problems=new UiProblems();
        UiScreenDocument?Document=null;
        UiLook?Style=null;
        if(this.Bytes(Screen) is { }ScreenBytes){ Document=UiScreenDocument.Read(ScreenBytes,Screen,Problems); }
        else { Messages.Add($"画面ファイル \"{Screen}\" が無い。UiScreen の Screen に、ゲームのフォルダーからの道を書く。"); }
        if(this.Bytes(Look) is { }LookBytes){ Style=UiLook.Read(LookBytes,Look,this.Bytes,Problems); }
        else { Messages.Add($"見た目ファイル \"{Look}\" が無い。UiScreen の Look に、ゲームのフォルダーからの道を書く。"); }
        var Errors=ErrorsIn(Problems);
        if(Document is not null&&Style is not null&&Errors.Length==0){
            var Together=new UiProblems();
            UiLookCheck.Check(Style,[Document],null,Together);
            // 1 つの見た目を何枚もの画面で使えるように、この画面に無い名前だけは見のがす。全部の画面との組は cge ui check が調べる。
            Errors=[.. ErrorsIn(Together).Where(static Problem=>Problem.Kind!=UiProblemKind.UnknownName)];
        }
        Messages.AddRange(Errors.Select(static Problem=>Problem.ToString()));
        if(Messages.Count>0){ return null; }
        var Missing=UiMenuPainter.NotDrawn(Style!);
        if(Missing.Count>0){ Messages.Add($"{Look}: まだ描けない値がある。残りだけで描く。{string.Join("、",Missing)}"); }
        return new(Document!,Style!);
    }
    private static UiProblem[]ErrorsIn(UiProblems Problems)=>[.. Problems.Items.Where(static Problem=>Problem.Severity==DiagnosticSeverity.Error)];
    private ReadOnlyMemory<byte>?Bytes(string Path){
        // 読む前の時刻を覚える。読んでいる間に変わったら、次にもう一度読む。
        this.Files[Path]=StampOf(Path);
        if(Path.Length==0||!File.Exists(ContentRoot.Resolve(Path))){ return null; }
        return File.ReadAllBytes(ContentRoot.Resolve(Path));
    }
    private static (DateTime Time,long Length)StampOf(string Path){
        if(Path.Length==0){ return default; }
        var File=new FileInfo(ContentRoot.Resolve(Path));
        if(!File.Exists){ return default; }
        return (File.LastWriteTimeUtc,File.Length);
    }
}
/// <summary>開いている画面 1 枚の控え。</summary>
internal sealed class UiScreenView(UiScreenSource Source,IUiValues Values) {
    private UiMenu?Shared;
    private UiMenu?Own;
    internal UiScreenSource Source { get; }=Source;
    internal UiMenuControl Control { get; }=new();
    /// <summary>この Entity から見える値で動く画面。まだ正しく読めていなければ <see langword="null"/>。</summary>
    internal UiMenu?Menu{
        get{
            if(!ReferenceEquals(this.Shared,this.Source.Menu)){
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
            if(!ReferenceEquals(this.ShownMenu,this.Menu)){ return null; }
            return this.ShownLayout;
        }
    }
    private UiMenu?ShownMenu;
    private UiMenuLayout?ShownLayout;
    internal UiMenuLayout Arrange(UiMenu Menu,UiMenuState At,Vector2 Screen,IUiMeasure Measure){
        this.ShownMenu=Menu;
        return this.ShownLayout=UiMenuLayout.Create(Menu,At,Screen,Measure,this.Control.Scroll);
    }
}
/// <summary>開いている画面の控え。読んだファイル、並べた場所、送った行数のような、捨てても作り直せる物だけを持つ。</summary>
[EngineService]
public sealed partial class UiScreens {
    /// <summary>ファイルが変わったかを調べる間隔。</summary>
    private const float CheckSeconds=0.5f;
    private readonly Dictionary<(string Screen,string Look),UiScreenSource>Sources=[];
    private readonly Dictionary<Entity,UiScreenView>Views=[];
    private readonly List<(Entity Entity,UiScreen Screen)>Open=[];
    private readonly Dictionary<Entity,(UiMenuState At,int Position)>Results=[];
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
    internal IReadOnlyList<(Entity Screen,UiMenuSignal Signal)>Signals=>this.SignalList;
    /// <summary>カーソルが画面の部品の上にある。ゲームは、このとき世界の物を選ばないようにできる。</summary>
    public bool PointerOver { get;private set; }
    /// <summary>読めなかったファイルと値、送れなかった知らせ、見た目に書いてあるがまだ描けない値。どれも、場所と直し方を書く。</summary>
    public IReadOnlyList<string>Diagnostics=>[.. this.Sources.Values.SelectMany(static Source=>Source.Messages).Concat(this.Unread).Concat(this.Unsent).Distinct()];
    private IEnumerable<string>Unread=>this.Views.Values.SelectMany(static View=>View.Menu?.Unread??[]).Select(static Item=>Item.ToString());
    /// <summary>画面の座標で書いた、カーソルの場所。画面に出す環境だけが書く。</summary>
    internal Vector2?Pointer { get;set; }
    /// <summary>字と絵の測り方。画面に出す環境だけが書く。</summary>
    internal IUiMeasure?Measure { get;set; }

    /// <summary>知らせを送るコードがあるか。</summary>
    private readonly bool IsSending=false;
    public UiScreens()=>Register(this.Tables,ref this.IsSending);
    /// <summary>画面ファイルに書いてある型を読むコードを登録し、知らせを送るコードがあるかを答える。中身はソース生成器が作る。画面ファイルが無ければ、何もしない。</summary>
    static partial void Register(Dictionary<string,UiComponentRows>Tables,ref bool IsSending);

    internal void Begin(float Seconds){
        this.SinceCheck+=Seconds;
        this.IsReady=false;
        this.Open.Clear();
        this.Results.Clear();
        this.SignalList.Clear();
        this.Input=null;
        this.Pointer=null;
    }
    internal void Set(in UiInput Input)=>this.Input=Input;
    internal void Add(Entity Entity,in UiScreen Screen){
        if(Screen.Open){ this.Open.Add((Entity,Screen)); }
        // 開き直した時に最初の項目から始まるように、閉じている画面の階層と選択は空にする。
        else { this.Results[Entity]=(new("",""),0); }
    }
    /// <summary>開いている画面が使う型だけを、集めるようにする。</summary>
    private void Prepare(){
        this.IsReady=true;
        foreach(var Table in this.Tables.Values){ Table.Clear(); }
        var Views=this.Open.Select(Item=>this.ViewOf(Item.Entity,in Item.Screen)).ToArray();
        // 途中で替えると、集めた値と画面が合わなくなる。集める前に調べる。
        if(this.SinceCheck>=CheckSeconds){
            this.SinceCheck=0f;
            foreach(var Source in Views.Select(static View=>View.Source).Distinct()){ Source.Refresh(); }
        }
        foreach(var View in Views){
            if(View.Menu is not { }Menu){ continue; }
            foreach(var Type in Menu.Types){
                if(!this.Tables.TryGetValue(Type,out var Table)){ continue; }
                Table.IsNeeded=true;
                Table.IsRepeated|=Menu.RepeatedTypes.Contains(Type);
            }
        }
    }
    /// <summary>画面が読む値を 1 つ控える。生成された System が、型を持つ Entity ごとに呼ぶ。</summary>
    internal void Keep<T>(string Type,Entity Entity,in T Component) where T:struct{
        if(!this.IsReady){ this.Prepare(); }
        if(this.Tables[Type] is not UiComponentRows<T>{ IsNeeded:true }Table){ return; }
        var IsScreen=false;
        foreach(var Item in this.Open){ IsScreen|=Item.Entity==Entity; }
        Table.Add(Entity,in Component,IsScreen);
    }
    /// <summary>知らせを送れなかった。生成されたコードが呼ぶ。</summary>
    internal void Refuse(UiEvent Event){
        var Items=string.Join("、",Event.Items.Where(Item=>!Event[Item].IsRead).Select(static Item=>$"\"{Item}\""));
        var Reason="この知らせを送るコードが無いか、値の型が合わない。ゲームをビルドし直す。";
        if(Items.Length>0){ Reason=$"{Items} に渡す値を読めない。"; }
        this.Unsent.Add($"{Event.Part.Location}: 「{Event.Part.Name}」の知らせ {Event.Name} を送れない。{Reason}");
    }
    private void Tell(){
        foreach(var Message in this.Unread.Concat(this.Unsent)){
            if(this.Told.Add(Message)){ Console.Error.WriteLine("CGE-UI-SCREEN "+Message); }
        }
    }
    /// <summary>開いている画面を、奥から順に渡す。同じ <c>Layer</c> なら、番号の大きい Entity を手前とする。渡した物は空にする。</summary>
    internal (Entity Entity,UiScreen Screen,UiScreenView View)[]Take(){
        if(!this.IsReady){ this.Prepare(); }
        this.IsReady=false;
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
        if(this.Views.TryGetValue(Entity,out var Found)&&ReferenceEquals(Found.Source,Source)){ return Found; }
        // 前に読んだ物を使う時も、閉じている間に変わっていないかを調べる。
        Source.Refresh();
        if(this.Active==Entity){ this.Active=null; }
        return this.Views[Entity]=new(Source,new UiScreenValues(this.Tables,Entity));
    }
    internal static UiMenuState StateOf(in UiScreen Screen)=>new(Screen.Path??"",Screen.Selected??"",UiScreenValues.RowOf(Screen.Row),Screen.RevealSeconds,Screen.RevealText);

    /// <summary>入力を 1 フレーム分進める。返すのは、開いている画面がゲームを止めるか。</summary>
    internal bool Solve(float Seconds){
        var Screens=this.Take();
        foreach(var Closed in this.Views.Keys.Except(Screens.Select(static Item=>Item.Entity)).ToArray()){ this.Views.Remove(Closed); }
        this.Tell();
        // UiInput が 1 つも無ければ、画面は見えるだけになる。
        var Written=this.Input??new UiInput { UsePointer=false };
        var Now=new UiMenuInput(null,Written.Held,Written.MoveX,Written.MoveY,Written.Submit,Written.Cancel,Written.Scroll,Written.Access??"");
        if(Written.UsePointer){ Now=Now with { Pointer=this.Pointer }; }
        Entity?Front=null;
        foreach(var (Entity,_,View) in Screens){
            if(View.Refresh() is { TakesInput:true }){ Front=Entity; }
        }
        var HasChanged=Front!=this.Active;
        this.Active=Front;
        this.PointerOver=false;
        var IsHolding=false;
        foreach(var (Entity,Screen,View) in Screens){
            if(View.Menu is not { }Menu){ continue; }
            var At=StateOf(in Screen);
            if(Now.Pointer is { }Point&&View.Shown is { }Shown&&Shown.HitAt(Point).IsOnSurface){ this.PointerOver=true; }
            if(Entity==Front){
                if(HasChanged){ View.Control.Restart(in Now); }
                var Signals=new List<UiMenuSignal>();
                At=View.Control.Step(Menu,At,in Now,Seconds,View.Shown,Signals,Screen.SelectedIndex);
                foreach(var Signal in Signals){
                    this.SignalList.Add((Entity,Signal));
                    // 知らせが 1 つも無いままビルドしたゲームでは、送る System が無い。
                    if(!this.IsSending&&Signal.Event is { }Event){ this.Refuse(Event); }
                }
            }else{
                At=Menu.Settle(At,Screen.SelectedIndex);
            }
            At=Menu.Advance(At,Seconds);
            this.Results[Entity]=(At,Menu.PositionOf(At));
            IsHolding|=Menu.IsPausing;
        }
        return IsHolding;
    }
    /// <summary>乗っている部品と、押している部品の <see cref="UiNode.Key"/>。操作を受けていない画面では、どちらも空。</summary>
    internal (string Hovered,string Pressed)TouchedIn(Entity Entity){
        if(this.Active!=Entity||!this.Views.TryGetValue(Entity,out var View)){ return ("",""); }
        return (View.Control.Hovered,View.Control.Pressed);
    }
    /// <summary>変わった時だけ書く。</summary>
    internal bool Write(Entity Entity,ref UiScreen Screen){
        if(!this.Results.TryGetValue(Entity,out var Result)||(Result.At==StateOf(in Screen)&&Result.Position==Screen.SelectedIndex)){ return false; }
        var At=Result.At;
        Screen.Path=At.Path;
        Screen.Selected=At.Selected;
        Screen.Row=UiScreenValues.EntityOf(At.Row);
        Screen.SelectedIndex=Result.Position;
        Screen.RevealSeconds=At.RevealSeconds;
        Screen.RevealText=At.RevealText;
        return true;
    }
}
/// <summary>このフレームの画面を集め始める。<see cref="UiInput"/> を書く System は、これより前に置く。</summary>
[SystemPhase(SystemPhase.FrameInput)]
internal struct UiScreenBegin:IWorldSystem {
    public void Update(UiScreens Screens,ref State State)=>Screens.Begin(State.FrameDeltaSeconds);
}
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(UiScreenBegin))]
internal struct UiScreenCollect:ISystem {
    public void Update(in UiInput Input,UiScreens Screens)=>Screens.Set(in Input);
    public void Update(Entity Entity,in UiScreen Screen,UiScreens Screens)=>Screens.Add(Entity,in Screen);
}
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(UiScreenCollect))]
internal struct UiScreenSolve:IWorldSystem {
    public void Update(UiScreens Screens,ref State State)=>State.IsHeldByScreen=Screens.Solve(State.FrameDeltaSeconds);
}
/// <summary>動かした結果を <see cref="UiScreen"/> へ書く。知らせを受ける System は、これより後に置く。</summary>
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(UiScreenSolve))]
internal struct UiScreenWriteback:ISystem {
    public bool Update(Entity Entity,ref UiScreen Screen,UiScreens Screens)=>Screens.Write(Entity,ref Screen);
}
