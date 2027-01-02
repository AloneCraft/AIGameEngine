using AIGameEngine.Entities;
using AIGameEngine.Lighting;
namespace AIGameEngine.Runtime.Lighting;
/// <name ja="平行光" en="Directional light" es="Luz direccional" zh="平行光" ko="직사광"/>
[SceneComponentOrder(SceneComponentCategory.LightingEnvironment,10)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/DirectionalLight.svg")]
public struct DirectionalLight(){
    /// <name ja="色" en="Light color" es="Color de la luz" zh="光源颜色" ko="라이트 색"/>
    public LinearLightColor Color=new(1f,1f,1f);
    /// <name ja="照度" en="Illuminance" es="Iluminancia" zh="照度" ko="조도"/>
    public Illuminance Illuminance=new(100_000f);
}
/// <name ja="点光源" en="Point light" es="Luz puntual" zh="点光源" ko="포인트 라이트"/>
[SceneComponentOrder(SceneComponentCategory.LightingEnvironment,20)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/PointLight.svg")]
public struct PointLight(){
    /// <name ja="色" en="Light color" es="Color de la luz" zh="光源颜色" ko="라이트 색"/>
    public LinearLightColor Color=new(1f,1f,1f);
    /// <name ja="光束" en="Luminous flux" es="Flujo luminoso" zh="光通量" ko="광속"/>
    public LuminousFlux Flux=new(800f);
    /// <name ja="届く距離" en="Attenuation radius" es="Radio de atenuación" zh="衰减半径" ko="감쇠 반경"/>
    public LightRange Range=new(10f);
    /// <name ja="光源の大きさ" en="Source size" es="Tamaño de la fuente" zh="光源尺寸" ko="광원 크기"/>
    public LightSourceSize SourceSize=new(0f,0f,0f);
    /// <name ja="減衰の指数" en="Falloff exponent" es="Exponente de caída" zh="衰减指数" ko="감쇠 지수"/>
    public LightFalloff Falloff=new(0f);
}
/// <name ja="スポットライト" en="Spot light" es="Foco" zh="聚光源" ko="스포트 라이트"/>
[SceneComponentOrder(SceneComponentCategory.LightingEnvironment,30)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/SpotLight.svg")]
public struct SpotLight(){
    /// <name ja="色" en="Light color" es="Color de la luz" zh="光源颜色" ko="라이트 색"/>
    public LinearLightColor Color=new(1f,1f,1f);
    /// <name ja="光束" en="Luminous flux" es="Flujo luminoso" zh="光通量" ko="광속"/>
    public LuminousFlux Flux=new(800f);
    /// <name ja="届く距離" en="Attenuation radius" es="Radio de atenuación" zh="衰减半径" ko="감쇠 반경"/>
    public LightRange Range=new(10f);
    /// <name ja="円錐の角度" en="Cone angles" es="Ángulos del cono" zh="锥角" ko="원뿔 각도"/>
    public SpotConeAngles Cone=new(30f,45f);
    /// <name ja="光源の大きさ" en="Source size" es="Tamaño de la fuente" zh="光源尺寸" ko="광원 크기"/>
    public LightSourceSize SourceSize=new(0f,0f,0f);
    /// <name ja="減衰の指数" en="Falloff exponent" es="Exponente de caída" zh="衰减指数" ko="감쇠 지수"/>
    public LightFalloff Falloff=new(0f);
}
/// <name ja="矩形光源" en="Rect light" es="Luz rectangular" zh="矩形光源" ko="렉트 라이트"/>
[SceneComponentOrder(SceneComponentCategory.LightingEnvironment,40)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/RectAreaLight.svg")]
public struct RectAreaLight(){
    /// <name ja="色" en="Light color" es="Color de la luz" zh="光源颜色" ko="라이트 색"/>
    public LinearLightColor Color=new(1f,1f,1f);
    /// <name ja="輝度" en="Luminance" es="Luminancia" zh="亮度" ko="휘도"/>
    public Luminance Luminance=new(100f);
    /// <name ja="大きさ" en="Size" es="Tamaño" zh="尺寸" ko="크기"/>
    public RectangleSize Size=new(1f,1f);
    /// <name ja="届く距離" en="Attenuation radius" es="Radio de atenuación" zh="衰减半径" ko="감쇠 반경"/>
    public LightRange Range=new(10f);
}
/// <name ja="ライトの影" en="Light shadow" es="Sombra de luz" zh="光源阴影" ko="라이트 그림자"/>
[SceneComponentOrder(SceneComponentCategory.LightingEnvironment,50)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/LightShadow.svg")]
public struct LightShadow(){
    /// <name ja="優先度" en="Priority" es="Prioridad" zh="优先级" ko="우선순위"/>
    public int Priority=0;
    /// <name ja="影のずらし量" en="Shadow bias" es="Sesgo de sombra" zh="阴影偏移" ko="그림자 바이어스"/>
    public ShadowBias Bias=new(0.005f);
}
/// <summary>
/// ライトコンポーネントのUE SetVisibility（ADR-0078/M0109：Vehicleのヘッドライトは最初非表示で、Lキーで切り替える）。
/// <see cref="LightShadow"/>と同様にノード上のライトの隣に置き、ライト型には物理値だけを持たせる。
/// 非表示のライトは描画処理へ送られないため、照明も影も生成しない。このコンポーネントがなければライトは表示される。
/// </summary>
/// <name ja="ライトの表示" en="Light visibility" es="Visibilidad de luz" zh="光源可见性" ko="라이트 표시"/>
[SceneComponentOrder(SceneComponentCategory.LightingEnvironment,60)]
public struct LightVisibility(){
    /// <name ja="表示" en="Visible" es="Visible" zh="可见" ko="표시"/>
    public bool Visible=true;
}
