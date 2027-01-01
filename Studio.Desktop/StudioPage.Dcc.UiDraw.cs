using System.Numerics;
using System.Text;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Rendering;
using AIGameEngine.Ui;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>
/// ゲームの画面の下見を描く。並べ方はゲームと同じ計算の結果を受け取り、字はゲームの字体の絵から描く。
/// </summary>
internal sealed class DccUiDrawPainter(DccUiHudFiles Files):IDisposable{
    private readonly Dictionary<string,SKImage?> Pictures=new(StringComparer.Ordinal);
    private readonly Dictionary<FontAtlas,SKImage> Letters=[];

    public void Dispose(){
        foreach(var Picture in this.Pictures.Values){Picture?.Dispose();}
        foreach(var Letter in this.Letters.Values){Letter.Dispose();}
        this.Pictures.Clear();
        this.Letters.Clear();
    }

    internal void Paint(SKCanvas Canvas,IReadOnlyList<UiDraw> Draws){
        foreach(var Draw in Draws){
            Canvas.Save();
            foreach(var Clip in Draw.Clips??[]){
                using var Shape=PathOf(Clip);
                Canvas.ClipPath(Shape,antialias:true);
            }
            if(Draw.Turn is {} Turn){
                Canvas.Concat(new SKMatrix(Turn.M11,Turn.M21,Turn.M31,Turn.M12,Turn.M22,Turn.M32,0f,0f,1f));
            }
            switch(Draw.Kind){
                case UiDrawKind.Text:this.Text(Canvas,in Draw);break;
                case UiDrawKind.Image:this.Picture(Canvas,in Draw);break;
                default:Fill(Canvas,in Draw);break;
            }
            Canvas.Restore();
        }
    }

    private static SKColor ColorOf(Vector4 Color)=>(SKColor)new SKColorF(Color.X,Color.Y,Color.Z,Color.W);
    private static SKPath PathOf(Vector2[] Points){
        using var Result=new SKPathBuilder();
        Result.AddPoly(Array.ConvertAll(Points,static Point=>new SKPoint(Point.X,Point.Y)),true);
        return Result.Detach();
    }

    private static void Fill(SKCanvas Canvas,in UiDraw Draw){
        using var Paint=new SKPaint{Color=ColorOf(Draw.Color),IsAntialias=true};
        if(Draw.Points is not {} Points){
            Canvas.DrawRect(Draw.Place.X,Draw.Place.Y,Draw.Size.X,Draw.Size.Y,Paint);
            return;
        }
        using var Shape=PathOf(Points);
        if(Draw.LineWidth>0f){
            // 縁は内側だけに描くので、倍の太さで描いて外側を切る。
            Canvas.ClipPath(Shape,antialias:true);
            Paint.Style=SKPaintStyle.Stroke;
            Paint.StrokeWidth=Draw.LineWidth*2f;
        }
        Canvas.DrawPath(Shape,Paint);
    }

    private void Picture(SKCanvas Canvas,in UiDraw Draw){
        if(!this.Pictures.TryGetValue(Draw.Source,out var Found)){
            if(Files.Read(Draw.Source) is {} Bytes){Found=SKImage.FromEncodedData(Bytes);}
            this.Pictures.Add(Draw.Source,Found);
        }
        if(Found==null){return;}
        var From=new SKRect(0f,0f,Found.Width,Found.Height);
        if(Draw.Cut!=default){From=SKRect.Create(Draw.Cut.X,Draw.Cut.Y,Draw.Cut.Z,Draw.Cut.W);}
        using var Tint=SKColorFilter.CreateBlendMode(ColorOf(Draw.Color),SKBlendMode.Modulate);
        using var Paint=new SKPaint{ColorFilter=Tint,IsAntialias=true};
        var Sampling=new SKSamplingOptions(SKFilterMode.Linear,SKMipmapMode.Linear);
        if(Files.IsPixelScreen){Sampling=new SKSamplingOptions(SKFilterMode.Nearest);}
        Canvas.DrawImage(Found,From,SKRect.Create(Draw.Place.X,Draw.Place.Y,Draw.Size.X,Draw.Size.Y),Sampling,Paint);
    }

    private void Text(SKCanvas Canvas,in UiDraw Draw){
        if(Draw.FontSize<=0f||Files.Atlas(Draw.Source) is not {} Font){return;}
        if(Draw.LineWidth>0f&&Draw.LineColor.W>0f){this.Line(Canvas,in Draw,Font,Draw.LineColor,Draw.LineWidth);}
        this.Line(Canvas,in Draw,Font,Draw.Color,0f);
    }
    private void Line(SKCanvas Canvas,in UiDraw Draw,FontAtlas Font,Vector4 Color,float Outline){
        var Sheet=this.SheetOf(Font);
        var Size=Draw.FontSize;
        var LineHeight=Draw.LineHeight;
        if(LineHeight<=0f){LineHeight=Font.LineHeight*Size;}
        using var Sharp=Edge(Color.W,Outline/(Size*Font.SpreadEm*2f),Size*Font.SpreadEm*2f*Canvas.TotalMatrix.MapRadius(1f));
        using var Paint=new SKPaint{Color=ColorOf(Color with{W=1f}),ColorFilter=Sharp,IsAntialias=true};
        var Pen=Draw.Place+new Vector2(0f,Font.Ascent*Size);
        var Index=0;
        foreach(var Letter in UiText.LettersOf(Draw.Text)){
            if(Letter[0] is '\n' or '\r'){
                if(Letter.Contains('\n')){Pen=new(Draw.Place.X,Pen.Y+LineHeight);}
                continue;
            }
            var Own=new UiLetter(string.Empty);
            if(Index<Draw.Letters?.Count){Own=Draw.Letters[Index];}
            Index++;
            foreach(var Rune in Letter.EnumerateRunes()){
                if(!Font.TryGetGlyph(Rune.Value,out var Glyph)&&!Font.TryGetGlyph('?',out Glyph)){continue;}
                if(Glyph.HasQuad&&Own.Opacity>0f){
                    var From=new SKRect(Glyph.U0*Font.AtlasWidth,Glyph.V0*Font.AtlasHeight,Glyph.U1*Font.AtlasWidth,Glyph.V1*Font.AtlasHeight);
                    var To=new SKRect(Pen.X+Glyph.PlaneLeft*Size,Pen.Y+Own.Y-Glyph.PlaneTop*Size,Pen.X+Glyph.PlaneRight*Size,Pen.Y+Own.Y-Glyph.PlaneBottom*Size);
                    Canvas.DrawImage(Sheet,From,To,new SKSamplingOptions(SKFilterMode.Linear),Paint);
                }
                Pen.X+=Glyph.Advance*Size;
            }
            Pen.X+=Draw.Spacing;
        }
    }
    private SKImage SheetOf(FontAtlas Font){
        if(this.Letters.TryGetValue(Font,out var Known)){return Known;}
        var Made=SKImage.FromPixelCopy(new SKImageInfo(Font.AtlasWidth,Font.AtlasHeight,SKColorType.Alpha8,SKAlphaType.Premul),Font.Distance,Font.AtlasWidth);
        this.Letters.Add(Font,Made);
        return Made;
    }
    /// <summary>輪郭からの距離を、字の濃さに直す。輪郭の 1 画素の間で、濃さが変わる。</summary>
    /// <param name="Wider">輪郭を外へ広げる割合。</param>
    /// <param name="Pixels">距離の端から端までが、画面の何画素に当たるか。</param>
    private static SKColorFilter Edge(float Opacity,float Wider,float Pixels){
        var Alpha=new byte[256];
        var Same=new byte[256];
        var Line=MathF.Max(0.5f-Wider,8f/256f);
        for(var Index=0;Index<256;Index++){
            Same[Index]=(byte)Index;
            Alpha[Index]=(byte)MathF.Round(Math.Clamp((Index/255f-Line)*MathF.Max(Pixels,1f)+0.5f,0f,1f)*Math.Clamp(Opacity,0f,1f)*255f);
        }
        return SKColorFilter.CreateTable(Alpha,Same,Same,Same);
    }
}
