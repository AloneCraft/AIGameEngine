namespace AIGameEngine.Authoring.Dcc;

/// <summary>縦横の比を変えずに中央へ収めた絵の、押した位置を絵の中の位置に直す。</summary>
public static class DccCanvasFit{
    /// <param name="X">絵を入れた枠の左上から測った位置。</param>
    /// <param name="Inside">絵の左上を 0、右下を 1 とする位置。</param>
    /// <returns>左右か上下の余白を押していれば false。</returns>
    public static bool TryLocate(double X,double Y,double AreaWidth,double AreaHeight,double PictureWidth,double PictureHeight,out (float X,float Y) Inside){
        Inside=default;
        if(!(AreaWidth>0)||!(AreaHeight>0)||!(PictureWidth>0)||!(PictureHeight>0)){return false;}
        var Scale=Math.Min(AreaWidth/PictureWidth,AreaHeight/PictureHeight);
        var Across=(X-(AreaWidth-PictureWidth*Scale)*0.5)/(PictureWidth*Scale);
        var Down=(Y-(AreaHeight-PictureHeight*Scale)*0.5)/(PictureHeight*Scale);
        if(Across<0||Across>=1||Down<0||Down>=1){return false;}
        Inside=((float)Across,(float)Down);
        return true;
    }
}
