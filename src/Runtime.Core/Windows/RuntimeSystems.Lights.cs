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

/// <summary>Transformの位置とローカル+Zを、ライト用のScale非依存なワールド入力へ写像する。</summary>
internal static class LightTransform {
    internal static FixedTransformStatus TryGetRectanglePose(Entity Entity,EcsWorld World,EngineHost Host,
        out Vector3 Position,out Vector3 Forward,out Vector3 Up,out FixedTransformResolveStatus ResolveStatus){
        var Status=RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,World,Host,out var Matrix,out ResolveStatus);
        Position=default;Forward=default;Up=default;
        if(Status!=FixedTransformStatus.Success){return Status;}
        var Z=Vector3.TransformNormal(Vector3.UnitZ,Matrix);
        var Y=Vector3.TransformNormal(Vector3.UnitY,Matrix);
        if(!float.IsFinite(Z.LengthSquared())||!float.IsFinite(Y.LengthSquared())||Z.LengthSquared()<=1e-12f||Y.LengthSquared()<=1e-12f){return FixedTransformStatus.NonInvertible;}
        Forward=Vector3.Normalize(Z);
        var Right=Vector3.Cross(Vector3.Normalize(Y),Forward);
        if(Right.LengthSquared()<=1e-12f){return FixedTransformStatus.NonInvertible;}
        Up=Vector3.Normalize(Vector3.Cross(Forward,Vector3.Normalize(Right)));
        Position=Matrix.Translation;
        return FixedTransformStatus.Success;
    }
    /// <summary>光源が伸びる向き（物体の上）。伸びない光源と、向きが決まらない物体では 0。</summary>
    internal static Vector3 SourceAxis(Entity Entity,EcsWorld World,EngineHost Host,LightSourceSize Size){
        if(Size.LengthMeters>0f&&TryGetRectanglePose(Entity,World,Host,out _,out _,out var Up,out _)==FixedTransformStatus.Success){ return Up; }
        return Vector3.Zero;
    }
    public static FixedTransformStatus TryGetCameraRelativePose(
        Entity Entity,EcsWorld EcsWorld,EngineHost Host,
        out Vector3 Position,
        out Vector3 Forward,
        out FixedTransformResolveStatus ResolveStatus)=>
        RuntimeWorldTransform.TryGetCameraRelativePose(
            Entity,EcsWorld,Host,out Position,out Forward,out ResolveStatus);
}

internal static class LightValidation {
    internal static int Count(Entity Entity,EcsWorld World)=>
        (World.TryGetComponent(Entity,out DirectionalLight _)?1:0)
        +(World.TryGetComponent(Entity,out PointLight _)?1:0)
        +(World.TryGetComponent(Entity,out SpotLight _)?1:0)
        +(World.TryGetComponent(Entity,out RectAreaLight _)?1:0);
    internal static string? SceneFailure(Entity Entity,EcsWorld World){
        if(Count(Entity,World)!=1){return "LightMultiplicity";}
        if(!World.TryGetComponent(Entity,out Transform _)){return "Transform";}
        if(World.TryGetComponent(Entity,out LightShadow Shadow)&&!Shadow.Bias.IsValid){return "LightShadow.Bias";}
        return null;
    }
    /// <summary>ノードの<see cref="LightVisibility"/>によってライトが非表示になっている。通常どおり検査するが、描画には送信しない。</summary>
    internal static bool Hidden(Entity Entity,EcsWorld World)=>World.TryGetComponent(Entity,out LightVisibility Visibility)&&!Visibility.Visible;
    internal static LightShadowSettings? Shadow(Entity Entity,EcsWorld World)=>
        World.TryGetComponent(Entity,out LightShadow Value)?new LightShadowSettings(Value.Priority,Value.Bias):null;
}
// ADR-0073：[SystemOrder]の下でPresentationシステムが持っていた順序を、1つのチェーンとして維持する。
// OrbitCameraUpdate、ここで宣言されたシステムの順、アニメーションシステム、SkinnedMeshSync、
// audio、Presentの順にする。データ依存のないシステム間の辺は、解析後に緩和できる可能性がある。
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(AIGameEngine.Runtime.Character.OrbitCameraUpdate))]
public struct LightShadowValidation:ISystem {
    public void Update(Entity Entity,in LightShadow Shadow,ref LightShadowRuntime Runtime,in State State){
        Runtime.InvalidProperty=LightValidation.SceneFailure(Entity,State.World);
    }
}

[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
public struct DirectionalLightSync:ISystem {
    public void Update(Entity Entity,ref DirectionalLight Light,ref DirectionalLightRuntime Runtime,EngineHost Host,ref State State){
        Runtime.InvalidProperty=LightValidation.SceneFailure(Entity,State.World);
        if(Runtime.InvalidProperty is not null){return;}
        if(!Light.Color.IsValid){Runtime.InvalidProperty="Color";return;}
        if(!Light.Illuminance.IsValid){Runtime.InvalidProperty="Illuminance";return;}
        if(LightValidation.Hidden(Entity,State.World)){return;}
        if(!Host.IsPortable&&Host.Renderer is null){return;}
        var Shadow=LightValidation.Shadow(Entity,State.World);
        FixedTransformStatus Status=LightTransform.TryGetCameraRelativePose(
            Entity,State.World,Host,out _,out Vector3 Forward,out FixedTransformResolveStatus ResolveStatus);
        Runtime.LastTransformStatus=Status;
        Runtime.LastWorldResolveStatus=ResolveStatus;
        if(Status==FixedTransformStatus.Success){
            Runtime.LastWorldForward=Forward;
            Runtime.HasLastWorldForward=true;
        }else if(!Runtime.HasLastWorldForward){
            return;
        }
        var Submission=new DirectionalLightSubmission(Runtime.LastWorldForward,Light.Color,Light.Illuminance,Shadow);
        if(!Submission.IsValid){Runtime.InvalidProperty="Submission";return;}
        if(Host.IsPortable){
            Host.PortableScene.AddDirectionalLight(Submission);
        }else{
            try{ Host.Renderer!.AddDirectionalLight(Submission); }
            catch(ArgumentException Error){ Runtime.InvalidProperty=Error is ArgumentOutOfRangeException RangeError?RangeError.ParamName??"Submission":"Submission"; }
        }
    }
}

[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(DirectionalLightSync))]
public struct AmbientLightSync:ISystem {
    public void Update(ref AmbientLight Light,EngineHost Host,ref State State){
        var Ambient=new Vector3(Light.ColorR,Light.ColorG,Light.ColorB)*Light.Intensity;
        // 型付きライトの場合と同様に、レンダラーが使用できない値なら最後に使用可能だった値を維持する。負の放射輝度はトーン
        // マッパーによって白くなり、範囲を超える値も使用できない。
        if(Light.ColorR>=0f&&Light.ColorG>=0f&&Light.ColorB>=0f&&Light.Intensity>=0f
            &&float.IsFinite(Ambient.X)&&float.IsFinite(Ambient.Y)&&float.IsFinite(Ambient.Z)){
            Host.Renderer?.SetAmbientLight(Ambient);
        } else {
            Host.Environment.InvalidReason=nameof(AmbientLight);
        }
        Host.Environment.AmbientSubmitted=true;
    }
}

/// <summary>環境コンポーネントを収集する（ADR-0069）。EngineHost は描画前に一度だけ送信する。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(AmbientLightSync))]
public struct EnvironmentCollect:ISystem {
    public void Update(ref DirectionalShadowRendering Value,EngineHost Host,ref State State){
        Host.Environment.DirectionalShadows=Value;
    }
    public void Update(ref SkyAtmosphere Value,EngineHost Host,ref State State){
        Host.Environment.Atmosphere=Value;
    }
    public void Update(ref SkyLight Value,EngineHost Host,ref State State){
        Host.Environment.SkyLight=Value;
    }
    public void Update(Entity Entity,ref PostProcessVolume Value,EngineHost Host,ref State State){
        var Outside=0f;
        if(!Value.Unbound){
            if(RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var Matrix,out _)!=FixedTransformStatus.Success
                ||!Value.HalfExtent.TryToSingle(out Vector3 Half)){
                Host.Environment.InvalidReason="PostProcessVolume.Transform";
                return;
            }
            Outside=DistanceToBox(Matrix,Half);
        }
        Host.Environment.AddPostProcess(Value,Value.WeightAt(Outside));
    }
    /// <summary>カメラ（原点）から箱の表面までの距離（m）。中なら 0。箱は <paramref name="Matrix"/> の軸に沿う。</summary>
    private static float DistanceToBox(in Matrix4x4 Matrix,Vector3 Half){
        var Sum=0f;
        foreach(var (Axis,Extent) in (ReadOnlySpan<(Vector3,float)>)[(new(Matrix.M11,Matrix.M12,Matrix.M13),Half.X),(new(Matrix.M21,Matrix.M22,Matrix.M23),Half.Y),(new(Matrix.M31,Matrix.M32,Matrix.M33),Half.Z)]){
            var Scale=Axis.Length();
            if(!(Scale>0f)){ return float.PositiveInfinity; }
            var Over=MathF.Abs(Vector3.Dot(Matrix.Translation,Axis)/Scale)-MathF.Abs(Extent)*Scale;
            if(Over>0f){ Sum+=Over*Over; }
        }
        return MathF.Sqrt(Sum);
    }
    public void Update(ref ExponentialHeightFog Value,EngineHost Host,ref State State){
        Host.Environment.Fog=Value;
    }
    public void Update(Entity Entity,ref GlobalIlluminationVolume Value,EngineHost Host,ref State State){
        // プローブ格子は各オブジェクトと同様、レンダラーのカメラ相対座標に配置する。そのため、
        // ボリュームの絶対位置が float の境界を越えて渡されることはない。
        if(RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var Matrix,out _)!=FixedTransformStatus.Success){
            Host.Environment.InvalidReason="GlobalIlluminationVolume.Transform";
            return;
        }
        Host.Environment.GlobalIllumination=Value;
        Host.Environment.GlobalIlluminationCenter=Matrix.Translation;
    }
    public void Update(ref VolumetricCloud Value,EngineHost Host,ref State State){
        Host.Environment.Clouds=Value;
    }
    public void Update(ref GlobalDistanceField Value,EngineHost Host,ref State State){
        Host.Environment.DistanceField=Value;
    }
    public void Update(Entity Entity,ref SkySphere Value,EngineHost Host,ref State State){
        // ADR-0078/M0110：プローブボリュームと同様に、球の中心をカメラ相対のレンダリング空間に置く。
        if(RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var Matrix,out _)!=FixedTransformStatus.Success){
            Host.Environment.InvalidReason="SkySphere.Transform";
            return;
        }
        Host.Environment.SkySphere=Value;
        Host.Environment.SkySphereCenter=Matrix.Translation;
    }
}

[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(EnvironmentCollect))]
public struct HeightFogSync:ISystem {
    public void Update(ref HeightFog Fog,EngineHost Host,ref State State){
        Host.Renderer?.SetFog(
            new FogParams(Fog.Density,Fog.HeightFalloff,new Vector3(Fog.ColorR,Fog.ColorG,Fog.ColorB)));
    }
}

[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(HeightFogSync))]
public struct PointLightSync:ISystem {
    public void Update(Entity Entity,ref PointLight Light,ref PointLightRuntime Runtime,EngineHost Host,ref State State){
        Runtime.InvalidProperty=LightValidation.SceneFailure(Entity,State.World);
        if(Runtime.InvalidProperty is not null){return;}
        if(!Light.SourceSize.IsValid){Runtime.InvalidProperty="SourceSize";return;}
        if(!Light.Falloff.IsValid){Runtime.InvalidProperty="Falloff";return;}
        if(!Light.Color.IsValid){Runtime.InvalidProperty="Color";return;}
        if(!Light.Flux.IsValid){Runtime.InvalidProperty="Flux";return;}
        if(!Light.Range.IsValid){Runtime.InvalidProperty="Range";return;}
        if(LightValidation.Hidden(Entity,State.World)){return;}
        var Shadow=LightValidation.Shadow(Entity,State.World);
        if(Host.Renderer is { }Renderer){
            FixedTransformStatus Status=LightTransform.TryGetCameraRelativePose(
                Entity,State.World,Host,out Vector3 Position,out _,out FixedTransformResolveStatus ResolveStatus);
            Runtime.LastTransformStatus=Status;
            Runtime.LastWorldResolveStatus=ResolveStatus;
            if(Status==FixedTransformStatus.Success){
                Runtime.LastCameraRelativePosition=Position;
                Runtime.HasLastCameraRelativePosition=true;
            } else if(!Runtime.HasLastCameraRelativePosition){
                return;
            }
            var Submission=new PointLightSubmission(Runtime.LastCameraRelativePosition,Light.Color,Light.Flux,Light.Range,Shadow,Light.SourceSize,LightTransform.SourceAxis(Entity,State.World,Host,Light.SourceSize),Light.Falloff);
            if(!Submission.IsValid){Runtime.InvalidProperty="Submission";return;}
            try{ Renderer.AddPointLight(Submission); }
            catch(ArgumentException Error){ Runtime.InvalidProperty=Error is ArgumentOutOfRangeException RangeError?RangeError.ParamName??"Submission":"Submission"; }
        }
    }
}

[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(PointLightSync))]
public struct SpotLightSync:ISystem {
    public void Update(Entity Entity,ref SpotLight Light,ref SpotLightRuntime Runtime,EngineHost Host,ref State State){
        Runtime.InvalidProperty=LightValidation.SceneFailure(Entity,State.World);
        if(Runtime.InvalidProperty is not null){return;}
        if(!Light.Color.IsValid){Runtime.InvalidProperty="Color";return;}
        if(!Light.Flux.IsValid){Runtime.InvalidProperty="Flux";return;}
        if(!Light.Range.IsValid){Runtime.InvalidProperty="Range";return;}
        if(!Light.Cone.IsValid){Runtime.InvalidProperty="Cone";return;}
        if(!Light.SourceSize.IsValid){Runtime.InvalidProperty="SourceSize";return;}
        if(!Light.Falloff.IsValid){Runtime.InvalidProperty="Falloff";return;}
        if(LightValidation.Hidden(Entity,State.World)){return;}
        var Shadow=LightValidation.Shadow(Entity,State.World);
        if(Host.Renderer is { }Renderer){
            FixedTransformStatus Status=LightTransform.TryGetCameraRelativePose(
                Entity,State.World,Host,out Vector3 Position,out Vector3 Forward,out FixedTransformResolveStatus ResolveStatus);
            Runtime.LastTransformStatus=Status;
            Runtime.LastWorldResolveStatus=ResolveStatus;
            if(Status==FixedTransformStatus.Success){
                Runtime.LastCameraRelativePosition=Position;
                Runtime.LastWorldForward=Forward;
                Runtime.HasLastCameraRelativePosition=true;
                Runtime.HasLastWorldForward=true;
            } else if(!Runtime.HasLastCameraRelativePosition||!Runtime.HasLastWorldForward){
                return;
            }
            var Submission=new SpotLightSubmission(Runtime.LastCameraRelativePosition,Runtime.LastWorldForward,Light.Color,Light.Flux,Light.Range,Light.Cone,Shadow,Light.SourceSize,LightTransform.SourceAxis(Entity,State.World,Host,Light.SourceSize),Light.Falloff);
            if(!Submission.IsValid){Runtime.InvalidProperty="Submission";return;}
            try{ Renderer.AddSpotLight(Submission); }
            catch(ArgumentException Error){ Runtime.InvalidProperty=Error is ArgumentOutOfRangeException RangeError?RangeError.ParamName??"Submission":"Submission"; }
        }
    }
}

[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SpotLightSync))]
public struct RectAreaLightSync:ISystem {
    public void Update(Entity Entity,ref RectAreaLight Light,ref RectAreaLightRuntime Runtime,EngineHost Host,ref State State){
        Runtime.InvalidProperty=LightValidation.SceneFailure(Entity,State.World);
        if(Runtime.InvalidProperty is not null){return;}
        if(!Light.Color.IsValid){Runtime.InvalidProperty="Color";return;}
        if(!Light.Luminance.IsValid){Runtime.InvalidProperty="Luminance";return;}
        if(!Light.Size.IsValid){Runtime.InvalidProperty="Size";return;}
        if(!Light.Range.IsValid){Runtime.InvalidProperty="Range";return;}
        if(LightValidation.Hidden(Entity,State.World)){return;}
        var Shadow=LightValidation.Shadow(Entity,State.World);
        if(Host.Renderer is { }Renderer){
            FixedTransformStatus Status=LightTransform.TryGetRectanglePose(
                Entity,State.World,Host,out Vector3 Position,out Vector3 Forward,out Vector3 Up,out FixedTransformResolveStatus ResolveStatus);
            Runtime.LastTransformStatus=Status;
            Runtime.LastWorldResolveStatus=ResolveStatus;
            if(Status==FixedTransformStatus.Success){
                Runtime.LastCameraRelativePosition=Position;
                Runtime.LastWorldForward=Forward;
                Runtime.LastWorldUp=Up;
                Runtime.HasLastCameraRelativePosition=true;
                Runtime.HasLastWorldForward=true;
            } else if(!Runtime.HasLastCameraRelativePosition||!Runtime.HasLastWorldForward){
                return;
            }
            var Submission=new RectAreaLightSubmission(Runtime.LastCameraRelativePosition,Runtime.LastWorldForward,Runtime.LastWorldUp,Light.Color,Light.Luminance,Light.Size,Light.Range,Shadow);
            if(!Submission.IsValid){Runtime.InvalidProperty="Submission";return;}
            try{ Renderer.AddRectAreaLight(Submission); }
            catch(ArgumentException Error){ Runtime.InvalidProperty=Error is ArgumentOutOfRangeException RangeError?RangeError.ParamName??"Submission":"Submission"; }
        }
    }
}

[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(TransformSync))]
public struct EmissiveMeshLightSync:ISystem {
    public void Update(
        Entity Entity,
        ref Transform Transform,
        ref EmissiveMeshLighting Lighting,
        VirtualObjectReadiness VirtualObjects,
        EngineHost Host,
        ref State State){
        if(Lighting.HasSourceEntity&&!RenderRoster.IsDrawnSource(Lighting.SourceEntity,State.World)&&Host.Roster?.IsDrawnByPlugin(Lighting.SourceEntity,State.World)!=true){
            State.World.DestroyDeferred(Entity);
            return;
        }
        if(Host.Renderer is { }Renderer){
            Entity SourceEntity=Lighting.HasSourceEntity?Lighting.SourceEntity:Entity;
            // 完全に隠した物（MeshVisibility の両方が無効、選ばれていない段）と、間接光に関わらない物は照らさない。発光の倍率は、材質と同じく照明にも掛ける。
            if(State.World.TryGetComponent(SourceEntity,out MeshVisibility Visibility)&&(!Visibility.AffectsIndirectLight||!Visibility.VisibleToCamera&&!Visibility.CastsShadow)){ return; }
            if(VirtualObjects.HasLevels&&VirtualObjectVisibility.IsHidden(SourceEntity,State.World)){ return; }
            var EmissiveScale=1f;
            if(State.World.TryGetComponent(SourceEntity,out MeshEmissive Emissive)&&float.IsFinite(Emissive.Scale)){ EmissiveScale=MathF.Max(0f,Emissive.Scale); }
            if(EmissiveScale==0f){ return; }
            FixedTransformStatus Status=RuntimeWorldTransform.TryGetCameraRelativeMatrix(
                SourceEntity,State.World,Host,out Matrix4x4 CameraRelativeWorld,
                out FixedTransformResolveStatus ResolveStatus);
            Lighting.LastTransformStatus=Status;
            Lighting.LastWorldResolveStatus=ResolveStatus;
            if(Status==FixedTransformStatus.Success){
                Lighting.LastCameraRelativeWorld=CameraRelativeWorld;
                Lighting.HasLastCameraRelativeWorld=true;
            } else if(!Lighting.HasLastCameraRelativeWorld){
                return;
            }

            var ObjectWorld=Lighting.MeshLocalTransform*Lighting.LastCameraRelativeWorld;
            var Nits=Lighting.EmissiveNits*EmissiveScale;
            var Moved=ObjectWorld.Translation-Lighting.PatchWorld.Translation;
            var Kept=ObjectWorld;
            Kept.Translation=Lighting.PatchWorld.Translation;
            // 三角形を分けて並べ直すのは重い。向き・大きさ・明るさが同じ間は、場所だけずらす。
            if(Lighting.Patches is not{ } Patches||Kept!=Lighting.PatchWorld||Nits!=Lighting.PatchNits){
                Lighting.Patches=Patches=EmissivePatchBuilder.Build(
                    new EmissivePatchBuildInput {
                        Positions=Lighting.Mesh.Positions,
                        Indices=Lighting.Mesh.Indices,
                        ObjectWorld=ObjectWorld,
                        EmissiveNits=Nits,
                        EmissiveTextureLuminanceScale=Lighting.EmissiveTextureLuminanceScale,
                    });
                Lighting.PatchWorld=ObjectWorld;
                Lighting.PatchNits=Nits;
                Moved=Vector3.Zero;
            }
            foreach(var Patch in Patches){
                Renderer.SubmitEmissivePatch(Patch with { Center=Patch.Center+Moved },Lighting.RangeMeters,Lighting.CastsShadows,Lighting.ShadowPriority,Lighting.ShadowBiasMeters,Lighting.ObjectIndex);
            }
        }
    }
}
