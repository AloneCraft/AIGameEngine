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

/// <summary><see cref="StaticMesh"/> があり、まだ描画されていない Entity に、レンダラーのオブジェクトを割り当てる（ADR-0078/M0105）。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsBefore(typeof(TransformSync))]
public struct StaticMeshBind:ISystem {
    public void Update(Entity Entity,ref Transform Transform,ref StaticMesh Mesh,EngineHost Host,ref State State){
        Host.Roster?.BindStaticMesh(Entity,in Transform,in Mesh,Host,ref State);
        if(Host.IsPortable){ Host.PortableScene.AddModel(Entity,Mesh.AssetPath,Host); }
    }
}

/// <summary><see cref="PlacedMeshes"/> に対して同じ処理を行う。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsBefore(typeof(TransformSync))]
public struct PlacedMeshesBind:ISystem {
    public void Update(Entity Entity,ref Transform Transform,ref PlacedMeshes Mesh,EngineHost Host,ref State State){
        Host.Roster?.BindPlacedMeshes(Entity,in Transform,in Mesh,Host,ref State);
    }
}

/// <summary><see cref="PrimitiveMesh"/> に対して同じ処理を行う（ADR-0078/M0105）。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsBefore(typeof(TransformSync))]
public struct PrimitiveMeshBind:ISystem {
    public void Update(Entity Entity,ref Transform Transform,ref PrimitiveMesh Mesh,EngineHost Host,ref State State){
        Host.Roster?.BindPrimitiveMesh(Entity,in Transform,in Mesh,Host,ref State);
        if(Host.IsPortable){ Host.PortableScene.AddPrimitive(Entity,Mesh.Type,Host); }
    }
}

/// <summary>レベル読み込み後に追加された <see cref="SkeletalMesh"/>（再生成されたキャラクターなど）に、レンダラーのオブジェクトを割り当てる（ADR-0078/M0107）。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsAfter(typeof(AIGameEngine.Runtime.Animation.SkeletalMeshSetup))]
[RunsBefore(typeof(TransformSync))]
public struct SkeletalMeshBind:ISystem {
    public void Update(Entity Entity,ref Transform Transform,ref SkeletalMesh Mesh,EngineHost Host,ref State State){
        Host.Roster?.BindSkeletalMesh(Entity,in Transform,in Mesh,Host,ref State);
        if(Host.IsPortable){ Host.PortableScene.AddModel(Entity,Mesh.AssetPath,Host); }
    }
}

[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SkinnedMeshSync))]
public struct AudioFrameBegin:ISystem {
    public void Update(ref AppHostRuntime Runtime,EngineHost Host,ref State State){
        Host.BeginAudioFrame();
    }
}

[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(AudioFrameBegin))]
public struct AudioListenerSync:ISystem {
    public void Update(Entity Entity,ref Transform Transform,ref AudioListener Listener,EngineHost Host,ref State State){
        FixedTransformResolveStatus Status=RuntimeWorldTransform.TryResolveWorld(
            Entity,State.World,out FixedAffineTransform Pose,out var Frame);
        if(Status==FixedTransformResolveStatus.Success){ Host.SetAudioListener(Entity,Pose,Frame); }
    }
}

[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(AudioListenerSync))]
public struct AudioSourceSync:ISystem {
    public void Update(Entity Entity,ref Transform Transform,ref AudioSource Source,EngineHost Host,ref State State){
        FixedTransformResolveStatus Status=RuntimeWorldTransform.TryResolveWorld(
            Entity,State.World,out FixedAffineTransform Pose,out var Frame);
        AIGameEngine.Audio.AudioSpatialMix Mix=default;
        if(Status==FixedTransformResolveStatus.Success){
            Host.TrySubmitAudioSource(
                Entity,Pose,Frame,Source.Volume,Source.MinimumDistance,Source.MaximumDistance,Source.Loop,out Mix);
        }
        Host.Sound.Drive(Entity,ref Source,Mix,State.FrameDeltaSeconds);
    }
}


/// <summary>表示されているすべての <see cref="ScreenText"/> をスクリーン UI サービスに渡す（ADR-0078/M0104）。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(AudioSourceSync))]
public struct ScreenTextCollect:ISystem {
    public void Update(in ScreenText Text,ScreenUi Ui){
        Ui.Add(in Text);
    }
}

/// <summary>表示されているすべての <see cref="ScreenImage"/> をスクリーン UI サービスに渡す（ADR-0078/M0104）。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(ScreenTextCollect))]
public struct ScreenImageCollect:ISystem {
    public void Update(in ScreenImage Image,ScreenUi Ui){
        Ui.Add(in Image);
    }
}

/// <summary>画面の絵を写す <see cref="ScreenSnapshot"/> を、スクリーン UI サービスに渡す。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(ScreenImageCollect))]
public struct ScreenSnapshotCollect:ISystem {
    public void Update(in ScreenSnapshot Snapshot,ScreenUi Ui){
        Ui.Add(in Snapshot);
    }
}

/// <summary>フレームの表示直前に、そのフレームのスクリーンレイヤーを設定する（ADR-0078/M0104）。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(ScreenSnapshotCollect))]
public struct ScreenUiSubmit:ISystem {
    public void Update(ref LevelRuntime Runtime,EngineHost Host,SurfaceTextures Textures,ref State State){
        Host.SubmitScreenUi(Textures);
    }
}

[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(ScreenUiSubmit))]
[RunsAfter(typeof(TransformSync))]
public struct Present:ISystem {
    public void Update(ref LevelRuntime Runtime,EngineHost Host,ref State State){
        Host.Sound.Flush(Math.Clamp(State.FrameDeltaSeconds,0f,0.25f));
        if(State.Enabled&&!Host.Present()){ State.Enabled=false; }
    }
}
