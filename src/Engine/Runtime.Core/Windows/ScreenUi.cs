using System.Numerics;
using System.Runtime.InteropServices;
using AIGameEngine.Entities;
using AIGameEngine.Rendering;
using AIGameEngine.Ui;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Runtime.Windows;

/// <summary>スクリーン上（またはボックス内）で点を配置する場所。四隅、辺の中点、中央を指定できる。UMG のアンカーと配置と同様に、要素の <c>Pivot</c> を画面の <c>Anchor</c> にオフセットを加えた位置へ置く。</summary>
public enum ScreenAnchor:byte{
    /// <name ja="左上" en="Top left" es="Arriba a la izquierda" zh="左上" ko="왼쪽 위"/>
    TopLeft=0,
    /// <name ja="中央上" en="Top center" es="Arriba al centro" zh="顶部居中" ko="위 가운데"/>
    TopCenter=1,
    /// <name ja="右上" en="Top right" es="Arriba a la derecha" zh="右上" ko="오른쪽 위"/>
    TopRight=2,
    /// <name ja="左中央" en="Middle left" es="Centro a la izquierda" zh="左侧居中" ko="왼쪽 가운데"/>
    MiddleLeft=3,
    /// <name ja="中央" en="Center" es="Centro" zh="居中" ko="가운데"/>
    Center=4,
    /// <name ja="右中央" en="Middle right" es="Centro a la derecha" zh="右侧居中" ko="오른쪽 가운데"/>
    MiddleRight=5,
    /// <name ja="左下" en="Bottom left" es="Abajo a la izquierda" zh="左下" ko="왼쪽 아래"/>
    BottomLeft=6,
    /// <name ja="中央下" en="Bottom center" es="Abajo al centro" zh="底部居中" ko="아래 가운데"/>
    BottomCenter=7,
    /// <name ja="右下" en="Bottom right" es="Abajo a la derecha" zh="右下" ko="오른쪽 아래"/>
    BottomRight=8,
}

/// <summary>
/// 完成フレーム上に描画するテキスト（ADR-0078/M0104）。サイズとオフセットは、短辺が <see cref="ScreenUi.ReferenceShortestSide"/>（1080）
/// ピクセルの画面を実際の描画面に合わせて拡大縮小した座標で指定する。色はアルファ乗算前の sRGB。UMG の TextBlock をモデルとする。
/// </summary>
/// <name ja="画面の文字" en="Screen text" es="Texto en pantalla" zh="屏幕文本" ko="화면 텍스트"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,20)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/ScreenText.svg")]
public struct ScreenText{
    /// <summary>テキスト。<c>\n</c> で改行する。</summary>
    /// <summary xml:lang="en">Text. <c>\n</c> starts a new line.</summary>
    /// <summary xml:lang="es">Texto. <c>\n</c> inserta un salto de línea.</summary>
    /// <summary xml:lang="zh">文本。用 <c>\n</c> 换行。</summary>
    /// <summary xml:lang="ko">텍스트. <c>\n</c>으로 줄을 바꿉니다.</summary>
    /// <name ja="文字" en="Text" es="Texto" zh="文本" ko="텍스트"/>
    public string Text;
    /// <summary>
    /// 焼き付け済みフォント。エンジン付属の <c>Fonts/Roboto-Regular.cgefont</c> と <c>Fonts/Roboto-Light.cgefont</c>、またはゲームの
    /// Assets 内の <c>.cgefont</c> を指定する。
    /// </summary>
    /// <summary xml:lang="en">Baked font. Specify the engine's <c>Fonts/Roboto-Regular.cgefont</c> or <c>Fonts/Roboto-Light.cgefont</c>, or a <c>.cgefont</c> in the game's Assets.</summary>
    /// <summary xml:lang="es">Fuente precocinada. Indique <c>Fonts/Roboto-Regular.cgefont</c> o <c>Fonts/Roboto-Light.cgefont</c> del motor, o un <c>.cgefont</c> en Assets del juego.</summary>
    /// <summary xml:lang="zh">烘焙字体。指定引擎自带的 <c>Fonts/Roboto-Regular.cgefont</c>、<c>Fonts/Roboto-Light.cgefont</c>，或游戏 Assets 中的 <c>.cgefont</c>。</summary>
    /// <summary xml:lang="ko">미리 구운 글꼴. 엔진에 포함된 <c>Fonts/Roboto-Regular.cgefont</c>, <c>Fonts/Roboto-Light.cgefont</c> 또는 게임 Assets 안의 <c>.cgefont</c>를 지정합니다.</summary>
    /// <name ja="フォント" en="Font" es="Fuente" zh="字体" ko="글꼴"/>
    public string Font;
    /// <summary>em あたりのピクセル数。</summary>
    /// <summary xml:lang="en">Pixels per em.</summary>
    /// <summary xml:lang="es">Píxeles por em.</summary>
    /// <summary xml:lang="zh">每 em 的像素数。</summary>
    /// <summary xml:lang="ko">em당 픽셀 수.</summary>
    /// <name ja="文字の大きさ" en="Font size" es="Tamaño de fuente" zh="字号" ko="글꼴 크기"/>
    public float Size;
    /// <summary>テキストボックス内での行の配置。</summary>
    /// <summary xml:lang="en">Line alignment within the text box.</summary>
    /// <summary xml:lang="es">Alineación de las líneas dentro del cuadro de texto.</summary>
    /// <summary xml:lang="zh">文本框内的行对齐方式。</summary>
    /// <summary xml:lang="ko">텍스트 상자 안의 줄 배치.</summary>
    /// <name ja="行揃え" en="Alignment" es="Alineación" zh="对齐" ko="정렬"/>
    public TextAlignment Alignment;
    /// <summary>画面上でテキストを配置する基準点。</summary>
    /// <summary xml:lang="en">Reference point on the screen where the text is placed.</summary>
    /// <summary xml:lang="es">Punto de referencia de la pantalla donde se coloca el texto.</summary>
    /// <summary xml:lang="zh">在屏幕上放置文本的基准点。</summary>
    /// <summary xml:lang="ko">화면에서 텍스트를 배치하는 기준점.</summary>
    /// <name ja="アンカー" en="Anchor" es="Anclaje" zh="锚点" ko="앵커"/>
    public ScreenAnchor Anchor;
    /// <summary>アンカーに重ねるテキストボックス側の基準点。</summary>
    /// <summary xml:lang="en">Reference point of the text box placed on the anchor.</summary>
    /// <summary xml:lang="es">Punto del cuadro de texto que se coloca sobre el anclaje.</summary>
    /// <summary xml:lang="zh">与锚点重合的文本框基准点。</summary>
    /// <summary xml:lang="ko">앵커에 맞추는 텍스트 상자 쪽 기준점.</summary>
    /// <name ja="ピボット" en="Pivot" es="Pivote" zh="轴点" ko="피벗"/>
    public ScreenAnchor Pivot;
    /// <summary>アンカーから右への距離（ピクセル）。</summary>
    /// <summary xml:lang="en">Distance to the right from the anchor (pixels).</summary>
    /// <summary xml:lang="es">Distancia hacia la derecha desde el anclaje (píxeles).</summary>
    /// <summary xml:lang="zh">从锚点向右的距离（像素）。</summary>
    /// <summary xml:lang="ko">앵커에서 오른쪽으로의 거리(픽셀).</summary>
    /// <name ja="位置のずれ X" en="Offset X" es="Desplazamiento X" zh="偏移 X" ko="오프셋 X"/>
    public float OffsetX;
    /// <summary>アンカーから下への距離（ピクセル）。</summary>
    /// <summary xml:lang="en">Distance downward from the anchor (pixels).</summary>
    /// <summary xml:lang="es">Distancia hacia abajo desde el anclaje (píxeles).</summary>
    /// <summary xml:lang="zh">从锚点向下的距离（像素）。</summary>
    /// <summary xml:lang="ko">앵커에서 아래로의 거리(픽셀).</summary>
    /// <name ja="位置のずれ Y" en="Offset Y" es="Desplazamiento Y" zh="偏移 Y" ko="오프셋 Y"/>
    public float OffsetY;
    /// <name ja="色 R" en="Color R" es="Color R" zh="颜色 R" ko="색 R"/>
    public float ColorR;
    /// <name ja="色 G" en="Color G" es="Color G" zh="颜色 G" ko="색 G"/>
    public float ColorG;
    /// <name ja="色 B" en="Color B" es="Color B" zh="颜色 B" ko="색 B"/>
    public float ColorB;
    /// <name ja="不透明度 A" en="Alpha" es="Alfa" zh="Alpha" ko="알파"/>
    public float ColorA;
    /// <summary>高いレイヤーの要素が低いレイヤーの要素を覆う。同一レイヤー内の描画順は未定義。</summary>
    /// <summary xml:lang="en">Elements on higher layers cover those on lower layers. Draw order within the same layer is undefined.</summary>
    /// <summary xml:lang="es">Los elementos de capas altas cubren los de capas bajas. El orden de dibujo en una misma capa no está definido.</summary>
    /// <summary xml:lang="zh">高层元素覆盖低层元素。同一层内的绘制顺序未定义。</summary>
    /// <summary xml:lang="ko">높은 레이어의 요소가 낮은 레이어의 요소를 덮습니다. 같은 레이어 안의 그리기 순서는 정해져 있지 않습니다.</summary>
    /// <name ja="レイヤー" en="Layer" es="Capa" zh="层" ko="레이어"/>
    public int Layer;
    /// <name ja="表示する" en="Visible" es="Visible" zh="可见" ko="표시"/>
    public bool Visible;
    /// <summary>ドット絵の画面の点にそろえて、ぼかさずに描く。<see cref="PixelScreen"/> と合わせて使う。</summary>
    /// <summary xml:lang="en">Aligns to the pixels of the pixel-art screen and draws without blurring. Use with <see cref="PixelScreen"/>.</summary>
    /// <summary xml:lang="es">Se ajusta a los píxeles de la pantalla de pixel art y se dibuja sin difuminar. Úselo con <see cref="PixelScreen"/>.</summary>
    /// <summary xml:lang="zh">对齐到像素画屏幕的像素点，不做模糊绘制。与 <see cref="PixelScreen"/> 配合使用。</summary>
    /// <summary xml:lang="ko">도트 화면의 점에 맞춰 흐림 없이 그립니다. <see cref="PixelScreen"/>과 함께 씁니다.</summary>
    /// <name ja="ドットのまま描く" en="Pixelated" es="Pixelado" zh="像素化" ko="픽셀 그대로"/>
    public bool Pixelated;

    public ScreenText(){
        this.Text=string.Empty;
        this.Font=ScreenUi.RobotoRegular;
        this.Size=24f;
        this.ColorR=1f;
        this.ColorG=1f;
        this.ColorB=1f;
        this.ColorA=1f;
        this.Visible=true;
    }
}

/// <summary>完成フレーム上に描画する画像。<see cref="Image"/> が空の場合は単色の長方形を描画する（ADR-0078/M0104）。UMG の Image をモデルとする。</summary>
/// <name ja="画面の画像" en="Screen image" es="Imagen en pantalla" zh="屏幕图像" ko="화면 이미지"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,21)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/ScreenImage.svg")]
public struct ScreenImage{
    /// <summary>ゲームの Assets 内にある <c>.png</c> または <c>.jpg</c>。空なら色だけの長方形。</summary>
    /// <summary xml:lang="en">A <c>.png</c> or <c>.jpg</c> in the game's Assets. If empty, a plain colored rectangle.</summary>
    /// <summary xml:lang="es">Un <c>.png</c> o <c>.jpg</c> en Assets del juego. Si está vacío, un rectángulo de color.</summary>
    /// <summary xml:lang="zh">游戏 Assets 中的 <c>.png</c> 或 <c>.jpg</c>。为空则为纯色矩形。</summary>
    /// <summary xml:lang="ko">게임 Assets 안의 <c>.png</c> 또는 <c>.jpg</c>. 비어 있으면 색만 있는 사각형.</summary>
    /// <name ja="画像" en="Image" es="Imagen" zh="图像" ko="이미지"/>
    public string Image;
    /// <summary>幅（ピクセル）。0なら画像本来の幅を使う。</summary>
    /// <summary xml:lang="en">Width (pixels). 0 uses the image's own width.</summary>
    /// <summary xml:lang="es">Ancho (píxeles). Con 0 se usa el ancho propio de la imagen.</summary>
    /// <summary xml:lang="zh">宽度（像素）。为 0 时使用图像原始宽度。</summary>
    /// <summary xml:lang="ko">너비(픽셀). 0이면 이미지 원래 너비를 사용합니다.</summary>
    /// <name ja="幅" en="Width" es="Ancho" zh="宽度" ko="너비"/>
    public float Width;
    /// <summary>高さ（ピクセル）。0なら画像本来の高さを使う。</summary>
    /// <summary xml:lang="en">Height (pixels). 0 uses the image's own height.</summary>
    /// <summary xml:lang="es">Alto (píxeles). Con 0 se usa el alto propio de la imagen.</summary>
    /// <summary xml:lang="zh">高度（像素）。为 0 时使用图像原始高度。</summary>
    /// <summary xml:lang="ko">높이(픽셀). 0이면 이미지 원래 높이를 사용합니다.</summary>
    /// <name ja="高さ" en="Height" es="Alto" zh="高度" ko="높이"/>
    public float Height;
    /// <name ja="アンカー" en="Anchor" es="Anclaje" zh="锚点" ko="앵커"/>
    public ScreenAnchor Anchor;
    /// <name ja="ピボット" en="Pivot" es="Pivote" zh="轴点" ko="피벗"/>
    public ScreenAnchor Pivot;
    /// <name ja="位置のずれ X" en="Offset X" es="Desplazamiento X" zh="偏移 X" ko="오프셋 X"/>
    public float OffsetX;
    /// <name ja="位置のずれ Y" en="Offset Y" es="Desplazamiento Y" zh="偏移 Y" ko="오프셋 Y"/>
    public float OffsetY;
    /// <summary>画像の色に乗算する値（アルファ乗算前の sRGB）。</summary>
    /// <summary xml:lang="en">Value multiplied with the image color (straight-alpha sRGB).</summary>
    /// <summary xml:lang="es">Valor que multiplica el color de la imagen (sRGB sin alfa premultiplicado).</summary>
    /// <summary xml:lang="zh">与图像颜色相乘的值（未预乘 Alpha 的 sRGB）。</summary>
    /// <summary xml:lang="ko">이미지 색에 곱하는 값(알파를 미리 곱하지 않은 sRGB).</summary>
    /// <name ja="色 R" en="Color R" es="Color R" zh="颜色 R" ko="색 R"/>
    public float ColorR;
    /// <name ja="色 G" en="Color G" es="Color G" zh="颜色 G" ko="색 G"/>
    public float ColorG;
    /// <name ja="色 B" en="Color B" es="Color B" zh="颜色 B" ko="색 B"/>
    public float ColorB;
    /// <name ja="不透明度 A" en="Alpha" es="Alfa" zh="Alpha" ko="알파"/>
    public float ColorA;
    /// <name ja="レイヤー" en="Layer" es="Capa" zh="层" ko="레이어"/>
    public int Layer;
    /// <name ja="表示する" en="Visible" es="Visible" zh="可见" ko="표시"/>
    public bool Visible;
    /// <summary>画像のうち描く範囲（画像の点）。<see cref="SourceWidth"/> が 0 なら画像の全部。</summary>
    /// <summary xml:lang="en">Area of the image to draw (in image pixels). If <see cref="SourceWidth"/> is 0, the whole image.</summary>
    /// <summary xml:lang="es">Zona de la imagen que se dibuja (en píxeles de la imagen). Si <see cref="SourceWidth"/> es 0, toda la imagen.</summary>
    /// <summary xml:lang="zh">图像中要绘制的范围（图像像素）。<see cref="SourceWidth"/> 为 0 时为整个图像。</summary>
    /// <summary xml:lang="ko">이미지에서 그릴 범위(이미지 픽셀). <see cref="SourceWidth"/>가 0이면 이미지 전체.</summary>
    /// <name ja="切り出し X" en="Source X" es="Origen X" zh="源区域 X" ko="원본 X"/>
    public float SourceX;
    /// <name ja="切り出し Y" en="Source Y" es="Origen Y" zh="源区域 Y" ko="원본 Y"/>
    public float SourceY;
    /// <name ja="切り出しの幅" en="Source width" es="Ancho de origen" zh="源区域宽度" ko="원본 너비"/>
    public float SourceWidth;
    /// <name ja="切り出しの高さ" en="Source height" es="Alto de origen" zh="源区域高度" ko="원본 높이"/>
    public float SourceHeight;
    /// <summary>拡大してもぼかさず、画像の点をそのまま描く。</summary>
    /// <summary xml:lang="en">Draws the image pixels as they are, without blurring when enlarged.</summary>
    /// <summary xml:lang="es">Dibuja los píxeles de la imagen tal cual, sin difuminar al ampliar.</summary>
    /// <summary xml:lang="zh">放大时不做模糊，直接绘制图像像素。</summary>
    /// <summary xml:lang="ko">확대해도 흐리게 하지 않고 이미지 픽셀을 그대로 그립니다.</summary>
    /// <name ja="ドットのまま描く" en="Pixelated" es="Pixelado" zh="像素化" ko="픽셀 그대로"/>
    public bool Pixelated;
    /// <summary>
    /// 画像の代わりに塗る材質（<c>//@canvas</c> を書いた計算を使う物）。<c>素材のパス?名前=1,0,0;絵の名前=capture:名前</c> と書くと、値を変えて塗る。
    /// 材質の光る色と濃さに、色を掛ける。<see cref="ScreenSnapshot"/> で写した画面の絵も読める。世界の中に置く画面では描かない。
    /// </summary>
    /// <summary xml:lang="en">Material used to paint instead of the image (one using a computation with <c>//@canvas</c>). Write <c>material path?name=1,0,0;picture name=capture:name</c> to change values. The material's emissive color and opacity are multiplied by the color. It can also read screen pictures copied with <see cref="ScreenSnapshot"/>. Not drawn on screens placed in the world.</summary>
    /// <summary xml:lang="es">Material con el que se pinta en lugar de la imagen (uno cuyo cálculo tiene <c>//@canvas</c>). Con <c>ruta del material?nombre=1,0,0;nombre de imagen=capture:nombre</c> se pinta cambiando valores. El color y la opacidad emisivos del material se multiplican por el color. También puede leer imágenes de pantalla copiadas con <see cref="ScreenSnapshot"/>. No se dibuja en pantallas colocadas en el mundo.</summary>
    /// <summary xml:lang="zh">代替图像进行涂绘的材质（使用写有 <c>//@canvas</c> 的计算）。写成 <c>材质路径?名称=1,0,0;图片名称=capture:名称</c> 即可改变数值。材质的发光颜色和浓度会乘以颜色。也可读取用 <see cref="ScreenSnapshot"/> 复制的屏幕画面。放在世界中的屏幕上不绘制。</summary>
    /// <summary xml:lang="ko">이미지 대신 칠하는 머티리얼(<c>//@canvas</c>를 적은 계산을 쓰는 것). <c>머티리얼 경로?이름=1,0,0;그림 이름=capture:이름</c>으로 쓰면 값을 바꿔 칠합니다. 머티리얼의 발광 색과 농도에 색을 곱합니다. <see cref="ScreenSnapshot"/>으로 복사한 화면 그림도 읽을 수 있습니다. 월드 안에 둔 화면에는 그리지 않습니다.</summary>
    /// <name ja="材質" en="Material" es="Material" zh="材质" ko="머티리얼"/>
    public string Material;
    /// <summary>画像の代わりに、この箱より下に描いた絵を、この標準偏差（<see cref="Width"/> と同じ単位）でぼかして塗る。0 ならしない。</summary>
    /// <summary xml:lang="en">Instead of the image, paints what is drawn below this box, blurred with this standard deviation (same unit as <see cref="Width"/>). 0 disables it.</summary>
    /// <summary xml:lang="es">En lugar de la imagen, pinta lo dibujado bajo este cuadro, desenfocado con esta desviación estándar (misma unidad que <see cref="Width"/>). Con 0 no se hace.</summary>
    /// <summary xml:lang="zh">代替图像，将此框下方绘制的画面按此标准差（单位同 <see cref="Width"/>）模糊后填充。为 0 时不处理。</summary>
    /// <summary xml:lang="ko">이미지 대신, 이 상자 아래에 그려진 그림을 이 표준편차(<see cref="Width"/>와 같은 단위)로 흐리게 칠합니다. 0이면 하지 않습니다.</summary>
    /// <name ja="背景のぼかし" en="Backdrop blur" es="Desenfoque de fondo" zh="背景模糊" ko="배경 흐림"/>
    public float BackdropBlur;

    public ScreenImage(){
        this.Image=string.Empty;
        this.Material=string.Empty;
        this.ColorR=1f;
        this.ColorG=1f;
        this.ColorB=1f;
        this.ColorA=1f;
        this.Visible=true;
    }
}

/// <summary>
/// 画面 UI を <see cref="Layer"/> まで描いた時点の絵を、名前の付いた画像へ写す。<see cref="ScreenImage.Material"/> の材質が、画像の値に <c>capture:名前</c> と書いて読む。
/// 画像は画面と同じ大きさで、値は表示用（sRGB）のまま入る。材質の中で線形に直してから計算する。
/// </summary>
/// <name ja="画面の写し取り" en="Screen snapshot" es="Instantánea de pantalla" zh="屏幕快照" ko="화면 스냅샷"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,22)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/ScreenImage.svg")]
public struct ScreenSnapshot{
    /// <summary>画像の名前。</summary>
    /// <summary xml:lang="en">Name of the image.</summary>
    /// <summary xml:lang="es">Nombre de la imagen.</summary>
    /// <summary xml:lang="zh">图像名称。</summary>
    /// <summary xml:lang="ko">이미지 이름.</summary>
    /// <name ja="名前" en="Name" es="Nombre" zh="名称" ko="이름"/>
    public string Name;
    /// <summary>ぼかしの標準偏差（<see cref="ScreenImage.Width"/> と同じ単位）。0 ならぼかさない。</summary>
    /// <summary xml:lang="en">Standard deviation of the blur (same unit as <see cref="ScreenImage.Width"/>). 0 does not blur.</summary>
    /// <summary xml:lang="es">Desviación estándar del desenfoque (misma unidad que <see cref="ScreenImage.Width"/>). Con 0 no se desenfoca.</summary>
    /// <summary xml:lang="zh">模糊的标准差（单位同 <see cref="ScreenImage.Width"/>）。为 0 时不模糊。</summary>
    /// <summary xml:lang="ko">흐림의 표준편차(<see cref="ScreenImage.Width"/>와 같은 단위). 0이면 흐리지 않습니다.</summary>
    /// <name ja="ぼかし" en="Blur" es="Desenfoque" zh="模糊" ko="흐림"/>
    public float Blur;
    /// <summary>この層の、先に足した要素までを写す。</summary>
    /// <summary xml:lang="en">Copies up to the elements added earlier in this layer.</summary>
    /// <summary xml:lang="es">Copia hasta los elementos añadidos antes en esta capa.</summary>
    /// <summary xml:lang="zh">复制到该层中先添加的元素为止。</summary>
    /// <summary xml:lang="ko">이 레이어에서 먼저 추가한 요소까지 복사합니다.</summary>
    /// <name ja="レイヤー" en="Layer" es="Capa" zh="层" ko="레이어"/>
    public int Layer;
    /// <name ja="表示する" en="Visible" es="Visible" zh="可见" ko="표시"/>
    public bool Visible;

    public ScreenSnapshot(){
        this.Name=string.Empty;
        this.Visible=true;
    }
}

/// <summary>
/// 完成フレーム上に描画するゲーム UI（ADR-0078/M0104）。Presentation 中に収集システムが各 <see cref="ScreenText"/> と
/// <see cref="ScreenImage"/> をこのサービスへ渡し、<see cref="ScreenUiSubmit"/> がレンダラー用の1つのレイヤーにまとめる。システムは
/// <c>ScreenUi Ui</c> のように <see cref="EngineHost"/> サービスをパラメーターとして受け取る。フォントと画像は初回使用時にゲームの隣にあるファイルから読み込む
/// 。読み込みに失敗した場合は一度だけ <see cref="Diagnostics"/> に報告し、その要素は描画しない。
/// </summary>
public sealed class ScreenUi{
    public const string RobotoRegular="Fonts/Roboto-Regular.cgefont";
    public const string RobotoLight="Fonts/Roboto-Light.cgefont";
    /// <summary>1フレームに収集できる要素数の上限。超過分は破棄し、一度だけ報告する。</summary>
    public const int MaximumElements=4096;
    private const float MinimumScale=0.1f;
    private const float MaximumScale=8f;
    private float Zoom=1f;
    private Vector2 Origin;
    /// <summary>最後に描いた時の倍率と、座標の 0 が来る場所。遊ぶ人が見ている絵の座標に直す時に使う。</summary>
    internal (float Scale,Vector2 Origin)LastPlacement=>(this.Zoom,this.Origin);
    /// <summary>ドット絵の画面の大きさ。null なら、短辺が <see cref="ReferenceShortestSide"/> の座標。毎フレーム <see cref="PixelScreen"/> が書く。</summary>
    internal (int Width,int Height)?Canvas{get;set;}
    /// <summary><see cref="Canvas"/> の下に敷き、外側を覆う色。</summary>
    internal Vector4 Backdrop{get;set;}

    private enum ElementKind:byte{Text,Image,Mesh,Behind,Snapshot}
    private readonly record struct Element(ElementKind Kind,int Layer,int Order,int Index);

    private readonly List<Element>Elements=[];
    private readonly List<ScreenText>Texts=[];
    private readonly List<ScreenImage>Images=[];
    private readonly List<UiMeshPart>Meshes=[];
    private readonly List<UiBackdrop>Stains=[];
    private UiMesh?MeshStorage;
    /// <summary>画面ファイルの部品を三角形にする物。</summary>
    internal UiMesh Mesh=>this.MeshStorage??=new(this.LoadFont,this.LoadImage,this.ReportOnce);
    private readonly List<ScreenSnapshot>Snapshots=[];
    /// <summary>材質と、画面を写す画像の置き場。無ければ、どちらも描かない。</summary>
    internal SurfaceTextures?Surfaces{get;set;}
    private readonly List<RenderScreenVertex>VertexBuffer=[];
    private readonly List<RenderScreenBatch>BatchBuffer=[];
    private readonly Dictionary<string,FontAtlas?>Fonts;
    private readonly Dictionary<string,RenderTextureResource?>ImageTextures;
    private readonly List<string>DiagnosticList=[];
    private readonly HashSet<string>Reported=new(StringComparer.Ordinal);
    private readonly Func<string,byte[]?>ReadFile;

    internal ScreenUi(EngineHost Host):this(GameFiles.Read){
        ArgumentNullException.ThrowIfNull(Host);
    }

    /// <summary>テストとツール用。ファイルの読み込み元に <paramref name="ReadFile"/> を使う UI（ファイルがない場合は null）。</summary>
    public ScreenUi(Func<string,byte[]?>ReadFile){
        ArgumentNullException.ThrowIfNull(ReadFile);
        this.ReadFile=ReadFile;
        this.Fonts=new(StringComparer.Ordinal);
        this.ImageTextures=new(StringComparer.Ordinal);
    }
    private ScreenUi(ScreenUi Shared){(this.ReadFile,this.Fonts,this.ImageTextures)=(Shared.ReadFile,Shared.Fonts,Shared.ImageTextures);}
    /// <summary>読み込んだ字体と画像を分け合う、別の描画面を作る。</summary>
    internal ScreenUi CreateSharing()=>new(this);

    /// <summary>サイズとオフセットの基準となる画面の短辺の長さ。実際の描画面はこの値に合わせて拡大縮小する。</summary>
    public float ReferenceShortestSide{get;set;}=1080f;

    /// <summary>基準の座標の 1 が、この大きさの画面で何ピクセルになるか。</summary>
    internal static float ScaleOf(int SurfaceWidth,int SurfaceHeight,float ReferenceShortestSide)=>Math.Clamp(Math.Min(SurfaceWidth,SurfaceHeight)/Math.Max(1f,ReferenceShortestSide),MinimumScale,MaximumScale);

    /// <summary>フォントまたは画像の読み込みで発生した問題。一種類につき一度だけ記録する。</summary>
    public IReadOnlyList<string>Diagnostics=>this.DiagnosticList;

    /// <summary><paramref name="Size"/> の大きさで出したときの幅と高さ（<see cref="ScreenText"/> と同じ座標）。フォントが読めなければ 0。</summary>
    public Vector2 MeasureText(string Font,string Text,float Size)=>this.LoadFont(Font) is{}Loaded?ScreenTextLayout.Measure(Loaded,Text,Size):Vector2.Zero;
    /// <summary>画像の画素の大きさ。読めなければ 0。</summary>
    internal Vector2 MeasureImage(string Path)=>this.LoadImage(Path) is{}Loaded?new(Loaded.Width,Loaded.Height):Vector2.Zero;
    /// <summary>座標の 1 が何ピクセルになるかと、座標の 0 が来る場所。</summary>
    internal static (float Scale,Vector2 Origin)Placement(int SurfaceWidth,int SurfaceHeight,float ReferenceShortestSide,(int Width,int Height)?Canvas){
        if(Canvas is not{}Dots){return (ScaleOf(SurfaceWidth,SurfaceHeight,ReferenceShortestSide),Vector2.Zero);}
        var Scale=PixelScale(SurfaceWidth,SurfaceHeight,Dots.Width,Dots.Height);
        return (Scale,new(MathF.Floor((SurfaceWidth-(int)MathF.Round(Dots.Width*Scale))*0.5f),MathF.Floor((SurfaceHeight-(int)MathF.Round(Dots.Height*Scale))*0.5f)));
    }

    public void Add(in ScreenText Text){
        if(!Text.Visible||string.IsNullOrEmpty(Text.Text)){return;}
        if(this.Elements.Count>=MaximumElements){this.ReportOnce("The screen UI has more than "+MaximumElements+" elements; the rest are not drawn.");return;}
        this.Elements.Add(new Element(ElementKind.Text,Text.Layer,this.Elements.Count,this.Texts.Count));
        this.Texts.Add(Text);
    }

    public void Add(in ScreenImage Image){
        if(!Image.Visible){return;}
        if(this.Elements.Count>=MaximumElements){this.ReportOnce("The screen UI has more than "+MaximumElements+" elements; the rest are not drawn.");return;}
        this.Elements.Add(new Element(ElementKind.Image,Image.Layer,this.Elements.Count,this.Images.Count));
        this.Images.Add(Image);
    }

    /// <summary><see cref="Mesh"/> で作った画面 1 枚を、ほかの要素と同じ層の順に並べる。</summary>
    internal void Add(UiMeshPart Part,int Layer){
        if(Part.VertexCount==0){return;}
        this.Elements.Add(new Element(ElementKind.Mesh,Layer,this.Elements.Count,this.Meshes.Count));
        this.Meshes.Add(Part);
    }
    /// <summary>この層より奥にある絵を、全部染める。3D の画面だけでなく、奥の層の UI も入る。</summary>
    internal void Add(in UiBackdrop Backdrop,int Layer){
        this.Elements.Add(new Element(ElementKind.Behind,Layer,this.Elements.Count,this.Stains.Count));
        this.Stains.Add(Backdrop);
    }
    private void AppendStain(in UiBackdrop Stain,Vector2 Size){
        if(this.VertexBuffer.Count+6>RenderScreenLayer.MaximumVertices||this.BatchBuffer.Count>=RenderScreenLayer.MaximumBatches){return;}
        var First=this.VertexBuffer.Count;
        this.AppendRectangle(Vector2.Zero,Size,Stain.Tint with{W=Math.Clamp(Stain.Opacity,0f,1f)});
        this.BatchBuffer.Add(new RenderScreenBatch(RenderMaterialDefaults.White,RenderScreenShading.Behind,First,this.VertexBuffer.Count-First,Stain.Saturation));
    }
    /// <summary>もう三角形になっている画面を、そのまま足す。上限を超えるなら足さない。</summary>
    private void AppendMesh(UiMeshPart Part){
        if(this.VertexBuffer.Count+Part.VertexCount>RenderScreenLayer.MaximumVertices||this.BatchBuffer.Count+Part.BatchCount>RenderScreenLayer.MaximumBatches){
            this.ReportOnce(T("画面ファイルの部品と、ほかの字と絵を合わせると、描画の上限を超える。画面ファイルの部品を出さない。","The screen file's components together with other text and images exceed the drawing limit. The screen file's components are not shown.","Los componentes del archivo de pantalla, junto con otros textos e imágenes, superan el límite de dibujo. No se muestran los componentes del archivo de pantalla.","界面文件中的组件加上其他文字和图片超过了绘制上限。不显示界面文件中的组件。","화면 파일의 컴포넌트와 다른 글자·그림을 합치면 그리기 상한을 넘습니다. 화면 파일의 컴포넌트를 표시하지 않습니다."));
            return;
        }
        var Shift=this.VertexBuffer.Count-Part.FirstVertex;
        for(var Index=0;Index<Part.VertexCount;Index++){this.VertexBuffer.Add(this.Mesh.Vertices[Part.FirstVertex+Index]);}
        for(var Index=0;Index<Part.BatchCount;Index++){
            var Batch=this.Mesh.Batches[Part.FirstBatch+Index];
            this.BatchBuffer.Add(Batch with{FirstVertex=Batch.FirstVertex+Shift});
        }
    }
    public void Add(in ScreenSnapshot Snapshot){
        if(!Snapshot.Visible||string.IsNullOrEmpty(Snapshot.Name)){return;}
        if(this.Elements.Count>=MaximumElements){this.ReportOnce("The screen UI has more than "+MaximumElements+" elements; the rest are not drawn.");return;}
        this.Elements.Add(new Element(ElementKind.Snapshot,Snapshot.Layer,this.Elements.Count,this.Snapshots.Count));
        this.Snapshots.Add(Snapshot);
    }

    /// <summary>指定サイズの描画面に対し、前回の呼び出し以降に収集した要素をレイヤーにまとめ、要素を消去する。描画対象がなければ false を返す。戻り値の範囲は次の呼び出しまで有効。</summary>
    public bool Build(int SurfaceWidth,int SurfaceHeight,out ReadOnlySpan<RenderScreenVertex>Vertices,out ReadOnlySpan<RenderScreenBatch>Batches){
        this.VertexBuffer.Clear();
        this.BatchBuffer.Clear();
        try{
            if(this.Elements.Count==0&&this.Canvas is null||SurfaceWidth<=0||SurfaceHeight<=0){
                Vertices=default;
                Batches=default;
                return false;
            }
            (var Scale,this.Origin)=Placement(SurfaceWidth,SurfaceHeight,this.ReferenceShortestSide,this.Canvas);
            var AreaWidth=SurfaceWidth;
            var AreaHeight=SurfaceHeight;
            if(this.Canvas is{}Dots){
                AreaWidth=(int)MathF.Round(Dots.Width*Scale);
                AreaHeight=(int)MathF.Round(Dots.Height*Scale);
            }
            this.Zoom=Scale;
            this.Elements.Sort(static(Left,Right)=>Left.Layer!=Right.Layer?Left.Layer.CompareTo(Right.Layer):Left.Order.CompareTo(Right.Order));
            // 今まとめている範囲。頂点の数は、閉じるときに決める。
            RenderScreenBatch?Open=null;
            if(this.Canvas is not null){
                this.AppendRectangle(Vector2.Zero,new(SurfaceWidth,SurfaceHeight),this.Backdrop);
                Open=new(RenderMaterialDefaults.White,RenderScreenShading.Image,0,0,this.Zoom,this.Origin);
            }
            foreach(Element Element in this.Elements){
                int Before=this.VertexBuffer.Count;
                if(Element.Kind is ElementKind.Mesh or ElementKind.Behind){
                    if(Open is{}Under){this.BatchBuffer.Add(Under with{VertexCount=Before-Under.FirstVertex});}
                    Open=null;
                    if(Element.Kind==ElementKind.Mesh){this.AppendMesh(this.Meshes[Element.Index]);}
                    else{this.AppendStain(this.Stains[Element.Index],new(SurfaceWidth,SurfaceHeight));}
                    continue;
                }
                RenderScreenBatch Next;
                RenderTextureResource?Texture;
                RenderScreenShading Shading;
                if(Element.Kind==ElementKind.Snapshot){
                    var Snapshot=this.Snapshots[Element.Index];
                    if(this.Surfaces is not{}Surfaces){this.ReportOnce("A screen snapshot works only on the screen itself.");continue;}
                    if(Open is{}Below){this.BatchBuffer.Add(Below with{VertexCount=Before-Below.FirstVertex});}
                    Open=null;
                    if(this.BatchBuffer.Count>=RenderScreenLayer.MaximumBatches){this.ReportOnce(TooManyBatches);break;}
                    this.BatchBuffer.Add(new(Surfaces.CanvasTarget(Snapshot.Name,SurfaceWidth,SurfaceHeight),RenderScreenShading.Snapshot,Before,0){Blur=BlurOf(Snapshot.Blur,Scale)});
                    continue;
                }
                if(Element.Kind==ElementKind.Text){
                    ScreenText Text=this.Texts[Element.Index];
                    Texture=this.AppendText(in Text,AreaWidth,AreaHeight,Scale);
                    Shading=Text.Pixelated?RenderScreenShading.PixelDistanceField:RenderScreenShading.DistanceField;
                    Next=new(Texture!,Shading,Before,0,this.Zoom,this.Origin);
                }else{
                    ScreenImage Image=this.Images[Element.Index];
                    var Material=default(StageMaterialProgramInputs);
                    if(!string.IsNullOrEmpty(Image.Material)){
                        Material=this.MaterialOf(Image.Material);
                        if(Material is null){continue;}
                    }
                    if(Material is not null||Image.BackdropBlur>0f){Image.Image=string.Empty;}
                    Texture=this.AppendImage(in Image,AreaWidth,AreaHeight,Scale);
                    Shading=Image.Pixelated?RenderScreenShading.PixelImage:RenderScreenShading.Image;
                    if(Material is not null){
                        Shading=RenderScreenShading.Material;
                    }else if(Image.BackdropBlur>0f){
                        Shading=RenderScreenShading.Backdrop;
                    }
                    Next=new(Texture!,Shading,Before,0,this.Zoom,this.Origin){Material=Material,Blur=BlurOf(Image.BackdropBlur,Scale)};
                }
                if(Texture is null||this.VertexBuffer.Count==Before){
                    this.VertexBuffer.RemoveRange(Before,this.VertexBuffer.Count-Before);
                    continue;
                }
                if(this.VertexBuffer.Count>RenderScreenLayer.MaximumVertices){
                    this.VertexBuffer.RemoveRange(Before,this.VertexBuffer.Count-Before);
                    this.ReportOnce("The screen UI needs more than "+RenderScreenLayer.MaximumVertices+" vertices; the rest are not drawn.");
                    break;
                }
                // 材質と、画面の絵を読む物は、1 つずつ分ける。
                if(Open is{}Same&&Shading<RenderScreenShading.Material&&Same.Shading==Shading&&ReferenceEquals(Same.Texture,Texture)){continue;}
                if(Open is{}Last){this.BatchBuffer.Add(Last with{VertexCount=Before-Last.FirstVertex});}
                Open=null;
                if(this.BatchBuffer.Count>=RenderScreenLayer.MaximumBatches){
                    this.VertexBuffer.RemoveRange(Before,this.VertexBuffer.Count-Before);
                    this.ReportOnce(TooManyBatches);
                    break;
                }
                Open=Next;
            }
            if(Open is{}Rest){this.BatchBuffer.Add(Rest with{VertexCount=this.VertexBuffer.Count-Rest.FirstVertex});}
            // 画面の外へはみ出した絵を、上下左右の帯で隠す。
            if(this.Canvas is not null&&this.Origin!=Vector2.Zero&&this.BatchBuffer.Count<RenderScreenLayer.MaximumBatches&&this.VertexBuffer.Count+24<=RenderScreenLayer.MaximumVertices){
                var First=this.VertexBuffer.Count;
                var Far=this.Origin+new Vector2(AreaWidth,AreaHeight);
                var Cover=this.Backdrop with{W=1f};
                this.AppendRectangle(Vector2.Zero,new(SurfaceWidth,this.Origin.Y),Cover);
                this.AppendRectangle(new(0f,Far.Y),new(SurfaceWidth,SurfaceHeight),Cover);
                this.AppendRectangle(new(0f,this.Origin.Y),new(this.Origin.X,Far.Y),Cover);
                this.AppendRectangle(new(Far.X,this.Origin.Y),new(SurfaceWidth,Far.Y),Cover);
                this.BatchBuffer.Add(new RenderScreenBatch(RenderMaterialDefaults.White,RenderScreenShading.Image,First,this.VertexBuffer.Count-First));
            }
            if(this.BatchBuffer.Count==0){
                Vertices=default;
                Batches=default;
                return false;
            }
            Vertices=CollectionsMarshal.AsSpan(this.VertexBuffer);
            Batches=CollectionsMarshal.AsSpan(this.BatchBuffer);
            return true;
        }finally{
            this.Elements.Clear();
            this.Texts.Clear();
            this.Images.Clear();
            this.Meshes.Clear();
            this.Stains.Clear();
            this.Snapshots.Clear();
            this.Canvas=null;
        }
    }
    private static readonly string TooManyBatches="The screen UI uses more than "+RenderScreenLayer.MaximumBatches+" fonts and images in one frame; the rest are not drawn.";
    private static float BlurOf(float Blur,float Scale){
        if(!float.IsFinite(Blur)){return 0f;}
        return Math.Clamp(Blur*Scale,0f,RenderScreenLayer.MaximumBlur);
    }
    /// <summary>画面に塗る材質の計算。使えなければ、理由を 1 度だけ知らせて null。</summary>
    private StageMaterialProgramInputs?MaterialOf(string Text){
        if(this.Surfaces is not{}Surfaces){
            this.ReportOnce("A material in the screen UI works only on the screen itself.");
            return null;
        }
        if(Surfaces.Slot(Text) is{}Surface&&Surfaces.ProgramInputs(in Surface) is{Program.Document.DrawsToCanvas:true}Inputs){return Inputs;}
        this.ReportOnce($"The material '{Text}' cannot be drawn in the screen UI; it needs a material program with a '//@canvas' line.");
        return null;
    }

    /// <summary>ドット絵の画面を何倍で描くか。入るなら整数倍。画面のほうが小さいときは、収まる倍率。</summary>
    internal static float PixelScale(int SurfaceWidth,int SurfaceHeight,int Width,int Height){
        var Fit=Math.Min((float)SurfaceWidth/Width,(float)SurfaceHeight/Height);
        return Fit>=1f?MathF.Floor(Fit):Fit;
    }

    private void AppendRectangle(Vector2 From,Vector2 To,Vector4 Color){
        RenderScreenVertex A=new(From,Vector2.Zero,Color);
        RenderScreenVertex B=new(new(To.X,From.Y),Vector2.UnitX,Color);
        RenderScreenVertex C=new(new(From.X,To.Y),Vector2.UnitY,Color);
        RenderScreenVertex D=new(To,Vector2.One,Color);
        this.VertexBuffer.AddRange([A,B,C,B,D,C]);
    }

    private RenderTextureResource?AppendText(in ScreenText Text,int SurfaceWidth,int SurfaceHeight,float Scale){
        if(!(Text.Size>0f)||!IsFinite(Text.OffsetX,Text.OffsetY,Text.ColorR,Text.ColorG,Text.ColorB,Text.ColorA)){return null;}
        FontAtlas?Font=this.LoadFont(Text.Font);
        if(Font is null){return null;}
        float Pixels=Text.Size*Scale;
        Vector2 Box=ScreenTextLayout.Measure(Font,Text.Text,Pixels);
        Vector2 TopLeft=ScreenUiPlacement.TopLeft(Text.Anchor,Text.Pivot,new Vector2(Text.OffsetX*Scale,Text.OffsetY*Scale),Box,SurfaceWidth,SurfaceHeight)+this.Origin;
        ScreenTextLayout.Append(this.VertexBuffer,Font,Text.Text,Pixels,Text.Alignment,TopLeft,ColorOf(Text.ColorR,Text.ColorG,Text.ColorB,Text.ColorA));
        return Font.Texture;
    }

    private RenderTextureResource?AppendImage(in ScreenImage Image,int SurfaceWidth,int SurfaceHeight,float Scale){
        if(!IsFinite(Image.Width,Image.Height,Image.OffsetX,Image.OffsetY,Image.ColorR,Image.ColorG,Image.ColorB,Image.ColorA)||Image.Width<0f||Image.Height<0f){return null;}
        RenderTextureResource Texture;
        float Width=Image.Width*Scale;
        float Height=Image.Height*Scale;
        if(string.IsNullOrEmpty(Image.Image)){
            Texture=RenderMaterialDefaults.White;
        }else{
            RenderTextureResource?Loaded=this.LoadImage(Image.Image);
            if(Loaded is null){return null;}
            Texture=Loaded;
            if(Image.Width==0f){Width=(Image.SourceWidth>0f?Image.SourceWidth:Texture.Width)*Scale;}
            if(Image.Height==0f){Height=(Image.SourceHeight>0f?Image.SourceHeight:Texture.Height)*Scale;}
        }
        if(!(Width>0f)||!(Height>0f)){return null;}
        Vector2 TopLeft=ScreenUiPlacement.TopLeft(Image.Anchor,Image.Pivot,new Vector2(Image.OffsetX*Scale,Image.OffsetY*Scale),new Vector2(Width,Height),SurfaceWidth,SurfaceHeight)+this.Origin;
        var From=Vector2.Zero;
        var To=Vector2.One;
        if(Image.SourceWidth>0f&&Image.SourceHeight>0f&&!string.IsNullOrEmpty(Image.Image)){
            From=new(Image.SourceX/Texture.Width,Image.SourceY/Texture.Height);
            To=From+new Vector2(Image.SourceWidth/Texture.Width,Image.SourceHeight/Texture.Height);
        }
        Vector4 Color=ColorOf(Image.ColorR,Image.ColorG,Image.ColorB,Image.ColorA);
        float Right=TopLeft.X+Width;
        float Bottom=TopLeft.Y+Height;
        RenderScreenVertex A=new(TopLeft,From,Color);
        RenderScreenVertex B=new(new Vector2(Right,TopLeft.Y),new Vector2(To.X,From.Y),Color);
        RenderScreenVertex C=new(new Vector2(TopLeft.X,Bottom),new Vector2(From.X,To.Y),Color);
        RenderScreenVertex D=new(new Vector2(Right,Bottom),To,Color);
        this.VertexBuffer.Add(A);
        this.VertexBuffer.Add(B);
        this.VertexBuffer.Add(C);
        this.VertexBuffer.Add(B);
        this.VertexBuffer.Add(D);
        this.VertexBuffer.Add(C);
        return Texture;
    }

    private FontAtlas?LoadFont(string Path){
        if(this.Fonts.TryGetValue(Path,out FontAtlas?Cached)){return Cached;}
        FontAtlas?Font=null;
        try{
            byte[]?Bytes=this.ReadFile(Path);
            if(Bytes is null){this.ReportOnce($"The font '{Path}' was not found.");}
            else{Font=FontAtlas.Parse(Bytes);}
        }catch(Exception Error) when(Error is FormatException or IOException or UnauthorizedAccessException){
            this.ReportOnce($"The font '{Path}' could not be read: {Error.Message}");
        }
        this.Fonts[Path]=Font;
        return Font;
    }

    private RenderTextureResource?LoadImage(string Path){
        if(this.ImageTextures.TryGetValue(Path,out RenderTextureResource?Cached)){return Cached;}
        RenderTextureResource?Texture=null;
        try{
            byte[]?Bytes=this.ReadFile(Path);
            if(Bytes is null){this.ReportOnce($"The image '{Path}' was not found.");}
            // 画像をほどく OS の部品（WIC）は Windows にしか無い。
            else if(RuntimePlatformRegistry.Current.IsPortable){
                var Decoded=PortableImage.Decode(Bytes);
                Texture=RenderArtifactCodec.CreateProceduralTexture(Decoded.Width,Decoded.Height,Decoded.Rgba8);
            }
            else{Texture=RuntimePlatformRegistry.Current.DecodeImageOptional(Bytes);}
        }catch(Exception Error) when(Error is InvalidDataException or IOException or UnauthorizedAccessException){
            this.ReportOnce($"The image '{Path}' could not be read: {Error.Message}");
        }
        this.ImageTextures[Path]=Texture;
        return Texture;
    }

    private void ReportOnce(string Message){
        if(!this.Reported.Add(Message)){return;}
        this.DiagnosticList.Add(Message);
        Console.Error.WriteLine("CGE-SCREEN-UI "+Message);
    }

    /// <summary>頂点バイト列の64ビット FNV-1a ハッシュ。描画結果が異なる2つのレイヤーは、ほぼ確実に異なるハッシュを持つ。同じレイヤーならハッシュも同じ。</summary>
    public static ulong Fingerprint(ReadOnlySpan<RenderScreenVertex>Vertices){
        ulong Hash=global::AIGameEngine.Contracts.Fnv1aHash64.OffsetBasis;
        foreach(byte Value in MemoryMarshal.AsBytes(Vertices)){
            Hash^=Value;
            Hash*=global::AIGameEngine.Contracts.Fnv1aHash64.Prime;
        }
        return Hash;
    }

    /// <summary><see cref="GameFiles.Read"/> と同じ。ゲームのコードが、この名前で呼んでいる。</summary>
    internal static byte[]?ReadBesideTheGame(string Path)=>GameFiles.Read(Path);

    private static bool IsFinite(params ReadOnlySpan<float>Values){
        foreach(float Value in Values){
            if(!float.IsFinite(Value)){return false;}
        }
        return true;
    }

    private static Vector4 ColorOf(float R,float G,float B,float A)=>new(Math.Clamp(R,0f,1f),Math.Clamp(G,0f,1f),Math.Clamp(B,0f,1f),Math.Clamp(A,0f,1f));
}

/// <summary>画面上のアンカー、要素自身のボックス内のピボット、オフセットを使って配置する。</summary>
public static class ScreenUiPlacement{
    /// <summary>
    /// 画面の <paramref name="Anchor"/> を <paramref name="Offset"/>（右方向と下方向）へ移動した位置に <paramref name="Pivot"/>
    /// を置く、サイズ <paramref name="Size"/> のボックスの左上角（整数ピクセル）。
    /// </summary>
    public static Vector2 TopLeft(ScreenAnchor Anchor,ScreenAnchor Pivot,Vector2 Offset,Vector2 Size,float SurfaceWidth,float SurfaceHeight){
        float X=(FractionX(Anchor)*SurfaceWidth)+Offset.X-(FractionX(Pivot)*Size.X);
        float Y=(FractionY(Anchor)*SurfaceHeight)+Offset.Y-(FractionY(Pivot)*Size.Y);
        return new Vector2(MathF.Round(X),MathF.Round(Y));
    }

    public static float FractionX(ScreenAnchor Anchor)=>((int)Anchor%3) switch{0=>0f,1=>0.5f,_=>1f};

    public static float FractionY(ScreenAnchor Anchor)=>((int)Anchor/3) switch{0=>0f,1=>0.5f,_=>1f};
}
