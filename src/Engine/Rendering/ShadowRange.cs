using System.Numerics;
namespace CSharpGameEngine.Rendering;
/// <summary>
/// 影の正射影の範囲に、物を包む箱が入るかを調べる。箱の 8 隅を写す代わりに、中心と半分の幅を写して比べる。
/// 丸めの分だけ範囲を広く取るので、触れる箱を落とさない（余分に残った箱は、描いても画素を作らない）。
/// </summary>
public readonly struct ShadowRange {
    /// <summary>計算の途中に出る値の大きさに対する、丸めの余裕（float の丸めの約 16 倍）。</summary>
    private const float Rounding=1e-6f;
    private readonly Matrix4x4 Projection;
    private readonly Vector3 AlongX;
    private readonly Vector3 AlongY;
    private readonly Vector3 AlongZ;
    /// <param name="Projection">描画空間から範囲へ写す正射影の行列（行ベクトル）。</param>
    public ShadowRange(in Matrix4x4 Projection){
        this.Projection=Projection;
        this.AlongX=Vector3.Abs(new(Projection.M11,Projection.M12,Projection.M13));
        this.AlongY=Vector3.Abs(new(Projection.M21,Projection.M22,Projection.M23));
        this.AlongZ=Vector3.Abs(new(Projection.M31,Projection.M32,Projection.M33));
    }
    /// <summary>箱が範囲（x と y は -1～1、深度は 0～1）に触れるか。箱に数でない値があれば true。</summary>
    public bool Intersects(Vector3 Minimum,Vector3 Maximum){
        var Middle=(Minimum+Maximum)*0.5f;
        var Center=Vector3.Transform(Middle,this.Projection);
        var Half=Vector3.Abs(Maximum-Minimum)*0.5f;
        var Reach=Vector3.Abs(Middle)+Half;
        var Extent=this.AlongX*Half.X+this.AlongY*Half.Y+this.AlongZ*Half.Z;
        Extent+=(Vector3.Abs(this.Projection.Translation)+this.AlongX*Reach.X+this.AlongY*Reach.Y+this.AlongZ*Reach.Z+Vector3.One)*Rounding;
        var High=Center+Extent;
        var Low=Center-Extent;
        return !(High.X<-1f||Low.X>1f||High.Y<-1f||Low.Y>1f||High.Z<0f||Low.Z>1f);
    }
}
