using AIGameEngine.Rendering;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
namespace AIGameEngine.Runtime.Lighting;
/// <summary>
/// ディレクショナルシャドウのバックエンド方針。各ライトが要求する影は引き続きLightShadowが所有する。
/// <see cref="CascadeDistanceMeters"/> と <see cref="CascadeResolution"/> は段付きの影（Cascaded）の設定で、Windows の描画で使う。
/// </summary>
/// <name ja="平行光の影の描画" en="Directional shadow rendering" es="Renderizado de sombras direccionales" zh="平行光阴影渲染" ko="직사광 그림자 렌더링"/>
[SceneComponentOrder(SceneComponentCategory.LightingEnvironment,70)]
public struct DirectionalShadowRendering(){
    /// <name ja="影の方式" en="Shadow mode" es="Modo de sombra" zh="阴影模式" ko="그림자 모드"/>
    public AIGameEngine.Rendering.DirectionalShadowMode Mode=AIGameEngine.Rendering.DirectionalShadowMode.Cascaded;
    /// <name ja="ページ数の上限" en="Page budget" es="Presupuesto de páginas" zh="页面预算" ko="페이지 예산"/>
    public int PageBudget=1024;
    /// <name ja="方式を比較" en="Compare" es="Comparar" zh="对比显示" ko="비교"/>
    public bool Compare=false;
    /// <name ja="柔らかい影" en="Soft shadows" es="Sombras suaves" zh="软阴影" ko="부드러운 그림자"/>
    public bool SoftShadows=false;
    /// <name ja="光源の見かけの角度" en="Source angle" es="Ángulo de la fuente" zh="光源角度" ko="광원 각도"/>
    public float SourceAngularDiameterDegrees=0.5357f;
    /// <name ja="柔らかい影の最大半径" en="Max soft shadow radius" es="Radio máximo de sombra suave" zh="软阴影最大半径" ko="부드러운 그림자 최대 반경"/>
    public float MaximumSoftShadowRadiusMeters=2f;
    /// <summary>段付きの影が届く距離（m）。1〜10,000。遠くまで延ばすと、同じ細かさでは近くの影が粗くなる。</summary>
    /// <name ja="段付きの影の距離" en="Cascade distance" es="Distancia de cascadas" zh="级联阴影距离" ko="캐스케이드 거리"/>
    public float CascadeDistanceMeters=200f;
    /// <summary>段付きの影の 1 段の縦と横の画素の数。512、1024、2048 のどれか。上げると影の縁が細かくなり、GPU の時間とメモリが増える。</summary>
    /// <name ja="段付きの影の解像度" en="Cascade resolution" es="Resolución de cascadas" zh="级联阴影分辨率" ko="캐스케이드 해상도"/>
    public int CascadeResolution=512;
}
/// <summary>
/// 物理ベースの空大気（ADR-0069）。単位と既定値はUnreal EngineのSkyAtmosphereコンポーネントに合わせる
///（キロメートル、1キロメートルあたりの係数、地球プリセット）ため、インポート値の変換は不要。
/// 最も明るいディレクショナルライトを太陽として扱う。その照度が大気圏上端の値となり、レンダラーは大気の透過率を掛けて減衰させる。
/// </summary>
/// <name ja="空の大気" en="Sky atmosphere" es="Atmósfera del cielo" zh="天空大气" ko="스카이 애트머스피어"/>
[SceneComponentOrder(SceneComponentCategory.LightingEnvironment,60)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/SkyAtmosphere.svg")]
public struct SkyAtmosphere(){
    /// <name ja="地表の半径" en="Ground radius" es="Radio del suelo" zh="地面半径" ko="지면 반경"/>
    public float BottomRadiusKm=6360f;
    /// <name ja="大気の厚み" en="Atmosphere height" es="Altura de la atmósfera" zh="大气高度" ko="대기 높이"/>
    public float AtmosphereHeightKm=60f;
    /// <name ja="地面の反射率（赤）" en="Ground albedo R" es="Albedo del suelo R" zh="地面反照率 R" ko="지면 알베도 R"/>
    public float GroundAlbedoR=0.401978f;
    /// <name ja="地面の反射率（緑）" en="Ground albedo G" es="Albedo del suelo G" zh="地面反照率 G" ko="지면 알베도 G"/>
    public float GroundAlbedoG=0.401978f;
    /// <name ja="地面の反射率（青）" en="Ground albedo B" es="Albedo del suelo B" zh="地面反照率 B" ko="지면 알베도 B"/>
    public float GroundAlbedoB=0.401978f;
    /// <name ja="レイリー散乱（赤）" en="Rayleigh scattering R" es="Dispersión Rayleigh R" zh="瑞利散射 R" ko="레일리 산란 R"/>
    public float RayleighScatteringR=0.175287f;
    /// <name ja="レイリー散乱（緑）" en="Rayleigh scattering G" es="Dispersión Rayleigh G" zh="瑞利散射 G" ko="레일리 산란 G"/>
    public float RayleighScatteringG=0.409607f;
    /// <name ja="レイリー散乱（青）" en="Rayleigh scattering B" es="Dispersión Rayleigh B" zh="瑞利散射 B" ko="레일리 산란 B"/>
    public float RayleighScatteringB=1f;
    /// <name ja="レイリー散乱の倍率" en="Rayleigh scattering scale" es="Escala de dispersión Rayleigh" zh="瑞利散射比例" ko="레일리 산란 스케일"/>
    public float RayleighScatteringScale=0.0331f;
    /// <name ja="レイリー散乱の高さ分布" en="Rayleigh exponential distribution" es="Distribución exponencial Rayleigh" zh="瑞利指数分布" ko="레일리 지수 분포"/>
    public float RayleighExponentialDistributionKm=8f;
    /// <name ja="ミー散乱（赤）" en="Mie scattering R" es="Dispersión Mie R" zh="米氏散射 R" ko="미 산란 R"/>
    public float MieScatteringR=1f;
    /// <name ja="ミー散乱（緑）" en="Mie scattering G" es="Dispersión Mie G" zh="米氏散射 G" ko="미 산란 G"/>
    public float MieScatteringG=1f;
    /// <name ja="ミー散乱（青）" en="Mie scattering B" es="Dispersión Mie B" zh="米氏散射 B" ko="미 산란 B"/>
    public float MieScatteringB=1f;
    /// <name ja="ミー散乱の倍率" en="Mie scattering scale" es="Escala de dispersión Mie" zh="米氏散射比例" ko="미 산란 스케일"/>
    public float MieScatteringScale=0.003996f;
    /// <name ja="ミー吸収（赤）" en="Mie absorption R" es="Absorción Mie R" zh="米氏吸收 R" ko="미 흡수 R"/>
    public float MieAbsorptionR=1f;
    /// <name ja="ミー吸収（緑）" en="Mie absorption G" es="Absorción Mie G" zh="米氏吸收 G" ko="미 흡수 G"/>
    public float MieAbsorptionG=1f;
    /// <name ja="ミー吸収（青）" en="Mie absorption B" es="Absorción Mie B" zh="米氏吸收 B" ko="미 흡수 B"/>
    public float MieAbsorptionB=1f;
    /// <name ja="ミー吸収の倍率" en="Mie absorption scale" es="Escala de absorción Mie" zh="米氏吸收比例" ko="미 흡수 스케일"/>
    public float MieAbsorptionScale=0.000444f;
    /// <name ja="ミー散乱の偏り" en="Mie anisotropy" es="Anisotropía Mie" zh="米氏各向异性" ko="미 비등방성"/>
    public float MieAnisotropy=0.8f;
    /// <name ja="ミー散乱の高さ分布" en="Mie exponential distribution" es="Distribución exponencial Mie" zh="米氏指数分布" ko="미 지수 분포"/>
    public float MieExponentialDistributionKm=1.2f;
    /// <name ja="その他の吸収（赤）" en="Other absorption R" es="Otra absorción R" zh="其他吸收 R" ko="기타 흡수 R"/>
    public float OtherAbsorptionR=0.345561f;
    /// <name ja="その他の吸収（緑）" en="Other absorption G" es="Otra absorción G" zh="其他吸收 G" ko="기타 흡수 G"/>
    public float OtherAbsorptionG=1f;
    /// <name ja="その他の吸収（青）" en="Other absorption B" es="Otra absorción B" zh="其他吸收 B" ko="기타 흡수 B"/>
    public float OtherAbsorptionB=0.045189f;
    /// <name ja="その他の吸収の倍率" en="Other absorption scale" es="Escala de otra absorción" zh="其他吸收比例" ko="기타 흡수 스케일"/>
    public float OtherAbsorptionScale=0.001881f;
    /// <name ja="吸収が最大の高度" en="Absorption tip altitude" es="Altitud máxima de absorción" zh="吸收峰值高度" ko="흡수 정점 고도"/>
    public float OtherTentTipAltitudeKm=25f;
    /// <name ja="吸収の層の幅" en="Absorption layer width" es="Anchura de la capa de absorción" zh="吸收层宽度" ko="흡수층 폭"/>
    public float OtherTentWidthKm=30f;
    /// <name ja="多重散乱の倍率" en="Multi-scattering" es="Dispersión múltiple" zh="多重散射" ko="다중 산란"/>
    public float MultiScatteringFactor=1f;
    /// <summary>空気遠近：遠くの物が、間の空気でかすむ強さ。距離に掛ける倍率で、Unreal の既定（Aerial Perspective View Distance Scale）は 1。0 なら無し。</summary>
    /// <summary xml:lang="en">Aerial perspective: how strongly the air makes distant objects hazy. Distance multiplier; Unreal's default (Aerial Perspective View Distance Scale) is 1. 0 disables.</summary>
    /// <summary xml:lang="es">Perspectiva aérea: cuánto difumina el aire los objetos lejanos. Multiplicador de la distancia; el valor de Unreal (Aerial Perspective View Distance Scale) es 1. 0 la desactiva.</summary>
    /// <summary xml:lang="zh">空气透视：远处物体因空气而朦胧的强度。距离倍率，Unreal 默认（Aerial Perspective View Distance Scale）为 1。0 为关闭。</summary>
    /// <summary xml:lang="ko">대기 원근: 먼 물체가 공기에 흐려지는 세기. 거리에 곱하는 배율이며 Unreal 기본값(Aerial Perspective View Distance Scale)은 1. 0이면 없음.</summary>
    /// <name ja="空気遠近の強さ" en="Aerial perspective distance scale" es="Escala de distancia de perspectiva aérea" zh="空气透视距离缩放" ko="대기 원근 거리 스케일"/>
    public float AerialPerspectiveDistanceScale=0f;
    /// <summary>空気遠近が始まる距離（km）。</summary>
    /// <summary xml:lang="en">Distance at which aerial perspective starts (km).</summary>
    /// <summary xml:lang="es">Distancia a la que empieza la perspectiva aérea (km).</summary>
    /// <summary xml:lang="zh">空气透视开始的距离（km）。</summary>
    /// <summary xml:lang="ko">대기 원근이 시작되는 거리(km).</summary>
    /// <name ja="空気遠近の開始距離" en="Aerial perspective start" es="Inicio de perspectiva aérea" zh="空气透视起始距离" ko="대기 원근 시작 거리"/>
    public float AerialPerspectiveStartKm=0.1f;
    /// <summary>太陽円盤の全角直径（度数。UnrealのDirectionalLight Source Angle）。</summary>
    /// <summary xml:lang="en">Full angular diameter of the sun disk (degrees; Unreal DirectionalLight Source Angle).</summary>
    /// <summary xml:lang="es">Diámetro angular completo del disco solar (grados; Source Angle de DirectionalLight en Unreal).</summary>
    /// <summary xml:lang="zh">日盘的全角直径（度；Unreal DirectionalLight 的 Source Angle）。</summary>
    /// <summary xml:lang="ko">태양 원반의 전체 각지름(도. Unreal DirectionalLight의 Source Angle).</summary>
    /// <name ja="太陽の見かけの角度" en="Sun disk angle" es="Ángulo del disco solar" zh="日盘角度" ko="태양 원반 각도"/>
    [Angle(AngleUnit.Degrees)]
    public float SunDiskAngleDegrees=0.5357f;
}
/// <summary><see cref="SkyAtmosphere"/>から取り込んだスカイライト。<see cref="Intensity"/>を取り込んだ空の放射輝度に掛ける。</summary>
/// <name ja="スカイライト" en="Sky light" es="Luz cenital" zh="天空光照" ko="스카이 라이트"/>
[SceneComponentOrder(SceneComponentCategory.LightingEnvironment,61)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/SkyLight.svg")]
public struct SkyLight(){
    /// <name ja="強さ" en="Intensity" es="Intensidad" zh="强度" ko="강도"/>
    public float Intensity=1f;
    /// <name ja="下半球の色（赤）" en="Lower hemisphere R" es="Hemisferio inferior R" zh="下半球颜色 R" ko="하반구 색 R"/>
    public float LowerHemisphereR=0f;
    /// <name ja="下半球の色（緑）" en="Lower hemisphere G" es="Hemisferio inferior G" zh="下半球颜色 G" ko="하반구 색 G"/>
    public float LowerHemisphereG=0f;
    /// <name ja="下半球の色（青）" en="Lower hemisphere B" es="Hemisferio inferior B" zh="下半球颜色 B" ko="하반구 색 B"/>
    public float LowerHemisphereB=0f;
    /// <summary>カメラからこの距離（メートル）より遠い物の色も、空の光に入れる。絵を貼った空の球で場面を照らすときに使う。0 なら大気だけ。</summary>
    /// <summary xml:lang="en">Colors of objects farther than this distance (meters) from the camera are also included in the sky light. Use when lighting a scene with a textured sky sphere. 0 means atmosphere only.</summary>
    /// <summary xml:lang="es">Los colores de objetos a más de esta distancia (metros) de la cámara también entran en la luz del cielo. Para iluminar con una esfera de cielo texturizada. 0 = solo la atmósfera.</summary>
    /// <summary xml:lang="zh">距摄像机超过此距离（米）的物体颜色也纳入天空光。用于以贴图天空球照亮场景。0 表示仅大气。</summary>
    /// <summary xml:lang="ko">카메라에서 이 거리(m)보다 먼 물체의 색도 하늘빛에 넣습니다. 그림을 입힌 하늘 구체로 장면을 비출 때 씁니다. 0이면 대기만.</summary>
    /// <name ja="取り込みの距離" en="Sky distance threshold" es="Umbral de distancia del cielo" zh="天空距离阈值" ko="하늘 거리 임계값"/>
    public float CaptureDistanceMeters=0f;
}
/// <summary>露出モデル。Legacyではレンダラー本来の2^-EV100スケールを維持する。</summary>
public enum ExposureMethod{
    /// <name ja="従来方式" en="Legacy" es="Heredado" zh="旧版" ko="레거시"/>
    Legacy,
    /// <summary><see cref="PostProcessVolume.MinEv100"/>で固定する、物理カメラの露出。</summary>
    /// <name ja="手動" en="Manual" es="Manual" zh="手动" ko="수동"/>
    Manual,
    /// <summary><see cref="PostProcessVolume.MinEv100"/>から<see cref="PostProcessVolume.MaxEv100"/>の間を測光する、Unrealのヒストグラム自動露出。</summary>
    /// <name ja="自動露出ヒストグラム" en="Auto exposure histogram" es="Histograma de exposición automática" zh="自动曝光直方图" ko="자동 노출 히스토그램"/>
    AutoHistogram,
}
/// <summary>出力変換。Legacyでは従来の線形ACES近似を維持する。</summary>
public enum ToneMapperKind{
    /// <name ja="従来方式" en="Legacy" es="Heredado" zh="旧版" ko="레거시"/>
    Legacy,
    /// <summary>Unreal Engineのフィルム調カーブと、それに続くsRGB伝達関数。</summary>
    /// <name ja="Unrealフィルミック" en="Unreal filmic" es="Fílmico de Unreal" zh="Unreal胶片色调" ko="언리얼 필믹"/>
    UnrealFilmic,
}
/// <summary>Unrealのグローバルイルミネーション方式（ADR-0078/M0111）。</summary>
public enum GlobalIlluminationMethod{
    /// <summary>Lumenを使わない方式。M0111以前と同様、プローブボリューム（<see cref="GlobalIlluminationVolume"/>）とスカイライトでシーンを照らす。</summary>
    /// <name ja="なし" en="None" es="Ninguno" zh="无" ko="없음"/>
    None,
    /// <summary>Lumen風の動的GI（サーフェスキャッシュ、放射輝度キャッシュ、スクリーンプローブ）。アダプターのスケーラビリティが許す環境で使用する。</summary>
    /// <name ja="Lumen" en="Lumen" es="Lumen" zh="Lumen" ko="Lumen"/>
    Lumen,
}
/// <summary>Unrealの反射方式（ADR-0078/M0111）。</summary>
public enum ReflectionMethod{
    /// <summary>Lumen反射を使わない。M0111以前と同様、スカイライトの鏡面反射を使う。</summary>
    /// <name ja="なし" en="None" es="Ninguno" zh="无" ko="없음"/>
    None,
    /// <summary>Lumen風の反射（スクリーントレース後、距離場とサーフェスキャッシュを使用）。スケーラビリティが許す環境で有効にする。</summary>
    /// <name ja="Lumen" en="Lumen" es="Lumen" zh="Lumen" ko="Lumen"/>
    Lumen,
}
/// <summary>輪郭のぎざぎざを減らす方法。</summary>
public enum AntiAliasingMethod{
    /// <name ja="なし" en="None" es="Ninguno" zh="无" ko="없음"/>
    None,
    /// <summary>完成した絵の輪郭を探して、画素の間をならす（FXAA）。画面 UI の前に掛ける。Windows だけで動く。</summary>
    /// <name ja="FXAA" en="FXAA" es="FXAA" zh="FXAA" ko="FXAA"/>
    Fxaa,
    /// <summary>
    /// 描く場所を 1 画素の中で毎コマずらし、続くコマを重ねる（TAA）。1 画素より細い線の途切れと、ちらつきも減らす。Windows だけで動く。
    /// </summary>
    /// <name ja="テンポラル（TAA）" en="Temporal (TAA)" es="Temporal (TAA)" zh="时间性抗锯齿（TAA）" ko="템포럴(TAA)"/>
    Temporal,
}
/// <summary>光のにじみの作り方。</summary>
public enum BloomMethod{
    /// <summary>明るさ 1 を超えた分だけを、<see cref="PostProcessVolume.BloomSpread"/> の広さににじませる。</summary>
    /// <name ja="広がり" en="Spread" es="Difusión" zh="扩散" ko="확산"/>
    Spread,
    /// <summary>幅の違う 6 枚のぼけを重ねる（Unreal の Standard と同じ計算）。Windows だけで動く。</summary>
    /// <name ja="重ね合わせ" en="Layers" es="Capas" zh="多层叠加" ko="레이어 중첩"/>
    Layers,
    /// <summary>1 点の光を、画像（<see cref="PostProcessVolume.BloomKernel"/>）の形に広げる（Unreal の Convolution と同じ計算）。重い。Windows だけで動く。</summary>
    /// <name ja="コンボリューション" en="Convolution" es="Convolución" zh="卷积" ko="컨볼루션"/>
    Convolution,
}
/// <summary>
/// シーン全体に適用する、ボリューム範囲を持たないポストプロセス設定。露出、トーンマッピング、ブルーム、およびUnrealの既定値を使うLumen設定
///（ADR-0078/M0111）を含む。Unreal 5.8の4つのテンプレートでも変更せずに使われている（tools/UnrealExport/probe_lumen.py）。
/// 距離の単位はメートル（Unrealのセンチメートルを100で割った値）。Lumenの使用には、シーン内の<see cref="GlobalDistanceField"/>と、
/// スケーラビリティがHighまたはEpicのアダプターが必要（GPUでは既定値。WARPではプローブボリュームを維持する）。
/// </summary>
/// <name ja="ポストプロセスボリューム" en="Post process volume" es="Volumen de posprocesamiento" zh="后期处理体积" ko="포스트 프로세스 볼륨"/>
[SceneComponentOrder(SceneComponentCategory.LightingEnvironment,62)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/PostProcessVolume.svg")]
public struct PostProcessVolume(){
    /// <name ja="露出の方式" en="Metering mode" es="Modo de medición" zh="测光模式" ko="측광 모드"/>
    public ExposureMethod ExposureMethod=ExposureMethod.Manual;
    /// <name ja="露出の下限 EV100" en="Min EV100" es="EV100 mínimo" zh="最小 EV100" ko="최소 EV100"/>
    public float MinEv100=0f;
    /// <name ja="露出の上限 EV100" en="Max EV100" es="EV100 máximo" zh="最大 EV100" ko="최대 EV100"/>
    public float MaxEv100=0f;
    /// <summary>明るいシーンへ向かうヒストグラム適応速度（毎秒、Unrealの既定値は3）。</summary>
    /// <summary xml:lang="en">Histogram adaptation speed toward bright scenes (per second; Unreal default 3).</summary>
    /// <summary xml:lang="es">Velocidad de adaptación del histograma hacia escenas claras (por segundo; valor de Unreal 3).</summary>
    /// <summary xml:lang="zh">向明亮场景适应的直方图速度（每秒，Unreal 默认 3）。</summary>
    /// <summary xml:lang="ko">밝은 장면으로 향하는 히스토그램 적응 속도(초당, Unreal 기본값 3).</summary>
    /// <name ja="明順応の速さ" en="Speed up" es="Velocidad de subida" zh="变亮适应速度" ko="밝아짐 속도"/>
    public float AutoExposureSpeedUp=3f;
    /// <summary>暗いシーンへ向かうヒストグラム適応速度（毎秒、Unrealの既定値は1）。</summary>
    /// <summary xml:lang="en">Histogram adaptation speed toward dark scenes (per second; Unreal default 1).</summary>
    /// <summary xml:lang="es">Velocidad de adaptación del histograma hacia escenas oscuras (por segundo; valor de Unreal 1).</summary>
    /// <summary xml:lang="zh">向暗场景适应的直方图速度（每秒，Unreal 默认 1）。</summary>
    /// <summary xml:lang="ko">어두운 장면으로 향하는 히스토그램 적응 속도(초당, Unreal 기본값 1).</summary>
    /// <name ja="暗順応の速さ" en="Speed down" es="Velocidad de bajada" zh="变暗适应速度" ko="어두워짐 속도"/>
    public float AutoExposureSpeedDown=1f;
    /// <summary>自動露出が、測った平均の輝度を合わせる明るさ。大きいほど明るく写る。既定は K=12.5 の露出計。Unreal は 0.18。</summary>
    /// <summary xml:lang="en">Brightness to which auto exposure maps the measured average luminance. Larger is brighter. Default is a K=12.5 meter. Unreal uses 0.18.</summary>
    /// <summary xml:lang="es">Brillo al que la exposición automática ajusta la luminancia media medida. Mayor = más claro. Por defecto, un fotómetro K=12,5. Unreal usa 0,18.</summary>
    /// <summary xml:lang="zh">自动曝光将测得的平均亮度对齐到的明亮度。越大越亮。默认为 K=12.5 的测光表。Unreal 为 0.18。</summary>
    /// <summary xml:lang="ko">자동 노출이 측정한 평균 휘도를 맞추는 밝기. 클수록 밝게 찍힙니다. 기본값은 K=12.5 노출계. Unreal은 0.18.</summary>
    /// <name ja="自動露出の目標の明るさ" en="Middle grey" es="Gris medio" zh="中灰值" ko="중간 회색"/>
    public float AutoExposureMiddleGrey=ExposureSettings.ReflectedLightMeterGrey;
    /// <summary>自動露出が数えない暗さ（cd/m²）。これより暗い画素は、画面の平均に入れない。0 なら全部数える。Unreal の既定は 2^-8。</summary>
    /// <summary xml:lang="en">Darkness auto exposure does not count (cd/m²). Darker pixels are excluded from the screen average. 0 counts all. Unreal default is 2^-8.</summary>
    /// <summary xml:lang="es">Oscuridad que la exposición automática no cuenta (cd/m²). Los píxeles más oscuros no entran en la media. 0 cuenta todo. Unreal usa 2^-8.</summary>
    /// <summary xml:lang="zh">自动曝光不计入的暗度（cd/m²）。更暗的像素不计入画面平均。0 则全部计入。Unreal 默认 2^-8。</summary>
    /// <summary xml:lang="ko">자동 노출이 세지 않는 어두움(cd/m²). 이보다 어두운 픽셀은 화면 평균에서 뺍니다. 0이면 모두 셉니다. Unreal 기본값은 2^-8.</summary>
    /// <name ja="数えない暗さ" en="Ignore below" es="Ignorar por debajo de" zh="忽略下限亮度" ko="무시 하한"/>
    public float AutoExposureIgnoreBelow=0f;
    /// <summary>自動露出が見分ける明るさの上限（cd/m²）。これより明るい画素は、この明るさとして数える。0 なら上限なし。Unreal の既定は 2^4。</summary>
    /// <summary xml:lang="en">Upper limit of brightness auto exposure distinguishes (cd/m²). Brighter pixels count as this value. 0 means no limit. Unreal default is 2^4.</summary>
    /// <summary xml:lang="es">Límite superior de brillo que distingue la exposición automática (cd/m²). Los píxeles más claros cuentan como este valor. 0 = sin límite. Unreal usa 2^4.</summary>
    /// <summary xml:lang="zh">自动曝光可分辨亮度的上限（cd/m²）。更亮的像素按此值计。0 表示无上限。Unreal 默认 2^4。</summary>
    /// <summary xml:lang="ko">자동 노출이 구별하는 밝기의 상한(cd/m²). 더 밝은 픽셀은 이 밝기로 셉니다. 0이면 상한 없음. Unreal 기본값은 2^4.</summary>
    /// <name ja="明るさの上限" en="Clamp above" es="Limitar por encima de" zh="亮度上限" ko="밝기 상한"/>
    public float AutoExposureClampAbove=0f;
    /// <summary>
    /// 自動露出が平均する画素の範囲。暗い順に並べた画素の、何％目から何％目まで。同じ値なら測らず、平均の輝度を 1 cd/m² とみなす。
    /// </summary>
    /// <summary xml:lang="en">Range of pixels auto exposure averages: from what percent to what percent of pixels sorted from dark. If equal, nothing is measured and the average luminance is taken as 1 cd/m².</summary>
    /// <summary xml:lang="es">Rango de píxeles que promedia la exposición automática: de qué % a qué %, ordenados de oscuro a claro. Si son iguales no se mide y la media se toma como 1 cd/m².</summary>
    /// <summary xml:lang="zh">自动曝光取平均的像素范围：按暗到亮排序后从百分之几到百分之几。两值相同则不测量，平均亮度视为 1 cd/m²。</summary>
    /// <summary xml:lang="ko">자동 노출이 평균 내는 픽셀 범위: 어두운 순으로 늘어놓은 픽셀의 몇 %부터 몇 %까지. 같은 값이면 측정하지 않고 평균 휘도를 1 cd/m²로 봅니다.</summary>
    /// <name ja="測光する下の％" en="Low percent" es="Porcentaje bajo" zh="低百分比" ko="하위 백분율"/>
    public float AutoExposureLowPercent=10f;
    /// <name ja="測光する上の％" en="High percent" es="Porcentaje alto" zh="高百分比" ko="상위 백분율"/>
    public float AutoExposureHighPercent=90f;
    /// <summary>自動露出が、色の 3 成分の平均を輝度とみなすか。いいえなら、目の感度に合わせた重みを使う。Unreal の既定は「はい」。</summary>
    /// <summary xml:lang="en">Whether auto exposure treats the average of the 3 color channels as luminance. If no, uses eye-sensitivity weights. Unreal default is yes.</summary>
    /// <summary xml:lang="es">Si la exposición automática toma la media de los 3 canales como luminancia. Si no, usa pesos según la sensibilidad del ojo. En Unreal es sí por defecto.</summary>
    /// <summary xml:lang="zh">自动曝光是否将三个颜色分量的平均视为亮度。否则按人眼敏感度加权。Unreal 默认“是”。</summary>
    /// <summary xml:lang="ko">자동 노출이 색 3성분의 평균을 휘도로 보는지 여부. 아니면 눈의 감도에 맞춘 가중치를 씁니다. Unreal 기본값은 '예'.</summary>
    /// <name ja="3 色の平均で測る" en="Average RGB channels" es="Promediar canales RGB" zh="RGB 通道均值测光" ko="RGB 채널 평균 측광"/>
    public bool AutoExposureEqualChannels=false;
    /// <summary>段数で指定する露出補正（UnrealのExposure Compensation／AutoExposureBias）。</summary>
    /// <summary xml:lang="en">Exposure compensation in stops (Unreal Exposure Compensation / AutoExposureBias).</summary>
    /// <summary xml:lang="es">Compensación de exposición en pasos (Exposure Compensation / AutoExposureBias de Unreal).</summary>
    /// <summary xml:lang="zh">以档位指定的曝光补偿（Unreal 的 Exposure Compensation／AutoExposureBias）。</summary>
    /// <summary xml:lang="ko">스톱 단위의 노출 보정(Unreal의 Exposure Compensation／AutoExposureBias).</summary>
    /// <name ja="露出補正" en="Exposure compensation" es="Compensación de exposición" zh="曝光补偿" ko="노출 보정"/>
    public float ExposureCompensation=1f;
    /// <name ja="トーンマッパー" en="Tone mapper" es="Mapeador de tonos" zh="色调映射器" ko="톤 매퍼"/>
    public ToneMapperKind ToneMapper=ToneMapperKind.UnrealFilmic;
    /// <summary>輪郭のぎざぎざを減らす方法。</summary>
    /// <summary xml:lang="en">Method for reducing jagged edges.</summary>
    /// <summary xml:lang="es">Método para reducir los bordes dentados.</summary>
    /// <summary xml:lang="zh">减少边缘锯齿的方法。</summary>
    /// <summary xml:lang="ko">가장자리 계단 현상을 줄이는 방법.</summary>
    /// <name ja="アンチエイリアス" en="Anti-aliasing" es="Antialiasing" zh="抗锯齿" ko="안티에일리어싱"/>
    public AntiAliasingMethod AntiAliasing=AntiAliasingMethod.Temporal;
    /// <name ja="ブルームの強さ" en="Bloom intensity" es="Intensidad del bloom" zh="泛光强度" ko="블룸 강도"/>
    public float BloomIntensity=0.675f;
    /// <summary>にじみの作り方。</summary>
    /// <summary xml:lang="en">How the bloom is made.</summary>
    /// <summary xml:lang="es">Cómo se crea el bloom.</summary>
    /// <summary xml:lang="zh">泛光的制作方式。</summary>
    /// <summary xml:lang="ko">블룸을 만드는 방식.</summary>
    /// <name ja="ブルームの方式" en="Bloom method" es="Método de bloom" zh="泛光方法" ko="블룸 방식"/>
    public BloomMethod BloomMethod=BloomMethod.Spread;
    /// <summary>にじみの広がり（0～1）。0 なら数画素だけ、大きいほど画面に広く光がにじむ。<see cref="BloomMethod.Spread"/> で使う。</summary>
    /// <summary xml:lang="en">Spread of the bloom (0 to 1). 0 is only a few pixels; larger spreads light widely. Used by <see cref="BloomMethod.Spread"/>.</summary>
    /// <summary xml:lang="es">Extensión del bloom (0 a 1). 0 son pocos píxeles; mayor extiende más la luz. Se usa con <see cref="BloomMethod.Spread"/>.</summary>
    /// <summary xml:lang="zh">泛光扩散范围（0～1）。0 仅几个像素，越大光晕越广。用于 <see cref="BloomMethod.Spread"/>。</summary>
    /// <summary xml:lang="ko">블룸의 퍼짐(0~1). 0이면 몇 픽셀만, 클수록 넓게 번집니다. <see cref="BloomMethod.Spread"/>에서 씁니다.</summary>
    /// <name ja="ブルームの広がり" en="Bloom spread" es="Dispersión del bloom" zh="泛光扩散" ko="블룸 확산"/>
    public float BloomSpread=0f;
    /// <summary>この明るさから、にじみ始める。-1 以下なら、暗い所もすべてにじむ（Unreal の既定）。<see cref="BloomMethod.Layers"/> で使う。</summary>
    /// <summary xml:lang="en">Bloom starts from this brightness. -1 or less blooms everything including dark areas (Unreal default). Used by <see cref="BloomMethod.Layers"/>.</summary>
    /// <summary xml:lang="es">El bloom empieza a partir de este brillo. -1 o menos afecta incluso a zonas oscuras (valor de Unreal). Se usa con <see cref="BloomMethod.Layers"/>.</summary>
    /// <summary xml:lang="zh">从此亮度开始泛光。-1 以下时暗处也全部泛光（Unreal 默认）。用于 <see cref="BloomMethod.Layers"/>。</summary>
    /// <summary xml:lang="ko">이 밝기부터 번지기 시작합니다. -1 이하면 어두운 곳도 모두 번집니다(Unreal 기본값). <see cref="BloomMethod.Layers"/>에서 씁니다.</summary>
    /// <name ja="ブルームのしきい値" en="Bloom threshold" es="Umbral del bloom" zh="泛光阈值" ko="블룸 임계값"/>
    public float BloomThreshold=-1f;
    /// <summary>どのぼけの幅にも掛ける倍率（Unreal の既定は 4）。<see cref="BloomMethod.Layers"/> で使う。</summary>
    /// <summary xml:lang="en">Multiplier applied to every blur width (Unreal default 4). Used by <see cref="BloomMethod.Layers"/>.</summary>
    /// <summary xml:lang="es">Multiplicador de todos los anchos de desenfoque (valor de Unreal 4). Se usa con <see cref="BloomMethod.Layers"/>.</summary>
    /// <summary xml:lang="zh">应用于所有模糊宽度的倍率（Unreal 默认 4）。用于 <see cref="BloomMethod.Layers"/>。</summary>
    /// <summary xml:lang="ko">모든 흐림 폭에 곱하는 배율(Unreal 기본값 4). <see cref="BloomMethod.Layers"/>에서 씁니다.</summary>
    /// <name ja="ブルームの幅の倍率" en="Bloom size scale" es="Escala de tamaño del bloom" zh="泛光尺寸缩放" ko="블룸 크기 스케일"/>
    public float BloomSizeScale=4f;
    /// <summary>
    /// 重ねる 6 枚のぼけ。1 枚ごとに「幅,赤,緑,青」を書き、| で区切る。幅は画面の幅に対する％。空なら Unreal の既定の 6 枚。
    /// <see cref="BloomMethod.Layers"/> で使う。
    /// </summary>
    /// <summary xml:lang="en">The 6 blurs to stack. Write width,red,green,blue for each and separate with |. Width is a percentage of screen width. Empty uses Unreal's default 6. Used by <see cref="BloomMethod.Layers"/>.</summary>
    /// <summary xml:lang="es">Los 6 desenfoques que se superponen. Escriba ancho,rojo,verde,azul por cada uno, separados por |. El ancho es % del ancho de pantalla. Vacío usa los 6 de Unreal. Se usa con <see cref="BloomMethod.Layers"/>.</summary>
    /// <summary xml:lang="zh">叠加的 6 层模糊。每层写“宽度,红,绿,蓝”，用 | 分隔。宽度为相对画面宽度的百分比。为空则用 Unreal 默认 6 层。用于 <see cref="BloomMethod.Layers"/>。</summary>
    /// <summary xml:lang="ko">겹칠 흐림 6장. 한 장마다 '폭,빨강,초록,파랑'을 쓰고 |로 구분합니다. 폭은 화면 너비에 대한 %. 비우면 Unreal 기본 6장. <see cref="BloomMethod.Layers"/>에서 씁니다.</summary>
    /// <name ja="ブルームの層" en="Bloom layers" es="Capas de bloom" zh="泛光层" ko="블룸 레이어"/>
    public string BloomLayers="";
    /// <summary>1 点の光が広がる形の画像。いちばん明るい画素が、元の点の場所になる。空か読めなければ、<see cref="BloomMethod.Spread"/> と同じになる。<see cref="BloomMethod.Convolution"/> で使う。</summary>
    /// <summary xml:lang="en">Image of the shape a point of light spreads into. The brightest pixel is the original point. If empty or unreadable, same as <see cref="BloomMethod.Spread"/>. Used by <see cref="BloomMethod.Convolution"/>.</summary>
    /// <summary xml:lang="es">Imagen de la forma en que se extiende un punto de luz. El píxel más brillante es el punto original. Si está vacía o no se lee, igual que <see cref="BloomMethod.Spread"/>. Se usa con <see cref="BloomMethod.Convolution"/>.</summary>
    /// <summary xml:lang="zh">点光扩散形状的图像。最亮的像素对应原点位置。为空或无法读取时等同 <see cref="BloomMethod.Spread"/>。用于 <see cref="BloomMethod.Convolution"/>。</summary>
    /// <summary xml:lang="ko">점광이 퍼지는 모양의 이미지. 가장 밝은 픽셀이 원래 점의 위치가 됩니다. 비었거나 읽을 수 없으면 <see cref="BloomMethod.Spread"/>와 같아집니다. <see cref="BloomMethod.Convolution"/>에서 씁니다.</summary>
    /// <name ja="ブルームの形の画像" en="Bloom kernel image" es="Imagen de kernel de bloom" zh="泛光卷积核图像" ko="블룸 커널 이미지"/>
    public string BloomKernel="";
    /// <summary>形の画像の大きさ（画面の長い方の辺に対する割合。1 が上限）。</summary>
    /// <summary xml:lang="en">Size of the shape image (ratio to the longer screen side; 1 is the maximum).</summary>
    /// <summary xml:lang="es">Tamaño de la imagen de forma (proporción del lado mayor de la pantalla; máximo 1).</summary>
    /// <summary xml:lang="zh">形状图像的大小（相对画面长边的比例，上限 1）。</summary>
    /// <summary xml:lang="ko">모양 이미지의 크기(화면 긴 변에 대한 비율, 상한 1).</summary>
    /// <name ja="形の画像の大きさ" en="Kernel size" es="Tamaño del kernel" zh="卷积核尺寸" ko="커널 크기"/>
    public float BloomKernelSize=1f;
    /// <summary>広がる光の割合に掛ける倍率。にじみの強さ（<see cref="BloomIntensity"/>）も掛かる。</summary>
    /// <summary xml:lang="en">Multiplier of the proportion of spreading light. Bloom intensity (<see cref="BloomIntensity"/>) also applies.</summary>
    /// <summary xml:lang="es">Multiplicador de la proporción de luz que se extiende. También se aplica la intensidad (<see cref="BloomIntensity"/>).</summary>
    /// <summary xml:lang="zh">扩散光比例的倍率。泛光强度（<see cref="BloomIntensity"/>）也会叠加。</summary>
    /// <summary xml:lang="ko">퍼지는 빛의 비율에 곱하는 배율. 블룸 강도(<see cref="BloomIntensity"/>)도 곱해집니다.</summary>
    /// <name ja="広がる光の倍率" en="Kernel scatter" es="Dispersión del kernel" zh="卷积散射" ko="커널 산란"/>
    public float BloomKernelScatter=1f;
    /// <summary>この明るさ（露出の後）より明るい所を、にじみの中だけで <see cref="BloomKernelBoost"/> 倍に強める。上限は <see cref="BloomKernelBoostLimit"/>。</summary>
    /// <summary xml:lang="en">Areas brighter than this (after exposure) are boosted <see cref="BloomKernelBoost"/> times within the bloom only. The maximum is <see cref="BloomKernelBoostLimit"/>.</summary>
    /// <summary xml:lang="es">Las zonas más brillantes que esto (tras la exposición) se multiplican por <see cref="BloomKernelBoost"/> solo dentro del bloom. El máximo es <see cref="BloomKernelBoostLimit"/>.</summary>
    /// <summary xml:lang="zh">比此亮度（曝光后）更亮的区域仅在泛光中增强 <see cref="BloomKernelBoost"/> 倍。上限为 <see cref="BloomKernelBoostLimit"/>。</summary>
    /// <summary xml:lang="ko">이 밝기(노출 후)보다 밝은 곳을 블룸 안에서만 <see cref="BloomKernelBoost"/>배로 강화합니다. 상한은 <see cref="BloomKernelBoostLimit"/>.</summary>
    /// <name ja="強め始める明るさ" en="Kernel boost threshold" es="Umbral de realce" zh="增强起始亮度" ko="부스트 시작 밝기"/>
    public float BloomKernelBoostFrom=7f;
    /// <name ja="強める上限" en="Kernel boost limit" es="Límite de realce" zh="增强上限" ko="부스트 상한"/>
    public float BloomKernelBoostLimit=15000f;
    /// <name ja="強める倍率" en="Kernel boost" es="Realce del kernel" zh="卷积增强倍率" ko="부스트 배율"/>
    public float BloomKernelBoost=15f;
    /// <summary>レンズの中で跳ね返った光の輪の強さ。0 なら無し。にじみがあるときだけ働く。Windows だけで動く。</summary>
    /// <summary xml:lang="en">Strength of the light rings bouncing inside the lens. 0 disables. Works only when there is bloom. Windows only.</summary>
    /// <summary xml:lang="es">Intensidad de los anillos de luz rebotada en la lente. 0 los desactiva. Solo con bloom. Solo Windows.</summary>
    /// <summary xml:lang="zh">镜头内反射光环的强度。0 为关闭。仅在有泛光时生效。仅 Windows。</summary>
    /// <summary xml:lang="ko">렌즈 안에서 반사된 빛 고리의 세기. 0이면 없음. 블룸이 있을 때만 작동합니다. Windows 전용.</summary>
    /// <name ja="レンズフレアの強さ" en="Lens flare intensity" es="Intensidad de destello" zh="镜头光晕强度" ko="렌즈 플레어 강도"/>
    public float LensFlareIntensity=0f;
    /// <name ja="レンズフレアの色（赤）" en="Lens flare tint R" es="Tinte de destello R" zh="镜头光晕色调 R" ko="렌즈 플레어 색조 R"/>
    public float LensFlareTintR=1f;
    /// <name ja="レンズフレアの色（緑）" en="Lens flare tint G" es="Tinte de destello G" zh="镜头光晕色调 G" ko="렌즈 플레어 색조 G"/>
    public float LensFlareTintG=1f;
    /// <name ja="レンズフレアの色（青）" en="Lens flare tint B" es="Tinte de destello B" zh="镜头光晕色调 B" ko="렌즈 플레어 색조 B"/>
    public float LensFlareTintB=1f;
    /// <summary>1 つの光の輪の大きさ（画面の幅に対する％）。</summary>
    /// <summary xml:lang="en">Size of one light ring (percentage of screen width).</summary>
    /// <summary xml:lang="es">Tamaño de un anillo (porcentaje del ancho de pantalla).</summary>
    /// <summary xml:lang="zh">单个光环的大小（相对画面宽度的百分比）。</summary>
    /// <summary xml:lang="ko">빛 고리 하나의 크기(화면 너비에 대한 %).</summary>
    /// <name ja="レンズフレアの大きさ" en="Lens flare size" es="Tamaño del destello" zh="镜头光晕大小" ko="렌즈 플레어 크기"/>
    public float LensFlareSize=3f;
    /// <summary>赤・緑・青の合計（露出の後）がこの明るさ以上の所だけが、光の輪を作る。</summary>
    /// <summary xml:lang="en">Only areas where red + green + blue (after exposure) is at least this brightness make rings.</summary>
    /// <summary xml:lang="es">Solo generan anillos las zonas donde rojo + verde + azul (tras la exposición) alcanza este brillo.</summary>
    /// <summary xml:lang="zh">仅红绿蓝之和（曝光后）不低于此亮度处产生光环。</summary>
    /// <summary xml:lang="ko">빨강·초록·파랑의 합(노출 후)이 이 밝기 이상인 곳만 고리를 만듭니다.</summary>
    /// <name ja="レンズフレアのしきい値" en="Lens flare threshold" es="Umbral de destello" zh="镜头光晕阈值" ko="렌즈 플레어 임계값"/>
    public float LensFlareThreshold=8f;
    /// <summary>光の輪の形の画像。空なら丸。</summary>
    /// <summary xml:lang="en">Image of the ring shape. Empty is a circle.</summary>
    /// <summary xml:lang="es">Imagen de la forma del anillo. Vacío = círculo.</summary>
    /// <summary xml:lang="zh">光环形状的图像。为空则为圆形。</summary>
    /// <summary xml:lang="ko">빛 고리 모양의 이미지. 비우면 원.</summary>
    /// <name ja="レンズフレアの形の画像" en="Lens flare shape image" es="Imagen de forma del destello" zh="镜头光晕形状图像" ko="렌즈 플레어 모양 이미지"/>
    public string LensFlareShape="";
    /// <summary>レンズの汚れの画像。明るい所ほど、にじみが強くなる。Windows だけで動く。</summary>
    /// <summary xml:lang="en">Image of lens dirt. Bloom is stronger where it is brighter. Windows only.</summary>
    /// <summary xml:lang="es">Imagen de suciedad de la lente. El bloom es más fuerte donde es más clara. Solo Windows.</summary>
    /// <summary xml:lang="zh">镜头污渍图像。越亮的地方泛光越强。仅 Windows。</summary>
    /// <summary xml:lang="ko">렌즈 얼룩 이미지. 밝은 곳일수록 블룸이 강해집니다. Windows 전용.</summary>
    /// <name ja="レンズの汚れの画像" en="Dirt mask" es="Máscara de suciedad" zh="污渍蒙版" ko="더트 마스크"/>
    public string BloomDirtMask="";
    /// <summary>レンズの汚れの強さ。にじみの強さとは別に掛かる。</summary>
    /// <summary xml:lang="en">Strength of lens dirt. Applied separately from bloom intensity.</summary>
    /// <summary xml:lang="es">Intensidad de la suciedad. Se aplica aparte de la intensidad del bloom.</summary>
    /// <summary xml:lang="zh">镜头污渍强度。独立于泛光强度应用。</summary>
    /// <summary xml:lang="ko">렌즈 얼룩의 세기. 블룸 강도와 별도로 적용됩니다.</summary>
    /// <name ja="レンズの汚れの強さ" en="Dirt mask intensity" es="Intensidad de suciedad" zh="污渍蒙版强度" ko="더트 마스크 강도"/>
    public float BloomDirtIntensity=0f;
    /// <name ja="汚れの色（赤）" en="Dirt mask tint R" es="Tinte de suciedad R" zh="污渍色调 R" ko="더트 색조 R"/>
    public float BloomDirtTintR=0.5f;
    /// <name ja="汚れの色（緑）" en="Dirt mask tint G" es="Tinte de suciedad G" zh="污渍色调 G" ko="더트 색조 G"/>
    public float BloomDirtTintG=0.5f;
    /// <name ja="汚れの色（青）" en="Dirt mask tint B" es="Tinte de suciedad B" zh="污渍色调 B" ko="더트 색조 B"/>
    public float BloomDirtTintB=0.5f;
    /// <summary>
    /// 完成した絵の色を置き換える表の画像。赤を横、緑を縦、青を枚数にした N×N の絵を、横に N 枚並べた物（256×16 など）。
    /// 範囲が重なる所では、効きの強い 2 つを混ぜる。Windows だけで動く。
    /// </summary>
    /// <summary xml:lang="en">Image of a table that replaces the colors of the finished picture: N×N images with red horizontal and green vertical, N of them side by side by blue (e.g. 256×16). Where ranges overlap, the two strongest are mixed. Windows only.</summary>
    /// <summary xml:lang="es">Imagen de tabla que sustituye los colores de la imagen final: N imágenes N×N (rojo horizontal, verde vertical, azul por imagen) puestas en fila (p. ej. 256×16). Donde se solapan rangos se mezclan los dos más fuertes. Solo Windows.</summary>
    /// <summary xml:lang="zh">替换成图颜色的表格图像：以红为横、绿为纵的 N×N 图，按蓝横向排列 N 张（如 256×16）。范围重叠处混合作用最强的两个。仅 Windows。</summary>
    /// <summary xml:lang="ko">완성된 그림의 색을 바꾸는 표 이미지. 빨강은 가로, 초록은 세로인 N×N 그림을 파랑 순으로 N장 가로로 늘어놓은 것(256×16 등). 범위가 겹치면 가장 강한 둘을 섞습니다. Windows 전용.</summary>
    /// <name ja="色の変換表" en="Color lookup table" es="Tabla de color (LUT)" zh="颜色查找表" ko="컬러 LUT"/>
    public string ColorTable="";
    /// <summary>色の表の効き方（0～1）。残りは元の色のままにする。</summary>
    /// <summary xml:lang="en">How strongly the color table applies (0 to 1). The rest stays as the original color.</summary>
    /// <summary xml:lang="es">Cuánto actúa la tabla de color (0 a 1). El resto conserva el color original.</summary>
    /// <summary xml:lang="zh">颜色表的作用程度（0～1）。其余保持原色。</summary>
    /// <summary xml:lang="ko">색 표가 적용되는 정도(0~1). 나머지는 원래 색으로 둡니다.</summary>
    /// <name ja="変換表の効き方" en="LUT intensity" es="Intensidad de la LUT" zh="LUT 强度" ko="LUT 강도"/>
    public float ColorTableIntensity=1f;
    /// <summary>
    /// 画面全体に掛ける材質。素材のパスを、掛ける順に | で区切って書く。<c>素材のパス?名前=1,0,0;名前=2</c> と書くと、値を変えて使う。
    /// 材質の計算の <c>//@blend Screen</c> の物だけを使える。範囲が重なる所では、優先度の低い範囲の材質から順に、全部を掛ける。
    /// 同じ計算の材質が 2 つ以上あれば 1 つにまとめて、値を効きの強さで混ぜる。Windows だけで動く。
    /// </summary>
    /// <summary xml:lang="en">Materials applied to the whole screen. Write asset paths in order of application, separated by |. Writing <c>path?name=1,0,0;name=2</c> changes values. Only materials whose computation has <c>//@blend Screen</c> can be used. Where ranges overlap, all are applied starting with the lower-priority range. Materials with the same computation are merged into one and values are mixed by strength. Windows only.</summary>
    /// <summary xml:lang="es">Materiales aplicados a toda la pantalla. Escriba las rutas en orden, separadas por |. Con <c>ruta?nombre=1,0,0;nombre=2</c> se cambian valores. Solo sirven los materiales cuyo cálculo tiene <c>//@blend Screen</c>. Donde se solapan rangos se aplican todos, empezando por los de menor prioridad. Los de igual cálculo se unen en uno mezclando valores según la fuerza. Solo Windows.</summary>
    /// <summary xml:lang="zh">应用于整个画面的材质。按应用顺序写素材路径，用 | 分隔。写 <c>路径?名称=1,0,0;名称=2</c> 可改值使用。仅可使用计算中含 <c>//@blend Screen</c> 的材质。范围重叠时从低优先级范围起依次全部应用。计算相同的材质合并为一个，按作用强度混合数值。仅 Windows。</summary>
    /// <summary xml:lang="ko">화면 전체에 적용하는 머티리얼. 적용 순서대로 소재 경로를 |로 구분해 씁니다. <c>경로?이름=1,0,0;이름=2</c>라고 쓰면 값을 바꿔 씁니다. 계산에 <c>//@blend Screen</c>이 있는 것만 쓸 수 있습니다. 범위가 겹치면 우선순위가 낮은 범위부터 모두 적용합니다. 계산이 같은 머티리얼은 하나로 합쳐 값을 세기에 따라 섞습니다. Windows 전용.</summary>
    /// <name ja="ポストプロセスマテリアル" en="Post process materials" es="Materiales de posproceso" zh="后期处理材质" ko="포스트 프로세스 머티리얼"/>
    public string Materials="";
    /// <summary>焦点の合う距離（m）。0 なら、どこにも焦点が合う。</summary>
    /// <summary xml:lang="en">Distance in focus (m). 0 means everything is in focus.</summary>
    /// <summary xml:lang="es">Distancia enfocada (m). 0 = todo enfocado.</summary>
    /// <summary xml:lang="zh">对焦距离（米）。0 则处处清晰。</summary>
    /// <summary xml:lang="ko">초점이 맞는 거리(m). 0이면 어디나 맞습니다.</summary>
    /// <name ja="焦点の距離" en="Focal distance" es="Distancia focal" zh="对焦距离" ko="초점 거리"/>
    public float FocusDistanceMeters=0f;
    /// <summary>絞り（F 値）。小さいほど、焦点の外れた所が大きくぼける。</summary>
    /// <summary xml:lang="en">Aperture (f-number). Smaller values blur out-of-focus areas more.</summary>
    /// <summary xml:lang="es">Apertura (número f). Menor valor, más desenfoque fuera de foco.</summary>
    /// <summary xml:lang="zh">光圈（F 值）。越小，失焦处越模糊。</summary>
    /// <summary xml:lang="ko">조리개(F값). 작을수록 초점이 벗어난 곳이 크게 흐려집니다.</summary>
    /// <name ja="絞り（F 値）" en="Aperture (f-stop)" es="Apertura (número f)" zh="光圈（F值）" ko="조리개(F값)"/>
    public float ApertureFStop=4f;
    /// <summary>撮像素子の幅（mm）。大きいほど、同じ画角でも大きくぼける。</summary>
    /// <summary xml:lang="en">Width of the image sensor (mm). Larger gives more blur at the same field of view.</summary>
    /// <summary xml:lang="es">Ancho del sensor de imagen (mm). Mayor produce más desenfoque con el mismo ángulo de visión.</summary>
    /// <summary xml:lang="zh">图像传感器宽度（mm）。越大，同视角下模糊越明显。</summary>
    /// <summary xml:lang="ko">촬상 소자의 너비(mm). 클수록 같은 화각에서도 크게 흐려집니다.</summary>
    /// <name ja="撮像素子の幅" en="Sensor width" es="Ancho del sensor" zh="传感器宽度" ko="센서 너비"/>
    public float SensorWidthMillimeters=24.576f;
    /// <summary>動いた物とカメラのぶれ。1 コマ（<see cref="MotionBlurTargetFrameRate"/>）のうち、シャッターが開いている割合（0～1）。0 なら無し。</summary>
    /// <summary xml:lang="en">Blur of moving objects and camera. Fraction of one frame (<see cref="MotionBlurTargetFrameRate"/>) with the shutter open (0 to 1). 0 disables.</summary>
    /// <summary xml:lang="es">Desenfoque de objetos y cámara en movimiento. Fracción de un fotograma (<see cref="MotionBlurTargetFrameRate"/>) con el obturador abierto (0 a 1). 0 lo desactiva.</summary>
    /// <summary xml:lang="zh">运动物体与摄像机的模糊。一帧（<see cref="MotionBlurTargetFrameRate"/>）中快门打开的比例（0～1）。0 为关闭。</summary>
    /// <summary xml:lang="ko">움직인 물체와 카메라의 흐림. 한 프레임(<see cref="MotionBlurTargetFrameRate"/>) 중 셔터가 열린 비율(0~1). 0이면 없음.</summary>
    /// <name ja="モーションブラーの量" en="Motion blur amount" es="Cantidad de desenfoque de movimiento" zh="运动模糊量" ko="모션 블러 양"/>
    public float MotionBlurAmount=0f;
    /// <summary>ぶれの長さの元にするコマ数（1 秒あたり）。描く速さが変わっても、ぶれの長さが変わらない。0 なら、実際の 1 コマを元にする。</summary>
    /// <summary xml:lang="en">Frames per second used as the basis of blur length. Blur length does not change with rendering speed. 0 uses the actual frame.</summary>
    /// <summary xml:lang="es">Fotogramas por segundo que fijan la longitud del desenfoque; no varía con la velocidad de dibujo. 0 usa el fotograma real.</summary>
    /// <summary xml:lang="zh">决定模糊长度的基准帧数（每秒）。渲染速度变化时模糊长度不变。0 则以实际帧为准。</summary>
    /// <summary xml:lang="ko">흐림 길이의 기준 프레임 수(초당). 그리는 속도가 바뀌어도 흐림 길이는 같습니다. 0이면 실제 프레임 기준.</summary>
    /// <name ja="ぶれの基準コマ数" en="Motion blur target FPS" es="FPS objetivo del desenfoque" zh="运动模糊目标帧率" ko="모션 블러 목표 FPS"/>
    public float MotionBlurTargetFrameRate=30f;
    /// <summary>ぶれの長さの上限（画面の幅に対する％）。</summary>
    /// <summary xml:lang="en">Upper limit of blur length (percentage of screen width).</summary>
    /// <summary xml:lang="es">Longitud máxima del desenfoque (porcentaje del ancho de pantalla).</summary>
    /// <summary xml:lang="zh">模糊长度上限（相对画面宽度的百分比）。</summary>
    /// <summary xml:lang="ko">흐림 길이의 상한(화면 너비에 대한 %).</summary>
    /// <name ja="ぶれの長さの上限" en="Motion blur max" es="Máximo desenfoque de movimiento" zh="运动模糊上限" ko="모션 블러 최대"/>
    public float MotionBlurMaximumPercent=5f;
    /// <summary>画面の周りを暗くする強さ。値の意味は Unreal の Vignette Intensity と同じ（Unreal の既定は 0.4）。</summary>
    /// <summary xml:lang="en">Strength of darkening around the screen. Same meaning as Unreal's Vignette Intensity (Unreal default 0.4).</summary>
    /// <summary xml:lang="es">Fuerza del oscurecimiento de los bordes. Igual que Vignette Intensity de Unreal (por defecto 0,4).</summary>
    /// <summary xml:lang="zh">画面四周变暗的强度。含义同 Unreal 的 Vignette Intensity（默认 0.4）。</summary>
    /// <summary xml:lang="ko">화면 주변을 어둡게 하는 세기. Unreal의 Vignette Intensity와 같은 의미(Unreal 기본값 0.4).</summary>
    /// <name ja="周辺減光の強さ" en="Vignette intensity" es="Intensidad de viñeteado" zh="暗角强度" ko="비네트 강도"/>
    public float VignetteIntensity=0f;
    /// <summary>画面の周りで、赤・緑・青がずれる強さ。値の意味は Unreal の Scene Fringe Intensity と同じ（5 で、赤は端で約 5 ％ずれる）。</summary>
    /// <summary xml:lang="en">Strength of red, green and blue separation around the screen. Same meaning as Unreal's Scene Fringe Intensity (at 5, red shifts about 5% at the edge).</summary>
    /// <summary xml:lang="es">Fuerza de la separación de rojo, verde y azul en los bordes. Igual que Scene Fringe Intensity de Unreal (con 5, el rojo se desplaza un 5 % en el borde).</summary>
    /// <summary xml:lang="zh">画面四周红绿蓝错位的强度。含义同 Unreal 的 Scene Fringe Intensity（为 5 时红色在边缘偏移约 5%）。</summary>
    /// <summary xml:lang="ko">화면 주변에서 빨강·초록·파랑이 어긋나는 세기. Unreal의 Scene Fringe Intensity와 같은 의미(5면 빨강이 끝에서 약 5% 어긋남).</summary>
    /// <name ja="色収差" en="Chromatic aberration" es="Aberración cromática" zh="色差" ko="색수차"/>
    public float ChromaticAberration=0f;
    /// <summary>フィルムのような粒の強さ。</summary>
    /// <summary xml:lang="en">Strength of film-like grain.</summary>
    /// <summary xml:lang="es">Fuerza del grano tipo película.</summary>
    /// <summary xml:lang="zh">胶片般颗粒的强度。</summary>
    /// <summary xml:lang="ko">필름 같은 입자의 세기.</summary>
    /// <name ja="フィルム粒子" en="Film grain" es="Grano de película" zh="胶片颗粒" ko="필름 그레인"/>
    public float FilmGrain=0f;
    /// <summary>鮮やかさ（0 で白黒、1 でそのまま）。</summary>
    /// <summary xml:lang="en">Saturation (0 is black and white, 1 unchanged).</summary>
    /// <summary xml:lang="es">Saturación (0 blanco y negro, 1 sin cambios).</summary>
    /// <summary xml:lang="zh">饱和度（0 为黑白，1 保持原样）。</summary>
    /// <summary xml:lang="ko">채도(0은 흑백, 1은 그대로).</summary>
    /// <name ja="鮮やかさ" en="Saturation" es="Saturación" zh="饱和度" ko="채도"/>
    public float Saturation=1f;
    /// <summary>明暗の差（1 でそのまま）。</summary>
    /// <summary xml:lang="en">Contrast (1 unchanged).</summary>
    /// <summary xml:lang="es">Contraste (1 sin cambios).</summary>
    /// <summary xml:lang="zh">对比度（1 保持原样）。</summary>
    /// <summary xml:lang="ko">명암 차이(1은 그대로).</summary>
    /// <name ja="明暗の差" en="Contrast" es="Contraste" zh="对比度" ko="대비"/>
    public float Contrast=1f;
    /// <summary>場面の色に掛ける色。にじみとレンズの光には掛けない（Unreal の Scene Color Tint と同じ）。</summary>
    /// <summary xml:lang="en">Color multiplied onto the scene color. Not applied to bloom or lens light (same as Unreal's Scene Color Tint).</summary>
    /// <summary xml:lang="es">Color multiplicado sobre la escena. No se aplica al bloom ni a la luz de lente (como Scene Color Tint de Unreal).</summary>
    /// <summary xml:lang="zh">乘到场景颜色上的颜色。不应用于泛光和镜头光（同 Unreal 的 Scene Color Tint）。</summary>
    /// <summary xml:lang="ko">장면 색에 곱하는 색. 블룸과 렌즈 빛에는 곱하지 않습니다(Unreal의 Scene Color Tint와 동일).</summary>
    /// <name ja="色合い（赤）" en="Scene color tint R" es="Tinte de escena R" zh="场景色调 R" ko="장면 색조 R"/>
    public float TintR=1f;
    /// <name ja="色合い（緑）" en="Scene color tint G" es="Tinte de escena G" zh="场景色调 G" ko="장면 색조 G"/>
    public float TintG=1f;
    /// <name ja="色合い（青）" en="Scene color tint B" es="Tinte de escena B" zh="场景色调 B" ko="장면 색조 B"/>
    public float TintB=1f;
    /// <summary>
    /// 明るさの場所ごとの色の補正。「全体|暗い所|中間|明るい所|境目」と書く。1 つの場所は「鮮やかさ;明暗の差;ガンマ;掛ける色;足す色」で、どれも「赤,緑,青」。
    /// 境目は輝度で、「暗い所の上の端,明るい所の下の端,明るい所の上の端」（既定は 0.09,0.5,1）。書かない所は変えない。Windows だけで動く。
    /// </summary>
    /// <summary xml:lang="en">Color correction per brightness range. Written as global|shadows|midtones|highlights|boundaries. Each range is saturation;contrast;gamma;multiply color;add color, each as red,green,blue. Boundaries are luminance: shadows upper end, highlights lower end, highlights upper end (default 0.09,0.5,1). Omitted parts are unchanged. Windows only.</summary>
    /// <summary xml:lang="es">Corrección de color por zonas de brillo: global|sombras|medios|altas luces|límites. Cada zona es saturación;contraste;gamma;color multiplicado;color sumado, todos rojo,verde,azul. Los límites son luminancia: fin de sombras, inicio y fin de altas luces (por defecto 0.09,0.5,1). Lo omitido no cambia. Solo Windows.</summary>
    /// <summary xml:lang="zh">按亮度区域做颜色校正。写作“全局|暗部|中间调|高光|分界”。每个区域为“饱和度;对比度;伽马;乘色;加色”，均为“红,绿,蓝”。分界为亮度：“暗部上端,高光下端,高光上端”（默认 0.09,0.5,1）。未写部分不变。仅 Windows。</summary>
    /// <summary xml:lang="ko">밝기 영역별 색 보정. '전체|어두운 곳|중간|밝은 곳|경계'로 씁니다. 한 영역은 '채도;대비;감마;곱할 색;더할 색'이며 모두 '빨강,초록,파랑'. 경계는 휘도로 '어두운 곳의 위 끝,밝은 곳의 아래 끝,밝은 곳의 위 끝'(기본값 0.09,0.5,1). 쓰지 않은 곳은 바꾸지 않습니다. Windows 전용.</summary>
    /// <name ja="カラーグレーディング" en="Color grading" es="Gradación de color" zh="颜色分级" ko="컬러 그레이딩"/>
    public string ColorGrading="";
    /// <summary>間接光に対するスクリーン空間アンビエントオクルージョンの強度。0でオフ、1はUnrealの既定値0.5。</summary>
    /// <summary xml:lang="en">Strength of screen-space ambient occlusion on indirect light. 0 is off. The Unreal default is 0.5.</summary>
    /// <summary xml:lang="es">Intensidad de la oclusión ambiental en espacio de pantalla sobre la luz indirecta. 0 la apaga; el valor por defecto de Unreal es 0,5.</summary>
    /// <summary xml:lang="zh">间接光的屏幕空间环境光遮蔽强度。0 关闭。Unreal 默认值为 0.5。</summary>
    /// <summary xml:lang="ko">간접광에 대한 스크린 공간 앰비언트 오클루전 강도. 0은 끔. Unreal 기본값은 0.5.</summary>
    /// <name ja="遮蔽の強さ" en="AO intensity" es="Intensidad de AO" zh="环境光遮蔽强度" ko="AO 강도"/>
    public float AmbientOcclusionIntensity=0.5f;
    /// <summary>ワールド空間でのアンビエントオクルージョン半径（m、Unrealでは200 cm）。</summary>
    /// <summary xml:lang="en">Ambient occlusion radius in world space (m; 200 cm in Unreal).</summary>
    /// <summary xml:lang="es">Radio de oclusión ambiental en espacio de mundo (m; 200 cm en Unreal).</summary>
    /// <summary xml:lang="zh">世界空间中的环境光遮蔽半径（米，Unreal 为 200 cm）。</summary>
    /// <summary xml:lang="ko">월드 공간의 앰비언트 오클루전 반경(m, Unreal에서는 200 cm).</summary>
    /// <name ja="遮蔽の半径" en="AO radius" es="Radio de AO" zh="环境光遮蔽半径" ko="AO 반경"/>
    public float AmbientOcclusionRadiusMeters=2f;
    /// <summary>
    /// 周りの景色の画像。どの面にも一様に足す光になる。影は作らない。横に経度、縦に緯度を取った 1 枚の絵で、小数の画像なら値を輝度（cd/m²）とみなす。
    /// <see cref="GlobalIlluminationMethod.Lumen"/> のときだけ働く。つやには、Lumen の反射もいる。Windows だけで動く。
    /// </summary>
    /// <summary xml:lang="en">Image of the surroundings. Light added uniformly to every surface; casts no shadows. One picture with longitude horizontal and latitude vertical; float images are treated as luminance (cd/m²). Works only with <see cref="GlobalIlluminationMethod.Lumen"/>. Gloss also needs Lumen reflections. Windows only.</summary>
    /// <summary xml:lang="es">Imagen del entorno. Luz añadida por igual a todas las caras; no crea sombras. Imagen con longitud en horizontal y latitud en vertical; si es de coma flotante, los valores son luminancia (cd/m²). Solo con <see cref="GlobalIlluminationMethod.Lumen"/>. El brillo requiere además reflejos Lumen. Solo Windows.</summary>
    /// <summary xml:lang="zh">周围景色图像。均匀加到每个面的光，不产生阴影。横向经度、纵向纬度的单张图，浮点图像的值视为亮度（cd/m²）。仅在 <see cref="GlobalIlluminationMethod.Lumen"/> 时生效。光泽还需要 Lumen 反射。仅 Windows。</summary>
    /// <summary xml:lang="ko">주변 경치 이미지. 모든 면에 고르게 더하는 빛이며 그림자를 만들지 않습니다. 가로는 경도, 세로는 위도인 한 장의 그림이며 실수 이미지면 값을 휘도(cd/m²)로 봅니다. <see cref="GlobalIlluminationMethod.Lumen"/>일 때만 작동합니다. 광택에는 Lumen 반사도 필요합니다. Windows 전용.</summary>
    /// <name ja="周りの景色の画像" en="Ambient cubemap image" es="Imagen ambiental" zh="环境图像" ko="앰비언트 이미지"/>
    public string AmbientImage="";
    /// <summary><see cref="AmbientImage"/> の強さ。0 なら無し。</summary>
    /// <summary xml:lang="en">Strength of <see cref="AmbientImage"/>. 0 disables.</summary>
    /// <summary xml:lang="es">Intensidad de <see cref="AmbientImage"/>. 0 la desactiva.</summary>
    /// <summary xml:lang="zh"><see cref="AmbientImage"/> 的强度。0 为关闭。</summary>
    /// <summary xml:lang="ko"><see cref="AmbientImage"/>의 세기. 0이면 없음.</summary>
    /// <name ja="景色の画像の強さ" en="Ambient image intensity" es="Intensidad de imagen ambiental" zh="环境图像强度" ko="앰비언트 이미지 강도"/>
    public float AmbientImageIntensity=0f;
    /// <name ja="景色の画像の色（赤）" en="Ambient image tint R" es="Tinte ambiental R" zh="环境图像色调 R" ko="앰비언트 색조 R"/>
    public float AmbientImageTintR=1f;
    /// <name ja="景色の画像の色（緑）" en="Ambient image tint G" es="Tinte ambiental G" zh="环境图像色调 G" ko="앰비언트 색조 G"/>
    public float AmbientImageTintG=1f;
    /// <name ja="景色の画像の色（青）" en="Ambient image tint B" es="Tinte ambiental B" zh="环境图像色调 B" ko="앰비언트 색조 B"/>
    public float AmbientImageTintB=1f;
    /// <summary><see cref="AmbientImage"/> の値を、輝度ではなく、露出を掛けた後の明るさとみなす。露出が変わっても画面での明るさは変わらない（Unreal の Ambient Cubemap と同じ）。</summary>
    /// <summary xml:lang="en">Treats <see cref="AmbientImage"/> values as brightness after exposure rather than luminance. Screen brightness does not change with exposure (same as Unreal's Ambient Cubemap).</summary>
    /// <summary xml:lang="es">Trata los valores de <see cref="AmbientImage"/> como brillo tras la exposición y no como luminancia. El brillo en pantalla no cambia con la exposición (como Ambient Cubemap de Unreal).</summary>
    /// <summary xml:lang="zh">将 <see cref="AmbientImage"/> 的值视为曝光后的明亮度而非亮度。曝光变化时画面亮度不变（同 Unreal 的 Ambient Cubemap）。</summary>
    /// <summary xml:lang="ko"><see cref="AmbientImage"/>의 값을 휘도가 아닌 노출 적용 후 밝기로 봅니다. 노출이 바뀌어도 화면 밝기는 변하지 않습니다(Unreal의 Ambient Cubemap과 동일).</summary>
    /// <name ja="露出の後の明るさとみなす" en="Apply after exposure" es="Aplicar tras la exposición" zh="曝光后应用" ko="노출 후 적용"/>
    public bool AmbientImageAfterExposure=false;
    /// <name ja="大域照明の方式" en="Global illumination method" es="Método de iluminación global" zh="全局光照方法" ko="글로벌 일루미네이션 방식"/>
    public GlobalIlluminationMethod GlobalIlluminationMethod=GlobalIlluminationMethod.Lumen;
    /// <name ja="反射の方式" en="Reflection method" es="Método de reflexión" zh="反射方法" ko="리플렉션 방식"/>
    public ReflectionMethod ReflectionMethod=ReflectionMethod.Lumen;
    /// <summary>フレームごとに照明を計算するサーフェスキャッシュのテクセル数を倍率指定（UnrealのLumen Scene Lighting Quality、0.25～4）。</summary>
    /// <summary xml:lang="en">Multiplier of surface cache texels lit per frame (Unreal Lumen Scene Lighting Quality, 0.25 to 4).</summary>
    /// <summary xml:lang="es">Multiplicador de téxeles de la caché de superficie iluminados por fotograma (Lumen Scene Lighting Quality de Unreal, 0,25 a 4).</summary>
    /// <summary xml:lang="zh">每帧计算光照的表面缓存纹素数倍率（Unreal 的 Lumen Scene Lighting Quality，0.25～4）。</summary>
    /// <summary xml:lang="ko">프레임마다 조명을 계산하는 서피스 캐시 텍셀 수의 배율(Unreal의 Lumen Scene Lighting Quality, 0.25~4).</summary>
    /// <name ja="Lumen シーン照明の品質" en="Lumen scene lighting quality" es="Calidad de iluminación de escena Lumen" zh="Lumen 场景光照质量" ko="Lumen 씬 라이팅 품질"/>
    public float LumenSceneLightingQuality=1f;
    /// <summary>サーフェスキャッシュの1メートルあたりのテクセル数を倍率指定（UnrealのLumen Scene Detail、0.25～4）。</summary>
    /// <summary xml:lang="en">Multiplier of surface cache texels per meter (Unreal Lumen Scene Detail, 0.25 to 4).</summary>
    /// <summary xml:lang="es">Multiplicador de téxeles de caché por metro (Lumen Scene Detail de Unreal, 0,25 a 4).</summary>
    /// <summary xml:lang="zh">表面缓存每米纹素数倍率（Unreal 的 Lumen Scene Detail，0.25～4）。</summary>
    /// <summary xml:lang="ko">서피스 캐시의 1m당 텍셀 수 배율(Unreal의 Lumen Scene Detail, 0.25~4).</summary>
    /// <name ja="Lumen シーンの細かさ" en="Lumen scene detail" es="Detalle de escena Lumen" zh="Lumen 场景细节" ko="Lumen 씬 디테일"/>
    public float LumenSceneDetail=1f;
    /// <summary>この距離より遠いオブジェクトにはサーフェスキャッシュのカードを作らない（UnrealのLumen Scene View Distance、20000 cm）。</summary>
    /// <summary xml:lang="en">No surface cache cards are made for objects farther than this (Unreal Lumen Scene View Distance, 20000 cm).</summary>
    /// <summary xml:lang="es">No se crean tarjetas de caché para objetos más lejanos (Lumen Scene View Distance de Unreal, 20000 cm).</summary>
    /// <summary xml:lang="zh">超过此距离的物体不生成表面缓存卡片（Unreal 的 Lumen Scene View Distance，20000 cm）。</summary>
    /// <summary xml:lang="ko">이 거리보다 먼 오브젝트에는 서피스 캐시 카드를 만들지 않습니다(Unreal의 Lumen Scene View Distance, 20000 cm).</summary>
    /// <name ja="Lumen シーンの描画距離" en="Lumen scene view distance" es="Distancia de vista de escena Lumen" zh="Lumen 场景视距" ko="Lumen 씬 뷰 거리"/>
    public float LumenSceneViewDistanceMeters=200f;
    /// <summary>サーフェスキャッシュのフレームごとの照明計算予算を倍率指定（UnrealのLumen Scene Lighting Update Speed、0.5～4）。</summary>
    /// <summary xml:lang="en">Multiplier of the per-frame lighting budget of the surface cache (Unreal Lumen Scene Lighting Update Speed, 0.5 to 4).</summary>
    /// <summary xml:lang="es">Multiplicador del presupuesto de iluminación por fotograma de la caché (Lumen Scene Lighting Update Speed de Unreal, 0,5 a 4).</summary>
    /// <summary xml:lang="zh">表面缓存每帧光照预算倍率（Unreal 的 Lumen Scene Lighting Update Speed，0.5～4）。</summary>
    /// <summary xml:lang="ko">서피스 캐시의 프레임당 조명 계산 예산 배율(Unreal의 Lumen Scene Lighting Update Speed, 0.5~4).</summary>
    /// <name ja="Lumen シーン照明の更新速度" en="Lumen scene lighting update speed" es="Velocidad de actualización de escena Lumen" zh="Lumen 场景光照更新速度" ko="Lumen 씬 라이팅 업데이트 속도"/>
    public float LumenSceneLightingUpdateSpeed=1f;
    /// <summary>Epicでは16ピクセル間隔で配置するスクリーンプローブを、この値で割った間隔にする（UnrealのFinal Gather Quality、0.25～4）。</summary>
    /// <summary xml:lang="en">Screen probes placed every 16 pixels on Epic are spaced at that interval divided by this value (Unreal Final Gather Quality, 0.25 to 4).</summary>
    /// <summary xml:lang="es">Las sondas de pantalla, cada 16 píxeles en Epic, se espacian dividiendo ese intervalo por este valor (Final Gather Quality de Unreal, 0,25 a 4).</summary>
    /// <summary xml:lang="zh">Epic 下每 16 像素放置的屏幕探针，间距除以此值（Unreal 的 Final Gather Quality，0.25～4）。</summary>
    /// <summary xml:lang="ko">Epic에서 16픽셀 간격인 스크린 프로브를 이 값으로 나눈 간격으로 배치합니다(Unreal의 Final Gather Quality, 0.25~4).</summary>
    /// <name ja="Lumen 最終収集の品質" en="Lumen final gather quality" es="Calidad de recolección final Lumen" zh="Lumen 最终聚集质量" ko="Lumen 파이널 개더 품질"/>
    public float LumenFinalGatherQuality=1f;
    /// <summary>フレームごとの放射輝度キャッシュのプローブ数と、Final Gatherの新しいサンプルの重みを倍率指定（UnrealのFinal Gather Lighting Update Speed）。</summary>
    /// <summary xml:lang="en">Multiplier of radiance cache probes per frame and of the weight of new Final Gather samples (Unreal Final Gather Lighting Update Speed).</summary>
    /// <summary xml:lang="es">Multiplicador de sondas de caché de radiancia por fotograma y del peso de las muestras nuevas (Final Gather Lighting Update Speed de Unreal).</summary>
    /// <summary xml:lang="zh">每帧辐射缓存探针数及 Final Gather 新采样权重的倍率（Unreal 的 Final Gather Lighting Update Speed）。</summary>
    /// <summary xml:lang="ko">프레임당 래디언스 캐시 프로브 수와 Final Gather 새 샘플 가중치의 배율(Unreal의 Final Gather Lighting Update Speed).</summary>
    /// <name ja="最終収集の更新速度" en="Lumen final gather update speed" es="Velocidad de recolección final Lumen" zh="Lumen 最终聚集更新速度" ko="Lumen 파이널 개더 업데이트 속도"/>
    public float LumenFinalGatherLightingUpdateSpeed=1f;
    /// <summary>Final Gatherが距離場より先にスクリーンをトレースするかどうか（UnrealのFinal Gather Screen Traces）。</summary>
    /// <summary xml:lang="en">Whether Final Gather traces the screen before the distance field (Unreal Final Gather Screen Traces).</summary>
    /// <summary xml:lang="es">Si la recolección final traza la pantalla antes que el campo de distancia (Final Gather Screen Traces de Unreal).</summary>
    /// <summary xml:lang="zh">Final Gather 是否先于距离场进行屏幕追踪（Unreal 的 Final Gather Screen Traces）。</summary>
    /// <summary xml:lang="ko">Final Gather가 거리장보다 먼저 스크린을 트레이스할지 여부(Unreal의 Final Gather Screen Traces).</summary>
    /// <name ja="最終収集の画面トレース" en="Final gather screen traces" es="Trazas en pantalla de recolección final" zh="最终聚集屏幕追踪" ko="파이널 개더 스크린 트레이스"/>
    public bool LumenFinalGatherScreenTraces=true;
    /// <summary>レイの最長距離（UnrealのMax Trace Distance、20000 cm）。</summary>
    /// <summary xml:lang="en">Maximum ray length (Unreal Max Trace Distance, 20000 cm).</summary>
    /// <summary xml:lang="es">Longitud máxima del rayo (Max Trace Distance de Unreal, 20000 cm).</summary>
    /// <summary xml:lang="zh">射线最长距离（Unreal 的 Max Trace Distance，20000 cm）。</summary>
    /// <summary xml:lang="ko">레이의 최대 거리(Unreal의 Max Trace Distance, 20000 cm).</summary>
    /// <name ja="Lumen の最大トレース距離" en="Lumen max trace distance" es="Distancia máxima de traza Lumen" zh="Lumen 最大追踪距离" ko="Lumen 최대 트레이스 거리"/>
    public float LumenMaxTraceDistanceMeters=200f;
    /// <summary>サーフェスキャッシュのアルベドに倍率を掛ける。上限は1（UnrealのDiffuse Color Boost、1～4）。</summary>
    /// <summary xml:lang="en">Multiplies the surface cache albedo. Capped at 1 (Unreal Diffuse Color Boost, 1 to 4).</summary>
    /// <summary xml:lang="es">Multiplica el albedo de la caché de superficie. Tope 1 (Diffuse Color Boost de Unreal, 1 a 4).</summary>
    /// <summary xml:lang="zh">表面缓存反照率乘以倍率。上限为 1（Unreal 的 Diffuse Color Boost，1～4）。</summary>
    /// <summary xml:lang="ko">서피스 캐시의 알베도에 배율을 곱합니다. 상한은 1(Unreal의 Diffuse Color Boost, 1~4).</summary>
    /// <name ja="拡散色の強調" en="Diffuse color boost" es="Realce de color difuso" zh="漫反射颜色增强" ko="디퓨즈 컬러 부스트"/>
    public float LumenDiffuseColorBoost=1f;
    /// <summary>Final Gatherの照度が、開放空の照度に対して保つ最小割合（UnrealのSkylight Leaking、0～1。暗い室内を抑えるためのアート調整値）。</summary>
    /// <summary xml:lang="en">Minimum fraction of open-sky irradiance that Final Gather irradiance keeps (Unreal Skylight Leaking, 0 to 1; an art tweak to limit dark interiors).</summary>
    /// <summary xml:lang="es">Proporción mínima de la irradiancia de cielo abierto que conserva la recolección final (Skylight Leaking de Unreal, 0 a 1; ajuste artístico para evitar interiores oscuros).</summary>
    /// <summary xml:lang="zh">Final Gather 照度相对开放天空照度保持的最小比例（Unreal 的 Skylight Leaking，0～1；用于避免室内过暗的美术调整值）。</summary>
    /// <summary xml:lang="ko">Final Gather 조도가 열린 하늘 조도에 대해 유지하는 최소 비율(Unreal의 Skylight Leaking, 0~1. 어두운 실내를 억제하는 아트 조정값).</summary>
    /// <name ja="スカイライトの漏れ" en="Skylight leaking" es="Filtración de luz cenital" zh="天光泄漏" ko="스카이라이트 리킹"/>
    public float LumenSkylightLeaking=0f;
    /// <summary>
    /// 近くの物による間接光の遮りの強さ（UnrealのLumen Ambient Occlusion Intensity、0～1）。間接光の点の間隔より細かいすき間や隅を暗くする。
    /// Lumenが動いている間は、<see cref="AmbientOcclusionIntensity"/>の代わりにこちらを使う。0なら調べず、粗い反射も暗くしない。
    /// </summary>
    /// <summary xml:lang="en">Strength with which nearby objects block indirect light (Unreal Lumen Ambient Occlusion Intensity, 0 to 1). Darkens gaps and corners finer than the indirect light point spacing. While Lumen runs, this is used instead of <see cref="AmbientOcclusionIntensity"/>. 0 skips the check and does not darken rough reflections.</summary>
    /// <summary xml:lang="es">Fuerza con la que objetos cercanos tapan la luz indirecta (Lumen Ambient Occlusion Intensity de Unreal, 0 a 1). Oscurece huecos y rincones más finos que la separación de puntos de luz indirecta. Con Lumen activo sustituye a <see cref="AmbientOcclusionIntensity"/>. 0 no comprueba ni oscurece reflejos rugosos.</summary>
    /// <summary xml:lang="zh">附近物体遮挡间接光的强度（Unreal 的 Lumen Ambient Occlusion Intensity，0～1）。使比间接光采样点间距更细的缝隙和角落变暗。Lumen 运行时代替 <see cref="AmbientOcclusionIntensity"/> 使用。0 则不检测，也不压暗粗糙反射。</summary>
    /// <summary xml:lang="ko">주변 물체가 간접광을 가리는 세기(Unreal의 Lumen Ambient Occlusion Intensity, 0~1). 간접광 점 간격보다 작은 틈과 구석을 어둡게 합니다. Lumen이 작동하는 동안에는 <see cref="AmbientOcclusionIntensity"/> 대신 이 값을 씁니다. 0이면 조사하지 않고 거친 반사도 어둡게 하지 않습니다.</summary>
    /// <name ja="Lumen の遮蔽の強さ" en="Lumen AO intensity" es="Intensidad de AO de Lumen" zh="Lumen 环境光遮蔽强度" ko="Lumen AO 강도"/>
    public float LumenAmbientOcclusionIntensity=1f;
    /// <summary>Epicでは0.75以上ならフル解像度で反射を描画し、それ未満なら2 x 2ピクセルごとに描画する（UnrealのLumen Reflection Quality）。</summary>
    /// <summary xml:lang="en">On Epic, 0.75 or higher renders reflections at full resolution, otherwise once per 2 x 2 pixels (Unreal Lumen Reflection Quality).</summary>
    /// <summary xml:lang="es">En Epic, 0,75 o más dibuja los reflejos a resolución completa; si no, cada 2 x 2 píxeles (Lumen Reflection Quality de Unreal).</summary>
    /// <summary xml:lang="zh">Epic 下 0.75 及以上以全分辨率渲染反射，否则每 2 x 2 像素渲染一次（Unreal 的 Lumen Reflection Quality）。</summary>
    /// <summary xml:lang="ko">Epic에서 0.75 이상이면 전체 해상도로, 미만이면 2 x 2 픽셀마다 반사를 그립니다(Unreal의 Lumen Reflection Quality).</summary>
    /// <name ja="Lumen 反射の品質" en="Lumen reflection quality" es="Calidad de reflejos Lumen" zh="Lumen 反射质量" ko="Lumen 리플렉션 품질"/>
    public float LumenReflectionQuality=1f;
    /// <summary>これより粗い面はレイトレースせず、Final Gatherのプローブを反射する（UnrealのMax Roughness To Trace Reflections、0.4）。</summary>
    /// <summary xml:lang="en">Surfaces rougher than this are not ray traced and reflect the Final Gather probes (Unreal Max Roughness To Trace Reflections, 0.4).</summary>
    /// <summary xml:lang="es">Las superficies más rugosas no se trazan y reflejan las sondas de recolección final (Max Roughness To Trace Reflections de Unreal, 0,4).</summary>
    /// <summary xml:lang="zh">比此更粗糙的面不做光线追踪，反射 Final Gather 探针（Unreal 的 Max Roughness To Trace Reflections，0.4）。</summary>
    /// <summary xml:lang="ko">이보다 거친 면은 레이 트레이스하지 않고 Final Gather 프로브를 반사합니다(Unreal의 Max Roughness To Trace Reflections, 0.4).</summary>
    /// <name ja="反射をトレースする粗さの上限" en="Max roughness to trace reflections" es="Rugosidad máxima para trazar reflejos" zh="追踪反射的最大粗糙度" ko="반사 트레이스 최대 거칠기"/>
    public float LumenMaxRoughnessToTraceReflections=0.4f;
    /// <summary>反射で距離場より先にスクリーンをトレースするかどうか（UnrealのLumen Reflections Screen Traces）。</summary>
    /// <summary xml:lang="en">Whether reflections trace the screen before the distance field (Unreal Lumen Reflections Screen Traces).</summary>
    /// <summary xml:lang="es">Si los reflejos trazan la pantalla antes que el campo de distancia (Lumen Reflections Screen Traces de Unreal).</summary>
    /// <summary xml:lang="zh">反射是否先于距离场进行屏幕追踪（Unreal 的 Lumen Reflections Screen Traces）。</summary>
    /// <summary xml:lang="ko">반사에서 거리장보다 먼저 스크린을 트레이스할지 여부(Unreal의 Lumen Reflections Screen Traces).</summary>
    /// <name ja="反射の画面トレース" en="Reflection screen traces" es="Trazas en pantalla de reflejos" zh="反射屏幕追踪" ko="리플렉션 스크린 트레이스"/>
    public bool LumenReflectionsScreenTraces=true;
    /// <summary>サーフェスキャッシュの解像度を倍率指定（UnrealのSurface Cache Resolution、0.5～1）。</summary>
    /// <summary xml:lang="en">Multiplier of surface cache resolution (Unreal Surface Cache Resolution, 0.5 to 1).</summary>
    /// <summary xml:lang="es">Multiplicador de la resolución de la caché (Surface Cache Resolution de Unreal, 0,5 a 1).</summary>
    /// <summary xml:lang="zh">表面缓存分辨率倍率（Unreal 的 Surface Cache Resolution，0.5～1）。</summary>
    /// <summary xml:lang="ko">서피스 캐시 해상도 배율(Unreal의 Surface Cache Resolution, 0.5~1).</summary>
    /// <name ja="サーフェスキャッシュの解像度" en="Surface cache resolution" es="Resolución de caché de superficie" zh="表面缓存分辨率" ko="서피스 캐시 해상도"/>
    public float LumenSurfaceCacheResolution=1f;
    /// <summary>true ならどこでも効く。false なら、Entity の位置を中心とする箱（<see cref="HalfExtent"/>、Entity の回転と拡大に従う）の中だけで効く。</summary>
    /// <summary xml:lang="en">If true, applies everywhere. If false, only inside a box centered at the Entity position (<see cref="HalfExtent"/>, following the Entity's rotation and scale).</summary>
    /// <summary xml:lang="es">Si es true, actúa en todas partes. Si es false, solo dentro de una caja centrada en la Entity (<see cref="HalfExtent"/>, según su rotación y escala).</summary>
    /// <summary xml:lang="zh">true 则处处生效。false 则仅在以 Entity 位置为中心的盒内生效（<see cref="HalfExtent"/>，随 Entity 的旋转和缩放）。</summary>
    /// <summary xml:lang="ko">true면 어디서나 적용됩니다. false면 Entity 위치를 중심으로 한 상자(<see cref="HalfExtent"/>, Entity의 회전과 스케일을 따름) 안에서만 적용됩니다.</summary>
    /// <name ja="範囲なし" en="Infinite extent (unbound)" es="Sin límites" zh="无限范围" ko="무한 범위"/>
    public bool Unbound=true;
    /// <summary>箱の半分の大きさ（m）。</summary>
    /// <summary xml:lang="en">Half size of the box (m).</summary>
    /// <summary xml:lang="es">Mitad del tamaño de la caja (m).</summary>
    /// <summary xml:lang="zh">盒体的半尺寸（米）。</summary>
    /// <summary xml:lang="ko">상자의 절반 크기(m).</summary>
    /// <name ja="箱の半分の大きさ" en="Box half extent" es="Semiextensión de la caja" zh="盒体半尺寸" ko="박스 절반 크기"/>
    public Logical.Vector3 HalfExtent=new(LogicalScalar.One,LogicalScalar.One,LogicalScalar.One);
    /// <summary>箱の外側で、だんだん効かなくなる幅（m）。0 なら境目で切り替わる。</summary>
    /// <summary xml:lang="en">Width outside the box over which the effect fades out (m). 0 switches at the boundary.</summary>
    /// <summary xml:lang="es">Anchura fuera de la caja en la que el efecto se desvanece (m). 0 cambia en el borde.</summary>
    /// <summary xml:lang="zh">盒外效果逐渐减弱的宽度（米）。0 则在边界处直接切换。</summary>
    /// <summary xml:lang="ko">상자 바깥에서 효과가 서서히 사라지는 폭(m). 0이면 경계에서 바로 바뀝니다.</summary>
    /// <name ja="なじませる幅" en="Blend radius" es="Radio de fusión" zh="混合半径" ko="블렌드 반경"/>
    public float BlendDistanceMeters=1f;
    /// <summary>効き方（0～1）。1 ならこの値に置き換わる。</summary>
    /// <summary xml:lang="en">Strength of effect (0 to 1). 1 fully replaces with this value.</summary>
    /// <summary xml:lang="es">Fuerza del efecto (0 a 1). 1 sustituye por completo.</summary>
    /// <summary xml:lang="zh">作用程度（0～1）。1 时完全替换为此值。</summary>
    /// <summary xml:lang="ko">적용 정도(0~1). 1이면 이 값으로 바뀝니다.</summary>
    /// <name ja="効き方" en="Blend weight" es="Peso de fusión" zh="混合权重" ko="블렌드 가중치"/>
    public float BlendWeight=1f;
    /// <summary>重なったとき、大きいほうを後から効かせる。</summary>
    /// <summary xml:lang="en">When overlapping, higher values are applied later.</summary>
    /// <summary xml:lang="es">Al solaparse, los valores mayores se aplican después.</summary>
    /// <summary xml:lang="zh">重叠时数值大的后应用。</summary>
    /// <summary xml:lang="ko">겹칠 때 큰 쪽을 나중에 적용합니다.</summary>
    /// <name ja="優先度" en="Priority" es="Prioridad" zh="优先级" ko="우선순위"/>
    public float Priority=0f;
    /// <summary>箱の外側の面からカメラまでの距離（m、中なら 0）から求めた効き方。</summary>
    internal readonly float WeightAt(float Outside){
        var Weight=Math.Clamp(float.IsFinite(this.BlendWeight)?this.BlendWeight:0f,0f,1f);
        if(this.Unbound||Outside<=0f){return Weight;}
        if(!(this.BlendDistanceMeters>Outside)){return 0f;}
        return Weight*(1f-Outside/this.BlendDistanceMeters);
    }
    /// <summary><paramref name="From"/> から <paramref name="To"/> へ、割合 <paramref name="Weight"/> だけ近づけた値。選ぶ値（方式と有無）は、半分を超えたら切り替わる。</summary>
    internal static PostProcessVolume Mix(in PostProcessVolume From,in PostProcessVolume To,float Weight){
        if(Weight>=1f){return To;}
        if(Weight<=0f){return From;}
        var Result=From;
        if(Weight>=0.5f){Result=To;}
        Result.MinEv100=float.Lerp(From.MinEv100,To.MinEv100,Weight);
        Result.MaxEv100=float.Lerp(From.MaxEv100,To.MaxEv100,Weight);
        Result.AutoExposureSpeedUp=float.Lerp(From.AutoExposureSpeedUp,To.AutoExposureSpeedUp,Weight);
        Result.AutoExposureSpeedDown=float.Lerp(From.AutoExposureSpeedDown,To.AutoExposureSpeedDown,Weight);
        Result.AutoExposureMiddleGrey=float.Lerp(From.AutoExposureMiddleGrey,To.AutoExposureMiddleGrey,Weight);
        Result.AutoExposureIgnoreBelow=float.Lerp(From.AutoExposureIgnoreBelow,To.AutoExposureIgnoreBelow,Weight);
        Result.AutoExposureClampAbove=float.Lerp(From.AutoExposureClampAbove,To.AutoExposureClampAbove,Weight);
        Result.AutoExposureLowPercent=float.Lerp(From.AutoExposureLowPercent,To.AutoExposureLowPercent,Weight);
        Result.AutoExposureHighPercent=float.Lerp(From.AutoExposureHighPercent,To.AutoExposureHighPercent,Weight);
        Result.ExposureCompensation=float.Lerp(From.ExposureCompensation,To.ExposureCompensation,Weight);
        Result.BloomIntensity=float.Lerp(From.BloomIntensity,To.BloomIntensity,Weight);
        Result.LensFlareIntensity=float.Lerp(From.LensFlareIntensity,To.LensFlareIntensity,Weight);
        Result.LensFlareTintR=float.Lerp(From.LensFlareTintR,To.LensFlareTintR,Weight);
        Result.LensFlareTintG=float.Lerp(From.LensFlareTintG,To.LensFlareTintG,Weight);
        Result.LensFlareTintB=float.Lerp(From.LensFlareTintB,To.LensFlareTintB,Weight);
        Result.LensFlareSize=float.Lerp(From.LensFlareSize,To.LensFlareSize,Weight);
        Result.LensFlareThreshold=float.Lerp(From.LensFlareThreshold,To.LensFlareThreshold,Weight);
        Result.BloomDirtIntensity=float.Lerp(From.BloomDirtIntensity,To.BloomDirtIntensity,Weight);
        Result.BloomDirtTintR=float.Lerp(From.BloomDirtTintR,To.BloomDirtTintR,Weight);
        Result.BloomDirtTintG=float.Lerp(From.BloomDirtTintG,To.BloomDirtTintG,Weight);
        Result.BloomDirtTintB=float.Lerp(From.BloomDirtTintB,To.BloomDirtTintB,Weight);
        // 焦点は、合わせる側とどこにも合う側の間を混ぜられないので、切り替える。ぼけの大きさは絞りで混ぜる。
        Result.ApertureFStop=float.Lerp(From.ApertureFStop,To.ApertureFStop,Weight);
        Result.BloomSpread=float.Lerp(From.BloomSpread,To.BloomSpread,Weight);
        Result.BloomThreshold=float.Lerp(From.BloomThreshold,To.BloomThreshold,Weight);
        Result.BloomSizeScale=float.Lerp(From.BloomSizeScale,To.BloomSizeScale,Weight);
        Result.BloomKernelSize=float.Lerp(From.BloomKernelSize,To.BloomKernelSize,Weight);
        Result.BloomKernelScatter=float.Lerp(From.BloomKernelScatter,To.BloomKernelScatter,Weight);
        Result.BloomKernelBoostFrom=float.Lerp(From.BloomKernelBoostFrom,To.BloomKernelBoostFrom,Weight);
        Result.BloomKernelBoostLimit=float.Lerp(From.BloomKernelBoostLimit,To.BloomKernelBoostLimit,Weight);
        Result.BloomKernelBoost=float.Lerp(From.BloomKernelBoost,To.BloomKernelBoost,Weight);
        Result.SensorWidthMillimeters=float.Lerp(From.SensorWidthMillimeters,To.SensorWidthMillimeters,Weight);
        Result.MotionBlurAmount=float.Lerp(From.MotionBlurAmount,To.MotionBlurAmount,Weight);
        Result.MotionBlurTargetFrameRate=float.Lerp(From.MotionBlurTargetFrameRate,To.MotionBlurTargetFrameRate,Weight);
        Result.MotionBlurMaximumPercent=float.Lerp(From.MotionBlurMaximumPercent,To.MotionBlurMaximumPercent,Weight);
        Result.VignetteIntensity=float.Lerp(From.VignetteIntensity,To.VignetteIntensity,Weight);
        Result.ChromaticAberration=float.Lerp(From.ChromaticAberration,To.ChromaticAberration,Weight);
        Result.FilmGrain=float.Lerp(From.FilmGrain,To.FilmGrain,Weight);
        Result.Saturation=float.Lerp(From.Saturation,To.Saturation,Weight);
        Result.Contrast=float.Lerp(From.Contrast,To.Contrast,Weight);
        Result.TintR=float.Lerp(From.TintR,To.TintR,Weight);
        Result.TintG=float.Lerp(From.TintG,To.TintG,Weight);
        Result.TintB=float.Lerp(From.TintB,To.TintB,Weight);
        Result.AmbientOcclusionIntensity=float.Lerp(From.AmbientOcclusionIntensity,To.AmbientOcclusionIntensity,Weight);
        Result.AmbientOcclusionRadiusMeters=float.Lerp(From.AmbientOcclusionRadiusMeters,To.AmbientOcclusionRadiusMeters,Weight);
        Result.AmbientImageIntensity=float.Lerp(From.AmbientImageIntensity,To.AmbientImageIntensity,Weight);
        Result.AmbientImageTintR=float.Lerp(From.AmbientImageTintR,To.AmbientImageTintR,Weight);
        Result.AmbientImageTintG=float.Lerp(From.AmbientImageTintG,To.AmbientImageTintG,Weight);
        Result.AmbientImageTintB=float.Lerp(From.AmbientImageTintB,To.AmbientImageTintB,Weight);
        // Lumen の細かさは、置き場の大きさを変えるので混ぜずに切り替える。色に掛ける値だけを混ぜる。
        Result.LumenDiffuseColorBoost=float.Lerp(From.LumenDiffuseColorBoost,To.LumenDiffuseColorBoost,Weight);
        Result.LumenAmbientOcclusionIntensity=float.Lerp(From.LumenAmbientOcclusionIntensity,To.LumenAmbientOcclusionIntensity,Weight);
        Result.LumenSkylightLeaking=float.Lerp(From.LumenSkylightLeaking,To.LumenSkylightLeaking,Weight);
        return Result;
    }
}
/// <summary>
/// Unreal Engineの指数型高さフォグ。<see cref="FogDensity"/>と<see cref="FogHeightFalloff"/>はUnrealで設定した値を保ち、
/// レンダラー側で1メートルあたりの値（×0.1）へ変換する。
/// </summary>
/// <name ja="指数型の高さフォグ" en="Exponential height fog" es="Niebla de altura exponencial" zh="指数高度雾" ko="지수 높이 안개"/>
[SceneComponentOrder(SceneComponentCategory.LightingEnvironment,63)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/ExponentialHeightFog.svg")]
public struct ExponentialHeightFog(){
    /// <name ja="霧の濃さ" en="Fog density" es="Densidad de niebla" zh="雾密度" ko="안개 밀도"/>
    public float FogDensity=0.02f;
    /// <name ja="高さによる薄まり方" en="Fog height falloff" es="Caída de niebla por altura" zh="雾高度衰减" ko="안개 높이 감쇠"/>
    public float FogHeightFalloff=0.2f;
    /// <summary>フォグの基準面のワールド高さ（m）。</summary>
    /// <summary xml:lang="en">World height of the fog reference plane (m).</summary>
    /// <summary xml:lang="es">Altura del mundo del plano base de la niebla (m).</summary>
    /// <summary xml:lang="zh">雾基准面的世界高度（米）。</summary>
    /// <summary xml:lang="ko">안개 기준면의 월드 높이(m).</summary>
    /// <name ja="霧の基準の高さ" en="Fog height" es="Altura de la niebla" zh="雾基准高度" ko="안개 기준 높이"/>
    public float FogHeight=0f;
    /// <name ja="霧の最大の不透明度" en="Fog max opacity" es="Opacidad máxima de niebla" zh="雾最大不透明度" ko="안개 최대 불투명도"/>
    public float FogMaxOpacity=1f;
    /// <name ja="霧の色（赤）" en="Inscattering luminance R" es="Luminancia de dispersión R" zh="内散射亮度 R" ko="인스캐터링 휘도 R"/>
    public float InscatteringLuminanceR=0f;
    /// <name ja="霧の色（緑）" en="Inscattering luminance G" es="Luminancia de dispersión G" zh="内散射亮度 G" ko="인스캐터링 휘도 G"/>
    public float InscatteringLuminanceG=0f;
    /// <name ja="霧の色（青）" en="Inscattering luminance B" es="Luminancia de dispersión B" zh="内散射亮度 B" ko="인스캐터링 휘도 B"/>
    public float InscatteringLuminanceB=0f;
    /// <name ja="大気の色の寄与" en="Sky atmosphere ambient contribution" es="Aporte ambiental de la atmósfera" zh="天空大气环境贡献" ko="대기 앰비언트 기여도"/>
    public float SkyAtmosphereAmbientContributionScale=1f;
    /// <summary>光の筋が見える霧（体積の霧）にするか。視線をたどり、影の中と外の明るさの違いを描く。</summary>
    /// <summary xml:lang="en">Whether to make fog with visible light shafts (volumetric fog). Marches along the view and draws the brightness difference between inside and outside shadows.</summary>
    /// <summary xml:lang="es">Si la niebla muestra haces de luz (niebla volumétrica). Recorre la línea de vista y dibuja la diferencia de brillo dentro y fuera de la sombra.</summary>
    /// <summary xml:lang="zh">是否使用可见光束的雾（体积雾）。沿视线步进，绘制阴影内外的明暗差。</summary>
    /// <summary xml:lang="ko">빛줄기가 보이는 안개(볼류메트릭 포그)로 할지 여부. 시선을 따라가며 그림자 안팎의 밝기 차이를 그립니다.</summary>
    /// <name ja="体積の霧" en="Volumetric fog" es="Niebla volumétrica" zh="体积雾" ko="볼류메트릭 포그"/>
    public bool Volumetric=false;
    /// <summary>光の筋をたどる距離（m）。</summary>
    /// <summary xml:lang="en">Distance over which light shafts are traced (m).</summary>
    /// <summary xml:lang="es">Distancia en la que se trazan los haces (m).</summary>
    /// <summary xml:lang="zh">追踪光束的距离（米）。</summary>
    /// <summary xml:lang="ko">빛줄기를 추적하는 거리(m).</summary>
    /// <name ja="体積の霧の距離" en="Volumetric distance" es="Distancia volumétrica" zh="体积雾距离" ko="볼류메트릭 거리"/>
    public float VolumetricDistanceMeters=80f;
    /// <summary>光が前へ散る度合い（-0.9～0.9）。大きいほど、光の方を見たときに明るい。</summary>
    /// <summary xml:lang="en">How much light scatters forward (-0.9 to 0.9). Larger is brighter when looking toward the light.</summary>
    /// <summary xml:lang="es">Cuánto se dispersa la luz hacia delante (-0,9 a 0,9). Mayor = más brillo al mirar hacia la luz.</summary>
    /// <summary xml:lang="zh">光向前散射的程度（-0.9～0.9）。越大，朝光源看时越亮。</summary>
    /// <summary xml:lang="ko">빛이 앞으로 산란하는 정도(-0.9~0.9). 클수록 빛 쪽을 볼 때 밝습니다.</summary>
    /// <name ja="前方への散り方" en="Scattering distribution" es="Distribución de dispersión" zh="散射分布" ko="산란 분포"/>
    public float VolumetricScatteringDistribution=0.2f;
    /// <summary>光の筋の濃さの倍率。</summary>
    /// <summary xml:lang="en">Density multiplier of light shafts.</summary>
    /// <summary xml:lang="es">Multiplicador de densidad de los haces de luz.</summary>
    /// <summary xml:lang="zh">光束浓度倍率。</summary>
    /// <summary xml:lang="ko">빛줄기 농도의 배율.</summary>
    /// <name ja="光の筋の濃さ" en="Extinction scale" es="Escala de extinción" zh="消光比例" ko="소광 스케일"/>
    public float VolumetricExtinctionScale=1f;
    /// <summary>光の筋をたどる範囲の中で、霧の粒が光をはね返す割合（赤）。0 は光を吸うだけの黒い霧、1 は白い霧。</summary>
    /// <summary xml:lang="en">Fraction of light the fog particles bounce within the traced range (red). 0 is black fog that only absorbs; 1 is white fog.</summary>
    /// <summary xml:lang="es">Fracción de luz que rebotan las partículas en el rango trazado (rojo). 0 es niebla negra que solo absorbe; 1, niebla blanca.</summary>
    /// <summary xml:lang="zh">追踪范围内雾粒子反射光的比例（红）。0 为只吸收光的黑雾，1 为白雾。</summary>
    /// <summary xml:lang="ko">추적 범위에서 안개 입자가 빛을 되튕기는 비율(빨강). 0은 흡수만 하는 검은 안개, 1은 흰 안개.</summary>
    /// <name ja="霧の反射率（赤）" en="Volumetric albedo R" es="Albedo volumétrico R" zh="体积反照率 R" ko="볼류메트릭 알베도 R"/>
    public float VolumetricAlbedoR=1f;
    /// <summary>同じ割合（緑）。</summary>
    /// <summary xml:lang="en">Same fraction (green).</summary>
    /// <summary xml:lang="es">La misma fracción (verde).</summary>
    /// <summary xml:lang="zh">同一比例（绿）。</summary>
    /// <summary xml:lang="ko">같은 비율(초록).</summary>
    /// <name ja="霧の反射率（緑）" en="Volumetric albedo G" es="Albedo volumétrico G" zh="体积反照率 G" ko="볼류메트릭 알베도 G"/>
    public float VolumetricAlbedoG=1f;
    /// <summary>同じ割合（青）。</summary>
    /// <summary xml:lang="en">Same fraction (blue).</summary>
    /// <summary xml:lang="es">La misma fracción (azul).</summary>
    /// <summary xml:lang="zh">同一比例（蓝）。</summary>
    /// <summary xml:lang="ko">같은 비율(파랑).</summary>
    /// <name ja="霧の反射率（青）" en="Volumetric albedo B" es="Albedo volumétrico B" zh="体积反照率 B" ko="볼류메트릭 알베도 B"/>
    public float VolumetricAlbedoB=1f;
}
/// <summary>
/// 動的な拡散グローバルイルミネーションのプローブボリューム（ADR-0069）。EntityのTransform位置を中心とする軸平行ボックスで、回転とスケールは無視する。
/// ボックス内に規則的な格子状でプローブを配置し、照明を反映したStageパイプラインでラウンドロビン方式に再撮影する。
/// そのため数フレームかけて、間接光が太陽、空、移動オブジェクトに追従する。ボックス外の面にはスカイライトを使う。
/// </summary>
/// <name ja="大域照明ボリューム" en="Global illumination volume" es="Volumen de iluminación global" zh="全局光照体积" ko="글로벌 일루미네이션 볼륨"/>
[SceneComponentOrder(SceneComponentCategory.LightingEnvironment,64)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/GlobalIlluminationVolume.svg")]
public struct GlobalIlluminationVolume(){
    /// <name ja="半分の大きさ X" en="Half extent X" es="Semiextensión X" zh="半尺寸 X" ko="절반 크기 X"/>
    public float HalfExtentX=16f;
    /// <name ja="半分の大きさ Y" en="Half extent Y" es="Semiextensión Y" zh="半尺寸 Y" ko="절반 크기 Y"/>
    public float HalfExtentY=4f;
    /// <name ja="半分の大きさ Z" en="Half extent Z" es="Semiextensión Z" zh="半尺寸 Z" ko="절반 크기 Z"/>
    public float HalfExtentZ=16f;
    /// <summary>プローブ間の目標距離（m）。格子はボックス全体にちょうど収まる。</summary>
    /// <summary xml:lang="en">Target distance between probes (m). The grid fits the whole box exactly.</summary>
    /// <summary xml:lang="es">Distancia objetivo entre sondas (m). La rejilla ajusta exactamente a la caja.</summary>
    /// <summary xml:lang="zh">探针间的目标距离（米）。网格正好铺满整个盒体。</summary>
    /// <summary xml:lang="ko">프로브 간 목표 거리(m). 격자는 상자 전체에 딱 맞습니다.</summary>
    /// <name ja="プローブの間隔" en="Probe spacing" es="Separación de sondas" zh="探针间距" ko="프로브 간격"/>
    public float ProbeSpacingMeters=2.5f;
    /// <summary>毎フレーム再撮影するプローブ数（1～64）。</summary>
    /// <summary xml:lang="en">Number of probes recaptured each frame (1 to 64).</summary>
    /// <summary xml:lang="es">Número de sondas recapturadas por fotograma (1 a 64).</summary>
    /// <summary xml:lang="zh">每帧重新拍摄的探针数（1～64）。</summary>
    /// <summary xml:lang="ko">프레임마다 다시 촬영하는 프로브 수(1~64).</summary>
    /// <name ja="毎コマ撮り直す数" en="Probes per frame" es="Sondas por fotograma" zh="每帧探针数" ko="프레임당 프로브 수"/>
    public int ProbesPerFrame=32;
    /// <summary>プローブ更新時に前回の結果を残す重み（0なら置き換え）。</summary>
    /// <summary xml:lang="en">Weight of the previous result kept on probe update (0 replaces).</summary>
    /// <summary xml:lang="es">Peso del resultado anterior al actualizar (0 sustituye).</summary>
    /// <summary xml:lang="zh">探针更新时保留上次结果的权重（0 为直接替换）。</summary>
    /// <summary xml:lang="ko">프로브 갱신 때 이전 결과를 남기는 가중치(0이면 교체).</summary>
    /// <name ja="前回の結果の残し方" en="Hysteresis" es="Histéresis" zh="滞后" ko="히스테리시스"/>
    public float Hysteresis=0.5f;
    /// <name ja="強さ" en="Intensity" es="Intensidad" zh="强度" ko="강도"/>
    public float Intensity=1f;
}
/// <summary>
/// ボリュームクラウド（ADR-0078/M0110）。UnrealのVolumetricCloudコンポーネントと既定クラウドマテリアル
///（<c>m_SimpleVolumetricCloud_Inst</c>）の値を使う（UE 5.8の4つのテンプレートすべてで共通）。
/// 惑星の<see cref="LayerBottomAltitudeKm"/>から雲層上端までの殻を、Hillaire方式で太陽方向へレイマーチし、大気を通した太陽光とスカイライトで照らして空に重ねる。
/// 雲の形状にはエンジン独自のノイズを使う（Unrealでは雲テクスチャを使う）。風で雲を移動させる。
/// </summary>
/// <name ja="体積の雲" en="Volumetric cloud" es="Nube volumétrica" zh="体积云" ko="볼류메트릭 클라우드"/>
[SceneComponentOrder(SceneComponentCategory.LightingEnvironment,65)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/VolumetricCloud.svg")]
public struct VolumetricCloud(){
    /// <summary>地面から雲層下端までの高度（UnrealのLayer Bottom Altitude）。</summary>
    /// <summary xml:lang="en">Altitude from the ground to the bottom of the cloud layer (Unreal Layer Bottom Altitude).</summary>
    /// <summary xml:lang="es">Altitud del suelo a la base de la capa de nubes (Layer Bottom Altitude de Unreal).</summary>
    /// <summary xml:lang="zh">从地面到云层底部的高度（Unreal 的 Layer Bottom Altitude）。</summary>
    /// <summary xml:lang="ko">지면에서 구름층 하단까지의 고도(Unreal의 Layer Bottom Altitude).</summary>
    /// <name ja="雲層の下端の高度" en="Layer bottom altitude" es="Altitud base de la capa" zh="云层底部高度" ko="레이어 하단 고도"/>
    public float LayerBottomAltitudeKm=5f;
    /// <summary>雲層の厚み（UnrealのLayer Height）。</summary>
    /// <summary xml:lang="en">Thickness of the cloud layer (Unreal Layer Height).</summary>
    /// <summary xml:lang="es">Grosor de la capa de nubes (Layer Height de Unreal).</summary>
    /// <summary xml:lang="zh">云层厚度（Unreal 的 Layer Height）。</summary>
    /// <summary xml:lang="ko">구름층의 두께(Unreal의 Layer Height).</summary>
    /// <name ja="雲層の厚み" en="Layer height" es="Altura de la capa" zh="云层高度" ko="레이어 높이"/>
    public float LayerHeightKm=10f;
    /// <summary>視線レイに沿ってこの距離より遠くから始まる雲層はトレースしない（UnrealのTracing Start Max Distance）。</summary>
    /// <summary xml:lang="en">Cloud layers starting farther along the view ray than this are not traced (Unreal Tracing Start Max Distance).</summary>
    /// <summary xml:lang="es">No se trazan capas que empiecen más lejos que esto en el rayo de vista (Tracing Start Max Distance de Unreal).</summary>
    /// <summary xml:lang="zh">沿视线起点超过此距离的云层不追踪（Unreal 的 Tracing Start Max Distance）。</summary>
    /// <summary xml:lang="ko">시선 레이에서 이 거리보다 멀리 시작하는 구름층은 트레이스하지 않습니다(Unreal의 Tracing Start Max Distance).</summary>
    /// <name ja="トレース開始の上限距離" en="Tracing start max distance" es="Distancia máxima de inicio de traza" zh="追踪起始最大距离" ko="트레이스 시작 최대 거리"/>
    public float TracingStartMaxDistanceKm=350f;
    /// <summary>視線レイが雲層内でトレースされる最長距離（UnrealのTracing Max Distance）。</summary>
    /// <summary xml:lang="en">Maximum distance traced inside the cloud layer along the view ray (Unreal Tracing Max Distance).</summary>
    /// <summary xml:lang="es">Distancia máxima trazada dentro de la capa (Tracing Max Distance de Unreal).</summary>
    /// <summary xml:lang="zh">视线在云层内追踪的最长距离（Unreal 的 Tracing Max Distance）。</summary>
    /// <summary xml:lang="ko">시선 레이가 구름층 안에서 트레이스되는 최대 거리(Unreal의 Tracing Max Distance).</summary>
    /// <name ja="トレースの最長距離" en="Tracing max distance" es="Distancia máxima de traza" zh="追踪最大距离" ko="트레이스 최대 거리"/>
    public float TracingMaxDistanceKm=50f;
    /// <summary>最も密度の高い雲の1メートルあたりの消散係数（マテリアルのCloud_GlobalDensity）。</summary>
    /// <summary xml:lang="en">Extinction coefficient per meter of the densest cloud (material Cloud_GlobalDensity).</summary>
    /// <summary xml:lang="es">Coeficiente de extinción por metro de la nube más densa (Cloud_GlobalDensity del material).</summary>
    /// <summary xml:lang="zh">最浓云每米的消光系数（材质的 Cloud_GlobalDensity）。</summary>
    /// <summary xml:lang="ko">가장 짙은 구름의 1m당 소광 계수(머티리얼의 Cloud_GlobalDensity).</summary>
    /// <name ja="雲の濃さ" en="Density" es="Densidad" zh="密度" ko="밀도"/>
    public float Density=0.008f;
    /// <summary>空のどれだけを覆うかを調整する。0で約半分、負の値でそれより少なくなる（マテリアルのCloud_GlobalCoverage）。</summary>
    /// <summary xml:lang="en">Adjusts how much of the sky is covered. About half at 0; negative values give less (material Cloud_GlobalCoverage).</summary>
    /// <summary xml:lang="es">Ajusta cuánto cielo se cubre. Con 0, casi la mitad; negativo, menos (Cloud_GlobalCoverage del material).</summary>
    /// <summary xml:lang="zh">调整覆盖天空的程度。0 时约一半，负值更少（材质的 Cloud_GlobalCoverage）。</summary>
    /// <summary xml:lang="ko">하늘을 덮는 정도를 조정합니다. 0이면 약 절반, 음수면 더 적습니다(머티리얼의 Cloud_GlobalCoverage).</summary>
    /// <name ja="雲の量" en="Coverage" es="Cobertura" zh="覆盖率" ko="커버리지"/>
    public float Coverage=-0.2f;
    /// <summary>雲の配置パターンの大きさ（マテリアルのLayout_CloudGlobalScale）。</summary>
    /// <summary xml:lang="en">Size of the cloud placement pattern (material Layout_CloudGlobalScale).</summary>
    /// <summary xml:lang="es">Tamaño del patrón de colocación de nubes (Layout_CloudGlobalScale del material).</summary>
    /// <summary xml:lang="zh">云分布图案的大小（材质的 Layout_CloudGlobalScale）。</summary>
    /// <summary xml:lang="ko">구름 배치 패턴의 크기(머티리얼의 Layout_CloudGlobalScale).</summary>
    /// <name ja="雲の配置の大きさ" en="Layout scale" es="Escala de disposición" zh="布局缩放" ko="레이아웃 스케일"/>
    public float LayoutScaleKm=256f;
    /// <summary>単一散乱アルベド（マテリアルのCloud_AlbedoColor）。</summary>
    /// <summary xml:lang="en">Single scattering albedo (material Cloud_AlbedoColor).</summary>
    /// <summary xml:lang="es">Albedo de dispersión simple (Cloud_AlbedoColor del material).</summary>
    /// <summary xml:lang="zh">单次散射反照率（材质的 Cloud_AlbedoColor）。</summary>
    /// <summary xml:lang="ko">단일 산란 알베도(머티리얼의 Cloud_AlbedoColor).</summary>
    /// <name ja="雲の反射率（赤）" en="Albedo R" es="Albedo R" zh="反照率 R" ko="알베도 R"/>
    public float AlbedoR=0.98f;
    /// <name ja="雲の反射率（緑）" en="Albedo G" es="Albedo G" zh="反照率 G" ko="알베도 G"/>
    public float AlbedoG=0.98f;
    /// <name ja="雲の反射率（青）" en="Albedo B" es="Albedo B" zh="反照率 B" ko="알베도 B"/>
    public float AlbedoB=0.98f;
    /// <summary>二重ローブのHenyey-Greenstein位相関数。2つの異方性と、2つ目へ混ぜる割合を表す（マテリアルのPhase_Controls）。</summary>
    /// <summary xml:lang="en">Dual-lobe Henyey-Greenstein phase function: two anisotropies and the blend fraction toward the second (material Phase_Controls).</summary>
    /// <summary xml:lang="es">Función de fase de Henyey-Greenstein de dos lóbulos: dos anisotropías y la mezcla hacia la segunda (Phase_Controls del material).</summary>
    /// <summary xml:lang="zh">双瓣 Henyey-Greenstein 相位函数：两个各向异性及向第二个混合的比例（材质的 Phase_Controls）。</summary>
    /// <summary xml:lang="ko">이중 로브 Henyey-Greenstein 위상 함수. 두 비등방성과 두 번째로 섞는 비율(머티리얼의 Phase_Controls).</summary>
    /// <name ja="散り方の偏り 1" en="Phase G" es="Fase G" zh="相位 G" ko="위상 G"/>
    public float PhaseG=0.8f;
    /// <name ja="散り方の偏り 2" en="Phase G2" es="Fase G2" zh="相位 G2" ko="위상 G2"/>
    public float PhaseG2=0.166667f;
    /// <name ja="2 つ目を混ぜる割合" en="Phase blend" es="Mezcla de fase" zh="相位混合" ko="위상 블렌드"/>
    public float PhaseBlend=0.575f;
    /// <summary>Hillaireの多重散乱近似のオクターブごとの寄与、遮蔽、異方性係数（マテリアルのMultiscatter_Controls）。</summary>
    /// <summary xml:lang="en">Per-octave contribution, occlusion and eccentricity of Hillaire's multiple scattering approximation (material Multiscatter_Controls).</summary>
    /// <summary xml:lang="es">Aporte, oclusión y excentricidad por octava de la aproximación de dispersión múltiple de Hillaire (Multiscatter_Controls del material).</summary>
    /// <summary xml:lang="zh">Hillaire 多重散射近似每个倍频的贡献、遮蔽和偏心系数（材质的 Multiscatter_Controls）。</summary>
    /// <summary xml:lang="ko">Hillaire 다중 산란 근사의 옥타브별 기여, 차폐, 이심률 계수(머티리얼의 Multiscatter_Controls).</summary>
    /// <name ja="多重散乱の寄与" en="Multi-scattering contribution" es="Aporte de dispersión múltiple" zh="多重散射贡献" ko="다중 산란 기여"/>
    public float MultiScatteringContribution=0.666667f;
    /// <name ja="多重散乱の遮蔽" en="Multi-scattering occlusion" es="Oclusión de dispersión múltiple" zh="多重散射遮蔽" ko="다중 산란 차폐"/>
    public float MultiScatteringOcclusion=0.25f;
    /// <name ja="多重散乱の偏り" en="Multi-scattering eccentricity" es="Excentricidad de dispersión múltiple" zh="多重散射偏心度" ko="다중 산란 이심률"/>
    public float MultiScatteringEccentricity=0.18f;
    /// <summary>雲層の下端でスカイライトをどれだけ減光するか（UnrealのSky Light Cloud Bottom Occlusion）。</summary>
    /// <summary xml:lang="en">How much sky light is dimmed at the bottom of the cloud layer (Unreal Sky Light Cloud Bottom Occlusion).</summary>
    /// <summary xml:lang="es">Cuánto se atenúa la luz del cielo en la base de la capa (Sky Light Cloud Bottom Occlusion de Unreal).</summary>
    /// <summary xml:lang="zh">在云层底部将天空光减弱多少（Unreal 的 Sky Light Cloud Bottom Occlusion）。</summary>
    /// <summary xml:lang="ko">구름층 하단에서 스카이라이트를 얼마나 감광할지(Unreal의 Sky Light Cloud Bottom Occlusion).</summary>
    /// <name ja="雲底の空の光の遮り" en="Sky light cloud bottom occlusion" es="Oclusión de luz cenital en la base" zh="云底天空光遮蔽" ko="구름 하단 스카이라이트 차폐"/>
    public float SkyLightCloudBottomOcclusion=0.5f;
    /// <summary>視線レイの透過率がこの値を下回るとトレースを終了する（UnrealのStop Tracing Transmittance Threshold）。</summary>
    /// <summary xml:lang="en">Tracing ends when view ray transmittance drops below this (Unreal Stop Tracing Transmittance Threshold).</summary>
    /// <summary xml:lang="es">La traza termina cuando la transmitancia cae por debajo de este valor (Stop Tracing Transmittance Threshold de Unreal).</summary>
    /// <summary xml:lang="zh">视线透射率低于此值时停止追踪（Unreal 的 Stop Tracing Transmittance Threshold）。</summary>
    /// <summary xml:lang="ko">시선 레이의 투과율이 이 값 아래면 트레이스를 끝냅니다(Unreal의 Stop Tracing Transmittance Threshold).</summary>
    /// <name ja="トレースを打ち切る透過率" en="Stop tracing transmittance" es="Transmitancia de parada" zh="停止追踪透射率阈值" ko="트레이스 중단 투과율"/>
    public float StopTracingTransmittanceThreshold=0.005f;
    /// <summary>雲を動かす風速。UnrealはLayout_WindControlsで既定の雲をアニメーションさせるが、この速度はエンジン独自の設定。</summary>
    /// <summary xml:lang="en">Wind speed that moves the clouds. Unreal animates the default clouds with Layout_WindControls, but this speed is an engine-specific setting.</summary>
    /// <summary xml:lang="es">Velocidad del viento que mueve las nubes. Unreal anima las nubes con Layout_WindControls, pero este valor es propio del motor.</summary>
    /// <summary xml:lang="zh">推动云的风速。Unreal 用 Layout_WindControls 让默认云运动，而此速度是引擎独有的设置。</summary>
    /// <summary xml:lang="ko">구름을 움직이는 풍속. Unreal은 Layout_WindControls로 기본 구름을 애니메이션하지만 이 속도는 엔진 고유 설정입니다.</summary>
    /// <name ja="風速" en="Wind speed" es="Velocidad del viento" zh="风速" ko="풍속"/>
    public float WindSpeedMetersPerSecond=10f;
    /// <summary>上から見て+Fを基準に時計回りで表した風向（90度は+R）。</summary>
    /// <summary xml:lang="en">Wind direction clockwise from +F seen from above (90 degrees is +R).</summary>
    /// <summary xml:lang="es">Dirección del viento en sentido horario desde +F vista desde arriba (90 grados es +R).</summary>
    /// <summary xml:lang="zh">俯视时以 +F 为基准顺时针表示的风向（90 度为 +R）。</summary>
    /// <summary xml:lang="ko">위에서 볼 때 +F 기준 시계 방향 풍향(90도는 +R).</summary>
    /// <name ja="風向" en="Wind direction" es="Dirección del viento" zh="风向" ko="풍향"/>
    [Angle(AngleUnit.Degrees)]
    public float WindDirectionDegrees=45f;
}
/// <summary>
/// スカイスフィア（ADR-0078/M0110）。Unrealの<c>SM_SkySphere</c>を<c>M_SimpleSkyDome</c>で描画する。
/// 「Is Sky」が有効なUnlitマテリアルで、SkyAtmosphereの視線輝度と太陽円盤を色として使う。
/// エンジンも雲とともに同じ空を描き、スフィアより手前のジオメトリに覆われていない全ピクセルを埋める。
/// つまり、Entity位置から<see cref="RadiusMeters"/>より遠いジオメトリは空に隠れる（Unrealのドームと同じ）。
/// <see cref="SkyAtmosphere"/>がない場合は何も起こらない。Transformの回転とスケールは無視する。
/// </summary>
/// <name ja="空の球" en="Sky sphere" es="Esfera del cielo" zh="天空球" ko="스카이 스피어"/>
[SceneComponentOrder(SceneComponentCategory.LightingEnvironment,66)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/SkySphere.svg")]
public struct SkySphere(){
    /// <summary>スフィアの半径。UnrealのSM_SkySphereは40.96 mで、テンプレートでは400倍に拡大し、16.384 km。</summary>
    /// <summary xml:lang="en">Radius of the sphere. Unreal's SM_SkySphere is 40.96 m, scaled 400 times in the template to 16.384 km.</summary>
    /// <summary xml:lang="es">Radio de la esfera. SM_SkySphere de Unreal mide 40,96 m y en la plantilla se escala 400 veces, a 16,384 km.</summary>
    /// <summary xml:lang="zh">球体半径。Unreal 的 SM_SkySphere 为 40.96 m，模板中放大 400 倍，即 16.384 km。</summary>
    /// <summary xml:lang="ko">스피어의 반경. Unreal의 SM_SkySphere는 40.96 m이며 템플릿에서 400배로 키워 16.384 km.</summary>
    /// <name ja="半径" en="Radius" es="Radio" zh="半径" ko="반경"/>
    public float RadiusMeters=16384f;
}
/// <summary>
/// グローバル距離場（ADR-0078/M0110）。カメラ周囲のシーンの符号付き距離をクリップマップに記録し、毎フレーム更新する。
/// Lumen風の照明（M0111）がレイトレースに使うため、各glTF用にビルドが作成したメッシュ距離場から生成する。
/// Unrealではプロジェクトの「Generate Mesh Distance Fields」が有効な場合に作られる（Lumen用としてテンプレートで有効）。
/// ここではこのコンポーネントを持つレベルに生成する。値はWARP用のエンジン独自設定（Unrealの最初のクリップマップは25 mまで）：
/// <see cref="ClipmapCount"/>レベルにわたり、それぞれ<see cref="Resolution"/>^3ボクセルを配置し、最小レベルのサイズは<see cref="VoxelSizeMeters"/>。
/// これ単体では画面表示に変化を与えない。
/// </summary>
/// <name ja="グローバル距離場" en="Global distance field" es="Campo de distancia global" zh="全局距离场" ko="글로벌 디스턴스 필드"/>
[SceneComponentOrder(SceneComponentCategory.LightingEnvironment,67)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/GlobalDistanceField.svg")]
public struct GlobalDistanceField(){
    /// <summary>最小クリップマップのボクセルサイズ。次のレベルでは2倍ずつ大きくなる。</summary>
    /// <summary xml:lang="en">Voxel size of the smallest clipmap. Doubles at each next level.</summary>
    /// <summary xml:lang="es">Tamaño de vóxel del clipmap más pequeño. Se duplica en cada nivel.</summary>
    /// <summary xml:lang="zh">最小 clipmap 的体素大小。每级翻倍。</summary>
    /// <summary xml:lang="ko">가장 작은 클립맵의 복셀 크기. 다음 레벨마다 2배.</summary>
    /// <name ja="最小のボクセルの大きさ" en="Voxel size" es="Tamaño de vóxel" zh="体素大小" ko="복셀 크기"/>
    public float VoxelSizeMeters=0.5f;
    /// <summary>クリップマップの数（1～4）。</summary>
    /// <summary xml:lang="en">Number of clipmaps (1 to 4).</summary>
    /// <summary xml:lang="es">Número de clipmaps (1 a 4).</summary>
    /// <summary xml:lang="zh">clipmap 数量（1～4）。</summary>
    /// <summary xml:lang="ko">클립맵 수(1~4).</summary>
    /// <name ja="クリップマップの数" en="Clipmap count" es="Número de clipmaps" zh="Clipmap 数量" ko="클립맵 수"/>
    public int ClipmapCount=4;
    /// <summary>各クリップマップの1辺あたりのボクセル数（16～128、8の倍数）。</summary>
    /// <summary xml:lang="en">Number of voxels per side of each clipmap (16 to 128, multiple of 8).</summary>
    /// <summary xml:lang="es">Vóxeles por lado de cada clipmap (16 a 128, múltiplo de 8).</summary>
    /// <summary xml:lang="zh">每个 clipmap 每边的体素数（16～128，8 的倍数）。</summary>
    /// <summary xml:lang="ko">각 클립맵 한 변의 복셀 수(16~128, 8의 배수).</summary>
    /// <name ja="1 辺のボクセル数" en="Resolution" es="Resolución" zh="分辨率" ko="해상도"/>
    public int Resolution=64;
}
