using System.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>描く段が返す、粒 1 つに置く形。光を受け、奥を隠す。形は <c>[EffectDraw(Mesh="Cube")]</c> のように段に書く。</summary>
public struct EffectMesh(Vector3 Position,float Size,Vector3 Color) {
    public Vector3 Position=Position;
    /// <summary>形を囲む箱の、一番長い辺（m）。</summary>
    public float Size=Size;
    /// <summary>反射率。</summary>
    public Vector3 Color=Color;
    /// <summary>自分で出す光（nit）。<see cref="Color"/> を掛ける。</summary>
    public float Glow;
    /// <summary>向き。四元数（x、y、z、w）。</summary>
    public Vector4 Turn=Vector4.UnitW;

    /// <summary>軸のまわりに回した向き。</summary>
    /// <param name="Axis">長さ 1 の軸。</param>
    /// <param name="Angle">ラジアン。</param>
    public static Vector4 Around(Vector3 Axis,float Angle)=>new(Axis*MathF.Sin(Angle*0.5f),MathF.Cos(Angle*0.5f));
}
