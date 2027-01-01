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

[assembly:EcsRegisteredComponent(typeof(Parent))]
[assembly:EcsRegisteredComponent(typeof(AIGameEngine.Runtime.Windows.MeshVisibility))]
[assembly:EcsRegisteredComponent(typeof(AIGameEngine.Runtime.Windows.FirstPersonView))]
[assembly:EcsRegisteredComponent(typeof(AIGameEngine.Runtime.Windows.MeshEmissive))]
[assembly:EcsRegisteredComponent(typeof(AIGameEngine.Runtime.Windows.PrimitiveMaterial))]
[assembly:EcsRegisteredComponent(typeof(LightVisibility))]

namespace AIGameEngine.Runtime.Windows;

[SystemPhase(SystemPhase.FrameInput)]
public struct Window:ISystem{
    private Entity HostEntity;
    private bool HasHostEntity;

    public void Update(Entity Entity,ref AppHost App,ref AppHostRuntime Runtime,EngineHost Host,ref State State){
        if(!this.HasHostEntity){this.HostEntity=Entity;this.HasHostEntity=true;}
        else if(!this.HostEntity.Equals(Entity)){
            throw new InvalidOperationException("Runtime requires exactly one AppHost.");
        }
        if(!Host.PumpPlatformEvents(App)){
            State.Enabled=false;
        }
    }
}

/// <summary>
/// Scene DSLが生成した個別メッシュと環境Componentを一巡収集してから、次フレームで
/// 固定ロースター型StageRendererを構築する。Scene由来の子Archetypeは実System由来の
/// {AppHost,Level}より後ろへ登録されるため、同一フレームで確定してはならない。
/// </summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(LightShadowValidation))]
public struct LevelLoad:ISystem{
    private Entity LevelEntity;
    private bool HasLevelEntity;
    private List<(Entity Entity,Transform Transform,StaticMesh Mesh)>?PendingStaticMeshes;
    private List<(Entity Entity,Transform Transform,PrimitiveMesh Mesh)>?PendingPrimitives;
    private List<(Entity Entity,Transform Transform,SkeletalMesh Mesh)>?PendingSkeletalMeshes;
    private Entity PendingCameraEntity;
    private Camera PendingCamera;
    private int ActiveCameraCount;
    private bool RosterCaptured;
    // ADR-0078/M0107：カメラの所有Pawnが破棄されて新しいPawnが生成されたとき、新しいPawnのカメラへ切り替える。
    private Entity ReplacementCameraEntity;
    private bool HasReplacementCamera;

    public void Update(Entity Entity,ref Transform Transform,ref StaticMesh Mesh,ref State State){
        if(!this.RosterCaptured)(this.PendingStaticMeshes??=[]).Add((Entity,Transform,Mesh));
    }

    /// <summary>
    /// ビューで使う投影設定。Scene Designerがエディターカメラを指定した場合（ADR-0070 B1）は、その視野角とクリップ範囲を使い、
    /// それ以外はシーンカメラの値を使う。露出と深度マッピングはエディター内でもシーンカメラの設定を使い、ゲームと同じ見た目にする。
    /// 放射状ビューは追加コストなしで任意の範囲を表示できるため、シーンカメラが見る範囲を少なくとも含める
    ///（M0099：エディターのフォーカス基準範囲だけでは、放射状深度を使う目的に反する）。エディターでは、デザイナーが構図に収めた範囲も含める（M0100）。
    /// </summary>
    private static void ApplyProjection(ref RenderCamera View,EditorCameraPose?Editor,bool HasSceneCamera,in Camera SceneCamera){
        if(Editor is {}EditorCamera){
            View.FovYRadians=EditorCamera.FovYRadians;
            View.NearZ=EditorCamera.NearZ;
            View.FarZ=EditorCamera.FarZ;
        }else if(HasSceneCamera){
            View.FovYRadians=SceneCamera.FovYRadians;
            View.NearZ=SceneCamera.NearZ;
            View.FarZ=SceneCamera.FarZ;
        }
        if(!HasSceneCamera){
            return;
        }
        // 編集用のカメラは、いつも遠近のあるビューで見る。
        View.Orthographic=Editor is null&&SceneCamera.Projection==CameraProjection.Orthographic;
        View.OrthographicSize=SceneCamera.OrthographicSize;
        // 編集用のカメラでは、粗く描かない。
        View.PixelWidth=0;
        View.PixelHeight=0;
        View.PixelColorLevels=0;
        if(Editor is null){
            View.PixelWidth=SceneCamera.PixelWidth;
            View.PixelHeight=SceneCamera.PixelHeight;
            View.PixelColorLevels=SceneCamera.PixelColorLevels;
        }
        View.ExposureEv100=SceneCamera.ExposureEv100;
        View.RadialTransitionMeters=SceneCamera.RadialTransitionMeters;
        View.NearZ=Editor is {}RadialEditor?MathF.Min(RadialEditor.NearZ,SceneCamera.NearZ):SceneCamera.NearZ;
        View.FarZ=Editor is {}WideEditor?MathF.Max(WideEditor.FarZ,SceneCamera.FarZ):SceneCamera.FarZ;
    }

    /// <summary>
    /// 粗く描く正投影のカメラは、描画に使う位置だけを点の幅にそろえる。動かない物の形がコマごとに変わらないようにする。
    /// 物の位置は、同じ格子（<see cref="TryGetPixelGrid"/>）で <see cref="RuntimeWorldTransform.TryGetCameraRelativeMatrix"/> がそろえる。
    /// ECS の位置は変えない。透視のカメラは点の幅が奥行きで変わるので、そろえない。
    /// </summary>
    internal static FixedAffineTransform SnapToPixels(FixedAffineTransform World,in Camera View){
        if(TryGetPixelGrid(World,View) is not {}Grid){return World;}
        var Forward=new Logical.Vector3(World.M31,World.M32,World.M33);
        var Position=new Logical.Vector3(World.M41,World.M42,World.M43);
        var Right=new Logical.Vector3(World.M11,World.M12,World.M13);
        var Up=new Logical.Vector3(World.M21,World.M22,World.M23);
        return FixedAffineTransform.FromLogical(new LogicalAffineTransform(Right,Up,Forward,PixelSnap.Snap(Position,Grid.Right,Grid.Up,Grid.Step)));
    }

    /// <summary>点の幅にそろえるカメラなら、そろえる向きと幅を返す。そろえないカメラは null。</summary>
    internal static PixelGrid?TryGetPixelGrid(in FixedAffineTransform World,in Camera View){
        if(View.Projection!=CameraProjection.Orthographic||!new PixelLookSettings(View.PixelWidth,View.PixelHeight,0).IsEnabled||!Camera.IsUsableOrthographicSize(View.OrthographicSize)){return null;}
        var Right=new Logical.Vector3(World.M11,World.M12,World.M13);
        var Up=new Logical.Vector3(World.M21,World.M22,World.M23);
        if(!Right.TryNormalize(out var UnitRight)||!Up.TryNormalize(out var UnitUp)
            ||!LogicalScalar.TryDivide(LogicalScalar.FromSingle(View.OrthographicSize),LogicalScalar.FromInt64(View.PixelHeight),out var Step)||Step.IsZero){return null;}
        return new PixelGrid(UnitRight,UnitUp,Step);
    }

    /// <summary>
    /// <paramref name="Renderer"/> が結果を使用できない場合を除き、<paramref name="View"/> に投影（
    /// <see cref="ApplyProjection"/>）を適用する。使用できない場合は <paramref name="View"/> の現在の投影を維持する。使用不能なメンバーのうち最初のものを
    /// 返す。すべて使用可能なら null。
    /// </summary>
    private static string?ProjectIfUsable(ref RenderCamera View,EditorCameraPose?Editor,bool HasSceneCamera,in Camera SceneCamera,RenderServer?Renderer){
        var Projected=View;
        ApplyProjection(ref Projected,Editor,HasSceneCamera,SceneCamera);
        var Invalid=Renderer is null?null:InvalidProjectionProperty(Projected,Renderer.SurfaceWidth/(float)Renderer.SurfaceHeight);
        if(Invalid is null){
            View=Projected;
        }
        return Invalid;
    }

    /// <summary>レンダラーが使用できない <paramref name="View"/> の投影メンバーのうち最初のもの。すべて使用可能なら null。</summary>
    private static string?InvalidProjectionProperty(in RenderCamera View,float AspectRatio){
        if(View.Orthographic){
            if(!Camera.IsUsableOrthographicSize(View.OrthographicSize)){return nameof(Camera.OrthographicSize);}
        }else if(!(View.FovYRadians>0f&&View.FovYRadians<MathF.PI)){
            return nameof(Camera.FovYRadians);
        }
        if(!(float.IsFinite(View.NearZ)&&View.NearZ>0f)){return nameof(Camera.NearZ);}
        if(!(float.IsFinite(View.FarZ)&&View.FarZ>View.NearZ)){return nameof(Camera.FarZ);}
        if(!float.IsFinite(View.ExposureEv100)){return nameof(Camera.ExposureEv100);}
        // 正投影の深度は、近い面からの距離だけで決まる。
        if(View.Orthographic){return null;}
        if(!RadialDepthCurve.TryCreate(View.RadialTransitionMeters,out var Curve)){return nameof(Camera.RadialTransitionMeters);}
        if(!RadialDepthProjection.TryCreate(Curve,View.NearZ,View.FarZ,View.FovYRadians,AspectRatio,out _)){return nameof(Camera.FarZ);}
        return null;
    }

    public void Update(Entity Entity,ref Transform Transform,ref PrimitiveMesh Mesh,ref State State){
        if(!this.RosterCaptured)(this.PendingPrimitives??=[]).Add((Entity,Transform,Mesh));
    }

    public void Update(Entity Entity,ref Transform Transform,ref SkeletalMesh Mesh,ref State State){
        if(!this.RosterCaptured)(this.PendingSkeletalMeshes??=[]).Add((Entity,Transform,Mesh));
    }

    public void Update(Entity Entity,ref Transform Transform,ref Camera Camera,ref State State){
        if(!this.RosterCaptured&&Camera.Active){
            this.ActiveCameraCount++;
            if(this.ActiveCameraCount==1){
                this.PendingCameraEntity=Entity;
                this.PendingCamera=Camera;
            }
        }
        else if(this.RosterCaptured&&Camera.Active&&Entity!=this.PendingCameraEntity){
            this.ReplacementCameraEntity=Entity;
            this.HasReplacementCamera=true;
        }
    }
    public void Update(Entity Entity,ref AppHost App,ref AppHostRuntime AppRuntime,ref Level Level,ref LevelRuntime LevelRuntime,EngineHost Host,ref State State){
        if(!this.HasLevelEntity){this.LevelEntity=Entity;this.HasLevelEntity=true;}
        else if(!this.LevelEntity.Equals(Entity)){
            throw new InvalidOperationException("Runtime requires exactly one Level.");
        }
        if(LevelRuntime.Loaded){
            // 描画に使うカメラは、破棄時（M0107：再生成されたポーンのカメラに切り替わる）や、ゲームがカメラを無効にして
            // 別のカメラを有効にしたときに切り替わる（ADR-0078/M0109：車両の前後カメラ、UE のカメラコンポーネントの Activate / Deactivate）。
            if(this.HasReplacementCamera&&(!State.World.IsAlive(this.PendingCameraEntity)
                ||!State.World.TryGetComponent(this.PendingCameraEntity,out Camera Current)||!Current.Active)){
                this.PendingCameraEntity=this.ReplacementCameraEntity;
                this.ActiveCameraCount=1;
            }
            this.HasReplacementCamera=false;
            FixedTransformResolveStatus CameraResolveStatus=ResolveCamera(
                Host,this.PendingCameraEntity,State.World,out FixedAffineTransform CameraWorld,out var CameraFrame);
            if(CameraResolveStatus==FixedTransformResolveStatus.Success){ApplyAutomationCamera(Host,this.PendingCameraEntity,State.World,ref CameraWorld);}
            LevelRuntime.LastCameraWorldResolveStatus=CameraResolveStatus;
            if(CameraResolveStatus==FixedTransformResolveStatus.Success){
                RenderCamera ActiveRenderCamera=Host.RenderCamera;
                FixedTransformStatus CameraStatus=CameraTransform.TryApplyWorldOrientation(
                    CameraWorld,ref ActiveRenderCamera);
                LevelRuntime.LastCameraTransformStatus=CameraStatus;
                // 値を変更すると（Scene Designer またはゲームによる変更）、シーンカメラのコンポーネントが置き換わるため、
                // 投影を毎フレーム再取得する。ライトと同様に、使用不能な値なら最後に有効だった値を維持する。
                Camera SceneCamera=default;
                var HasSceneCamera=this.ActiveCameraCount>0&&State.World.TryGetComponent(this.PendingCameraEntity,out SceneCamera);
                LevelRuntime.InvalidCameraProperty=ProjectIfUsable(ref ActiveRenderCamera,Host.EditorCamera,HasSceneCamera,SceneCamera,Host.Renderer);
                if(CameraStatus==FixedTransformStatus.Success){
                    // プレゼンテーション処理はシステム単位で実行される。後続の Renderable / ライトの
                    // アーキタイプを実行する前に更新し、このフレーム内のすべての GPU 送信で同じカメラ原点を使う。
                    Host.RenderCamera=ActiveRenderCamera;
                    var Origin=CameraWorld;
                    PixelGrid?Grid=null;
                    if(Host.EditorCamera is null&&HasSceneCamera){
                        Grid=TryGetPixelGrid(CameraWorld,SceneCamera);
                        Origin=SnapToPixels(CameraWorld,SceneCamera);
                    }
                    Host.SetCameraPose(Origin,CameraFrame,Grid);
                    LevelRuntime.HasLastCameraWorldPose=true;
                }
            }else{
                LevelRuntime.LastCameraTransformStatus=RuntimeWorldTransform.ToTransformStatus(
                    CameraResolveStatus);
            }
            Host.SubmitCamera(Host.RenderCamera);
            return;
        }
        if(!Host.HasRenderSurface){
            // Windowが未生成のフレームで集めたロースターは次フレームと二重集計されるため破棄する。
            this.PendingStaticMeshes=null;
            this.PendingPrimitives=null;
            this.PendingSkeletalMeshes=null;
            this.PendingCameraEntity=default;
            this.PendingCamera=default;
            this.ActiveCameraCount=0;
            return;
        }
        this.RosterCaptured=true;
        if(this.ActiveCameraCount==0&&Host.EditorCamera is null){
            throw new InvalidOperationException("Runtime requires exactly one active Camera, but none was found.");
        }
        // ADR-0070 B1：エディターカメラがすべてのシーンカメラに優先する。エディターのワールド（起動
        // シーンと編集中のシーン）にはカメラが複数ある場合があるが、ゲーム内ではちょうど1つ必要。
        if(this.ActiveCameraCount>1&&Host.EditorCamera is null){
            throw new InvalidOperationException($"Runtime requires exactly one active Camera, but {this.ActiveCameraCount} were found.");
        }

        var World=State.World;
        var Scene=StageSceneDataBuilder.Build(
            this.PendingStaticMeshes??=[],
            this.PendingPrimitives??=[],
            this.PendingSkeletalMeshes??=[],
            Source=>{
                if(World.TryGetComponent(Source,out PrimitiveMaterial Material)){return Material;}
                return null;
            });
        var Renderer=Host.CreateLevelRenderer(
            ContentRoot.Resolve(Level.ShaderArtifactPath),Scene.Meshes,Scene.Materials,Scene.Objects);

        var Camera=RenderCamera.CreateFirstPerson(Vector3.Zero);
        FixedTransformResolveStatus InitialCameraResolveStatus=ResolveCamera(
            Host,this.PendingCameraEntity,State.World,out FixedAffineTransform InitialCameraWorld,out var InitialCameraFrame);
        LevelRuntime.LastCameraWorldResolveStatus=InitialCameraResolveStatus;
        if(InitialCameraResolveStatus!=FixedTransformResolveStatus.Success){
            throw new InvalidOperationException(
                $"The active camera hierarchy cannot be resolved in fixed precision: {InitialCameraResolveStatus}.");
        }

        ApplyAutomationCamera(Host,this.PendingCameraEntity,State.World,ref InitialCameraWorld);
        FixedTransformStatus InitialCameraStatus=CameraTransform.TryApplyWorldOrientation(
            InitialCameraWorld,ref Camera);
        LevelRuntime.LastCameraTransformStatus=InitialCameraStatus;
        if(InitialCameraStatus!=FixedTransformStatus.Success){
            throw new InvalidOperationException(
                $"The active camera Transform basis cannot produce a renderer view: {InitialCameraStatus}.");
        }

        // 後続フレームと同様に、レンダラーが使用できないシーン値は内容を示し、既定の投影を維持する。
        // 読み込みを失敗させない（保存された近平面0が原因で、ゲームと Scene Designer のビューが以前終了していた）。
        LevelRuntime.InvalidCameraProperty=ProjectIfUsable(ref Camera,Host.EditorCamera,this.ActiveCameraCount>0,this.PendingCamera,Renderer);
        Host.AttachRenderer(Renderer,Camera,InitialCameraWorld,InitialCameraFrame);
        Host.RegisterWorldGridMaterials(Scene.Materials);
        // ここからはレンダラー内のオブジェクトが Entity に追従する（M0105）。オブジェクトに変換されたばかりの Entity も登録済みとして扱う。
        Host.Roster=RenderRoster.FromScene(Scene);
        LevelRuntime.HasLastCameraWorldPose=true;
        LevelRuntime.Loaded=true;
        LevelRuntime.ShaderSemanticHash=Renderer.ShaderSemanticHash;
        LevelRuntime.ShaderArtifactLoaded=Renderer.ShaderArtifactLoaded;
        LevelRuntime.ShaderArtifactDiagnosticCount=Renderer.ShaderArtifactDiagnostics.Count;
        Host.SubmitCamera(Camera);

        for(var ObjectIndex=0;ObjectIndex<Scene.Objects.Length;ObjectIndex++){
            FixedTransformStatus Status=RuntimeWorldTransform.TryGetCameraRelativeMatrix(
                Scene.SourceEntities[ObjectIndex],State.World,Host,
                out Matrix4x4 CameraRelativeWorld,
                out FixedTransformResolveStatus ResolveStatus);
            if(Status!=FixedTransformStatus.Success){
                throw new InvalidOperationException(
                    $"The initial render pose cannot be represented relative to the active camera: {Status}.");
            }
            Renderer.SetObjectTransform(
                ObjectIndex,
                Scene.ObjectLocalTransforms[ObjectIndex]*CameraRelativeWorld);
            Host.RegisterRenderObject(Scene.SourceEntities[ObjectIndex],ObjectIndex);
            State.World.CreateDeferred(
                Scene.ObjectTransforms[ObjectIndex],
                new Renderable{
                    ObjectIndex=ObjectIndex,
                    SourceEntity=Scene.SourceEntities[ObjectIndex],
                    HasSourceEntity=true,
                    MeshLocalTransform=Scene.ObjectLocalTransforms[ObjectIndex],
                    HasMeshLocalTransform=true,
                    LastCameraRelativeWorld=CameraRelativeWorld,
                    HasLastCameraRelativeWorld=true,
                    LastTransformStatus=FixedTransformStatus.Success,
                    LastWorldResolveStatus=ResolveStatus,
                });
            StageMaterialCreateInfo Material=Scene.Materials[
                Scene.Objects[ObjectIndex].MaterialIndex];
            var Emission=RenderRoster.EmissionOf(Material);
            if(RenderRoster.IsEmissive(Emission.Nits)&&RenderRoster.HasLightPatchShape(Scene.Meshes[Scene.Objects[ObjectIndex].MeshIndex])&&RenderRoster.LightsTheScene(Scene.SourceEntities[ObjectIndex],State.World)){
                State.World.CreateDeferred(
                    Scene.ObjectTransforms[ObjectIndex],
                    RenderRoster.NewEmissiveLighting(
                        Scene.SourceEntities[ObjectIndex],ObjectIndex,Scene.Meshes[Scene.Objects[ObjectIndex].MeshIndex],Emission,
                        Scene.ObjectLocalTransforms[ObjectIndex],CameraRelativeWorld,ResolveStatus));
            }
        }

        foreach(var (SkinnedEntity,MeshIndices) in Scene.SkinnedMeshes){
            Host.RegisterSkinnedMeshes(SkinnedEntity,MeshIndices);
        }

        this.RosterCaptured=true;
        this.PendingStaticMeshes=null;
        this.PendingPrimitives=null;
        this.PendingSkeletalMeshes=null;
    }

    /// <summary>フレームを描画するカメラ。Scene Designer がエディターカメラを渡した場合はそのカメラ（ADR-0070 B1）、そうでなければシーンのアクティブカメラ。</summary>
    /// <summary>
    /// <see cref="RuntimeAutomation.CameraVariable"/>：カメラが属する Entity のワールド姿勢を、そこからのオフセット位置に置き換える（車両を横から撮影する
    /// デバッグビューなど）。同じ置き換えを <see cref="CameraOriginSync"/> にも適用し、レンダラーの原点とカメラの位置を一致させる。
    /// </summary>
    internal static void ApplyAutomationCamera(EngineHost Host,Entity Camera,EcsWorld World,ref FixedAffineTransform CameraWorld){
        if(Host.Automation?.CameraOverride is not{}Values||!World.TryGetComponent(Camera,out Parent Hanger)
            ||RuntimeWorldTransform.TryResolveWorld(Hanger.Value,World,out FixedAffineTransform HangerWorld,out _)!=FixedTransformResolveStatus.Success){
            return;
        }
        var Offset=new Logical.Vector3(LogicalScalar.FromSingle(Values[0]),LogicalScalar.FromSingle(Values[1]),LogicalScalar.FromSingle(Values[2]));
        var Position=HangerWorld.Logical.Translation+Offset;
        if(!LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitU,LogicalScalar.FromSingle(Values[3]*(MathF.PI/180f)),out var Yaw)
            ||!LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitR,LogicalScalar.FromSingle(Values[4]*(MathF.PI/180f)),out var Pitch)
            ||!LogicalQuaternion.TryMultiply(Yaw,Pitch,out var Rotation)){
            return;
        }
        var Replaced=new Transform{Position=Position,Rotation=Rotation};
        if(FixedAffineTransform.TryFromTransform(Replaced,out var Result)==FixedTransformStatus.Success){
            CameraWorld=Result;
        }
    }
    private static FixedTransformResolveStatus ResolveCamera(
        EngineHost Host,Entity SceneCamera,EcsWorld World,out FixedAffineTransform CameraWorld,out AIGameEngine.Contracts.ReferenceFrameId Frame){
        if(Host.EditorCamera is not {}Editor){
            return RuntimeWorldTransform.TryResolveWorld(SceneCamera,World,out CameraWorld,out Frame);
        }
        Frame=AIGameEngine.Contracts.ReferenceFrameId.Root;
        return FixedAffineTransform.TryFromTransform(Editor.Pose,out CameraWorld) switch{
            FixedTransformStatus.Success=>FixedTransformResolveStatus.Success,
            FixedTransformStatus.NumericOverflow=>FixedTransformResolveStatus.NumericOverflow,
            _=>FixedTransformResolveStatus.NonInvertible,
        };
    }
}

/// <summary>アニメーター実行後、各 SkeletalMesh のパレットをレンダラーに渡す（ADR-0066）。デバイス回復後に現在の姿勢を再生できるよう、毎フレーム送信する。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(AIGameEngine.Runtime.Animation.LocomotionAnimation))]
[RunsAfter(typeof(AIGameEngine.Runtime.Animation.AnimationPlayerUpdate))]
[RunsAfter(typeof(AIGameEngine.Runtime.Character.FootIkUpdate))]
[RunsAfter(typeof(AIGameEngine.Runtime.Character.FirstPersonPoseUpdate))]
[RunsAfter(typeof(AIGameEngine.Runtime.Animation.RigGoalApply))]
[RunsAfter(typeof(AIGameEngine.Runtime.Animation.RagdollPose))]
[RunsAfter(typeof(SkeletalMeshBind))]
public struct SkinnedMeshSync:ISystem{
    public void Update(Entity Entity,ref SkeletalMeshRuntime Runtime,EngineHost Host,ref State State){
        if(Runtime.Palette is not{}Palette||Host.Renderer is not{}Renderer||!Host.TryGetSkinnedMeshes(Entity,out var MeshIndices)){
            return;
        }
        foreach(var MeshIndex in MeshIndices){
            Renderer.SetSkinPalette(MeshIndex,Palette);
        }
    }
}

[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(RectAreaLightSync))]
public struct TransformSync:ISystem{
    public void Update(Entity Entity,ref Transform Transform,ref Renderable Renderable,VirtualObjectReadiness VirtualObjects,EngineHost Host,ref State State){
        if(Renderable.ObjectIndex<0){
            return;
        }
        if(Renderable.HasSourceEntity&&!RenderRoster.IsDrawnSource(Renderable.SourceEntity,State.World)&&Host.Roster?.IsDrawnByPlugin(Renderable.SourceEntity,State.World)!=true){
            // M0105：Entity が破棄されたかメッシュを失った。対応するオブジェクトの描画を止め、ラッパーも削除する。
            Host.ReleaseRenderObject(Renderable.SourceEntity,Renderable.ObjectIndex);
            Renderable.ObjectIndex=-1;
            State.World.DestroyDeferred(Entity);
            return;
        }
        if(Host.Renderer is{}Renderer){
            Entity SourceEntity=Renderable.HasSourceEntity?Renderable.SourceEntity:Entity;
            FixedTransformStatus Status=RuntimeWorldTransform.TryGetCameraRelativeMatrix(
                SourceEntity,State.World,Host,Host.RenderTransforms,out Matrix4x4 CameraRelativeWorld,
                out FixedTransformResolveStatus ResolveStatus);
            Renderable.LastTransformStatus=Status;
            Renderable.LastWorldResolveStatus=ResolveStatus;
            if(Status==FixedTransformStatus.Success){
                Renderable.LastCameraRelativeWorld=CameraRelativeWorld;
                Renderable.HasLastCameraRelativeWorld=true;
            }else if(!Renderable.HasLastCameraRelativeWorld){
                return;
            }

            Matrix4x4 Local=Renderable.HasMeshLocalTransform
                ?Renderable.MeshLocalTransform
                :Matrix4x4.Identity;
            var World=Local*Renderable.LastCameraRelativeWorld;
            // ADR-0078/M0107：一人称メッシュは専用の視野角とスケールで描画する。メッシュをカメラの映像から除外することもできる。
            // または影の外にする。これらのコンポーネントを持つメッシュだけが処理コストを負担する。
            if(State.World.TryGetComponent(SourceEntity,out FirstPersonView FirstPerson)){
                World*=FirstPersonViewWarp.Matrix(Host.RenderCamera,FirstPerson);
            }
            Renderer.SetObjectTransform(Renderable.ObjectIndex,World);
            // M0133: VirtualObject の段の子孫は、親がその段を選んでいないフレームは描かない（影も落とさない）。
            var HiddenLevel=VirtualObjects.HasLevels&&VirtualObjectVisibility.IsHidden(SourceEntity,State.World);
            if(State.World.TryGetComponent(SourceEntity,out MeshVisibility Visibility)){
                Renderer.SetObjectVisibility(Renderable.ObjectIndex,Visibility.VisibleToCamera&&!HiddenLevel,Visibility.CastsShadow&&!HiddenLevel,Visibility.AffectsIndirectLight);
                Renderable.VisibilityApplied=true;
            }else if(HiddenLevel){
                Renderer.SetObjectVisibility(Renderable.ObjectIndex,false,false);
                Renderable.VisibilityApplied=true;
            }else if(Renderable.VisibilityApplied){
                Renderer.SetObjectVisibility(Renderable.ObjectIndex,true,true);
                Renderable.VisibilityApplied=false;
            }
            // ADR-0078/M0109：ゲーム実行中に変更されるマテリアル発光（車両のブレーキランプなど）。
            if(State.World.TryGetComponent(SourceEntity,out MeshEmissive Emissive)){
                var Scale=float.IsFinite(Emissive.Scale)?MathF.Max(0f,Emissive.Scale):1f;
                Renderer.SetObjectEmissiveScale(Renderable.ObjectIndex,Scale);
                Renderable.EmissiveApplied=true;
            }else if(Renderable.EmissiveApplied){
                Renderer.SetObjectEmissiveScale(Renderable.ObjectIndex,1f);
                Renderable.EmissiveApplied=false;
            }
        }
    }
}
