using System.Numerics;

namespace AIGameEngine.Studio;

/// <summary>3D 画面のカメラの種類。</summary>
internal enum ViewKind{Perspective,Top,Bottom,Left,Right,Front,Back}

/// <summary>
/// 奥行きと、画面に入る高さの関係。<paramref name="Height"/> が 0 より大きければ、奥行きによらずその高さ（m）を写す平行投影になる。
/// </summary>
/// <param name="Scale">透視のときの、縦の画角の半分の正接の逆数。</param>
internal readonly record struct ViewLens(float Scale,float Height){
    /// <summary>何も変えていないときの画角（約 53 度）。</summary>
    internal static readonly ViewLens Usual=new(2,0);

    internal static ViewLens OfDegrees(float Degrees)=>new(1/MathF.Tan(Math.Clamp(Degrees,5,170)*MathF.PI/360),0);
    internal bool IsFlat=>this.Height>0;
    internal float FovY=>2*MathF.Atan(1/this.Scale);
    /// <summary>奥行き <paramref name="Depth"/> の場所で、画面の上から下までに入る高さ。</summary>
    internal float SpanAt(float Depth)=>this.IsFlat?this.Height:2*Depth/this.Scale;

    /// <summary>種類ごとの向き。上は、画面の上側が F になる。</summary>
    internal static (float Yaw,float Pitch) AnglesOf(ViewKind Kind){
        switch(Kind){
            case ViewKind.Top:return (0,MathF.PI/2);
            case ViewKind.Bottom:return (0,-MathF.PI/2);
            case ViewKind.Left:return (MathF.PI/2,0);
            case ViewKind.Right:return (-MathF.PI/2,0);
            case ViewKind.Front:return (MathF.PI,0);
            default:return (0,0);
        }
    }
    /// <summary>画面の点から奥へ伸びる線。点は、中心から右と上へ、画面の高さを 1 として測る。</summary>
    internal (Vector3 Origin,Vector3 Direction) Ray(Vector3 Eye,Vector3 Right,Vector3 Up,Vector3 Forward,Vector2 At){
        var Aside=(Right*At.X+Up*At.Y)*this.SpanAt(1);
        return this.IsFlat?(Eye+Aside,Forward):(Eye,Vector3.Normalize(Forward+Aside));
    }
}
