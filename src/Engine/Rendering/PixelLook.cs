namespace CSharpGameEngine.Rendering;
/// <summary>粗く描く大きさと、色の段階数。大きさが 0 なら使わない。</summary>
public readonly record struct PixelLookSettings(int Width,int Height,int ColorLevels){
    /// <summary>一辺の上限。これを超える値は使わない。</summary>
    public const int MaximumExtent=4096;
    public bool IsEnabled=>this.Width>0&&this.Height>0&&this.Width<=MaximumExtent&&this.Height<=MaximumExtent;
}
/// <summary>粗い画面を出力へ写す位置。<paramref name="Scale"/> は拡大率で、残りは出力の画素で表す四角。</summary>
public readonly record struct PixelLookLayout(int Scale,int X,int Y,int Width,int Height);
/// <summary>小さな画面に描いて整数倍で拡大する見た目の計算。</summary>
public static class PixelLook{
    public static PixelLookLayout Layout(int OutputWidth,int OutputHeight,int PixelWidth,int PixelHeight){
        var Scale=Math.Max(1,Math.Min(OutputWidth/PixelWidth,OutputHeight/PixelHeight));
        var Width=PixelWidth*Scale;
        var Height=PixelHeight*Scale;
        return new(Scale,(OutputWidth-Width)/2,(OutputHeight-Height)/2,Width,Height);
    }
    /// <summary>出力の画素が指す粗い画面の画素。余白を指すときは false。</summary>
    public static bool TryToPixel(in PixelLookLayout Layout,float OutputX,float OutputY,out float X,out float Y){
        X=(OutputX-Layout.X)/Layout.Scale;
        Y=(OutputY-Layout.Y)/Layout.Scale;
        return OutputX>=Layout.X&&OutputY>=Layout.Y&&OutputX<Layout.X+Layout.Width&&OutputY<Layout.Y+Layout.Height;
    }
    /// <summary>0～1 の色を <paramref name="Levels"/> 段階にする。2 未満は変えない。シェーダーと同じ式。</summary>
    public static float Quantize(float Value,int Levels){
        if(Levels<2){ return Value; }
        return MathF.Floor(Value*(Levels-1)+0.5f)/(Levels-1);
    }
}
