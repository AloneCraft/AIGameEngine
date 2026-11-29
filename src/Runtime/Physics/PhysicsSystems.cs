using CSharpGameEngine.Entities;

namespace CSharpGameEngine.Runtime.Physics;

[SystemPhase(SystemPhase.PhysicsSimulation)]
[ExecuteInEditor(Realtime=true)]
internal struct PhysicsSyncBegin:IWorldSystem {
    public void Update(IPhysicsHost Host,ref State State){
        Host.Physics.BeginSynchronization();
    }
}

[SystemPhase(SystemPhase.PhysicsSimulation)]
[ExecuteInEditor(Realtime=true)]
[RunsAfter(typeof(PhysicsSyncBegin))]
internal struct PhysicsBodySync:ISystem {
    public void Spawn(ref PhysicsVelocity Velocity){}
    public void Spawn(ref PhysicsRotation Rotation){}
    public void Spawn(ref PhysicsStableId StableId){}

    public void Update(Entity Entity,ref Transform Transform,ref Collider Collider,IPhysicsHost Host,ref State State){
        if(!Host.Physics.TryGetSimulatedDomain(Transform.Frame,out var Domain)){
            Host.Physics.Active.ReportSyncFailure(Entity,PhysicsFaultType.ReferenceFrameMismatch);
            return;
        }
        if(State.World.TryGetComponent(Entity,out RigidBody _)){ return; }
        var Position=Transform.Position;
        PhysicsBodyDescription Description=new(
            Entity,PhysicsDomainRuntime.ResolveStableId(Entity,State.World),Collider,null,
            Position,ResolveRotation(Entity,ref State),PhysicsVelocity.Zero);
        Domain.ApplyBody(Description);
    }

    public void Update(Entity Entity,ref Transform Transform,ref Collider Collider,ref RigidBody RigidBody,IPhysicsHost Host,ref State State){
        if(!Host.Physics.TryGetSimulatedDomain(Transform.Frame,out var Domain)){
            Host.Physics.Active.ReportSyncFailure(Entity,PhysicsFaultType.ReferenceFrameMismatch);
            return;
        }
        if(RigidBody.MotionType==PhysicsMotionType.Dynamic&&State.World.TryGetComponent(Entity,out Parent Parent)
            &&State.World.IsAlive(Parent.Value)&&!IsIdentitySceneParent(Entity,Parent.Value,ref State.World)){
            Domain.ReportSyncFailure(Entity,PhysicsFaultType.InvalidHierarchy);
            return;
        }
        if(Transform.Scale!=Logical.Vector3.One){
            Domain.ReportSyncFailure(Entity,PhysicsFaultType.InvalidScale);
            return;
        }
        var Position=Transform.Position;
        State.World.TryGetComponent(Entity,out PhysicsVelocity Velocity);
        PhysicsBodyDescription Description=new(
            Entity,PhysicsDomainRuntime.ResolveStableId(Entity,State.World),Collider,RigidBody,
            Position,ResolveRotation(Entity,ref State),Velocity);
        Domain.ApplyBody(Description,State.World.GetSnapshotRevision(Entity));
    }

    private static LogicalQuaternion ResolveRotation(Entity Entity,ref State State)=>
        State.World.TryGetComponent(Entity,out PhysicsRotation Rotation)?Rotation.Value:LogicalQuaternion.Identity;

    private static bool IsIdentitySceneParent(Entity Body,Entity ParentEntity,ref CSharpGameEngine.Entities.World World){
        // シーンの入れ物だけを許す。座標を持つ親の子では物理の書き戻しをローカル位置として扱えない。
        var Scene=World.GetOwningScene(Body);
        return !Scene.IsNone&&World.GetSceneRoot(Scene)==ParentEntity
            &&!World.TryGetComponent(ParentEntity,out Transform _)
            &&!World.TryGetComponent(ParentEntity,out Parent _);
    }

}

[SystemPhase(SystemPhase.PhysicsSimulation)]
[ExecuteInEditor(Realtime=true)]
[RunsAfter(typeof(StaticMeshColliderSync))]
internal struct PhysicsDistanceJointSync:ISystem {
    public void Update(Entity Entity,in Transform Transform,in DistanceJoint Joint,IPhysicsHost Host,ref State State){
        if(Host.Physics.TryGetSimulatedDomain(Transform.Frame,out var Domain)){
            Domain.StageDistanceJoint(Entity,Joint,ref State.World);
        }
    }
}

/// <summary>実行中のゲームで物理ワールドをステップする。M0097：エディター側のワールドはシーンのボディを登録するだけで、時間を進めない。そのため物理デバッグ表示は Scene ビューが描画するオブジェクトに一致する。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[ExecuteInEditor(Realtime=true)]
[RunsAfter(typeof(PhysicsDistanceJointSync))]
[RunsAfter(typeof(StaticMeshColliderSync))]
internal struct PhysicsStep:IWorldSystem {
    public void Update(IPhysicsHost Host,ref State State){
        Host.Physics.Step(State.FixedTick,State.FixedTickRate,State.ExecutionMode==EngineExecutionMode.Runtime);
    }
}

[SystemPhase(SystemPhase.PhysicsSimulation)]
[ExecuteInEditor(Realtime=true)]
[RunsAfter(typeof(PhysicsStep))]
internal struct PhysicsTransformWriteback:ISystem {
    public void Update(
        Entity Entity,ref Transform Transform,ref RigidBody RigidBody,ref PhysicsRotation Rotation,
        IPhysicsHost Host,ref State State){
        if(!Host.Physics.TryGetSimulatedDomain(Transform.Frame,out var Domain)
            ||!Domain.World.TryGetBodyState(Entity,out PhysicsBodyState Body)
            ||Body.MotionType is not (PhysicsMotionType.Dynamic or PhysicsMotionType.Kinematic)){
            return;
        }
        Transform.Position=Body.Position;
        Rotation.Value=Body.Rotation;
    }
}

[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(PhysicsTransformWriteback))]
internal struct PhysicsVelocityWriteback:ISystem {
    public void Update(Entity Entity,in Transform Transform,in RigidBody RigidBody,ref PhysicsVelocity Velocity,
        IPhysicsHost Host,ref State State){
        if(State.ExecutionMode!=EngineExecutionMode.Runtime
            ||RigidBody.MotionType is not (PhysicsMotionType.Dynamic or PhysicsMotionType.Kinematic)
            ||!Host.Physics.TryGetSimulatedDomain(Transform.Frame,out var Domain)
            ||!Domain.World.TryGetBodyState(Entity,out PhysicsBodyState Body)){
            return;
        }
        Velocity=Body.Velocity;
    }
}
