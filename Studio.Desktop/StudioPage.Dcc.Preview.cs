using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>
/// 下見の絵を、画面の画素数で描く。描く側の座標は決めた大きさ（幅×高さ）のままで、拡大して描く。
/// 小さい絵を引き伸ばすと、ぼやけて見える。
/// </summary>
internal static class DccPreview{
    /// <summary>これより多い画素では描かない。描き直しが重くなる。</summary>
    private const float MostPixels=4_000_000;

    internal static SKBitmap Bitmap(Image View,int Width,int Height){
        var Raster=View.XamlRoot?.RasterizationScale??1;
        // まだ配置されていないときは、2 倍で描いておく。
        var Scale=Math.Max(2,Raster);
        if(View.ActualWidth>0&&View.ActualHeight>0){Scale=Math.Min(View.ActualWidth/Width,View.ActualHeight/Height)*Raster;}
        var Limit=Math.Max(1,MathF.Sqrt(MostPixels/(Width*Height)));
        var Factor=(float)Math.Clamp(Scale,1,Limit);
        return new SKBitmap(new SKImageInfo((int)MathF.Round(Width*Factor),(int)MathF.Round(Height*Factor),SKColorType.Bgra8888,SKAlphaType.Premul));
    }

    /// <param name="Width">描く側の座標の幅。</param>
    internal static SKCanvas Canvas(SKBitmap Bitmap,int Width){
        var Result=new SKCanvas(Bitmap);
        Result.Scale(Bitmap.Width/(float)Width);
        return Result;
    }
}
