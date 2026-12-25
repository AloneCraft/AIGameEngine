using System.Text.Json;
namespace CSharpGameEngine.Ui;
/// <summary>矢印の向き。</summary>
public enum UiArrow:byte { Left,Right,Up,Down }
/// <summary>開いている階層と、選んでいる部品。画面の操作の状態は、これだけで決まる。</summary>
/// <param name="Path">開いている下位メニューの名前。外側から <c>/</c> でつなぐ。一番外側のメニューはいつも開いているので、書かない。</param>
/// <param name="Selected">選んでいる部品の名前。空なら、選んでいる物が無い。</param>
public readonly record struct UiMenuState(string Path,string Selected);
/// <summary>押したか、値を変えた知らせ。</summary>
/// <param name="Part">押した部品。<c>cancel</c> の知らせなら、画面そのもの。</param>
/// <param name="Value"><c>slider</c> の新しい値。<c>toggle</c> は、入なら 1、切なら 0。ほかの種類では 0。</param>
public readonly record struct UiMenuSignal(UiPart Part,float Value);
/// <summary>
/// 画面 1 つの、意味の操作。場所も、キーも、時間も知らない。同じ画面なら、見た目を替えても結果は同じになる。見た目を見るのは、矢印の意味を決める時だけ。
/// </summary>
public sealed class UiMenu {
    /// <summary>ECS の値が読めない所に出す字。</summary>
    private const string Unreadable="—";
    private readonly Dictionary<UiPart,IReadOnlyList<UiPart>>Items=[];
    private readonly Dictionary<(UiPart?Part,UiKind Kind,UiStates States),UiStyle>Styles=[];
    private readonly UiPart Outermost;
    public UiMenu(UiScreenDocument Document,UiLook Look){
        ArgumentNullException.ThrowIfNull(Document);
        ArgumentNullException.ThrowIfNull(Look);
        this.Document=Document;
        this.Look=Look;
        this.Outermost=Document.Parts.FirstOrDefault(static Part=>Part.IsOuterMenu)??Document.Root;
        this.HasPressable=Document.Parts.Any(static Part=>Part.IsPressable);
    }
    public UiScreenDocument Document { get; }
    public UiLook Look { get; }
    /// <summary>押せる物があるか。無い画面は、操作を受けない。</summary>
    public bool HasPressable { get; }
    /// <summary>開いている間、ゲームを止める画面か。</summary>
    public bool IsPausing=>this.Document.Root.Values.TryGetValue("pause",out var Pause)&&Pause.Kind==JsonValueKind.True;

    /// <summary>今の画面に合う状態へ直す。無い名前から後ろの階層は閉じ、選んでいる物が無ければ最初の項目を選ぶ。</summary>
    public UiMenuState Settle(UiMenuState At){
        if(!this.HasPressable){ return new("",""); }
        var Opened=this.Opened(At);
        var Items=this.ItemsOf(Opened[^1]);
        var Selected=(Items.FirstOrDefault(Item=>Item.Name==At.Selected)??Items.FirstOrDefault())?.Name??"";
        return new(PathOf(Opened,Opened.Count),Selected);
    }
    /// <summary>開いているメニュー。外側から順に並べる。<c>menu</c> の無い画面では、画面そのもの。</summary>
    public IReadOnlyList<UiPart>Opened(UiMenuState At){
        var Result=new List<UiPart>{ this.Outermost };
        if(string.IsNullOrEmpty(At.Path)){ return Result; }
        foreach(var Name in At.Path.Split('/')){
            if(this.ItemsOf(Result[^1]).FirstOrDefault(Item=>Item.Kind==UiKind.Menu&&Item.Name==Name) is not { }Next){ break; }
            Result.Add(Next);
        }
        return Result;
    }
    private static string PathOf(IReadOnlyList<UiPart>Opened,int Depth)=>string.Join('/',Opened.Take(Depth).Skip(1).Select(static Menu=>Menu.Name));
    /// <summary>メニューの中の、選べる物。まとまりの中の物も、同じ並びに入る。</summary>
    public IReadOnlyList<UiPart>ItemsOf(UiPart Menu){
        ArgumentNullException.ThrowIfNull(Menu);
        if(this.Items.TryGetValue(Menu,out var Found)){ return Found; }
        var Result=new List<UiPart>();
        void Collect(UiPart Owner){
            foreach(var Child in Owner.Children){
                if(!IsPresent(Child)){ continue; }
                if(Child.IsPressable){ Result.Add(Child); }
                else if(Child.Kind==UiKind.Group){ Collect(Child); }
            }
        }
        Collect(Menu);
        this.Items.Add(Menu,Result);
        return Result;
    }
    public UiPart?Chosen(UiMenuState At)=>this.ItemsOf(this.Opened(At)[^1]).FirstOrDefault(Item=>Item.Name==At.Selected);

    /// <summary>今のメニューの中で、次か前へ動く。端では反対の端へ回る。</summary>
    /// <param name="IsHeld">押し続けの繰り返し。端で止める。</param>
    public bool Move(ref UiMenuState At,int Step,bool IsHeld=false){
        var Items=this.ItemsOf(this.Opened(At)[^1]);
        if(Items.Count==0){ return false; }
        var Now=IndexOf(Items,At.Selected);
        var Next=Now+Step;
        if(Now<0){ Next=0; }
        else if(IsHeld){ Next=Math.Clamp(Next,0,Items.Count-1); }
        else { Next=(Next%Items.Count+Items.Count)%Items.Count; }
        if(Next==Now){ return false; }
        At=At with { Selected=Items[Next].Name };
        return true;
    }
    private static int IndexOf(IReadOnlyList<UiPart>Items,string Name){
        for(var Index=0;Index<Items.Count;Index++){
            if(Items[Index].Name==Name){ return Index; }
        }
        return -1;
    }
    /// <summary>選んでいる行の下位メニューを開き、最初の項目を選ぶ。</summary>
    public bool Open(ref UiMenuState At){
        if(this.Chosen(At) is not { Kind:UiKind.Menu }Row||!IsEnabled(Row)){ return false; }
        var Opened=this.Opened(At);
        At=new(PathOf([.. Opened,Row],Opened.Count+1),this.ItemsOf(Row).FirstOrDefault()?.Name??"");
        return true;
    }
    /// <summary>一番奥のメニューを閉じ、開いていた行を選ぶ。一番外側なら <c>cancel</c> の知らせを出す。</summary>
    public bool Back(ref UiMenuState At,ICollection<UiMenuSignal>Signals){
        var Opened=this.Opened(At);
        if(Opened.Count>1){
            At=new(PathOf(Opened,Opened.Count-1),Opened[^1].Name);
            return true;
        }
        if(!this.Document.Root.Values.ContainsKey("cancel")){ return false; }
        Signals.Add(new(this.Document.Root,0f));
        return true;
    }
    /// <summary>下位メニューがあれば開く。無ければ <c>action</c> の知らせを出す。<c>slider</c> では何もしない。</summary>
    public bool Decide(ref UiMenuState At,ICollection<UiMenuSignal>Signals){
        if(this.Chosen(At) is not { }Part||!IsEnabled(Part)){ return false; }
        switch(Part.Kind){
            case UiKind.Menu:return this.Open(ref At);
            case UiKind.Slider:return false;
            case UiKind.Toggle:{
                if(IsOn(Part) is not { }On){ return false; }
                var Next=1f;
                if(On){ Next=0f; }
                Signals.Add(new(Part,Next));
                return true;
            }
            default:
                Signals.Add(new(Part,0f));
                return true;
        }
    }
    /// <summary>選んでいる <c>slider</c> の値を、<c>step</c> の何倍か変える。範囲の端で止まり、変わらなければ知らせない。</summary>
    public bool Change(UiMenuState At,int Step,ICollection<UiMenuSignal>Signals){
        if(this.Chosen(At) is not { Kind:UiKind.Slider }Part||!IsEnabled(Part)||RangeOf(Part) is not { }Range){ return false; }
        return Send(Part,Range,Math.Clamp(Range.Value+Range.Step*Step,Range.Least,Range.Most),Signals);
    }
    /// <summary>選んでいる <c>slider</c> を、決めた値にする。値は、下限から <c>step</c> ずつの所か、上限にそろえる。</summary>
    public bool Place(UiMenuState At,float Value,ICollection<UiMenuSignal>Signals){
        if(this.Chosen(At) is not { Kind:UiKind.Slider }Part||!IsEnabled(Part)||RangeOf(Part) is not { }Range||!float.IsFinite(Value)){ return false; }
        return Send(Part,Range,Range.Settle(Value),Signals);
    }
    private static bool Send(UiPart Part,UiRange Range,float Value,ICollection<UiMenuSignal>Signals){
        if(Value==Range.Value){ return false; }
        Signals.Add(new(Part,Value));
        return true;
    }
    /// <summary>開いている階層のどれかにある部品を、名前で選ぶ。見えているかは調べない。無ければ、何も変えずに false。</summary>
    public bool Point(ref UiMenuState At,string Name){
        var Opened=this.Opened(At);
        for(var Depth=Opened.Count;Depth>0;Depth--){
            if(IndexOf(this.ItemsOf(Opened[Depth-1]),Name)<0){ continue; }
            At=new(PathOf(Opened,Depth),Name);
            return true;
        }
        return false;
    }
    /// <summary>今のメニューの中の、<c>access</c> が同じ字の項目を、指して決定する。</summary>
    public bool Access(ref UiMenuState At,char Key,ICollection<UiMenuSignal>Signals){
        var Wanted=char.ToUpperInvariant(Key);
        var Found=this.ItemsOf(this.Opened(At)[^1]).FirstOrDefault(Item=>Item.Values.TryGetValue("access",out var Written)&&Written.Text.Length==1&&char.ToUpperInvariant(Written.Text[0])==Wanted);
        if(Found is null){ return false; }
        At=At with { Selected=Found.Name };
        this.Decide(ref At,Signals);
        return true;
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
            var Beside=new UiMenuState(PathOf(Opened,Depth),Opened[Depth].Name);
            if(!this.Move(ref Beside,Forward,IsHeld)){ return false; }
            this.Open(ref Beside);
            At=Beside;
            return true;
        }
        return false;
    }
    private bool IsRow(UiPart Menu)=>this.StyleOf(Menu).IsRow;

    /// <summary>今あるか。まだ ECS の値は読めないので、<c>visible</c> の結び付けは「無い」、<c>repeat</c> は 0 行とする（ui.binding で読む）。</summary>
    internal static bool IsPresent(UiPart Part)=>!Part.Values.ContainsKey("repeat")&&IsTrue(Part,"visible");
    internal static bool IsEnabled(UiPart Part)=>IsTrue(Part,"enabled");
    private static bool IsTrue(UiPart Part,string Name)=>!Part.Values.TryGetValue(Name,out var Written)||Written.Kind==JsonValueKind.True;
    /// <summary>入り切りの今の値。読めなければ <see langword="null"/>。</summary>
    internal static bool?IsOn(UiPart Part){
        if(!Part.Values.TryGetValue("value",out var Written)||Written.Kind is not (JsonValueKind.True or JsonValueKind.False)){ return null; }
        return Written.Kind==JsonValueKind.True;
    }
    /// <summary><c>slider</c> と <c>gauge</c> の、今の値と範囲。読めなければ <see langword="null"/>。</summary>
    internal static UiRange?RangeOf(UiPart Part){
        float Read(string Name,float Missing){
            if(!Part.Values.TryGetValue(Name,out var Written)){ return Missing; }
            return Written.Number;
        }
        var Range=new UiRange(Read("value",float.NaN),Read("min",0f),Read("max",float.NaN),Read("step",1f));
        if(!float.IsFinite(Range.Value+Range.Least+Range.Most+Range.Step)||Range.Most<=Range.Least){ return null; }
        return Range;
    }
    /// <summary>画面に出す字。<paramref name="Name"/> は <c>text</c>、<c>help</c>、<c>value</c>。</summary>
    internal string TextOf(UiPart Part,string Name){
        if(!Part.Values.TryGetValue(Name,out var Written)){ return ""; }
        var Text=Written.Text;
        if(Written.Kind==JsonValueKind.String&&Text.Contains('{')&&!Text.StartsWith('@')){
            Text=string.Concat((UiTemplate.Parse(Text,out _)??[]).Select(static Run=>{
                if(Run.IsBinding){ return Unreadable; }
                return Run.Literal;
            }));
        }
        if(Name=="value"&&Part.Values.TryGetValue("unit",out var Unit)){ Text=this.Look.Unit(Unit.Text).Replace("{0}",Text,StringComparison.Ordinal); }
        return Text;
    }
    /// <summary>部品の見た目。メニューなら、開いた中身。</summary>
    internal UiStyle StyleOf(UiPart Part,UiStates States=UiStates.None){
        if(this.Styles.TryGetValue((Part,Part.Kind,States),out var Found)){ return Found; }
        return this.Keep((Part,Part.Kind,States),UiLookTarget.Of(Part));
    }
    /// <summary>選べる並びの 1 行としての見た目。入れ子のメニューは、開く行になる。</summary>
    internal UiStyle RowStyleOf(UiPart Part,UiStates States=UiStates.None){
        if(Part.Kind!=UiKind.Menu){ return this.StyleOf(Part,States); }
        if(this.Styles.TryGetValue((Part,UiKind.Item,States),out var Found)){ return Found; }
        return this.Keep((Part,UiKind.Item,States),UiLookTarget.Row(Part));
    }
    /// <summary>エンジンが作る部品の見た目。見た目ファイルに書いていないか、隠してあれば <see langword="null"/>。</summary>
    internal UiStyle?MadeStyleOf(UiKind Kind,UiStates States=UiStates.None){
        if(!this.Look.Rules.Any(Rule=>Rule.Selector.Kind==Kind)){ return null; }
        if(!this.Styles.TryGetValue((null,Kind,States),out var Found)){ Found=this.Keep((null,Kind,States),UiLookTarget.Made(Kind)); }
        if(!Found.IsShown){ return null; }
        return Found;
    }
    private UiStyle Keep((UiPart?Part,UiKind Kind,UiStates States)Key,UiLookTarget Target){
        var Result=new UiStyle(this.Look.Resolve(Target,Key.States),Key.Kind);
        this.Styles.Add(Key,Result);
        return Result;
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
