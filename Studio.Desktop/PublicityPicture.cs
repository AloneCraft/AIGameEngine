using System.Runtime.InteropServices;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>描いた画面の上に、題名とひと言を重ねる。</summary>
internal static class PublicityPicture{
    private const float MostWidth=0.88f;

    /// <param name="Pixels">RGBA の絵。ここに直接書く。</param>
    /// <param name="Opacity">題名の濃さ（0～1）。</param>
    internal static void DrawTitle(byte[] Pixels,int Width,int Height,string Title,string Tagline,float Opacity=1f){
        if(!(Opacity>0f)){return;}
        var Strength=(byte)Math.Round(Math.Clamp(Opacity,0f,1f)*255f);
        var Handle=GCHandle.Alloc(Pixels,GCHandleType.Pinned);
        try{
            using var Surface=SKSurface.Create(new SKImageInfo(Width,Height,SKColorType.Rgba8888,SKAlphaType.Opaque),Handle.AddrOfPinnedObject(),Width*4);
            var Canvas=Surface.Canvas;
            // 明るい画面の上でも読めるように、下の方だけを暗くする
            using(var Shade=new SKPaint())
            using(var Gradient=SKShader.CreateLinearGradient(new(0,Height*0.48f),new(0,Height),[SKColors.Black.WithAlpha(0),SKColors.Black.WithAlpha((byte)(Strength*0.72f))],SKShaderTileMode.Clamp)){
                Shade.Shader=Gradient;
                Canvas.DrawRect(0,Height*0.48f,Width,Height*0.52f,Shade);
            }
            var Bottom=Height*0.90f;
            if(Tagline.Length>0){
                using var Small=Fit(Tagline,Height*0.045f,Width*MostWidth);
                Put(Canvas,Tagline,Width*0.5f,Bottom,Small,Height*0.006f,Strength);
                Bottom-=Height*0.085f;
            }
            using var Large=Fit(Title,Height*0.13f,Width*MostWidth);
            Put(Canvas,Title,Width*0.5f,Bottom,Large,Height*0.014f,Strength);
            Surface.Flush();
        }finally{Handle.Free();}
    }

    /// <summary>長い文は、折り返さずに、幅に入るまで小さくする。</summary>
    private static SKFont Fit(string Text,float Size,float Most){
        var Font=StudioPage.MakeUiFont(Size);
        Font.Embolden=true;
        var Width=Font.MeasureText(Text);
        if(Width>Most){Font.Size=Size*Most/Width;}
        return Font;
    }

    private static void Put(SKCanvas Canvas,string Text,float X,float Y,SKFont Font,float EdgeWidth,byte Strength){
        using var Edge=new SKPaint{Color=new SKColor(10,10,16,Strength),IsAntialias=true,Style=SKPaintStyle.Stroke,StrokeWidth=EdgeWidth,StrokeJoin=SKStrokeJoin.Round};
        using var Fill=new SKPaint{Color=SKColors.White.WithAlpha(Strength),IsAntialias=true};
        Canvas.DrawText(Text,X,Y,SKTextAlign.Center,Font,Edge);
        Canvas.DrawText(Text,X,Y,SKTextAlign.Center,Font,Fill);
    }
}
