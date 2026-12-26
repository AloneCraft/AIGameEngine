using System.Numerics;
using CSharpGameEngine.Effects;
using CSharpGameEngine.Recipes;

namespace Samples;

/// <summary>答えが式で分かる絵。左の半分は、時間とともに濃くなる赤。右の半分は、時間とともに弱まる光。</summary>
public sealed class Dials:IPictureRecipe {
    public float Length=1f;
    private float Now;
    public void Start(ref EffectRandom Random)=>this.Now=0f;
    public void Step(float Time,float Step,ref EffectRandom Random)=>this.Now=Time+Step;
    public RecipePixel At(Vector2 Place){
        var Part=this.Now/this.Length;
        if(Place.X<0.5f){ return new(new(0.5f,0f,0f),Part); }
        return new(Vector3.Zero,0f,new Vector3(1f-Part,0f,Place.Y));
    }
}
