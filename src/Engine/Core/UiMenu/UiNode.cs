using System.Text.Json;
namespace CSharpGameEngine.Ui;
/// <summary>
/// 今の値で見た、画面の部品 1 つ。<c>repeat</c> のある部品は、行の数だけできる。<c>visible</c> が false の物は作らない。
/// <see cref="UiMenu.Refresh"/> のたびに作り直すので、フレームをまたいで比べる時は <see cref="Key"/> を使う。
/// </summary>
public sealed class UiNode {
    /// <summary>ECS の値が読めない所に出す字。</summary>
    private const string Unreadable="—";
    private readonly UiMenu Menu;
    /// <summary><c>{行.項目}</c> で読む型。繰り返しの行の中でなければ空。</summary>
    private readonly string RowType;
    private IReadOnlyList<UiNode>?Inside;
    private IReadOnlyList<UiNode>?Pressable;
    internal UiNode(UiMenu Menu,UiPart Part,UiRow?Row=null,string RowType=""){
        this.Menu=Menu;
        this.Part=Part;
        this.Row=Row;
        this.RowType=RowType;
    }
    public UiPart Part { get; }
    public string Name=>this.Part.Name;
    public UiKind Kind=>this.Part.Kind;
    /// <summary>繰り返しの行なら、その元。</summary>
    public UiRow?Row { get; }
    /// <summary>画面の中で 1 つだけの名前。繰り返しの行では、部品の名前と元の組。</summary>
    public string Key=>this.Written??=KeyOf(this.Part,this.Row);
    private string?Written;
    /// <summary>部品の名前には <c>:</c> を使えないので、行の分を足しても、ほかの部品と重ならない。</summary>
    private static string KeyOf(UiPart Part,UiRow?Row){
        if(Row is not { }Source){ return Part.Name; }
        return $"{Part.Name}:{Source.Number}.{Source.Generation}";
    }

    /// <summary>今ある、中の部品。画面ファイルに書いた順で、繰り返しの行は <c>sort</c> の順に入る。</summary>
    internal IReadOnlyList<UiNode>Children=>this.Inside??=this.Build();
    /// <summary>画面ファイルには書いてあるが、今は無い。中身も無い。</summary>
    internal bool IsGone { get;init; }
    internal bool IsVisible=>this.IsTrue("visible");
    private List<UiNode>Build(){
        if(this.IsGone||(this.Kind==UiKind.Screen&&!this.IsVisible)){ return []; }
        var Result=new List<UiNode>(this.Part.Children.Count);
        void Add(UiPart Part,UiRow?Row,string Type){
            var Node=new UiNode(this.Menu,Part,Row,Type);
            if(Node.IsVisible){ Result.Add(Node); }
        }
        foreach(var Child in this.Part.Children){
            if(!Child.Values.TryGetValue("repeat",out var Type)){
                Add(Child,this.Row,this.RowType);
                continue;
            }
            foreach(var Row in this.Menu.RowsOf(Child,Type.Text)){ Add(Child,Row,Type.Text); }
        }
        return Result;
    }
    /// <summary>メニューの中の、選べる物。まとまりの中の物も、同じ並びに入る。</summary>
    internal IReadOnlyList<UiNode>Items{
        get{
            if(this.Pressable is { }Found){ return Found; }
            var Result=new List<UiNode>();
            void Collect(UiNode Owner){
                foreach(var Child in Owner.Children){
                    if(Child.Part.IsPressable){ Result.Add(Child); }
                    else if(Child.Kind==UiKind.Group){ Collect(Child); }
                }
            }
            Collect(this);
            return this.Pressable=Result;
        }
    }

    internal bool IsEnabled=>this.EnabledKept??=this.IsTrue("enabled");
    // 値は 1 回だけ読む。閉じる動きの間は、元の Entity がもう無くても、最後に見えていた値で描く。
    private bool?EnabledKept;
    private (bool?Value,bool IsRead)OnKept;
    private (UiRange?Value,bool IsRead)RangeKept;
    private string?ImageKept;
    private readonly Dictionary<string,string>TextsKept=new(StringComparer.Ordinal);
    private bool IsTrue(string Name)=>!this.Part.Values.TryGetValue(Name,out var Written)||this.FlagIn(Name,Written)==true;
    /// <summary>入り切りの今の値。読めなければ <see langword="null"/>。</summary>
    internal bool?IsOn{
        get{
            if(this.OnKept.IsRead){ return this.OnKept.Value; }
            bool?Result=null;
            if(this.Part.Values.TryGetValue("value",out var Written)){ Result=this.FlagIn("value",Written); }
            this.OnKept=(Result,true);
            return Result;
        }
    }
    private bool?FlagIn(string Name,UiJsonNode Written)=>Written.Kind switch {
        JsonValueKind.True=>true,
        JsonValueKind.False=>false,
        JsonValueKind.String=>this.ReadOne(Name,Written.Text).IsOn,
        _=>null,
    };
    /// <summary><c>slider</c> と <c>gauge</c> の、今の値と範囲。読めなければ <see langword="null"/>。</summary>
    internal UiRange?Range{
        get{
            if(!this.RangeKept.IsRead){ this.RangeKept=(this.ReadRange(),true); }
            return this.RangeKept.Value;
        }
    }
    private UiRange?ReadRange(){
        float Read(string Name,float Missing){
            if(!this.Part.Values.TryGetValue(Name,out var Written)){ return Missing; }
            if(Written.Kind==JsonValueKind.String){ return this.ReadOne(Name,Written.Text).Number; }
            return Written.Number;
        }
        var Range=new UiRange(Read("value",float.NaN),Read("min",0f),Read("max",float.NaN),Read("step",1f));
        if(!float.IsFinite(Range.Value+Range.Least+Range.Most+Range.Step)||Range.Most<=Range.Least){ return null; }
        return Range;
    }
    /// <summary>絵のファイル。無いか、読めなければ空。</summary>
    internal string Image=>this.ImageKept??=this.ReadImage();
    private string ReadImage(){
        if(!this.Part.Values.TryGetValue("source",out var Source)){ return ""; }
        if(!Source.Text.Contains('{')){ return Source.Text; }
        return this.ReadOne("source",Source.Text).Letters??"";
    }
    /// <summary>画面に出す字。<paramref name="Name"/> は <c>text</c>、<c>help</c>、<c>value</c>。</summary>
    internal string TextOf(string Name){
        if(this.TextsKept.TryGetValue(Name,out var Found)){ return Found; }
        return this.TextsKept[Name]=this.ReadText(Name);
    }
    private string ReadText(string Name){
        if(!this.Part.Values.TryGetValue(Name,out var Written)){ return ""; }
        var Text=Written.Text;
        if(Written.Kind==JsonValueKind.String&&Text.Contains('{')&&!Text.StartsWith('@')){
            Text=string.Concat(this.Menu.Template(Text).Select(Run=>{
                if(!Run.IsBinding){ return Run.Literal; }
                return this.Read(Name,Run).Shown??Unreadable;
            }));
        }
        if(Name=="value"&&this.Part.Values.TryGetValue("unit",out var Unit)){ Text=this.Menu.Look.Unit(Unit.Text).Replace("{0}",Text,StringComparison.Ordinal); }
        return Text;
    }

    // ---- 値を読む ----

    private UiValue ReadOne(string Name,string Text){
        if(this.Menu.Template(Text) is not [{ IsBinding:true }Run]){ return UiValue.Unbuilt; }
        return this.Read(Name,Run);
    }
    private UiValue Read(string Name,UiTemplatePart Run){
        if(Run.Type==UiTemplatePart.Row){
            if(this.Row is not { }Source){ return UiValue.None; }
            if(Run.Member.Length==0){ return UiValue.Of(Source); }
            return this.Menu.Read(this.Part,Name,this.RowType,Run.Member,Source);
        }
        return this.Menu.Read(this.Part,Name,Run.Type,Run.Member,null);
    }
    /// <summary>この部品が出す知らせ。項目の値は、ここで読み終える。</summary>
    /// <param name="Value"><c>toggle</c> と <c>slider</c> の新しい値。</param>
    internal UiEvent?Event(float Value){
        var Entry="action";
        if(this.Kind==UiKind.Screen){ Entry="cancel"; }
        if(!this.Part.Values.TryGetValue(Entry,out var Written)){ return null; }
        var Name=Written.Text;
        var Values=new Dictionary<string,UiValue>(StringComparer.Ordinal);
        if(Written.Kind==JsonValueKind.Object){
            Name=Written.Find("event")?.Text??"";
            foreach(var Member in Written.Members){
                if(Member.Name!="event"){ Values[Member.Name]=this.Passed(Entry,Member.Value); }
            }
        }
        if(this.Kind==UiKind.Toggle){ Values[UiEvent.NewValue]=UiValue.Flag(Value!=0f); }
        if(this.Kind==UiKind.Slider){ Values[UiEvent.NewValue]=UiValue.Fraction(Value); }
        return new(Name,this.Part,Values);
    }
    private UiValue Passed(string Entry,UiJsonNode Json){
        switch(Json.Kind){
            case JsonValueKind.True:return UiValue.Flag(true);
            case JsonValueKind.False:return UiValue.Flag(false);
            case JsonValueKind.Number:return UiValue.Parse(Json);
        }
        if(Json.Text.Contains('{')){ return this.ReadOne(Entry,Json.Text); }
        return UiValue.Words(Json.Text);
    }
}
