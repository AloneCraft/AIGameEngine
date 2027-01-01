using System.Numerics;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// 造形の画面の、遠近のないカメラ。押した場所を通る線と、形を描く場所を同じ式で求めるので、押した所と盛る所がずれない。
/// 絵は正方形で、場所は左上を 0、右下を 1 とする。
/// </summary>
internal sealed class DccShapeCamera{
    private const float Away=8f;
    internal float Yaw{get;private set;}
    internal float Pitch{get;private set;}
    /// <summary>絵の端から端までに入る長さ（メートル）。</summary>
    internal float Span{get;private set;}=2.6f;
    internal Vector3 Center{get;set;}

    internal Vector3 Forward=>new(MathF.Sin(this.Yaw)*MathF.Cos(this.Pitch),-MathF.Sin(this.Pitch),MathF.Cos(this.Yaw)*MathF.Cos(this.Pitch));
    private Vector3 Right=>new(MathF.Cos(this.Yaw),0f,-MathF.Sin(this.Yaw));
    private Vector3 Up=>new(MathF.Sin(this.Yaw)*MathF.Sin(this.Pitch),MathF.Cos(this.Pitch),MathF.Cos(this.Yaw)*MathF.Sin(this.Pitch));

    /// <summary>絵の上をなぞった分だけ、形のまわりを回る。真上と真下は越えない。</summary>
    internal void Turn(float AcrossX,float AcrossY){
        this.Yaw+=AcrossX*MathF.PI;
        this.Pitch=Math.Clamp(this.Pitch+AcrossY*MathF.PI,-1.5f,1.5f);
    }

    internal void Zoom(float Times)=>this.Span=Math.Clamp(this.Span*Times,0.4f,20f);

    internal void Reset(){
        this.Yaw=0f;
        this.Pitch=0f;
        this.Span=2.6f;
    }

    internal (Vector3 Origin,Vector3 Direction) Ray(float X,float Y)=>
        (this.Center+this.Right*((X-0.5f)*this.Span)+this.Up*((0.5f-Y)*this.Span)-this.Forward*Away,this.Forward);

    /// <returns>絵の中の場所と、手前からの距離。</returns>
    internal (Vector2 At,float Depth) Project(Vector3 Point){
        var Offset=Point-this.Center;
        return (new(0.5f+Vector3.Dot(Offset,this.Right)/this.Span,0.5f-Vector3.Dot(Offset,this.Up)/this.Span),Vector3.Dot(Offset,this.Forward)+Away);
    }
}
