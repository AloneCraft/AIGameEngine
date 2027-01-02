using AIGameEngine.Rendering;
using AIGameEngine.Runtime.Lighting;
using System.Numerics;
using AIGameEngine.Entities;

namespace AIGameEngine.Runtime.Windows;

// コンポーネントには移植可能なアセット作成値、識別情報、導出された診断情報のみを保持する。
// EngineHostは生成ループのコンテキストであり、プロセスおよびネイティブリソースを排他的に所有する。

/// <summary>
/// プロセスのウィンドウに関するアセット作成設定。ランタイムウィンドウはEngineHostが所有する。
/// </summary>
/// <name ja="アプリのウィンドウ" en="App window" es="Ventana de la aplicación" zh="应用窗口" ko="앱 창"/>
[SceneComponentIcon("Assets/Editor/ComponentIcons/AppHost.svg")]
public struct AppHost{
    /// <name ja="題名" en="Title" es="Título" zh="标题" ko="제목"/>
    public string Title;
    /// <name ja="幅" en="Width" es="Ancho" zh="宽度" ko="너비"/>
    public int Width;
    /// <name ja="高さ" en="Height" es="Alto" zh="高度" ko="높이"/>
    public int Height;
    /// <summary>trueなら、ウィンドウがマウスを捕捉して視点入力に使う(ADR-0077)。自動実行(automation)では捕捉しない。</summary>
    /// <summary xml:lang="en">If true, the window captures the mouse for view input (ADR-0077). Not captured in automation.</summary>
    /// <summary xml:lang="es">Si es true, la ventana captura el ratón para la vista (ADR-0077). No captura en ejecución automática.</summary>
    /// <summary xml:lang="zh">为 true 时窗口捕获鼠标用于视角输入（ADR-0077）。自动运行时不捕获。</summary>
    /// <summary xml:lang="ko">true면 창이 마우스를 캡처해 시점 입력에 씁니다(ADR-0077). 자동 실행에서는 캡처하지 않습니다.</summary>
    /// <name ja="マウスを捕捉" en="Capture mouse" es="Capturar ratón" zh="捕获鼠标" ko="마우스 캡처"/>
    public bool CaptureMouse;

    /// <summary>パレットから追加した直後でも開けるウィンドウになるための既定値。</summary>
    public AppHost(){
        this.Title="C# Game Engine";
        this.Width=1280;
        this.Height=720;
    }
}

/// <summary>
/// レベル(= このエンジンではFBXファイル1つ)。LevelLoadがインポートし、その内容から
/// StageRendererを生成して、描画対象のEntityを撒く。
///
/// <para>
/// <b>どの</b>レベルをどのシェーダーでどのカメラから見るかは全部ゲーム側の決定なので、値はすべて
/// <c>MainScene</c>(Scenes/MainScene.json)の<c>[SceneEntity]</c>宣言が入れる。LevelLoadはここに
/// 入っているものを読むだけで、リテラルを1つも持たない。
/// </para>
/// </summary>
/// <name ja="レベル" en="Level" es="Nivel" zh="关卡" ko="레벨"/>
[SceneComponentIcon("Assets/Editor/ComponentIcons/Level.svg")]
public struct Level{
    /// <summary>シェーダーのパス。ゲームのディレクトリ(<see cref="ContentRoot"/>)からの相対。</summary>
    /// <summary xml:lang="en">Path of the shader, relative to the game directory (<see cref="ContentRoot"/>).</summary>
    /// <summary xml:lang="es">Ruta del shader, relativa al directorio del juego (<see cref="ContentRoot"/>).</summary>
    /// <summary xml:lang="zh">着色器路径，相对于游戏目录（<see cref="ContentRoot"/>）。</summary>
    /// <summary xml:lang="ko">셰이더 경로. 게임 디렉터리(<see cref="ContentRoot"/>) 기준 상대 경로.</summary>
    /// <name ja="シェーダーのパス" en="Shader path" es="Ruta del shader" zh="着色器路径" ko="셰이더 경로"/>
    public string ShaderArtifactPath;
}

/// <summary>SkyLightをStageRendererの単純な環境光へ写像した宣言Component。</summary>
/// <name ja="環境光" en="Ambient light" es="Luz ambiental" zh="环境光" ko="환경광"/>
[SceneComponentOrder(SceneComponentCategory.LightingEnvironment,0)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/AmbientLight.svg")]
public struct AmbientLight{
    /// <name ja="色の赤" en="Color R" es="Color R" zh="颜色 R" ko="색 R"/>
    public float ColorR;
    /// <name ja="色の緑" en="Color G" es="Color G" zh="颜色 G" ko="색 G"/>
    public float ColorG;
    /// <name ja="色の青" en="Color B" es="Color B" zh="颜色 B" ko="색 B"/>
    public float ColorB;
    /// <name ja="強さ" en="Intensity" es="Intensidad" zh="强度" ko="강도"/>
    public float Intensity;

    /// <summary>追加した直後から実際に照らす既定値(黒・強度0だと何も起きず不具合に見える)。</summary>
    public AmbientLight(){
        this.ColorR=1f;
        this.ColorG=1f;
        this.ColorB=1f;
        this.Intensity=1f;
    }
}

/// <summary>
/// M0099（ADR-0076）：アクティブな放射状カメラの周囲のワールドを圧縮し、このノードのTransformを通して外側から見るインセット
///（OmniのRadialObserverRig）。ゲーム内で、アクティブカメラが放射状の場合だけ描画する。エディターのカメラプレビューはエディター側が所有する。
/// </summary>
/// <name ja="放射カメラの観察窓" en="Radial observer" es="Observador radial" zh="径向观察器" ko="방사형 관찰자"/>
[SceneComponentOrder(SceneComponentCategory.Camera,1)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/Camera.svg")]
public struct RadialObserver{
    /// <name ja="有効" en="Enabled" es="Activado" zh="启用" ko="사용"/>
    public bool Enabled;
    /// <summary>サーフェス幅に対する割合で表すインセットの左端。</summary>
    /// <summary xml:lang="en">Left edge of the inset as a ratio of the surface width.</summary>
    /// <summary xml:lang="es">Borde izquierdo del recuadro como proporción del ancho de la superficie.</summary>
    /// <summary xml:lang="zh">以表面宽度比例表示的小窗左边缘。</summary>
    /// <summary xml:lang="ko">서피스 너비에 대한 비율로 나타낸 인셋의 왼쪽 끝.</summary>
    /// <name ja="左端の位置" en="Viewport X" es="Ventana X" zh="视口 X" ko="뷰포트 X"/>
    public float ViewportX;
    /// <summary>サーフェス高さに対する割合で表すインセットの上端。</summary>
    /// <summary xml:lang="en">Top edge of the inset as a ratio of the surface height.</summary>
    /// <summary xml:lang="es">Borde superior del recuadro como proporción del alto de la superficie.</summary>
    /// <summary xml:lang="zh">以表面高度比例表示的小窗上边缘。</summary>
    /// <summary xml:lang="ko">서피스 높이에 대한 비율로 나타낸 인셋의 위쪽 끝.</summary>
    /// <name ja="上端の位置" en="Viewport Y" es="Ventana Y" zh="视口 Y" ko="뷰포트 Y"/>
    public float ViewportY;
    /// <name ja="幅" en="Viewport width" es="Ancho de ventana" zh="视口宽度" ko="뷰포트 너비"/>
    public float ViewportWidth;
    /// <name ja="高さ" en="Viewport height" es="Alto de ventana" zh="视口高度" ko="뷰포트 높이"/>
    public float ViewportHeight;
    /// <name ja="垂直視野角" en="Vertical FOV" es="Campo de visión vertical" zh="垂直视野" ko="수직 시야각"/>
    [AIGameEngine.Contracts.Angle(AIGameEngine.Contracts.AngleUnit.Radians)]
    public float FovYRadians;
    /// <name ja="手前の切り取り距離" en="Near clip" es="Plano cercano" zh="近裁剪面" ko="근평면"/>
    public float NearZ;
    /// <summary>圧縮されたワールドの中央に、アクティブカメラの視錐台を描画する。</summary>
    /// <summary xml:lang="en">Draws the active camera's view frustum at the center of the compressed world.</summary>
    /// <summary xml:lang="es">Dibuja el frustum de la cámara activa en el centro del mundo comprimido.</summary>
    /// <summary xml:lang="zh">在压缩世界的中央绘制当前相机的视锥体。</summary>
    /// <summary xml:lang="ko">압축된 월드 중앙에 활성 카메라의 시야 절두체를 그립니다.</summary>
    /// <name ja="中央のカメラを表示" en="Show center camera" es="Mostrar cámara central" zh="显示中心相机" ko="중앙 카메라 표시"/>
    public bool ShowCenterCamera;

    /// <summary>アクティブカメラを表示する、右下のインセット。</summary>
    public RadialObserver(){
        this.Enabled=true;
        this.ViewportX=0.68f;
        this.ViewportY=0.64f;
        this.ViewportWidth=0.3f;
        this.ViewportHeight=0.33f;
        this.FovYRadians=MathF.PI/4f;
        this.NearZ=0.1f;
        this.ShowCenterCamera=true;
    }
}

/// <summary>UEのExponentialHeightFogから取り込む単純な指数高さFog。</summary>
/// <name ja="高さフォグ" en="Height fog" es="Niebla de altura" zh="高度雾" ko="높이 안개"/>
[SceneComponentOrder(SceneComponentCategory.LightingEnvironment,1)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/HeightFog.svg")]
public struct HeightFog{
    /// <name ja="濃さ" en="Density" es="Densidad" zh="密度" ko="밀도"/>
    public float Density;
    /// <name ja="高さの減衰" en="Height falloff" es="Atenuación por altura" zh="高度衰减" ko="높이 감쇠"/>
    public float HeightFalloff;
    /// <name ja="色 R" en="Color R" es="Color R" zh="颜色 R" ko="색 R"/>
    public float ColorR;
    /// <name ja="色 G" en="Color G" es="Color G" zh="颜色 G" ko="색 G"/>
    public float ColorG;
    /// <name ja="色 B" en="Color B" es="Color B" zh="颜色 B" ko="색 B"/>
    public float ColorB;

    /// <summary>追加した直後から視認できる薄い灰青のFog。</summary>
    public HeightFog(){
        this.Density=0.02f;
        this.HeightFalloff=0.2f;
        this.ColorR=0.6f;
        this.ColorG=0.65f;
        this.ColorB=0.7f;
    }
}

/// <summary>実行時の初期一人称カメラ位置と向きを宣言する。</summary>
/// <summary>
/// 音を聞く「耳」。場面の中で 1 つだけ置く。<see cref="AudioSource"/> と、位置を指定した効果音の大きさと左右は、
/// この Entity から見た位置で決まる。
/// </summary>
/// <name ja="音の聞き手" en="Audio listener" es="Oyente de audio" zh="音频监听器" ko="오디오 리스너"/>
[SceneComponentOrder(SceneComponentCategory.Audio,0)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/AudioListener.svg")]
public struct AudioListener{
}

/// <summary>
/// 場面に置いて鳴らす音。<see cref="Playing"/> の間だけ鳴り、値の変更は次のフレームに効く。再生位置は <see cref="Elapsed"/> が持つので、
/// 保存した場面は続きから鳴る。装置で鳴っている音は、この部品から毎フレーム導いた写しである。Entity が消えると音も止まる。
/// Android とブラウザーでは、始まりに 1 回鳴らすだけで、繰り返しと途中の変更はまだ効かない。
/// </summary>
/// <name ja="音源" en="Audio source" es="Fuente de audio" zh="音频源" ko="오디오 소스"/>
[SceneComponentOrder(SceneComponentCategory.Audio,10)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/AudioSource.svg")]
public struct AudioSource{
    /// <summary>鳴らす音の道（<c>Assets/Sounds/Wind.wav</c>）。</summary>
    /// <summary xml:lang="en">Path of the sound to play (<c>Assets/Sounds/Wind.wav</c>).</summary>
    /// <summary xml:lang="es">Ruta del sonido que se reproduce (<c>Assets/Sounds/Wind.wav</c>).</summary>
    /// <summary xml:lang="zh">要播放的声音路径（<c>Assets/Sounds/Wind.wav</c>）。</summary>
    /// <summary xml:lang="ko">재생할 소리의 경로(<c>Assets/Sounds/Wind.wav</c>).</summary>
    /// <name ja="音" en="Sound" es="Sonido" zh="声音" ko="사운드"/>
    public string Sound="";
    /// <name ja="音量" en="Volume" es="Volumen" zh="音量" ko="음량"/>
    public float Volume;
    /// <summary>高さと速さの倍率。1/16 から 4 まで。</summary>
    /// <summary xml:lang="en">Multiplier of pitch and speed. 1/16 to 4.</summary>
    /// <summary xml:lang="es">Multiplicador de tono y velocidad. De 1/16 a 4.</summary>
    /// <summary xml:lang="zh">音高与速度的倍率。1/16 到 4。</summary>
    /// <summary xml:lang="ko">높이와 속도의 배율. 1/16~4.</summary>
    /// <name ja="音の高さ" en="Pitch" es="Tono" zh="音高" ko="피치"/>
    public float Pitch;
    /// <summary>この距離（m）までは音量が下がらない。</summary>
    /// <summary xml:lang="en">Volume does not drop up to this distance (m).</summary>
    /// <summary xml:lang="es">El volumen no baja hasta esta distancia (m).</summary>
    /// <summary xml:lang="zh">此距离（米）以内音量不衰减。</summary>
    /// <summary xml:lang="ko">이 거리(m)까지는 음량이 줄지 않습니다.</summary>
    /// <name ja="下がらない距離" en="Minimum distance" es="Distancia mínima" zh="最小距离" ko="최소 거리"/>
    public float MinimumDistance;
    /// <summary>この距離（m）で聞こえなくなる。</summary>
    /// <summary xml:lang="en">Inaudible at this distance (m).</summary>
    /// <summary xml:lang="es">Deja de oírse a esta distancia (m).</summary>
    /// <summary xml:lang="zh">在此距离（米）处听不到。</summary>
    /// <summary xml:lang="ko">이 거리(m)에서 들리지 않게 됩니다.</summary>
    /// <name ja="聞こえなくなる距離" en="Maximum distance" es="Distancia máxima" zh="最大距离" ko="최대 거리"/>
    public float MaximumDistance;
    /// <name ja="繰り返し" en="Loop" es="Bucle" zh="循环" ko="반복"/>
    public bool Loop;
    /// <summary>true の間だけ鳴る。false にすると止まり、次は始めから鳴る。繰り返さない音は、終わると自分で false になる。</summary>
    /// <summary xml:lang="en">Plays only while true. False stops it; next time starts from the beginning. A non-looping sound sets itself to false when it ends.</summary>
    /// <summary xml:lang="es">Suena solo mientras sea true. Con false se detiene y luego empieza desde el principio. Un sonido sin bucle se pone en false al terminar.</summary>
    /// <summary xml:lang="zh">仅在 true 时播放。设为 false 则停止，下次从头播放。不循环的声音结束后自动变为 false。</summary>
    /// <summary xml:lang="ko">true인 동안만 재생합니다. false로 하면 멈추고 다음에는 처음부터 재생합니다. 반복하지 않는 소리는 끝나면 스스로 false가 됩니다.</summary>
    /// <name ja="再生中" en="Playing" es="Reproduciendo" zh="播放中" ko="재생 중"/>
    public bool Playing;
    /// <summary>音の中の今の位置（秒）。</summary>
    /// <summary xml:lang="en">Current position within the sound (seconds).</summary>
    /// <summary xml:lang="es">Posición actual dentro del sonido (segundos).</summary>
    /// <summary xml:lang="zh">声音中的当前位置（秒）。</summary>
    /// <summary xml:lang="ko">소리 안에서의 현재 위치(초).</summary>
    /// <name ja="再生位置" en="Elapsed time" es="Tiempo transcurrido" zh="播放位置" ko="재생 위치"/>
    public float Elapsed;

    /// <summary>追加した直後から聞こえる音量。0だと無音で不具合に見える。</summary>
    public AudioSource(){
        this.Volume=1f;
        this.Pitch=1f;
        this.Playing=true;
        this.MinimumDistance=1f;
        this.MaximumDistance=100f;
    }
}

/// <summary>
/// ECSのEntityが所有するワールド変換。TransformSyncSystemが毎フレームStageRendererの
/// ワールド行列へ変換して書き込む。
/// </summary>

public struct Renderable:IRuntimeComponent{
    /// <summary>このEntityの変換を書き込む先のStageRendererオブジェクト。</summary>
    public int ObjectIndex;
    public Matrix4x4 MeshLocalTransform;
    /// <summary>Hierarchy を持つ作者 Entity。runtime wrapper 自身の Transform は互換用だけに残す。</summary>
    public Entity SourceEntity;
    public Matrix4x4 LastCameraRelativeWorld;
    public bool HasMeshLocalTransform;
    public bool HasSourceEntity;
    public bool HasLastCameraRelativeWorld;
    public FixedTransformStatus LastTransformStatus;
    public FixedTransformResolveStatus LastWorldResolveStatus;
    /// <summary>オブジェクトに<see cref="MeshVisibility"/>が設定されたことを記録する（M0107）。このコンポーネントがなくなった場合は既定値へ戻す。</summary>
    public bool VisibilityApplied;
    /// <summary>オブジェクトに<see cref="MeshEmissive"/>が設定されたことを記録する（M0109）。このコンポーネントがなくなった場合は発光を1へ戻す。</summary>
    public bool EmissiveApplied;
}

public struct LightShadowRuntime:IRuntimeComponent<LightShadow>{
    public string?InvalidProperty;
}

/// <summary>
/// ランタイム専用の発光メッシュバインディング。見た目を決める発光は引き続きソースマテリアルが担う。
/// この状態はTransformが変わるたびに、カメラ相対の直接光パッチを再構築する。
/// </summary>
public struct EmissiveMeshLighting:IRuntimeComponent{
    public StageMeshCreateInfo Mesh;
    public Vector3 EmissiveNits;
    /// <summary>発光テクスチャの線形輝度の平均。対応テクスチャが完全な黒なら0。</summary>
    public float EmissiveTextureLuminanceScale;
    public Matrix4x4 MeshLocalTransform;
    /// <summary>光る面を持つ描画物の番号。間接光で同じ光を二重に数えないために渡す。</summary>
    internal int ObjectIndex;
    /// <summary>Hierarchy を持つ作者 Entity。発光パッチもこの fixed world を追従する。</summary>
    public Entity SourceEntity;
    public Matrix4x4 LastCameraRelativeWorld;
    public float RangeMeters;
    public bool CastsShadows;
    public int ShadowPriority;
    public float ShadowBiasMeters;
    public bool HasLastCameraRelativeWorld;
    public bool HasSourceEntity;
    public FixedTransformStatus LastTransformStatus;
    public FixedTransformResolveStatus LastWorldResolveStatus;
    /// <summary>分けた光る面の控えと、分けたときの置き方・明るさ。向きと大きさが同じなら、場所だけずらして使う。</summary>
    internal IReadOnlyList<EmissivePatch>?Patches;
    internal Matrix4x4 PatchWorld;
    internal Vector3 PatchNits;
}

/// <summary>AppHostに対応するランタイムマーカー。ウィンドウや入力サーバーは所有しない。</summary>
public struct AppHostRuntime:IRuntimeComponent<AppHost>{
}

/// <summary>観測可能なレベル診断情報。レンダラーとカメラの状態はEngineHostが所有する。</summary>
public struct LevelRuntime:IRuntimeComponent<Level>{
    /// <summary>最後に解決したアクティブカメラ階層の状態。</summary>
    public FixedTransformResolveStatus LastCameraWorldResolveStatus;
    /// <summary>最後に解決したアクティブカメラの固定小数点からfloatへの基底変換状態。</summary>
    public FixedTransformStatus LastCameraTransformStatus;
    /// <summary>有効なカメラ原点とビューを確立できているかどうか。</summary>
    public bool HasLastCameraWorldPose;
    /// <summary>レンダラーが使用できないアクティブカメラのメンバー。ビューは最後に使用できた投影を維持する。該当なしならnull。</summary>
    public string?InvalidCameraProperty;
    public string?ShaderSemanticHash;
    public bool ShaderArtifactLoaded;
    public int ShaderArtifactDiagnosticCount;
    public bool Loaded;
}

/// <summary>DirectionalLightSyncが毎フレーム書き込む先。LevelLoadがレンダラー生成時に埋める。</summary>
public struct DirectionalLightRuntime:IRuntimeComponent<DirectionalLight>{
    public string?InvalidProperty;
    public Vector3 LastWorldForward;
    public bool HasLastWorldForward;
    public FixedTransformStatus LastTransformStatus;
    public FixedTransformResolveStatus LastWorldResolveStatus;
}

/// <summary>PointLightSyncが毎フレーム書き込む先。</summary>
public struct PointLightRuntime:IRuntimeComponent<PointLight>{
    public string?InvalidProperty;
    public Vector3 LastCameraRelativePosition;
    public bool HasLastCameraRelativePosition;
    public FixedTransformStatus LastTransformStatus;
    public FixedTransformResolveStatus LastWorldResolveStatus;
}

/// <summary>SpotLightSyncが毎フレーム書き込む先。</summary>
public struct SpotLightRuntime:IRuntimeComponent<SpotLight>{
    public string?InvalidProperty;
    public Vector3 LastCameraRelativePosition;
    public Vector3 LastWorldForward;
    public bool HasLastCameraRelativePosition;
    public bool HasLastWorldForward;
    public FixedTransformStatus LastTransformStatus;
    public FixedTransformResolveStatus LastWorldResolveStatus;
}

/// <summary>AreaLightSyncが毎フレーム書き込む先。</summary>
public struct RectAreaLightRuntime:IRuntimeComponent<RectAreaLight>{
    public string?InvalidProperty;
    public Vector3 LastCameraRelativePosition;
    public Vector3 LastWorldForward;
    public Vector3 LastWorldUp;
    public bool HasLastCameraRelativePosition;
    public bool HasLastWorldForward;
    public FixedTransformStatus LastTransformStatus;
    public FixedTransformResolveStatus LastWorldResolveStatus;
}
