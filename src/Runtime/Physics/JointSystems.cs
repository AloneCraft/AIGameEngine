using CSharpGameEngine.Entities;

namespace CSharpGameEngine.Runtime.Physics;

/// <summary>関節のつなぎ先を集める。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(StaticMeshColliderSync))]
internal struct JointSocketSync:ISystem {
    public void Update(Entity Entity,in Transform Transform,in JointSocket Socket,IPhysicsHost Host,ref State State){
        if(!Host.Physics.TryGetSimulatedDomain(Transform.Frame,out var Domain)){ return; }
        var Place=Transform;
        if(JointSync.TryFindBody(Entity,State.World,Domain,out var Body)&&PhysicsBodySync.TryPlace(Entity,State.World,ref Place) is null){
            Domain.JointSockets.Add(new(Socket.Name,Body,Place.Position));
        }
    }
}

/// <summary>関節を物理の世界へ渡す。まだつないでいない関節は、両方の剛体がそろった時点の置き方でつなぐ。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(JointSocketSync))]
internal struct JointSync:ISystem {
    public void Update(Entity Entity,in Transform Transform,in Joint Joint,ref JointState Memory,IPhysicsHost Host,ref State State){
        if(Memory.Broken||!Host.Physics.TryGetSimulatedDomain(Transform.Frame,out var Domain)){ return; }
        if(!Memory.Bound&&!TryBind(Entity,in Transform,in Joint,ref Memory,Domain,State.World)){ return; }
        if(!Domain.World.TryGetBodyState(Memory.First,out _)||Memory.Second!=default&&!Domain.World.TryGetBodyState(Memory.Second,out _)){
            Memory.Broken=true;
            return;
        }
        Domain.ApplyJoint(new(Entity,checked((ulong)Entity.Id+1UL),Joint,Memory.First,Memory.Second,Memory.Placement,Memory.PointImpulse,Memory.TurnImpulse),
            State.World.GetSnapshotRevision(Entity));
    }

    private static bool TryBind(Entity Entity,in Transform Transform,in Joint Joint,ref JointState Memory,PhysicsDomainRuntime Domain,CSharpGameEngine.Entities.World World){
        var Place=Transform;
        if(PhysicsBodySync.TryPlace(Entity,World,ref Place) is not null){ return false; }
        var FirstPoint=Place.Position;
        var SecondPoint=Place.Position;
        Entity First;
        Entity Second=default;
        if(string.IsNullOrEmpty(Joint.First)){
            if(!TryFindBody(Entity,World,Domain,out First)){ return false; }
        }else if(Domain.FindJointSocket(Joint.First,Place.Position,default) is { } Socket){ First=Socket.Body; }
        else{ return false; }
        if(!string.IsNullOrEmpty(Joint.Second)){
            if(Domain.FindJointSocket(Joint.Second,Place.Position,First) is not { } Socket){ return false; }
            Second=Socket.Body;
            if(Joint.Type==JointType.Distance&&!Joint.SharedPoint){ SecondPoint=Socket.Position; }
        }
        if(!TryAttach(Domain,First,FirstPoint,Place.Rotation,out Memory.Placement.FirstPoint,out Memory.Placement.FirstFrame)
            ||!TryAttach(Domain,Second,SecondPoint,Place.Rotation,out Memory.Placement.SecondPoint,out Memory.Placement.SecondFrame)){ return false; }
        Memory.First=First;
        Memory.Second=Second;
        Memory.Bound=true;
        return true;
    }

    private static bool TryAttach(PhysicsDomainRuntime Domain,Entity Body,Logical.Vector3 Position,LogicalQuaternion Rotation,out Logical.Vector3 Point,out LogicalQuaternion Frame){
        Point=Position;
        Frame=Rotation;
        if(Body==default){ return true; }
        if(!Domain.World.TryGetBodyState(Body,out var State)){ return false; }
        var Outer=new Transform { Position=State.Position,Rotation=State.Rotation };
        return ColliderPlacement.TryLocalize(Position,Rotation,in Outer,out Point,out Frame);
    }

    /// <summary>自分から親へたどって、最初に見つかる剛体。</summary>
    internal static bool TryFindBody(Entity Entity,CSharpGameEngine.Entities.World World,PhysicsDomainRuntime Domain,out Entity Body){
        Body=Entity;
        while(!Domain.World.TryGetBodyState(Body,out _)){
            if(!World.TryGetComponent(Body,out Parent Parent)){ return false; }
            Body=Parent.Value;
        }
        return true;
    }
}

/// <summary>ためた力と、外れたかどうかを ECS に書き戻す。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(PhysicsStep))]
internal struct JointWriteback:ISystem {
    public void Update(Entity Entity,in Transform Transform,ref JointState Memory,IPhysicsHost Host,ref State State){
        if(!Memory.Bound||Memory.Broken||!Host.Physics.TryGetSimulatedDomain(Transform.Frame,out var Domain)
            ||!Domain.MutableWorld.TryGetJointState(Entity,out var Joint)){ return; }
        Memory.Broken=Joint.Broken;
        Memory.PointImpulse=Joint.PointImpulse;
        Memory.TurnImpulse=Joint.TurnImpulse;
        Memory.Position=Joint.Position;
        Memory.Force=Joint.Force;
        Memory.Torque=Joint.Torque;
    }
}
