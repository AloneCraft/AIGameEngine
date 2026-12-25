using CSharpGameEngine.Entities;
namespace CSharpGameEngine.Runtime.Physics;
public sealed partial class DeterministicPhysicsWorld {
    /// <summary>剛体に掛かる重力の大きさ（m/s²）。水が押し返す力も、同じ値から求める。</summary>
    internal static LogicalScalar GravityStrength=>-Gravity.U;
    /// <summary>水に浮かべる計算に使う、動く剛体の今の状態。</summary>
    internal bool TryGetFloating(Entity Entity,out FloatingBody Result){
        Result=default;
        if(!this.StableIdByEntity.TryGetValue(Entity,out var StableId)||!this.Bodies.TryGetValue(StableId,out var Body)||!IsDynamic(Body)||Body.RigidBody is not{ } RigidBody){ return false; }
        Result=new(Entity,StableId,Body.Collider,Body.Asset,Body.Position,Body.Rotation,Body.Velocity,RigidBody.Mass,RigidBody.GravityFactor,Body.IsSleeping);
        return true;
    }
    /// <summary>水をせき止める物の、今の形と置き方。引き金は水を通す。</summary>
    internal bool TryGetBlocking(Entity Entity,out PlacedShape Result){
        Result=default;
        if(!this.StableIdByEntity.TryGetValue(Entity,out var StableId)||!this.Bodies.TryGetValue(StableId,out var Body)||Body.Collider.IsTrigger){ return false; }
        var Collider=Body.Collider;
        Result=new(StableId,Collider.Shape,Collider.Center,Collider.HalfExtents,Collider.Radius,Collider.HalfHeight,Body.Asset,Body.Position,Body.Rotation);
        return true;
    }
    /// <summary>水を押しのけて動く物の、今の形と置き方。剛体のうち、力で動く物と、ゲームが動かす物が当たる。</summary>
    internal bool TryGetWading(Entity Entity,out PlacedShape Result)=>
        this.TryGetBlocking(Entity,out Result)&&this.Bodies[Result.StableId].RigidBody is not null&&Result.Asset is not{ Kind:PhysicsShapeAssetKind.StaticTriangleMesh };
}
