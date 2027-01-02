using AIGameEngine.Contracts;
using AIGameEngine.Entities;
namespace AIGameEngine.Runtime.Windows;
/// <summary>Runtime Scene Cameraの投影方式。Editor Camera(編集ビュー)とは独立した概念。</summary>
public enum CameraProjection{
    /// <name ja="透視投影" en="Perspective" es="Perspectiva" zh="透视" ko="원근"/>
    Perspective,
    /// <name ja="正投影" en="Orthographic" es="Ortográfica" zh="正交" ko="직교"/>
    Orthographic,
}
/// <summary>
/// Scene DSLとRuntime ECSで使うCamera Component。
/// 姿勢は自身では持たず、同じNodeの<see cref="Transform"/>から位置・向きを取る(投影パラメータ専用)。
/// </summary>
/// <name ja="カメラ" en="Camera" es="Cámara" zh="摄像机" ko="카메라"/>
[SceneComponentOrder(SceneComponentCategory.Camera,0)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/Camera.svg")]
public struct Camera(){
    /// <name ja="有効" en="Active" es="Activa" zh="启用" ko="활성"/>
    public bool Active=true;
    /// <name ja="投影方式" en="Projection mode" es="Modo de proyección" zh="投影模式" ko="투영 모드"/>
    public CameraProjection Projection=CameraProjection.Perspective;
    /// <name ja="縦の画角" en="Vertical field of view" es="Campo de visión vertical" zh="垂直视野" ko="수직 시야각"/>
    [Angle(AngleUnit.Radians)]
    public float FovYRadians=System.MathF.PI/4f;
    /// <name ja="手前の切り取り距離" en="Near clip plane" es="Plano de recorte cercano" zh="近裁剪平面" ko="근평면"/>
    public float NearZ=0.1f;
    /// <name ja="奥の切り取り距離" en="Far clip plane" es="Plano de recorte lejano" zh="远裁剪平面" ko="원평면"/>
    public float FarZ=300f;
    /// <summary>正投影で画面の縦に入る長さ[m]。横は画面の縦横比を掛ける。0.0001〜10000000 の外は使えず、最後に使えた投影を保つ。</summary>
    /// <summary xml:lang="en">Length [m] fitting vertically on screen in orthographic projection. Width is multiplied by the aspect ratio. Values outside 0.0001 to 10000000 are unusable and the last usable projection is kept.</summary>
    /// <summary xml:lang="es">Longitud [m] que cabe en vertical en proyección ortográfica. El ancho se multiplica por la relación de aspecto. Fuera de 0,0001 a 10000000 no se admite y se mantiene la última proyección válida.</summary>
    /// <summary xml:lang="zh">正交投影中画面纵向容纳的长度[m]。横向乘以画面宽高比。超出 0.0001〜10000000 无法使用，保持上次可用的投影。</summary>
    /// <summary xml:lang="ko">직교 투영에서 화면 세로에 들어가는 길이[m]. 가로는 화면 비율을 곱합니다. 0.0001〜10000000 밖의 값은 쓸 수 없고 마지막으로 쓴 투영을 유지합니다.</summary>
    /// <name ja="正投影の縦の長さ" en="Orthographic height" es="Altura ortográfica" zh="正交高度" ko="직교 높이"/>
    public float OrthographicSize=10f;
    /// <summary>この大きさの画面に描き、色を混ぜずに整数倍で拡大する。0 は使わない（出力の大きさで描く）。</summary>
    /// <summary xml:lang="en">Renders to a screen of this size and enlarges by an integer factor without mixing colors. 0 disables it (renders at output size).</summary>
    /// <summary xml:lang="es">Dibuja en una pantalla de este tamaño y amplía por un factor entero sin mezclar colores. 0 no se usa (dibuja al tamaño de salida).</summary>
    /// <summary xml:lang="zh">按此大小的画面渲染，并不混色地整数倍放大。0 为不使用（按输出大小渲染）。</summary>
    /// <summary xml:lang="ko">이 크기의 화면에 그리고 색을 섞지 않고 정수배로 확대합니다. 0은 사용 안 함(출력 크기로 그림).</summary>
    /// <name ja="描画の画素幅" en="Pixel width" es="Ancho en píxeles" zh="像素宽度" ko="픽셀 너비"/>
    public int PixelWidth=0;
    /// <name ja="描画の画素高さ" en="Pixel height" es="Alto en píxeles" zh="像素高度" ko="픽셀 높이"/>
    public int PixelHeight=0;
    /// <summary>拡大する前に、色を赤・緑・青それぞれこの段階数にする。2 未満は変えない。</summary>
    /// <summary xml:lang="en">Before enlarging, reduces each of red, green and blue to this number of levels. Below 2 changes nothing.</summary>
    /// <summary xml:lang="es">Antes de ampliar, reduce rojo, verde y azul a este número de niveles. Menos de 2 no cambia nada.</summary>
    /// <summary xml:lang="zh">放大前将红、绿、蓝各自限制为此级数。小于 2 则不改变。</summary>
    /// <summary xml:lang="ko">확대 전에 빨강·초록·파랑을 각각 이 단계 수로 줄입니다. 2 미만이면 바꾸지 않습니다.</summary>
    /// <name ja="色の段階数" en="Color levels" es="Niveles de color" zh="颜色级数" ko="색 단계 수"/>
    public int PixelColorLevels=0;
    /// <summary>物理照明をHDRへ写像する露出補正[EV100]。</summary>
    /// <summary xml:lang="en">Exposure compensation [EV100] mapping physical lighting to HDR.</summary>
    /// <summary xml:lang="es">Compensación de exposición [EV100] que mapea la iluminación física a HDR.</summary>
    /// <summary xml:lang="zh">将物理光照映射到 HDR 的曝光补偿[EV100]。</summary>
    /// <summary xml:lang="ko">물리 조명을 HDR로 매핑하는 노출 보정[EV100].</summary>
    /// <name ja="露出補正" en="Exposure" es="Exposición" zh="曝光" ko="노출"/>
    public float ExposureEv100=0f;
    /// <summary>Radialの曲線 log2(1 + r/T) が線形から対数へ移る距離T[m]。</summary>
    /// <summary xml:lang="en">Distance T[m] at which the Radial curve log2(1 + r/T) shifts from linear to logarithmic.</summary>
    /// <summary xml:lang="es">Distancia T[m] en la que la curva Radial log2(1 + r/T) pasa de lineal a logarítmica.</summary>
    /// <summary xml:lang="zh">Radial 曲线 log2(1 + r/T) 从线性过渡到对数的距离 T[m]。</summary>
    /// <summary xml:lang="ko">Radial 곡선 log2(1 + r/T)이 선형에서 로그로 바뀌는 거리 T[m].</summary>
    /// <name ja="放射状の切り替わり距離" en="Radial transition distance" es="Distancia de transición radial" zh="径向过渡距离" ko="방사형 전환 거리"/>
    public float RadialTransitionMeters=1f;
    /// <summary>Web と Android の描画へ渡す長さ。0 は透視を表す。</summary>
    internal readonly float PortableOrthographicSize{
        get{
            if(this.Projection==CameraProjection.Orthographic){return this.OrthographicSize;}
            return 0f;
        }
    }
    internal static bool IsUsableOrthographicSize(float Size)=>
        Size>=AIGameEngine.Rendering.RenderViewSource.MinimumOrthographicSize&&Size<=AIGameEngine.Rendering.RenderViewSource.MaximumOrthographicSize;
}
