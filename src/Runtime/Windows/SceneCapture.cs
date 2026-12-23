using System.Numerics;
using CSharpGameEngine.Authoring;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.View;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// この Entity の場所から +F を見た絵を、画像へ描き続ける（描画先テクスチャ）。監視カメラの画面や、のぞき窓に使う。
/// <see cref="SurfaceMaterial"/> の画像の欄に <c>capture:名前</c> と書くと、その絵が材質に出る。発光の画像にすると、画面のように光って見える。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Camera,1)]
public struct SceneCapture() {
    public bool Enabled=true;
    /// <summary>材質から引く名前。同じ名前は 1 つだけ使う。</summary>
    public string?Name="";
    /// <summary>画像の大きさ（画素、16～2048）。</summary>
    public int Width=512;
    public int Height=512;
    [Angle(AngleUnit.Radians)]
    public float FovYRadians=MathF.PI/3f;
    public float NearZ=0.1f;
    public float FarZ=300f;
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(TransformSync))]
[RunsBefore(typeof(SurfaceMaterialSync))]
internal struct SceneCaptureSync:ISystem {
    public void Update(Entity Entity,in SceneCapture Capture,SurfaceTextures Textures,EngineHost Host,ref State State){
        if(!Capture.Enabled||string.IsNullOrEmpty(Capture.Name)||Host.Renderer is null){ return; }
        var Target=Textures.CaptureTarget(Capture.Name,Math.Clamp(Capture.Width,16,2048),Math.Clamp(Capture.Height,16,2048));
        if(!float.IsFinite(Capture.NearZ)||Capture.NearZ<=0f||!float.IsFinite(Capture.FarZ)||Capture.FarZ<=Capture.NearZ||!(Capture.FovYRadians>0f&&Capture.FovYRadians<MathF.PI)
            ||LightTransform.TryGetRectanglePose(Entity,State.World,Host,out var Eye,out var Forward,out var Up,out _)!=FixedTransformStatus.Success){ return; }
        var Camera=RenderCamera.CreateFirstPerson(Eye);
        if(!RenderCamera.IsIdentityWorldOrientation(Forward,Up)&&!Camera.TrySetWorldOrientation(Forward,Up)){ return; }
        Host.AddSceneCapture(new RenderSceneCapture(Target,RenderViewSource.Perspective(Camera.GetView(),Eye,new RadialViewParameters(Capture.FovYRadians,Capture.NearZ,Capture.FarZ)).Resolve(Target.Width,Target.Height)));
    }
}
