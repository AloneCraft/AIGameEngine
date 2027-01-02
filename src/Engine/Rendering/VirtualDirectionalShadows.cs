using System.Numerics;
namespace AIGameEngine.Rendering;
public enum DirectionalShadowMode{
    /// <name ja="カスケードシャドウマップ" en="Cascaded shadow maps" es="Mapas de sombras en cascada" zh="级联阴影贴图" ko="캐스케이드 섀도 맵"/>
    Cascaded,
    /// <name ja="仮想シャドウマップ" en="Virtual shadow maps" es="Mapas de sombras virtuales" zh="虚拟阴影贴图" ko="버추얼 섀도 맵"/>
    Virtual,
}
/// <summary>
/// 太陽の影の設定。<see cref="PageBudget"/> は仮想シャドウの置き場のページの数（1〜4096、M0132）。計画は <see cref="VirtualShadowMapPlanner"/>。
/// <see cref="CascadeDistanceMeters"/> は段付きの影が届く距離（m）、<see cref="CascadeResolution"/> は 1 段の縦と横の画素の数（512、1024、2048）。
/// </summary>
public readonly record struct DirectionalShadowSettings(DirectionalShadowMode Mode,int PageBudget=1024,bool Compare=false,bool SoftShadows=false,float SourceAngularDiameterDegrees=0.5357f,float MaximumSoftShadowRadiusMeters=2f,float CascadeDistanceMeters=Pipeline.DirectionalShadowCascades.DefaultMaxDistanceMeters,int CascadeResolution=Pipeline.DirectionalShadowCascades.ResolutionPixels){
    public const float MaximumCascadeDistanceMeters=10000f;
    public bool IsValid=>this.Mode is DirectionalShadowMode.Cascaded or DirectionalShadowMode.Virtual&&this.PageBudget is >=1 and <=VirtualShadowMapPlanner.MaximumPhysicalPages
        &&float.IsFinite(this.SourceAngularDiameterDegrees)&&this.SourceAngularDiameterDegrees is >=0f and <=10f
        &&float.IsFinite(this.MaximumSoftShadowRadiusMeters)&&this.MaximumSoftShadowRadiusMeters is >0f and <=16f
        &&this.CascadeDistanceMeters is >=1f and <=MaximumCascadeDistanceMeters&&Pipeline.DirectionalShadowCascades.IsResolution(this.CascadeResolution);
}
/// <summary>影を落とす物の包む箱（描画空間）。<see cref="Id"/> でフレームをまたいで比べる。</summary>
public readonly record struct VirtualShadowBounds(int Id,Vector3 Minimum,Vector3 Maximum,bool Visible,bool CastsShadow,bool Deforming=false,int GeometryId=0,Matrix4x4 Transform=default);
public readonly record struct VirtualShadowPageKey(int Level,int X,int Y);
/// <summary>1 フレームの計画の数: 要求、置いてある、作った、作り直さずに使った、置けなかった、古くした。</summary>
public readonly record struct VirtualShadowStatistics(int Requested,int Resident,int Rendered,int Reused,int Missing,int Invalidated);
