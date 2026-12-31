using System.Numerics;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.World;
using EcsWorld=AIGameEngine.Entities.World;

namespace AIGameEngine.Runtime.Windows;

/// <summary>固定小数点ワールド変換のうち、カメラと座標枠を必要とするカメラ相対部分。ワールド変換自体の解決処理は <see cref="WorldTransform"/>（Entities）へ委譲する。</summary>
public static class RuntimeWorldTransform{
    public static FixedTransformResolveStatus TryResolveWorld(
        Entity Entity,EcsWorld EcsWorld,out FixedAffineTransform World)=>
        WorldTransform.TryResolveWorld(Entity,EcsWorld,out World);

    public static FixedTransformResolveStatus TryResolveWorld(
        Entity Entity,EcsWorld EcsWorld,out FixedAffineTransform World,out ReferenceFrameId Frame)=>
        WorldTransform.TryResolveWorld(Entity,EcsWorld,out World,out Frame);

    public static bool TryGetLocalTransform(
        Entity Entity,EcsWorld EcsWorld,out Transform Transform,out bool HasTransform)=>
        WorldTransform.TryGetLocalTransform(Entity,EcsWorld,out Transform,out HasTransform);

    public static FixedTransformStatus TryToCameraRelativeMatrix(
        in FixedAffineTransform ObjectWorld,ReferenceFrameId ObjectFrame,
        in FixedAffineTransform CameraWorld,ReferenceFrameId CameraFrame,
        ReferenceFrameSnapshot Frames,out Matrix4x4 Matrix){
        ArgumentNullException.ThrowIfNull(Frames);
        if(!Frames.TryTransformAffine(ObjectWorld.Logical,ObjectFrame,CameraFrame,out var ObjectInCameraFrame)){
            Matrix=default;
            return FixedTransformStatus.NumericOverflow;
        }
        return FixedAffineTransform.FromLogical(ObjectInCameraFrame).TryToCameraRelativeMatrix(CameraWorld,out Matrix);
    }
    /// <summary>Entity の固定小数点による完全なワールド変換を解決し、完全な固定小数点カメラワールド原点を差し引いた後、相対アフィン行列を一度だけ float に変換する。</summary>
    public static FixedTransformStatus TryGetCameraRelativeMatrix(
        Entity Entity,EcsWorld EcsWorld,EngineHost Host,
        out Matrix4x4 Matrix,
        out FixedTransformResolveStatus ResolveStatus)=>
        TryGetCameraRelativeMatrix(Entity,EcsWorld,Host,null,out Matrix,out ResolveStatus);

    /// <summary><paramref name="Cache"/> を渡すと、前のフレームから変わっていないワールド変換を使い回す。答えは同じ。</summary>
    internal static FixedTransformStatus TryGetCameraRelativeMatrix(
        Entity Entity,EcsWorld EcsWorld,EngineHost Host,WorldTransformCache?Cache,
        out Matrix4x4 Matrix,
        out FixedTransformResolveStatus ResolveStatus){
        ArgumentNullException.ThrowIfNull(Host);
        if(!Host.TryGetCameraPose(out FixedAffineTransform CameraWorld,out ReferenceFrameId CameraFrame)){
            Matrix=default;
            ResolveStatus=FixedTransformResolveStatus.MissingTransform;
            return FixedTransformStatus.FloatConversionOverflow;
        }

        FixedAffineTransform World;
        ReferenceFrameId ObjectFrame;
        if(Cache is null){
            ResolveStatus=TryResolveWorld(Entity,EcsWorld,out World,out ObjectFrame);
        }else{
            ResolveStatus=Cache.TryResolveWorld(Entity,EcsWorld,out World,out ObjectFrame);
        }
        if(ResolveStatus!=FixedTransformResolveStatus.Success){
            Matrix=default;
            return ToTransformStatus(ResolveStatus);
        }
        if(!Host.FrameSnapshot.Contains(ObjectFrame)||!Host.FrameSnapshot.Contains(CameraFrame)){
            Matrix=default;
            ResolveStatus=FixedTransformResolveStatus.FrameMismatch;
            return FixedTransformStatus.NonInvertible;
        }
        if(Host.CameraPixelGrid is {}Grid&&ObjectFrame==CameraFrame){
            World=SnapToGrid(Entity,EcsWorld,World,Grid);
        }
        return TryToCameraRelativeMatrix(
            World,ObjectFrame,CameraWorld,CameraFrame,Host.FrameSnapshot,out Matrix);
    }

    /// <summary>
    /// 描画に使う位置を、カメラと同じ格子にそろえる。部品どうしがずれないように、まとまりの元の物を基準にして、同じ量だけ動かす。
    /// 元の物は、親をたどって最後に見つかる、原点から動かした <see cref="Transform"/> を持つ物。原点に置いたまとめ役は数えない。
    /// </summary>
    private static FixedAffineTransform SnapToGrid(Entity Entity,in EcsWorld EcsWorld,in FixedAffineTransform World,in PixelGrid Grid){
        var Anchor=Entity;
        var Current=Entity;
        while(true){
            if(EcsWorld.TryGetComponent(Current,out Transform Local)&&Local.Position!=Logical.Vector3.Zero){Anchor=Current;}
            if(!EcsWorld.TryGetComponent(Current,out Parent Parent)){break;}
            Current=Parent.Value;
        }
        var Basis=World;
        if(Anchor!=Entity&&TryResolveWorld(Anchor,EcsWorld,out Basis)!=FixedTransformResolveStatus.Success){return World;}
        var Position=new Logical.Vector3(Basis.M41,Basis.M42,Basis.M43);
        var Offset=PixelSnap.Snap(Position,Grid.Right,Grid.Up,Grid.Step)-Position;
        return FixedAffineTransform.FromLogical(new LogicalAffineTransform(
            new Logical.Vector3(World.M11,World.M12,World.M13),
            new Logical.Vector3(World.M21,World.M22,World.M23),
            new Logical.Vector3(World.M31,World.M32,World.M33),
            new Logical.Vector3(World.M41,World.M42,World.M43)+Offset));
    }

    public static FixedTransformStatus TryGetCameraRelativePose(
        Entity Entity,EcsWorld EcsWorld,EngineHost Host,
        out Vector3 Position,
        out Vector3 Forward,
        out FixedTransformResolveStatus ResolveStatus){
        FixedTransformStatus Status=TryGetCameraRelativeMatrix(
            Entity,EcsWorld,Host,out Matrix4x4 Matrix,out ResolveStatus);
        if(Status!=FixedTransformStatus.Success){
            Position=default;
            Forward=default;
            return Status;
        }

        Position=Matrix.Translation;
        Vector3 WorldForward=Vector3.TransformNormal(Vector3.UnitZ,Matrix);
        if(!float.IsFinite(WorldForward.X)||!float.IsFinite(WorldForward.Y)
            ||!float.IsFinite(WorldForward.Z)||WorldForward.LengthSquared()<=1e-12f){
            Position=default;
            Forward=default;
            return FixedTransformStatus.NonInvertible;
        }

        Forward=Vector3.Normalize(WorldForward);
        return FixedTransformStatus.Success;
    }

    public static FixedTransformStatus ToTransformStatus(FixedTransformResolveStatus Status)=>Status switch{
        FixedTransformResolveStatus.Success=>FixedTransformStatus.Success,
        FixedTransformResolveStatus.NumericOverflow=>FixedTransformStatus.NumericOverflow,
        FixedTransformResolveStatus.NonInvertible=>FixedTransformStatus.NonInvertible,
        FixedTransformResolveStatus.FrameMismatch=>FixedTransformStatus.NonInvertible,
        _=>FixedTransformStatus.NonInvertible,
    };
}
