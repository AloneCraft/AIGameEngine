using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>Runtime Scene Cameraの投影方式。Editor Camera(編集ビュー)とは独立した概念。</summary>
public enum CameraProjection {
    Perspective,
    Orthographic,
}
/// <summary>
/// Scene DSLとRuntime ECSで使うCamera Component。
/// 姿勢は自身では持たず、同じNodeの<see cref="Transform"/>から位置・向きを取る(投影パラメータ専用)。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Camera,0)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/Camera.svg")]
public struct Camera() {
    public bool Active=true;
    public CameraProjection Projection=CameraProjection.Perspective;
    [Angle(AngleUnit.Radians)]
    public float FovYRadians=System.MathF.PI/4f;
    public float NearZ=0.1f;
    public float FarZ=300f;
    /// <summary>正投影で画面の縦に入る長さ[m]。横は画面の縦横比を掛ける。0.0001〜10000000 の外は使えず、最後に使えた投影を保つ。</summary>
    public float OrthographicSize=10f;
    /// <summary>この大きさの画面に描き、色を混ぜずに整数倍で拡大する。0 は使わない（出力の大きさで描く）。</summary>
    public int PixelWidth=0;
    public int PixelHeight=0;
    /// <summary>拡大する前に、色を赤・緑・青それぞれこの段階数にする。2 未満は変えない。</summary>
    public int PixelColorLevels=0;
    /// <summary>物理照明をHDRへ写像する露出補正[EV100]。</summary>
    public float ExposureEv100=0f;
    /// <summary>Radialの曲線 log2(1 + r/T) が線形から対数へ移る距離T[m]。</summary>
    public float RadialTransitionMeters=1f;
    /// <summary>Web と Android の描画へ渡す長さ。0 は透視を表す。</summary>
    internal readonly float PortableOrthographicSize{
        get{
            if(this.Projection==CameraProjection.Orthographic){ return this.OrthographicSize; }
            return 0f;
        }
    }
    internal static bool IsUsableOrthographicSize(float Size)=>
        Size>=CSharpGameEngine.Rendering.RenderViewSource.MinimumOrthographicSize&&Size<=CSharpGameEngine.Rendering.RenderViewSource.MaximumOrthographicSize;
}
