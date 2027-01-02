namespace AIGameEngine.Studio;

/// <summary>
/// 図を見る位置と倍率。図の点 p は、画面の p×<see cref="Zoom"/>＋(<see cref="X"/>,<see cref="Y"/>) に映る。
/// 利用者が動かすまでは、図の全体が入るように合わせ続ける。
/// </summary>
internal sealed class GraphView{
    internal const float Least=0.2f,Most=4f,WheelStep=1.15f;
    internal float Zoom{get;private set;}=1;
    internal float X{get;private set;}
    internal float Y{get;private set;}
    private bool Moved;

    /// <summary>全体が入る表示に戻す。</summary>
    internal void Reset()=>this.Moved=false;

    internal void Fit(float Width,float Height,float ViewWidth,float ViewHeight){
        if(this.Moved||Width<=0||Height<=0){return;}
        this.Zoom=Math.Clamp(Math.Min(ViewWidth/Width,ViewHeight/Height),Least,Most);
        this.X=(ViewWidth-Width*this.Zoom)*0.5f;
        this.Y=(ViewHeight-Height*this.Zoom)*0.5f;
    }

    /// <summary>画面の点 (AtX,AtY) の下にある図の点を動かさずに、ホイールの目盛りの数だけ拡大、縮小する。</summary>
    internal void ZoomAt(float AtX,float AtY,float Notches){
        var Next=Math.Clamp(this.Zoom*MathF.Pow(WheelStep,Notches),Least,Most);
        var Ratio=Next/this.Zoom;
        this.X=AtX-(AtX-this.X)*Ratio;
        this.Y=AtY-(AtY-this.Y)*Ratio;
        this.Zoom=Next;
        this.Moved=true;
    }

    internal void Pan(float ByX,float ByY){
        this.X+=ByX;
        this.Y+=ByY;
        this.Moved=true;
    }
}
