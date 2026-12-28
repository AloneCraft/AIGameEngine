using System.Numerics;
namespace CSharpGameEngine.Rendering;
/// <summary>
/// 強い光がレンズの中で跳ね返ってできる、ぼけた光の輪。画面の中心をはさんで 8 個並ぶ。
/// </summary>
/// <param name="Intensity">強さ。にじみの強さも掛かる。</param>
/// <param name="Tint">掛ける色。</param>
/// <param name="SizePercent">1 つの光が広がる大きさ（画面の幅に対する％）。</param>
/// <param name="Threshold">赤・緑・青の合計がこの明るさ以上の所だけが光る。</param>
/// <param name="Shape">光の形の画像。無しなら丸。</param>
public readonly record struct LensFlares(float Intensity,Vector3 Tint,float SizePercent,float Threshold,RenderTextureResource?Shape){
    public bool IsValid=>float.IsFinite(this.Threshold)&&this.Intensity>=0f&&this.Intensity<=1e4f&&this.SizePercent>0f&&this.SizePercent<=32f&&LensDirt.IsStrength(this.Tint);
}
/// <summary>レンズの汚れ。画面全体に貼った画像の明るい所で、にじみが強くなる。</summary>
/// <param name="Image">汚れの画像。</param>
/// <param name="Strength">画像に掛ける、色ごとの強さ。</param>
public readonly record struct LensDirt(RenderTextureResource Image,Vector3 Strength){
    public bool IsValid=>IsStrength(this.Strength);
    internal static bool IsStrength(Vector3 Value)=>Vector3.Clamp(Value,Vector3.Zero,new(1e5f))==Value;
}
/// <summary>
/// 完成した絵の色を置き換える表。表は、赤を横、緑を縦、青を枚数にした N×N の絵を、横に N 枚並べた画像（256×16 など）。
/// 重みの残りは、元の色のままにする。
/// </summary>
public readonly record struct ColorTables(RenderTextureResource First,float FirstWeight,RenderTextureResource?Second=null,float SecondWeight=0f){
    public bool IsValid=>IsTable(this.First)&&(this.Second is null||IsTable(this.Second))&&this.FirstWeight>=0f&&this.SecondWeight>=0f&&this.FirstWeight+this.SecondWeight<=1.0001f;
    public static bool IsTable(RenderTextureResource Image)=>Image.Height>=2&&Image.Width==Image.Height*Image.Height;
}
