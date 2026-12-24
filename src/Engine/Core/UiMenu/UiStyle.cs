using System.Numerics;
using System.Text.Json;
namespace CSharpGameEngine.Ui;
/// <summary>重ね終わった見た目の値を、並べる時と描く時に使う形へ直した物。項目の中の部品（<c>label</c> など）も、1 つずつこの形で持つ。</summary>
internal sealed class UiStyle {
    /// <summary>字の大きさの既定値。エンジンに付いてくる字体で読みやすい大きさ。</summary>
    private const float UsualSize=26f;
    private const string UsualFont="Fonts/Roboto-Regular.cgefont";
    private readonly UiResolvedLook Look;
    private readonly string Prefix;
    private readonly Dictionary<string,UiStyle>Parts=new(StringComparer.Ordinal);

    /// <param name="Owner">中の部品なら、入っている項目の見た目。印や帯の大きさは、書かなければ項目の字に合わせる。</param>
    internal UiStyle(UiResolvedLook Look,UiKind Kind,string Prefix="",UiStyle?Owner=null){
        this.Look=Look;
        this.Prefix=Prefix;
        this.Place=this.Word("place");
        this.Submenu=this.Word("submenu")??"beside";
        this.IsRow=this.Word("layout")=="row";
        this.Align=this.Word("align");
        this.Gap=this.Number("gap")??0f;
        this.Grow=this.Number("grow")??0f;
        this.Rows=(int)(this.Number("rows")??float.MaxValue);
        this.Low=this.Number("low")??-1f;
        this.Padding=this.Pair("padding");
        this.Shift=this.Pair("shift");
        this.Width=this.Number("width");
        this.Height=this.Number("height");
        this.IsFullWidth=this.Word("width")=="full";
        this.IsFullHeight=this.Word("height")=="full";
        this.X=this.PerRow("x");
        this.Y=this.PerRow("y");
        this.IsShown=this.Json("show") is not { Kind:JsonValueKind.False };
        this.Fill=this.Color("fill");
        this.LineColor=this.Color("line.color")??Vector4.One;
        this.LineWidth=this.Number("line.width")??0f;
        this.Face=this.Word("face.source")??"";
        this.Slice=this.Number("face.slice")??0f;
        this.Opacity=this.Number("opacity")??1f;
        this.Font=this.Word("font")??UsualFont;
        this.Size=this.Number("size")??Owner?.Size??UsualSize;
        this.TextColor=this.Color("color")??Vector4.One;
        this.Columns=[];
        if(Prefix.Length>0){ return; }
        var Known=UiLookTable.PartsOf(Kind);
        if(this.Json("parts") is { }Written){
            this.Columns=[.. Written.Items.Select(static Item=>UiLookReader.NamesIn(Item).DefaultIfEmpty(Item.Text).ToArray())];
        }else{
            this.Columns=[.. UiLookTable.DefaultParts.Intersect(Known).Select(static Name=>new[]{Name})];
        }
        foreach(var Name in Known){ this.Parts.Add(Name,new(Look,Kind,Name+".",this)); }
    }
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
    internal Vector2 Padding { get; }
    internal Vector2 Shift { get; }
    internal float?Width { get; }
    internal float?Height { get; }
    internal bool IsFullWidth { get; }
    internal bool IsFullHeight { get; }
    private readonly float[]X;
    private readonly float[]Y;
    /// <summary>並べた後のずれ。</summary>
    internal Vector2 Offset(int Row)=>new(this.X[Row%this.X.Length],this.Y[Row%this.Y.Length]);
    internal bool IsShown { get; }
    internal Vector4?Fill { get; }
    internal Vector4 LineColor { get; }
    internal float LineWidth { get; }
    internal string Face { get; }
    internal float Slice { get; }
    internal float Opacity { get; }
    internal string Font { get; }
    internal float Size { get; }
    internal Vector4 TextColor { get; }
    /// <summary>項目の中の部品の並び。中の並びは、縦に重ねる。</summary>
    internal string[][]Columns { get; }

    /// <summary>その中の部品を出すか。</summary>
    internal bool Shows(string Part){
        if(!this.Parts[Part].IsShown){ return false; }
        foreach(var Column in this.Columns){
            if(Column.Contains(Part)){ return true; }
        }
        return false;
    }

    private UiJsonNode?Json(string Name){
        if(this.Look[this.Prefix+Name] is { IsValid:true }Value){ return Value.Json; }
        return null;
    }
    /// <summary>乱数はまだ引かない（ui.shapes）。範囲なら中央、候補なら先頭を使う。</summary>
    private static UiJsonNode Settled(UiJsonNode Json){
        if(Json.Kind==JsonValueKind.Object&&(Json.Find("pick")??Json.Find("cycle")) is { Items.Count:>0 }Choices){ return Choices.Items[0]; }
        return Json;
    }
    private static float?NumberOf(UiJsonNode Json){
        if(Json.Find("random") is { Items.Count:2 }Range){ return (Range.Items[0].Number+Range.Items[1].Number)*0.5f; }
        var Value=Settled(Json).Number;
        if(!float.IsFinite(Value)){ return null; }
        return Value;
    }
    private float?Number(string Name){
        if(this.Json(Name) is not { }Json){ return null; }
        return NumberOf(Json);
    }
    private string?Word(string Name){
        if(this.Json(Name) is not { }Json||Settled(Json) is not { Kind:JsonValueKind.String }Word){ return null; }
        return Word.Text;
    }
    private Vector2 Pair(string Name){
        if(this.Json(Name) is not { }Json){ return default; }
        var Pair=Settled(Json);
        if(Pair.Items.Count==2){ return new(NumberOf(Pair.Items[0])??0f,NumberOf(Pair.Items[1])??0f); }
        return new(NumberOf(Pair)??0f);
    }
    private float[]PerRow(string Name){
        if(this.Json(Name) is not { }Json){ return [0f]; }
        if(Json is { Kind:JsonValueKind.Array,Items.Count:>0 }){ return [.. Json.Items.Select(static Item=>NumberOf(Item)??0f)]; }
        return [NumberOf(Json)??0f];
    }
    private Vector4?Color(string Name){
        if(this.Word(Name) is not { }Text){ return null; }
        var Color=UiColor.Parse(Text);
        return new Vector4(Color.R,Color.G,Color.B,Color.A)/255f;
    }
}
