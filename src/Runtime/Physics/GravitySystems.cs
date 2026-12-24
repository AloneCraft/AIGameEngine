using System.Runtime.InteropServices;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.World;

namespace CSharpGameEngine.Runtime.Physics;

/// <summary>重力の源を集める。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[ExecuteInEditor(Realtime=true)]
[RunsAfter(typeof(PhysicsSyncBegin))]
internal struct GravitySourceSync:ISystem {
    public void Update(Entity Entity,in Transform Transform,in GravitySource Source,IPhysicsHost Host,ref State State){
        var Place=Transform;
        if(PhysicsBodySync.TryPlace(Entity,State.World,ref Place) is { } Failure){
            Host.Physics.ReportGravityFailure(Entity,Failure);
            return;
        }
        Host.Physics.CollectGravity(new(PhysicsDomainRuntime.ResolveStableId(Entity,State.World),Entity,Place.Frame,Place.Position,Place.Rotation,Source));
    }
}

/// <summary>座標枠ごとの、重力の決め方を集める。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[ExecuteInEditor(Realtime=true)]
[RunsAfter(typeof(PhysicsSyncBegin))]
internal struct GravitySettingsSync:ISystem {
    public void Update(Entity Entity,in Transform Transform,in GravitySettings Settings,IPhysicsHost Host,ref State State)=>
        Host.Physics.CollectGravity(Transform.Frame,PhysicsDomainRuntime.ResolveStableId(Entity,State.World),Settings.Method);
}

/// <summary>集めた源と決め方から、このティックの重力を作る。重力を聞く物は、この後に動く。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[ExecuteInEditor(Realtime=true)]
[RunsAfter(typeof(GravitySourceSync))]
[RunsAfter(typeof(GravitySettingsSync))]
internal struct GravityFieldUpdate:IWorldSystem {
    public void Update(IPhysicsHost Host,ref State State)=>Host.Physics.BuildGravity();
}

public sealed partial class PhysicsDomainRegistry {
    internal readonly record struct PlacedGravitySource(ulong StableId,Entity Entity,ReferenceFrameId Frame,Logical.Vector3 Position,LogicalQuaternion Rotation,GravitySource Source);
    private readonly List<PlacedGravitySource>GravitySources=[];
    private readonly Dictionary<ReferenceFrameId,(ulong StableId,GravityMethod Method)>GravityMethods=[];
    private readonly Dictionary<Entity,PhysicsFaultType>GravityFailures=[];
    /// <summary>座標枠の今の置き方。別の座標枠の源を移すときに使う。</summary>
    internal Func<ReferenceFrameSnapshot>?FrameSnapshots { private get;init; }

    private void BeginGravity(){
        this.GravitySources.Clear();
        this.GravityMethods.Clear();
        this.GravityFailures.Clear();
    }

    internal void CollectGravity(in PlacedGravitySource Source)=>this.GravitySources.Add(Source);

    /// <summary>同じ座標枠に決め方がいくつもあれば、StableId が一番小さい物を使う。</summary>
    internal void CollectGravity(ReferenceFrameId Frame,ulong StableId,GravityMethod Method){
        if(this.GravityMethods.TryGetValue(Frame,out var Held)&&Held.StableId<=StableId){return;}
        this.GravityMethods[Frame]=(StableId,Method);
    }

    /// <summary>この源が効かない理由を残す。次のティックで調べ直す。</summary>
    internal void ReportGravityFailure(Entity Entity,PhysicsFaultType Failure)=>this.GravityFailures[Entity]=Failure;
    internal bool TryGetGravityFailure(Entity Entity,out PhysicsFaultType Failure)=>this.GravityFailures.TryGetValue(Entity,out Failure);

    internal void BuildGravity(){
        this.GravitySources.Sort(static(Left,Right)=>{
            var Order=Left.StableId.CompareTo(Right.StableId);
            if(Order!=0){return Order;}
            return Left.Entity.Id.CompareTo(Right.Entity.Id);
        });
        foreach(var (Domain,_) in this.DomainOrder){
            var Field=Domain.MutableWorld.Gravity;
            Field.Begin(this.GravityMethods.GetValueOrDefault(Domain.Frame).Method);
            foreach(ref readonly var Item in CollectionsMarshal.AsSpan(this.GravitySources)){
                var Position=Item.Position;
                var Rotation=Item.Rotation;
                if(Item.Frame!=Domain.Frame&&!this.TryPlaceGravity(Item,Domain.Frame,out Position,out Rotation)){
                    this.ReportGravityFailure(Item.Entity,PhysicsFaultType.ReferenceFrameMismatch);
                    continue;
                }
                if(Field.Add(Item.StableId,Item.Source,Position,Rotation) is { } Failure){this.ReportGravityFailure(Item.Entity,Failure);}
            }
        }
    }

    private bool TryPlaceGravity(in PlacedGravitySource Item,ReferenceFrameId Frame,out Logical.Vector3 Position,out LogicalQuaternion Rotation){
        Rotation=default;
        if(this.FrameSnapshots?.Invoke() is not { } Frames||!Frames.TryTransformRigidPoint(Item.Position,Item.Frame,Frame,out Position,out var Turn)){
            Position=default;
            return false;
        }
        return LogicalQuaternion.TryMultiply(Turn,Item.Rotation,out Rotation);
    }
}
