using AIGameEngine.Contracts;
using AIGameEngine.Rendering.View;
using AIGameEngine.Rendering.Server;
using AIGameEngine.Rendering.Pipeline;
using AIGameEngine.Runtime.Lighting;
using AIGameEngine.Lighting;
using AIGameEngine.Rendering;
using System.Numerics;
using AIGameEngine.Entities;
using RenderCamera=AIGameEngine.Rendering.View.RenderCamera;
using Camera=AIGameEngine.Runtime.Windows.Camera;
using EcsWorld=AIGameEngine.Entities.World;

namespace AIGameEngine.Runtime.Windows;

/// <summary>固定小数点階層のローカル+Z／+Yカメラ基底を、最終レンダラー境界で適用する。</summary>
internal static class CameraTransform {
    public static FixedTransformStatus TryApplyWorldOrientation(
        in FixedAffineTransform CameraWorld,
        ref RenderCamera Camera){
        FixedTransformStatus Status=CameraWorld.TryGetCameraBasis(
            out Vector3 Forward,out Vector3 Up);
        if(Status!=FixedTransformStatus.Success){
            return Status;
        }

        // カメラは前のフレームの向きを持っている。回転が 0 のときも必ず書く。
        if(Camera.TrySetWorldOrientation(Forward,Up)){
            return FixedTransformStatus.Success;
        }

        return FixedTransformStatus.NonInvertible;
    }

}

[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(LevelLoad))]
public struct CameraOriginSync:ISystem {
    public void Update(Entity Entity,ref Transform Transform,ref Camera Camera,EngineHost Host,ref State State){
        // ADR-0070 B1：Scene Designer のカメラがシーンカメラに優先する。LevelLoad が今フレームの姿勢をすでに設定した。
        // ここでシーンカメラの姿勢を取得すると、すべてのオブジェクトを
        // 実際の表示に使わないカメラ基準で描画してしまう（Designer のホイール操作や軌道操作がビューに反映されなくなる）。
        if(Host.EditorCamera is not null){
            return;
        }
        if(Camera.Active
            &&RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform CameraWorld,out var CameraFrame)
                ==FixedTransformResolveStatus.Success
            &&CameraWorld.TryGetCameraBasis(out Vector3 Forward,out Vector3 Up)
                ==FixedTransformStatus.Success
            &&RenderCamera.TryNormalizeOrientation(Forward,Up,
                out _,out _)){
            LevelLoad.ApplyAutomationCamera(Host,Entity,State.World,ref CameraWorld);
            var Grid=LevelLoad.TryGetPixelGrid(CameraWorld,Camera);
            CameraWorld=LevelLoad.SnapToPixels(CameraWorld,Camera);
            Host.SetCameraPose(CameraWorld,CameraFrame,Grid);
            if(Host.IsPortable){ Host.PortableScene.SetCamera(CameraWorld,Camera); }
            // M0107：カメラが属するキャラクターを自動化レポートに含める（追従が遅れるカメラでは現在位置が分からない）。
            Host.AutomationFocusPosition=null;
            if(State.World.TryGetComponent(Entity,out Parent Hanger)
                &&RuntimeWorldTransform.TryResolveWorld(Hanger.Value,State.World,out FixedAffineTransform HangerWorld,out _)==FixedTransformResolveStatus.Success
                &&HangerWorld.M41.TryToSingle(out var HangerR)&&HangerWorld.M42.TryToSingle(out var HangerU)&&HangerWorld.M43.TryToSingle(out var HangerF)){
                Host.AutomationFocusPosition=new Vector3(HangerR,HangerU,HangerF);
            }
        }
    }
}

/// <summary>
/// M0099（ADR-0076）：有効な <see cref="RadialObserver"/> をそれぞれ、アクティブカメラが放射カメラの場合の観測者カメラプレビューにする。ゲーム実行時専用。
/// エディターカメラ使用中は、エディター側のプレビューが優先する。
/// </summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
public struct RadialObserverSync:ISystem {
    public void Update(Entity Entity,ref Transform Transform,ref RadialObserver Observer,EngineHost Host,ref State State){
        if(!Observer.Enabled||Host.EditorCamera is not null||Host.Renderer is not{ }Renderer){
            return;
        }
        if(LightTransform.TryGetRectanglePose(Entity,State.World,Host,out var Eye,out var Forward,out var Up,out _)!=FixedTransformStatus.Success){
            return;
        }
        if(RadialObserverView.TryCreatePreview(Host.RenderCamera,Renderer.SurfaceWidth,Renderer.SurfaceHeight,Observer,Eye,Forward,Up,out var Preview)){
            Host.AddRadialObserverPreview(Preview);
        }
    }
}

/// <summary>放射カメラの観測者プレビュー（M0099、Omni 仕様の「Observer view」）。</summary>
internal static class RadialObserverView {
    /// <summary>
    /// 放射カメラの周囲を圧縮したワールドをインセットに描画する。<paramref name="Center"/> はレンダリング原点であり、<paramref name="EyeFromCenter"/>
    ///  から <paramref name="Forward"/> / <paramref name="Up"/> 方向を見る。遠平面は圧縮後のワールド全体を囲む。カメラが放射カメラでない場合、または値を
    /// 使用できない場合は false。
    /// </summary>
    internal static bool TryCreatePreview(in RenderCamera Center,int SurfaceWidth,int SurfaceHeight,in RadialObserver Observer,
        Vector3 EyeFromCenter,Vector3 Forward,Vector3 Up,out RenderCameraPreview Preview){
        Preview=default;
        if(SurfaceWidth<=0||SurfaceHeight<=0||Center.Orthographic
            ||!RadialDepthCurve.TryCreate(Center.RadialTransitionMeters,out var Curve)
            ||!RadialDepthProjection.TryCreate(Curve,Center.NearZ,Center.FarZ,Center.FovYRadians,SurfaceWidth/(float)SurfaceHeight,out var Projection)){
            return false;
        }
        var X=(int)MathF.Round(Observer.ViewportX*SurfaceWidth);
        var Y=(int)MathF.Round(Observer.ViewportY*SurfaceHeight);
        var Width=(int)MathF.Round(Observer.ViewportWidth*SurfaceWidth);
        var Height=(int)MathF.Round(Observer.ViewportHeight*SurfaceHeight);
        if(Width<1||Height<1||!float.IsFinite(Observer.NearZ)||Observer.NearZ<=0f
            ||!(Observer.FovYRadians>0f&&Observer.FovYRadians<MathF.PI)){
            return false;
        }
        var Far=EyeFromCenter.Length()+1.05f*Projection.ObservedWorldRadius;
        if(!float.IsFinite(Far)||Far<=Observer.NearZ){
            return false;
        }
        var View=RenderCamera.CreateFirstPerson(Vector3.Zero);
        if(!View.TrySetWorldOrientation(Forward,Up)){
            return false;
        }
        var ViewProjection=View.GetView()*Matrix4x4.CreatePerspectiveFieldOfView(Observer.FovYRadians,Width/(float)Height,Observer.NearZ,Far);
        Preview=new RenderCameraPreview(X,Y,Width,Height,ViewProjection,EyeFromCenter,
            Depth:RenderViewDepth.ForObserver(Projection,Vector3.Zero),MarkRadialCenter:Observer.ShowCenterCamera);
        return true;
    }
}
