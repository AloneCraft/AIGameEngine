using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Entities;
using AIGameEngine.Rendering;
using AIGameEngine.Rendering.Pipeline;
using AIGameEngine.ShaderArtifacts;
namespace AIGameEngine.Runtime.Windows;
/// <summary>表面を、奥の絵とどう重ねるか。</summary>
public enum SurfaceBlend{
    /// <summary>不透明。</summary>
    /// <name ja="不透明" en="Opaque" es="Opaco" zh="不透明" ko="오파크"/>
    Opaque,
    /// <summary>色の画像の透明な所を抜く。影も抜ける。</summary>
    /// <name ja="マスク" en="Masked" es="Enmascarado" zh="已遮罩" ko="마스크"/>
    Masked,
    /// <summary>奥が透ける。影は落とさず、周りも照らさない。</summary>
    /// <name ja="半透明" en="Translucent" es="Translúcido" zh="半透明" ko="반투명"/>
    Translucent,
    /// <summary>物の形の代わりに、物を包む箱の中にある表面へ絵を貼る。箱の +U の側から下へ向けて写す。基本形状の Cube に付けて使う。</summary>
    /// <name ja="デカール" en="Decal" es="Calcomanía" zh="贴花" ko="데칼"/>
    Decal,
}
/// <summary>
/// 描く物の表面の性質。基本形状にも、読み込んだメッシュや骨のあるメッシュにも付けられ、元の材質の代わりに使う。
/// 値はいつ変えてもよく、次のフレームから見た目が変わる。画像は PNG などの素材のパスで、空なら使わない。
/// <c>capture:名前</c> と書くと、その名前の <see cref="SceneCapture"/> が描いた絵になる。
/// 部品を外しても、元の材質には戻らない。
/// </summary>
/// <name ja="表面の材質" en="Surface material" es="Material de superficie" zh="表面材质" ko="표면 머티리얼"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,2)]
public struct SurfaceMaterial(){
    /// <name ja="合成のしかた" en="Blend mode" es="Modo de fusión" zh="混合模式" ko="블렌드 모드"/>
    public SurfaceBlend Blend=SurfaceBlend.Opaque;
    /// <summary>裏からも見えるか。無効なら、裏を向いた面を描かない。</summary>
    /// <summary xml:lang="en">Whether it is visible from the back. When disabled, back faces are not drawn.</summary>
    /// <summary xml:lang="es">Si se ve desde atrás. Desactivado, no se dibujan las caras traseras.</summary>
    /// <summary xml:lang="zh">是否从背面也可见。禁用时不绘制背面。</summary>
    /// <summary xml:lang="ko">뒤에서도 보이는지 여부. 끄면 뒤를 향한 면을 그리지 않습니다.</summary>
    /// <name ja="両面" en="Two sided" es="Dos caras" zh="双面" ko="양면"/>
    public bool TwoSided=false;
    /// <summary>表面の色（リニア RGB、0〜1）。色の画像があれば掛け合わせる。</summary>
    /// <summary xml:lang="en">Surface color (linear RGB, 0 to 1). Multiplied by the color map if present.</summary>
    /// <summary xml:lang="es">Color de la superficie (RGB lineal, 0 a 1). Se multiplica por el mapa de color si existe.</summary>
    /// <summary xml:lang="zh">表面颜色（线性 RGB，0～1）。有颜色贴图时相乘。</summary>
    /// <summary xml:lang="ko">표면 색(선형 RGB, 0~1). 색 이미지가 있으면 곱합니다.</summary>
    /// <name ja="色 R" en="Color R" es="Color R" zh="颜色 R" ko="색 R"/>
    public float ColorR=0.6f;
    /// <name ja="色 G" en="Color G" es="Color G" zh="颜色 G" ko="색 G"/>
    public float ColorG=0.6f;
    /// <name ja="色 B" en="Color B" es="Color B" zh="颜色 B" ko="색 B"/>
    public float ColorB=0.6f;
    /// <summary>濃さ（0〜1）。半透明とデカールで使う。</summary>
    /// <summary xml:lang="en">Opacity (0 to 1). Used by translucent and decal.</summary>
    /// <summary xml:lang="es">Opacidad (0 a 1). Se usa en translúcido y decal.</summary>
    /// <summary xml:lang="zh">浓度（0～1）。用于半透明和贴花。</summary>
    /// <summary xml:lang="ko">농도(0~1). 반투명과 데칼에서 사용합니다.</summary>
    /// <name ja="不透明度" en="Opacity" es="Opacidad" zh="不透明度" ko="불투명도"/>
    public float Opacity=1f;
    /// <name ja="粗さ" en="Roughness" es="Rugosidad" zh="粗糙度" ko="거칠기"/>
    public float Roughness=0.6f;
    /// <name ja="メタリック" en="Metallic" es="Metálico" zh="金属感" ko="메탈릭"/>
    public float Metallic=0f;
    /// <summary>表面が光る強さ（リニア RGB、cd/m²）。</summary>
    /// <summary xml:lang="en">Strength of surface emission (linear RGB, cd/m²).</summary>
    /// <summary xml:lang="es">Intensidad de emisión de la superficie (RGB lineal, cd/m²).</summary>
    /// <summary xml:lang="zh">表面发光强度（线性 RGB，cd/m²）。</summary>
    /// <summary xml:lang="ko">표면이 빛나는 세기(선형 RGB, cd/m²).</summary>
    /// <name ja="発光 R" en="Emissive R" es="Emisión R" zh="自发光 R" ko="발광 R"/>
    public float EmissiveR=0f;
    /// <name ja="発光 G" en="Emissive G" es="Emisión G" zh="自发光 G" ko="발광 G"/>
    public float EmissiveG=0f;
    /// <name ja="発光 B" en="Emissive B" es="Emisión B" zh="自发光 B" ko="발광 B"/>
    public float EmissiveB=0f;
    /// <summary>色の画像。透明度は、抜き・半透明・デカールで使う。</summary>
    /// <summary xml:lang="en">Color image. Its alpha is used by masked, translucent and decal.</summary>
    /// <summary xml:lang="es">Imagen de color. La transparencia se usa en recortado, translúcido y decal.</summary>
    /// <summary xml:lang="zh">颜色图像。透明度用于镂空、半透明和贴花。</summary>
    /// <summary xml:lang="ko">색 이미지. 투명도는 마스크·반투명·데칼에서 사용합니다.</summary>
    /// <name ja="色の画像" en="Color map" es="Mapa de color" zh="颜色贴图" ko="컬러 맵"/>
    public string?ColorMap="";
    /// <summary>法線の画像（緑は上向き）。</summary>
    /// <summary xml:lang="en">Normal image (green points up).</summary>
    /// <summary xml:lang="es">Imagen de normales (el verde apunta hacia arriba).</summary>
    /// <summary xml:lang="zh">法线图像（绿色朝上）。</summary>
    /// <summary xml:lang="ko">노멀 이미지(녹색이 위 방향).</summary>
    /// <name ja="法線マップ" en="Normal map" es="Mapa de normales" zh="法线贴图" ko="노멀 맵"/>
    public string?NormalMap="";
    /// <summary>粗さ（緑）と金属らしさ（青）の画像。</summary>
    /// <summary xml:lang="en">Image of roughness (green) and metalness (blue).</summary>
    /// <summary xml:lang="es">Imagen de rugosidad (verde) y aspecto metálico (azul).</summary>
    /// <summary xml:lang="zh">粗糙度（绿）和金属感（蓝）的图像。</summary>
    /// <summary xml:lang="ko">거칠기(녹색)와 금속성(파란색) 이미지.</summary>
    /// <name ja="粗さ・金属の画像" en="Roughness-metallic map" es="Mapa rugosidad-metálico" zh="粗糙度金属度贴图" ko="러프니스·메탈릭 맵"/>
    public string?RoughnessMetallicMap="";
    /// <summary>光る色の画像。</summary>
    /// <summary xml:lang="en">Image of the emission color.</summary>
    /// <summary xml:lang="es">Imagen del color emitido.</summary>
    /// <summary xml:lang="zh">发光颜色图像。</summary>
    /// <summary xml:lang="ko">빛나는 색의 이미지.</summary>
    /// <name ja="発光の画像" en="Emissive map" es="Mapa de emisión" zh="自发光贴图" ko="이미시브 맵"/>
    public string?EmissiveMap="";
    /// <summary>画像を繰り返す回数と、ずらす量。ずらす量を毎フレーム変えると、模様が流れる。</summary>
    /// <summary xml:lang="en">Number of times the image repeats, and the offset. Changing the offset every frame makes the pattern flow.</summary>
    /// <summary xml:lang="es">Veces que se repite la imagen y desplazamiento. Cambiar el desplazamiento cada fotograma hace fluir el dibujo.</summary>
    /// <summary xml:lang="zh">图像重复次数和偏移量。每帧改变偏移量，图案就会流动。</summary>
    /// <summary xml:lang="ko">이미지 반복 횟수와 밀어 주는 양. 매 프레임 밀어 주는 양을 바꾸면 무늬가 흐릅니다.</summary>
    /// <name ja="繰り返し U" en="Tiling U" es="Mosaico U" zh="平铺 U" ko="타일링 U"/>
    public float TileU=1f;
    /// <name ja="繰り返し V" en="Tiling V" es="Mosaico V" zh="平铺 V" ko="타일링 V"/>
    public float TileV=1f;
    /// <name ja="ずらし U" en="Offset U" es="Desplazamiento U" zh="偏移 U" ko="오프셋 U"/>
    public float OffsetU=0f;
    /// <name ja="ずらし V" en="Offset V" es="Desplazamiento V" zh="偏移 V" ko="오프셋 V"/>
    public float OffsetV=0f;
    /// <summary>抜くかどうかを決める透明度。これより小さい所を抜く。</summary>
    /// <summary xml:lang="en">Opacity that decides cutout. Parts below it are cut out.</summary>
    /// <summary xml:lang="es">Transparencia que decide el recorte. Se recortan las zonas por debajo.</summary>
    /// <summary xml:lang="zh">决定镂空的透明度。低于该值的部分被镂空。</summary>
    /// <summary xml:lang="ko">잘라낼지 정하는 투명도. 이보다 작은 곳을 잘라냅니다.</summary>
    /// <name ja="抜きのしきい値" en="Mask threshold" es="Umbral de máscara" zh="蒙版阈值" ko="마스크 임계값"/>
    public float MaskThreshold=0.5f;
    /// <summary>奥の絵が曲がって見える強さ[m]。半透明で使う。</summary>
    /// <summary xml:lang="en">Strength of the distortion of the picture behind [m]. Used by translucent.</summary>
    /// <summary xml:lang="es">Intensidad con la que se curva la imagen del fondo [m]. Se usa en translúcido.</summary>
    /// <summary xml:lang="zh">后方画面扭曲的强度 [m]。用于半透明。</summary>
    /// <summary xml:lang="ko">뒤쪽 그림이 휘어 보이는 강도[m]. 반투명에서 사용합니다.</summary>
    /// <name ja="屈折の強さ" en="Refraction" es="Refracción" zh="折射" ko="굴절"/>
    public float Refraction=0f;
    /// <summary>高さの画像（明るいほど高い）と、彫り込む深さ[m]。</summary>
    /// <summary xml:lang="en">Height image (brighter is higher) and carving depth [m].</summary>
    /// <summary xml:lang="es">Imagen de altura (más claro es más alto) y profundidad de tallado [m].</summary>
    /// <summary xml:lang="zh">高度图像（越亮越高）和刻入深度 [m]。</summary>
    /// <summary xml:lang="ko">높이 이미지(밝을수록 높음)와 파 들어가는 깊이[m].</summary>
    /// <name ja="高さの画像" en="Height map" es="Mapa de altura" zh="高度贴图" ko="하이트 맵"/>
    public string?HeightMap="";
    /// <name ja="彫り込みの深さ" en="Height depth" es="Profundidad de relieve" zh="高度深度" ko="높이 깊이"/>
    public float HeightDepth=0f;
    /// <summary>上に塗った透明な膜の強さ（0〜1）と、膜の粗さ。車の塗装など。</summary>
    /// <summary xml:lang="en">Strength of a transparent film coated on top (0 to 1) and its roughness. Car paint, etc.</summary>
    /// <summary xml:lang="es">Intensidad de una capa transparente aplicada encima (0 a 1) y su rugosidad. Pintura de coche, etc.</summary>
    /// <summary xml:lang="zh">表面透明涂层的强度（0～1）和粗糙度。例如汽车漆。</summary>
    /// <summary xml:lang="ko">위에 칠한 투명 막의 강도(0~1)와 막의 거칠기. 자동차 도장 등.</summary>
    /// <name ja="クリアコート" en="Clear coat" es="Barniz" zh="清漆" ko="클리어 코트"/>
    public float ClearCoat=0f;
    /// <name ja="コートの粗さ" en="Clear coat roughness" es="Rugosidad del barniz" zh="清漆粗糙度" ko="클리어 코트 거칠기"/>
    public float ClearCoatRoughness=0.05f;
    /// <summary>光が中へ入って明暗の境から回り込む幅（0〜1）と、回り込む光の色。皮膚やろうなど。</summary>
    /// <summary xml:lang="en">Width by which light enters and wraps past the light-shadow boundary (0 to 1), and the color of that light. Skin, wax, etc.</summary>
    /// <summary xml:lang="es">Anchura con la que la luz penetra y rebasa el límite de sombra (0 a 1), y color de esa luz. Piel, cera, etc.</summary>
    /// <summary xml:lang="zh">光进入内部后越过明暗交界的宽度（0～1）以及该光的颜色。例如皮肤、蜡。</summary>
    /// <summary xml:lang="ko">빛이 안으로 들어가 명암 경계를 넘어 도는 폭(0~1)과 그 빛의 색. 피부나 밀랍 등.</summary>
    /// <name ja="回り込む幅" en="Subsurface scattering" es="Dispersión subsuperficial" zh="次表面散射" ko="표면하 산란"/>
    public float Scattering=0f;
    /// <name ja="回り込む色 R" en="Scatter color R" es="Color de dispersión R" zh="散射颜色 R" ko="산란 색 R"/>
    public float ScatterR=1f;
    /// <name ja="回り込む色 G" en="Scatter color G" es="Color de dispersión G" zh="散射颜色 G" ko="산란 색 G"/>
    public float ScatterG=0.35f;
    /// <name ja="回り込む色 B" en="Scatter color B" es="Color de dispersión B" zh="散射颜色 B" ko="산란 색 B"/>
    public float ScatterB=0.2f;
    /// <summary>2 つ目の層の量（0〜1）。雪・砂ぼこり・こけなど。</summary>
    /// <summary xml:lang="en">Amount of the second layer (0 to 1). Snow, dust, moss, etc.</summary>
    /// <summary xml:lang="es">Cantidad de la segunda capa (0 a 1). Nieve, polvo, musgo, etc.</summary>
    /// <summary xml:lang="zh">第二层的量（0～1）。例如雪、沙尘、苔藓。</summary>
    /// <summary xml:lang="ko">두 번째 층의 양(0~1). 눈·먼지·이끼 등.</summary>
    /// <name ja="2 層目の量" en="Layer amount" es="Cantidad de capa" zh="层用量" ko="레이어 양"/>
    public float LayerAmount=0f;
    /// <summary>層を上向きの面だけにのせる度合い（0 なら向きを見ない。1 なら横向きの面までのる）。</summary>
    /// <summary xml:lang="en">How strictly the layer sits only on upward faces (0 ignores direction; 1 reaches even sideways faces).</summary>
    /// <summary xml:lang="es">Grado en que la capa se limita a caras hacia arriba (0 ignora la orientación; 1 llega incluso a las caras laterales).</summary>
    /// <summary xml:lang="zh">层只覆盖朝上表面的程度（0 不考虑朝向。1 则侧面也会覆盖）。</summary>
    /// <summary xml:lang="ko">층을 위를 향한 면에만 얹는 정도(0이면 방향을 보지 않음. 1이면 옆을 향한 면까지 얹힘).</summary>
    /// <name ja="上向き限定の度合い" en="Layer slope" es="Pendiente de capa" zh="层坡度" ko="레이어 경사"/>
    public float LayerSlope=0f;
    /// <summary>層の境のぼかし。</summary>
    /// <summary xml:lang="en">Softness of the layer boundary.</summary>
    /// <summary xml:lang="es">Difuminado del borde de la capa.</summary>
    /// <summary xml:lang="zh">层边界的模糊。</summary>
    /// <summary xml:lang="ko">층 경계의 흐림.</summary>
    /// <name ja="層の境のぼかし" en="Layer softness" es="Suavidad de capa" zh="层边缘柔和度" ko="레이어 경계 부드러움"/>
    public float LayerSoftness=0.1f;
    /// <summary>層がのりやすい所ほど明るい画像。</summary>
    /// <summary xml:lang="en">Image that is brighter where the layer settles more easily.</summary>
    /// <summary xml:lang="es">Imagen más clara donde la capa se deposita con más facilidad.</summary>
    /// <summary xml:lang="zh">层越容易附着处越亮的图像。</summary>
    /// <summary xml:lang="ko">층이 잘 얹히는 곳일수록 밝은 이미지.</summary>
    /// <name ja="層の画像" en="Layer map" es="Mapa de capa" zh="层贴图" ko="레이어 맵"/>
    public string?LayerMap="";
    /// <name ja="層の色 R" en="Layer color R" es="Color de capa R" zh="层颜色 R" ko="레이어 색 R"/>
    public float LayerR=0.9f;
    /// <name ja="層の色 G" en="Layer color G" es="Color de capa G" zh="层颜色 G" ko="레이어 색 G"/>
    public float LayerG=0.92f;
    /// <name ja="層の色 B" en="Layer color B" es="Color de capa B" zh="层颜色 B" ko="레이어 색 B"/>
    public float LayerB=0.95f;
    /// <name ja="層の粗さ" en="Layer roughness" es="Rugosidad de capa" zh="层粗糙度" ko="레이어 거칠기"/>
    public float LayerRoughness=0.8f;
    /// <name ja="層のメタリック" en="Layer metallic" es="Metálico de capa" zh="层金属感" ko="레이어 메탈릭"/>
    public float LayerMetallic=0f;
    /// <summary>影を段で塗り分ける（アニメ調）。使うと、粗さ、金属らしさ、クリアコート、回り込む光は効かない。</summary>
    /// <summary xml:lang="en">Paints shadows in steps (anime style). When used, roughness, metalness, clear coat and wrapping light have no effect.</summary>
    /// <summary xml:lang="es">Pinta las sombras por niveles (estilo anime). Al usarlo no tienen efecto la rugosidad, el aspecto metálico, el barniz ni la dispersión.</summary>
    /// <summary xml:lang="zh">将阴影分级涂色（动画风格）。启用后，粗糙度、金属感、清漆、次表面散射不起作用。</summary>
    /// <summary xml:lang="ko">그림자를 단계로 나눠 칠합니다(애니메이션풍). 사용하면 거칠기, 금속성, 클리어 코트, 돌아드는 빛은 적용되지 않습니다.</summary>
    /// <name ja="トゥーン" en="Toon" es="Toon" zh="卡通渲染" ko="툰"/>
    public bool Toon=false;
    /// <summary>明るい所と影の境目（0〜1）。0 なら光の真横まで明るく、大きいほど影が広がる。</summary>
    /// <summary xml:lang="en">Boundary between lit and shadowed areas (0 to 1). At 0 it is lit up to right beside the light; larger values widen the shadow.</summary>
    /// <summary xml:lang="es">Límite entre luz y sombra (0 a 1). Con 0 hay luz hasta justo de lado; cuanto mayor, más se extiende la sombra.</summary>
    /// <summary xml:lang="zh">亮部与阴影的分界（0～1）。为 0 时直到光的正侧面都是亮的，越大阴影越大。</summary>
    /// <summary xml:lang="ko">밝은 곳과 그림자의 경계(0~1). 0이면 빛의 바로 옆까지 밝고, 클수록 그림자가 넓어집니다.</summary>
    /// <name ja="影の境目" en="Shadow edge" es="Borde de sombra" zh="阴影边界" ko="그림자 경계"/>
    public float ToonShadowEdge=0.1f;
    /// <summary>境目のぼかし（0〜1）。小さいほど、くっきり分かれる。</summary>
    /// <summary xml:lang="en">Blur of the boundary (0 to 1). Smaller gives a sharper split.</summary>
    /// <summary xml:lang="es">Difuminado del límite (0 a 1). Cuanto menor, más nítida la separación.</summary>
    /// <summary xml:lang="zh">边界的模糊（0～1）。越小分界越清晰。</summary>
    /// <summary xml:lang="ko">경계의 흐림(0~1). 작을수록 또렷이 나뉩니다.</summary>
    /// <name ja="境目のぼかし" en="Edge blur" es="Difuminado del borde" zh="边界模糊" ko="경계 흐림"/>
    public float ToonBlur=0.02f;
    /// <summary>影の色。光の当たった色に掛ける割合（リニア RGB、0〜1）。</summary>
    /// <summary xml:lang="en">Shadow color. Ratio multiplied onto the lit color (linear RGB, 0 to 1).</summary>
    /// <summary xml:lang="es">Color de la sombra. Proporción que multiplica el color iluminado (RGB lineal, 0 a 1).</summary>
    /// <summary xml:lang="zh">阴影颜色。乘到受光颜色上的比例（线性 RGB，0～1）。</summary>
    /// <summary xml:lang="ko">그림자 색. 빛을 받은 색에 곱하는 비율(선형 RGB, 0~1).</summary>
    /// <name ja="影の色 R" en="Shadow color R" es="Color de sombra R" zh="阴影颜色 R" ko="그림자 색 R"/>
    public float ToonShadowR=0.6f;
    /// <name ja="影の色 G" en="Shadow color G" es="Color de sombra G" zh="阴影颜色 G" ko="그림자 색 G"/>
    public float ToonShadowG=0.55f;
    /// <name ja="影の色 B" en="Shadow color B" es="Color de sombra B" zh="阴影颜色 B" ko="그림자 색 B"/>
    public float ToonShadowB=0.65f;
    /// <summary>2 つ目の濃い影の境目（-1〜1）と色。-1 なら使わない。影の境目より小さくする。</summary>
    /// <summary xml:lang="en">Boundary (-1 to 1) and color of a second, darker shadow. -1 disables it. Make it smaller than the shadow boundary.</summary>
    /// <summary xml:lang="es">Límite (-1 a 1) y color de una segunda sombra más oscura. Con -1 no se usa. Debe ser menor que el límite de sombra.</summary>
    /// <summary xml:lang="zh">第二层深阴影的分界（-1～1）和颜色。-1 表示不使用。应小于阴影分界。</summary>
    /// <summary xml:lang="ko">두 번째 짙은 그림자의 경계(-1~1)와 색. -1이면 쓰지 않습니다. 그림자 경계보다 작게 합니다.</summary>
    /// <name ja="濃い影の境目" en="Deep shadow edge" es="Borde de sombra profunda" zh="深阴影边界" ko="짙은 그림자 경계"/>
    public float ToonDeepEdge=-1f;
    /// <name ja="濃い影の色 R" en="Deep shadow color R" es="Color de sombra profunda R" zh="深阴影颜色 R" ko="짙은 그림자 색 R"/>
    public float ToonDeepR=0.35f;
    /// <name ja="濃い影の色 G" en="Deep shadow color G" es="Color de sombra profunda G" zh="深阴影颜色 G" ko="짙은 그림자 색 G"/>
    public float ToonDeepG=0.3f;
    /// <name ja="濃い影の色 B" en="Deep shadow color B" es="Color de sombra profunda B" zh="深阴影颜色 B" ko="짙은 그림자 색 B"/>
    public float ToonDeepB=0.4f;
    /// <summary>縁の光の幅（0〜1）と色。幅が 0 なら使わない。</summary>
    /// <summary xml:lang="en">Width (0 to 1) and color of the rim light. Width 0 disables it.</summary>
    /// <summary xml:lang="es">Anchura (0 a 1) y color de la luz de borde. Con anchura 0 no se usa.</summary>
    /// <summary xml:lang="zh">边缘光的宽度（0～1）和颜色。宽度为 0 时不使用。</summary>
    /// <summary xml:lang="ko">가장자리 빛의 폭(0~1)과 색. 폭이 0이면 쓰지 않습니다.</summary>
    /// <name ja="縁の光の幅" en="Rim width" es="Ancho de luz de borde" zh="边缘光宽度" ko="림 라이트 폭"/>
    public float ToonRimWidth=0f;
    /// <name ja="縁の光の色 R" en="Rim color R" es="Color de borde R" zh="边缘光颜色 R" ko="림 색 R"/>
    public float ToonRimR=1f;
    /// <name ja="縁の光の色 G" en="Rim color G" es="Color de borde G" zh="边缘光颜色 G" ko="림 색 G"/>
    public float ToonRimG=1f;
    /// <name ja="縁の光の色 B" en="Rim color B" es="Color de borde B" zh="边缘光颜色 B" ko="림 색 B"/>
    public float ToonRimB=1f;
    /// <summary>屋根の下のように、光の側へこの距離[m]進んだ辺りにも光が届かない所では、影の色ではなく、環境の光だけの明るさになる。体の厚みより大きくする。</summary>
    /// <summary xml:lang="en">Where light does not reach even after going this distance [m] toward the light, as under a roof, brightness is only ambient light instead of the shadow color. Make it larger than the body's thickness.</summary>
    /// <summary xml:lang="es">Donde la luz no llega ni avanzando esta distancia [m] hacia la luz, como bajo un techo, el brillo es solo el de la luz ambiental en vez del color de sombra. Hágalo mayor que el grosor del cuerpo.</summary>
    /// <summary xml:lang="zh">像屋顶下方那样，朝光源方向前进此距离 [m] 处仍照不到光的地方，不使用阴影颜色，而只有环境光的亮度。应大于身体厚度。</summary>
    /// <summary xml:lang="ko">지붕 아래처럼 빛 쪽으로 이 거리[m]만큼 나아간 곳에도 빛이 닿지 않는 곳은 그림자 색이 아니라 환경광만의 밝기가 됩니다. 몸의 두께보다 크게 합니다.</summary>
    /// <name ja="遮りを調べる距離" en="Shadow reach" es="Alcance de sombra" zh="阴影检测距离" ko="그림자 도달 거리"/>
    public float ToonShadowReach=2f;
    /// <summary>輪郭線の太さ[m]。0 なら引かない。離れるほど、画面では細くなる。半透明とデカールでは引かない。</summary>
    /// <summary xml:lang="en">Outline width [m]. 0 draws none. It looks thinner on screen with distance. Not drawn for translucent or decal.</summary>
    /// <summary xml:lang="es">Grosor del contorno [m]. Con 0 no se dibuja. Se ve más fino al alejarse. No se dibuja en translúcido ni decal.</summary>
    /// <summary xml:lang="zh">轮廓线宽度 [m]。为 0 时不绘制。距离越远画面上越细。半透明和贴花不绘制。</summary>
    /// <summary xml:lang="ko">외곽선 두께[m]. 0이면 그리지 않습니다. 멀어질수록 화면에서 가늘어집니다. 반투명과 데칼에는 그리지 않습니다.</summary>
    /// <name ja="輪郭線の太さ" en="Outline width" es="Grosor de contorno" zh="轮廓线宽度" ko="외곽선 두께"/>
    public float OutlineWidth=0f;
    /// <summary>輪郭線の、画面での太さの上限[画素]。</summary>
    /// <summary xml:lang="en">Upper limit of outline width on screen [pixels].</summary>
    /// <summary xml:lang="es">Límite del grosor del contorno en pantalla [píxeles].</summary>
    /// <summary xml:lang="zh">轮廓线在画面上的宽度上限 [像素]。</summary>
    /// <summary xml:lang="ko">화면에서 외곽선 두께의 상한[픽셀].</summary>
    /// <name ja="輪郭線の上限" en="Outline max pixels" es="Máximo de píxeles del contorno" zh="轮廓线像素上限" ko="외곽선 최대 픽셀"/>
    public float OutlineMaxPixels=4f;
    /// <summary>輪郭線の色（リニア RGB、0〜1）。届く光に合わせて明るさが変わる。</summary>
    /// <summary xml:lang="en">Outline color (linear RGB, 0 to 1). Its brightness follows the incoming light.</summary>
    /// <summary xml:lang="es">Color del contorno (RGB lineal, 0 a 1). Su brillo varía según la luz recibida.</summary>
    /// <summary xml:lang="zh">轮廓线颜色（线性 RGB，0～1）。亮度随到达的光变化。</summary>
    /// <summary xml:lang="ko">외곽선 색(선형 RGB, 0~1). 닿는 빛에 따라 밝기가 바뀝니다.</summary>
    /// <name ja="輪郭線の色 R" en="Outline color R" es="Color de contorno R" zh="轮廓线颜色 R" ko="외곽선 색 R"/>
    public float OutlineR=0f;
    /// <name ja="輪郭線の色 G" en="Outline color G" es="Color de contorno G" zh="轮廓线颜色 G" ko="외곽선 색 G"/>
    public float OutlineG=0f;
    /// <name ja="輪郭線の色 B" en="Outline color B" es="Color de contorno B" zh="轮廓线颜色 B" ko="외곽선 색 B"/>
    public float OutlineB=0f;
    /// <summary>
    /// 表面を求める計算の素材（<c>名前.cgesurface</c>）。あれば、上の値のうち <see cref="TwoSided"/>、<see cref="MaskThreshold"/>、トゥーン、輪郭線のほかは使わず、
    /// 重ね方も計算のファイルで決まる。
    /// </summary>
    /// <summary xml:lang="en">Asset of the computation that determines the surface (<c>name.cgesurface</c>). If present, of the values above only <see cref="TwoSided"/>, <see cref="MaskThreshold"/>, toon and outline are used, and layering is also decided by the computation file.</summary>
    /// <summary xml:lang="es">Recurso del cálculo que determina la superficie (<c>nombre.cgesurface</c>). Si existe, de los valores anteriores solo se usan <see cref="TwoSided"/>, <see cref="MaskThreshold"/>, toon y contorno, y la superposición también la decide el archivo de cálculo.</summary>
    /// <summary xml:lang="zh">决定表面的计算资产（<c>名称.cgesurface</c>）。指定后，上述值中只使用 <see cref="TwoSided"/>、<see cref="MaskThreshold"/>、卡通渲染和轮廓线，叠加方式也由计算文件决定。</summary>
    /// <summary xml:lang="ko">표면을 구하는 계산 애셋(<c>이름.cgesurface</c>). 있으면 위 값 중 <see cref="TwoSided"/>, <see cref="MaskThreshold"/>, 툰, 외곽선 외에는 쓰지 않으며, 겹치는 방식도 계산 파일에서 정해집니다.</summary>
    /// <name ja="表面の計算" en="Surface program" es="Programa de superficie" zh="表面计算资产" ko="표면 프로그램"/>
    public string?Program="";
    /// <summary>
    /// 計算へ渡す値。<c>名前=1,0.5,0;絵の名前=Assets/絵.png</c> のように <c>;</c> で区切る。書かない値は、計算のファイルの既定値になる。
    /// </summary>
    /// <summary xml:lang="en">Values passed to the computation, separated by <c>;</c> as in <c>name=1,0.5,0;picture name=Assets/picture.png</c>. Values not written take the computation file's defaults.</summary>
    /// <summary xml:lang="es">Valores que se pasan al cálculo, separados por <c>;</c> como <c>nombre=1,0.5,0;nombre de imagen=Assets/imagen.png</c>. Los no indicados toman el valor predeterminado del archivo.</summary>
    /// <summary xml:lang="zh">传给计算的值。像 <c>名称=1,0.5,0;图片名称=Assets/图片.png</c> 这样用 <c>;</c> 分隔。未写的值使用计算文件的默认值。</summary>
    /// <summary xml:lang="ko">계산에 넘기는 값. <c>이름=1,0.5,0;그림 이름=Assets/그림.png</c>처럼 <c>;</c>로 구분합니다. 쓰지 않은 값은 계산 파일의 기본값이 됩니다.</summary>
    /// <name ja="計算へ渡す値" en="Program values" es="Valores del programa" zh="计算参数值" ko="프로그램 값"/>
    public string?ProgramValues="";
    /// <summary>
    /// 半透明とデカールを描く順番。大きいほど後に描き、上に重なる。同じ値なら、半透明は遠い物から描く。デカールは、いつも半透明より先に描く。
    /// <see cref="Program"/> があっても使う。
    /// </summary>
    /// <summary xml:lang="en">Order of drawing translucent and decals. Larger is drawn later and on top. With equal values, translucent is drawn from far to near. Decals are always drawn before translucent. Used even with <see cref="Program"/>.</summary>
    /// <summary xml:lang="es">Orden de dibujo de translúcidos y decals. Los mayores se dibujan después y quedan encima. Con valor igual, los translúcidos se dibujan de lejos a cerca. Los decals siempre antes que los translúcidos. Se usa aunque haya <see cref="Program"/>.</summary>
    /// <summary xml:lang="zh">半透明和贴花的绘制顺序。数值越大越后绘制并叠在上面。数值相同时半透明从远处开始绘制。贴花总是先于半透明绘制。即使有 <see cref="Program"/> 也使用。</summary>
    /// <summary xml:lang="ko">반투명과 데칼을 그리는 순서. 클수록 나중에 그려 위에 겹칩니다. 값이 같으면 반투명은 먼 것부터 그립니다. 데칼은 항상 반투명보다 먼저 그립니다. <see cref="Program"/>이 있어도 사용합니다.</summary>
    /// <name ja="描画の順番" en="Sort order" es="Orden de dibujo" zh="排序顺序" ko="정렬 순서"/>
    public int SortOrder=0;
}
public struct SurfaceMaterialRuntime:IRuntimeComponent<SurfaceMaterial>{
    internal bool Applied;
    internal SurfaceMaterial Shown;
    internal int CaptureVersion;
}
/// <summary><see cref="SurfaceMaterial"/> の画像の読み込み。同じパスの画像は 1 度だけ読む。</summary>
[EngineService]
public sealed class SurfaceTextures{
    private readonly Dictionary<string,RenderTextureResource?>Loaded=new(StringComparer.Ordinal);
    private readonly List<string>DiagnosticList=[];
    /// <summary>画像を読めなかった理由。1 つのパスにつき一度だけ記録する。</summary>
    public IReadOnlyList<string>Diagnostics=>this.DiagnosticList;
    private const string CapturePrefix="capture:";
    private readonly Dictionary<string,SurfaceMaterial?>Surfaces=new(StringComparer.Ordinal);
    /// <summary>材質の素材（<see cref="MeshMaterials"/>）。同じパスは 1 度だけ読む。</summary>
    internal SurfaceMaterial?Surface(string Path){
        if(this.Surfaces.TryGetValue(Path,out var Known)){return Known;}
        SurfaceMaterial?Read=null;
        try{
            Read=MeshMaterials.Read(Path,GameFiles.Read);
        }catch(Exception Error) when(Error is System.Text.Json.JsonException or InvalidDataException or IOException or UnauthorizedAccessException){
            this.DiagnosticList.Add($"The material '{Path}' could not be read: {Error.Message}");
        }
        this.Surfaces.Add(Path,Read);
        return Read;
    }
    /// <summary><see cref="MeshMaterials.Paths"/> の 1 つ分の書き方（素材のパスと、<c>?</c> の後ろの値）を読む。</summary>
    internal SurfaceMaterial?Slot(string Text){
        var Split=Text.IndexOf(MeshMaterials.Override);
        if(Split<0){return this.Surface(Text);}
        if(this.Surface(Text[..Split]) is not{}Surface){return null;}
        // 後に書いた値が優先されるので、素材の値の後ろに足す。
        Surface.ProgramValues=Surface.ProgramValues+";"+Text[(Split+1)..];
        return Surface;
    }
    private readonly Dictionary<string,RenderTextureResource>Captures=new(StringComparer.Ordinal);
    /// <summary>描画先の画像を作るか作り直すたびに増える。材質が、名前から画像を引き直す合図になる。</summary>
    internal int CaptureVersion{get;private set;}
    /// <summary>名前の付いた描画先の画像。大きさが変わったときだけ作り直す。</summary>
    internal RenderTextureResource CaptureTarget(string Name,int Width,int Height){
        if(this.Captures.TryGetValue(Name,out var Known)&&Known.Width==Width&&Known.Height==Height&&!Known.IsHalf){return Known;}
        return this.AddCapture(Name,RenderTextureResource.CreateRenderTarget(Width,Height));
    }
    /// <summary>材質の計算で描く画像（<see cref="SurfaceCanvases"/>）。名前は <see cref="CaptureTarget"/> と分け合う。</summary>
    internal RenderTextureResource CanvasTarget(string Name,int Width,int Height){
        if(this.Captures.TryGetValue(Name,out var Known)&&Known.Width==Width&&Known.Height==Height&&Known.IsHalf){return Known;}
        return this.AddCapture(Name,RenderTextureResource.CreateCanvas(Width,Height));
    }
    private RenderTextureResource AddCapture(string Name,RenderTextureResource Created){
        this.Captures[Name]=Created;
        this.CaptureVersion++;
        return Created;
    }
    /// <summary>使えない素材や頼み方を、1 度だけ記録する。</summary>
    internal void Report(string Message){
        if(!this.DiagnosticList.Contains(Message)){this.DiagnosticList.Add(Message);}
    }
    internal bool UsesCapture(in SurfaceMaterial Value)=>IsCapture(Value.ColorMap)||IsCapture(Value.EmissiveMap)
        ||Value.ProgramValues is{}Values&&Values.Contains("="+CapturePrefix,StringComparison.Ordinal)
        ||!string.IsNullOrEmpty(Value.Program)&&this.LoadProgram(Value.Program)?.Document.Textures.Any(static Texture=>IsCapture(Texture.Path))==true;
    private readonly Dictionary<string,StageMaterialProgram?>Programs=new(StringComparer.Ordinal);
    /// <summary>翻訳を終えた計算。同じパスは 1 度だけ読む。</summary>
    private StageMaterialProgram?LoadProgram(string Path){
        if(this.Programs.TryGetValue(Path,out var Known)){return Known;}
        StageMaterialProgram?Read=null;
        try{
            if(GameFiles.Read(Path) is{}Text&&GameFiles.Read(Path+MaterialProgramDocument.ArtifactSuffix) is{}Bytes){
                using var Stream=new MemoryStream(Bytes);
                if(ShaderArtifactSerializer.TryRead(Stream,ShaderArtifactTargetKind.MaterialProgram,ShaderArtifactAbi.GetHash(ShaderArtifactTargetKind.MaterialProgram),out var Artifact,out var Error)&&Artifact is not null){
                    Read=new(MaterialProgramDocument.Parse(System.Text.Encoding.UTF8.GetString(Text)),Artifact);
                }else{
                    this.DiagnosticList.Add($"The material program '{Path}' could not be read: {Error}");
                }
            }else{
                this.DiagnosticList.Add($"The material program '{Path}' or its compiled file was not found.");
            }
        }catch(Exception Error) when(Error is InvalidDataException or IOException or UnauthorizedAccessException){
            this.DiagnosticList.Add($"The material program '{Path}' could not be read: {Error.Message}");
        }
        this.Programs.Add(Path,Read);
        return Read;
    }
    internal StageMaterialProgramInputs?ProgramInputs(in SurfaceMaterial Value){
        if(string.IsNullOrEmpty(Value.Program)||this.LoadProgram(Value.Program) is not{}Program){return null;}
        var Document=Program.Document;
        var Values=new Vector4[Document.Values.Count];
        for(var Index=0;Index<Values.Length;Index++){Values[Index]=ToRow(Document.Values[Index].Default);}
        var Textures=new RenderTextureResource?[Document.Textures.Count];
        var Replaced=new bool[Textures.Length];
        foreach(var Part in (Value.ProgramValues??string.Empty).AsSpan().Split(';')){
            var Entry=Value.ProgramValues.AsSpan()[Part];
            var Split=Entry.IndexOf('=');
            if(Split<0){continue;}
            var Name=Entry[..Split].Trim();
            var Text=Entry[(Split+1)..].Trim();
            for(var Index=0;Index<Values.Length;Index++){
                if(!Name.SequenceEqual(Document.Values[Index].Name)){continue;}
                try{
                    Values[Index]=ToRow(MaterialProgramDocument.ReadNumbers(Text.ToString()));
                }catch(InvalidDataException Error){
                    this.Report($"The value '{Name}' of the material program '{Value.Program}' is not usable: {Error.Message}");
                }
            }
            for(var Index=0;Index<Textures.Length;Index++){
                if(!Name.SequenceEqual(Document.Textures[Index].Name)){continue;}
                Textures[Index]=this.Load(Text.ToString());
                Replaced[Index]=true;
            }
        }
        for(var Index=0;Index<Textures.Length;Index++){
            if(!Replaced[Index]){Textures[Index]=this.Load(Document.Textures[Index].Path);}
        }
        return new(Program,Values,Textures);
    }
    /// <summary>成分が 1 つだけの値は、4 つの成分すべてに入れる。足りない成分は 0。</summary>
    internal static Vector4 ToRow(float[]Numbers)=>Numbers.Length switch{
        1=>new(Numbers[0]),
        2=>new(Numbers[0],Numbers[1],0f,0f),
        3=>new(Numbers[0],Numbers[1],Numbers[2],0f),
        _=>new(Numbers[0],Numbers[1],Numbers[2],Numbers[3]),
    };
    private static StageSurfaceBlend BlendOf(MaterialProgramBlend Blend)=>Blend switch{
        MaterialProgramBlend.Opaque=>StageSurfaceBlend.Opaque,
        MaterialProgramBlend.Masked=>StageSurfaceBlend.Masked,
        MaterialProgramBlend.Decal=>StageSurfaceBlend.Decal,
        _=>StageSurfaceBlend.Translucent,
    };
    private static bool IsCapture(string?Path)=>Path is not null&&Path.StartsWith(CapturePrefix,StringComparison.Ordinal);
    internal RenderTextureResource?Load(string?Path){
        if(string.IsNullOrEmpty(Path)){return null;}
        if(IsCapture(Path)){return this.Captures.GetValueOrDefault(Path[CapturePrefix.Length..]);}
        if(this.Loaded.TryGetValue(Path,out var Known)){return Known;}
        RenderTextureResource?Texture=null;
        try{
            // ADR-0101 段階1：画像をほどく WIC は Windows にしか無い。ほかの機種では、画像なしの表面になる。
            if(RuntimePlatformRegistry.Current.SupportsImageDecoding){Texture=Decode(Path);}
            Texture?.SetReload(()=>Decode(Path));

            if(Texture is null){this.DiagnosticList.Add($"The surface image '{Path}' was not found or is not an image.");}
        }catch(Exception Error) when(Error is InvalidDataException or IOException or UnauthorizedAccessException){
            this.DiagnosticList.Add($"The surface image '{Path}' could not be read: {Error.Message}");
        }
        this.Loaded.Add(Path,Texture);
        return Texture;
    }
    private static RenderTextureResource?Decode(string Path){
        if(GameFiles.Read(Path) is not{}Bytes){return null;}
        return RuntimePlatformRegistry.Current.DecodeImageOptional(Bytes);
    }

    internal StageMaterialCreateInfo ToStage(in SurfaceMaterial Value){
        var Created=this.ToStageMaterial(in Value);
        if(Value.SortOrder!=0&&Created.Surface is{}Surface){Created=Created with{Surface=Surface with{SortOrder=Value.SortOrder}};}
        if(Created.Surface is{Outline:not null,DrawsOutline:false}){
            this.Report($"The outline of a surface (Blend {Value.Blend}, Program '{Value.Program}') is not drawn: translucent surfaces, decals and material programs that move vertices or cut pixels have none.");
        }
        return Created;
    }
    private StageMaterialCreateInfo ToStageMaterial(in SurfaceMaterial Value){
        if(this.ProgramInputs(in Value) is not{}Inputs){return this.ToPlainStage(in Value);}
        var Document=Inputs.Program.Document;
        return new(){
            BaseColorFactor=new Vector4(0.5f,0.5f,0.5f,1f),RoughnessFactor=0.6f,MetallicFactor=0f,
            Surface=new StageSurface{Blend=BlendOf(Document.Blend),TwoSided=Value.TwoSided||Document.TwoSided,MaskThreshold=Ratio(Value.MaskThreshold,0.5f),Program=Inputs,
                Toon=ToonOf(in Value),Outline=OutlineOf(in Value)},
        };
    }
    private static StageToon?ToonOf(in SurfaceMaterial Value){
        if(!Value.Toon){return null;}
        var Edge=Ratio(Value.ToonShadowEdge,0.1f);
        return new(){
            ShadowEdge=Edge,Blur=Ratio(Value.ToonBlur,0.02f),
            ShadowColor=new Vector3(Ratio(Value.ToonShadowR,0.6f),Ratio(Value.ToonShadowG,0.55f),Ratio(Value.ToonShadowB,0.65f)),
            DeepEdge=Math.Clamp(Finite(Value.ToonDeepEdge,-1f),-1f,Edge),DeepColor=new Vector3(Ratio(Value.ToonDeepR,0.35f),Ratio(Value.ToonDeepG,0.3f),Ratio(Value.ToonDeepB,0.4f)),
            RimWidth=Ratio(Value.ToonRimWidth,0f),RimColor=new Vector3(Positive(Value.ToonRimR),Positive(Value.ToonRimG),Positive(Value.ToonRimB)),
            ShadowReach=Positive(Value.ToonShadowReach),
        };
    }
    private static StageOutline?OutlineOf(in SurfaceMaterial Value){
        var Outline=new StageOutline{WidthMeters=Positive(Value.OutlineWidth),MaximumPixels=Positive(Value.OutlineMaxPixels),Color=new Vector3(Ratio(Value.OutlineR,0f),Ratio(Value.OutlineG,0f),Ratio(Value.OutlineB,0f))};
        if(Outline.WidthMeters<=0f||Outline.MaximumPixels<=0f){return null;}
        return Outline;
    }
    private StageMaterialCreateInfo ToPlainStage(in SurfaceMaterial Value)=>new(){
        BaseColorFactor=new Vector4(Ratio(Value.ColorR,0.6f),Ratio(Value.ColorG,0.6f),Ratio(Value.ColorB,0.6f),1f),
        RoughnessFactor=Ratio(Value.Roughness,0.6f),
        MetallicFactor=Ratio(Value.Metallic,0f),
        EmissiveNits=new Vector3(Positive(Value.EmissiveR),Positive(Value.EmissiveG),Positive(Value.EmissiveB)),
        BaseColorTexture=this.Load(Value.ColorMap),
        NormalTexture=this.Load(Value.NormalMap),
        MetallicRoughnessTexture=this.Load(Value.RoughnessMetallicMap),
        EmissiveTexture=this.Load(Value.EmissiveMap),
        Surface=new StageSurface{
            Blend=(StageSurfaceBlend)Math.Clamp((int)Value.Blend,0,3),TwoSided=Value.TwoSided,
            Opacity=Ratio(Value.Opacity,1f),MaskThreshold=Ratio(Value.MaskThreshold,0.5f),Refraction=Positive(Value.Refraction),
            HeightTexture=this.Load(Value.HeightMap),ParallaxDepth=Positive(Value.HeightDepth),
            ClearCoat=Ratio(Value.ClearCoat,0f),ClearCoatRoughness=Ratio(Value.ClearCoatRoughness,0.05f),
            SubsurfaceWrap=Ratio(Value.Scattering,0f),SubsurfaceColor=new Vector3(Ratio(Value.ScatterR,1f),Ratio(Value.ScatterG,0.35f),Ratio(Value.ScatterB,0.2f)),
            LayerAmount=Ratio(Value.LayerAmount,0f),LayerSlope=Ratio(Value.LayerSlope,0f),LayerSoftness=Ratio(Value.LayerSoftness,0.1f),LayerTexture=this.Load(Value.LayerMap),
            LayerColor=new Vector3(Ratio(Value.LayerR,0.9f),Ratio(Value.LayerG,0.92f),Ratio(Value.LayerB,0.95f)),LayerRoughness=Ratio(Value.LayerRoughness,0.8f),LayerMetallic=Ratio(Value.LayerMetallic,0f),
            UvScale=new Vector2(Finite(Value.TileU,1f),Finite(Value.TileV,1f)),UvOffset=new Vector2(Finite(Value.OffsetU,0f),Finite(Value.OffsetV,0f)),
            Toon=ToonOf(in Value),Outline=OutlineOf(in Value),
        },
    };
    private static float Finite(float Value,float Fallback){
        if(!float.IsFinite(Value)){return Fallback;}
        return Value;
    }
    private static float Ratio(float Value,float Fallback)=>Math.Clamp(Finite(Value,Fallback),0f,1f);
    private static float Positive(float Value)=>Math.Max(Finite(Value,0f),0f);
}
/// <summary>
/// 割り当て済みの描画物へ、部品の表面を渡す。値が同じ間は何もしない。
/// 描画物は Entity が出てくるたびに作り直されるので、描画物ごとの材質の番号は毎フレーム確かめる。
/// </summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(TransformSync))]
[RunsBefore(typeof(Present))]
public struct SurfaceMaterialSync:ISystem{
    public void Update(Entity Entity,in SurfaceMaterial Material,ref SurfaceMaterialRuntime Runtime,SurfaceTextures Textures,EngineHost Host){
        if(Host.Roster is not{} Roster||Host.Renderer is not{} Renderer||!Host.HasRenderObjects(Entity)){
            Runtime.Applied=false;
            return;
        }
        var Changed=!Runtime.Applied||!Runtime.Shown.Equals(Material)||Runtime.CaptureVersion!=Textures.CaptureVersion&&Textures.UsesCapture(in Material);
        if(Changed){
            Roster.SetSurface(Entity,Textures.ToStage(in Material),Renderer);
            Runtime.Applied=true;
            Runtime.Shown=Material;
            Runtime.CaptureVersion=Textures.CaptureVersion;
        }
        Roster.ApplySurface(Entity,Renderer,Host);
    }
}
