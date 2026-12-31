using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml.Markup;
using SkiaSharp;
using XamlGeometry=Microsoft.UI.Xaml.Media.Geometry;

namespace AIGameEngine.Studio;

/// <summary>
/// 線を、同じ形の塗りつぶしの輪郭にする。画面の描画部品（WebGPU）は塗りの縁だけをなめらかにし、線の縁は階段状に描くため。
/// </summary>
internal static partial class SmoothStroke{
    // 小さい枠のまま変換すると丸みが粗くなるので、拡大して作ってから戻す。
    private const float Detail=64f;
    private static readonly Dictionary<(string,float,bool),string> Made=[];

    [GeneratedRegex(@"-?\d+(\.\d+)?([eE]-?\d+)?")]
    private static partial Regex Number();

    /// <summary>丸い端と丸い角の線で <paramref name="Data"/> を描いた形。<paramref name="Filled"/> なら内側も塗る。</summary>
    internal static XamlGeometry Outline(string Data,float Width,bool Filled=false)=>
        (XamlGeometry)XamlBindingHelper.ConvertValue(typeof(XamlGeometry),Text(Data,Width,Filled));

    /// <summary>中心と半径で決まる輪。</summary>
    internal static XamlGeometry Ring(float Center,float Radius,float Width){
        var Left=(Center-Radius).ToString(CultureInfo.InvariantCulture);
        var Right=(Center+Radius).ToString(CultureInfo.InvariantCulture);
        var Middle=Center.ToString(CultureInfo.InvariantCulture);
        var Size=Radius.ToString(CultureInfo.InvariantCulture);
        return Outline($"M{Left} {Middle}A{Size} {Size} 0 1 1 {Right} {Middle}A{Size} {Size} 0 1 1 {Left} {Middle}Z",Width);
    }

    private static string Text(string Data,float Width,bool Filled){
        if(Made.TryGetValue((Data,Width,Filled),out var Found)){return Found;}
        using var Line=SKPath.ParseSvgPathData(Data)??throw new FormatException(Data);
        Line.Transform(SKMatrix.CreateScale(Detail,Detail));
        using var Pen=new SKPaint{Style=SKPaintStyle.Stroke,StrokeWidth=Width*Detail,StrokeCap=SKStrokeCap.Round,StrokeJoin=SKStrokeJoin.Round};
        using var Builder=new SKPathBuilder();
        Pen.GetFillPath(Line,Builder);
        using var Edge=Builder.Detach();
        using var Whole=Filled?Edge.Op(Line,SKPathOp.Union)??new SKPath(Edge):new SKPath(Edge);
        // 重なった部分を 1 つの輪郭にまとめる。重なりが残ると、そこだけ塗られなくなる。
        using var Simple=Whole.Simplify()??new SKPath(Whole);
        var Result=Number().Replace(Simple.ToSvgPathData(),
            static Value=>(float.Parse(Value.Value,CultureInfo.InvariantCulture)/Detail).ToString("0.####",CultureInfo.InvariantCulture));
        Made[(Data,Width,Filled)]=Result;
        return Result;
    }
}
