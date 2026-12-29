using System.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>描く段が返す、帯の 1 点。同じ物から生まれた粒を、生まれた順につなぎ、光を足す 1 本の帯にする。</summary>
public struct EffectRibbon(Vector3 Position,float Width,Vector3 Color,float Opacity=1f) {
    public Vector3 Position=Position;
    /// <summary>帯の幅（m）。カメラを向くように回る。</summary>
    public float Width=Width;
    /// <summary>輝度（nit）。</summary>
    public Vector3 Color=Color;
    public float Opacity=Opacity;
    /// <summary>何本目の帯か（0～65,535）。1 つの効果から何本も出すときに分ける。</summary>
    public uint Line;
}
