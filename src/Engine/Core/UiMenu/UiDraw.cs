using System.Globalization;
using System.Numerics;
namespace CSharpGameEngine.Ui;
public enum UiDrawKind:byte { Fill,Text,Image }
/// <summary>描き切れない時に残す順。小さい物から省く。</summary>
public enum UiRank:byte { Decor,Surface,Letter }
/// <summary>1 字の乗せ方。</summary>
public enum UiLetterLook:byte {
    Plain,
    /// <summary>縁の色の箱に乗せる。</summary>
    Box,
    /// <summary>字と箱の色を入れ替える。</summary>
    Inverted,
}
/// <summary>1 字だけの指定。改行は数えない。</summary>
/// <param name="Font">空なら、文の字体。</param>
/// <param name="Tilt">時計回りの度。</param>
/// <param name="Y">文の大きさと同じ単位の、下へのずれ。</param>
/// <param name="Opacity">文の濃さに掛ける。</param>
public readonly record struct UiLetter(string Font="",float Scale=1f,float Tilt=0f,float Y=0f,UiLetterLook Look=UiLetterLook.Plain,float Opacity=1f);
/// <summary>描く物 1 つ。先の物ほど奥にある。</summary>
/// <param name="Source">字なら字体、絵なら絵の道。</param>
/// <param name="Color">0〜1 の sRGB。</param>
/// <param name="Cut">絵のうち使う範囲。左、上、幅、高さを画素で書く。全部なら 0。</param>
public readonly record struct UiDraw(UiDrawKind Kind,Vector2 Place,Vector2 Size,Vector4 Color,string Source="",string Text="",float FontSize=0f,Vector4 Cut=default) {
    /// <summary>傾き、大きさ、ずれ。無ければ <see cref="Place"/> のまま出す。</summary>
    public Matrix3x2?Turn { get;init; }
    /// <summary>四角の代わりの多角形。<see cref="Turn"/> をかける前の、画面の座標。</summary>
    public Vector2[]?Points { get;init; }
    /// <summary>字なら縁取りの太さ。多角形なら、面ではなく、この太さの縁だけを内側に描く。</summary>
    public float LineWidth { get;init; }
    /// <summary>字の縁と、字を乗せる箱の色。</summary>
    public Vector4 LineColor { get;init; }
    /// <summary>字の間に足す長さ。</summary>
    public float Spacing { get;init; }
    /// <summary>行から次の行までの長さ。0 なら、字体の決めた長さ。</summary>
    public float LineHeight { get;init; }
    /// <summary>1 字ごとの指定。無ければ、どの字も文のまま出す。</summary>
    public IReadOnlyList<UiLetter>?Letters { get;init; }
    /// <summary>この中だけに出す、へこみの無い多角形。全部の内側だけが見える。座標は、変形した後の画面の物。</summary>
    public IReadOnlyList<Vector2[]>?Clips { get;init; }
    public UiRank Rank { get;init; }
    /// <summary>元の部品の名前。省いた時に知らせるために使う。</summary>
    public string Part { get;init; }="";
}
/// <summary>字の並びの長さ。字の間に足す長さと、書いた行の高さは、字の測り方が知らないので、ここで合わせる。</summary>
internal static class UiText {
    internal static Vector2 SizeOf(IUiMeasure Measure,string Font,string Text,float Size,float Spacing,float LineHeight=0f){
        var Result=Measure.Text(Font,Text,Size);
        if(LineHeight>0f&&Text.Length>0){ Result.Y=LineHeight*(1+Text.Count(static Letter=>Letter=='\n')); }
        if(Spacing==0f||Text.Length==0){ return Result; }
        if(!Text.Contains('\n')){ return Result with { X=Math.Max(0f,Result.X+Spacing*(UiReveal.Count(Text)-1)) }; }
        Result.X=0f;
        foreach(var Line in Text.Split('\n')){ Result.X=Math.Max(Result.X,SizeOf(Measure,Font,Line,Size,Spacing).X); }
        return Result;
    }
    /// <summary>見た目の 1 字ずつ。改行は、1 つの物として渡す。</summary>
    internal static IEnumerable<string>LettersOf(string Text){
        for(var At=0;At<Text.Length;){
            var Length=StringInfo.GetNextTextElementLength(Text,At);
            yield return Text.Substring(At,Length);
            At+=Length;
        }
    }
}
