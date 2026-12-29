using System.Text.Json;
namespace CSharpGameEngine.Ui;
/// <summary>矢印の向き。</summary>
public enum UiArrow:byte { Left,Right,Up,Down }
/// <summary>開いている階層、選んでいる部品、1 字ずつ出す文の進み。画面の操作の状態は、これだけで決まる。</summary>
/// <param name="Path">開いている下位メニューの名前。外側から <c>/</c> でつなぐ。一番外側のメニューはいつも開いているので、書かない。</param>
/// <param name="Selected">選んでいる部品の名前。空なら、選んでいる物が無い。</param>
/// <param name="Row">選んでいるのが繰り返しの行なら、その元。</param>
/// <param name="RevealSeconds">1 字ずつ出す文が替わってからの秒数。</param>
/// <param name="RevealText">秒数がどの文の物か。1 字ずつ出す文が無ければ 0。</param>
public readonly record struct UiMenuState(string Path,string Selected,UiRow?Row=null,float RevealSeconds=0f,ulong RevealText=0UL);
/// <summary>押したか、値を変えた知らせ。</summary>
/// <param name="Part">押した部品。<c>cancel</c> の知らせなら、画面そのもの。</param>
/// <param name="Value"><c>slider</c> の新しい値。<c>toggle</c> は、入なら 1、切なら 0。ほかの種類では 0。</param>
/// <param name="Event">ゲームへ送る知らせ。</param>
public readonly record struct UiMenuSignal(UiPart Part,float Value,UiEvent?Event=null);
/// <summary>
/// 画面 1 つの、意味の操作。場所も、キーも知らない。同じ画面と同じ値なら、見た目を替えても結果は同じになる。見た目を見るのは、矢印の意味を決める時だけ。
/// </summary>
public sealed class UiMenu {
    /// <summary>乱数を使わない見た目では、行を <see langword="null"/> にして使い回す。</summary>
    private readonly Dictionary<(UiPart?Part,UiKind Kind,UiRow?Row),UiStyle>Styles;
    private readonly Dictionary<(UiPart?Part,UiKind Kind),(IReadOnlyDictionary<string,UiLookValue>Usual,bool HasChance,UiLayers Layers,IReadOnlyList<UiClip>Clips)>Looks;
    private readonly Dictionary<UiLookSheet.Word,UiLayer[]>Hands;
    /// <summary>行ごとに覚える数の上限。行が入れ替わり続けても増え続けないように、超えたら最初から覚え直す。</summary>
    private const int MostStyles=4096;
    private readonly Dictionary<string,IReadOnlyList<UiTemplatePart>>Templates;
    private readonly UiPart Outermost;
    private readonly UiPart?Revealed;
    private IUiValues?Values;
    /// <summary>画面そのもの。</summary>
    internal UiNode Root { get;private set; }
    /// <summary>読めなかった所。今の値の分と、1 つ前の値の分。入力を調べる時と描く時で、読む所が違う。</summary>
    private HashSet<UiUnread>Now=[],Before=[];
    public UiMenu(UiScreenDocument Document,UiLook Look){
        ArgumentNullException.ThrowIfNull(Document);
        ArgumentNullException.ThrowIfNull(Look);
        this.Document=Document;
        this.Look=Look;
        this.Scene=new(Look.Written);
        this.Styles=[];
        this.Looks=[];
        this.Hands=[];
        this.Templates=new(StringComparer.Ordinal);
        this.Outermost=Document.Parts.FirstOrDefault(static Part=>Part.IsOuterMenu)??Document.Root;
        this.Revealed=Document.Parts.FirstOrDefault(static Part=>Part.Values.ContainsKey("reveal"));
        this.HasPressable=Document.Parts.Any(static Part=>Part.IsPressable);
        this.RepeatedTypes=Document.Parts.Where(static Part=>Part.Values.ContainsKey("repeat")).Select(static Part=>Part.Values["repeat"].Text).ToHashSet(StringComparer.Ordinal);
        this.Types=TypesIn(Document);
        this.Root=new(this,Document.Root);
    }
    private UiMenu(UiMenu Shared){
        this.Document=Shared.Document;
        this.Look=Shared.Look;
        this.Scene=Shared.Scene;
        this.Styles=Shared.Styles;
        this.Looks=Shared.Looks;
        this.Hands=Shared.Hands;
        this.Templates=Shared.Templates;
        this.Outermost=Shared.Outermost;
        this.Revealed=Shared.Revealed;
        this.HasPressable=Shared.HasPressable;
        this.RepeatedTypes=Shared.RepeatedTypes;
        this.Types=Shared.Types;
        this.Root=new(this,this.Document.Root);
    }
    public UiScreenDocument Document { get; }
    public UiLook Look { get; }
    /// <summary>押せる種類が、画面ファイルに書いてあるか。</summary>
    public bool HasPressable { get; }
    /// <summary>画面そのものが、今あるか。無ければ何も出さず、操作も受けず、ゲームも止めない。</summary>
    public bool IsVisible=>this.Root.IsVisible;
    /// <summary>今、操作を受けるか。押せる物が今 1 つも無い画面は受けないが、一番外側のメニューがあれば、項目が無くても「戻る」を受ける。</summary>
    public bool TakesInput{
        get{
            if(!this.IsVisible){ return false; }
            var First=this.Opened(default)[0];
            return !First.IsGone&&(First.Kind==UiKind.Menu||First.Items.Count>0);
        }
    }
    /// <summary>この画面が読む、ECS の型の名前。無ければ、値が変わっても画面は変わらない。</summary>
    public IReadOnlySet<string>Types { get; }
    /// <summary>そのうち、行として並べる型。</summary>
    public IReadOnlySet<string>RepeatedTypes { get; }
    /// <summary>開いている間、ゲームを止める画面か。</summary>
    public bool IsPausing=>this.IsVisible&&this.Document.Root.Values.TryGetValue("pause",out var Pause)&&Pause.Kind==JsonValueKind.True;
    /// <summary>読めなかった値。見えていない部品の分は入らない。</summary>
    public IReadOnlyCollection<UiUnread>Unread{
        get{
            if(this.Now.Count+this.Before.Count==0){ return []; }
            return [.. this.Now.Union(this.Before)];
        }
    }

    // ---- 値 ----

    /// <summary>同じ画面を、別の Entity の値で見るための写し。見た目の計算は一緒に使う。</summary>
    public UiMenu Fork(){
        if(this.Types.Count==0){ return this; }
        return new(this);
    }
    /// <summary>値を読み直す。前に受け取った <see cref="UiNode"/> は、古い値のまま残る。</summary>
    public void Refresh(IUiValues Values){
        ArgumentNullException.ThrowIfNull(Values);
        if(this.Types.Count==0){ return; }
        this.Values=Values;
        this.Root=new(this,this.Document.Root);
        (this.Now,this.Before)=(this.Before,this.Now);
        this.Now.Clear();
    }
    private static HashSet<string>TypesIn(UiScreenDocument Document){
        var Result=new HashSet<string>(StringComparer.Ordinal);
        void Look(UiJsonNode Json){
            if(Json.Kind==JsonValueKind.String&&Json.Text.Contains('{')&&!Json.Text.StartsWith('@')){
                foreach(var Run in UiTemplate.Parse(Json.Text,out _)??[]){
                    if(Run.IsBinding&&Run.Type!=UiTemplatePart.Row){ Result.Add(Run.Type); }
                }
            }
            foreach(var Member in Json.Members){ Look(Member.Value); }
        }
        foreach(var (Name,Json) in Document.Parts.SelectMany(static Part=>Part.Values)){
            if(Name=="repeat"){ Result.Add(Json.Text); }
            else { Look(Json); }
        }
        return Result;
    }
    internal IReadOnlyList<UiTemplatePart>Template(string Text){
        if(!this.Templates.TryGetValue(Text,out var Found)){ this.Templates.Add(Text,Found=UiTemplate.Parse(Text,out _)??[]); }
        return Found;
    }
    internal UiValue Read(UiPart Part,string Entry,string Type,string Member,UiRow?Row){
        if(this.Values is null){ return UiValue.Unbuilt; }
        var Result=this.Values.Read(Type,Member,Row);
        // まだ始まっていない会話のように、無いのが普通の場面がある。
        if(!Result.IsRead&&!(Entry=="visible"&&Result.Kind==UiValueKind.None)){ this.Now.Add(new(Part,Type,Member,Result.Kind)); }
        return Result;
    }
    private static readonly Comparer<UiValue>Order=Comparer<UiValue>.Create(static (Left,Right)=>UiValue.Compare(in Left,in Right));
    /// <summary>繰り返しの行の元を、並べる順に返す。</summary>
    internal IReadOnlyList<UiRow>RowsOf(UiPart Part,string Type){
        if(this.Values is null){ return []; }
        if(this.Values.RowsOf(Type) is not { }Rows){
            this.Now.Add(new(Part,Type,"",UiValueKind.Unbuilt));
            return [];
        }
        if(!Part.Values.TryGetValue("sort",out var Sort)||this.Template(Sort.Text) is not [{ Member.Length:>0 }Run]){ return Rows; }
        // 元の並びは番号の順なので、同じ値なら番号の順になる。
        return [.. Rows.Select(Row=>(Row,Value:this.Read(Part,"sort",Type,Run.Member,Row))).OrderBy(static Item=>Item.Value,Order).Select(static Item=>Item.Row)];
    }

    // ---- 状態 ----

    /// <summary>今の画面に合う状態へ直す。無い名前から後ろの階層は閉じ、選んでいる物が無ければ同じ位置の項目を選ぶ。文が替わっていれば、秒数を 0 に戻す。</summary>
    /// <param name="Position">選んでいた物が、上から何番目だったか。</param>
    public UiMenuState Settle(UiMenuState At,int Position=0){
        var Result=new UiMenuState("","",null,At.RevealSeconds,At.RevealText);
        var Opened=this.Opened(At);
        if(this.HasPressable){
            var Items=Opened[^1].Items;
            var Chosen=Find(Items,At);
            var Path=PathOf(Opened,Opened.Count);
            if(Chosen is null&&Items.Count>0){
                // 開いていたメニューごと消えたか、何も選んでいなければ、最初の項目にする。
                if(Path!=(At.Path??"")||string.IsNullOrEmpty(At.Selected)){ Position=0; }
                Chosen=Items[Math.Clamp(Position,0,Items.Count-1)];
            }
            Result=On(Result with { Path=Path },Chosen);
        }
        if(this.RevealIn(Opened) is not { }Text){ return Result with { RevealSeconds=0f,RevealText=0UL }; }
        var Mark=UiReveal.Mark(Text.TextOf("text"));
        if(Mark!=At.RevealText){ return Result with { RevealSeconds=0f,RevealText=Mark }; }
        return Result;
    }
    /// <summary>選んでいる物が、上から何番目か。無ければ 0。</summary>
    public int PositionOf(UiMenuState At)=>Math.Max(0,IndexOf(this.Opened(At)[^1].Items,At));
    private static UiMenuState On(UiMenuState At,UiNode?Item)=>At with { Selected=Item?.Name??"",Row=Item?.Row };
    /// <summary>名前と行の両方が合う物。行を書いていなければ、その名前の最初の行。</summary>
    private static bool IsAt(UiNode Item,UiMenuState At)=>Item.Name==At.Selected&&(Item.Row==At.Row||Item.Row is null||At.Row is null);
    private static UiNode?Find(IReadOnlyList<UiNode>Items,UiMenuState At){
        var Index=IndexOf(Items,At);
        if(Index<0){ return null; }
        return Items[Index];
    }
    private static int IndexOf(IReadOnlyList<UiNode>Items,UiMenuState At){
        for(var Index=0;Index<Items.Count;Index++){
            if(IsAt(Items[Index],At)){ return Index; }
        }
        return -1;
    }
    /// <summary>開いているメニュー。外側から順に並べる。<c>menu</c> の無い画面では、画面そのもの。一番外側のメニューが今無ければ、空のメニュー 1 つ。</summary>
    public IReadOnlyList<UiNode>Opened(UiMenuState At){
        var First=this.Root;
        if(!ReferenceEquals(this.Outermost,this.Document.Root)){ First=Within(this.Root,this.Outermost)??new(this,this.Outermost){ IsGone=true }; }
        var Result=new List<UiNode>{ First };
        if(string.IsNullOrEmpty(At.Path)){ return Result; }
        foreach(var Name in At.Path.Split('/')){
            if(Result[^1].Items.FirstOrDefault(Item=>Item.Kind==UiKind.Menu&&Item.Name==Name) is not { }Next){ break; }
            Result.Add(Next);
        }
        return Result;
    }
    /// <summary>同じ面の上にある部品。中のメニューの中身は、別の面なので見ない。</summary>
    private static UiNode?Within(UiNode Owner,UiPart Part){
        foreach(var Child in Owner.Children){
            if(Child.Part==Part){ return Child; }
            if(Child.Kind==UiKind.Group&&Within(Child,Part) is { }Found){ return Found; }
        }
        return null;
    }
    private static string PathOf(IReadOnlyList<UiNode>Opened,int Depth)=>string.Join('/',Opened.Take(Depth).Skip(1).Select(static Menu=>Menu.Name));
    /// <summary>メニューの中の、選べる物。まとまりの中の物も、同じ並びに入る。</summary>
    public IReadOnlyList<UiNode>ItemsOf(UiNode Menu){
        ArgumentNullException.ThrowIfNull(Menu);
        return Menu.Items;
    }
    public UiNode?Chosen(UiMenuState At)=>Find(this.Opened(At)[^1].Items,At);

    // ---- 1 字ずつ出す文 ----

    /// <summary>1 字ずつ出す文のうち、今見えている物。</summary>
    private UiNode?RevealIn(IReadOnlyList<UiNode>Opened){
        if(this.Revealed is not { }Part){ return null; }
        if(Within(this.Root,Part) is { }Found){ return Found; }
        foreach(var Menu in Opened){
            if(Within(Menu,Part) is { }Inside){ return Inside; }
        }
        return null;
    }
    /// <summary>全部出るまでの秒数。1 字ずつ出す文が無ければ 0。</summary>
    private float RevealLength(UiMenuState At){
        if(this.Revealed is not { }Part||this.RevealIn(this.Opened(At)) is not { }Text){ return 0f; }
        return UiReveal.Count(Text.TextOf("text"))*Part.Values["reveal"].Number;
    }
    /// <summary>文を、過ぎた秒数だけ先へ進める。出そろったら止まる。</summary>
    public UiMenuState Advance(UiMenuState At,float Seconds){
        var Length=this.RevealLength(At);
        if(At.RevealSeconds>=Length){ return At; }
        return At with { RevealSeconds=Math.Min(At.RevealSeconds+Seconds,Length) };
    }
    /// <summary>まだ出そろっていなければ、残りを全部出す。出そろっていれば、何も変えずに false。</summary>
    internal bool ShowAll(ref UiMenuState At){
        var Length=this.RevealLength(At);
        if(At.RevealSeconds>=Length){ return false; }
        At=At with { RevealSeconds=Length };
        return true;
    }
    /// <summary>1 字ずつ出す文が、出そろっているか。その文が無ければ false。</summary>
    public bool IsRevealed(UiMenuState At){
        var Length=this.RevealLength(At);
        return Length>0f&&At.RevealSeconds>=Length;
    }
    /// <summary>1 字ずつ出す文の、今出ている字数。1 字ずつ出す部品でなければ、全部。</summary>
    internal int LettersOf(UiPart Part,UiMenuState At){
        if(Part!=this.Revealed||At.RevealSeconds>=this.RevealLength(At)){ return int.MaxValue; }
        return UiReveal.LettersAt(At.RevealSeconds,Part.Values["reveal"].Number);
    }

    // ---- 操作 ----

    /// <summary>今のメニューの中で、次か前へ動く。端では反対の端へ回る。</summary>
    /// <param name="IsHeld">押し続けの繰り返し。端で止める。</param>
    public bool Move(ref UiMenuState At,int Step,bool IsHeld=false){
        var Items=this.Opened(At)[^1].Items;
        if(Items.Count==0){ return false; }
        var Now=IndexOf(Items,At);
        var Next=Now+Step;
        if(Now<0){ Next=0; }
        else if(IsHeld){ Next=Math.Clamp(Next,0,Items.Count-1); }
        else { Next=(Next%Items.Count+Items.Count)%Items.Count; }
        if(Next==Now){ return false; }
        At=On(At,Items[Next]);
        return true;
    }
    /// <summary>選んでいる行の下位メニューを開き、最初の項目を選ぶ。</summary>
    public bool Open(ref UiMenuState At){
        if(this.Chosen(At) is not { Kind:UiKind.Menu }Row||!Row.IsEnabled){ return false; }
        var Opened=this.Opened(At);
        At=On(At with { Path=PathOf([.. Opened,Row],Opened.Count+1) },Row.Items.FirstOrDefault());
        return true;
    }
    /// <summary>一番奥のメニューを閉じ、開いていた行を選ぶ。一番外側なら <c>cancel</c> の知らせを出す。</summary>
    public bool Back(ref UiMenuState At,ICollection<UiMenuSignal>Signals){
        var Opened=this.Opened(At);
        if(Opened.Count>1){
            At=On(At with { Path=PathOf(Opened,Opened.Count-1) },Opened[^1]);
            return true;
        }
        if(!this.Document.Root.Values.ContainsKey("cancel")){ return false; }
        Signal(this.Root,0f,Signals);
        return true;
    }
    private static void Signal(UiNode Node,float Value,ICollection<UiMenuSignal>Signals)=>Signals.Add(new(Node.Part,Value,Node.Event(Value)));
    /// <summary>下位メニューがあれば開く。無ければ <c>action</c> の知らせを出す。<c>slider</c> では何もしない。1 字ずつ出す文が出そろう前なら、残りを全部出すだけにする。</summary>
    public bool Decide(ref UiMenuState At,ICollection<UiMenuSignal>Signals){
        if(this.ShowAll(ref At)){ return true; }
        if(this.Chosen(At) is not { }Item||!Item.IsEnabled){ return false; }
        switch(Item.Kind){
            case UiKind.Menu:return this.Open(ref At);
            case UiKind.Slider:return false;
            case UiKind.Toggle:{
                if(Item.IsOn is not { }On){ return false; }
                var Next=1f;
                if(On){ Next=0f; }
                Signal(Item,Next,Signals);
                return true;
            }
            default:
                Signal(Item,0f,Signals);
                return true;
        }
    }
    /// <summary>選んでいる <c>slider</c> の値を、<c>step</c> の何倍か変える。範囲の端で止まり、変わらなければ知らせない。</summary>
    public bool Change(UiMenuState At,int Step,ICollection<UiMenuSignal>Signals){
        if(this.Chosen(At) is not { Kind:UiKind.Slider }Item||!Item.IsEnabled||Item.Range is not { }Range){ return false; }
        return Send(Item,Range,Math.Clamp(Range.Value+Range.Step*Step,Range.Least,Range.Most),Signals);
    }
    /// <summary>選んでいる <c>slider</c> を、決めた値にする。値は、下限から <c>step</c> ずつの所か、上限にそろえる。</summary>
    public bool Place(UiMenuState At,float Value,ICollection<UiMenuSignal>Signals){
        if(this.Chosen(At) is not { Kind:UiKind.Slider }Item||!Item.IsEnabled||Item.Range is not { }Range||!float.IsFinite(Value)){ return false; }
        return Send(Item,Range,Range.Settle(Value),Signals);
    }
    private static bool Send(UiNode Item,UiRange Range,float Value,ICollection<UiMenuSignal>Signals){
        if(Value==Range.Value){ return false; }
        Signal(Item,Value,Signals);
        return true;
    }
    /// <summary>開いている階層のどれかにある部品を選ぶ。見えているかは調べない。無ければ、何も変えずに false。</summary>
    /// <param name="Name">部品の名前か、<see cref="UiNode.Key"/>。繰り返しの部品を名前だけで指すと、最初の行になる。</param>
    public bool Point(ref UiMenuState At,string Name){
        var Opened=this.Opened(At);
        for(var Depth=Opened.Count;Depth>0;Depth--){
            if(Opened[Depth-1].Items.FirstOrDefault(Item=>Item.Key==Name||Item.Name==Name) is not { }Found){ continue; }
            At=On(At with { Path=PathOf(Opened,Depth) },Found);
            return true;
        }
        return false;
    }
    /// <summary>今のメニューの中の、<c>access</c> が同じ字の項目を、指して決定する。</summary>
    public bool Access(ref UiMenuState At,char Key,ICollection<UiMenuSignal>Signals){
        if(this.ByAccess(At,Key) is not { }Found){ return false; }
        if(this.ShowAll(ref At)){ return true; }
        At=On(At,Found);
        this.Decide(ref At,Signals);
        return true;
    }
    /// <summary>今のメニューの中の、<c>access</c> が同じ字の項目。</summary>
    internal UiNode?ByAccess(UiMenuState At,char Key){
        var Wanted=char.ToUpperInvariant(Key);
        return this.Opened(At)[^1].Items.FirstOrDefault(Item=>Item.Part.Values.TryGetValue("access",out var Written)&&Written.Text.Length==1&&char.ToUpperInvariant(Written.Text[0])==Wanted);
    }
    /// <summary>矢印を、並ぶ向きと下位メニューの出る向きから、意味の操作へ読み替える。設計書「矢印キーの読み替え」の表を、上から順に見る。</summary>
    public bool Arrow(ref UiMenuState At,UiArrow Arrow,ICollection<UiMenuSignal>Signals,bool IsHeld=false){
        var Opened=this.Opened(At);
        var IsRow=this.IsRow(Opened[^1]);
        var IsSideways=Arrow is UiArrow.Left or UiArrow.Right;
        var Chosen=this.Chosen(At);
        if(IsRow!=IsSideways&&Chosen is { Kind:UiKind.Slider }){
            var Step=-1;
            if(Arrow is UiArrow.Right or UiArrow.Up){ Step=1; }
            return this.Change(At,Step,Signals);
        }
        var Forward=-1;
        if(Arrow is UiArrow.Right or UiArrow.Down){ Forward=1; }
        if(IsRow==IsSideways){ return this.Move(ref At,Forward,IsHeld); }
        // ここから先の矢印は、並ぶ向きと直角。下位が並ぶ向きに出る時も、残った軸の矢印で開くので、向きは「進む」か「戻る」だけで決まる。
        if(Chosen is { Kind:UiKind.Menu }&&Forward>0){ return this.Open(ref At); }
        if(Opened.Count>1&&Forward<0){ return this.Back(ref At,Signals); }
        if(!IsSideways){ return false; }
        for(var Depth=Opened.Count-1;Depth>0;Depth--){
            if(!this.IsRow(Opened[Depth-1])){ continue; }
            var Beside=On(At with { Path=PathOf(Opened,Depth) },Opened[Depth]);
            if(!this.Move(ref Beside,Forward,IsHeld)){ return false; }
            this.Open(ref Beside);
            At=Beside;
            return true;
        }
        return false;
    }
    private bool IsRow(UiNode Menu)=>this.StyleOf(Menu.Part).IsRow;

    // ---- 見た目 ----

    /// <summary>部品に付かない、画面全体の飾り。</summary>
    internal UiScene Scene { get; }
    /// <summary>画面全体の飾りの乱数。</summary>
    internal UiDice SceneDiceOf(UiClock Clock)=>new UiDice(this.Look.Written.Seed,this.Document.Root.Name,Clock).Of(UiKind.Screen,"scene",null);
    /// <summary>部品を並べる時の値。メニューなら、開いた中身。</summary>
    internal UiStyle StyleOf(UiPart Part,UiRow?Row=null)=>this.Keep(Part,Part.Kind,Row);
    /// <summary>選べる並びの 1 行としての値。入れ子のメニューは、開く行になる。</summary>
    internal UiStyle RowStyleOf(UiPart Part,UiRow?Row=null)=>this.Keep(Part,RowKindOf(Part),Row);
    /// <summary>エンジンが作る部品の値。見た目ファイルに書いていないか、隠してあれば <see langword="null"/>。</summary>
    internal UiStyle?MadeStyleOf(UiKind Kind){
        if(!this.Look.HasRule(Kind)||this.Keep(null,Kind,null) is not { IsShown:true }Found){ return null; }
        return Found;
    }
    /// <summary>部品を描く時の、状態ごとの値。</summary>
    internal UiLayers LayersOf(UiPart Part)=>this.LooksOf(Part,Part.Kind).Layers;
    internal UiLayers RowLayersOf(UiPart Part)=>this.LooksOf(Part,RowKindOf(Part)).Layers;
    internal UiLayers MadeLayersOf(UiKind Kind)=>this.LooksOf(null,Kind).Layers;
    /// <summary>部品で流す時間割。</summary>
    /// <param name="Kind">入れ子のメニューでは、親の中の行と、開いた中身で違う種類になる。</param>
    internal IReadOnlyList<UiClip>ClipsOf(UiPart?Part,UiKind Kind)=>this.LooksOf(Part,Kind).Clips;
    /// <summary>部品 1 つの乱数。</summary>
    internal UiDice DiceOf(UiPart?Part,UiKind Kind,UiRow?Row,UiClock Clock=default)=>new UiDice(this.Look.Written.Seed,this.Document.Root.Name,Clock).Of(Kind,Part?.Name??"",Row);
    internal static UiKind RowKindOf(UiPart Part){
        if(Part.Kind==UiKind.Menu){ return UiKind.Item; }
        return Part.Kind;
    }
    private (IReadOnlyDictionary<string,UiLookValue>Usual,bool HasChance,UiLayers Layers,IReadOnlyList<UiClip>Clips)LooksOf(UiPart?Part,UiKind Kind){
        if(this.Looks.TryGetValue((Part,Kind),out var Found)){ return Found; }
        var Target=UiLookTarget.Made(Kind);
        if(Part is { Kind:UiKind.Menu }&&Kind==UiKind.Item){ Target=UiLookTarget.Row(Part); }
        else if(Part is not null){ Target=UiLookTarget.Of(Part); }
        var Usual=this.Look.Resolve(Target,UiStates.None).Values;
        Found=(Usual,UiStyle.HasChance(Usual),this.Look.LayersOf(Target),this.Look.ClipsOf(Target));
        this.Looks.Add((Part,Kind),Found);
        return Found;
    }
    private UiStyle Keep(UiPart?Part,UiKind Kind,UiRow?Row){
        var (Usual,HasChance,_,_)=this.LooksOf(Part,Kind);
        if(!HasChance){ Row=null; }
        if(this.Styles.TryGetValue((Part,Kind,Row),out var Found)){ return Found; }
        if(this.Styles.Count>=MostStyles){ this.Styles.Clear(); }
        Found=new(Usual,Kind,this.DiceOf(Part,Kind,Row));
        this.Styles.Add((Part,Kind,Row),Found);
        return Found;
    }

    // ---- 手で決めた字 ----

    /// <summary>部品の字に当たる、手で決めた字。対象の字が違えば <see langword="null"/>。</summary>
    internal UiLookSheet.Word?WordOf(UiPart Part,string Text){
        if(this.Look.Written.Words.TryGetValue(Part.Name,out var Found)&&Found.For?.Text==Text){ return Found; }
        return null;
    }
    /// <summary>手で決めた字の、1 字ずつの値。</summary>
    internal UiLayer[]LettersOf(UiLookSheet.Word Word){
        if(this.Hands.TryGetValue(Word,out var Found)){ return Found; }
        return this.Hands[Word]=[.. Word.Letters.Select(static Letter=>new UiLayer(Letter.Values,""))];
    }
    /// <summary>部品の、<c>label</c> か直接の字。手で決めた表記があれば、それに替える。</summary>
    internal string LabelOf(UiNode Node){
        var Text=Node.TextOf("text");
        return this.WordOf(Node.Part,Text)?.Shown?.Text??Text;
    }
}
/// <summary>値と範囲。</summary>
internal readonly record struct UiRange(float Value,float Least,float Most,float Step) {
    /// <summary>満タンを 1 とした、今の量。</summary>
    internal float Share=>Math.Clamp((this.Value-this.Least)/(this.Most-this.Least),0f,1f);
    internal float At(float Share)=>this.Least+(this.Most-this.Least)*Share;
    /// <summary>下限から <c>step</c> ずつの所と、上限のうち、近い方。</summary>
    internal float Settle(float Value){
        var Asked=Math.Clamp(Value,this.Least,this.Most);
        var Even=this.Least+MathF.Floor((Asked-this.Least)/this.Step+0.5f)*this.Step;
        if(Even>this.Most){ Even=this.Least+MathF.Floor((this.Most-this.Least)/this.Step)*this.Step; }
        if(this.Most-Asked<MathF.Abs(Even-Asked)){ return this.Most; }
        return Even;
    }
}
