namespace AIGameEngine.EngineProbe;

/// <summary>同じ場面を 2 つの環境で描いた絵の差。画素ごとに、赤、緑、青のうち一番大きい差を使う。</summary>
/// <param name="Mean">画素ごとの差の平均。1 は、色の 255 段の 1 段。</param>
/// <param name="SeenPercent">差が 16 段を超える画素の割合。並べて見比べて、やっと分かる差から上。</param>
/// <param name="LoudPercent">差が 64 段を超える画素の割合。はっきり違う色。</param>
internal readonly record struct UiPictureGap(double Mean,double SeenPercent,double LoudPercent){
    internal const int Seen=16,Loud=64;

    internal static UiPictureGap Between(PngImage Left,PngImage Right)=>Between(Left,Right,Left.Width,Left.Height);
    /// <summary>左上の、決まった広さだけを比べる。</summary>
    internal static UiPictureGap Between(PngImage Left,PngImage Right,int Width,int Height){
        if(Left.Width!=Right.Width||Left.Height!=Right.Height){throw new InvalidOperationException($"絵の大きさが違います。{Left.Width}×{Left.Height} と {Right.Width}×{Right.Height}");}
        var (Sum,SeenCount,LoudCount)=(0L,0,0);
        for(var Y=0;Y<Height;Y++){
            for(var X=0;X<Width;X++){
                var (First,Second)=(Left.At(X,Y),Right.At(X,Y));
                var Gap=Math.Max(Math.Abs(First.R-Second.R),Math.Max(Math.Abs(First.G-Second.G),Math.Abs(First.B-Second.B)));
                Sum+=Gap;
                if(Gap>Seen){SeenCount++;}
                if(Gap>Loud){LoudCount++;}
            }
        }
        double All=Width*Height;
        return new(Math.Round(Sum/All,3),Math.Round(SeenCount*100/All,3),Math.Round(LoudCount*100/All,3));
    }
}
