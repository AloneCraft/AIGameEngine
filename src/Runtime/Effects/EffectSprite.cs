using System.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>描く段が返す、カメラを向く板 1 枚。明るさは線形の輝度（nit）で書く。深度と色の符号化は、描画の側が行う。</summary>
/// <param name="Color">光を足す粒では輝度、煙では反射率。</param>
public struct EffectSprite(Vector3 Position,float Size,Vector3 Color,float Opacity=1f) {
    public Vector3 Position=Position;
    /// <summary>さし渡し（m）。</summary>
    public float Size=Size;
    public Vector3 Color=Color;
    public float Opacity=Opacity;
    /// <summary>板を伸ばす向きと長さ（m）。火花や雨の筋に使う。</summary>
    public Vector3 Stretch;
    /// <summary>板の回り（ラジアン）。</summary>
    public float Angle;
}
