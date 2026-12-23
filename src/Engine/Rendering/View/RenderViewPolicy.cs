using System.Numerics;
namespace CSharpGameEngine.Rendering.View;
/// <summary>L5 投影方針。ビューの投影に対応する対数深度を選ぶ。</summary>
public static class RenderViewPolicy {
    public static RenderViewSource FromCameraSource(in RenderCamera Camera,float AspectRatioOverride=0f)=>
        SourceOf(Camera,AspectRatioOverride) with{ PixelLook=new(Camera.PixelWidth,Camera.PixelHeight,Camera.PixelColorLevels) };
    private static RenderViewSource SourceOf(in RenderCamera Camera,float AspectRatioOverride){
        if(Camera.Orthographic){
            return RenderViewSource.Orthographic(Camera.GetView(),Camera.GetEyePosition(),Camera.OrthographicSize,Camera.NearZ,Camera.FarZ,Camera.ExposureEv100,AspectRatioOverride);
        }
        return RenderViewSource.Perspective(Camera.GetView(),Camera.GetEyePosition(),
            new(Camera.FovYRadians,Camera.NearZ,Camera.FarZ,Camera.RadialTransitionMeters),Camera.ExposureEv100,AspectRatioOverride);
    }
    public static RenderView FromCamera(in RenderCamera Camera,float AspectRatio)=>FromCameraSource(Camera).Resolve(AspectRatio);
    public static RenderView FromOrthographic(in Matrix4x4 ViewProjection,Vector3 CameraPosition)=>
        RenderView.Create(ViewProjection,ViewProjection,CameraPosition,0f,RenderViewDepth.ForOrthographic(ViewProjection));
    public static RenderViewSource FromPerspectiveSource(in Matrix4x4 ViewProjection,Vector3 CameraPosition,in RadialViewParameters Parameters)=>
        RenderViewSource.PerspectiveMatrix(ViewProjection,CameraPosition,Parameters);
    public static RenderView FromPerspective(in Matrix4x4 ViewProjection,Vector3 CameraPosition,in RadialViewParameters Parameters,float AspectRatio)=>
        FromPerspectiveSource(ViewProjection,CameraPosition,Parameters).Resolve(AspectRatio);
}
