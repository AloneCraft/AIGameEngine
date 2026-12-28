using System.Numerics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// <see cref="PrimitiveMesh"/> の色と質感。同じ Entity に付ける。無ければ、つやの無い灰色（この型の既定値と同じ）で描く。
/// 値は描き始めるときに読む。同じ値の材質は 1 つを共有するので、Entity を作り直しても材質は増えない。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,1)]
public struct PrimitiveMaterial() {
    /// <summary>表面の色（リニア RGB、0〜1）。</summary>
    public float ColorR=0.6f;
    public float ColorG=0.6f;
    public float ColorB=0.6f;
    /// <summary>粗さ（0 で鏡のように映り、1 でつやが無い）。</summary>
    public float Roughness=1f;
    /// <summary>金属らしさ（0 は石や樹脂、1 は金属）。</summary>
    public float Metallic=0f;
    /// <summary>表面が光る強さ（リニア RGB、cd/m²）。0 より大きければ、周りも照らす。</summary>
    public float EmissiveR=0f;
    public float EmissiveG=0f;
    public float EmissiveB=0f;
    internal readonly StageMaterialCreateInfo ToStage()=>new(){
        BaseColorFactor=new Vector4(Ratio(this.ColorR,0.6f),Ratio(this.ColorG,0.6f),Ratio(this.ColorB,0.6f),1f),
        RoughnessFactor=Ratio(this.Roughness,1f),
        MetallicFactor=Ratio(this.Metallic,0f),
        EmissiveNits=new Vector3(Luminance(this.EmissiveR),Luminance(this.EmissiveG),Luminance(this.EmissiveB)),
    };
    /// <summary>描画で使える値にそろえた後の、材質を見分ける値。</summary>
    internal static (Vector4 Color,float Roughness,float Metallic,Vector3 Emissive)KeyOf(in StageMaterialCreateInfo Material)=>
        (Material.BaseColorFactor,Material.RoughnessFactor,Material.MetallicFactor,Material.EmissiveNits);
    private static float Ratio(float Value,float Fallback){
        if(!float.IsFinite(Value)){ return Fallback; }
        return Math.Clamp(Value,0f,1f);
    }
    private static float Luminance(float Value){
        if(!float.IsFinite(Value)){ return 0f; }
        return Math.Max(Value,0f);
    }
}
