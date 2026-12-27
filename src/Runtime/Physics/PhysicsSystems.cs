using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Windows;
using EcsWorld=CSharpGameEngine.Entities.World;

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
        var World=Transform;
        // 物理だけの向きがある物では、それを自分の向きとして使う。
        if(State.World.TryGetComponent(Entity,out PhysicsRotation Rotation)){ World.Rotation=Rotation.Value; }
        if(TryPlace(Entity,State.World,ref World) is { } Failure){
            Domain.ReportSyncFailure(Entity,Failure);
            return;
        }
        var Placed=Collider;
        if(!Domain.TryScale(ref Placed,World.Scale)){
            Domain.ReportSyncFailure(Entity,PhysicsFaultType.InvalidScale);
            return;
        }
        PhysicsBodyDescription Description=new(
            Entity,PhysicsDomainRuntime.ResolveStableId(Entity,State.World),Placed,null,
            World.Position,World.Rotation,PhysicsVelocity.Zero);
        Domain.ApplyBody(Description);
    }
    /// <summary>親をたどって、自分の置き方を世界の置き方にする。成功なら null。</summary>
    internal static PhysicsFaultType?TryPlace(Entity Entity,EcsWorld World,ref Transform Placement){
        const int MaxHierarchyDepth=64;
        var Current=Entity;
        var Depth=0;
        while(World.TryGetComponent(Current,out Parent Parent)){
            if(++Depth>MaxHierarchyDepth||Parent.Value==Entity||Parent.Value==Current){
                return PhysicsFaultType.InvalidHierarchy;
            }
            Current=Parent.Value;
            if(!RuntimeWorldTransform.TryGetLocalTransform(Current,World,out var Outer,out var HasTransform)){ return PhysicsFaultType.InvalidHierarchy; }
            if(HasTransform&&Outer.Frame!=Placement.Frame){ return PhysicsFaultType.ReferenceFrameMismatch; }
            if(!ColliderPlacement.TryNest(ref Placement,in Outer)){ return PhysicsFaultType.InvalidScale; }
        }
        return null;
    }

    public void Update(Entity Entity,ref Transform Transform,ref Collider Collider,ref RigidBody RigidBody,IPhysicsHost Host,ref State State){
        if(!Host.Physics.TryGetSimulatedDomain(Transform.Frame,out var Domain)){
            Host.Physics.Active.ReportSyncFailure(Entity,PhysicsFaultType.ReferenceFrameMismatch);
            return;
        }
        var World=Transform;
        if(TryPlace(Entity,State.World,ref World) is { } Failure){
            Domain.ReportSyncFailure(Entity,Failure);
            return;
        }
        // 当たりの寸法だけを拡大する。質量は RigidBody に書いた値のまま使う。
        var Placed=Collider;
        if(!Domain.TryScale(ref Placed,World.Scale)){
            Domain.ReportSyncFailure(Entity,PhysicsFaultType.InvalidScale);
            return;
        }
        State.World.TryGetComponent(Entity,out PhysicsVelocity Velocity);
        PhysicsBodyDescription Description=new(
            Entity,PhysicsDomainRuntime.ResolveStableId(Entity,State.World),Placed,RigidBody,
            World.Position,ResolveRotation(Entity,in World,ref State),Velocity);
        Domain.ApplyBody(Description,State.World.GetSnapshotRevision(Entity));
    }

    private static LogicalQuaternion ResolveRotation(Entity Entity,in Transform Transform,ref State State)=>
        State.World.TryGetComponent(Entity,out PhysicsRotation Rotation)?Rotation.Value:Transform.Rotation;

}

/// <summary>実行中のゲームで物理ワールドをステップする。M0097：エディター側のワールドはシーンのボディを登録するだけで、時間を進めない。そのため物理デバッグ表示は Scene ビューが描画するオブジェクトに一致する。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[ExecuteInEditor(Realtime=true)]
[RunsAfter(typeof(StaticMeshColliderSync))]
[RunsAfter(typeof(JointSync))]
[RunsAfter(typeof(GravityFieldUpdate))]
internal struct PhysicsStep:IWorldSystem {
    public void Update(IPhysicsHost Host,ref State State){
        Host.Physics.Step(State.FixedTick,State.FixedTickRate,State.ExecutionMode==EngineExecutionMode.Runtime);
    }
}

[SystemPhase(SystemPhase.PhysicsSimulation)]
[ExecuteInEditor(Realtime=true)]
[RunsAfter(typeof(PhysicsStep))]
internal struct PhysicsTransformWriteback:ISystem {
    // 向きは、描画と子の物が見る Transform にも書く。PhysicsRotation が無い物では、Transform の向きが剛体の向きの正本になる。
    public void Update(Entity Entity,ref Transform Transform,ref RigidBody RigidBody,IPhysicsHost Host,ref State State){
        if(!Host.Physics.TryGetSimulatedDomain(Transform.Frame,out var Domain)
            ||!Domain.World.TryGetBodyState(Entity,out PhysicsBodyState Body)
            ||Body.MotionType is not (PhysicsMotionType.Dynamic or PhysicsMotionType.Kinematic)){
            return;
        }
        // 剛体の状態は世界の座標。親がある物では、親から見た値に直して書く。
        var Outer=new Transform { Frame=Transform.Frame };
        if(PhysicsBodySync.TryPlace(Entity,State.World,ref Outer) is not null
            ||!ColliderPlacement.TryLocalize(Body.Position,Body.Rotation,in Outer,out var Position,out var Rotation)){ return; }
        Transform.Position=Position;
        Transform.Rotation=Rotation;
    }
    public void Update(
        Entity Entity,in Transform Transform,ref RigidBody RigidBody,ref PhysicsRotation Rotation,
        IPhysicsHost Host,ref State State){
        if(!Host.Physics.TryGetSimulatedDomain(Transform.Frame,out var Domain)
            ||!Domain.World.TryGetBodyState(Entity,out PhysicsBodyState Body)
            ||Body.MotionType is not (PhysicsMotionType.Dynamic or PhysicsMotionType.Kinematic)){
            return;
        }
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
