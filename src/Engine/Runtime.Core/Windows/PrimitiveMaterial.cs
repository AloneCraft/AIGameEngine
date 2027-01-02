using System.Numerics;
using AIGameEngine.Entities;
using AIGameEngine.Rendering;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// <see cref="PrimitiveMesh"/> の色と質感。同じ Entity に付ける。無ければ、つやの無い灰色（この型の既定値と同じ）で描く。
/// 値は描き始めるときに読む。同じ値の材質は 1 つを共有するので、Entity を作り直しても材質は増えない。
/// </summary>
/// <name ja="基本形状の材質" en="Primitive material" es="Material de primitiva" zh="基本体材质" ko="프리미티브 머티리얼"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,1)]
public struct PrimitiveMaterial(){
    /// <summary>表面の色（リニア RGB、0〜1）。</summary>
    /// <summary xml:lang="en">Surface color (linear RGB, 0 to 1).</summary>
    /// <summary xml:lang="es">Color de la superficie (RGB lineal, 0 a 1).</summary>
    /// <summary xml:lang="zh">表面颜色（线性 RGB，0～1）。</summary>
    /// <summary xml:lang="ko">표면 색(선형 RGB, 0~1).</summary>
    /// <name ja="色 R" en="Color R" es="Color R" zh="颜色 R" ko="색 R"/>
    public float ColorR=0.6f;
    /// <name ja="色 G" en="Color G" es="Color G" zh="颜色 G" ko="색 G"/>
    public float ColorG=0.6f;
    /// <name ja="色 B" en="Color B" es="Color B" zh="颜色 B" ko="색 B"/>
    public float ColorB=0.6f;
    /// <summary>粗さ（0 で鏡のように映り、1 でつやが無い）。</summary>
    /// <summary xml:lang="en">Roughness (0 reflects like a mirror, 1 is matte).</summary>
    /// <summary xml:lang="es">Rugosidad (0 refleja como un espejo, 1 es mate).</summary>
    /// <summary xml:lang="zh">粗糙度（0 像镜子一样反射，1 无光泽）。</summary>
    /// <summary xml:lang="ko">거칠기(0이면 거울처럼 비치고 1이면 광택이 없음).</summary>
    /// <name ja="粗さ" en="Roughness" es="Rugosidad" zh="粗糙度" ko="거칠기"/>
    public float Roughness=1f;
    /// <summary>金属らしさ（0 は石や樹脂、1 は金属）。</summary>
    /// <summary xml:lang="en">Metalness (0 is stone or resin, 1 is metal).</summary>
    /// <summary xml:lang="es">Aspecto metálico (0 es piedra o resina, 1 es metal).</summary>
    /// <summary xml:lang="zh">金属感（0 为石头或树脂，1 为金属）。</summary>
    /// <summary xml:lang="ko">금속성(0은 돌이나 수지, 1은 금속).</summary>
    /// <name ja="メタリック" en="Metallic" es="Metálico" zh="金属感" ko="메탈릭"/>
    public float Metallic=0f;
    /// <summary>表面が光る強さ（リニア RGB、cd/m²）。0 より大きければ、周りも照らす。</summary>
    /// <summary xml:lang="en">Strength of surface emission (linear RGB, cd/m²). Above 0, it also lights the surroundings.</summary>
    /// <summary xml:lang="es">Intensidad de emisión de la superficie (RGB lineal, cd/m²). Si es mayor que 0, ilumina el entorno.</summary>
    /// <summary xml:lang="zh">表面发光强度（线性 RGB，cd/m²）。大于 0 时也会照亮周围。</summary>
    /// <summary xml:lang="ko">표면이 빛나는 세기(선형 RGB, cd/m²). 0보다 크면 주위도 비춥니다.</summary>
    /// <name ja="発光 R" en="Emissive R" es="Emisión R" zh="自发光 R" ko="발광 R"/>
    public float EmissiveR=0f;
    /// <name ja="発光 G" en="Emissive G" es="Emisión G" zh="自发光 G" ko="발광 G"/>
    public float EmissiveG=0f;
    /// <name ja="発光 B" en="Emissive B" es="Emisión B" zh="自发光 B" ko="발광 B"/>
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
        if(!float.IsFinite(Value)){return Fallback;}
        return Math.Clamp(Value,0f,1f);
    }
    private static float Luminance(float Value){
        if(!float.IsFinite(Value)){return 0f;}
        return Math.Max(Value,0f);
    }
}
