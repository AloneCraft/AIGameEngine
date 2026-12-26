using System.Numerics;
using CSharpGameEngine.Effects;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>箱の真ん中から <see cref="Level"/>（m）より奥が水の、止まった水。</summary>
[Effect(Capacity=1)]
public struct Tub() {
    public Vector3 Size=new(2f,2f,2f);
    public int Resolution=16;
    public float Level;
    public Vector3 Color=Vector3.One;
    public float Murk=1f;

    [EffectVolume(Size=nameof(Size),Resolution=nameof(Resolution),Cells=4096,Boxes=4)]
    public struct Cell { public float Fill; }
    public static void Fill(ref Cell Cell,in EffectCell Here,in Tub Tub,in EffectFrame Frame)=>Cell.Fill=(Here.Place.Z-Frame.Origin.Z-Tub.Level)/Here.Meters.Z+0.5f;
    [EffectDraw(Color=nameof(Color),Murk=nameof(Murk))]
    public static EffectLiquid Shown(in Cell Cell)=>new(Cell.Fill);
}
