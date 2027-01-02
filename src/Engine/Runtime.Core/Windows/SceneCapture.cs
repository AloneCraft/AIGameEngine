using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Rendering;
using AIGameEngine.Rendering.View;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// この Entity の場所から +F を見た絵を、画像へ描き続ける（描画先テクスチャ）。監視カメラの画面や、のぞき窓に使う。
/// <see cref="SurfaceMaterial"/> の画像の欄に <c>capture:名前</c> と書くと、その絵が材質に出る。発光の画像にすると、画面のように光って見える。
/// </summary>
/// <name ja="画像への撮影" en="Scene capture" es="Captura de escena" zh="场景捕获" ko="씬 캡처"/>
[SceneComponentOrder(SceneComponentCategory.Camera,1)]
public struct SceneCapture(){
    /// <name ja="有効" en="Enabled" es="Activado" zh="启用" ko="사용"/>
    public bool Enabled=true;
    /// <summary>材質から引く名前。同じ名前は 1 つだけ使う。</summary>
    /// <summary xml:lang="en">Name used by materials. Use each name only once.</summary>
    /// <summary xml:lang="es">Nombre al que acceden los materiales. Use cada nombre una sola vez.</summary>
    /// <summary xml:lang="zh">材质引用时使用的名称。同一名称只能使用一次。</summary>
    /// <summary xml:lang="ko">머티리얼에서 참조하는 이름. 같은 이름은 하나만 씁니다.</summary>
    /// <name ja="名前" en="Name" es="Nombre" zh="名称" ko="이름"/>
    public string?Name="";
    /// <summary>画像の大きさ（画素、16～2048）。</summary>
    /// <summary xml:lang="en">Image size (pixels, 16 to 2048).</summary>
    /// <summary xml:lang="es">Tamaño de la imagen (píxeles, 16 a 2048).</summary>
    /// <summary xml:lang="zh">图像大小（像素，16～2048）。</summary>
    /// <summary xml:lang="ko">이미지 크기(픽셀, 16~2048).</summary>
    /// <name ja="画像の幅" en="Width" es="Ancho" zh="宽度" ko="너비"/>
    public int Width=512;
    /// <name ja="画像の高さ" en="Height" es="Alto" zh="高度" ko="높이"/>
    public int Height=512;
    /// <name ja="垂直視野角" en="Vertical FOV" es="Campo de visión vertical" zh="垂直视野" ko="수직 시야각"/>
    [Angle(AngleUnit.Radians)]
    public float FovYRadians=MathF.PI/3f;
    /// <name ja="手前の切り取り距離" en="Near clip" es="Plano cercano" zh="近裁剪面" ko="근평면"/>
    public float NearZ=0.1f;
    /// <name ja="奥の切り取り距離" en="Far clip" es="Plano lejano" zh="远裁剪面" ko="원평면"/>
    public float FarZ=300f;
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(TransformSync))]
[RunsBefore(typeof(SurfaceMaterialSync))]
[RunsBefore(typeof(Present))]
public struct SceneCaptureSync:ISystem{
    public void Update(Entity Entity,in SceneCapture Capture,SurfaceTextures Textures,EngineHost Host,ref State State){
        if(!Capture.Enabled||string.IsNullOrEmpty(Capture.Name)||Host.Renderer is null){return;}
        var Target=Textures.CaptureTarget(Capture.Name,Math.Clamp(Capture.Width,16,2048),Math.Clamp(Capture.Height,16,2048));
        if(!float.IsFinite(Capture.NearZ)||Capture.NearZ<=0f||!float.IsFinite(Capture.FarZ)||Capture.FarZ<=Capture.NearZ||!(Capture.FovYRadians>0f&&Capture.FovYRadians<MathF.PI)
            ||LightTransform.TryGetRectanglePose(Entity,State.World,Host,out var Eye,out var Forward,out var Up,out _)!=FixedTransformStatus.Success){return;}
        var Camera=RenderCamera.CreateFirstPerson(Eye);
        if(!Camera.TrySetWorldOrientation(Forward,Up)){return;}
        Host.AddSceneCapture(new RenderSceneCapture(Target,RenderViewSource.Perspective(Camera.GetView(),Eye,new RadialViewParameters(Capture.FovYRadians,Capture.NearZ,Capture.FarZ)).Resolve(Target.Width,Target.Height)));
    }
}
