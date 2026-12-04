using Android.Content;
using Android.Graphics;
using Android.Views;
using AIGameEngine.Runtime.Windows;
namespace AIGameEngine.Runtime.Android;
internal sealed class ScreenTextView(Context Context):View(Context){
    private readonly Paint Brush=new(PaintFlags.AntiAlias);
    protected override void OnDraw(Canvas Canvas){
        base.OnDraw(Canvas);
        var Scale=Math.Min(this.Width,this.Height)/1080f;
        if(Scale<=0){return;}
        foreach(var Text in AndroidGameHost.LatestText.OrderBy(Text=>Text.Layer)){
            if(!float.IsFinite(Text.Size)||Text.Size<=0||!float.IsFinite(Text.OffsetX)||!float.IsFinite(Text.OffsetY)){continue;}
            var Lines=Text.Text.ReplaceLineEndings("\n").Split('\n');
            this.Brush.TextSize=Scale*Text.Size;
            this.Brush.Color=Color.Argb(Channel(Text.ColorA),Channel(Text.ColorR),Channel(Text.ColorG),Channel(Text.ColorB));
            var Metrics=this.Brush.GetFontMetrics()!;
            var LineHeight=Metrics.Descent-Metrics.Ascent;
            var Width=Lines.Max(Line=>this.Brush.MeasureText(Line));
            var TopLeft=ScreenUiPlacement.TopLeft(Text.Anchor,Text.Pivot,
                new(Text.OffsetX*Scale,Text.OffsetY*Scale),new(Width,Lines.Length*LineHeight),this.Width,this.Height);
            for(int Line=0;Line<Lines.Length;Line++){
                var Remaining=Width-this.Brush.MeasureText(Lines[Line]);
                var Offset=Text.Alignment.ToString()switch{"Center"=>Remaining/2,"Right"=>Remaining,_=>0};
                Canvas.DrawText(Lines[Line],TopLeft.X+Offset,TopLeft.Y-Metrics.Ascent+Line*LineHeight,this.Brush);
            }
        }
    }
    protected override void Dispose(bool Disposing){
        if(Disposing){this.Brush.Dispose();}
        base.Dispose(Disposing);
    }
    private static int Channel(float Value){
        if(float.IsFinite(Value)){
            return(int)MathF.Round(Math.Clamp(Value,0,1)*255);
        }else{
            return 0;
        }
    }
}
