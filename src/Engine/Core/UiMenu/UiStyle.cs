using System.Numerics;
using System.Text.Json;
namespace CSharpGameEngine.Ui;
/// <summary>縁からの間。</summary>
/// <param name="Start">左と上。</param>
/// <param name="End">右と下。</param>
internal readonly record struct UiPadding(Vector2 Start,Vector2 End) {
    internal Vector2 Both=>this.Start+this.End;
}
/// <summary>
/// 並べる計算に使う値。状態の無い鍵だけから作るので、選んでも、押しても変わらない。描く時だけに使う値は <see cref="UiLayer"/> が持つ。
/// 項目の中の部品（<c>label</c> など）も、1 つずつこの形で持つ。
/// </summary>
internal sealed class UiStyle {
    /// <summary>字の大きさの既定値。エンジンに付いてくる字体で読みやすい大きさ。</summary>
    private const float UsualSize=26f;
    private const string UsualFont="Fonts/Roboto-Regular.cgefont";
    private readonly IReadOnlyDictionary<string,UiLookValue>Look;
    private readonly string Prefix;
    private readonly UiDice Dice;
    private readonly Dictionary<string,UiStyle>Parts=new(StringComparer.Ordinal);

    /// <param name="Dice">この部品の、この行の乱数。</param>
    /// <param name="Owner">中の部品なら、入っている項目の見た目。印や帯の大きさは、書かなければ項目の字に合わせる。</param>
    internal UiStyle(IReadOnlyDictionary<string,UiLookValue>Look,UiKind Kind,UiDice Dice,string Prefix="",UiStyle?Owner=null){
        this.Look=Look;
        this.Prefix=Prefix;
        this.Dice=Dice;
        this.Place=this.Word("place");
        this.Submenu=this.Word("submenu")??"beside";
        this.IsRow=this.Word("layout")=="row";
        this.Align=this.Word("align");
        this.Gap=this.Number("gap")??0f;
        this.Grow=this.Number("grow")??0f;
        this.Rows=UiMath.Whole(this.Number("rows")??float.MaxValue);
        this.Low=this.Number("low")??-1f;
        this.Padding=this.Edges("padding");
        this.Width=this.Number("width");
        this.Height=this.Number("height");
        this.IsFullWidth=this.Word("width")=="full";
        this.IsFullHeight=this.Word("height")=="full";
        this.X=this.Read("x");
        this.Y=this.Read("y");
        this.Tilt=this.Read("tilt");
        this.Scale=this.Read("scale");
        this.IsShown=this.Json("show") is not { Kind:JsonValueKind.False };
        this.Font=this.Word("font")??UsualFont;
        this.Size=this.Number("size")??Owner?.Size??UsualSize;
        this.LineHeight=this.Number("lineHeight")??0f;
        this.Spacing=this.Number("spacing")??0f;
        this.Columns=[];
        if(Prefix.Length>0){ return; }
        var Known=UiLookTable.PartsOf(Kind);
        if(this.Json("parts") is { }Written){
            this.Columns=[.. Written.Items.Select(static Item=>UiLookReader.NamesIn(Item).DefaultIfEmpty(Item.Text).ToArray())];
        }else{
            this.Columns=[.. UiLookTable.DefaultParts.Intersect(Known).Select(static Name=>new[]{Name})];
        }
        foreach(var Name in Known){ this.Parts.Add(Name,new(Look,Kind,Dice,Name+".",this)); }
    }
    /// <summary>行ごとに違う値になるか。乱数を使っていなければ、全部の行で同じ物を使い回せる。</summary>
    internal static bool HasChance(IReadOnlyDictionary<string,UiLookValue>Look)=>Look.Values.Any(static Value=>IsChance(Value.Json)||Value.Json.Items.Any(IsChance));
    private static bool IsChance(UiJsonNode Json)=>Json.Kind==JsonValueKind.Object;
    /// <summary>項目の中の部品。</summary>
    internal UiStyle this[string Part]=>this.Parts[Part];
    internal string?Place { get; }
    internal string Submenu { get; }
    internal bool IsRow { get; }
    internal string?Align { get; }
    internal float Gap { get; }
    internal float Grow { get; }
    internal int Rows { get; }
    internal float Low { get; }
    internal UiPadding Padding { get; }
    internal float?Width { get; }
    internal float?Height { get; }
    internal bool IsFullWidth { get; }
    internal bool IsFullHeight { get; }
    private readonly UiNumber?X,Y,Tilt,Scale;
    /// <summary>並べた後のずれ。</summary>
    internal Vector2 Offset(int Row)=>new(this.X?.At(in this.Dice,Row)??0f,this.Y?.At(in this.Dice,Row)??0f);
    /// <summary>傾き。時計回りの度。</summary>
    internal float TiltAt(int Row)=>this.Tilt?.At(in this.Dice,Row)??0f;
    internal float ScaleAt(int Row)=>this.Scale?.At(in this.Dice,Row)??1f;
    internal bool IsShown { get; }
    internal string Font { get; }
    internal float Size { get; }
    /// <summary>行から次の行までの長さ。0 なら、字体の決めた長さ。</summary>
    internal float LineHeight { get; }
    /// <summary>字の間に足す長さ。</summary>
    internal float Spacing { get; }
    /// <summary>項目の中の部品の並び。中の並びは、縦に重ねる。</summary>
    internal string[][]Columns { get; }

    private UiJsonNode?Json(string Name){
        if(this.Look.GetValueOrDefault(this.Prefix+Name) is { IsValid:true }Value){ return Value.Json; }
        return null;
    }
    private UiNumber?Read(string Name)=>UiNumber.Read(this.Json(Name),this.Prefix+Name);
    private float?Number(string Name)=>this.Read(Name)?.At(in this.Dice);
    private string?Word(string Name){
        if(this.Json(Name) is not { Kind:JsonValueKind.String or JsonValueKind.Object }Json){ return null; }
        if(Json.Kind==JsonValueKind.Object&&Json.Find("pick") is null){ return null; }
        return UiPick<string>.Read(Json,this.Prefix+Name,static Item=>Item.Text)!.At(in this.Dice);
    }
    private UiPadding Edges(string Name){
        if(this.Json(Name) is not { }Json){ return default; }
        if(Json.Kind!=JsonValueKind.Array){
            var Same=new Vector2(this.Number(Name)??0f);
            return new(Same,Same);
        }
        float At(int Index)=>UiNumber.Read(Json.Items[Index],this.Prefix+Name+"."+Index)!.At(in this.Dice);
        var Start=new Vector2(At(0),At(1));
        if(Json.Items.Count==2){ return new(Start,Start); }
        return new(Start,new(At(2),At(3)));
    }
}
