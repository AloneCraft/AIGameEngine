using System.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>立体の格子の、目 1 つの場所。R・U・F は世界の軸の向きに数える番号である。</summary>
public struct EffectCell {
    public int R;
    public int U;
    public int F;
    /// <summary>箱の目の数。</summary>
    public int CountR;
    public int CountU;
    public int CountF;
    /// <summary>くり返す段の、何度目か。0 から数える。</summary>
    public int Turn;
    /// <summary>目の中心。粒の場所と同じ測り方をする。</summary>
    public Vector3 Place;
    /// <summary>前の刻みの値を読むときの、この目の中心。置いた物が動いても、煙は世界に残る。</summary>
    public Vector3 Past;
    /// <summary>目 1 つの大きさ（m）。</summary>
    public Vector3 Meters;
}

/// <summary>格子の段が返す、描く煙の目 1 つ。</summary>
public struct EffectFog(float Density,float Heat=0f,float Light=1f) {
    /// <summary>1 m 進む間に、光をさえぎる濃さ。</summary>
    public float Density=Density;
    /// <summary>炎の熱さ（0～1）。暗い赤から明るい黄へ光る。</summary>
    public float Heat=Heat;
    /// <summary>太陽の光が、途中の煙に消されずに届く割合（0～1）。</summary>
    public float Light=Light;
}

/// <summary>格子の段が返す、描く水の目 1 つ。<see cref="Fill"/> が半分になる所に、水面を描く。</summary>
public struct EffectLiquid(float Fill) {
    /// <summary>水の量。すき間なく入っていれば 1。</summary>
    public float Fill=Fill;
}
