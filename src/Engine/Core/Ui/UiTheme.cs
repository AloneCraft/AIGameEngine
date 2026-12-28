using System.Text.Json;
using CSharpGameEngine.Maps;
namespace CSharpGameEngine.Ui;
/// <summary>
/// 画面の部品の見た目をまとめた定義（<c>.cgeuitheme</c>）。部品は色と寸法を直接持たず、ここから読むので、1 か所の変更が全部の画面に効く。
/// 寸法は画面の座標の値（ドット絵の画面では 1 が 1 ドット）。
/// </summary>
[Obsolete("UiTheme は次の版で無くなる。cge-ui-theme/2 の見た目ファイルに置き換える。移し方は Document/ゲーム画面のUI/前の部品から移す/lv2.md。")]
public sealed record UiTheme {
    public const string Schema="cge-ui-theme/1";
    public const string Extension=UiLook.Extension;
    public string Font { get;init; }="Fonts/Roboto-Regular.cgefont";
    public float FontSize { get;init; }=10f;
    public float LineHeight { get;init; }=13f;
    public float Padding { get;init; }=6f;
    public float BorderWidth { get;init; }=2f;
    /// <summary>窓の角を欠く大きさ。0 なら四角い角。</summary>
    public float Corner { get;init; }=2f;
    public string Cursor { get;init; }="▶";
    public float CharactersPerSecond { get;init; }=45f;
    public UiColor Window { get;init; }=new(18,32,40,245);
    public UiColor Border { get;init; }=new(214,170,92);
    public UiColor Text { get;init; }=new(240,236,220);
    public UiColor Dim { get;init; }=new(120,130,130);
    public UiColor Accent { get;init; }=new(255,205,100);
    public UiColor Danger { get;init; }=new(232,108,92);
    public UiColor Gauge { get;init; }=new(98,190,140);
    public UiColor GaugeBack { get;init; }=new(50,60,66);
    public static UiTheme Parse(ReadOnlyMemory<byte>Utf8){
        using var Document=MapJson.Open(Utf8,Schema);
        var Root=Document.RootElement;
        var Base=new UiTheme();
        float Size(string Name,float Fallback){
            if(!Root.TryGetProperty(Name,out var Value)){ return Fallback; }
            if(Value.ValueKind!=JsonValueKind.Number||!Value.TryGetSingle(out var Result)||!float.IsFinite(Result)||Result<0f){ throw new FormatException($"{Name} must be zero or a positive number."); }
            return Result;
        }
        UiColor Color(string Name,UiColor Fallback)=>MapJson.Text(Root,Name) is { Length:>0 }Value?UiColor.Parse(Value):Fallback;
        return new UiTheme {
            Font=MapJson.Text(Root,"font") is { Length:>0 }Font?Font:Base.Font,
            Cursor=MapJson.Text(Root,"cursor") is { Length:>0 }Cursor?Cursor:Base.Cursor,
            FontSize=Size("fontSize",Base.FontSize),LineHeight=Size("lineHeight",Base.LineHeight),Padding=Size("padding",Base.Padding),
            BorderWidth=Size("borderWidth",Base.BorderWidth),Corner=Size("corner",Base.Corner),CharactersPerSecond=Size("charactersPerSecond",Base.CharactersPerSecond),
            Window=Color("window",Base.Window),Border=Color("border",Base.Border),Text=Color("text",Base.Text),Dim=Color("dim",Base.Dim),
            Accent=Color("accent",Base.Accent),Danger=Color("danger",Base.Danger),Gauge=Color("gauge",Base.Gauge),GaugeBack=Color("gaugeBack",Base.GaugeBack),
        };
    }
}
/// <summary>1 文字ずつ出す会話送り。同じ経過時間なら同じ文字数になる。</summary>
[Obsolete("TextReveal は次の版で無くなる。画面ファイルの text に reveal を書く。移し方は Document/ゲーム画面のUI/前の部品から移す/lv2.md。")]
public struct TextReveal {
    public float Elapsed;
    private bool Skipped;
    public readonly int Shown(string Text,float CharactersPerSecond){
        if(string.IsNullOrEmpty(Text)){ return 0; }
        if(this.Skipped||!(CharactersPerSecond>0f)){ return Text.Length; }
        return (int)Math.Min(Text.Length,this.Elapsed*CharactersPerSecond);
    }
    /// <summary>残りを全部出す。</summary>
    public void Skip()=>this.Skipped=true;
    public void Restart(){
        this.Elapsed=0f;
        this.Skipped=false;
    }
}
