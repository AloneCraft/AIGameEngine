using System.Numerics;
using CSharpGameEngine.Effects;
using CSharpGameEngine.Recipes;
using CSharpGameEngine.Runtime.Windows;

namespace Samples;

/// <summary>何も作らない形。</summary>
public sealed class Nothing:IShapeRecipe {
    public void Make(ProceduralShape Shape,ref EffectRandom Random){ }
}
/// <summary>決めた時刻に、点がなくなる動き。</summary>
public sealed class Vanish:IMotionRecipe {
    public float Until=0.5f;
    public void Start(ProceduralShape Shape,ref EffectRandom Random)=>Shape.Box(Vector3.Zero,Vector3.One);
    public void Step(Span<Vector3>Points,float Time,float Step,ref EffectRandom Random){
        if(Time>=this.Until){ Points[3]=new(float.NaN,0f,0f); }
    }
}
/// <summary>動く物。まっすぐ動く間は、少ないコマで足りる。</summary>
public sealed class Slide:IMotionRecipe {
    public float Turn=1f;
    public void Start(ProceduralShape Shape,ref EffectRandom Random)=>Shape.Box(Vector3.Zero,Vector3.One);
    public void Step(Span<Vector3>Points,float Time,float Step,ref EffectRandom Random){
        var Way=Vector3.UnitX;
        if(Time>=this.Turn){ Way=Vector3.UnitY; }
        foreach(ref var Point in Points){ Point+=Way*Step; }
    }
}
